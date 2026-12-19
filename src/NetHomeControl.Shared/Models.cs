using System.Text.Json.Serialization;

namespace NetHomeControl.Shared;

public sealed class DeviceState
{
    [JsonPropertyName("on")]
    public bool On { get; set; }

    // LIGHT
    [JsonPropertyName("brightness")]
    public int? Brightness { get; set; }

    [JsonPropertyName("color")]
    public string? Color { get; set; }

    // FAN
    [JsonPropertyName("speed")]
    public int? Speed { get; set; }

    // AC
    [JsonPropertyName("mode")]
    public string? Mode { get; set; }

    [JsonPropertyName("temp_c")]
    public int? TempC { get; set; }

    // OUTLET (extensible extra device)
    [JsonPropertyName("load_w")]
    public double? LoadW { get; set; }

    public DeviceState Clone() => new()
    {
        On = On,
        Brightness = Brightness,
        Color = Color,
        Speed = Speed,
        Mode = Mode,
        TempC = TempC,
        LoadW = LoadW
    };
}

public sealed class HouseRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("address")]
    public string Address { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class RoomRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("house_id")]
    public string HouseId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class DeviceRecord
{
    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("room_id")]
    public string RoomId { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = ProtocolConstants.TypeLight;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("hw")]
    public bool Hardware { get; set; }

    [JsonPropertyName("fw_version")]
    public string FwVersion { get; set; } = "1.0.0";

    [JsonPropertyName("power_max_w")]
    public double PowerMaxW { get; set; }

    [JsonPropertyName("ip")]
    public string Ip { get; set; } = string.Empty;

    [JsonPropertyName("online")]
    public bool Online { get; set; }

    [JsonPropertyName("power_w")]
    public double PowerW { get; set; }

    [JsonPropertyName("last_seen_utc")]
    public DateTime? LastSeenUtc { get; set; }

    [JsonPropertyName("state")]
    public DeviceState State { get; set; } = new();

    /// <summary>
    /// Operating time accumulated per local calendar day ("yyyy-MM-dd") in seconds.
    /// </summary>
    [JsonPropertyName("daily_seconds")]
    public Dictionary<string, double> DailySeconds { get; set; } = new();

    /// <summary>
    /// Energy accumulated per local calendar day ("yyyy-MM-dd") in Wh.
    /// </summary>
    [JsonPropertyName("daily_energy_wh")]
    public Dictionary<string, double> DailyEnergyWh { get; set; } = new();
}

public sealed class DiscoveredDeviceInfo
{
    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("hw")]
    public bool Hardware { get; set; }

    [JsonPropertyName("fw_version")]
    public string FwVersion { get; set; } = "1.0.0";

    [JsonPropertyName("power_max_w")]
    public double PowerMaxW { get; set; }

    [JsonPropertyName("ip")]
    public string Ip { get; set; } = string.Empty;

    [JsonPropertyName("state")]
    public DeviceState State { get; set; } = new();

    [JsonPropertyName("is_new")]
    public bool IsNew { get; set; }
}

public sealed class UsageStats
{
    [JsonPropertyName("today_hours")]
    public double TodayHours { get; set; }

    [JsonPropertyName("month_hours")]
    public double MonthHours { get; set; }

    [JsonPropertyName("year_hours")]
    public double YearHours { get; set; }

    [JsonPropertyName("total_hours")]
    public double TotalHours { get; set; }

    [JsonPropertyName("today_kwh")]
    public double TodayKwh { get; set; }

    [JsonPropertyName("month_kwh")]
    public double MonthKwh { get; set; }

    [JsonPropertyName("year_kwh")]
    public double YearKwh { get; set; }

    [JsonPropertyName("by_day")]
    public Dictionary<string, double> ByDay { get; set; } = new();

    [JsonPropertyName("by_month")]
    public Dictionary<string, double> ByMonth { get; set; } = new();

    [JsonPropertyName("by_year")]
    public Dictionary<string, double> ByYear { get; set; } = new();
}

public sealed class DeviceSummaryDto
{
    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("room_id")]
    public string RoomId { get; set; } = string.Empty;

    [JsonPropertyName("room_name")]
    public string RoomName { get; set; } = string.Empty;

    [JsonPropertyName("house_id")]
    public string HouseId { get; set; } = string.Empty;

    [JsonPropertyName("house_name")]
    public string HouseName { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("hw")]
    public bool Hardware { get; set; }

    [JsonPropertyName("fw_version")]
    public string FwVersion { get; set; } = string.Empty;

    [JsonPropertyName("power_max_w")]
    public double PowerMaxW { get; set; }

    [JsonPropertyName("ip")]
    public string Ip { get; set; } = string.Empty;

    [JsonPropertyName("online")]
    public bool Online { get; set; }

    [JsonPropertyName("power_w")]
    public double PowerW { get; set; }

    [JsonPropertyName("state")]
    public DeviceState State { get; set; } = new();
}

public sealed class DeviceDetailDto
{
    [JsonPropertyName("device")]
    public DeviceSummaryDto Device { get; set; } = new();

    [JsonPropertyName("last_seen_utc")]
    public DateTime? LastSeenUtc { get; set; }

    [JsonPropertyName("usage")]
    public UsageStats Usage { get; set; } = new();
}
