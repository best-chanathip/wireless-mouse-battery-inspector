using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using PeripheralBattery.Core;

namespace PeripheralBattery.Providers.Compx;

/// <summary>
/// Battery provider for Compx (VID 25A7) 2.4 GHz receivers that use the 17-byte feature/input report pair
/// on interface 1: request = feature report 0x08 on FF02:0002, reply = input report 0x08/0x09 on FF01:0000.
/// Only the "get power" query (command 0x04) is ever sent, and only to verified VID/PID combinations.
/// Protocol facts: see docs/protocols/compx.md.
/// </summary>
public sealed class CompxProvider(IHidTransport transport, IClock? clock = null) : IBatteryProvider
{
    public const string ProviderId = "compx";
    public const int ReportLength = 17;
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromMilliseconds(1000);

    /// <summary>Receivers on which the request/reply pair is verified (VID, PID, vendor, fallback model).</summary>
    private static readonly (ushort Vid, ushort Pid, string Vendor, string Model)[] VerifiedReceivers =
    [
        (0x25A7, 0xFA7C, "Compx", "2.4G Wireless Mouse"),
    ];

    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private readonly ConcurrentDictionary<string, DeviceEndpoint> _endpoints = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    public string Id => ProviderId;

    public bool CanHandle(DeviceEndpoint endpoint) =>
        VerifiedReceivers.Any(r => r.Vid == endpoint.VendorId && r.Pid == endpoint.ProductId)
        && endpoint.InterfaceNumber == 1
        && endpoint.FindCollection(0xFF01, 0x0000) is { InputReportLength: ReportLength }
        && endpoint.FindCollection(0xFF02, 0x0002) is { FeatureReportLength: ReportLength };

    public Task<IReadOnlyList<PeripheralDevice>> DiscoverDevicesAsync(DeviceEndpoint endpoint, CancellationToken ct)
    {
        if (!CanHandle(endpoint)) return Task.FromResult<IReadOnlyList<PeripheralDevice>>([]);
        _endpoints[endpoint.EndpointId] = endpoint;

        var known = VerifiedReceivers.First(r => r.Vid == endpoint.VendorId && r.Pid == endpoint.ProductId);
        var (vendor, model) = SplitProductName(endpoint.ProductName, known.Vendor, known.Model);

        // Receiver is paired 1:1 with a mouse; no per-device serial is exposed, so identity is per receiver endpoint.
        var id = "compx:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint.EndpointId)), 0, 6).ToLowerInvariant();
        var device = new PeripheralDevice(id, endpoint.EndpointId, ProviderId, vendor, model, DeviceCategory.Mouse,
            ConnectionMode.Receiver2_4GHz, DeviceCapabilities.BatteryPercentage | DeviceCapabilities.ChargeStatus);
        return Task.FromResult<IReadOnlyList<PeripheralDevice>>([device]);
    }

    public async Task<BatteryReading> ReadBatteryAsync(PeripheralDevice device, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        if (!_endpoints.TryGetValue(device.EndpointId, out var endpoint))
            return BatteryReading.Failure(device.DeviceId, ReadingQuality.Error, ConnectionState.Unknown, now, "endpoint-unknown");

        var gate = _locks.GetOrAdd(endpoint.EndpointId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var input = await transport.OpenAsync(endpoint, endpoint.FindCollection(0xFF01, 0x0000)!, ct).ConfigureAwait(false);
            await using var feature = await transport.OpenAsync(endpoint, endpoint.FindCollection(0xFF02, 0x0002)!, ct).ConfigureAwait(false);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ReplyTimeout);
            var readTask = ReadReplyAsync(input, timeout.Token);
            await feature.SetFeatureAsync(BuildPowerRequest(), ct).ConfigureAwait(false);

            CompxPower? power;
            try
            {
                power = await readTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                power = null;
            }

            if (power is null)
                return BatteryReading.Failure(device.DeviceId, ReadingQuality.Unavailable, ConnectionState.Offline, _clock.UtcNow,
                    "no-reply", "Receiver present but mouse did not answer (asleep or off)");

            return new BatteryReading(device.DeviceId, power.Value.Level, PercentageAccuracy.Exact,
                power.Value.Charging ? ChargeState.Charging : ChargeState.Discharging,
                ConnectionState.Online, ReadingQuality.Fresh, _clock.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or DeviceUnreachableException)
        {
            return BatteryReading.Failure(device.DeviceId, ReadingQuality.Unavailable, ConnectionState.Offline, now, "receiver-unavailable", ex.Message);
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task<CompxPower?> ReadReplyAsync(IHidSession input, CancellationToken ct)
    {
        while (true)
        {
            var r = await input.ReadAsync(ct).ConfigureAwait(false);
            if (CompxProtocol.TryDecodePower(r) is { } p) return p;
        }
    }

    public static byte[] BuildPowerRequest() => CompxProtocol.BuildRequest(0x04);

    private static (string Vendor, string Model) SplitProductName(string? product, string fallbackVendor, string fallbackModel)
    {
        if (string.IsNullOrWhiteSpace(product)) return (fallbackVendor, fallbackModel);
        var name = product.Trim();
        var space = name.IndexOf(' ');
        return space > 0 ? (name[..space], name[(space + 1)..]) : (fallbackVendor, name);
    }
}

public readonly record struct CompxPower(int Level, bool Charging);

public static class CompxProtocol
{
    /// <summary>17-byte feature report: [0x08, cmd, 0...0, checksum] where checksum = 0x55 - sum(bytes 0..15).</summary>
    public static byte[] BuildRequest(byte command)
    {
        var r = new byte[CompxProvider.ReportLength];
        r[0] = 0x08;
        r[1] = command;
        byte sum = 0;
        for (var i = 0; i < 16; i++) sum += r[i];
        r[16] = (byte)(0x55 - sum);
        return r;
    }

    /// <summary>Reply: [0x08|0x09, 0x04, ..., [6]=level 1..100, [7]=charging 0/1]. Level 0 is treated as no data.</summary>
    public static CompxPower? TryDecodePower(ReadOnlySpan<byte> r)
    {
        if (r.Length < 8 || r[0] is not (0x08 or 0x09) || r[1] != 0x04) return null;
        if (r[6] is < 1 or > 100 || r[7] > 1) return null;
        return new CompxPower(r[6], r[7] == 1);
    }
}
