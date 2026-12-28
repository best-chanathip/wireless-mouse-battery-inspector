using PeripheralBattery.Core;

namespace PeripheralBattery.Providers.Logitech;

internal static class HidppFeatures
{
    public const ushort Root = 0x0000;
    public const ushort DeviceInformation = 0x0003;
    public const ushort DeviceNameType = 0x0005;
    public const ushort BatteryStatus = 0x1000;
    public const ushort BatteryVoltage = 0x1001;
    public const ushort UnifiedBattery = 0x1004;

    /// <summary>Preferred order when a device exposes several battery features.</summary>
    public static readonly ushort[] BatteryFeatures = [UnifiedBattery, BatteryStatus, BatteryVoltage];
}

public sealed record DecodedBattery(int? Percentage, PercentageAccuracy Accuracy, ChargeState ChargeState, string? Detail);

/// <summary>Decodes battery feature payloads (parameter bytes, i.e. after the 4-byte HID++ header).</summary>
public static class HidppBatteryDecoder
{
    /// <summary>0x1004 UnifiedBattery getStatus (function 1).</summary>
    public static DecodedBattery DecodeUnified(ReadOnlySpan<byte> p, bool stateOfChargeSupported)
    {
        var level = p[1];
        var levelName = (level & 0x08) != 0 ? "full" : (level & 0x04) != 0 ? "good" : (level & 0x02) != 0 ? "low" : (level & 0x01) != 0 ? "critical" : "unknown";
        var charge = p[2] switch
        {
            0 => ChargeState.Discharging,
            1 or 2 => ChargeState.Charging,
            3 => ChargeState.Full,
            _ => ChargeState.Unknown,
        };

        if (stateOfChargeSupported && p[0] <= 100)
            return new(p[0], PercentageAccuracy.Exact, charge, $"level={levelName}");

        // Coarse level only: approximate value, flagged as such.
        int? approx = levelName switch { "full" => 90, "good" => 50, "low" => 20, "critical" => 5, _ => null };
        return new(approx, approx is null ? PercentageAccuracy.None : PercentageAccuracy.Approximate, charge, $"coarse level={levelName}");
    }

    /// <summary>0x1000 BatteryStatus getBatteryLevelStatus (function 0).</summary>
    public static DecodedBattery DecodeStatus(ReadOnlySpan<byte> p)
    {
        var charge = p[2] switch
        {
            0 => ChargeState.Discharging,
            1 or 2 or 4 => ChargeState.Charging,
            3 => ChargeState.Full,
            _ => ChargeState.Unknown,
        };
        int? pct = p[0] is > 0 and <= 100 ? p[0] : null;
        return new(pct, pct is null ? PercentageAccuracy.None : PercentageAccuracy.Exact, charge, $"status={p[2]}");
    }

    /// <summary>0x1001 BatteryVoltage getBatteryInfo (function 0). Percentage is a generic Li-ion estimate.</summary>
    public static DecodedBattery DecodeVoltage(ReadOnlySpan<byte> p)
    {
        var mv = (p[0] << 8) | p[1];
        var flags = p[2];
        var charge = (flags & 0x80) == 0
            ? ChargeState.Discharging
            : (flags & 0x07) switch { 0 => ChargeState.Charging, 1 => ChargeState.Full, 2 => ChargeState.Charging, _ => ChargeState.Unknown };
        int? pct = mv == 0 ? null : EstimateLiIonPercent(mv);
        return new(pct, pct is null ? PercentageAccuracy.None : PercentageAccuracy.Approximate, charge, $"voltage={mv}mV");
    }

    // Generic single-cell Li-ion discharge approximation (mV -> %); not device-calibrated.
    private static readonly (int Mv, int Pct)[] Curve =
        [(3500, 0), (3600, 8), (3650, 15), (3700, 25), (3750, 40), (3800, 50), (3900, 65), (4000, 80), (4100, 90), (4200, 100)];

    public static int EstimateLiIonPercent(int mv)
    {
        if (mv <= Curve[0].Mv) return 0;
        if (mv >= Curve[^1].Mv) return 100;
        for (var i = 1; i < Curve.Length; i++)
        {
            if (mv > Curve[i].Mv) continue;
            var (m0, p0) = Curve[i - 1];
            var (m1, p1) = Curve[i];
            return p0 + (int)Math.Round((double)(mv - m0) * (p1 - p0) / (m1 - m0));
        }
        return 100;
    }
}
