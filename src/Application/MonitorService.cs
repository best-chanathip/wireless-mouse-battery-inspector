using System.Collections.Concurrent;
using PeripheralBattery.Core;

namespace PeripheralBattery.Application;

public sealed record EndpointDiscovery(DeviceEndpoint Endpoint, IReadOnlyList<string> ProviderIds, string? Error);

public sealed record DiscoveryResult(IReadOnlyList<PeripheralDevice> Devices, IReadOnlyList<EndpointDiscovery> Endpoints);

/// <summary>Current read status plus the last successful reading, kept separately (never substituted with 0%).</summary>
public sealed record DeviceStatus(PeripheralDevice Device, BatteryReading Current, BatteryReading? LastSuccessful)
{
    public bool IsStale => Current.Quality != ReadingQuality.Fresh && LastSuccessful is not null;
}

public sealed class MonitorOptions
{
    public TimeSpan DiscoveryTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan BackoffBase { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan BackoffMax { get; init; } = TimeSpan.FromMinutes(10);
}

public sealed class MonitorService(
    IDeviceDiscovery discovery,
    IEnumerable<IBatteryProvider> providers,
    MonitorOptions? options = null,
    IClock? clock = null)
{
    private readonly IReadOnlyList<IBatteryProvider> _providers = providers.ToList();
    private readonly MonitorOptions _options = options ?? new MonitorOptions();
    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private readonly ConcurrentDictionary<string, BatteryReading> _lastGood = new();
    private readonly ConcurrentDictionary<string, (int Failures, DateTimeOffset NextAttempt, BatteryReading Last)> _backoff = new();

    public async Task<DiscoveryResult> DiscoverAsync(CancellationToken ct)
    {
        var endpoints = await discovery.DiscoverAsync(ct).ConfigureAwait(false);
        var tasks = endpoints.Select(async ep =>
        {
            var matching = _providers.Where(p => SafeCanHandle(p, ep)).ToList();
            var found = new List<PeripheralDevice>();
            string? error = null;
            foreach (var p in matching)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(_options.DiscoveryTimeout);
                try
                {
                    found.AddRange(await p.DiscoverDevicesAsync(ep, timeout.Token).ConfigureAwait(false));
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    error = $"{p.Id}: discovery timed out";
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    error = $"{p.Id}: {ex.Message}";
                }
            }
            return (Endpoint: new EndpointDiscovery(ep, matching.Select(p => p.Id).ToList(), error), Devices: found);
        });

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        var devices = results.SelectMany(r => r.Devices)
            .GroupBy(d => d.DeviceId)
            .Select(g => g.First())
            .ToList();
        return new DiscoveryResult(devices, results.Select(r => r.Endpoint).ToList());
    }

    /// <summary>Reads all devices concurrently; one provider failing or hanging does not block the others.</summary>
    public async Task<IReadOnlyList<DeviceStatus>> ReadAllAsync(IEnumerable<PeripheralDevice> devices, bool ignoreBackoff, CancellationToken ct)
    {
        var tasks = devices.Select(d => ReadOneAsync(d, ignoreBackoff, ct));
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task<DeviceStatus> ReadOneAsync(PeripheralDevice device, bool ignoreBackoff, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        if (!ignoreBackoff && _backoff.TryGetValue(device.DeviceId, out var b) && now < b.NextAttempt)
            return new DeviceStatus(device, b.Last, _lastGood.GetValueOrDefault(device.DeviceId));

        var provider = _providers.FirstOrDefault(p => p.Id == device.ProviderId);
        BatteryReading reading;
        if (provider is null)
        {
            reading = BatteryReading.Failure(device.DeviceId, ReadingQuality.Unsupported, ConnectionState.Unknown, now, "no-provider");
        }
        else
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_options.ReadTimeout);
            try
            {
                reading = await provider.ReadBatteryAsync(device, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                reading = BatteryReading.Failure(device.DeviceId, ReadingQuality.Error, ConnectionState.Unknown, _clock.UtcNow, "timeout");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                reading = BatteryReading.Failure(device.DeviceId, ReadingQuality.Error, ConnectionState.Unknown, _clock.UtcNow, "provider-exception", ex.Message);
            }
        }

        if (reading.Quality == ReadingQuality.Fresh && reading.Percentage is not null)
        {
            _lastGood[device.DeviceId] = reading;
            _backoff.TryRemove(device.DeviceId, out _);
        }
        else
        {
            var failures = _backoff.TryGetValue(device.DeviceId, out var prev) ? prev.Failures + 1 : 1;
            var delay = TimeSpan.FromTicks(Math.Min(_options.BackoffMax.Ticks, _options.BackoffBase.Ticks * (1L << Math.Min(failures - 1, 16))));
            _backoff[device.DeviceId] = (failures, _clock.UtcNow + delay, reading);
        }

        return new DeviceStatus(device, reading, _lastGood.GetValueOrDefault(device.DeviceId));
    }

    private static bool SafeCanHandle(IBatteryProvider p, DeviceEndpoint ep)
    {
        try { return p.CanHandle(ep); } catch { return false; }
    }
}
