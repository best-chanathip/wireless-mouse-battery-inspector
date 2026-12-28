using HidSharp;
using PeripheralBattery.Core;

namespace PeripheralBattery.Platforms.Windows;

/// <summary>Forwards HidSharp's device-list change notifications (WM_DEVICECHANGE based on Windows).</summary>
public sealed class WindowsDeviceChangeNotifier : IDeviceChangeNotifier, IDisposable
{
    public WindowsDeviceChangeNotifier() => DeviceList.Local.Changed += OnChanged;

    public event EventHandler? Changed;

    private void OnChanged(object? sender, DeviceListChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose() => DeviceList.Local.Changed -= OnChanged;
}
