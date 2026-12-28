using PeripheralBattery.Application;
using PeripheralBattery.Core;

namespace PeripheralBattery.Tests.Unit;

public class BackgroundMonitorTests
{
    private sealed class MutableDiscovery : IDeviceDiscovery
    {
        public List<DeviceEndpoint> Endpoints { get; } = [];
        public int Calls;
        public Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult<IReadOnlyList<DeviceEndpoint>>(Endpoints.ToList());
        }
    }

    /// <summary>One device per endpoint; reads fail as offline once the endpoint is no longer present.</summary>
    private sealed class EndpointBoundProvider(MutableDiscovery discovery) : IBatteryProvider
    {
        public string Id => "p";
        public bool CanHandle(DeviceEndpoint endpoint) => true;
        public Task<IReadOnlyList<PeripheralDevice>> DiscoverDevicesAsync(DeviceEndpoint ep, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PeripheralDevice>>(
                [new PeripheralDevice("dev:" + ep.EndpointId, ep.EndpointId, Id, "V", "M", DeviceCategory.Mouse, ConnectionMode.Receiver2_4GHz, DeviceCapabilities.BatteryPercentage)]);
        public Task<BatteryReading> ReadBatteryAsync(PeripheralDevice d, CancellationToken ct) => Task.FromResult(
            discovery.Endpoints.Any(e => e.EndpointId == d.EndpointId)
                ? new BatteryReading(d.DeviceId, 50, PercentageAccuracy.Exact, ChargeState.Discharging, ConnectionState.Online, ReadingQuality.Fresh, DateTimeOffset.UtcNow)
                : BatteryReading.Failure(d.DeviceId, ReadingQuality.Unavailable, ConnectionState.Offline, DateTimeOffset.UtcNow, "receiver-missing"));
    }

    private sealed class ManualNotifier : IDeviceChangeNotifier
    {
        public event EventHandler? Changed;
        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
    }

    private static DeviceEndpoint Ep(string id) => new(id, "test", TransportKind.Hid, 1, 2, 1, null, null, []);

    private static async Task<MonitorSnapshot> NextAsync(BackgroundMonitor m, Func<MonitorSnapshot, bool> until)
    {
        var tcs = new TaskCompletionSource<MonitorSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(MonitorSnapshot s) { if (until(s)) tcs.TrySetResult(s); }
        m.Updated += Handler;
        try
        {
            if (until(m.Current)) return m.Current;
            return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            m.Updated -= Handler;
        }
    }

    [Fact]
    public async Task HotPlugRediscoversAndUnpluggedReceiverStaysListedAsOffline()
    {
        var discovery = new MutableDiscovery();
        var notifier = new ManualNotifier();
        var service = new MonitorService(discovery, [new EndpointBoundProvider(discovery)]);
        await using var monitor = new BackgroundMonitor(service, notifier, () => TimeSpan.FromMinutes(10),
            new BackgroundMonitorOptions { HotPlugSettleDelay = TimeSpan.FromMilliseconds(10) });
        monitor.Start();
        await NextAsync(monitor, s => s.UpdatedAtUtc != DateTimeOffset.MinValue);

        discovery.Endpoints.Add(Ep("r1"));
        notifier.Raise();
        var plugged = await NextAsync(monitor, s => s.Devices.Count == 1);
        Assert.Equal(50, plugged.Devices[0].Current.Percentage);

        discovery.Endpoints.Clear();
        notifier.Raise();
        var unplugged = await NextAsync(monitor, s => s.Devices.Count == 1 && s.Devices[0].Current.ConnectionState == ConnectionState.Offline);
        Assert.Null(unplugged.Devices[0].Current.Percentage);
        Assert.Equal(50, unplugged.Devices[0].LastSuccessful?.Percentage);
    }

    [Fact]
    public async Task RefreshNowReadsWithoutWaitingForInterval()
    {
        var discovery = new MutableDiscovery();
        discovery.Endpoints.Add(Ep("r1"));
        var service = new MonitorService(discovery, [new EndpointBoundProvider(discovery)]);
        await using var monitor = new BackgroundMonitor(service, null, () => TimeSpan.FromMinutes(10));
        monitor.Start();
        var first = await NextAsync(monitor, s => s.Devices.Count == 1);

        monitor.RefreshNow();
        var second = await NextAsync(monitor, s => s.UpdatedAtUtc > first.UpdatedAtUtc);

        Assert.Single(second.Devices);
        Assert.Equal(1, discovery.Calls);
    }
}
