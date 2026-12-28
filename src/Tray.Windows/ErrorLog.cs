namespace PeripheralBattery.Tray.Windows;

/// <summary>Local-only error log (%LOCALAPPDATA%\WirelessMouseBatteryHub\error.log), capped at ~1 MB.</summary>
internal static class ErrorLog
{
    private static readonly object Gate = new();

    public static string PathName { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.DataFolderName, "error.log");

    public static void Write(string area, Exception ex)
    {
        try { Console.Error.WriteLine($"[{area}] {ex}"); } catch { }
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                if (File.Exists(PathName) && new FileInfo(PathName).Length > 1_000_000)
                    File.Move(PathName, PathName + ".old", overwrite: true);
                File.AppendAllText(PathName, $"{DateTimeOffset.Now:O} [{area}] {ex}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
