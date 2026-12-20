using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace NetHomeControl.Device;

/// <summary>
/// Shared UDP Discovery listener on port 50000 (with multicast 239.255.50.50 and
/// fallback ports 50010..50019 when multiple separate processes run on one host).
/// Hosting all in-process devices on one listener guarantees that every simulated node
/// receives LAN broadcast packets on port 50000 even when running together.
/// </summary>
public sealed class UdpDiscoveryBus : IDisposable
{
    private readonly int _requestedPort;
    private readonly List<DeviceNode> _nodes = new();
    private readonly object _nodesLock = new();
    private readonly Action<string>? _logger;

    private Socket? _udpSocket;
    private Thread? _thread;
    private volatile bool _running;

    public int BoundPort { get; private set; }

    public UdpDiscoveryBus(int discoveryUdpPort = ProtocolDefaults.DiscoveryUdpPort, Action<string>? logger = null)
    {
        _requestedPort = discoveryUdpPort;
        _logger = logger;
    }

    public void RegisterNode(DeviceNode node)
    {
        lock (_nodesLock)
        {
            if (!_nodes.Contains(node))
            {
                _nodes.Add(node);
            }
        }
    }

    public void Start()
    {
        if (_running) return;
        _udpSocket = BindDiscoverySocket(_requestedPort, out int boundPort);
        BoundPort = boundPort;

        try
        {
            var mcast = IPAddress.Parse(ProtocolDefaults.DiscoveryMulticastGroup);
            _udpSocket.SetSocketOption(
                SocketOptionLevel.IP,
                SocketOptionName.AddMembership,
                new MulticastOption(mcast, IPAddress.Any));
        }
        catch
        {
            // Multicast membership is best-effort on interfaces without multicast support
        }

        _running = true;
        _thread = new Thread(RunLoop)
        {
            Name = $"DeviceUDP-{BoundPort}",
            IsBackground = true
        };
        _thread.Start();
        _logger?.Invoke($"[UDP] Đang lắng nghe SCAN trên cổng {BoundPort} (Broadcast + Multicast {ProtocolDefaults.DiscoveryMulticastGroup})");
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        CloseSocketSafe(_udpSocket);
        _thread?.Join(1500);
        _udpSocket = null;
    }

    public void Dispose() => Stop();

    private void RunLoop()
    {
        byte[] buffer = new byte[4096];
        while (_running && _udpSocket != null)
        {
            try
            {
                if (!_udpSocket.Poll(200_000, SelectMode.SelectRead))
                {
                    continue;
                }

                EndPoint remoteEp = new IPEndPoint(IPAddress.Any, 0);
                int received = _udpSocket.ReceiveFrom(buffer, ref remoteEp);
                if (received <= 0) continue;

                string text = Encoding.UTF8.GetString(buffer, 0, received).Trim();
                DispatchScanDatagram(text, remoteEp);
            }
            catch (SocketException)
            {
                if (!_running) break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (_running) _logger?.Invoke($"[UDP] Lỗi nhận gói: {ex.Message}");
            }
        }
    }

    private void DispatchScanDatagram(string text, EndPoint remoteEp)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch
        {
            return;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (!root.TryGetProperty("cmd", out var cmdEl) ||
                !string.Equals(cmdEl.GetString(), "SCAN", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string reqId = root.TryGetProperty("req_id", out var rEl) ? (rEl.GetString() ?? string.Empty) : string.Empty;
            string password = root.TryGetProperty("password", out var pwEl) ? (pwEl.GetString() ?? string.Empty) : string.Empty;
            string? serverIp = root.TryGetProperty("server_ip", out var sipEl) ? sipEl.GetString() : null;
            int? serverPort = root.TryGetProperty("server_tcp_port", out var spEl) && spEl.TryGetInt32(out int p) && p > 0 ? p : null;

            List<DeviceNode> snapshot;
            lock (_nodesLock)
            {
                snapshot = _nodes.ToList();
            }

            string localIp = GetLocalIpForRemote(remoteEp);
            foreach (var node in snapshot)
            {
                byte[]? reply = node.HandleUdpScan(reqId, password, serverIp, serverPort, localIp, remoteEp);
                if (reply != null && _udpSocket != null)
                {
                    try
                    {
                        _udpSocket.SendTo(reply, remoteEp);
                    }
                    catch (Exception ex)
                    {
                        _logger?.Invoke($"[UDP] Không thể gửi SCAN_REPLY cho {node.DeviceId}: {ex.Message}");
                    }
                }
            }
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
            var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                sock.ExclusiveAddressUse = true;
                sock.Bind(new IPEndPoint(IPAddress.Any, port));
                boundPort = port;
                return sock;
            }
            catch (SocketException)
            {
                sock.Dispose();
            }
        }

        var fallback = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        fallback.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        fallback.Bind(new IPEndPoint(IPAddress.Any, basePort));
        boundPort = basePort;
        return fallback;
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

    private static void CloseSocketSafe(Socket? s)
    {
        if (s == null) return;
        try { s.Shutdown(SocketShutdown.Both); } catch { }
        try { s.Close(); } catch { }
        try { s.Dispose(); } catch { }
    }
}
