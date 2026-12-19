using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using NetHomeControl.Shared;

namespace NetHomeControl.Server;

public sealed class NetHomeServerOptions
{
    public int DiscoveryUdpPort { get; set; } = ProtocolConstants.DefaultDiscoveryUdpPort;
    public int DeviceTcpPort { get; set; } = ProtocolConstants.DefaultDeviceTcpPort;
    public int ClientTcpPort { get; set; } = ProtocolConstants.DefaultClientTcpPort;
    public string DevicePassword { get; set; } = ProtocolConstants.DefaultDevicePassword;
    public string DataFilePath { get; set; } = Path.Combine(AppContext.BaseDirectory, "data", "nethome_data.json");
    public bool SeedDefaultData { get; set; } = true;
    public int OfflineTimeoutSec { get; set; } = ProtocolConstants.DeviceOfflineTimeoutSec;
    public string? AdvertisedServerIp { get; set; }
}

internal enum PeerRole
{
    Device,
    Client
}

internal sealed class TcpPeerConnection
{
    private readonly object _sendLock = new();
    private readonly Queue<byte[]> _sendQueue = new();
    private byte[]? _currentSendBuffer;
    private int _currentSendOffset;

    public Socket Socket { get; }
    public PeerRole Role { get; }
    public string RemoteIp { get; }
    public NdjsonLineBuffer RxBuffer { get; } = new();
    public string? DeviceId { get; set; }
    public bool Authenticated { get; set; }
    public bool Closed { get; set; }

    public TcpPeerConnection(Socket socket, PeerRole role)
    {
        Socket = socket;
        Role = role;
        RemoteIp = (socket.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";
    }

    public bool HasPendingWrites
    {
        get
        {
            lock (_sendLock)
            {
                return _currentSendBuffer != null || _sendQueue.Count > 0;
            }
        }
    }

    public void EnqueueJson(object payload)
    {
        byte[] bytes = JsonHelper.SerializeLineBytes(payload);
        lock (_sendLock)
        {
            _sendQueue.Enqueue(bytes);
        }
    }

    /// <summary>
    /// Performs non-blocking write flush for Socket.Select write-readiness events.
    /// Returns false if socket errored and should be closed.
    /// </summary>
    public bool FlushNonBlocking()
    {
        lock (_sendLock)
        {
            while (true)
            {
                if (_currentSendBuffer == null)
                {
                    if (_sendQueue.Count == 0) return true;
                    _currentSendBuffer = _sendQueue.Dequeue();
                    _currentSendOffset = 0;
                }

                try
                {
                    int remaining = _currentSendBuffer.Length - _currentSendOffset;
                    int sent = Socket.Send(_currentSendBuffer, _currentSendOffset, remaining, SocketFlags.None);
                    if (sent <= 0) return false;

                    _currentSendOffset += sent;
                    if (_currentSendOffset >= _currentSendBuffer.Length)
                    {
                        _currentSendBuffer = null;
                        _currentSendOffset = 0;
                    }
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock)
                {
                    // Kernel send buffer full; Socket.Select will wake us up when writable again.
                    return true;
                }
                catch (SocketException)
                {
                    return false;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
            }
        }
    }
}

/// <summary>
/// Central Server using:
/// 1) I/O Multiplexing via Socket.Select() on non-blocking TCP listener and peer sockets.
/// 2) Dedicated background Thread for operating-hours accumulation, heartbeat timeouts, and persistence.
/// 3) Worker Threads for UDP Broadcast discovery so the Select loop never blocks.
/// </summary>
public sealed class NetHomeServer : IDisposable
{
    private readonly NetHomeServerOptions _options;
    private readonly ServerStorage _storage;
    private readonly object _peersLock = new();
    private readonly Dictionary<Socket, TcpPeerConnection> _peers = new();
    private readonly Dictionary<string, TcpPeerConnection> _deviceSockets = new(StringComparer.OrdinalIgnoreCase);

    private Socket? _deviceListener;
    private Socket? _clientListener;
    private Thread? _multiplexThread;
    private Thread? _housekeepingThread;
    private volatile bool _running;
    private readonly DateTime _startedUtc = DateTime.UtcNow;

    public int BoundDeviceTcpPort { get; private set; }
    public int BoundClientTcpPort { get; private set; }
    public ServerStorage Storage => _storage;

    public NetHomeServer(NetHomeServerOptions options)
    {
        _options = options;
        _storage = new ServerStorage(options.DataFilePath, options.SeedDefaultData);
    }

    public void Start()
    {
        if (_running) return;

        _deviceListener = CreateNonBlockingListener(_options.DeviceTcpPort);
        _clientListener = CreateNonBlockingListener(_options.ClientTcpPort);

        BoundDeviceTcpPort = ((IPEndPoint)_deviceListener.LocalEndPoint!).Port;
        BoundClientTcpPort = ((IPEndPoint)_clientListener.LocalEndPoint!).Port;

        _running = true;

        _multiplexThread = new Thread(RunSelectMultiplexLoop)
        {
            Name = "NetHome-SelectLoop",
            IsBackground = true
        };
        _multiplexThread.Start();

        _housekeepingThread = new Thread(RunHousekeepingLoop)
        {
            Name = "NetHome-Housekeeping",
            IsBackground = true
        };
        _housekeepingThread.Start();
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;

        _multiplexThread?.Join(2000);
        _housekeepingThread?.Join(2000);

        CloseSocketSafe(_deviceListener);
        CloseSocketSafe(_clientListener);

        lock (_peersLock)
        {
            foreach (var peer in _peers.Values)
            {
                CloseSocketSafe(peer.Socket);
            }
            _peers.Clear();
            _deviceSockets.Clear();
        }

        _storage.SaveNow();
    }

    public void Dispose() => Stop();

    private static Socket CreateNonBlockingListener(int port)
    {
        var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Blocking = false;
        listener.Bind(new IPEndPoint(IPAddress.Any, port));
        listener.Listen(64);
        return listener;
    }

    private void RunSelectMultiplexLoop()
    {
        byte[] recvBuffer = new byte[4096];
        var readList = new List<Socket>(64);
        var writeList = new List<Socket>(64);
        var errorList = new List<Socket>(64);

        while (_running)
        {
            readList.Clear();
            writeList.Clear();
            errorList.Clear();

            if (_deviceListener != null) readList.Add(_deviceListener);
            if (_clientListener != null) readList.Add(_clientListener);

            lock (_peersLock)
            {
                foreach (var peer in _peers.Values)
                {
                    if (peer.Closed) continue;
                    readList.Add(peer.Socket);
                    errorList.Add(peer.Socket);
                    if (peer.HasPendingWrites)
                    {
                        writeList.Add(peer.Socket);
                    }
                }
            }

            if (readList.Count == 0 && writeList.Count == 0)
            {
                Thread.Sleep(25);
                continue;
            }

            try
            {
                // I/O Multiplexing: single thread monitors all listeners + devices + clients
                Socket.Select(readList, writeList, errorList, 50_000); // 50ms
            }
            catch (SocketException)
            {
                continue;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            // 1. Handle error sockets
            foreach (var sock in errorList)
            {
                DisconnectSocket(sock);
            }

            // 2. Handle readable sockets (Accept or Recv)
            foreach (var sock in readList)
            {
                if (sock == _deviceListener)
                {
                    AcceptPending(sock, PeerRole.Device);
                }
                else if (sock == _clientListener)
                {
                    AcceptPending(sock, PeerRole.Client);
                }
                else
                {
                    HandleReadablePeer(sock, recvBuffer);
                }
            }

            // 3. Handle writable sockets (non-blocking flush)
            foreach (var sock in writeList)
            {
                TcpPeerConnection? peer;
                lock (_peersLock)
                {
                    _peers.TryGetValue(sock, out peer);
                }
                if (peer == null || peer.Closed) continue;

                if (!peer.FlushNonBlocking())
                {
                    DisconnectSocket(sock);
                }
            }
        }
    }

    private void AcceptPending(Socket listener, PeerRole role)
    {
        while (true)
        {
            Socket accepted;
            try
            {
                accepted = listener.Accept();
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock)
            {
                break;
            }
            catch
            {
                break;
            }

            accepted.Blocking = false;
            accepted.NoDelay = true;
            var peer = new TcpPeerConnection(accepted, role);
            lock (_peersLock)
            {
                _peers[accepted] = peer;
            }

            Console.WriteLine($"[TCP:{role}] Kết nối mới từ {peer.RemoteIp}");
        }
    }

    private void HandleReadablePeer(Socket sock, byte[] recvBuffer)
    {
        TcpPeerConnection? peer;
        lock (_peersLock)
        {
            _peers.TryGetValue(sock, out peer);
        }
        if (peer == null || peer.Closed) return;

        while (true)
        {
            int bytesRead;
            try
            {
                bytesRead = sock.Receive(recvBuffer, 0, recvBuffer.Length, SocketFlags.None);
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock)
            {
                break;
            }
            catch
            {
                DisconnectSocket(sock);
                return;
            }

            if (bytesRead == 0)
            {
                DisconnectSocket(sock);
                return;
            }

            try
            {
                peer.RxBuffer.Append(recvBuffer.AsSpan(0, bytesRead));
                while (peer.RxBuffer.TryReadLine(out string line))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    ProcessIncomingLine(peer, line);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TCP:{peer.Role}] Lỗi khung dữ liệu từ {peer.RemoteIp}: {ex.Message}");
                DisconnectSocket(sock);
                return;
            }
        }
    }

    private void DisconnectSocket(Socket sock)
    {
        TcpPeerConnection? peer;
        lock (_peersLock)
        {
            if (!_peers.Remove(sock, out peer)) return;
            peer.Closed = true;
            if (peer.Role == PeerRole.Device && !string.IsNullOrEmpty(peer.DeviceId))
            {
                if (_deviceSockets.TryGetValue(peer.DeviceId, out var current) && current == peer)
                {
                    _deviceSockets.Remove(peer.DeviceId);
                }
            }
        }

        CloseSocketSafe(sock);

        if (peer.Role == PeerRole.Device && !string.IsNullOrEmpty(peer.DeviceId))
        {
            _storage.MarkDeviceOffline(peer.DeviceId);
            Console.WriteLine($"[Device] Ngắt kết nối: {peer.DeviceId} ({peer.RemoteIp})");
        }
        else
        {
            Console.WriteLine($"[Client] Ngắt kết nối: {peer.RemoteIp}");
        }
    }

    private void ProcessIncomingLine(TcpPeerConnection peer, string line)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(line);
        }
        catch
        {
            peer.EnqueueJson(new { cmd = "ERROR", ok = false, error = "JSON không hợp lệ." });
            return;
        }

        using (doc)
        {
            var root = doc.RootElement;
            string cmd = root.TryGetProperty("cmd", out var cmdEl)
                ? (cmdEl.GetString() ?? string.Empty).ToUpperInvariant()
                : string.Empty;

            if (peer.Role == PeerRole.Device)
            {
                HandleDeviceMessage(peer, cmd, root);
            }
            else
            {
                HandleClientMessage(peer, cmd, root);
            }
        }
    }

    // ---------------- Device Protocol (TCP 50001) ----------------

    private void HandleDeviceMessage(TcpPeerConnection peer, string cmd, JsonElement root)
    {
        switch (cmd)
        {
            case "HELLO":
            {
                string password = GetString(root, "password");
                string deviceId = GetString(root, "device_id");
                if (string.IsNullOrWhiteSpace(deviceId))
                {
                    peer.EnqueueJson(new { cmd = "HELLO_ACK", ok = false, error = "Thiếu device_id." });
                    return;
                }

                if (!string.Equals(password, _options.DevicePassword, StringComparison.Ordinal))
                {
                    peer.EnqueueJson(new { cmd = "HELLO_ACK", ok = false, error = "Sai mật khẩu thiết bị." });
                    return;
                }

                peer.DeviceId = deviceId;
                peer.Authenticated = true;

                lock (_peersLock)
                {
                    _deviceSockets[deviceId] = peer;
                }

                DeviceState? state = TryDeserializeState(root);
                string devType = GetString(root, "type");
                string devName = GetString(root, "name");
                bool? hw = root.TryGetProperty("hw", out var hwEl) ? hwEl.ValueKind == JsonValueKind.True : null;
                string? fw = root.TryGetProperty("fw_version", out var fwEl) ? fwEl.GetString() : null;
                double? powerMax = root.TryGetProperty("power_max_w", out var pmEl) && pmEl.TryGetDouble(out double pm) ? pm : null;
                double? powerW = root.TryGetProperty("power_w", out var pwEl) && pwEl.TryGetDouble(out double pw) ? pw : null;

                _storage.CacheHelloMetadata(deviceId, devType, devName, peer.RemoteIp, state, hw, fw, powerMax);
                _storage.UpdateDeviceLiveTelemetry(deviceId, peer.RemoteIp, state, powerW, hw, fw, powerMax);
                Console.WriteLine($"[Device] HELLO thành công: {deviceId} ({peer.RemoteIp})");

                peer.EnqueueJson(new
                {
                    cmd = "HELLO_ACK",
                    ok = true,
                    server_time = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                });
                break;
            }

            case "HEARTBEAT":
            case "STATE_ACK":
            {
                string deviceId = peer.DeviceId ?? GetString(root, "device_id");
                if (string.IsNullOrWhiteSpace(deviceId)) return;

                DeviceState? state = TryDeserializeState(root);
                double? powerW = root.TryGetProperty("power_w", out var pwEl) && pwEl.TryGetDouble(out double pw) ? pw : null;
                _storage.UpdateDeviceLiveTelemetry(deviceId, peer.RemoteIp, state, powerW);
                break;
            }
        }
    }

    // ---------------- Client Protocol (TCP 50003) ----------------

    private void HandleClientMessage(TcpPeerConnection peer, string cmd, JsonElement root)
    {
        string reqId = GetString(root, "req_id");

        switch (cmd)
        {
            case "SERVER_STATUS":
            {
                int connectedDevices;
                int connectedClients;
                lock (_peersLock)
                {
                    connectedDevices = _deviceSockets.Count;
                    connectedClients = _peers.Values.Count(p => p.Role == PeerRole.Client && !p.Closed);
                }

                peer.EnqueueJson(new
                {
                    cmd = "SERVER_STATUS_ACK",
                    req_id = reqId,
                    ok = true,
                    data = new
                    {
                        uptime_sec = (int)(DateTime.UtcNow - _startedUtc).TotalSeconds,
                        connected_devices = connectedDevices,
                        connected_clients = connectedClients,
                        udp_port = _options.DiscoveryUdpPort,
                        device_tcp_port = BoundDeviceTcpPort,
                        client_tcp_port = BoundClientTcpPort
                    }
                });
                break;
            }

            case "HOUSE_LIST":
                peer.EnqueueJson(new { cmd = "HOUSE_LIST_ACK", req_id = reqId, ok = true, data = _storage.ListHouses() });
                break;

            case "HOUSE_CREATE":
            {
                string name = GetString(root, "name");
                string address = GetString(root, "address");
                if (string.IsNullOrWhiteSpace(name))
                {
                    SendClientError(peer, "HOUSE_CREATE_ACK", reqId, "Tên căn nhà không được để trống.");
                    return;
                }
                var house = _storage.CreateHouse(name, address);
                peer.EnqueueJson(new { cmd = "HOUSE_CREATE_ACK", req_id = reqId, ok = true, data = house });
                break;
            }

            case "HOUSE_UPDATE":
            {
                string id = GetString(root, "house_id");
                string name = GetString(root, "name");
                string address = GetString(root, "address");
                if (!_storage.UpdateHouse(id, name, address, out var updated))
                {
                    SendClientError(peer, "HOUSE_UPDATE_ACK", reqId, "Không tìm thấy căn nhà.");
                    return;
                }
                peer.EnqueueJson(new { cmd = "HOUSE_UPDATE_ACK", req_id = reqId, ok = true, data = updated });
                break;
            }

            case "HOUSE_DELETE":
            {
                string id = GetString(root, "house_id");
                bool ok = _storage.DeleteHouse(id);
                peer.EnqueueJson(new { cmd = "HOUSE_DELETE_ACK", req_id = reqId, ok, error = ok ? null : "Không tìm thấy căn nhà." });
                break;
            }

            case "ROOM_LIST":
            {
                string houseId = GetString(root, "house_id");
                peer.EnqueueJson(new { cmd = "ROOM_LIST_ACK", req_id = reqId, ok = true, data = _storage.ListRooms(houseId) });
                break;
            }

            case "ROOM_CREATE":
            {
                string houseId = GetString(root, "house_id");
                string name = GetString(root, "name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    SendClientError(peer, "ROOM_CREATE_ACK", reqId, "Tên phòng không được để trống.");
                    return;
                }
                if (!_storage.CreateRoom(houseId, name, out var created, out string err))
                {
                    SendClientError(peer, "ROOM_CREATE_ACK", reqId, err);
                    return;
                }
                peer.EnqueueJson(new { cmd = "ROOM_CREATE_ACK", req_id = reqId, ok = true, data = created });
                break;
            }

            case "ROOM_UPDATE":
            {
                string roomId = GetString(root, "room_id");
                string name = GetString(root, "name");
                if (!_storage.UpdateRoom(roomId, name, out var updated))
                {
                    SendClientError(peer, "ROOM_UPDATE_ACK", reqId, "Không tìm thấy phòng.");
                    return;
                }
                peer.EnqueueJson(new { cmd = "ROOM_UPDATE_ACK", req_id = reqId, ok = true, data = updated });
                break;
            }

            case "ROOM_DELETE":
            {
                string roomId = GetString(root, "room_id");
                bool ok = _storage.DeleteRoom(roomId);
                peer.EnqueueJson(new { cmd = "ROOM_DELETE_ACK", req_id = reqId, ok, error = ok ? null : "Không tìm thấy phòng." });
                break;
            }

            case "SCAN_DEVICES":
            {
                string password = GetString(root, "password");
                if (string.IsNullOrEmpty(password)) password = _options.DevicePassword;
                int timeoutMs = root.TryGetProperty("timeout_ms", out var tEl) && tEl.TryGetInt32(out int t)
                    ? t
                    : ProtocolConstants.DefaultScanTimeoutMs;

                // Execute UDP broadcast scan on a worker thread so the Socket.Select loop remains non-blocking
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        var found = UdpDiscoveryService.ScanDevices(
                            _options.DiscoveryUdpPort,
                            BoundDeviceTcpPort,
                            password,
                            timeoutMs,
                            _options.AdvertisedServerIp);

                        var annotated = _storage.RecordScanResults(found);
                        var newOnly = annotated.Where(d => d.IsNew).ToList();

                        peer.EnqueueJson(new
                        {
                            cmd = "SCAN_DEVICES_ACK",
                            req_id = reqId,
                            ok = true,
                            data = new
                            {
                                new_devices = newOnly,
                                all_discovered = annotated
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        SendClientError(peer, "SCAN_DEVICES_ACK", reqId, $"Lỗi khi quét UDP: {ex.Message}");
                    }
                });
                break;
            }

            case "DEVICE_ADD":
            {
                string roomId = GetString(root, "room_id");
                string deviceId = GetString(root, "device_id");
                string? name = root.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                string? type = root.TryGetProperty("type", out var tEl) ? tEl.GetString() : null;

                if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(deviceId))
                {
                    SendClientError(peer, "DEVICE_ADD_ACK", reqId, "Cần cung cấp room_id và device_id.");
                    return;
                }

                if (!_storage.AddDevice(roomId, deviceId, name, type, out var added, out string err))
                {
                    SendClientError(peer, "DEVICE_ADD_ACK", reqId, err);
                    return;
                }

                // If the device already opened TCP 50001 earlier, mark it online immediately
                lock (_peersLock)
                {
                    if (_deviceSockets.TryGetValue(deviceId, out var devPeer) && !devPeer.Closed)
                    {
                        _storage.UpdateDeviceLiveTelemetry(deviceId, devPeer.RemoteIp, null, null);
                        added = _storage.ListDevices().FirstOrDefault(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase)) ?? added;
                    }
                }

                peer.EnqueueJson(new { cmd = "DEVICE_ADD_ACK", req_id = reqId, ok = true, data = added });
                break;
            }

            case "DEVICE_UPDATE":
            {
                string deviceId = GetString(root, "device_id");
                string? roomId = root.TryGetProperty("room_id", out var rEl) ? rEl.GetString() : null;
                string? name = root.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                if (!_storage.UpdateDevice(deviceId, roomId, name, out var updated, out string err))
                {
                    SendClientError(peer, "DEVICE_UPDATE_ACK", reqId, err);
                    return;
                }
                peer.EnqueueJson(new { cmd = "DEVICE_UPDATE_ACK", req_id = reqId, ok = true, data = updated });
                break;
            }

            case "DEVICE_REMOVE":
            {
                string deviceId = GetString(root, "device_id");
                bool ok = _storage.RemoveDevice(deviceId);
                peer.EnqueueJson(new { cmd = "DEVICE_REMOVE_ACK", req_id = reqId, ok, error = ok ? null : "Không tìm thấy thiết bị." });
                break;
            }

            case "DEVICE_LIST":
            {
                string roomId = GetString(root, "room_id");
                string houseId = GetString(root, "house_id");
                var devices = _storage.ListDevices(roomId, houseId);
                peer.EnqueueJson(new { cmd = "DEVICE_LIST_ACK", req_id = reqId, ok = true, data = devices });
                break;
            }

            case "DEVICE_DETAIL":
            {
                string deviceId = GetString(root, "device_id");
                var detail = _storage.GetDeviceDetail(deviceId, DateTime.Now);
                if (detail == null)
                {
                    SendClientError(peer, "DEVICE_DETAIL_ACK", reqId, $"Không tìm thấy thiết bị '{deviceId}'.");
                    return;
                }
                peer.EnqueueJson(new { cmd = "DEVICE_DETAIL_ACK", req_id = reqId, ok = true, data = detail });
                break;
            }

            case "DEVICE_CONTROL":
            {
                string deviceId = GetString(root, "device_id");
                DeviceState? incoming = TryDeserializeState(root);
                if (string.IsNullOrWhiteSpace(deviceId) || incoming == null)
                {
                    SendClientError(peer, "DEVICE_CONTROL_ACK", reqId, "Thiếu device_id hoặc trường state.");
                    return;
                }

                if (!_storage.TryPrepareControlState(deviceId, incoming, out var normalized, out var snapshot, out string err))
                {
                    SendClientError(peer, "DEVICE_CONTROL_ACK", reqId, err);
                    return;
                }

                TcpPeerConnection? devPeer;
                lock (_peersLock)
                {
                    _deviceSockets.TryGetValue(deviceId, out devPeer);
                }

                if (devPeer == null || devPeer.Closed)
                {
                    SendClientError(peer, "DEVICE_CONTROL_ACK", reqId, $"Thiết bị '{deviceId}' hiện đang ngoại tuyến (OFFLINE).");
                    return;
                }

                // Forward SET_STATE over TCP 50001 to the real/simulated device
                devPeer.EnqueueJson(new
                {
                    cmd = "SET_STATE",
                    req_id = reqId,
                    state = normalized
                });

                double powerW = PowerCalculator.CalculatePowerW(snapshot!.Type, normalized, snapshot.PowerMaxW);
                _storage.UpdateDeviceLiveTelemetry(deviceId, devPeer.RemoteIp, normalized, powerW);

                var updatedDetail = _storage.GetDeviceDetail(deviceId, DateTime.Now);
                peer.EnqueueJson(new
                {
                    cmd = "DEVICE_CONTROL_ACK",
                    req_id = reqId,
                    ok = true,
                    data = updatedDetail
                });
                break;
            }

            default:
                SendClientError(peer, "ERROR", reqId, $"Lệnh không được hỗ trợ: '{cmd}'.");
                break;
        }
    }

    private void RunHousekeepingLoop()
    {
        int tickCount = 0;
        var lastTick = DateTime.UtcNow;

        while (_running)
        {
            Thread.Sleep(1000);
            if (!_running) break;

            var nowUtc = DateTime.UtcNow;
            double elapsed = (nowUtc - lastTick).TotalSeconds;
            lastTick = nowUtc;

            _storage.TickUsage(elapsed, DateTime.Now);

            var timedOut = _storage.CheckOfflineTimeouts(nowUtc, _options.OfflineTimeoutSec);
            foreach (var id in timedOut)
            {
                Console.WriteLine($"[Heartbeat] Thiết bị mất tín hiệu (timeout): {id}");
            }

            tickCount++;
            if (tickCount % 5 == 0)
            {
                _storage.SaveIfDirty();
            }
        }
    }

    private static void SendClientError(TcpPeerConnection peer, string cmdAck, string reqId, string message)
    {
        peer.EnqueueJson(new { cmd = cmdAck, req_id = reqId, ok = false, error = message });
    }

    private static string GetString(JsonElement root, string prop)
    {
        return root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String
            ? (el.GetString() ?? string.Empty)
            : string.Empty;
    }

    private static DeviceState? TryDeserializeState(JsonElement root)
    {
        if (!root.TryGetProperty("state", out var stEl) || stEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        return JsonSerializer.Deserialize<DeviceState>(stEl.GetRawText(), JsonHelper.Options);
    }

    private static void CloseSocketSafe(Socket? s)
    {
        if (s == null) return;
        try { s.Shutdown(SocketShutdown.Both); } catch { }
        try { s.Close(); } catch { }
        try { s.Dispose(); } catch { }
    }
}
