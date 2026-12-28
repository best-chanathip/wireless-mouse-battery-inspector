using System.Threading.Channels;
using PeripheralBattery.Core;

namespace PeripheralBattery.Application;

public sealed record MonitorSnapshot(IReadOnlyList<DeviceStatus> Devices, DateTimeOffset UpdatedAtUtc);

public sealed class BackgroundMonitorOptions
{
    /// <summary>Full rediscovery even without hot-plug events (picks up devices that were asleep).</summary>
    public TimeSpan RediscoveryInterval { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Delay after a hot-plug event so the OS finishes enumerating all interfaces.</summary>
    public TimeSpan HotPlugSettleDelay { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Polls battery readings on a configurable interval, rediscovers on hot-plug / periodically and publishes snapshots.
/// Devices seen once stay in the snapshot (reported Offline when their receiver is gone) for the process lifetime.
/// </summary>
public sealed class BackgroundMonitor : IAsyncDisposable
{
    private enum Signal { Refresh, DeviceChanged }

    private readonly MonitorService _service;
    private readonly IDeviceChangeNotifier? _notifier;
    private readonly Func<TimeSpan> _pollInterval;
    private readonly BackgroundMonitorOptions _options;
    private readonly IClock _clock;
    private readonly Channel<Signal> _signals = Channel.CreateUnbounded<Signal>();
    private readonly List<PeripheralDevice> _known = [];
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public BackgroundMonitor(MonitorService service, IDeviceChangeNotifier? notifier, Func<TimeSpan> pollInterval,
        BackgroundMonitorOptions? options = null, IClock? clock = null)
    {
        _service = service;
        _notifier = notifier;
        _pollInterval = pollInterval;
        _options = options ?? new BackgroundMonitorOptions();
        _clock = clock ?? SystemClock.Instance;
        if (_notifier is not null) _notifier.Changed += OnDeviceChanged;
    }

    /// <summary>Raised on a background thread after each poll cycle.</summary>
    public event Action<MonitorSnapshot>? Updated;

    /// <summary>Raised on a background thread when a cycle fails unexpectedly; the loop keeps running.</summary>
    public event Action<Exception>? Faulted;

    public MonitorSnapshot Current { get; private set; } = new([], DateTimeOffset.MinValue);

    public void Start() => _loop ??= Task.Run(() => RunAsync(_cts.Token));

    /// <summary>Reads all devices now, ignoring failure backoff.</summary>
    public void RefreshNow() => _signals.Writer.TryWrite(Signal.Refresh);

    private void OnDeviceChanged(object? sender, EventArgs e) => _signals.Writer.TryWrite(Signal.DeviceChanged);

    private async Task RunAsync(CancellationToken ct)
    {
        var discover = true;
        var force = true;
        var lastDiscovery = DateTimeOffset.MinValue;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var now = _clock.UtcNow;
                if (discover || now - lastDiscovery >= _options.RediscoveryInterval)
                {
                    var result = await _service.DiscoverAsync(ct).ConfigureAwait(false);
                    Merge(result.Devices);
                    lastDiscovery = _clock.UtcNow;
                }

                var statuses = await _service.ReadAllAsync(_known.ToList(), ignoreBackoff: force, ct).ConfigureAwait(false);
                Current = new MonitorSnapshot(statuses, _clock.UtcNow);
                Updated?.Invoke(Current);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Faulted?.Invoke(ex);
            }

            (discover, force) = await WaitForNextCycleAsync(ct).ConfigureAwait(false);
            // While nothing is known yet, keep rediscovering every cycle (receiver may be plugged in later).
            discover |= _known.Count == 0;
        }
    }

    private async Task<(bool Discover, bool Force)> WaitForNextCycleAsync(CancellationToken ct)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(_pollInterval());
        try
        {
            await _signals.Reader.WaitToReadAsync(wait.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, false);
        }

        var signals = Drain();
        if (signals.Contains(Signal.DeviceChanged))
        {
            await Task.Delay(_options.HotPlugSettleDelay, ct).ConfigureAwait(false);
            Drain();
            return (true, true);
        }
        return (false, true);
    }

    private HashSet<Signal> Drain()
    {
        var set = new HashSet<Signal>();
        while (_signals.Reader.TryRead(out var s)) set.Add(s);
        return set;
    }

    private void Merge(IReadOnlyList<PeripheralDevice> found)
    {
        foreach (var d in found)
        {
            var i = _known.FindIndex(k => k.DeviceId == d.DeviceId);
            if (i >= 0) _known[i] = d; else _known.Add(d);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_notifier is not null) _notifier.Changed -= OnDeviceChanged;
        await _cts.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try { await _loop.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); } catch { }
        }
        _cts.Dispose();
    }
}
