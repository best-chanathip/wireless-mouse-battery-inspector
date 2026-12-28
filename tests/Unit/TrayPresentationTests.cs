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
    public void TwoCharacterLabelGetsMoreRoomWithoutOverlappingPicture()
    {
        var r = Fresh(40);
        var status = new DeviceStatus(Dev, r, r);
        var one = TrayPresentation.Layout(Spec(status, label: "M"), 16).ToDictionary(p => p.Kind, p => p.Rect);
        var two = TrayPresentation.Layout(Spec(status, label: "MX"), 16).ToDictionary(p => p.Kind, p => p.Rect);

        Assert.True(two[TrayPresentation.Part.Label].Width > one[TrayPresentation.Part.Label].Width);
        Assert.Equal(two[TrayPresentation.Part.Label].Right, two[TrayPresentation.Part.Picture].Left);
        Assert.Equal(one[TrayPresentation.Part.Number], two[TrayPresentation.Part.Number]);
    }

    [Theory]
    [InlineData("K")]
    [InlineData("MX")]
    public void BatteryAndLabelUseFullWidthWhenNumberIsHidden(string label)
    {
        var r = Fresh(100);
        var spec = Spec(new DeviceStatus(Dev, r, r), TrayPicture.Battery, number: false, label: label);
        var parts = TrayPresentation.Layout(spec, 16).ToDictionary(p => p.Kind, p => p.Rect);
        Assert.True(parts[TrayPresentation.Part.Label].Bottom < parts[TrayPresentation.Part.Picture].Top);
        Assert.True(parts[TrayPresentation.Part.Picture].Width >= 15);

        using var bitmap = TrayPresentation.RenderBitmap(spec);
        var pixels = new List<(int X, int Y)>();
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.G > 150 && pixel.G > pixel.R * 2 && pixel.G > pixel.B)
                pixels.Add((x, y));
        }

        Assert.NotEmpty(pixels);
        Assert.True(pixels.Max(p => p.X) - pixels.Min(p => p.X) + 1 >= 12);
        Assert.True(pixels.Max(p => p.Y) - pixels.Min(p => p.Y) + 1 >= 5);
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

    [Theory]
    [InlineData(0, 3)]
    [InlineData(95, 8)]
    [InlineData(100, 11)]
    public void NumberRemainsLegibleWithPictureAndLabelAt16Pixels(int percentage, int minimumWidth)
    {
        var r = Fresh(percentage);
        var spec = Spec(new DeviceStatus(Dev, r, r), label: "M");
        var numberBox = TrayPresentation.Layout(spec, 16).Single(p => p.Kind == TrayPresentation.Part.Number).Rect;
        using var bitmap = TrayPresentation.RenderBitmap(spec);
        var color = TrayPresentation.ColorOf(spec.Tone).ToArgb();
        var pixels = new List<(int X, int Y)>();
        for (var y = (int)Math.Ceiling(numberBox.Top); y < numberBox.Bottom; y++)
        for (var x = 0; x < bitmap.Width; x++)
            if (bitmap.GetPixel(x, y).ToArgb() == color) pixels.Add((x, y));

        Assert.NotEmpty(pixels);
        Assert.True(pixels.Max(p => p.X) - pixels.Min(p => p.X) + 1 >= minimumWidth);
        Assert.True(pixels.Max(p => p.Y) - pixels.Min(p => p.Y) + 1 >= 7);
    }

    [Fact]
    public void UnknownNumberIsVisibleWithoutPictureOrLabel()
    {
        var spec = Spec(new DeviceStatus(Dev, Offline, null), TrayPicture.None);
        using var bitmap = TrayPresentation.RenderBitmap(spec);
        var color = TrayPresentation.ColorOf(spec.Tone).ToArgb();
        var matchingPixels = 0;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
            if (bitmap.GetPixel(x, y).ToArgb() == color) matchingPixels++;

        Assert.True(matchingPixels >= 20);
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
