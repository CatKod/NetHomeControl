using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NetHomeControl.Device;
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

Console.WriteLine("=== NetHomeControl.Device (Phần việc của Tuệ) — Bộ kiểm thử đầy đủ ===\n");

// 1. NDJSON framing
Console.WriteLine("[Test 1] NdjsonFramer (tách gói phân mảnh & dính gói)");
{
    var framer = new NdjsonFramer();
    byte[] payload = Encoding.UTF8.GetBytes("{\"cmd\":\"HELLO_ACK\"}\n{\"cmd\":\"SET_STATE\"}\r\n{\"x\":1}\n");
    var lines = new List<string>();
    for (int i = 0; i < payload.Length; i += 4)
    {
        framer.Append(payload.AsSpan(i, Math.Min(4, payload.Length - i)));
        while (framer.TryReadLine(out string line))
        {
            lines.Add(line);
        }
    }

    Assert(lines.Count == 3 && lines[0] == "{\"cmd\":\"HELLO_ACK\"}" && lines[1] == "{\"cmd\":\"SET_STATE\"}" && lines[2] == "{\"x\":1}",
        "Tách chính xác 3 khung NDJSON từ luồng TCP phân mảnh 4 byte/lần");
}

// 2. State validation & power calculation for LIGHT, FAN, AC
Console.WriteLine("\n[Test 2] Ràng buộc trạng thái & công thức công suất (PROTOCOL.md)");
{
    var lightCur = DeviceStateRules.CreateDefaultState(ProtocolDefaults.TypeLight);
    Assert(DeviceStateRules.TryValidateAndApply("LIGHT", lightCur, new NetHomeControl.Device.DeviceState { On = true, Brightness = 50, Color = "#00ff88" }, out var lightOk, out _)
           && lightOk.Color == "#00FF88"
           && Math.Abs(DeviceStateRules.CalculatePowerW("LIGHT", lightOk, 12.0) - 6.0) < 0.001,
        "LIGHT: bật 50% màu #00FF88 => công suất 6.0W");
    Assert(!DeviceStateRules.TryValidateAndApply("LIGHT", lightOk, new NetHomeControl.Device.DeviceState { On = true, Brightness = 120 }, out _, out _),
        "LIGHT: từ chối brightness > 100");
    Assert(!DeviceStateRules.TryValidateAndApply("LIGHT", lightOk, new NetHomeControl.Device.DeviceState { On = true, Color = "red" }, out _, out _),
        "LIGHT: từ chối mã màu không phải #RRGGBB");

    var fanCur = DeviceStateRules.CreateDefaultState(ProtocolDefaults.TypeFan);
    Assert(DeviceStateRules.TryValidateAndApply("FAN", fanCur, new NetHomeControl.Device.DeviceState { On = true, Speed = 2 }, out var fanOk, out _)
           && Math.Abs(DeviceStateRules.CalculatePowerW("FAN", fanOk, 45.0) - 30.0) < 0.001,
        "FAN: bật tốc độ 2 => công suất 30.0W");
    Assert(!DeviceStateRules.TryValidateAndApply("FAN", fanOk, new NetHomeControl.Device.DeviceState { On = true, Speed = 4 }, out _, out _),
        "FAN: từ chối tốc độ > 3");

    var acCur = DeviceStateRules.CreateDefaultState(ProtocolDefaults.TypeAc);
    Assert(DeviceStateRules.TryValidateAndApply("AC", acCur, new NetHomeControl.Device.DeviceState { On = true, Mode = "COOL", TempC = 24 }, out var acCool, out _)
           && Math.Abs(DeviceStateRules.CalculatePowerW("AC", acCool, 1200.0) - 980.0) < 0.001,
        "AC: COOL 24°C => 800 + (30-24)*30 = 980.0W");
    Assert(DeviceStateRules.TryValidateAndApply("AC", acCur, new NetHomeControl.Device.DeviceState { On = true, Mode = "HEAT", TempC = 22 }, out var acHeat, out _)
           && Math.Abs(DeviceStateRules.CalculatePowerW("AC", acHeat, 1200.0) - 1000.0) < 0.001,
        "AC: HEAT 22°C => 900 + (22-18)*25 = 1000.0W");
    Assert(DeviceStateRules.TryValidateAndApply("AC", acCur, new NetHomeControl.Device.DeviceState { On = true, Mode = "DRY", TempC = 24 }, out var acDry, out _)
           && Math.Abs(DeviceStateRules.CalculatePowerW("AC", acDry, 1200.0) - 650.0) < 0.001,
        "AC: DRY => 650.0W");
    Assert(!DeviceStateRules.TryValidateAndApply("AC", acCur, new NetHomeControl.Device.DeviceState { On = true, Mode = "TURBO", TempC = 24 }, out _, out _),
        "AC: từ chối chế độ không hợp lệ (TURBO)");
    Assert(!DeviceStateRules.TryValidateAndApply("AC", acCur, new NetHomeControl.Device.DeviceState { On = true, Mode = "COOL", TempC = 16 }, out _, out _),
        "AC: từ chối nhiệt độ < 18°C");
}

// 3. Protocol behavior against standalone raw TCP/UDP harness (HELLO_ACK, HEARTBEAT, fragmented/sticky SET_STATE, invalid STATE_ACK, reconnect)
Console.WriteLine("\n[Test 3] Kịch bản giao thức TCP Device (HELLO/HELLO_ACK, HEARTBEAT, tách/dính gói SET_STATE, reconnect)");
{
    int udpPort = 52341;
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int tcpPort = ((IPEndPoint)listener.LocalEndpoint).Port;

    using var udpBus = new UdpDiscoveryBus(udpPort);
    using var node = new DeviceNode(new DeviceNodeConfig
    {
        DeviceId = "TUE-AC-TEST",
        Type = ProtocolDefaults.TypeAc,
        Name = "AC Test",
        Password = "pw_ok",
        DiscoveryUdpPort = udpPort,
        ServerHost = "127.0.0.1",
        ServerTcpPort = tcpPort,
        HeartbeatIntervalMs = 400,
        ReconnectDelayMs = 200,
        Verbose = false
    }, udpBus);

    udpBus.Start();
    node.Start();

    using (var peer = listener.AcceptTcpClient())
    {
        peer.NoDelay = true;
        var stream = peer.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);

        string? helloLine = reader.ReadLine();
        Assert(helloLine != null && JsonDocument.Parse(helloLine).RootElement.GetProperty("cmd").GetString() == "HELLO",
            "Device gửi HELLO ngay khi mở TCP");

        // Send HELLO_ACK
        byte[] ackBytes = Encoding.UTF8.GetBytes("{\"cmd\":\"HELLO_ACK\",\"ok\":true,\"server_time\":1766148000}\n");
        stream.Write(ackBytes);

        // Wait for HEARTBEAT
        string? hbLine = reader.ReadLine();
        Assert(hbLine != null && JsonDocument.Parse(hbLine).RootElement.GetProperty("cmd").GetString() == "HEARTBEAT",
            "Device gửi HEARTBEAT định kỳ sau HELLO_ACK");

        // Send 2 SET_STATE commands in a fragmented + sticky way (one valid, one invalid)
        string twoCmds =
            "{\"cmd\":\"SET_STATE\",\"req_id\":\"r-1\",\"state\":{\"on\":true,\"mode\":\"COOL\",\"temp_c\":20}}\n" +
            "{\"cmd\":\"SET_STATE\",\"req_id\":\"r-2\",\"state\":{\"on\":true,\"mode\":\"COOL\",\"temp_c\":35}}\n";
        byte[] cmdBytes = Encoding.UTF8.GetBytes(twoCmds);
        for (int i = 0; i < cmdBytes.Length; i += 5)
        {
            stream.Write(cmdBytes, i, Math.Min(5, cmdBytes.Length - i));
            Thread.Sleep(5);
        }

        var acks = new List<JsonElement>();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (acks.Count < 2 && DateTime.UtcNow < deadline)
        {
            string? line = reader.ReadLine();
            if (line == null) break;
            using var d = JsonDocument.Parse(line);
            if (d.RootElement.GetProperty("cmd").GetString() == "STATE_ACK")
            {
                acks.Add(d.RootElement.Clone());
            }
        }

        Assert(acks.Count == 2
               && acks[0].GetProperty("req_id").GetString() == "r-1" && acks[0].GetProperty("ok").GetBoolean()
               && acks[1].GetProperty("req_id").GetString() == "r-2" && !acks[1].GetProperty("ok").GetBoolean(),
            "Xử lý đúng 2 SET_STATE dính gói/phân mảnh và phản hồi STATE_ACK khớp req_id (ok=true & ok=false)");
    }

    // Reconnect check: peer closed above, device must reconnect and preserve ON=true, temp_c=20
    using (var peer2 = listener.AcceptTcpClient())
    {
        var stream2 = peer2.GetStream();
        using var reader2 = new StreamReader(stream2, Encoding.UTF8, leaveOpen: true);
        string? hello2 = reader2.ReadLine();
        var root2 = JsonDocument.Parse(hello2!).RootElement;
        bool preserved = root2.GetProperty("cmd").GetString() == "HELLO"
                         && root2.GetProperty("state").GetProperty("on").GetBoolean()
                         && root2.GetProperty("state").GetProperty("temp_c").GetInt32() == 20;
        Assert(preserved, "Tự động kết nối lại TCP sau khi đứt, gửi lại HELLO kèm trạng thái hiện tại");
    }
}

// 4. Full End-to-End Integration with Central Server (src/NetHomeControl.Server)
Console.WriteLine("\n[Test 4] Tích hợp thực tế với Central Server (src/NetHomeControl.Server)");
{
    int udpPort = 52450;
    string tempDb = Path.Combine(Path.GetTempPath(), $"tue_device_int_{Guid.NewGuid():N}.json");

    using var server = new NetHomeServer(new NetHomeServerOptions
    {
        DiscoveryUdpPort = udpPort,
        DeviceTcpPort = 0,
        ClientTcpPort = 0,
        DevicePassword = "nethome_secret",
        DataFilePath = tempDb,
        SeedDefaultData = false,
        AdvertisedServerIp = "127.0.0.1"
    });
    server.Start();

    using var udpBus = new UdpDiscoveryBus(udpPort);
    using var lightNode = new DeviceNode(new DeviceNodeConfig
    {
        DeviceId = "SIM-LIGHT-01",
        Type = ProtocolDefaults.TypeLight,
        Name = "Đèn LED RGB (Tuệ)",
        Password = "nethome_secret",
        DiscoveryUdpPort = udpPort,
        ServerHost = "127.0.0.1",
        ServerTcpPort = server.BoundDeviceTcpPort,
        HeartbeatIntervalMs = 800,
        Verbose = false
    }, udpBus);
    using var fanNode = new DeviceNode(new DeviceNodeConfig
    {
        DeviceId = "SIM-FAN-01",
        Type = ProtocolDefaults.TypeFan,
        Name = "Quạt DC (Tuệ)",
        Password = "nethome_secret",
        DiscoveryUdpPort = udpPort,
        ServerHost = "127.0.0.1",
        ServerTcpPort = server.BoundDeviceTcpPort,
        HeartbeatIntervalMs = 800,
        Verbose = false
    }, udpBus);
    using var acNode = new DeviceNode(new DeviceNodeConfig
    {
        DeviceId = "SIM-AC-01",
        Type = ProtocolDefaults.TypeAc,
        Name = "Điều hòa (Tuệ)",
        Password = "nethome_secret",
        DiscoveryUdpPort = udpPort,
        ServerHost = "127.0.0.1",
        ServerTcpPort = server.BoundDeviceTcpPort,
        HeartbeatIntervalMs = 800,
        Verbose = false
    }, udpBus);

    udpBus.Start();
    lightNode.Start();
    fanNode.Start();
    acNode.Start();

    var waitDeadline = DateTime.UtcNow.AddSeconds(4);
    while (DateTime.UtcNow < waitDeadline &&
           !(lightNode.IsAuthenticated && fanNode.IsAuthenticated && acNode.IsAuthenticated))
    {
        Thread.Sleep(40);
    }
    Assert(lightNode.IsAuthenticated && fanNode.IsAuthenticated && acNode.IsAuthenticated,
        "Cả 3 node (LIGHT, FAN, AC) kết nối TCP 50001 và nhận HELLO_ACK từ Central Server");

    using var client = new TcpClient("127.0.0.1", server.BoundClientTcpPort) { NoDelay = true };
    var cStream = client.GetStream();
    using var cReader = new StreamReader(cStream, Encoding.UTF8, leaveOpen: true);
    using var cWriter = new StreamWriter(cStream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n", AutoFlush = true };

    JsonElement CallClient(object req)
    {
        cWriter.WriteLine(JsonSerializer.Serialize(req));
        string? line = cReader.ReadLine();
        return JsonDocument.Parse(line!).RootElement.Clone();
    }

    var h = CallClient(new { cmd = "HOUSE_CREATE", req_id = "c1", name = "Nhà Tuệ", address = "HUST" });
    string houseId = h.GetProperty("data").GetProperty("id").GetString()!;
    var r = CallClient(new { cmd = "ROOM_CREATE", req_id = "c2", house_id = houseId, name = "Phòng Lab" });
    string roomId = r.GetProperty("data").GetProperty("id").GetString()!;

    var badScan = CallClient(new { cmd = "SCAN_DEVICES", req_id = "c3", password = "wrong", timeout_ms = 500 });
    Assert(badScan.GetProperty("data").GetProperty("all_discovered").GetArrayLength() == 0,
        "Central Server quét sai mật khẩu => 3 thiết bị im lặng bỏ qua");

    var okScan = CallClient(new { cmd = "SCAN_DEVICES", req_id = "c4", password = "nethome_secret", timeout_ms = 800 });
    Assert(okScan.GetProperty("data").GetProperty("new_devices").GetArrayLength() == 3,
        "Central Server quét đúng mật khẩu => phát hiện đủ 3 thiết bị mới");

    CallClient(new { cmd = "DEVICE_ADD", req_id = "c5", room_id = roomId, device_id = "SIM-LIGHT-01" });
    CallClient(new { cmd = "DEVICE_ADD", req_id = "c6", room_id = roomId, device_id = "SIM-FAN-01" });
    CallClient(new { cmd = "DEVICE_ADD", req_id = "c7", room_id = roomId, device_id = "SIM-AC-01" });

    CallClient(new { cmd = "DEVICE_CONTROL", req_id = "c8", device_id = "SIM-LIGHT-01", state = new { on = true, brightness = 50, color = "#FF00AA" } });
    CallClient(new { cmd = "DEVICE_CONTROL", req_id = "c9", device_id = "SIM-FAN-01", state = new { on = true, speed = 2 } });
    CallClient(new { cmd = "DEVICE_CONTROL", req_id = "c10", device_id = "SIM-AC-01", state = new { on = true, mode = "HEAT", temp_c = 26 } });

    Thread.Sleep(250);
    Assert(lightNode.CurrentState.On && lightNode.CurrentState.Brightness == 50 && lightNode.CurrentState.Color == "#FF00AA"
           && Math.Abs(lightNode.CurrentPowerW - 6.0) < 0.01,
        $"LIGHT nhận lệnh từ Server: ON, 50%, #FF00AA, Power={lightNode.CurrentPowerW}W");
    Assert(fanNode.CurrentState.On && fanNode.CurrentState.Speed == 2
           && Math.Abs(fanNode.CurrentPowerW - 30.0) < 0.01,
        $"FAN nhận lệnh từ Server: ON, Speed=2, Power={fanNode.CurrentPowerW}W");
    Assert(acNode.CurrentState.On && acNode.CurrentState.Mode == "HEAT" && acNode.CurrentState.TempC == 26
           && Math.Abs(acNode.CurrentPowerW - 1100.0) < 0.01,
        $"AC nhận lệnh từ Server: ON, HEAT 26°C, Power={acNode.CurrentPowerW}W");

    server.Stop();
    try { File.Delete(tempDb); } catch { }
}

Console.WriteLine($"\n=== KẾT QUẢ: {passed} PASS / {failed} FAIL ===");
Environment.ExitCode = failed == 0 ? 0 : 1;
