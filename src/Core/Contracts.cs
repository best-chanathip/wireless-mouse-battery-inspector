namespace PeripheralBattery.Core;

public interface IDeviceDiscovery
{
    Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken ct);
}

public interface IBatteryProvider
{
    string Id { get; }

    /// <summary>Must check interface/collection capabilities, not only VID/brand. No I/O allowed here.</summary>
    bool CanHandle(DeviceEndpoint endpoint);

    Task<IReadOnlyList<PeripheralDevice>> DiscoverDevicesAsync(DeviceEndpoint endpoint, CancellationToken ct);

    Task<BatteryReading> ReadBatteryAsync(PeripheralDevice device, CancellationToken ct);
}

public interface IHidTransport
{
    /// <summary>Opens one HID collection (identified by its path) of an endpoint.</summary>
    Task<IHidSession> OpenAsync(DeviceEndpoint endpoint, HidCollectionInfo collection, CancellationToken ct);
}

public interface IHidSession : IAsyncDisposable
{
    HidCollectionInfo Collection { get; }
    Task WriteAsync(ReadOnlyMemory<byte> report, CancellationToken ct);

    /// <summary>Sends a feature report (report id in byte 0).</summary>
    Task SetFeatureAsync(ReadOnlyMemory<byte> report, CancellationToken ct);

    /// <summary>Reads the next input report (report id in byte 0). Honors cancellation.</summary>
    Task<byte[]> ReadAsync(CancellationToken ct);
}

/// <summary>Raised when OS devices are added or removed (hot-plug). Coarse signal; consumers rediscover.</summary>
public interface IDeviceChangeNotifier
{
    event EventHandler? Changed;
}

/// <summary>Per-user "start with OS" registration. IsEnabled reflects the real OS state, not stored config.</summary>
public interface IStartupRegistration
{
    bool IsEnabled();
    void SetEnabled(bool enabled);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

/// <summary>Thrown when a provider cannot reach a device (offline, asleep, unpaired slot).</summary>
public sealed class DeviceUnreachableException(string message) : Exception(message);
