namespace PeripheralBattery.Core;

/// <summary>A single HID top-level collection exposed by an interface.</summary>
public sealed record HidCollectionInfo(
    string Path,
    ushort UsagePage,
    ushort Usage,
    int InputReportLength,
    int OutputReportLength,
    int FeatureReportLength);

/// <summary>
/// A physical OS-level endpoint (e.g. one USB interface of a receiver). Multiple HID collections
/// of the same interface are grouped here so a device is never reported twice.
/// </summary>
public sealed record DeviceEndpoint(
    string EndpointId,
    string Platform,
    TransportKind TransportKind,
    ushort? VendorId,
    ushort? ProductId,
    int? InterfaceNumber,
    string? ProductName,
    string? ManufacturerName,
    IReadOnlyList<HidCollectionInfo> Collections)
{
    public string VidPid => VendorId is { } v && ProductId is { } p ? $"{v:X4}:{p:X4}" : "????:????";

    public HidCollectionInfo? FindCollection(ushort usagePage, ushort usage) =>
        Collections.FirstOrDefault(c => c.UsagePage == usagePage && c.Usage == usage);
}

public sealed record PeripheralDevice(
    string DeviceId,
    string EndpointId,
    string ProviderId,
    string Vendor,
    string Model,
    DeviceCategory Category,
    ConnectionMode ConnectionMode,
    DeviceCapabilities Capabilities,
    IReadOnlyDictionary<string, string>? ProviderData = null);

public sealed record BatteryReading(
    string DeviceId,
    int? Percentage,
    PercentageAccuracy Accuracy,
    ChargeState ChargeState,
    ConnectionState ConnectionState,
    ReadingQuality Quality,
    DateTimeOffset ObservedAtUtc,
    string? ErrorCode = null,
    string? Detail = null)
{
    public static BatteryReading Failure(string deviceId, ReadingQuality quality, ConnectionState connection,
        DateTimeOffset now, string errorCode, string? detail = null) =>
        new(deviceId, null, PercentageAccuracy.None, ChargeState.Unknown, connection, quality, now, errorCode, detail);
}

public sealed record DevicePreferences(
    string DeviceId,
    string? Alias = null,
    bool Visible = true,
    bool? ShowPercentageOverride = null,
    int? ThresholdOverride = null,
    string? ShortName = null);
