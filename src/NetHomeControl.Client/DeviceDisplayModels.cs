using System.Windows.Media;
using NetHomeControl.Shared;

namespace NetHomeControl.Client;

public sealed class RoomNavItem
{
    public string? RoomId { get; init; }
    public string Name { get; init; } = string.Empty;
    public bool IsAllItem => RoomId is null;
    public int DeviceCount { get; set; }
    public string CountLabel => DeviceCount > 0 ? DeviceCount.ToString() : "0";
}

public sealed class DeviceRowItem
{
    public DeviceSummaryDto Source { get; }

    public string DeviceId => Source.DeviceId;
    public string Name => Source.Name;
    public string TypeCode => Source.Type;
    public string RoomName => string.IsNullOrWhiteSpace(Source.RoomName) ? "—" : Source.RoomName;
    public bool Online => Source.Online;
    public bool IsHardware => Source.Hardware;
    public string SourceTag => Source.Hardware ? "Phần cứng" : "Mô phỏng";
    public string StatusText => Source.Online ? "ONLINE" : "OFFLINE";
    public string PowerDisplay => $"{Source.PowerW:0.0} W";
    public string StateSummary { get; }

    public Brush StatusBgBrush => Source.Online
        ? new SolidColorBrush(Color.FromRgb(0xDC, 0xFC, 0xE7))
        : new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));

    public Brush StatusFgBrush => Source.Online
        ? new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D))
        : new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));

    public Brush StatusDotBrush => Source.Online
        ? new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A))
        : new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));

    public Brush SourceTagBgBrush => Source.Hardware
        ? new SolidColorBrush(Color.FromRgb(0xE0, 0xF2, 0xFE))
        : new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));

    public Brush SourceTagFgBrush => Source.Hardware
        ? new SolidColorBrush(Color.FromRgb(0x03, 0x69, 0xA1))
        : new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));

    public DeviceRowItem(DeviceSummaryDto dto)
    {
        Source = dto;
        StateSummary = FormatStateSummary(dto);
    }

    public static string FormatStateSummary(DeviceSummaryDto dto)
    {
        var st = dto.State;
        if (!st.On) return "Đang tắt";

        return dto.Type switch
        {
            ProtocolConstants.TypeLight => $"Bật · {st.Brightness ?? 0}% · {st.Color ?? "#FFD700"}",
            ProtocolConstants.TypeFan => $"Bật · Mức {st.Speed ?? 0}",
            ProtocolConstants.TypeAc => $"Bật · {st.Mode ?? "COOL"} · {st.TempC ?? 25}°C",
            ProtocolConstants.TypeOutlet => $"Bật · {(st.LoadW ?? dto.PowerW):0.#} W",
            _ => "Đang bật"
        };
    }

    public static string FormatTypeVietnamese(string type) => type switch
    {
        ProtocolConstants.TypeLight => "Đèn chiếu sáng",
        ProtocolConstants.TypeFan => "Quạt điện",
        ProtocolConstants.TypeAc => "Điều hòa",
        ProtocolConstants.TypeOutlet => "Ổ cắm thông minh",
        _ => type
    };
}

public sealed class DiscoveredRowItem
{
    public DiscoveredDeviceInfo Source { get; }

    public string DeviceId => Source.DeviceId;
    public string Name => Source.Name;
    public string Type => Source.Type;
    public string SourceTag => Source.Hardware ? "Phần cứng" : "Mô phỏng";
    public string Ip => string.IsNullOrWhiteSpace(Source.Ip) ? "—" : Source.Ip;
    public string PowerMaxDisplay => $"{Source.PowerMaxW:0.#} W";

    public DiscoveredRowItem(DiscoveredDeviceInfo info)
    {
        Source = info;
    }
}
