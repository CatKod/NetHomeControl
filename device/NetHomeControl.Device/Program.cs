using System.Text;
using NetHomeControl.Device;

Console.OutputEncoding = Encoding.UTF8;

bool runAll = false;
string? type = null;
string? id = null;
string? name = null;
string password = ProtocolDefaults.DefaultPassword;
string serverHost = "127.0.0.1";
int serverPort = ProtocolDefaults.DeviceTcpPort;
int udpPort = ProtocolDefaults.DiscoveryUdpPort;
int heartbeatMs = ProtocolDefaults.HeartbeatIntervalMs;
bool interactive = true;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--all":
            runAll = true;
            break;
        case "--type" when i + 1 < args.Length:
            type = args[++i].ToUpperInvariant();
            break;
        case "--id" when i + 1 < args.Length:
            id = args[++i];
            break;
        case "--name" when i + 1 < args.Length:
            name = args[++i];
            break;
        case "--password" when i + 1 < args.Length:
            password = args[++i];
            break;
        case "--server" when i + 1 < args.Length:
            serverHost = args[++i];
            break;
        case "--server-port" when i + 1 < args.Length && int.TryParse(args[i + 1], out int sp):
            serverPort = sp;
            i++;
            break;
        case "--udp-port" when i + 1 < args.Length && int.TryParse(args[i + 1], out int up):
            udpPort = up;
            i++;
            break;
        case "--heartbeat" when i + 1 < args.Length && int.TryParse(args[i + 1], out int hb):
            heartbeatMs = Math.Clamp(hb, 500, 60_000);
            i++;
            break;
        case "--no-interactive":
            interactive = false;
            break;
        case "--help":
        case "-h":
            PrintHelp();
            return 0;
        default:
            Console.Error.WriteLine($"Tham số không hợp lệ: {args[i]}");
            PrintHelp();
            return 2;
    }
}

if (!runAll && !string.IsNullOrWhiteSpace(type) && !DeviceStateRules.IsSupportedType(type))
{
    Console.Error.WriteLine($"Loại thiết bị '{type}' không hợp lệ. Chỉ hỗ trợ: LIGHT, FAN, AC.");
    return 2;
}

using var udpBus = new UdpDiscoveryBus(udpPort, msg => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {msg}"));
var nodes = new List<DeviceNode>();

if (runAll || string.IsNullOrWhiteSpace(type))
{
    nodes.Add(new DeviceNode(new DeviceNodeConfig
    {
        DeviceId = "SIM-LIGHT-01",
        Type = ProtocolDefaults.TypeLight,
        Name = "Đèn LED RGB (Sim)",
        Password = password,
        ServerHost = serverHost,
        ServerTcpPort = serverPort,
        DiscoveryUdpPort = udpPort,
        HeartbeatIntervalMs = heartbeatMs
    }, udpBus));

    nodes.Add(new DeviceNode(new DeviceNodeConfig
    {
        DeviceId = "SIM-FAN-01",
        Type = ProtocolDefaults.TypeFan,
        Name = "Quạt DC 3 tốc độ (Sim)",
        Password = password,
        ServerHost = serverHost,
        ServerTcpPort = serverPort,
        DiscoveryUdpPort = udpPort,
        HeartbeatIntervalMs = heartbeatMs
    }, udpBus));

    nodes.Add(new DeviceNode(new DeviceNodeConfig
    {
        DeviceId = "SIM-AC-01",
        Type = ProtocolDefaults.TypeAc,
        Name = "Điều hòa 2.8\" (Sim)",
        Password = password,
        ServerHost = serverHost,
        ServerTcpPort = serverPort,
        DiscoveryUdpPort = udpPort,
        HeartbeatIntervalMs = heartbeatMs
    }, udpBus));
}
else
{
    nodes.Add(new DeviceNode(new DeviceNodeConfig
    {
        DeviceId = id ?? $"SIM-{type}-01",
        Type = type,
        Name = name ?? $"Thiết bị {type} (Sim)",
        Password = password,
        ServerHost = serverHost,
        ServerTcpPort = serverPort,
        DiscoveryUdpPort = udpPort,
        HeartbeatIntervalMs = heartbeatMs
    }, udpBus));
}

Console.WriteLine("=================================================================");
Console.WriteLine($"  NetHomeControl Device Simulator ({nodes.Count} thiết bị: LIGHT / FAN / AC)");
Console.WriteLine($"  Server TCP : {serverHost}:{serverPort} | UDP Scan : {udpPort}");
Console.WriteLine($"  Password   : {password} | Heartbeat : {heartbeatMs}ms");
Console.WriteLine("=================================================================");

udpBus.Start();
foreach (var node in nodes)
{
    node.Start();
}

using var exitEvent = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    exitEvent.Set();
};

if (!interactive || Console.IsInputRedirected)
{
    Console.WriteLine("Đang chạy ở chế độ nền. Nhấn Ctrl+C để dừng...");
    exitEvent.Wait();
}
else
{
    PrintInteractiveCommands();
    while (!exitEvent.IsSet)
    {
        string? input = Console.ReadLine();
        if (input == null) break;
        string trimmed = input.Trim();
        if (trimmed.Length == 0) continue;

        if (trimmed.Equals("quit", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("exit", StringComparison.OrdinalIgnoreCase))
        {
            break;
        }

        if (trimmed.Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            PrintInteractiveCommands();
            continue;
        }

        if (trimmed.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var node in nodes)
            {
                Console.WriteLine($"  {node.DeviceId} ({node.Type}) | TCP={(node.IsTcpConnected ? "OK" : "DOWN")} | Auth={(node.IsAuthenticated ? "OK" : "NO")} | {node.PeripheralSummary}");
            }
            continue;
        }

        if (trimmed.StartsWith("reconnect", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var node in nodes) node.SimulateDisconnect();
            Console.WriteLine("Đã kích hoạt ngắt và kết nối lại TCP cho các thiết bị.");
            continue;
        }

        if (trimmed.StartsWith("set ", StringComparison.OrdinalIgnoreCase))
        {
            HandleLocalSetCommand(trimmed, nodes);
            continue;
        }

        Console.WriteLine("Lệnh không hợp lệ. Gõ 'help' để xem danh sách lệnh.");
    }
}

foreach (var node in nodes)
{
    node.Dispose();
}
udpBus.Stop();
return 0;

static void HandleLocalSetCommand(string line, List<DeviceNode> nodes)
{
    string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length < 3)
    {
        Console.WriteLine("Cú pháp: set <device_id> <on|off> [brightness/speed/mode] [color/temp]");
        return;
    }

    var node = nodes.FirstOrDefault(n => n.DeviceId.Equals(parts[1], StringComparison.OrdinalIgnoreCase));
    if (node == null)
    {
        Console.WriteLine($"Không tìm thấy thiết bị '{parts[1]}'.");
        return;
    }

    bool on = parts[2].Equals("on", StringComparison.OrdinalIgnoreCase) || parts[2] == "1" || parts[2].Equals("true", StringComparison.OrdinalIgnoreCase);
    var requested = node.CurrentState;
    requested.On = on;

    switch (node.Type)
    {
        case ProtocolDefaults.TypeLight:
            if (parts.Length >= 4 && int.TryParse(parts[3], out int b)) requested.Brightness = b;
            if (parts.Length >= 5) requested.Color = parts[4];
            break;
        case ProtocolDefaults.TypeFan:
            if (parts.Length >= 4 && int.TryParse(parts[3], out int sp)) requested.Speed = sp;
            break;
        case ProtocolDefaults.TypeAc:
            if (parts.Length >= 4) requested.Mode = parts[3];
            if (parts.Length >= 5 && int.TryParse(parts[4], out int temp)) requested.TempC = temp;
            break;
    }

    if (!node.TryApplyLocalState(requested, out string err))
    {
        Console.WriteLine($"Lỗi: {err}");
    }
}

static void PrintInteractiveCommands()
{
    Console.WriteLine("Lệnh tương tác: status | reconnect | set <id> <on|off> [arg1] [arg2] | help | quit");
}

static void PrintHelp()
{
    Console.WriteLine("""
        Dùng: dotnet run --project device/NetHomeControl.Device -- [tùy chọn]
          --all                   Chạy cả 3 thiết bị mô phỏng (LIGHT, FAN, AC) [mặc định]
          --type LIGHT|FAN|AC     Chỉ chạy 1 loại thiết bị
          --id <device_id>        Đặt device_id (mặc định: SIM-<TYPE>-01)
          --name <tên>            Đặt tên hiển thị
          --password <pw>         Mật khẩu xác thực LAN (mặc định: nethome_secret)
          --server <ip>           IP Server TCP (mặc định: 127.0.0.1)
          --server-port <port>    Cổng TCP Server (mặc định: 50001)
          --udp-port <port>       Cổng UDP Discovery (mặc định: 50000)
          --heartbeat <ms>        Chu kỳ HEARTBEAT theo ms (mặc định: 5000)
          --no-interactive        Chạy chế độ nền, không đọc lệnh bàn phím
        """);
}
