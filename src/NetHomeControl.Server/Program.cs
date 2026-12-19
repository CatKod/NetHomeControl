using System.Text;
using NetHomeControl.Server;
using NetHomeControl.Shared;

Console.OutputEncoding = Encoding.UTF8;

var options = new NetHomeServerOptions();

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--udp-port" when i + 1 < args.Length && int.TryParse(args[i + 1], out int up):
            options.DiscoveryUdpPort = up;
            i++;
            break;
        case "--device-port" when i + 1 < args.Length && int.TryParse(args[i + 1], out int dp):
            options.DeviceTcpPort = dp;
            i++;
            break;
        case "--client-port" when i + 1 < args.Length && int.TryParse(args[i + 1], out int cp):
            options.ClientTcpPort = cp;
            i++;
            break;
        case "--password" when i + 1 < args.Length:
            options.DevicePassword = args[++i];
            break;
        case "--data" when i + 1 < args.Length:
            options.DataFilePath = args[++i];
            break;
    }
}

using var server = new NetHomeServer(options);
server.Start();

Console.WriteLine("============================================================");
Console.WriteLine("  NetHomeControl Central Server (.NET 8 - Socket.Select)");
Console.WriteLine("============================================================");
Console.WriteLine($"  LAN IP          : {UdpDiscoveryService.GetPreferredLanIpv4()}");
Console.WriteLine($"  UDP Discovery   : {options.DiscoveryUdpPort}");
Console.WriteLine($"  TCP Devices     : {server.BoundDeviceTcpPort}");
Console.WriteLine($"  TCP Clients     : {server.BoundClientTcpPort}");
Console.WriteLine($"  Device Password : {options.DevicePassword}");
Console.WriteLine($"  Data File       : {options.DataFilePath}");
Console.WriteLine("============================================================");
Console.WriteLine("Nhấn Ctrl+C để dừng Server...");

using var exitEvent = new ManualResetEventSlim(false);
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    exitEvent.Set();
};

exitEvent.Wait();
Console.WriteLine("Đang lưu dữ liệu và tắt Server...");
server.Stop();
