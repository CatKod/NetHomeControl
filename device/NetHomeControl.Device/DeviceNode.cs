using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace NetHomeControl.Device;

/// <summary>
/// Simulated NetHomeControl device node (LIGHT, FAN, or AC).
/// Implements:
/// - Password-authenticated UDP SCAN / SCAN_REPLY
/// - Persistent TCP 50001 session with HELLO / HELLO_ACK, periodic HEARTBEAT, and SET_STATE / STATE_ACK
/// - Automatic TCP reconnection preserving current device state
/// </summary>
public sealed class DeviceNode : IDisposable
{
    private readonly DeviceNodeConfig _config;
    private readonly object _stateLock = new();
    private readonly DateTime _startedUtc = DateTime.UtcNow;
    private readonly bool _ownsUdpBus;
    private readonly UdpDiscoveryBus? _udpBus;

    private DeviceState _state;
    private double _powerMaxW;
    private string _serverHost;
    private int _serverTcpPort;
    private volatile bool _running;
    private volatile bool _forceReconnect;

    private Thread? _tcpThread;
    private Socket? _tcpSocket;

    public string DeviceId => _config.DeviceId;
    public string Type => _config.Type;
    public string Name => _config.Name;
    public double PowerMaxW => _powerMaxW;
    public bool IsTcpConnected { get; private set; }
    public bool IsAuthenticated { get; private set; }
    public long? LastServerTime { get; private set; }
    public string? LastError { get; private set; }

    public DeviceState CurrentState
    {
        get { lock (_stateLock) return _state.Clone(); }
    }

    public double CurrentPowerW
    {
        get { lock (_stateLock) return DeviceStateRules.CalculatePowerW(_config.Type, _state, _powerMaxW); }
    }

    public string PeripheralSummary
    {
        get
        {
            lock (_stateLock)
            {
                double power = DeviceStateRules.CalculatePowerW(_config.Type, _state, _powerMaxW);
                return PeripheralRenderer.DescribePeripheralState(_config.Type, _state, power, IsAuthenticated);
            }
        }
    }

    public DeviceNode(DeviceNodeConfig config, UdpDiscoveryBus? sharedUdpBus = null)
    {
        if (!DeviceStateRules.IsSupportedType(config.Type))
        {
            throw new ArgumentException($"Loại thiết bị không hợp lệ: '{config.Type}'. Chỉ hỗ trợ LIGHT, FAN, AC.", nameof(config));
        }

        _config = config;
        _config.Type = config.Type.ToUpperInvariant();
        _state = DeviceStateRules.CreateDefaultState(_config.Type);
        _powerMaxW = config.PowerMaxWOverride is > 0
            ? config.PowerMaxWOverride.Value
            : DeviceStateRules.GetDefaultMaxPowerW(_config.Type);
        _serverHost = config.ServerHost;
        _serverTcpPort = config.ServerTcpPort;

        if (sharedUdpBus != null)
        {
            _udpBus = sharedUdpBus;
            _ownsUdpBus = false;
        }
        else
        {
            _udpBus = new UdpDiscoveryBus(config.DiscoveryUdpPort, Log);
            _ownsUdpBus = true;
        }
        _udpBus.RegisterNode(this);
    }

    public void Start()
    {
        if (_running) return;
        _running = true;

        if (_ownsUdpBus)
        {
            _udpBus?.Start();
        }

        _tcpThread = new Thread(RunTcpLoop)
        {
            Name = $"DeviceTCP-{_config.DeviceId}",
            IsBackground = true
        };
        _tcpThread.Start();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        CloseSocketSafe(_tcpSocket);
        _tcpThread?.Join(1500);

        if (_ownsUdpBus)
        {
            _udpBus?.Stop();
        }
    }

    public void Dispose() => Stop();

    public void SimulateDisconnect()
    {
        _forceReconnect = true;
        CloseSocketSafe(_tcpSocket);
    }

    public bool TryApplyLocalState(DeviceState requested, out string error)
    {
        lock (_stateLock)
        {
            if (!DeviceStateRules.TryValidateAndApply(_config.Type, _state, requested, out var next, out error))
            {
                return false;
            }
            _state = next;
            double powerW = DeviceStateRules.CalculatePowerW(_config.Type, _state, _powerMaxW);
            Log($"Cập nhật cục bộ => {PeripheralRenderer.DescribePeripheralState(_config.Type, _state, powerW, IsAuthenticated)}");
            return true;
        }
    }

    internal byte[]? HandleUdpScan(
        string reqId,
        string password,
        string? serverIp,
        int? serverTcpPort,
        string localIp,
        EndPoint remoteEp)
    {
        if (!string.Equals(password, _config.Password, StringComparison.Ordinal))
        {
            Log($"Bỏ qua gói SCAN sai mật khẩu từ {remoteEp}");
            return null;
        }

        bool endpointChanged = false;
        if (!string.IsNullOrWhiteSpace(serverIp) && !string.Equals(_serverHost, serverIp, StringComparison.OrdinalIgnoreCase))
        {
            _serverHost = serverIp;
            endpointChanged = true;
        }
        if (serverTcpPort is > 0 && _serverTcpPort != serverTcpPort.Value)
        {
            _serverTcpPort = serverTcpPort.Value;
            endpointChanged = true;
        }

        if (endpointChanged && IsTcpConnected)
        {
            Log($"Cập nhật địa chỉ Server từ SCAN => {_serverHost}:{_serverTcpPort}, kết nối lại TCP...");
            SimulateDisconnect();
        }

        DeviceState snap;
        lock (_stateLock) snap = _state.Clone();

        var reply = new
        {
            cmd = "SCAN_REPLY",
            req_id = reqId,
            device_id = _config.DeviceId,
            type = _config.Type,
            name = _config.Name,
            hw = _config.Hardware,
            fw_version = _config.FirmwareVersion,
            power_max_w = _powerMaxW,
            ip = localIp,
            state = snap
        };

        Log($"Phản hồi SCAN_REPLY tới {remoteEp} (req_id={reqId})");
        return DeviceJson.SerializeNdjson(reply);
    }

    private void RunTcpLoop()
    {
        byte[] rxBuf = new byte[4096];

        while (_running)
        {
            Socket? sock = null;
            _forceReconnect = false;
            try
            {
                sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
                {
                    NoDelay = true
                };
                sock.Connect(_serverHost, _serverTcpPort);
                _tcpSocket = sock;
                IsTcpConnected = true;
                IsAuthenticated = false;
                LastError = null;

                Log($"Đã kết nối TCP Server {_serverHost}:{_serverTcpPort}");
                SendHello(sock);

                var framer = new NdjsonFramer();
                var nextHeartbeat = DateTime.UtcNow.AddMilliseconds(_config.HeartbeatIntervalMs);

                while (_running && !_forceReconnect)
                {
                    if (sock.Poll(100_000, SelectMode.SelectRead))
                    {
                        int n = sock.Receive(rxBuf, 0, rxBuf.Length, SocketFlags.None);
                        if (n <= 0) break;

                        framer.Append(rxBuf.AsSpan(0, n));
                        while (framer.TryReadLine(out string line))
                        {
                            if (!string.IsNullOrWhiteSpace(line))
                            {
                                if (!HandleServerLine(sock, line))
                                {
                                    _forceReconnect = true;
                                    break;
                                }
                            }
                        }
                    }

                    if (DateTime.UtcNow >= nextHeartbeat && IsAuthenticated)
                    {
                        SendHeartbeat(sock);
                        nextHeartbeat = DateTime.UtcNow.AddMilliseconds(_config.HeartbeatIntervalMs);
                    }
                }
            }
            catch (Exception ex)
            {
                if (_running)
                {
                    LastError = ex.Message;
                    Log($"Mất kết nối TCP ({ex.Message}). Thử lại sau {_config.ReconnectDelayMs}ms...");
                }
            }
            finally
            {
                IsTcpConnected = false;
                IsAuthenticated = false;
                CloseSocketSafe(sock);
                _tcpSocket = null;
            }

            if (_running)
            {
                Thread.Sleep(_config.ReconnectDelayMs);
            }
        }
    }

    private void SendHello(Socket sock)
    {
        DeviceState snap;
        double powerW;
        lock (_stateLock)
        {
            snap = _state.Clone();
            powerW = DeviceStateRules.CalculatePowerW(_config.Type, _state, _powerMaxW);
        }

        SendJson(sock, new
        {
            cmd = "HELLO",
            device_id = _config.DeviceId,
            type = _config.Type,
            name = _config.Name,
            password = _config.Password,
            hw = _config.Hardware,
            fw_version = _config.FirmwareVersion,
            power_max_w = _powerMaxW,
            power_w = powerW,
            state = snap
        });
    }

    private void SendHeartbeat(Socket sock)
    {
        DeviceState snap;
        double powerW;
        lock (_stateLock)
        {
            snap = _state.Clone();
            powerW = DeviceStateRules.CalculatePowerW(_config.Type, _state, _powerMaxW);
        }

        SendJson(sock, new
        {
            cmd = "HEARTBEAT",
            device_id = _config.DeviceId,
            power_w = powerW,
            uptime_sec = (int)(DateTime.UtcNow - _startedUtc).TotalSeconds,
            state = snap
        });
    }

    private bool HandleServerLine(Socket sock, string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            string cmd = root.TryGetProperty("cmd", out var cmdEl)
                ? (cmdEl.GetString() ?? string.Empty).ToUpperInvariant()
                : string.Empty;

            switch (cmd)
            {
                case "HELLO_ACK":
                {
                    bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                    if (!ok)
                    {
                        string err = root.TryGetProperty("error", out var errEl)
                            ? (errEl.GetString() ?? "Xác thực HELLO thất bại.")
                            : "Xác thực HELLO thất bại.";
                        LastError = err;
                        IsAuthenticated = false;
                        Log($"HELLO_ACK bị từ chối: {err}");
                        return false;
                    }

                    IsAuthenticated = true;
                    LastServerTime = root.TryGetProperty("server_time", out var stEl) && stEl.TryGetInt64(out long ts)
                        ? ts
                        : null;
                    Log($"HELLO_ACK thành công (server_time={LastServerTime?.ToString() ?? "-"})");
                    return true;
                }

                case "SET_STATE":
                {
                    string reqId = root.TryGetProperty("req_id", out var rEl) ? (rEl.GetString() ?? string.Empty) : string.Empty;
                    DeviceState? incoming = null;
                    if (root.TryGetProperty("state", out var stEl))
                    {
                        incoming = JsonSerializer.Deserialize<DeviceState>(stEl.GetRawText(), DeviceJson.Options);
                    }

                    if (incoming == null)
                    {
                        DeviceState snap;
                        double powerW;
                        lock (_stateLock)
                        {
                            snap = _state.Clone();
                            powerW = DeviceStateRules.CalculatePowerW(_config.Type, _state, _powerMaxW);
                        }

                        SendJson(sock, new
                        {
                            cmd = "STATE_ACK",
                            req_id = reqId,
                            device_id = _config.DeviceId,
                            ok = false,
                            error = "Thiếu hoặc sai định dạng trường state.",
                            power_w = powerW,
                            state = snap
                        });
                        return true;
                    }

                    DeviceState applied;
                    double outPowerW;
                    string err;
                    bool ok;

                    lock (_stateLock)
                    {
                        ok = DeviceStateRules.TryValidateAndApply(_config.Type, _state, incoming, out applied, out err);
                        if (ok)
                        {
                            _state = applied;
                        }
                        else
                        {
                            applied = _state.Clone();
                        }
                        outPowerW = DeviceStateRules.CalculatePowerW(_config.Type, _state, _powerMaxW);
                    }

                    SendJson(sock, new
                    {
                        cmd = "STATE_ACK",
                        req_id = reqId,
                        device_id = _config.DeviceId,
                        ok,
                        error = ok ? null : err,
                        power_w = outPowerW,
                        state = applied
                    });

                    Log(ok
                        ? $"SET_STATE [{reqId}] => {PeripheralRenderer.DescribePeripheralState(_config.Type, applied, outPowerW, IsAuthenticated)}"
                        : $"SET_STATE [{reqId}] TỪ CHỐI: {err}");
                    return true;
                }

                default:
                    return true;
            }
        }
        catch (Exception ex)
        {
            Log($"Lỗi phân tích bản tin từ Server: {ex.Message}");
            return true;
        }
    }

    private static void SendJson(Socket sock, object payload)
    {
        byte[] bytes = DeviceJson.SerializeNdjson(payload);
        int offset = 0;
        while (offset < bytes.Length)
        {
            int sent = sock.Send(bytes, offset, bytes.Length - offset, SocketFlags.None);
            if (sent <= 0) throw new IOException("Socket closed while sending.");
            offset += sent;
        }
    }

    private static void CloseSocketSafe(Socket? s)
    {
        if (s == null) return;
        try { s.Shutdown(SocketShutdown.Both); } catch { }
        try { s.Close(); } catch { }
        try { s.Dispose(); } catch { }
    }

    private void Log(string message)
    {
        if (_config.Verbose)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}][{_config.DeviceId}/{_config.Type}] {message}");
        }
    }
}
