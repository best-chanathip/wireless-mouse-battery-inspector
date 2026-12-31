using PeripheralBattery.Core;

namespace PeripheralBattery.Application;

public interface IConfigStore
{
    AppConfig Load();
    void Save(AppConfig config);
}

public sealed class AppConfig
{
    public const int CurrentSchemaVersion = 1;
    public const int MinPollIntervalSeconds = 10;
    public const int MaxPollIntervalSeconds = 3600;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public int PollIntervalSeconds { get; set; } = 60;
    public bool StartWithOs { get; set; }
    public AppearanceConfig Appearance { get; set; } = new();
    public NotificationConfig Notifications { get; set; } = new();
    public List<DevicePreferences> Devices { get; set; } = [];

    public DevicePreferences GetPreferences(string deviceId) =>
        Devices.FirstOrDefault(d => d.DeviceId == deviceId) ?? new DevicePreferences(deviceId);

    public void SetPreferences(DevicePreferences prefs)
    {
        Devices.RemoveAll(d => d.DeviceId == prefs.DeviceId);
        Devices.Add(prefs);
    }

    public bool ShowPercentageFor(string deviceId) =>
        GetPreferences(deviceId).ShowPercentageOverride ?? Appearance.ShowPercentage;

    public int LowThresholdFor(string deviceId) =>
        GetPreferences(deviceId).ThresholdOverride ?? Notifications.LowBatteryThreshold;

    public const int MaxShortNameLength = 2;

    /// <summary>User-set short name, else the first letter of the alias/model (e.g. "Glide Pro" → "G").</summary>
    public string ShortNameFor(string deviceId, string displayName) =>
        GetPreferences(deviceId).ShortName is { Length: > 0 } s
            ? s
            : displayName.Trim() is { Length: > 0 } n ? n[..1].ToUpperInvariant() : "?";

    /// <summary>Clamps out-of-range values (e.g. from a hand-edited file) to safe ones.</summary>
    public AppConfig Normalize()
    {
        SchemaVersion = CurrentSchemaVersion;
        PollIntervalSeconds = Math.Clamp(PollIntervalSeconds, MinPollIntervalSeconds, MaxPollIntervalSeconds);
        Appearance ??= new();
        Notifications ??= new();
        Notifications.LowBatteryThreshold = Math.Clamp(Notifications.LowBatteryThreshold, 1, 99);
        Devices = (Devices ?? [])
            .Where(d => !string.IsNullOrWhiteSpace(d?.DeviceId))
            .GroupBy(d => d.DeviceId).Select(g => g.Last())
            .Select(d => d with
            {
                ThresholdOverride = d.ThresholdOverride is { } t ? Math.Clamp(t, 1, 99) : null,
                ShortName = d.ShortName?.Trim() is { Length: > 0 } s ? s[..Math.Min(s.Length, MaxShortNameLength)] : null,
            })
            .ToList();
        return this;
    }
}

public sealed class AppearanceConfig
{
    public TrayPicture Picture { get; set; } = TrayPicture.Mouse;
    public bool ShowPercentage { get; set; } = true;
    public bool ShowShortName { get; set; } = true;
    public bool ColorCoded { get; set; } = true;
}

/// <summary>Picture drawn on each device's tray icon (above the number when both are shown).</summary>
public enum TrayPicture { Mouse, Battery, None }

public sealed class NotificationConfig
{
    public bool Enabled { get; set; } = true;
    public int LowBatteryThreshold { get; set; } = 20;
}
