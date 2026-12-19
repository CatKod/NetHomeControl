using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NetHomeControl.Client;

internal sealed class MockNetHomeServer : IAsyncDisposable
{
    private const string ScanPassword = "nethome_secret";
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stopping = new();
    private readonly List<JsonObject> _houses = [];
    private readonly List<JsonObject> _rooms = [];
    private readonly Dictionary<string, JsonObject> _devices = new(StringComparer.Ordinal)
    {
        ["DEV-LIGHT-01"] = new JsonObject
        {
            ["device_id"] = "DEV-LIGHT-01", ["type"] = "LIGHT", ["name"] = "Den LED RGB",
            ["ip"] = "192.168.1.51", ["online"] = true, ["power_max_w"] = 12.0,
            ["power_w"] = 0.0, ["state"] = new JsonObject { ["on"] = false, ["brightness"] = 80, ["color"] = "#FFD700" },
            ["room_id"] = null,
        },
        ["DEV-FAN-01"] = new JsonObject
        {
            ["device_id"] = "DEV-FAN-01", ["type"] = "FAN", ["name"] = "Quat DC Mini",
            ["ip"] = "192.168.1.52", ["online"] = true, ["power_max_w"] = 45.0,
            ["power_w"] = 0.0, ["state"] = new JsonObject { ["on"] = false, ["speed"] = 0 },
            ["room_id"] = null,
        },
        ["DEV-AC-01"] = new JsonObject
        {
            ["device_id"] = "DEV-AC-01", ["type"] = "AC", ["name"] = "Dieu hoa phong khach",
            ["ip"] = "192.168.1.53", ["online"] = true, ["power_max_w"] = 1200.0,
            ["power_w"] = 0.0, ["state"] = new JsonObject { ["on"] = false, ["mode"] = "COOL", ["temp_c"] = 24 },
            ["room_id"] = null,
        },
    };
    private Task? _serveTask;

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public Task StartAsync()
    {
        _listener.Start();
        _serveTask = ServeAsync(_stopping.Token);
        return Task.CompletedTask;
    }

    private async Task ServeAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            await HandleClientAsync(client, cancellationToken);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        using (var stream = client.GetStream())
        using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false), bufferSize: 1024, leaveOpen: true) { NewLine = "\n", AutoFlush = true })
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                if (line is null)
                    return;

                var response = HandleLine(line);
                await writer.WriteLineAsync(response.ToJsonString().AsMemory(), cancellationToken);
            }
        }
    }

    private JsonObject HandleLine(string line)
    {
        JsonObject? request;
        try
        {
            request = JsonNode.Parse(line) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            request = null;
        }

        if (request is null)
            return ErrorResponse("ERROR", "", "INVALID_REQUEST", "JSON không hợp lệ.");

        var command = Text(request["cmd"]) ?? "ERROR";
        var requestId = Text(request["req_id"]) ?? "";
        try
        {
            return new JsonObject
            {
                ["cmd"] = $"{command}_ACK",
                ["req_id"] = requestId,
                ["ok"] = true,
                ["data"] = Dispatch(command, request),
            };
        }
        catch (MockRequestException exception)
        {
            return ErrorResponse(command, requestId, exception.Code, exception.Message);
        }
    }

    private JsonNode? Dispatch(string command, JsonObject request)
    {
        switch (command)
        {
            case "HOUSE_LIST":
                return new JsonObject { ["houses"] = CopyArray(_houses) };
            case "HOUSE_CREATE":
            {
                var name = Text(request["name"])?.Trim();
                if (string.IsNullOrEmpty(name)) throw Error("INVALID_REQUEST", "Tên nhà không được để trống.");
                var house = new JsonObject
                {
                    ["house_id"] = $"HOUSE-{_houses.Count + 1:000}",
                    ["name"] = name,
                    ["address"] = Text(request["address"])?.Trim() ?? "",
                };
                _houses.Add(house);
                return Clone(house);
            }
            case "ROOM_LIST":
            {
                var houseId = Text(request["house_id"]);
                return new JsonObject { ["rooms"] = CopyArray(_rooms.Where(room => Text(room["house_id"]) == houseId)) };
            }
            case "ROOM_CREATE":
            {
                var houseId = Text(request["house_id"]);
                if (!_houses.Any(house => Text(house["house_id"]) == houseId))
                    throw Error("NOT_FOUND", "Không tìm thấy nhà.");
                var name = Text(request["name"])?.Trim();
                if (string.IsNullOrEmpty(name)) throw Error("INVALID_REQUEST", "Tên phòng không được để trống.");
                var room = new JsonObject
                {
                    ["room_id"] = $"ROOM-{_rooms.Count + 1:000}",
                    ["house_id"] = houseId,
                    ["name"] = name,
                };
                _rooms.Add(room);
                return Clone(room);
            }
            case "SCAN_DEVICES":
            {
                if (Text(request["password"]) != ScanPassword)
                    throw Error("INVALID_REQUEST", "Mật khẩu quét không đúng.");
                var devices = new JsonArray();
                foreach (var device in _devices.Values.Where(device => device["room_id"] is null))
                {
                    var copy = Clone(device);
                    copy.Remove("room_id");
                    copy["is_new"] = true;
                    devices.Add(copy);
                }
                return new JsonObject { ["devices"] = devices };
            }
            case "DEVICE_ADD":
            {
                var roomId = Text(request["room_id"]);
                var deviceId = Text(request["device_id"]);
                if (!_rooms.Any(room => Text(room["room_id"]) == roomId))
                    throw Error("NOT_FOUND", "Không tìm thấy phòng.");
                var device = GetDevice(deviceId);
                device["room_id"] = roomId;
                var name = Text(request["name"])?.Trim();
                if (!string.IsNullOrEmpty(name)) device["name"] = name;
                return DeviceCopy(device);
            }
            case "DEVICE_REMOVE":
            {
                var device = GetDevice(Text(request["device_id"]));
                device["room_id"] = null;
                return new JsonObject { ["device_id"] = Text(device["device_id"]), ["removed"] = true };
            }
            case "DEVICE_LIST":
            {
                var roomId = Text(request["room_id"]);
                var devices = _devices.Values.Where(device => device["room_id"] is not null &&
                    (string.IsNullOrWhiteSpace(roomId) || Text(device["room_id"]) == roomId));
                return new JsonObject { ["devices"] = CopyDeviceArray(devices) };
            }
            case "DEVICE_DETAIL":
            {
                var device = GetDevice(Text(request["device_id"]), requireAdded: true);
                var detail = DeviceCopy(device);
                detail["runtime_hours"] = new JsonObject { ["today"] = 1.2, ["this_month"] = 16.4, ["this_year"] = 82.7 };
                return detail;
            }
            case "DEVICE_CONTROL":
            {
                var device = GetDevice(Text(request["device_id"]), requireAdded: true);
                if (Bool(device["online"]) != true)
                    throw Error("DEVICE_OFFLINE", "Thiết bị đang offline.");
                var requestedState = request["state"] as JsonObject ?? throw Error("INVALID_STATE", "state phải là đối tượng JSON.");
                var normalized = ValidateState(Text(device["type"]) ?? "", requestedState);
                device["state"] = normalized;
                var power = GetPower(Text(device["type"]) ?? "", normalized);
                device["power_w"] = power;
                return new JsonObject { ["power_w"] = power, ["state"] = Clone(normalized) };
            }
            default:
                throw Error("INVALID_REQUEST", "Lệnh không được hỗ trợ.");
        }
    }

    private JsonObject GetDevice(string? deviceId, bool requireAdded = false)
    {
        if (string.IsNullOrEmpty(deviceId) || !_devices.TryGetValue(deviceId, out var device) ||
            (requireAdded && device["room_id"] is null))
            throw Error("NOT_FOUND", "Không tìm thấy thiết bị đã thêm.");
        return device;
    }

    private static JsonObject ValidateState(string type, JsonObject state)
    {
        var on = Bool(state["on"]) ?? throw Error("INVALID_STATE", "on phải là true hoặc false.");
        switch (type)
        {
            case "LIGHT":
            {
                var brightness = Integer(state["brightness"]);
                var color = Text(state["color"]);
                if (brightness is null or < 0 or > 100)
                    throw Error("INVALID_STATE", "brightness phải nằm trong khoảng 0–100.");
                if (color is null || !Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"))
                    throw Error("INVALID_STATE", "color phải có dạng #RRGGBB.");
                return new JsonObject { ["on"] = on, ["brightness"] = brightness, ["color"] = color.ToUpperInvariant() };
            }
            case "FAN":
            {
                var speed = Integer(state["speed"]);
                if (speed is null or < 0 or > 3)
                    throw Error("INVALID_STATE", "speed phải là 0, 1, 2 hoặc 3.");
                return new JsonObject { ["on"] = on, ["speed"] = speed };
            }
            case "AC":
            {
                var mode = Text(state["mode"]);
                var temperature = Integer(state["temp_c"]);
                if (mode is not ("COOL" or "HEAT" or "DRY"))
                    throw Error("INVALID_STATE", "mode phải là COOL, HEAT hoặc DRY.");
                if (temperature is null or < 18 or > 30)
                    throw Error("INVALID_STATE", "temp_c phải nằm trong khoảng 18–30.");
                return new JsonObject { ["on"] = on, ["mode"] = mode, ["temp_c"] = temperature };
            }
            default:
                throw Error("INVALID_STATE", "Loại thiết bị không được hỗ trợ.");
        }
    }

    private static double GetPower(string type, JsonObject state)
    {
        if (Bool(state["on"]) != true) return 0;
        return type switch
        {
            "LIGHT" => Math.Round(12.0 * (Integer(state["brightness"]) ?? 0) / 100.0, 2),
            "FAN" => (Integer(state["speed"]) ?? 0) * 15.0,
            "AC" when Text(state["mode"]) == "DRY" => 650.0,
            "AC" when Text(state["mode"]) == "COOL" => 800 + (30 - (Integer(state["temp_c"]) ?? 24)) * 30,
            "AC" => 900 + ((Integer(state["temp_c"]) ?? 18) - 18) * 25,
            _ => 0,
        };
    }

    private static JsonObject ErrorResponse(string command, string requestId, string code, string message) => new()
    {
        ["cmd"] = $"{command}_ACK",
        ["req_id"] = requestId,
        ["ok"] = false,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    private static MockRequestException Error(string code, string message) => new(code, message);
    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var result) ? result : null;
    private static bool? Bool(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var result) ? result : null;
    private static int? Integer(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var result) ? result : null;
    private static JsonObject Clone(JsonObject value) => (JsonObject)value.DeepClone();
    private static JsonObject DeviceCopy(JsonObject device)
    {
        var copy = Clone(device);
        copy.Remove("room_id");
        return copy;
    }
    private static JsonArray CopyArray(IEnumerable<JsonObject> items)
    {
        var array = new JsonArray();
        foreach (var item in items) array.Add(Clone(item));
        return array;
    }
    private static JsonArray CopyDeviceArray(IEnumerable<JsonObject> items)
    {
        var array = new JsonArray();
        foreach (var item in items) array.Add(DeviceCopy(item));
        return array;
    }

    public async ValueTask DisposeAsync()
    {
        _stopping.Cancel();
        _listener.Stop();
        if (_serveTask is not null)
        {
            try { await _serveTask; }
            catch (OperationCanceledException) { }
        }
        _stopping.Dispose();
    }

    private sealed class MockRequestException(string code, string message) : Exception(message)
    {
        public string Code { get; } = code;
    }
}
