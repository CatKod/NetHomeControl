using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NetHomeControl.DeviceSim;
using NetHomeControl.Server;
using NetHomeControl.Shared;

Console.OutputEncoding = Encoding.UTF8;

int passed = 0;
int failed = 0;

void Assert(bool condition, string message)
{
    if (condition)
    {
        Console.WriteLine($"  [PASS] {message}");
        passed++;
    }
    else
    {
        Console.WriteLine($"  [FAIL] {message}");
        failed++;
    }
}

Console.WriteLine("=== NetHomeControl End-to-End Network Integration Tests ===\n");

// 1. Unit test: NDJSON Framing (fragmented + sticky packets)
Console.WriteLine("[Test 1] NDJSON TCP Stream Framing (tách gói & dính gói)");
{
    var framer = new NdjsonLineBuffer();
    byte[] combined = Encoding.UTF8.GetBytes("{\"a\":1}\n{\"b\":2}\r\n{\"c\":3}\n");
    // Feed 3 bytes at a time to simulate extreme TCP fragmentation + sticky frames
    var lines = new List<string>();
    for (int i = 0; i < combined.Length; i += 3)
    {
        int len = Math.Min(3, combined.Length - i);
        framer.Append(combined.AsSpan(i, len));
        while (framer.TryReadLine(out string line))
        {
            lines.Add(line);
        }
    }
    Assert(lines.Count == 3 && lines[0] == "{\"a\":1}" && lines[1] == "{\"b\":2}" && lines[2] == "{\"c\":3}",
        "Tách đúng 3 bản tin NDJSON từ luồng bị phân mảnh 3 byte/lần");
}

// Setup ephemeral ports and temp DB for clean isolated E2E test
int udpPort = 51234;
string tempDb = Path.Combine(Path.GetTempPath(), $"nethome_test_{Guid.NewGuid():N}.json");

using var server = new NetHomeServer(new NetHomeServerOptions
{
    DiscoveryUdpPort = udpPort,
    DeviceTcpPort = 0, // ephemeral OS-assigned port
    ClientTcpPort = 0, // ephemeral OS-assigned port
    DevicePassword = "test_secret_123",
    DataFilePath = tempDb,
    SeedDefaultData = false,
    AdvertisedServerIp = "127.0.0.1"
});
server.Start();

int devPort = server.BoundDeviceTcpPort;
int cliPort = server.BoundClientTcpPort;
Console.WriteLine($"\n[Setup] Server chạy tại UDP={udpPort}, DeviceTCP={devPort}, ClientTCP={cliPort}");

using var simLight = new SimulatedDeviceNode(new SimulatedDeviceOptions
{
    DeviceId = "TEST-LIGHT-01",
    Type = ProtocolConstants.TypeLight,
    Name = "Đèn test",
    Password = "test_secret_123",
    DiscoveryUdpPort = udpPort,
    ServerHost = "127.0.0.1",
    ServerTcpPort = devPort,
    HeartbeatIntervalMs = 1000,
    Verbose = false
});
using var simFan = new SimulatedDeviceNode(new SimulatedDeviceOptions
{
    DeviceId = "TEST-FAN-01",
    Type = ProtocolConstants.TypeFan,
    Name = "Quạt test",
    Password = "test_secret_123",
    DiscoveryUdpPort = udpPort,
    ServerHost = "127.0.0.1",
    ServerTcpPort = devPort,
    HeartbeatIntervalMs = 1000,
    Verbose = false
});
using var simAc = new SimulatedDeviceNode(new SimulatedDeviceOptions
{
    DeviceId = "TEST-AC-01",
    Type = ProtocolConstants.TypeAc,
    Name = "Điều hòa test",
    Password = "test_secret_123",
    DiscoveryUdpPort = udpPort,
    ServerHost = "127.0.0.1",
    ServerTcpPort = devPort,
    HeartbeatIntervalMs = 1000,
    Verbose = false
});
using var simOutlet = new SimulatedDeviceNode(new SimulatedDeviceOptions
{
    DeviceId = "TEST-OUTLET-01",
    Type = ProtocolConstants.TypeOutlet,
    Name = "Ổ cắm test",
    Password = "test_secret_123",
    DiscoveryUdpPort = udpPort,
    ServerHost = "127.0.0.1",
    ServerTcpPort = devPort,
    HeartbeatIntervalMs = 1000,
    Verbose = false
});

simLight.Start();
simFan.Start();
simAc.Start();
simOutlet.Start();

// Wait up to 3s for all 4 simulated devices to establish TCP HELLO
var waitUntil = DateTime.UtcNow.AddSeconds(3);
while (DateTime.UtcNow < waitUntil &&
       !(simLight.IsTcpConnected && simFan.IsTcpConnected && simAc.IsTcpConnected && simOutlet.IsTcpConnected))
{
    Thread.Sleep(50);
}
Assert(simLight.IsTcpConnected && simFan.IsTcpConnected && simAc.IsTcpConnected && simOutlet.IsTcpConnected,
    "Cả 4 thiết bị mô phỏng kết nối TCP HELLO tới Server thành công");

using var client1 = new TestTcpClient("127.0.0.1", cliPort);
using var client2 = new TestTcpClient("127.0.0.1", cliPort);

// 2. House & Room CRUD
Console.WriteLine("\n[Test 2] Quản lý Căn nhà & Phòng");
var hRes = client1.Call(new { cmd = "HOUSE_CREATE", name = "Nhà mẫu", address = "Hà Nội" });
Assert(hRes.GetProperty("ok").GetBoolean(), "Tạo căn nhà thành công");
string houseId = hRes.GetProperty("data").GetProperty("id").GetString()!;

var rRes = client1.Call(new { cmd = "ROOM_CREATE", house_id = houseId, name = "Phòng khách" });
Assert(rRes.GetProperty("ok").GetBoolean(), "Tạo phòng trong căn nhà thành công");
string roomId = rRes.GetProperty("data").GetProperty("id").GetString()!;

// 3. UDP Scan with WRONG password
Console.WriteLine("\n[Test 3] Quét UDP với mật khẩu SAI vs ĐÚNG");
var badScan = client1.Call(new { cmd = "SCAN_DEVICES", password = "wrong_password", timeout_ms = 500 });
int badCount = badScan.GetProperty("data").GetProperty("all_discovered").GetArrayLength();
Assert(badCount == 0, $"Sai mật khẩu => 0 thiết bị phản hồi (thực tế: {badCount})");

// 4. UDP Scan with CORRECT password
var goodScan = client1.Call(new { cmd = "SCAN_DEVICES", password = "test_secret_123", timeout_ms = 800 });
int newCount = goodScan.GetProperty("data").GetProperty("new_devices").GetArrayLength();
Assert(newCount == 4, $"Đúng mật khẩu => phát hiện đủ 4 thiết bị mới (thực tế: {newCount})");

// 5. Add 3 devices to room & re-scan to verify filtering
Console.WriteLine("\n[Test 4] Thêm 3 thiết bị vào phòng & kiểm tra lọc thiết bị chưa có trong danh sách");
Assert(client1.Call(new { cmd = "DEVICE_ADD", room_id = roomId, device_id = "TEST-LIGHT-01", name = "Đèn trần" }).GetProperty("ok").GetBoolean(),
    "Thêm TEST-LIGHT-01 vào phòng");
Assert(client1.Call(new { cmd = "DEVICE_ADD", room_id = roomId, device_id = "TEST-FAN-01", name = "Quạt đứng" }).GetProperty("ok").GetBoolean(),
    "Thêm TEST-FAN-01 vào phòng");
Assert(client1.Call(new { cmd = "DEVICE_ADD", room_id = roomId, device_id = "TEST-AC-01", name = "Điều hòa 1" }).GetProperty("ok").GetBoolean(),
    "Thêm TEST-AC-01 vào phòng");

var rescan = client2.Call(new { cmd = "SCAN_DEVICES", password = "test_secret_123", timeout_ms = 800 });
var remainingNew = rescan.GetProperty("data").GetProperty("new_devices");
Assert(remainingNew.GetArrayLength() == 1 && remainingNew[0].GetProperty("device_id").GetString() == "TEST-OUTLET-01",
    "Quét lại (từ Client thứ 2 đồng thời) chỉ hiển thị 1 thiết bị mới chưa thêm (TEST-OUTLET-01)");

// 6. Control Light, Fan, AC + validation
Console.WriteLine("\n[Test 5] Điều khiển Đèn, Quạt nhiều tốc độ, Điều hòa (3 chế độ, 18–30°C)");
var lightCtl = client1.Call(new
{
    cmd = "DEVICE_CONTROL",
    device_id = "TEST-LIGHT-01",
    state = new { on = true, brightness = 75, color = "#00BFFF" }
});
Assert(lightCtl.GetProperty("ok").GetBoolean(), "Gửi lệnh bật Đèn 75% màu #00BFFF");

var fanCtl = client1.Call(new
{
    cmd = "DEVICE_CONTROL",
    device_id = "TEST-FAN-01",
    state = new { on = true, speed = 3 }
});
Assert(fanCtl.GetProperty("ok").GetBoolean(), "Gửi lệnh bật Quạt tốc độ 3");

var acCool = client2.Call(new
{
    cmd = "DEVICE_CONTROL",
    device_id = "TEST-AC-01",
    state = new { on = true, mode = "COOL", temp_c = 22 }
});
Assert(acCool.GetProperty("ok").GetBoolean(), "Gửi lệnh bật Điều hòa COOL 22°C");

var acInvalid = client2.Call(new
{
    cmd = "DEVICE_CONTROL",
    device_id = "TEST-AC-01",
    state = new { on = true, mode = "COOL", temp_c = 35 }
});
Assert(!acInvalid.GetProperty("ok").GetBoolean(), "Từ chối nhiệt độ Điều hòa ngoài dải 18–30°C (35°C)");

// Wait briefly for simulated nodes to process SET_STATE over TCP 50001
Thread.Sleep(250);
Assert(simLight.CurrentState.On && simLight.CurrentState.Brightness == 75 && Math.Abs(simLight.CurrentPowerW - 9.0) < 0.01,
    $"Node Đèn thực tế nhận lệnh & tính công suất = {simLight.CurrentPowerW}W (kỳ vọng 9.0W)");
Assert(simFan.CurrentState.On && simFan.CurrentState.Speed == 3 && Math.Abs(simFan.CurrentPowerW - 45.0) < 0.01,
    $"Node Quạt thực tế nhận lệnh tốc độ 3 & công suất = {simFan.CurrentPowerW}W (kỳ vọng 45.0W)");
Assert(simAc.CurrentState.On && simAc.CurrentState.Mode == "COOL" && simAc.CurrentState.TempC == 22 && Math.Abs(simAc.CurrentPowerW - 1040.0) < 0.01,
    $"Node Điều hòa thực tế nhận lệnh COOL 22°C & công suất = {simAc.CurrentPowerW}W (kỳ vọng 1040.0W)");

// Test AC HEAT and DRY modes
Assert(client1.Call(new { cmd = "DEVICE_CONTROL", device_id = "TEST-AC-01", state = new { on = true, mode = "HEAT", temp_c = 26 } }).GetProperty("ok").GetBoolean(),
    "Chuyển Điều hòa sang chế độ HEAT 26°C");
Assert(client1.Call(new { cmd = "DEVICE_CONTROL", device_id = "TEST-AC-01", state = new { on = true, mode = "DRY", temp_c = 24 } }).GetProperty("ok").GetBoolean(),
    "Chuyển Điều hòa sang chế độ DRY 24°C");

// 7. Operating hours by Day / Month / Year
Console.WriteLine("\n[Test 6] Tích lũy tổng số giờ hoạt động theo Ngày / Tháng / Năm");
Thread.Sleep(2300); // Allow housekeeping loop (>= 2 ticks) to accumulate operating seconds

var detailRes = client1.Call(new { cmd = "DEVICE_DETAIL", device_id = "TEST-AC-01" });
Assert(detailRes.GetProperty("ok").GetBoolean(), "Lấy thông tin chi tiết thiết bị TEST-AC-01");
var usage = detailRes.GetProperty("data").GetProperty("usage");
double todayH = usage.GetProperty("today_hours").GetDouble();
double monthH = usage.GetProperty("month_hours").GetDouble();
double yearH = usage.GetProperty("year_hours").GetDouble();
Assert(todayH > 0 && monthH >= todayH && yearH >= monthH,
    $"Số giờ hoạt động tích lũy hợp lệ: Ngày={todayH:F4}h, Tháng={monthH:F4}h, Năm={yearH:F4}h");

// Cleanup temp DB
server.Stop();
try { File.Delete(tempDb); } catch { }

Console.WriteLine($"\n=== KẾT QUẢ: {passed} PASS / {failed} FAIL ===");
Environment.ExitCode = failed == 0 ? 0 : 1;

sealed class TestTcpClient : IDisposable
{
    private readonly Socket _sock;
    private readonly NdjsonLineBuffer _rx = new();
    private readonly byte[] _buf = new byte[4096];

    public TestTcpClient(string host, int port)
    {
        _sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        _sock.Connect(host, port);
    }

    public JsonElement Call(object payload)
    {
        byte[] bytes = JsonHelper.SerializeLineBytes(payload);
        _sock.Send(bytes);
        while (true)
        {
            if (_rx.TryReadLine(out string line) && !string.IsNullOrWhiteSpace(line))
            {
                using var doc = JsonDocument.Parse(line);
                return doc.RootElement.Clone();
            }
            int n = _sock.Receive(_buf);
            if (n <= 0) throw new IOException("Server closed connection.");
            _rx.Append(_buf.AsSpan(0, n));
        }
    }

    public void Dispose()
    {
        try { _sock.Close(); } catch { }
        _sock.Dispose();
    }
}
