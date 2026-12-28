using PeripheralBattery.Application;
using PeripheralBattery.Core;
using PeripheralBattery.Tray.Windows;

namespace PeripheralBattery.Tests.Unit;

public class TrayPresentationTests
{
    private static readonly DateTimeOffset T = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly PeripheralDevice Dev = new("d", "e", "p", "Acme", "Glide", DeviceCategory.Mouse, ConnectionMode.Receiver2_4GHz, DeviceCapabilities.BatteryPercentage);

    private static BatteryReading Fresh(int pct, ChargeState cs = ChargeState.Discharging) =>
        new("d", pct, PercentageAccuracy.Exact, cs, ConnectionState.Online, ReadingQuality.Fresh, T);

    private static readonly BatteryReading Offline =
        BatteryReading.Failure("d", ReadingQuality.Unavailable, ConnectionState.Offline, T, "no-reply");

    private static IconSpec Spec(DeviceStatus s, TrayPicture pic = TrayPicture.Mouse, bool number = true, string? label = null) =>
        TrayPresentation.SpecFor(s, pic, number, label, colorCoded: true, size: 16);

    [Theory]
    [InlineData(100, "Green")]
    [InlineData(76, "Green")]
    [InlineData(75, "Yellow")]
    [InlineData(51, "Yellow")]
    [InlineData(50, "Orange")]
    [InlineData(26, "Orange")]
    [InlineData(25, "Red")]
    [InlineData(1, "Red")]
    public void FourColorBands(int pct, string tone)
    {
        var r = Fresh(pct);
        Assert.Equal(tone, Spec(new DeviceStatus(Dev, r, r)).Tone.ToString());
    }

    [Fact]
    public void ChargingIsBlue()
    {
        var r = Fresh(10, ChargeState.Charging);
        Assert.Equal("Charging", Spec(new DeviceStatus(Dev, r, r)).Tone.ToString());
    }

    [Fact]
    public void OfflineShowsLastValueGreyedOrQuestionMarkNeverZero()
    {
        var stale = Spec(new DeviceStatus(Dev, Offline, Fresh(64)));
        Assert.Equal("Inactive", stale.Tone.ToString());
        Assert.Equal("64", stale.Number);

        var unknown = Spec(new DeviceStatus(Dev, Offline, null));
        Assert.Equal("?", unknown.Number);
        Assert.Null(unknown.Level);
    }

    [Fact]
    public void NoPictureForcesNumber()
    {
        var r = Fresh(40);
        Assert.Equal("40", Spec(new DeviceStatus(Dev, r, r), TrayPicture.None, number: false).Number);
        Assert.Null(Spec(new DeviceStatus(Dev, r, r), TrayPicture.Battery, number: false).Number);
    }

    [Fact]
    public void LayoutPutsLabelBesidePictureAndNumberBelow()
    {
        var r = Fresh(40);
        var parts = TrayPresentation.Layout(Spec(new DeviceStatus(Dev, r, r), label: "K"), 32).ToDictionary(p => p.Kind.ToString(), p => p.Rect);

        Assert.True(parts["Label"].Right <= parts["Picture"].Left + 0.01f);
        Assert.Equal(parts["Label"].Top, parts["Picture"].Top);
        Assert.True(parts["Number"].Top >= parts["Picture"].Bottom - 0.01f);
        Assert.Equal(parts["Label"].Left, parts["Number"].Left);
    }

    [Fact]
    public void TooltipMentionsStaleValueAndFitsWindowsLimit()
    {
        var tip = TrayPresentation.Tooltip(new string('x', 200), new DeviceStatus(Dev, Offline, Fresh(64)));
        Assert.True(tip.Length <= TrayPresentation.MaxTooltipLength);

        var normal = TrayPresentation.Tooltip("Acme Glide", new DeviceStatus(Dev, Offline, Fresh(64)));
        Assert.Contains("Offline", normal);
        Assert.Contains("Last: 64%", normal);
    }

    [Theory]
    [InlineData(TrayPicture.Mouse, true, "M")]
    [InlineData(TrayPicture.Battery, false, null)]
    [InlineData(TrayPicture.None, true, "LK")]
    public void RendersEveryLayoutAtTraySizes(TrayPicture pic, bool number, string? label)
    {
        var r = Fresh(100);
        foreach (var size in new[] { 16, 20, 24, 32 })
        {
            using var icon = TrayPresentation.Render(Spec(new DeviceStatus(Dev, r, r), pic, number, label) with { Size = size });
            Assert.Equal(size, icon.Width);
        }
    }

    [Fact]
    public void ShortNameDefaultsToFirstLetterAndIsTrimmedToTwoChars()
    {
        var cfg = new AppConfig();
        Assert.Equal("G", cfg.ShortNameFor("d", "glide Pro"));

        cfg.SetPreferences(new DevicePreferences("d", ShortName: "  ACME "));
        cfg.Normalize();
        Assert.Equal("AC", cfg.ShortNameFor("d", "Glide"));
    }
}
