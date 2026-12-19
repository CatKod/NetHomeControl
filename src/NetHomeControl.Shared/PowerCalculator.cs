using System.Text.RegularExpressions;

namespace NetHomeControl.Shared;

public static partial class PowerCalculator
{
    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColorRegex();

    public static DeviceState CreateDefaultState(string deviceType)
    {
        return deviceType.ToUpperInvariant() switch
        {
            ProtocolConstants.TypeLight => new DeviceState
            {
                On = false,
                Brightness = 80,
                Color = "#FFD700"
            },
            ProtocolConstants.TypeFan => new DeviceState
            {
                On = false,
                Speed = 0
            },
            ProtocolConstants.TypeAc => new DeviceState
            {
                On = false,
                Mode = ProtocolConstants.AcModeCool,
                TempC = 25
            },
            ProtocolConstants.TypeOutlet => new DeviceState
            {
                On = false,
                LoadW = 100.0
            },
            _ => new DeviceState { On = false }
        };
    }

    public static double GetDefaultMaxPowerW(string deviceType) =>
        deviceType.ToUpperInvariant() switch
        {
            ProtocolConstants.TypeLight => 12.0,
            ProtocolConstants.TypeFan => 45.0,
            ProtocolConstants.TypeAc => 1200.0,
            ProtocolConstants.TypeOutlet => 100.0,
            _ => 50.0
        };

    public static bool TryValidateAndNormalize(
        string deviceType,
        DeviceState current,
        DeviceState incoming,
        out DeviceState normalized,
        out string error)
    {
        normalized = current.Clone();
        normalized.On = incoming.On;
        error = string.Empty;

        switch (deviceType.ToUpperInvariant())
        {
            case ProtocolConstants.TypeLight:
            {
                int brightness = incoming.Brightness ?? current.Brightness ?? 80;
                if (brightness < 0 || brightness > 100)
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

                normalized.Brightness = brightness;
                normalized.Color = color;
                if (brightness == 0) normalized.On = false;
                return true;
            }

            case ProtocolConstants.TypeFan:
            {
                int speed = incoming.Speed ?? current.Speed ?? (incoming.On ? 1 : 0);
                if (speed < ProtocolConstants.FanMinSpeed || speed > ProtocolConstants.FanMaxSpeed)
                {
                    error = $"Tốc độ quạt phải từ {ProtocolConstants.FanMinSpeed} đến {ProtocolConstants.FanMaxSpeed}.";
                    return false;
                }

                if (!normalized.On)
                {
                    speed = 0;
                }
                else if (speed == 0)
                {
                    speed = 1;
                }

                normalized.Speed = speed;
                normalized.On = speed > 0;
                return true;
            }

            case ProtocolConstants.TypeAc:
            {
                string mode = string.IsNullOrWhiteSpace(incoming.Mode)
                    ? (current.Mode ?? ProtocolConstants.AcModeCool)
                    : incoming.Mode.Trim().ToUpperInvariant();
                if (mode is not (ProtocolConstants.AcModeCool or ProtocolConstants.AcModeHeat or ProtocolConstants.AcModeDry))
                {
                    error = "Chế độ điều hòa phải là COOL, HEAT hoặc DRY.";
                    return false;
                }

                int tempC = incoming.TempC ?? current.TempC ?? 25;
                if (tempC < ProtocolConstants.AcMinTempC || tempC > ProtocolConstants.AcMaxTempC)
                {
                    error = $"Nhiệt độ điều hòa phải trong khoảng {ProtocolConstants.AcMinTempC}–{ProtocolConstants.AcMaxTempC}°C.";
                    return false;
                }

                normalized.Mode = mode;
                normalized.TempC = tempC;
                return true;
            }

            case ProtocolConstants.TypeOutlet:
            {
                double loadW = incoming.LoadW ?? current.LoadW ?? 100.0;
                if (loadW < 0 || loadW > 3500)
                {
                    error = "Công suất tải ổ cắm phải trong khoảng 0–3500W.";
                    return false;
                }

                normalized.LoadW = loadW;
                return true;
            }

            default:
                return true;
        }
    }

    public static double CalculatePowerW(string deviceType, DeviceState state, double powerMaxW = 0)
    {
        if (!state.On) return 0.0;

        return deviceType.ToUpperInvariant() switch
        {
            ProtocolConstants.TypeLight => Math.Round(
                (powerMaxW > 0 ? powerMaxW : 12.0) * Math.Clamp(state.Brightness ?? 100, 0, 100) / 100.0, 2),

            ProtocolConstants.TypeFan => (state.Speed ?? 0) switch
            {
                1 => 15.0,
                2 => 30.0,
                3 => 45.0,
                _ => 0.0
            },

            ProtocolConstants.TypeAc => (state.Mode?.ToUpperInvariant()) switch
            {
                ProtocolConstants.AcModeDry => 650.0,
                ProtocolConstants.AcModeHeat => 900.0 + (Math.Clamp(state.TempC ?? 25, 18, 30) - 18) * 25.0,
                _ => 800.0 + (30 - Math.Clamp(state.TempC ?? 25, 18, 30)) * 30.0
            },

            ProtocolConstants.TypeOutlet => Math.Round(state.LoadW ?? (powerMaxW > 0 ? powerMaxW : 100.0), 2),

            _ => powerMaxW > 0 ? powerMaxW : 50.0
        };
    }

    public static UsageStats BuildUsageStats(
        Dictionary<string, double> dailySeconds,
        Dictionary<string, double> dailyEnergyWh,
        DateTime nowLocal)
    {
        string todayKey = nowLocal.ToString("yyyy-MM-dd");
        string monthPrefix = nowLocal.ToString("yyyy-MM");
        string yearPrefix = nowLocal.ToString("yyyy");

        var stats = new UsageStats();
        double todaySec = 0, monthSec = 0, yearSec = 0, totalSec = 0;
        double todayWh = 0, monthWh = 0, yearWh = 0;

        foreach (var (day, sec) in dailySeconds)
        {
            double hours = sec / 3600.0;
            stats.ByDay[day] = Math.Round(hours, 4);

            if (day.Length >= 7)
            {
                string m = day[..7];
                stats.ByMonth[m] = Math.Round(stats.ByMonth.GetValueOrDefault(m) + hours, 4);
            }
            if (day.Length >= 4)
            {
                string y = day[..4];
                stats.ByYear[y] = Math.Round(stats.ByYear.GetValueOrDefault(y) + hours, 4);
            }

            totalSec += sec;
            if (day == todayKey) todaySec += sec;
            if (day.StartsWith(monthPrefix, StringComparison.Ordinal)) monthSec += sec;
            if (day.StartsWith(yearPrefix, StringComparison.Ordinal)) yearSec += sec;
        }

        foreach (var (day, wh) in dailyEnergyWh)
        {
            if (day == todayKey) todayWh += wh;
            if (day.StartsWith(monthPrefix, StringComparison.Ordinal)) monthWh += wh;
            if (day.StartsWith(yearPrefix, StringComparison.Ordinal)) yearWh += wh;
        }

        stats.TodayHours = Math.Round(todaySec / 3600.0, 4);
        stats.MonthHours = Math.Round(monthSec / 3600.0, 4);
        stats.YearHours = Math.Round(yearSec / 3600.0, 4);
        stats.TotalHours = Math.Round(totalSec / 3600.0, 4);

        stats.TodayKwh = Math.Round(todayWh / 1000.0, 5);
        stats.MonthKwh = Math.Round(monthWh / 1000.0, 5);
        stats.YearKwh = Math.Round(yearWh / 1000.0, 5);

        return stats;
    }
}
