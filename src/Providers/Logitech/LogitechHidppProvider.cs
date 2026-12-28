using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using PeripheralBattery.Core;

namespace PeripheralBattery.Providers.Logitech;

/// <summary>
/// Logitech HID++ 2.0 battery provider for receivers (Unifying / Bolt / Lightspeed).
/// Sends only read-only queries: protocol ping, feature lookup, device name/info and battery status.
/// </summary>
public sealed class LogitechHidppProvider(IHidTransport transport, IClock? clock = null) : IBatteryProvider
{
    public const string ProviderId = "logitech-hidpp";
    private const ushort LogitechVid = 0x046D;
    private const byte FirstSlot = 1, LastSlot = 6;
    private static readonly TimeSpan PingTimeout = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMilliseconds(2000);

    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _endpointLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DeviceEndpoint> _endpoints = new(StringComparer.OrdinalIgnoreCase);

    public string Id => ProviderId;

    public bool CanHandle(DeviceEndpoint endpoint) =>
        endpoint.VendorId == LogitechVid
        && endpoint.FindCollection(0xFF00, 0x0002) is { OutputReportLength: >= HidppChannel.LongReportLength };

    public async Task<IReadOnlyList<PeripheralDevice>> DiscoverDevicesAsync(DeviceEndpoint endpoint, CancellationToken ct)
    {
        if (!CanHandle(endpoint)) return [];
        _endpoints[endpoint.EndpointId] = endpoint;

        return await WithChannelAsync(endpoint, async ch =>
        {
            var devices = new List<PeripheralDevice>();
            for (var slot = FirstSlot; slot <= LastSlot; slot++)
            {
                ct.ThrowIfCancellationRequested();
                var dev = await TryProbeSlotAsync(ch, endpoint, slot, ct).ConfigureAwait(false);
                if (dev is not null) devices.Add(dev);
            }
            return (IReadOnlyList<PeripheralDevice>)devices;
        }, ct).ConfigureAwait(false);
    }

    public async Task<BatteryReading> ReadBatteryAsync(PeripheralDevice device, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        if (!_endpoints.TryGetValue(device.EndpointId, out var endpoint))
            return BatteryReading.Failure(device.DeviceId, ReadingQuality.Error, ConnectionState.Unknown, now, "endpoint-unknown");
        if (device.ProviderData is null || !device.ProviderData.TryGetValue("batteryFeature", out var featStr))
            return BatteryReading.Failure(device.DeviceId, ReadingQuality.Unsupported, ConnectionState.Online, now, "no-battery-feature");

        var slot = byte.Parse(device.ProviderData["slot"]);
        var index = byte.Parse(device.ProviderData["batteryIndex"]);
        var feature = Convert.ToUInt16(featStr, 16);
        var soc = device.ProviderData.TryGetValue("stateOfCharge", out var s) && s == "1";

        try
        {
            return await WithChannelAsync(endpoint, async ch =>
            {
                var decoded = feature switch
                {
                    HidppFeatures.UnifiedBattery => HidppBatteryDecoder.DecodeUnified(await ch.RequestAsync(slot, index, 1, default, RequestTimeout, ct).ConfigureAwait(false), soc),
                    HidppFeatures.BatteryStatus => HidppBatteryDecoder.DecodeStatus(await ch.RequestAsync(slot, index, 0, default, RequestTimeout, ct).ConfigureAwait(false)),
                    HidppFeatures.BatteryVoltage => HidppBatteryDecoder.DecodeVoltage(await ch.RequestAsync(slot, index, 0, default, RequestTimeout, ct).ConfigureAwait(false)),
                    _ => throw new NotSupportedException($"Battery feature 0x{feature:X4}"),
                };
                return new BatteryReading(device.DeviceId, decoded.Percentage, decoded.Accuracy, decoded.ChargeState,
                    ConnectionState.Online, decoded.Percentage is null ? ReadingQuality.Unavailable : ReadingQuality.Fresh,
                    _clock.UtcNow, Detail: decoded.Detail);
            }, ct).ConfigureAwait(false);
        }
        catch (HidppException ex) when (ex.IsDeviceUnreachable)
        {
            return BatteryReading.Failure(device.DeviceId, ReadingQuality.Unavailable, ConnectionState.Offline, now, "device-offline", ex.Message);
        }
        catch (HidppException ex)
        {
            return BatteryReading.Failure(device.DeviceId, ReadingQuality.Error, ConnectionState.Unknown, now, "hidpp-error", ex.Message);
        }
        catch (TimeoutException ex)
        {
            return BatteryReading.Failure(device.DeviceId, ReadingQuality.Unavailable, ConnectionState.Unknown, now, "timeout", ex.Message);
        }
        catch (DeviceUnreachableException ex)
        {
            return BatteryReading.Failure(device.DeviceId, ReadingQuality.Unavailable, ConnectionState.Offline, now, "receiver-missing", ex.Message);
        }
    }

    private async Task<PeripheralDevice?> TryProbeSlotAsync(HidppChannel ch, DeviceEndpoint endpoint, byte slot, CancellationToken ct)
    {
        byte[] ping;
        try
        {
            ping = await ch.RequestAsync(slot, 0x00, 1, new byte[] { 0, 0, 0x5A }, PingTimeout, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HidppException or TimeoutException)
        {
            return null; // empty slot, offline, or HID++ 1.0 device (not supported here)
        }
        if (ping.Length < 2 || ping[0] < 2) return null;

        async Task<byte> FeatureIndex(ushort id)
        {
            try
            {
                var r = await ch.RequestAsync(slot, 0x00, 0, new[] { (byte)(id >> 8), (byte)id }, RequestTimeout, ct).ConfigureAwait(false);
                return r[0];
            }
            catch (HidppException) { return 0; }
        }

        var data = new Dictionary<string, string> { ["slot"] = slot.ToString(), ["protocol"] = $"{ping[0]}.{ping[1]}" };
        var caps = DeviceCapabilities.None;
        foreach (var f in HidppFeatures.BatteryFeatures)
        {
            var idx = await FeatureIndex(f).ConfigureAwait(false);
            if (idx == 0) continue;
            data["batteryFeature"] = f.ToString("X4");
            data["batteryIndex"] = idx.ToString();
            caps = f switch
            {
                HidppFeatures.UnifiedBattery => DeviceCapabilities.BatteryLevelCoarse | DeviceCapabilities.ChargeStatus,
                HidppFeatures.BatteryStatus => DeviceCapabilities.BatteryPercentage | DeviceCapabilities.ChargeStatus,
                _ => DeviceCapabilities.BatteryVoltage | DeviceCapabilities.ChargeStatus,
            };
            if (f == HidppFeatures.UnifiedBattery)
            {
                var c = await ch.RequestAsync(slot, idx, 0, default, RequestTimeout, ct).ConfigureAwait(false);
                if ((c[1] & 0x02) != 0)
                {
                    data["stateOfCharge"] = "1";
                    caps |= DeviceCapabilities.BatteryPercentage;
                }
            }
            break;
        }

        var name = "Logitech device";
        var category = DeviceCategory.Unknown;
        var nameIdx = await FeatureIndex(HidppFeatures.DeviceNameType).ConfigureAwait(false);
        if (nameIdx != 0)
        {
            var len = (await ch.RequestAsync(slot, nameIdx, 0, default, RequestTimeout, ct).ConfigureAwait(false))[0];
            var sb = new StringBuilder();
            while (sb.Length < len)
            {
                var chunk = await ch.RequestAsync(slot, nameIdx, 1, new[] { (byte)sb.Length }, RequestTimeout, ct).ConfigureAwait(false);
                var take = Math.Min(chunk.Length, len - sb.Length);
                if (take <= 0) break;
                sb.Append(Encoding.UTF8.GetString(chunk, 0, take));
            }
            if (sb.Length > 0) name = sb.ToString().TrimEnd('\0');
            var type = (await ch.RequestAsync(slot, nameIdx, 2, default, RequestTimeout, ct).ConfigureAwait(false))[0];
            category = type switch { 0 => DeviceCategory.Keyboard, 3 or 4 or 5 => DeviceCategory.Mouse, 8 => DeviceCategory.Headset, _ => DeviceCategory.Other };
        }

        string deviceId;
        var infoIdx = await FeatureIndex(HidppFeatures.DeviceInformation).ConfigureAwait(false);
        byte[]? info = infoIdx == 0 ? null : await ch.RequestAsync(slot, infoIdx, 0, default, RequestTimeout, ct).ConfigureAwait(false);
        if (info is { Length: >= 13 } && info.AsSpan(1, 4).ContainsAnyExcept((byte)0))
        {
            // unitId (bytes 1..4) + modelId (bytes 7..12) are stable across reconnects; hashed so no serial is exposed.
            deviceId = "logitech:" + ShortHash(info.AsSpan(1, 4), info.AsSpan(7, 6));
            data["modelId"] = Convert.ToHexString(info, 7, 6);
        }
        else
        {
            deviceId = $"logitech:{ShortHash(Encoding.UTF8.GetBytes(endpoint.EndpointId), [slot])}";
        }

        return new PeripheralDevice(deviceId, endpoint.EndpointId, ProviderId, "Logitech", name, category,
            ConnectionMode.Receiver2_4GHz, caps, data);
    }

    private static string ShortHash(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var buf = new byte[a.Length + b.Length];
        a.CopyTo(buf);
        b.CopyTo(buf.AsSpan(a.Length));
        return Convert.ToHexString(SHA256.HashData(buf), 0, 6).ToLowerInvariant();
    }

    /// <summary>Requests to one receiver are serialized; HID++ replies are correlated by device index + function.</summary>
    private async Task<T> WithChannelAsync<T>(DeviceEndpoint endpoint, Func<HidppChannel, Task<T>> action, CancellationToken ct)
    {
        var gate = _endpointLocks.GetOrAdd(endpoint.EndpointId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var ch = await HidppChannel.OpenAsync(transport, endpoint, ct).ConfigureAwait(false);
            return await action(ch).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }
}
