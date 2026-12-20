using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace NetHomeControl.Device;

public static class ProtocolDefaults
{
    public const int DiscoveryUdpPort = 50000;
    public const string DiscoveryMulticastGroup = "239.255.50.50";
    public const int DeviceTcpPort = 50001;
    public const string DefaultPassword = "nethome_secret";
    public const int HeartbeatIntervalMs = 5000;
    public const int ReconnectDelayMs = 2500;
    public const int MaxFrameBytes = 64 * 1024;

    public const string TypeLight = "LIGHT";
    public const string TypeFan = "FAN";
    public const string TypeAc = "AC";

    public const string AcModeCool = "COOL";
    public const string AcModeHeat = "HEAT";
    public const string AcModeDry = "DRY";
    public const int AcMinTempC = 18;
    public const int AcMaxTempC = 30;
    public const int FanMinSpeed = 0;
    public const int FanMaxSpeed = 3;
}

public sealed class DeviceState
{
    [JsonPropertyName("on")]
    public bool On { get; set; }

    [JsonPropertyName("brightness")]
    public int? Brightness { get; set; }

    [JsonPropertyName("color")]
    public string? Color { get; set; }

    [JsonPropertyName("speed")]
    public int? Speed { get; set; }

    [JsonPropertyName("mode")]
    public string? Mode { get; set; }

    [JsonPropertyName("temp_c")]
    public int? TempC { get; set; }

    public DeviceState Clone() => new()
    {
        On = On,
        Brightness = Brightness,
        Color = Color,
        Speed = Speed,
        Mode = Mode,
        TempC = TempC
    };
}

public sealed class DeviceNodeConfig
{
    public string DeviceId { get; set; } = "SIM-LIGHT-01";
    public string Type { get; set; } = ProtocolDefaults.TypeLight;
    public string Name { get; set; } = "Den LED RGB (Sim)";
    public bool Hardware { get; set; } = false;
    public string FirmwareVersion { get; set; } = "sim-1.0.0";
    public string Password { get; set; } = ProtocolDefaults.DefaultPassword;
    public string ServerHost { get; set; } = "127.0.0.1";
    public int ServerTcpPort { get; set; } = ProtocolDefaults.DeviceTcpPort;
    public int DiscoveryUdpPort { get; set; } = ProtocolDefaults.DiscoveryUdpPort;
    public int HeartbeatIntervalMs { get; set; } = ProtocolDefaults.HeartbeatIntervalMs;
    public int ReconnectDelayMs { get; set; } = ProtocolDefaults.ReconnectDelayMs;
    public double? PowerMaxWOverride { get; set; }
    public bool Verbose { get; set; } = true;
}

public static class DeviceJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    public static byte[] SerializeNdjson(object payload)
    {
        string json = JsonSerializer.Serialize(payload, Options) + "\n";
        return Encoding.UTF8.GetBytes(json);
    }
}

/// <summary>
/// Byte-level NDJSON stream framer for TCP sockets.
/// Handles partial packets (fragmented recv) and sticky packets (multiple lines in one recv).
/// </summary>
public sealed class NdjsonFramer
{
    private readonly List<byte> _buffer = new(4096);

    public int BufferedBytes => _buffer.Count;

    public void Append(ReadOnlySpan<byte> data)
    {
        if (_buffer.Count + data.Length > ProtocolDefaults.MaxFrameBytes * 4)
        {
            throw new InvalidOperationException("Receive buffer exceeded maximum allowed size.");
        }

        for (int i = 0; i < data.Length; i++)
        {
            _buffer.Add(data[i]);
        }
    }

    public bool TryReadLine(out string line)
    {
        int nl = _buffer.IndexOf((byte)'\n');
        if (nl < 0)
        {
            if (_buffer.Count > ProtocolDefaults.MaxFrameBytes)
            {
                throw new InvalidOperationException("Single NDJSON frame exceeded maximum allowed size.");
            }

            line = string.Empty;
            return false;
        }

        int length = nl;
        if (length > 0 && _buffer[length - 1] == (byte)'\r')
        {
            length--;
        }

        byte[] raw = _buffer.GetRange(0, length).ToArray();
        _buffer.RemoveRange(0, nl + 1);
        line = Encoding.UTF8.GetString(raw);
        return true;
    }

    public void Clear() => _buffer.Clear();
}

/// <summary>
/// Enforces device state constraints and power calculation rules defined in docs/PROTOCOL.md.
/// </summary>
public static partial class DeviceStateRules
{
    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColorRegex();

    public static bool IsSupportedType(string type) =>
        type.ToUpperInvariant() is ProtocolDefaults.TypeLight or ProtocolDefaults.TypeFan or ProtocolDefaults.TypeAc;

    public static double GetDefaultMaxPowerW(string type) =>
        type.ToUpperInvariant() switch
        {
            ProtocolDefaults.TypeLight => 12.0,
            ProtocolDefaults.TypeFan => 45.0,
            ProtocolDefaults.TypeAc => 1200.0,
            _ => throw new ArgumentException($"Unsupported device type '{type}'.", nameof(type))
        };

    public static DeviceState CreateDefaultState(string type) =>
        type.ToUpperInvariant() switch
        {
            ProtocolDefaults.TypeLight => new DeviceState
            {
                On = false,
                Brightness = 80,
                Color = "#FFD700"
            },
            ProtocolDefaults.TypeFan => new DeviceState
            {
                On = false,
                Speed = 0
            },
            ProtocolDefaults.TypeAc => new DeviceState
            {
                On = false,
                Mode = ProtocolDefaults.AcModeCool,
                TempC = 25
            },
            _ => throw new ArgumentException($"Unsupported device type '{type}'.", nameof(type))
        };

    public static bool TryValidateAndApply(
        string type,
        DeviceState current,
        DeviceState incoming,
        out DeviceState next,
        out string error)
    {
        next = current.Clone();
        next.On = incoming.On;
        error = string.Empty;

        switch (type.ToUpperInvariant())
        {
            case ProtocolDefaults.TypeLight:
            {
                int brightness = incoming.Brightness ?? current.Brightness ?? 80;
                if (brightness is < 0 or > 100)
                {
                    error = "Độ sáng đèn phải nằm trong khoảng 0–100%.";
                    return false;
                }

                string color = string.IsNullOrWhiteSpace(incoming.Color)
                    ? (current.Color ?? "#FFD700")
                    : incoming.Color.Trim().ToUpperInvariant();
                if (!HexColorRegex().IsMatch(color))
                {
                    error = "Mã màu phải theo định dạng #RRGGBB (ví dụ #FFD700).";
                    return false;
                }

                next.Brightness = brightness;
                next.Color = color;
                if (brightness == 0)
                {
                    next.On = false;
                }
                return true;
            }

            case ProtocolDefaults.TypeFan:
            {
                int speed = incoming.Speed ?? current.Speed ?? (incoming.On ? 1 : 0);
                if (speed is < ProtocolDefaults.FanMinSpeed or > ProtocolDefaults.FanMaxSpeed)
                {
                    error = $"Tốc độ quạt phải từ {ProtocolDefaults.FanMinSpeed} đến {ProtocolDefaults.FanMaxSpeed}.";
                    return false;
                }

                if (!next.On)
                {
                    speed = 0;
                }
                else if (speed == 0)
                {
                    speed = 1;
                }

                next.Speed = speed;
                next.On = speed > 0;
                return true;
            }

            case ProtocolDefaults.TypeAc:
            {
                string mode = string.IsNullOrWhiteSpace(incoming.Mode)
                    ? (current.Mode ?? ProtocolDefaults.AcModeCool)
                    : incoming.Mode.Trim().ToUpperInvariant();

                if (mode is not (ProtocolDefaults.AcModeCool or ProtocolDefaults.AcModeHeat or ProtocolDefaults.AcModeDry))
                {
                    error = "Chế độ điều hòa phải là COOL, HEAT hoặc DRY.";
                    return false;
                }

                int tempC = incoming.TempC ?? current.TempC ?? 25;
                if (tempC is < ProtocolDefaults.AcMinTempC or > ProtocolDefaults.AcMaxTempC)
                {
                    error = $"Nhiệt độ điều hòa phải trong khoảng {ProtocolDefaults.AcMinTempC}–{ProtocolDefaults.AcMaxTempC}°C.";
                    return false;
                }

                next.Mode = mode;
                next.TempC = tempC;
                return true;
            }

            default:
                error = $"Loại thiết bị '{type}' không được hỗ trợ.";
                return false;
        }
    }

    public static double CalculatePowerW(string type, DeviceState state, double powerMaxW = 0)
    {
        if (!state.On) return 0.0;

        return type.ToUpperInvariant() switch
        {
            ProtocolDefaults.TypeLight => Math.Round(
                (powerMaxW > 0 ? powerMaxW : 12.0) * Math.Clamp(state.Brightness ?? 100, 0, 100) / 100.0, 2),

            ProtocolDefaults.TypeFan => (state.Speed ?? 0) switch
            {
                1 => 15.0,
                2 => 30.0,
                3 => 45.0,
                _ => 0.0
            },

            ProtocolDefaults.TypeAc => (state.Mode?.ToUpperInvariant()) switch
            {
                ProtocolDefaults.AcModeDry => 650.0,
                ProtocolDefaults.AcModeHeat => 900.0 + (Math.Clamp(state.TempC ?? 25, 18, 30) - 18) * 25.0,
                _ => 800.0 + (30 - Math.Clamp(state.TempC ?? 25, 18, 30)) * 30.0
            },

            _ => 0.0
        };
    }
}
