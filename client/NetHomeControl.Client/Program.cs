using System.Text.Json;
using System.Text.Json.Nodes;
using System.Net.Sockets;

namespace NetHomeControl.Client;

internal static class Program
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    private const string Menu = """
        === NetHomeControl ===
        1. Danh sách nhà
        2. Tạo nhà
        3. Danh sách phòng
        4. Tạo phòng
        5. Quét thiết bị mới
        6. Thêm thiết bị vào phòng
        7. Danh sách thiết bị
        8. Chi tiết thiết bị
        9. Điều khiển thiết bị
        10. Xóa thiết bị khỏi nhà
        0. Thoát
        """;

    private static async Task<int> Main(string[] args)
    {
        var options = ParseOptions(args);
        if (options is null)
            return 2;

        if (options.Mock)
        {
            await using var mock = new MockNetHomeServer();
            await mock.StartAsync();
            Console.WriteLine($"Mock server tại 127.0.0.1:{mock.Port}; mật khẩu quét: nethome_secret");
            return await RunClientAsync("127.0.0.1", mock.Port, options.Timeout, mock: true);
        }

        return await RunClientAsync(options.Host, options.Port, options.Timeout, mock: false);
    }

    private static Options? ParseOptions(string[] args)
    {
        var options = new Options();
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--mock":
                    options.Mock = true;
                    break;
                case "--host" when index + 1 < args.Length:
                    options.Host = args[++index];
                    break;
                case "--port" when index + 1 < args.Length && int.TryParse(args[index + 1], out var port):
                    options.Port = port;
                    index++;
                    break;
                case "--timeout" when index + 1 < args.Length && double.TryParse(args[index + 1], out var timeout):
                    options.Timeout = timeout;
                    index++;
                    break;
                case "--help":
                case "-h":
                    PrintUsage();
                    return null;
                default:
                    Console.Error.WriteLine($"Tùy chọn không hợp lệ: {args[index]}");
                    PrintUsage();
                    return null;
            }
        }

        if (options.Port is < 1 or > 65535 || options.Timeout <= 0)
        {
            Console.Error.WriteLine("Cổng phải từ 1–65535 và timeout phải lớn hơn 0.");
            return null;
        }
        return options;
    }

    private static void PrintUsage() => Console.WriteLine(
        "Dùng: dotnet run --project client/NetHomeControl.Client -- [--host IP] [--port 50003] [--timeout 8] [--mock]");

    private static async Task<int> RunClientAsync(string host, int port, double timeoutSeconds, bool mock)
    {
        Console.WriteLine($"Đang kết nối đến {host}:{port} ...");
        await using var connection = new NetHomeConnection(host, port, TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            await connection.ConnectAsync();
        }
        catch (Exception exception) when (exception is SocketException or TimeoutException or IOException)
        {
            Console.Error.WriteLine($"Không thể kết nối: {exception.Message}");
            return 1;
        }

        Console.WriteLine("Đã kết nối. Nhập lựa chọn trong menu.");
        while (true)
        {
            Console.WriteLine(Menu);
            Console.Write("Chọn chức năng: ");
            var choice = Console.ReadLine();
            if (choice is null or "0")
            {
                Console.WriteLine("Đã thoát client.");
                return 0;
            }

            try
            {
                await RunCommandAsync(connection, choice, mock);
            }
            catch (ServerException exception)
            {
                Console.WriteLine($"Lỗi server [{exception.Code}]: {exception.Message}");
            }
            catch (TimeoutException exception)
            {
                Console.WriteLine(exception.Message);
            }
            catch (ProtocolException exception)
            {
                Console.WriteLine($"Lỗi giao thức: {exception.Message}");
            }
            catch (IOException exception)
            {
                Console.WriteLine($"Mất kết nối: {exception.Message}");
                return 1;
            }
        }
    }

    private static async Task RunCommandAsync(NetHomeConnection connection, string choice, bool mock)
    {
        JsonObject response;
        switch (choice)
        {
            case "1":
                response = await connection.RequestAsync("HOUSE_LIST");
                ShowList("Nhà", GetList(response, "houses"), "house_id");
                break;
            case "2":
                response = await connection.RequestAsync("HOUSE_CREATE", Fields(
                    ("name", Ask("Tên nhà")), ("address", Ask("Địa chỉ"))));
                ShowData(response["data"]);
                break;
            case "3":
                response = await connection.RequestAsync("ROOM_LIST", Fields(("house_id", Ask("Mã nhà"))));
                ShowList("Phòng", GetList(response, "rooms"), "room_id");
                break;
            case "4":
                response = await connection.RequestAsync("ROOM_CREATE", Fields(
                    ("house_id", Ask("Mã nhà")), ("name", Ask("Tên phòng"))));
                ShowData(response["data"]);
                break;
            case "5":
                var password = mock ? "nethome_secret" : ReadSecret("Mật khẩu quét: ");
                var scanTimeout = AskInt("Thời gian chờ quét (ms)", 500, 10000, 3000);
                response = await connection.RequestAsync("SCAN_DEVICES", Fields(
                    ("password", password), ("timeout_ms", scanTimeout)));
                ShowList("Thiết bị mới", GetList(response, "devices"), "device_id");
                break;
            case "6":
                var roomId = Ask("Mã phòng");
                var deviceId = Ask("Mã thiết bị");
                var name = Ask($"Tên hiển thị [{deviceId}]");
                response = await connection.RequestAsync("DEVICE_ADD", Fields(
                    ("room_id", roomId), ("device_id", deviceId), ("name", string.IsNullOrWhiteSpace(name) ? deviceId : name)));
                ShowData(response["data"]);
                break;
            case "7":
                var roomFilter = Ask("Mã phòng (Enter để xem tất cả)");
                response = await connection.RequestAsync("DEVICE_LIST", string.IsNullOrWhiteSpace(roomFilter)
                    ? null
                    : Fields(("room_id", roomFilter)));
                ShowList("Thiết bị", GetList(response, "devices"), "device_id");
                break;
            case "8":
                response = await connection.RequestAsync("DEVICE_DETAIL", Fields(("device_id", Ask("Mã thiết bị"))));
                ShowData(response["data"]);
                break;
            case "9":
                var controlId = Ask("Mã thiết bị");
                var detailResponse = await connection.RequestAsync("DEVICE_DETAIL", Fields(("device_id", controlId)));
                var detail = GetDetail(detailResponse);
                var state = BuildState(detail);
                if (state is not null)
                {
                    response = await connection.RequestAsync("DEVICE_CONTROL", Fields(("device_id", controlId), ("state", state)));
                    ShowData(response["data"]);
                }
                break;
            case "10":
                response = await connection.RequestAsync("DEVICE_REMOVE", Fields(("device_id", Ask("Mã thiết bị cần xóa"))));
                ShowData(response["data"]);
                break;
            default:
                Console.WriteLine("Lựa chọn không hợp lệ.");
                break;
        }
    }

    private static JsonObject? GetDetail(JsonObject response)
    {
        if (response["data"] is not JsonObject data)
        {
            Console.WriteLine("Server không trả chi tiết thiết bị hợp lệ.");
            return null;
        }
        return data["device"] as JsonObject ?? data;
    }

    private static JsonObject? BuildState(JsonObject? detail)
    {
        if (detail is null)
            return null;
        var type = detail["type"]?.GetValue<string>();
        var isOn = AskYesNo("Bật thiết bị? (y/n): ");
        switch (type)
        {
            case "LIGHT":
                var brightness = AskInt("Độ sáng (0–100)", 0, 100, 80);
                var color = Ask("Màu #RRGGBB [#FFD700]");
                if (string.IsNullOrWhiteSpace(color)) color = "#FFD700";
                if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"))
                {
                    Console.WriteLine("Màu phải có dạng #RRGGBB.");
                    return null;
                }
                return Fields(("on", isOn), ("brightness", brightness), ("color", color.ToUpperInvariant()));
            case "FAN":
                var speed = isOn ? AskInt("Tốc độ quạt (0–3)", 0, 3, 2) : 0;
                return Fields(("on", isOn), ("speed", speed));
            case "AC":
                var mode = Ask("Chế độ COOL, HEAT hoặc DRY [COOL]").ToUpperInvariant();
                if (string.IsNullOrWhiteSpace(mode)) mode = "COOL";
                if (mode is not ("COOL" or "HEAT" or "DRY"))
                {
                    Console.WriteLine("Chế độ không hợp lệ.");
                    return null;
                }
                var temperature = AskInt("Nhiệt độ (18–30°C)", 18, 30, 24);
                return Fields(("on", isOn), ("mode", mode), ("temp_c", temperature));
            default:
                Console.WriteLine($"Không nhận diện được loại thiết bị: {type ?? "(trống)"}.");
                return null;
        }
    }

    private static JsonObject Fields(params (string Key, object? Value)[] fields)
    {
        var result = new JsonObject();
        foreach (var (key, value) in fields)
            result[key] = JsonSerializer.SerializeToNode(value);
        return result;
    }

    private static List<JsonObject> GetList(JsonObject response, string key)
    {
        var data = response["data"];
        var array = data as JsonArray ?? (data as JsonObject)?[key] as JsonArray;
        return array?.OfType<JsonObject>().Select(item => (JsonObject)item.DeepClone()).ToList() ?? [];
    }

    private static void ShowList(string title, List<JsonObject> items, string idKey)
    {
        Console.WriteLine($"\n{title} ({items.Count})");
        if (items.Count == 0)
        {
            Console.WriteLine("  Chưa có dữ liệu.");
            return;
        }
        foreach (var item in items)
        {
            var itemId = item[idKey]?.GetValue<string>() ?? "?";
            var name = item["name"]?.GetValue<string>() ?? "";
            var type = item["type"]?.GetValue<string>();
            bool? online = item["online"] is JsonValue onlineNode && onlineNode.TryGetValue<bool>(out var onlineValue)
                ? onlineValue
                : null;
            var suffix = type is null ? "" : $" | {type}";
            if (online.HasValue) suffix += online.Value ? " | online" : " | offline";
            Console.WriteLine($"  {itemId} | {name}{suffix}");
        }
    }

    private static void ShowData(JsonNode? data) =>
        Console.WriteLine(data?.ToJsonString(PrettyJson) ?? "(không có dữ liệu)");

    private static string Ask(string prompt)
    {
        Console.Write($"{prompt}: ");
        return Console.ReadLine()?.Trim() ?? "";
    }

    private static string ReadSecret(string prompt)
    {
        Console.Write(prompt);
        var secret = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return secret.ToString();
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                if (secret.Length > 0) secret.Length--;
                continue;
            }
            if (!char.IsControl(key.KeyChar)) secret.Append(key.KeyChar);
        }
    }

    private static int AskInt(string prompt, int minimum, int maximum, int defaultValue)
    {
        while (true)
        {
            var raw = Ask($"{prompt} [{defaultValue}]");
            if (string.IsNullOrWhiteSpace(raw)) return defaultValue;
            if (int.TryParse(raw, out var value) && value >= minimum && value <= maximum) return value;
            Console.WriteLine($"Nhập số nguyên từ {minimum} đến {maximum}.");
        }
    }

    private static bool AskYesNo(string prompt)
    {
        while (true)
        {
            Console.Write(prompt);
            var answer = Console.ReadLine()?.Trim().ToLowerInvariant();
            if (answer is "y" or "yes" or "c" or "co" or "có") return true;
            if (answer is "n" or "no" or "k" or "khong" or "không") return false;
            Console.WriteLine("Nhập y hoặc n.");
        }
    }

    private sealed class Options
    {
        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 50003;
        public double Timeout { get; set; } = 8;
        public bool Mock { get; set; }
    }
}
