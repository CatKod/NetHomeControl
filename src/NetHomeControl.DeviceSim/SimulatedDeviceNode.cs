using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NetHomeControl.Shared;

namespace NetHomeControl.DeviceSim;

public sealed class SimulatedDeviceOptions
{
    public string DeviceId { get; set; } = "DEV-LIGHT-01";
    public string Type { get; set; } = ProtocolConstants.TypeLight;
    public string Name { get; set; } = "Đèn LED mô phỏng";
    public string Password { get; set; } = ProtocolConstants.DefaultDevicePassword;
    public int DiscoveryUdpPort { get; set; } = ProtocolConstants.DefaultDiscoveryUdpPort;
    public string ServerHost { get; set; } = "127.0.0.1";
    public int ServerTcpPort { get; set; } = ProtocolConstants.DefaultDeviceTcpPort;
    public int HeartbeatIntervalMs { get; set; } = ProtocolConstants.HeartbeatIntervalMs;
    public bool Verbose { get; set; } = true;
}

/// <summary>
/// Software simulator for household electrical devices (LIGHT, FAN, AC, OUTLET).
/// Runs two cooperative threads:
/// 1) UDP Discovery thread listening on DiscoveryUdpPort (SO_REUSEADDR) verifying password before replying.
/// 2) TCP Control & Heartbeat thread maintaining NDJSON session with the Central Server.
/// </summary>
public sealed class SimulatedDeviceNode : IDisposable
{
    private readonly SimulatedDeviceOptions _options;
    private readonly object _stateLock = new();
    private readonly DateTime _startedUtc = DateTime.UtcNow;

    private DeviceState _state;
    private double _powerMaxW;
    private string _serverHost;
    private int _serverTcpPort;
    private volatile bool _running;

    private Thread? _udpThread;
    private Thread? _tcpThread;
    private Socket? _udpSocket;
    private Socket? _tcpSocket;

    public string DeviceId => _options.DeviceId;
    public string Type => _options.Type;
    public DeviceState CurrentState { get { lock (_stateLock) return _state.Clone(); } }
    public double CurrentPowerW { get { lock (_stateLock) return PowerCalculator.CalculatePowerW(_options.Type, _state, _powerMaxW); } }
    public bool IsTcpConnected { get; private set; }

    public SimulatedDeviceNode(SimulatedDeviceOptions options)
    {
        _options = options;
        _options.Type = options.Type.ToUpperInvariant();
        _state = PowerCalculator.CreateDefaultState(_options.Type);
        _powerMaxW = PowerCalculator.GetDefaultMaxPowerW(_options.Type);
        _serverHost = options.ServerHost;
        _serverTcpPort = options.ServerTcpPort;
    }

    public void Start()
    {
        if (_running) return;
        _running = true;

        _udpThread = new Thread(RunUdpDiscoveryLoop)
        {
            Name = $"SimUDP-{_options.DeviceId}",
            IsBackground = true
        };
        _udpThread.Start();

        _tcpThread = new Thread(RunTcpControlLoop)
        {
            Name = $"SimTCP-{_options.DeviceId}",
            IsBackground = true
        };
        _tcpThread.Start();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        CloseSocketSafe(_udpSocket);
        CloseSocketSafe(_tcpSocket);

        _udpThread?.Join(1500);
        _tcpThread?.Join(1500);
    }

    public void Dispose() => Stop();

    private void RunUdpDiscoveryLoop()
    {
        try
        {
            _udpSocket = BindDiscoverySocket(_options.DiscoveryUdpPort, out int boundPort);

            var mcastAddr = IPAddress.Parse(ProtocolConstants.DiscoveryMulticastGroup);
            try
            {
                _udpSocket.SetSocketOption(
                    SocketOptionLevel.IP,
                    SocketOptionName.AddMembership,
                    new MulticastOption(mcastAddr, IPAddress.Any));
            }
            catch { }

            Log($"Lắng nghe UDP SCAN trên cổng {boundPort}");

            byte[] buf = new byte[4096];
            while (_running)
            {
                if (!_udpSocket.Poll(200_000, SelectMode.SelectRead))
                {
                    continue;
                }

                EndPoint remoteEp = new IPEndPoint(IPAddress.Any, 0);
                int n;
                try
                {
                    n = _udpSocket.ReceiveFrom(buf, ref remoteEp);
                }
                catch (SocketException)
                {
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                if (n <= 0) continue;
                string text = Encoding.UTF8.GetString(buf, 0, n).Trim();
                HandleUdpScan(text, remoteEp);
            }
        }
        catch (Exception ex)
        {
            if (_running) Log($"Lỗi UDP discovery: {ex.Message}");
        }
    }

    private void HandleUdpScan(string text, EndPoint remoteEp)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;

            if (!root.TryGetProperty("cmd", out var cmdEl) ||
                !string.Equals(cmdEl.GetString(), "SCAN", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string password = root.TryGetProperty("password", out var pwEl)
                ? (pwEl.GetString() ?? string.Empty)
                : string.Empty;

            // Password check: ignore silently if mismatch
            if (!string.Equals(password, _options.Password, StringComparison.Ordinal))
            {
                Log($"Bỏ qua gói SCAN sai mật khẩu từ {remoteEp}");
                return;
            }

            string reqId = root.TryGetProperty("req_id", out var rEl)
                ? (rEl.GetString() ?? string.Empty)
                : string.Empty;

            if (root.TryGetProperty("server_ip", out var sipEl) && !string.IsNullOrWhiteSpace(sipEl.GetString()))
            {
                _serverHost = sipEl.GetString()!;
            }
            if (root.TryGetProperty("server_tcp_port", out var portEl) && portEl.TryGetInt32(out int p) && p > 0)
            {
                _serverTcpPort = p;
            }

            DeviceState snapshot;
            lock (_stateLock) snapshot = _state.Clone();

            var reply = new
            {
                cmd = "SCAN_REPLY",
                req_id = reqId,
                device_id = _options.DeviceId,
                type = _options.Type,
                name = _options.Name,
                hw = false,
                fw_version = "sim-1.0.0",
                power_max_w = _powerMaxW,
                ip = GetLocalIpForRemote(remoteEp),
                state = snapshot
            };

            byte[] replyBytes = JsonHelper.SerializeLineBytes(reply);
            _udpSocket?.SendTo(replyBytes, remoteEp);
            Log($"Phản hồi SCAN_REPLY tới {remoteEp} (khớp mật khẩu)");
        }
        catch
        {
            // Ignore malformed datagrams
        }
    }

    private void RunTcpControlLoop()
    {
        byte[] recvBuf = new byte[4096];

        while (_running)
        {
            Socket? sock = null;
            try
            {
                sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                sock.NoDelay = true;
                sock.Connect(_serverHost, _serverTcpPort);
                _tcpSocket = sock;
                IsTcpConnected = true;

                Log($"Đã kết nối TCP Server {_serverHost}:{_serverTcpPort}");

                // Send HELLO
                DeviceState initSnap;
                lock (_stateLock) initSnap = _state.Clone();

                SendJson(sock, new
                {
                    cmd = "HELLO",
                    device_id = _options.DeviceId,
                    type = _options.Type,
                    name = _options.Name,
                    password = _options.Password,
                    hw = false,
                    fw_version = "sim-1.0.0",
                    power_max_w = _powerMaxW,
                    power_w = PowerCalculator.CalculatePowerW(_options.Type, initSnap, _powerMaxW),
                    state = initSnap
                });

                var rxFramer = new NdjsonLineBuffer();
                var nextHeartbeat = DateTime.UtcNow.AddMilliseconds(_options.HeartbeatIntervalMs);

                while (_running)
                {
                    if (sock.Poll(100_000, SelectMode.SelectRead))
                    {
                        int n = sock.Receive(recvBuf, 0, recvBuf.Length, SocketFlags.None);
                        if (n <= 0) break;

                        rxFramer.Append(recvBuf.AsSpan(0, n));
                        while (rxFramer.TryReadLine(out string line))
                        {
                            if (!string.IsNullOrWhiteSpace(line))
                            {
                                HandleServerLine(sock, line);
                            }
                        }
                    }

                    if (DateTime.UtcNow >= nextHeartbeat)
                    {
                        DeviceState hbSnap;
                        double powerW;
                        lock (_stateLock)
                        {
                            hbSnap = _state.Clone();
                            powerW = PowerCalculator.CalculatePowerW(_options.Type, _state, _powerMaxW);
                        }

                        SendJson(sock, new
                        {
                            cmd = "HEARTBEAT",
                            device_id = _options.DeviceId,
                            power_w = powerW,
                            uptime_sec = (int)(DateTime.UtcNow - _startedUtc).TotalSeconds,
                            state = hbSnap
                        });

                        nextHeartbeat = DateTime.UtcNow.AddMilliseconds(_options.HeartbeatIntervalMs);
                    }
                }
            }
            catch (Exception ex)
            {
                if (_running) Log($"Mất kết nối TCP ({ex.Message}). Thử lại sau 2s...");
            }
            finally
            {
                IsTcpConnected = false;
                CloseSocketSafe(sock);
                _tcpSocket = null;
            }

            if (_running) Thread.Sleep(2000);
        }
    }

    private void HandleServerLine(Socket sock, string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            string cmd = root.TryGetProperty("cmd", out var cmdEl)
                ? (cmdEl.GetString() ?? string.Empty).ToUpperInvariant()
                : string.Empty;

            if (cmd == "SET_STATE")
            {
                string reqId = root.TryGetProperty("req_id", out var rEl)
                    ? (rEl.GetString() ?? string.Empty)
                    : string.Empty;

                if (!root.TryGetProperty("state", out var stEl)) return;
                var incoming = JsonSerializer.Deserialize<DeviceState>(stEl.GetRawText(), JsonHelper.Options);
                if (incoming == null) return;

                DeviceState applied;
                double powerW;
                string err;
                bool ok;

                lock (_stateLock)
                {
                    ok = PowerCalculator.TryValidateAndNormalize(_options.Type, _state, incoming, out applied, out err);
                    if (ok)
                    {
                        _state = applied;
                    }
                    else
                    {
                        applied = _state.Clone();
                    }
                    powerW = PowerCalculator.CalculatePowerW(_options.Type, _state, _powerMaxW);
                }

                SendJson(sock, new
                {
                    cmd = "STATE_ACK",
                    req_id = reqId,
                    device_id = _options.DeviceId,
                    ok,
                    error = ok ? null : err,
                    power_w = powerW,
                    state = applied
                });

                Log($"SET_STATE => {FormatStateSummary(applied, powerW)}");
            }
        }
        catch
        {
            // Ignore malformed line
        }
    }

    private string FormatStateSummary(DeviceState s, double powerW)
    {
        return _options.Type switch
        {
            ProtocolConstants.TypeLight => $"ON={s.On}, Brightness={s.Brightness}%, Color={s.Color}, Power={powerW}W",
            ProtocolConstants.TypeFan => $"ON={s.On}, Speed={s.Speed}, Power={powerW}W",
            ProtocolConstants.TypeAc => $"ON={s.On}, Mode={s.Mode}, Temp={s.TempC}°C, Power={powerW}W",
            ProtocolConstants.TypeOutlet => $"ON={s.On}, Load={s.LoadW}W, Power={powerW}W",
            _ => $"ON={s.On}, Power={powerW}W"
        };
    }

    private static void SendJson(Socket sock, object payload)
    {
        byte[] bytes = JsonHelper.SerializeLineBytes(payload);
        int offset = 0;
        while (offset < bytes.Length)
        {
            int sent = sock.Send(bytes, offset, bytes.Length - offset, SocketFlags.None);
            if (sent <= 0) throw new IOException("Socket closed while sending.");
            offset += sent;
        }
    }

    private static string GetLocalIpForRemote(EndPoint remoteEp)
    {
        try
        {
            if (remoteEp is IPEndPoint ipEp && IPAddress.IsLoopback(ipEp.Address))
            {
                return "127.0.0.1";
            }

            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect(remoteEp);
            return (probe.LocalEndPoint as IPEndPoint)?.Address.ToString() ?? "127.0.0.1";
        }
        catch
        {
            return "127.0.0.1";
        }
    }

    private static Socket BindDiscoverySocket(int basePort, out int boundPort)
    {
        var candidates = new List<int> { basePort };
        for (int offset = 10; offset <= 19; offset++)
        {
            candidates.Add(basePort + offset);
        }

        foreach (int port in candidates)
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                s.ExclusiveAddressUse = true;
                s.Bind(new IPEndPoint(IPAddress.Any, port));
                boundPort = port;
                return s;
            }
            catch (SocketException)
            {
                s.Dispose();
            }
        }

        // Last resort: shared ReuseAddress on basePort
        var fallback = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        fallback.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        fallback.Bind(new IPEndPoint(IPAddress.Any, basePort));
        boundPort = basePort;
        return fallback;
    }

    private static void CloseSocketSafe(Socket? s)
    {
        if (s == null) return;
        try { s.Shutdown(SocketShutdown.Both); } catch { }
        try { s.Close(); } catch { }
        try { s.Dispose(); } catch { }
    }

    private void Log(string msg)
    {
        if (_options.Verbose)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}][{_options.DeviceId}/{_options.Type}] {msg}");
        }
    }
}
