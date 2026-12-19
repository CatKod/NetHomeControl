using System.Text;
using NetHomeControl.DeviceSim;
using NetHomeControl.Shared;

Console.OutputEncoding = Encoding.UTF8;

bool runAll = false;
string? type = null;
string? id = null;
string? name = null;
string password = ProtocolConstants.DefaultDevicePassword;
string serverHost = "127.0.0.1";
int serverPort = ProtocolConstants.DefaultDeviceTcpPort;
int udpPort = ProtocolConstants.DefaultDiscoveryUdpPort;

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
    }
}

var nodes = new List<SimulatedDeviceNode>();

if (runAll || string.IsNullOrWhiteSpace(type))
{
    nodes.Add(new SimulatedDeviceNode(new SimulatedDeviceOptions
    {
        DeviceId = "SIM-LIGHT-01",
        Type = ProtocolConstants.TypeLight,
        Name = "Đèn LED phòng khách (Sim)",
        Password = password,
        ServerHost = serverHost,
        ServerTcpPort = serverPort,
        DiscoveryUdpPort = udpPort
    }));
    nodes.Add(new SimulatedDeviceNode(new SimulatedDeviceOptions
    {
        DeviceId = "SIM-FAN-01",
        Type = ProtocolConstants.TypeFan,
        Name = "Quạt điện 3 tốc độ (Sim)",
        Password = password,
        ServerHost = serverHost,
        ServerTcpPort = serverPort,
        DiscoveryUdpPort = udpPort
    }));
    nodes.Add(new SimulatedDeviceNode(new SimulatedDeviceOptions
    {
        DeviceId = "SIM-AC-01",
        Type = ProtocolConstants.TypeAc,
        Name = "Điều hòa Inverter (Sim)",
        Password = password,
        ServerHost = serverHost,
        ServerTcpPort = serverPort,
        DiscoveryUdpPort = udpPort
    }));
    nodes.Add(new SimulatedDeviceNode(new SimulatedDeviceOptions
    {
        DeviceId = "SIM-OUTLET-01",
        Type = ProtocolConstants.TypeOutlet,
        Name = "Ổ cắm thông minh (Sim)",
        Password = password,
        ServerHost = serverHost,
        ServerTcpPort = serverPort,
        DiscoveryUdpPort = udpPort
    }));
}
else
{
    nodes.Add(new SimulatedDeviceNode(new SimulatedDeviceOptions
    {
        DeviceId = id ?? $"SIM-{type}-01",
        Type = type,
        Name = name ?? $"Thiết bị {type} (Sim)",
        Password = password,
        ServerHost = serverHost,
        ServerTcpPort = serverPort,
        DiscoveryUdpPort = udpPort
    }));
}

Console.WriteLine("============================================================");
Console.WriteLine($"  NetHomeControl Device Simulator ({nodes.Count} thiết bị)");
Console.WriteLine($"  Server: {serverHost}:{serverPort} | UDP Scan: {udpPort}");
Console.WriteLine("============================================================");

foreach (var n in nodes)
{
    n.Start();
}

Console.WriteLine("Nhấn Ctrl+C để dừng mô phỏng...");
using var exitEvent = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    exitEvent.Set();
};

exitEvent.Wait();
foreach (var n in nodes)
{
    n.Dispose();
}
