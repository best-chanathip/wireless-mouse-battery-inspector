using PeripheralBattery.Core;

namespace PeripheralBattery.Application;

public sealed record LowBatteryAlert(DeviceStatus Status, int Percentage, int Threshold);

/// <summary>
/// Decides when to raise a low-battery notification (FR-15): once per device when a fresh, discharging reading is at
/// or below the threshold; re-armed only after a fresh reading rises above the threshold again.
/// </summary>
public sealed class LowBatteryAlerts
{
    private readonly HashSet<string> _alerted = [];

    public IReadOnlyList<LowBatteryAlert> Evaluate(MonitorSnapshot snapshot, AppConfig config)
    {
        var alerts = new List<LowBatteryAlert>();
        foreach (var s in snapshot.Devices)
        {
            var id = s.Device.DeviceId;
            var r = s.Current;
            if (r.Quality != ReadingQuality.Fresh || r.Percentage is not { } pct) continue;

            var threshold = config.LowThresholdFor(id);
            if (pct > threshold)
            {
                _alerted.Remove(id);
                continue;
            }

            if (!config.Notifications.Enabled || !config.GetPreferences(id).Visible) continue;
            if (r.ChargeState is ChargeState.Charging or ChargeState.Full) continue;
            if (_alerted.Add(id)) alerts.Add(new LowBatteryAlert(s, pct, threshold));
        }
        return alerts;
    }
}
