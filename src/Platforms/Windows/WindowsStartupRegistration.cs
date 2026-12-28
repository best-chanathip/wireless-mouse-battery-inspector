using System.Runtime.Versioning;
using Microsoft.Win32;
using PeripheralBattery.Core;

namespace PeripheralBattery.Platforms.Windows;

/// <summary>
/// Per-user startup via HKCU\...\Run (no admin, no service). Also honors the Task Manager "Startup apps" toggle,
/// which Windows stores separately under Explorer\StartupApproved\Run.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsStartupRegistration(string valueName, string command, RegistryKey? root = null) : IStartupRegistration
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private readonly RegistryKey _root = root ?? Registry.CurrentUser;

    public static string CommandFor(string exePath) => $"\"{exePath}\" --startup";

    public bool IsEnabled()
    {
        using var run = _root.OpenSubKey(RunKey);
        if (run?.GetValue(valueName) is not string) return false;
        using var approved = _root.OpenSubKey(ApprovedKey);
        // First byte odd (0x01/0x03) = disabled by the user in Task Manager / Settings.
        return approved?.GetValue(valueName) is not byte[] { Length: > 0 } flags || (flags[0] & 1) == 0;
    }

    /// <summary>True when registered but pointing at another executable (app moved or reinstalled elsewhere).</summary>
    public bool IsRegisteredForOtherPath()
    {
        using var run = _root.OpenSubKey(RunKey);
        return run?.GetValue(valueName) is string v && !string.Equals(v, command, StringComparison.OrdinalIgnoreCase);
    }

    public void SetEnabled(bool enabled)
    {
        using (var run = _root.CreateSubKey(RunKey))
        {
            if (enabled) run.SetValue(valueName, command, RegistryValueKind.String);
            else run.DeleteValue(valueName, throwOnMissingValue: false);
        }
        // Remove a stale "disabled" marker so an explicit enable really takes effect; Windows treats a missing entry as enabled.
        using var approved = _root.OpenSubKey(ApprovedKey, writable: true);
        approved?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}
