using PeripheralBattery.Application;
using PeripheralBattery.Core;

namespace PeripheralBattery.Tray.Windows;

/// <summary>Device status list + settings. Changes are applied and saved immediately.</summary>
internal sealed class StatusForm : Form
{
    private const string PctDefault = "Default", PctOn = "Show", PctOff = "Hide";
    private const int PreviewSize = 32;

    private static readonly (TrayPicture Value, string Text)[] Pictures =
    [
        (TrayPicture.Mouse, "Mouse"),
        (TrayPicture.Battery, "Battery"),
        (TrayPicture.None, "None (number only)"),
    ];

    private readonly TrayAppContext _app;
    private readonly DataGridView _grid = new();
    private readonly DataGridViewImageColumn _colPreview = new() { HeaderText = "Icon", Width = 48, ImageLayout = DataGridViewImageCellLayout.Normal, ReadOnly = true };
    private readonly DataGridViewCheckBoxColumn _colVisible = new() { HeaderText = "In tray", Width = 56 };
    private readonly DataGridViewTextBoxColumn _colShort = new() { HeaderText = "Short name", Width = 76, MaxInputLength = AppConfig.MaxShortNameLength, ToolTipText = $"Up to {AppConfig.MaxShortNameLength} characters shown next to the picture. Clear to use the first letter." };
    private readonly DataGridViewComboBoxColumn _colPct = new() { HeaderText = "Number", Width = 76, FlatStyle = FlatStyle.Flat };
    private readonly DataGridViewTextBoxColumn _colName = new() { HeaderText = "Device", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 150 };
    private readonly DataGridViewTextBoxColumn _colBattery = new() { HeaderText = "Battery", ReadOnly = true, Width = 62 };
    private readonly DataGridViewTextBoxColumn _colStatus = new() { HeaderText = "Status", ReadOnly = true, Width = 170 };
    private readonly DataGridViewTextBoxColumn _colUpdated = new() { HeaderText = "Last reading", ReadOnly = true, Width = 86 };

    private readonly NumericUpDown _interval = new() { Minimum = AppConfig.MinPollIntervalSeconds, Maximum = AppConfig.MaxPollIntervalSeconds, Width = 80 };
    private readonly ComboBox _picture = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly CheckBox _showPct = new() { Text = "Show percentage number (below the picture)", AutoSize = true };
    private readonly CheckBox _showShort = new() { Text = "Show short name on tray icon", AutoSize = true };
    private readonly CheckBox _colored = new() { Text = "Color by level (green > 75 · yellow > 50 · orange > 25 · red ≤ 25 · blue = charging)", AutoSize = true };
    private readonly CheckBox _startup = new() { Text = "Start with Windows", AutoSize = true };
    private readonly CheckBox _notify = new() { Text = "Windows notification when battery is at or below", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly NumericUpDown _threshold = new() { Minimum = 1, Maximum = 99, Width = 56, Anchor = AnchorStyles.Left };
    private readonly Label _footer = new() { AutoSize = false, AutoEllipsis = true, Dock = DockStyle.Fill, Height = 22, ForeColor = SystemColors.GrayText, TextAlign = ContentAlignment.MiddleLeft };
    private bool _updating;

    public StatusForm(TrayAppContext app)
    {
        _app = app;
        Text = AppInfo.Name;
        Icon = AppInfo.Icon;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont ?? Font;
        MinimumSize = new Size(760, 480);
        Size = new Size(860, 540);
        ShowInTaskbar = true;

        BuildGrid();
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(10) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_grid, 0, 0);
        layout.Controls.Add(BuildSettings(), 0, 1);
        layout.Controls.Add(BuildButtons(), 0, 2);
        layout.Controls.Add(_footer, 0, 3);
        Controls.Add(layout);

        LoadSettings();
        Activated += (_, _) => SyncStartupCheckbox();
    }

    public void UpdateStatuses(MonitorSnapshot snapshot)
    {
        _updating = true;
        try
        {
            var added = false;
            var previewPx = (int)Math.Round(PreviewSize * DeviceDpi / 96.0);
            foreach (var s in snapshot.Devices)
            {
                var row = _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => (string?)r.Tag == s.Device.DeviceId);
                if (row is null)
                {
                    row = _grid.Rows[_grid.Rows.Add()];
                    row.Tag = s.Device.DeviceId;
                    added = true;
                }
                var prefs = _app.Config.GetPreferences(s.Device.DeviceId);

                var previewCell = row.Cells[_colPreview.Index];
                var old = previewCell.Value as Image;
                previewCell.Value = TrayPresentation.RenderBitmap(_app.IconSpecFor(s, previewPx));
                old?.Dispose();

                SetIfChanged(row.Cells[_colVisible.Index], prefs.Visible);
                SetIfChanged(row.Cells[_colShort.Index], _app.ShortName(s.Device));
                SetIfChanged(row.Cells[_colPct.Index], prefs.ShowPercentageOverride switch { true => PctOn, false => PctOff, null => PctDefault });
                row.Cells[_colName.Index].Value = _app.DisplayName(s.Device);
                row.Cells[_colName.Index].ToolTipText = $"{s.Device.Vendor} {s.Device.Model}\n{s.Device.ConnectionMode} via {s.Device.ProviderId}\nId: {s.Device.DeviceId}";

                var stale = s.Current.Quality != ReadingQuality.Fresh;
                var shown = stale && s.LastSuccessful is { } last ? last : s.Current;
                row.Cells[_colBattery.Index].Value = TrayPresentation.BatteryText(shown);
                row.Cells[_colBattery.Index].Style.ForeColor = stale ? SystemColors.GrayText : SystemColors.ControlText;
                row.Cells[_colStatus.Index].Value = TrayPresentation.StatusText(s) + (stale && s.LastSuccessful is not null ? " — showing last value" : "");
                row.Cells[_colUpdated.Index].Value = s.LastSuccessful?.ObservedAtUtc.ToLocalTime().ToString("HH:mm:ss") ?? "never";
            }
            // A freshly added first row becomes the current cell; a current checkbox cell paints its stale editing
            // value instead of Value, so don't leave one selected.
            if (added && !_grid.IsCurrentCellInEditMode) _grid.CurrentCell = null;
            _footer.Text = snapshot.UpdatedAtUtc == DateTimeOffset.MinValue
                ? "Searching for devices…"
                : $"Updated {snapshot.UpdatedAtUtc.ToLocalTime():HH:mm:ss} · {snapshot.Devices.Count} device(s) · Settings: {FriendlyPath(_app.ConfigPath)}";
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>Shows %LOCALAPPDATA% instead of the user's profile path (keeps screenshots free of user names).</summary>
    private static string FriendlyPath(string path)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return path.StartsWith(local, StringComparison.OrdinalIgnoreCase) ? "%LOCALAPPDATA%" + path[local.Length..] : path;
    }

    private void SetIfChanged(DataGridViewCell cell, object value)
    {
        // Don't fight the user while they are editing this cell.
        if (cell == _grid.CurrentCell && _grid.IsCurrentCellInEditMode) return;
        if (!Equals(cell.Value, value)) cell.Value = value;
    }

    private void BuildGrid()
    {
        _colPct.Items.AddRange(PctDefault, PctOn, PctOff);
        _colPreview.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        _colPreview.DefaultCellStyle.NullValue = null;
        _colPreview.DefaultCellStyle.SelectionBackColor = SystemColors.Window;
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.BorderStyle = BorderStyle.FixedSingle;
        _grid.RowTemplate.Height = (int)Math.Round((PreviewSize + 8) * DeviceDpi / 96.0);
        _grid.Columns.AddRange(_colPreview, _colVisible, _colShort, _colPct, _colName, _colBattery, _colStatus, _colUpdated);
        foreach (DataGridViewColumn c in _grid.Columns)
            if (c != _colPreview) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;

        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            // Commit checkbox/combo changes immediately; text cells commit when editing ends.
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell?.OwningColumn != _colShort) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += OnCellChanged;
        _grid.DataError += (_, e) => e.ThrowException = false;
        FormClosed += (_, _) =>
        {
            foreach (DataGridViewRow r in _grid.Rows) (r.Cells[_colPreview.Index].Value as Image)?.Dispose();
        };
    }

    private void OnCellChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (_updating || e.RowIndex < 0 || _grid.Rows[e.RowIndex].Tag is not string id) return;
        var cell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
        var prefs = _app.Config.GetPreferences(id);
        if (e.ColumnIndex == _colVisible.Index)
            prefs = prefs with { Visible = cell.Value is true };
        else if (e.ColumnIndex == _colPct.Index)
            prefs = prefs with { ShowPercentageOverride = (cell.Value as string) switch { PctOn => true, PctOff => false, _ => null } };
        else if (e.ColumnIndex == _colShort.Index)
            prefs = prefs with { ShortName = (cell.Value as string)?.Trim() is { Length: > 0 } s ? s : null };
        else
            return;
        _app.UpdatePreferences(prefs);
    }

    private Control BuildSettings()
    {
        var box = new GroupBox { Text = "Tray icons && settings", Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(10, 6, 10, 8) };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _picture.Items.AddRange(Pictures.Select(p => (object)p.Text).ToArray());

        var row = 0;
        t.Controls.Add(Caption("Picture on tray icon:"), 0, row);
        t.Controls.Add(_picture, 1, row++);
        foreach (var cb in new[] { _showPct, _showShort, _colored })
        {
            t.Controls.Add(cb, 0, row);
            t.SetColumnSpan(cb, 2);
            row++;
        }
        t.Controls.Add(Caption("Refresh every (seconds):"), 0, row);
        t.Controls.Add(_interval, 1, row++);
        t.Controls.Add(_startup, 0, row);
        t.SetColumnSpan(_startup, 2);
        row++;
        var testNotify = new Button { Text = "Test", AutoSize = true, Anchor = AnchorStyles.Left };
        testNotify.Click += (_, _) => _app.ShowTestNotification();
        var notifyRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        notifyRow.Controls.AddRange([_notify, _threshold, new Label { Text = "%", AutoSize = true, Anchor = AnchorStyles.Left }, testNotify]);
        t.Controls.Add(notifyRow, 0, row);
        t.SetColumnSpan(notifyRow, 2);
        box.Controls.Add(t);

        _picture.SelectedIndexChanged += (_, _) =>
        {
            Change(c => c.Appearance.Picture = Pictures[_picture.SelectedIndex].Value);
            UpdatePercentageCheckbox();
        };
        _showPct.CheckedChanged += (_, _) => Change(c => c.Appearance.ShowPercentage = _showPct.Checked);
        _showShort.CheckedChanged += (_, _) => Change(c => c.Appearance.ShowShortName = _showShort.Checked);
        _colored.CheckedChanged += (_, _) => Change(c => c.Appearance.ColorCoded = _colored.Checked);
        _interval.ValueChanged += (_, _) => Change(c => c.PollIntervalSeconds = (int)_interval.Value);
        _notify.CheckedChanged += (_, _) =>
        {
            _threshold.Enabled = _notify.Checked;
            Change(c => c.Notifications.Enabled = _notify.Checked);
        };
        _threshold.ValueChanged += (_, _) => Change(c => c.Notifications.LowBatteryThreshold = (int)_threshold.Value);
        _startup.CheckedChanged += (_, _) =>
        {
            if (_updating) return;
            if (!_app.TrySetStartup(_startup.Checked)) SyncStartupCheckbox();
        };
        return box;
    }

    /// <summary>With no picture the number is the only content, so it is always shown.</summary>
    private void UpdatePercentageCheckbox()
    {
        var none = _app.Config.Appearance.Picture == TrayPicture.None;
        _showPct.Enabled = !none;
        var wasUpdating = _updating;
        _updating = true;
        _showPct.Checked = none || _app.Config.Appearance.ShowPercentage;
        _updating = wasUpdating;
    }

    private Control BuildButtons()
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        var refresh = new Button { Text = "Refresh now", AutoSize = true };
        refresh.Click += (_, _) => _app.RefreshNow();
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (_, _) => Close();
        panel.Controls.Add(refresh);
        panel.Controls.Add(close);
        CancelButton = close;
        return panel;
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0) };

    private void LoadSettings()
    {
        _updating = true;
        var a = _app.Config.Appearance;
        _interval.Value = _app.Config.PollIntervalSeconds;
        _picture.SelectedIndex = Math.Max(0, Array.FindIndex(Pictures, p => p.Value == a.Picture));
        _showShort.Checked = a.ShowShortName;
        _colored.Checked = a.ColorCoded;
        _notify.Checked = _app.Config.Notifications.Enabled;
        _threshold.Value = _app.Config.Notifications.LowBatteryThreshold;
        _threshold.Enabled = _notify.Checked;
        _updating = false;
        UpdatePercentageCheckbox();
        SyncStartupCheckbox();
    }

    private void SyncStartupCheckbox()
    {
        _updating = true;
        try { _startup.Checked = _app.StartupEnabled; }
        catch (Exception ex) { ErrorLog.Write("startup-read", ex); }
        finally { _updating = false; }
    }

    private void Change(Action<AppConfig> mutate)
    {
        if (_updating) return;
        mutate(_app.Config);
        _app.SaveConfig();
    }
}
