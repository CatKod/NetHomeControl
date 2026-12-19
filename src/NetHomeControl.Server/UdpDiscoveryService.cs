using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NetHomeControl.Shared;

namespace NetHomeControl.Server;

/// <summary>
/// UDP Broadcast discovery client used by the Server to locate LAN devices
/// listening on the discovery port and authenticate them with a shared password.
/// </summary>
public static class UdpDiscoveryService
{
    public static List<DiscoveredDeviceInfo> ScanDevices(
        int discoveryUdpPort,
        int serverDeviceTcpPort,
        string password,
        int timeoutMs = ProtocolConstants.DefaultScanTimeoutMs,
        string? advertisedServerIp = null)
    {
        string reqId = $"scan-{Guid.NewGuid().ToString("N")[..8]}";
        string serverIp = advertisedServerIp ?? GetPreferredLanIpv4();

        var scanPacket = new
        {
            cmd = "SCAN",
            req_id = reqId,
            password,
            server_ip = serverIp,
            server_tcp_port = serverDeviceTcpPort
        };
        byte[] payload = JsonHelper.SerializeLineBytes(scanPacket);

        using var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        udp.EnableBroadcast = true;
        udp.MulticastLoopback = true;
        udp.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
        udp.Bind(new IPEndPoint(IPAddress.Any, 0));

        // Send to LAN broadcast, directed subnet broadcasts, multicast group (LAN + loopback), and loopback unicast
        var targets = GetBroadcastTargets();
        var mcastEp = new IPEndPoint(IPAddress.Parse(ProtocolConstants.DiscoveryMulticastGroup), discoveryUdpPort);
        foreach (var targetIp in targets)
        {
            try
            {
                udp.SendTo(payload, new IPEndPoint(targetIp, discoveryUdpPort));
            }
            catch
            {
                // Ignore unreachable virtual interfaces
            }
        }

        // Send multicast on default LAN interface
        try { udp.SendTo(payload, mcastEp); } catch { }

        // Also send multicast explicitly via Loopback interface
        try
        {
            udp.SetSocketOption(
                SocketOptionLevel.IP,
                SocketOptionName.MulticastInterface,
                IPAddress.Loopback.GetAddressBytes());
            udp.SendTo(payload, mcastEp);
        }
        catch { }

        // Probe co-located local simulator fallback ports (base+10..base+19) on 127.0.0.1
        for (int offset = 10; offset <= 19; offset++)
        {
            try
            {
                udp.SendTo(payload, new IPEndPoint(IPAddress.Loopback, discoveryUdpPort + offset));
            }
            catch { }
        }

        var found = new Dictionary<string, DiscoveredDeviceInfo>(StringComparer.OrdinalIgnoreCase);
        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Clamp(timeoutMs, 200, 10000));
        byte[] rxBuf = new byte[4096];

        while (true)
        {
            int remainingUs = (int)((deadline - DateTime.UtcNow).TotalMilliseconds * 1000);
            if (remainingUs <= 0) break;

            if (!udp.Poll(Math.Min(remainingUs, 100_000), SelectMode.SelectRead))
            {
                continue;
            }

            EndPoint remoteEp = new IPEndPoint(IPAddress.Any, 0);
            int received;
            try
            {
                received = udp.ReceiveFrom(rxBuf, ref remoteEp);
            }
            catch (SocketException)
            {
                continue;
            }

            if (received <= 0) continue;

            string text = Encoding.UTF8.GetString(rxBuf, 0, received).Trim();
            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                if (!root.TryGetProperty("cmd", out var cmdEl) ||
                    !string.Equals(cmdEl.GetString(), "SCAN_REPLY", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (root.TryGetProperty("req_id", out var reqEl) &&
                    !string.Equals(reqEl.GetString(), reqId, StringComparison.Ordinal))
                {
                    continue;
                }

                string deviceId = root.TryGetProperty("device_id", out var idEl)
                    ? idEl.GetString() ?? string.Empty
                    : string.Empty;
                if (string.IsNullOrWhiteSpace(deviceId)) continue;

                string type = root.TryGetProperty("type", out var tEl)
                    ? (tEl.GetString() ?? ProtocolConstants.TypeLight).ToUpperInvariant()
                    : ProtocolConstants.TypeLight;
                string name = root.TryGetProperty("name", out var nEl)
                    ? (nEl.GetString() ?? deviceId)
                    : deviceId;
                bool hw = root.TryGetProperty("hw", out var hwEl) && hwEl.ValueKind == JsonValueKind.True;
                string fw = root.TryGetProperty("fw_version", out var fwEl)
                    ? (fwEl.GetString() ?? "1.0.0")
                    : "1.0.0";
                double powerMax = root.TryGetProperty("power_max_w", out var pmEl) && pmEl.TryGetDouble(out double pm)
                    ? pm
                    : PowerCalculator.GetDefaultMaxPowerW(type);

                string ip = (remoteEp as IPEndPoint)?.Address.ToString() ?? string.Empty;
                if (root.TryGetProperty("ip", out var ipEl) && !string.IsNullOrWhiteSpace(ipEl.GetString()))
                {
                    ip = ipEl.GetString()!;
                }

                DeviceState state = PowerCalculator.CreateDefaultState(type);
                if (root.TryGetProperty("state", out var stEl))
                {
                    var parsedState = JsonSerializer.Deserialize<DeviceState>(stEl.GetRawText(), JsonHelper.Options);
                    if (parsedState != null) state = parsedState;
                }

                found[deviceId] = new DiscoveredDeviceInfo
                {
                    DeviceId = deviceId,
                    Type = type,
                    Name = name,
                    Hardware = hw,
                    FwVersion = fw,
                    PowerMaxW = powerMax,
                    Ip = ip,
                    State = state
                };
            }
            catch
            {
                // Ignore malformed UDP packets
            }
        }

        return found.Values.OrderBy(d => d.DeviceId, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<IPAddress> GetBroadcastTargets()
    {
        var list = new List<IPAddress> { IPAddress.Broadcast, IPAddress.Loopback };
        var seen = new HashSet<string>(list.Select(x => x.ToString()));

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var uni in nic.GetIPProperties().UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (uni.IPv4Mask == null) continue;

                    byte[] ipBytes = uni.Address.GetAddressBytes();
                    byte[] maskBytes = uni.IPv4Mask.GetAddressBytes();
                    byte[] bcast = new byte[4];
                    for (int i = 0; i < 4; i++)
                    {
                        bcast[i] = (byte)(ipBytes[i] | ~maskBytes[i]);
                    }

                    var bcastAddr = new IPAddress(bcast);
                    if (seen.Add(bcastAddr.ToString()))
                    {
                        list.Add(bcastAddr);
                    }
                }
            }
        }
        catch
        {
            // Fallback to 255.255.255.255 + 127.0.0.1
        }

        return list;
    }

    public static string GetPreferredLanIpv4()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var uni in nic.GetIPProperties().UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string s = uni.Address.ToString();
                    if (!s.StartsWith("169.254.", StringComparison.Ordinal))
                    {
                        return s;
                    }
                }
            }
        }
        catch
        {
            // Ignore
        }

        return "127.0.0.1";
    }
}
