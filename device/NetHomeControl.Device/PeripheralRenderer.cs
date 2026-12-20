namespace NetHomeControl.Device;

/// <summary>
/// Renders human-readable hardware-equivalent peripheral state for the 3 device types
/// defined in docs/HARDWARE.md and docs/WIRING.md.
/// </summary>
public static class PeripheralRenderer
{
    public static string DescribePeripheralState(string type, DeviceState state, double powerW, bool online)
    {
        return type.ToUpperInvariant() switch
        {
            ProtocolDefaults.TypeLight => DescribeLight(state, powerW),
            ProtocolDefaults.TypeFan => DescribeFan(state, powerW),
            ProtocolDefaults.TypeAc => DescribeAc(state, powerW, online),
            _ => $"ON={state.On}, Power={powerW:F2}W"
        };
    }

    private static string DescribeLight(DeviceState state, double powerW)
    {
        int brightness = state.Brightness ?? 0;
        string color = state.Color ?? "#FFD700";
        if (!state.On || brightness == 0)
        {
            return $"[WS2812B 12-LED] OFF | Duty=0% | Power={powerW:F2}W";
        }

        int cappedPct = (int)Math.Round(brightness * 0.60);
        return $"[WS2812B 12-LED] ON | Brightness={brightness}% (USB Cap {cappedPct}%) | Color={color} | Power={powerW:F2}W";
    }

    private static string DescribeFan(DeviceState state, double powerW)
    {
        int speed = state.On ? (state.Speed ?? 0) : 0;
        int dutyPct = speed switch
        {
            1 => 45,
            2 => 70,
            3 => 100,
            _ => 0
        };
        return $"[MX1508 + DC130] {(state.On ? "ON" : "OFF")} | Speed={speed}/3 | GPIO4 PWM={dutyPct}% | GPIO5=LOW | Power={powerW:F2}W";
    }

    private static string DescribeAc(DeviceState state, double powerW, bool online)
    {
        string mode = state.Mode ?? ProtocolDefaults.AcModeCool;
        int temp = state.TempC ?? 25;
        string theme = !state.On
            ? "GRAY (#2B2D30)"
            : mode switch
            {
                ProtocolDefaults.AcModeHeat => "RED/ORANGE (#D94E1F)",
                ProtocolDefaults.AcModeDry => "AMBER (#D4A017)",
                _ => "BLUE (#0077CC)"
            };
        string link = online ? "ONLINE" : "OFFLINE";
        return $"[ST7701S 2.8\"] {(state.On ? $"{mode} {temp}°C" : "OFF")} | Theme={theme} | Link={link} | Power={powerW:F2}W";
    }
}
