using PeripheralBattery.Application;
using PeripheralBattery.Core;

namespace PeripheralBattery.Tests.Unit;

public sealed class LowBatteryAlertsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly PeripheralDevice Mouse = new("compx:abc", "ep", "compx", "Acme", "Glide", DeviceCategory.Mouse,
        ConnectionMode.Receiver2_4GHz, DeviceCapabilities.BatteryPercentage);

    private static AppConfig Config(int threshold = 20) =>
        new() { Notifications = new NotificationConfig { Enabled = true, LowBatteryThreshold = threshold } };

    private static MonitorSnapshot Snap(int? pct, ChargeState charge = ChargeState.Discharging, ReadingQuality q = ReadingQuality.Fresh)
    {
        var r = new BatteryReading(Mouse.DeviceId, pct, PercentageAccuracy.Exact, charge, ConnectionState.Online, q, T0);
        return new([new DeviceStatus(Mouse, r, r)], T0);
    }

    [Fact]
    public void AlertsOnceBelowThresholdAndRearmsOnlyAfterRisingAbove()
    {
        var alerts = new LowBatteryAlerts();
        var cfg = Config();

        Assert.Empty(alerts.Evaluate(Snap(25), cfg));
        var first = Assert.Single(alerts.Evaluate(Snap(20), cfg));
        Assert.Equal(20, first.Percentage);
        Assert.Empty(alerts.Evaluate(Snap(15), cfg));
        Assert.Empty(alerts.Evaluate(Snap(15, q: ReadingQuality.Stale), cfg));
        Assert.Empty(alerts.Evaluate(Snap(15, ChargeState.Charging), cfg));
        Assert.Empty(alerts.Evaluate(Snap(80, ChargeState.Charging), cfg));
        Assert.Single(alerts.Evaluate(Snap(19), cfg));
    }

    [Fact]
    public void SkipsChargingDisabledHiddenAndUsesPerDeviceThreshold()
    {
        Assert.Empty(new LowBatteryAlerts().Evaluate(Snap(10, ChargeState.Charging), Config()));

        var disabled = Config();
        disabled.Notifications.Enabled = false;
        Assert.Empty(new LowBatteryAlerts().Evaluate(Snap(10), disabled));

        var hidden = Config();
        hidden.SetPreferences(new DevicePreferences(Mouse.DeviceId, Visible: false));
        Assert.Empty(new LowBatteryAlerts().Evaluate(Snap(10), hidden));

        var custom = Config();
        custom.SetPreferences(new DevicePreferences(Mouse.DeviceId, ThresholdOverride: 50));
        Assert.Equal(50, Assert.Single(new LowBatteryAlerts().Evaluate(Snap(45), custom)).Threshold);
    }
}
