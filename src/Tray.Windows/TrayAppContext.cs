using PeripheralBattery.Application;
using PeripheralBattery.Core;
using PeripheralBattery.Infrastructure;
using PeripheralBattery.Platforms.Windows;
using PeripheralBattery.Providers.Compx;
using PeripheralBattery.Providers.Logitech;

namespace PeripheralBattery.Tray.Windows;

internal sealed class TrayAppContext : ApplicationContext
{
    public const string StartupValueName = "WirelessMouseBatteryHub";
    private const string LegacyStartupValueName = "PeripheralBatteryMonitor";

    private readonly JsonConfigStore _store;
    private readonly WindowsStartupRegistration _startup;
    private readonly WindowsDeviceChangeNotifier _notifier = new();
    private readonly BackgroundMonitor _monitor;
    private readonly Control _invoker = new();
    private readonly ContextMenuStrip _menu;
    private readonly NotifyIcon _appIcon;
    private readonly Dictionary<string, (NotifyIcon Icon, IconSpec Spec)> _deviceIcons = new();
    private readonly LowBatteryAlerts _alerts = new();
    private StatusForm? _form;
    private bool _exiting;

    public TrayAppContext(bool openWindow)
    {
        _invoker.CreateControl();
        _store = new JsonConfigStore(JsonConfigStore.DefaultWindowsPath());
        try { _store.ImportIfMissing(JsonConfigStore.LegacyWindowsPath()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write("config-import", ex); }
        Config = _store.Load();

        _startup = new WindowsStartupRegistration(StartupValueName, WindowsStartupRegistration.CommandFor(Environment.ProcessPath!));
        MigrateLegacyStartup();
        SyncStartupWithOs();

        var transport = new WindowsHidTransport();
        var service = new MonitorService(new WindowsHidDiscovery(), [new LogitechHidppProvider(transport), new CompxProvider(transport)]);
        _monitor = new BackgroundMonitor(service, _notifier, () => TimeSpan.FromSeconds(Config.PollIntervalSeconds));
        _monitor.Updated += snapshot => Post(() => Apply(snapshot));
        _monitor.Faulted += ex => ErrorLog.Write("monitor", ex);

        _menu = BuildMenu();
        _appIcon = new NotifyIcon
        {
            Icon = AppInfo.IconOfSize(IconSize),
            Text = $"{AppInfo.Name}\nSearching for devices…",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _appIcon.MouseClick += OnIconClick;
        _appIcon.BalloonTipClicked += (_, _) => ShowStatusWindow();

        _monitor.Start();
        if (openWindow) ShowStatusWindow();
    }

    public AppConfig Config { get; }
    public MonitorSnapshot Latest { get; private set; } = new([], DateTimeOffset.MinValue);
    public string ConfigPath => _store.Path;

    private static int IconSize => SystemInformation.SmallIconSize.Width;

    public string DisplayName(PeripheralDevice d) =>
        Config.GetPreferences(d.DeviceId).Alias is { Length: > 0 } alias ? alias : $"{d.Vendor} {d.Model}";

    /// <summary>Short name for the tray, defaulting to the first letter of the model (not the vendor, which is often shared).</summary>
    public string ShortName(PeripheralDevice d) =>
        Config.ShortNameFor(d.DeviceId, Config.GetPreferences(d.DeviceId).Alias is { Length: > 0 } alias ? alias : d.Model);

    public IconSpec IconSpecFor(DeviceStatus s, int size)
    {
        var id = s.Device.DeviceId;
        var a = Config.Appearance;
        return TrayPresentation.SpecFor(s, a.Picture, Config.ShowPercentageFor(id), a.ShowShortName ? ShortName(s.Device) : null, a.ColorCoded, size);
    }

    public void Post(Action action)
    {
        if (_exiting || _invoker.IsDisposed) return;
        try { _invoker.BeginInvoke(action); } catch (InvalidOperationException) { }
    }

    public void SaveConfig()
    {
        try { _store.Save(Config); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("config", ex);
            MessageBox.Show($"Could not save settings:\n{ex.Message}", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        Apply(Latest);
    }

    public void UpdatePreferences(DevicePreferences prefs)
    {
        Config.SetPreferences(prefs);
        SaveConfig();
    }

    public bool StartupEnabled => _startup.IsEnabled();

    public bool TrySetStartup(bool enabled)
    {
        try
        {
            _startup.SetEnabled(enabled);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            ErrorLog.Write("startup", ex);
            MessageBox.Show($"Could not change startup setting:\n{ex.Message}", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        Config.StartWithOs = _startup.IsEnabled();
        SaveConfig();
        return Config.StartWithOs == enabled;
    }

    public void RefreshNow() => _monitor.RefreshNow();

    /// <summary>Shows a sample notification so the user can check that Windows (Focus assist, app settings) lets it through.</summary>
    public void ShowTestNotification()
    {
        var icon = _deviceIcons.Values.Select(e => e.Icon).FirstOrDefault() ?? _appIcon;
        icon.ShowBalloonTip(5000, "Test notification",
            $"Low-battery alerts appear like this when a mouse drops to {Config.Notifications.LowBatteryThreshold}% or below.", ToolTipIcon.Info);
    }

    public void ShowStatusWindow()
    {
        if (_form is null || _form.IsDisposed)
        {
            _form = new StatusForm(this);
            _form.UpdateStatuses(Latest);
        }
        _form.Show();
        if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
        _form.Activate();
    }

    /// <summary>Moves a startup entry created under the old product name to the new one, keeping the user's choice.</summary>
    private void MigrateLegacyStartup()
    {
        try
        {
            var legacy = new WindowsStartupRegistration(LegacyStartupValueName, "");
            var wasEnabled = legacy.IsEnabled();
            if (!wasEnabled && !legacy.IsRegisteredForOtherPath()) return;
            legacy.SetEnabled(false);
            if (wasEnabled && !_startup.IsEnabled()) _startup.SetEnabled(true);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("startup-migrate", ex);
        }
    }

    /// <summary>The OS state wins over the JSON value (user may have toggled it in Task Manager).</summary>
    private void SyncStartupWithOs()
    {
        try
        {
            var enabled = _startup.IsEnabled();
            if (enabled && _startup.IsRegisteredForOtherPath()) _startup.SetEnabled(true);
            if (Config.StartWithOs != enabled)
            {
                Config.StartWithOs = enabled;
                _store.Save(Config);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("startup-sync", ex);
        }
    }

    private void Apply(MonitorSnapshot snapshot)
    {
        if (_exiting) return;
        Latest = snapshot;
        var size = IconSize;
        var shown = new HashSet<string>();

        foreach (var s in snapshot.Devices)
        {
            var id = s.Device.DeviceId;
            if (!Config.GetPreferences(id).Visible) continue;
            shown.Add(id);

            var spec = IconSpecFor(s, size);
            if (!_deviceIcons.TryGetValue(id, out var entry))
            {
                var ni = new NotifyIcon { ContextMenuStrip = _menu };
                ni.MouseClick += OnIconClick;
                ni.BalloonTipClicked += (_, _) => ShowStatusWindow();
                entry = (ni, default);
            }
            if (entry.Spec != spec)
            {
                var old = entry.Icon.Icon;
                entry.Icon.Icon = TrayPresentation.Render(spec);
                old?.Dispose();
            }
            entry.Icon.Text = TrayPresentation.Tooltip(DisplayName(s.Device), s);
            entry.Icon.Visible = true;
            _deviceIcons[id] = (entry.Icon, spec);
        }

        foreach (var id in _deviceIcons.Keys.Where(k => !shown.Contains(k)).ToList())
        {
            RemoveIcon(_deviceIcons[id].Icon);
            _deviceIcons.Remove(id);
        }

        // Keep one icon so the menu stays reachable when every device icon is hidden or nothing is found.
        _appIcon.Visible = _deviceIcons.Count == 0;
        _appIcon.Text = snapshot.Devices.Count == 0
            ? $"{AppInfo.Name}\nNo supported devices found"
            : $"{AppInfo.Name}\nAll device icons hidden";

        // On Windows 10/11 a NotifyIcon balloon is shown as a toast and kept in the notification center.
        foreach (var alert in _alerts.Evaluate(snapshot, Config))
        {
            if (!_deviceIcons.TryGetValue(alert.Status.Device.DeviceId, out var entry)) continue;
            entry.Icon.ShowBalloonTip(10000, $"Low battery: {DisplayName(alert.Status.Device)}",
                $"{TrayPresentation.BatteryText(alert.Status.Current)} left (alert at {alert.Threshold}% or below). Time to charge.",
                ToolTipIcon.Warning);
        }

        if (_form is { IsDisposed: false }) _form.UpdateStatuses(snapshot);
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem($"Open {AppInfo.Name}", null, (_, _) => ShowStatusWindow());
        open.Font = new Font(open.Font, FontStyle.Bold);
        menu.Items.Add(open);
        menu.Items.Add(new ToolStripMenuItem("Refresh now", null, (_, _) => RefreshNow()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()));
        return menu;
    }

    private void OnIconClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) ShowStatusWindow();
    }

    private static void RemoveIcon(NotifyIcon ni)
    {
        ni.Visible = false;
        ni.Icon?.Dispose();
        ni.Dispose();
    }

    protected override void ExitThreadCore()
    {
        if (_exiting) return;
        _exiting = true;
        try { _monitor.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5)); } catch (Exception ex) { ErrorLog.Write("shutdown", ex); }
        _notifier.Dispose();
        foreach (var (icon, _) in _deviceIcons.Values) RemoveIcon(icon);
        _deviceIcons.Clear();
        RemoveIcon(_appIcon);
        _form?.Dispose();
        _menu.Dispose();
        _invoker.Dispose();
        base.ExitThreadCore();
    }
}
