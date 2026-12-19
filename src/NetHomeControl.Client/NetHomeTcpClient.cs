using System.Net.Sockets;
using System.Text.Json;
using NetHomeControl.Shared;

namespace NetHomeControl.Client;

public sealed record ScanResultDto(
    List<DiscoveredDeviceInfo> NewDevices,
    List<DiscoveredDeviceInfo> AllDiscovered);

public sealed class NetHomeTcpClient : IDisposable
{
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private Socket? _socket;
    private readonly NdjsonLineBuffer _rxBuffer = new();
    private readonly byte[] _recvTemp = new byte[4096];

    public bool IsConnected => _socket is { Connected: true };

    public async Task ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            DisconnectInternal();
            var sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true
            };
            await sock.ConnectAsync(host, port, ct);
            _socket = sock;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public void Disconnect()
    {
        _ioLock.Wait();
        try
        {
            DisconnectInternal();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public void Dispose()
    {
        Disconnect();
        _ioLock.Dispose();
    }

    private void DisconnectInternal()
    {
        if (_socket == null) return;
        try { _socket.Shutdown(SocketShutdown.Both); } catch { }
        try { _socket.Close(); } catch { }
        try { _socket.Dispose(); } catch { }
        _socket = null;
    }

    public async Task<JsonDocument> SendRawAsync(Dictionary<string, object?> payload, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            if (_socket == null || !_socket.Connected)
            {
                throw new InvalidOperationException("Chưa kết nối tới Server.");
            }

            string reqId = $"cli-{Guid.NewGuid().ToString("N")[..8]}";
            payload["req_id"] = reqId;

            byte[] outBytes = JsonHelper.SerializeLineBytes(payload);
            int sentTotal = 0;
            while (sentTotal < outBytes.Length)
            {
                int sent = await _socket.SendAsync(outBytes.AsMemory(sentTotal), SocketFlags.None, ct);
                if (sent <= 0) throw new IOException("Kết nối tới Server đã bị đóng.");
                sentTotal += sent;
            }

            while (true)
            {
                if (_rxBuffer.TryReadLine(out string line))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    return JsonDocument.Parse(line);
                }

                int read = await _socket.ReceiveAsync(_recvTemp.AsMemory(), SocketFlags.None, ct);
                if (read <= 0)
                {
                    DisconnectInternal();
                    throw new IOException("Server đã đóng kết nối.");
                }

                _rxBuffer.Append(_recvTemp.AsSpan(0, read));
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private static T ExtractData<T>(JsonDocument doc)
    {
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        if (!ok)
        {
            string err = root.TryGetProperty("error", out var errEl)
                ? (errEl.GetString() ?? "Yêu cầu thất bại.")
                : "Yêu cầu thất bại.";
            throw new InvalidOperationException(err);
        }

        if (!root.TryGetProperty("data", out var dataEl))
        {
            throw new InvalidOperationException("Phản hồi Server không chứa trường data.");
        }

        return JsonSerializer.Deserialize<T>(dataEl.GetRawText(), JsonHelper.Options)
               ?? throw new InvalidOperationException("Không giải mã được dữ liệu phản hồi.");
    }

    private static void EnsureOk(JsonDocument doc)
    {
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        if (!ok)
        {
            string err = root.TryGetProperty("error", out var errEl)
                ? (errEl.GetString() ?? "Yêu cầu thất bại.")
                : "Yêu cầu thất bại.";
            throw new InvalidOperationException(err);
        }
    }

    public async Task<List<HouseRecord>> ListHousesAsync()
    {
        using var doc = await SendRawAsync(new() { ["cmd"] = "HOUSE_LIST" });
        return ExtractData<List<HouseRecord>>(doc);
    }

    public async Task<HouseRecord> CreateHouseAsync(string name, string address)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "HOUSE_CREATE",
            ["name"] = name,
            ["address"] = address
        });
        return ExtractData<HouseRecord>(doc);
    }

    public async Task<HouseRecord> UpdateHouseAsync(string houseId, string name, string address)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "HOUSE_UPDATE",
            ["house_id"] = houseId,
            ["name"] = name,
            ["address"] = address
        });
        return ExtractData<HouseRecord>(doc);
    }

    public async Task DeleteHouseAsync(string houseId)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "HOUSE_DELETE",
            ["house_id"] = houseId
        });
        EnsureOk(doc);
    }

    public async Task<List<RoomRecord>> ListRoomsAsync(string houseId)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "ROOM_LIST",
            ["house_id"] = houseId
        });
        return ExtractData<List<RoomRecord>>(doc);
    }

    public async Task<RoomRecord> CreateRoomAsync(string houseId, string name)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "ROOM_CREATE",
            ["house_id"] = houseId,
            ["name"] = name
        });
        return ExtractData<RoomRecord>(doc);
    }

    public async Task<RoomRecord> UpdateRoomAsync(string roomId, string name)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "ROOM_UPDATE",
            ["room_id"] = roomId,
            ["name"] = name
        });
        return ExtractData<RoomRecord>(doc);
    }

    public async Task DeleteRoomAsync(string roomId)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "ROOM_DELETE",
            ["room_id"] = roomId
        });
        EnsureOk(doc);
    }

    public async Task<ScanResultDto> ScanDevicesAsync(string password, int timeoutMs = ProtocolConstants.DefaultScanTimeoutMs)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "SCAN_DEVICES",
            ["password"] = password,
            ["timeout_ms"] = timeoutMs
        });
        EnsureOk(doc);
        var data = doc.RootElement.GetProperty("data");
        var newDevices = JsonSerializer.Deserialize<List<DiscoveredDeviceInfo>>(
            data.GetProperty("new_devices").GetRawText(), JsonHelper.Options) ?? new();
        var allDiscovered = JsonSerializer.Deserialize<List<DiscoveredDeviceInfo>>(
            data.GetProperty("all_discovered").GetRawText(), JsonHelper.Options) ?? new();
        return new ScanResultDto(newDevices, allDiscovered);
    }

    public async Task<DeviceSummaryDto> AddDeviceAsync(string roomId, string deviceId, string? customName = null)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "DEVICE_ADD",
            ["room_id"] = roomId,
            ["device_id"] = deviceId,
            ["name"] = customName
        });
        return ExtractData<DeviceSummaryDto>(doc);
    }

    public async Task RemoveDeviceAsync(string deviceId)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "DEVICE_REMOVE",
            ["device_id"] = deviceId
        });
        EnsureOk(doc);
    }

    public async Task<List<DeviceSummaryDto>> ListDevicesAsync(string? roomId = null, string? houseId = null)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "DEVICE_LIST",
            ["room_id"] = roomId,
            ["house_id"] = houseId
        });
        return ExtractData<List<DeviceSummaryDto>>(doc);
    }

    public async Task<DeviceDetailDto> GetDeviceDetailAsync(string deviceId)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "DEVICE_DETAIL",
            ["device_id"] = deviceId
        });
        return ExtractData<DeviceDetailDto>(doc);
    }

    public async Task<DeviceDetailDto> ControlDeviceAsync(string deviceId, DeviceState state)
    {
        using var doc = await SendRawAsync(new()
        {
            ["cmd"] = "DEVICE_CONTROL",
            ["device_id"] = deviceId,
            ["state"] = state
        });
        return ExtractData<DeviceDetailDto>(doc);
    }
}
