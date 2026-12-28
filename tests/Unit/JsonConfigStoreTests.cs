using PeripheralBattery.Application;
using PeripheralBattery.Core;
using PeripheralBattery.Infrastructure;

namespace PeripheralBattery.Tests.Unit;

public sealed class JsonConfigStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pbm-tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void RoundTripsPreferencesAndSettings()
    {
        var store = new JsonConfigStore(ConfigPath);
        var cfg = store.Load();
        cfg.PollIntervalSeconds = 120;
        cfg.Appearance.ShowPercentage = false;
        cfg.SetPreferences(new DevicePreferences("compx:abc", Visible: false, ShowPercentageOverride: true));
        store.Save(cfg);

        var loaded = new JsonConfigStore(ConfigPath).Load();

        Assert.Equal(120, loaded.PollIntervalSeconds);
        Assert.False(loaded.Appearance.ShowPercentage);
        var p = loaded.GetPreferences("compx:abc");
        Assert.False(p.Visible);
        Assert.True(loaded.ShowPercentageFor("compx:abc"));
        Assert.Contains("\"schemaVersion\": 1", File.ReadAllText(ConfigPath));
    }

    [Fact]
    public void MigratesUnversionedFileAndClampsValues()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, """{ "pollIntervalSeconds": 1, "notifications": { "lowBatteryThreshold": 500 } }""");

        var cfg = new JsonConfigStore(ConfigPath).Load();

        Assert.Equal(AppConfig.CurrentSchemaVersion, cfg.SchemaVersion);
        Assert.Equal(AppConfig.MinPollIntervalSeconds, cfg.PollIntervalSeconds);
        Assert.Equal(99, cfg.Notifications.LowBatteryThreshold);
        // Settings added later fall back to their defaults.
        Assert.Equal(TrayPicture.Mouse, cfg.Appearance.Picture);
        Assert.True(cfg.Appearance.ShowShortName);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "schemaVersion": 99, "pollIntervalSeconds": 300 }""")]
    public void UnreadableOrNewerFileIsBackedUpNotOverwritten(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, content);

        var cfg = new JsonConfigStore(ConfigPath).Load();

        Assert.Equal(60, cfg.PollIntervalSeconds);
        var backup = Assert.Single(Directory.GetFiles(_dir, "config.json.*.bak"));
        Assert.Equal(content, File.ReadAllText(backup));
    }
}
