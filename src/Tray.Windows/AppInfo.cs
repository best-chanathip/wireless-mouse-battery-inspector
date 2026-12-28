namespace PeripheralBattery.Tray.Windows;

internal static class AppInfo
{
    public const string Name = "Wireless Mouse Battery Hub";

    /// <summary>Folder under %LOCALAPPDATA% for config and logs.</summary>
    public const string DataFolderName = "WirelessMouseBatteryHub";

    private static Icon? _icon;

    /// <summary>Multi-size app icon (Assets\app.ico, embedded). Callers must not dispose it.</summary>
    public static Icon Icon => _icon ??= LoadIcon();

    /// <summary>Best-matching frame for a size (e.g. the 16/20/24 px tray size).</summary>
    public static Icon IconOfSize(int size) => new(Icon, size, size);

    private static Icon LoadIcon()
    {
        using var stream = typeof(AppInfo).Assembly.GetManifestResourceStream("app.ico")
            ?? throw new InvalidOperationException("Embedded app.ico missing");
        return new Icon(stream);
    }
}
