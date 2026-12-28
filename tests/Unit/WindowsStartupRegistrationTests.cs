using Microsoft.Win32;
using PeripheralBattery.Platforms.Windows;

namespace PeripheralBattery.Tests.Unit;

/// <summary>Uses a throw-away HKCU subtree as the registry root, so the real Run key is never touched.</summary>
public sealed class WindowsStartupRegistrationTests : IDisposable
{
    private readonly string _rootPath = @"Software\PeripheralBatteryTests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _root;

    public WindowsStartupRegistrationTests() => _root = Registry.CurrentUser.CreateSubKey(_rootPath);

    public void Dispose()
    {
        _root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_rootPath, throwOnMissingSubKey: false);
    }

    [Fact]
    public void EnableDisableAndTaskManagerOverride()
    {
        var reg = new WindowsStartupRegistration("App", "\"C:\\x\\app.exe\" --startup", _root);
        Assert.False(reg.IsEnabled());

        reg.SetEnabled(true);
        Assert.True(reg.IsEnabled());
        Assert.False(reg.IsRegisteredForOtherPath());

        // User disables the entry in Task Manager -> OS state says disabled even though Run value exists.
        using (var approved = _root.CreateSubKey(WindowsStartupRegistration.ApprovedKey))
            approved.SetValue("App", new byte[] { 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
        Assert.False(reg.IsEnabled());

        reg.SetEnabled(true);
        Assert.True(reg.IsEnabled());

        Assert.True(new WindowsStartupRegistration("App", "\"D:\\moved\\app.exe\" --startup", _root).IsRegisteredForOtherPath());

        reg.SetEnabled(false);
        Assert.False(reg.IsEnabled());
    }
}
