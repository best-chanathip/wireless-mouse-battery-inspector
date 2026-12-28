using PeripheralBattery.Application;
using PeripheralBattery.Core;

namespace PeripheralBattery.Tests.Unit;

public class MonitorServiceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private sealed class StaticDiscovery(params DeviceEndpoint[] eps) : IDeviceDiscovery
    {
        public Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<DeviceEndpoint>>(eps);
    }

    private sealed class ScriptedProvider(string id, Func<PeripheralDevice, CancellationToken, Task<BatteryReading>> read,
        Func<DeviceEndpoint, IReadOnlyList<PeripheralDevice>>? discover = null) : IBatteryProvider
    {
        public string Id => id;
        public bool CanHandle(DeviceEndpoint endpoint) => true;
        public Task<IReadOnlyList<PeripheralDevice>> DiscoverDevicesAsync(DeviceEndpoint endpoint, CancellationToken ct) =>
            Task.FromResult(discover?.Invoke(endpoint) ?? [Device(id, endpoint.EndpointId)]);
        public Task<BatteryReading> ReadBatteryAsync(PeripheralDevice device, CancellationToken ct) => read(device, ct);
    }

    private static PeripheralDevice Device(string provider, string endpoint, string? id = null) =>
        new(id ?? $"{provider}:dev", endpoint, provider, "V", "M", DeviceCategory.Mouse, ConnectionMode.Receiver2_4GHz, DeviceCapabilities.BatteryPercentage);

    private static DeviceEndpoint Ep(string id) => new(id, "test", TransportKind.Hid, 1, 2, 0, null, null, []);

    private static BatteryReading Ok(PeripheralDevice d, int pct, DateTimeOffset t) =>
        new(d.DeviceId, pct, PercentageAccuracy.Exact, ChargeState.Discharging, ConnectionState.Online, ReadingQuality.Fresh, t);

    [Fact]
    public async Task HangingProviderDoesNotBlockOthers()
    {
        var hang = new ScriptedProvider("hang", async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); throw new InvalidOperationException(); });
        var good = new ScriptedProvider("good", (d, _) => Task.FromResult(Ok(d, 55, T0)));
        var svc = new MonitorService(new StaticDiscovery(Ep("e1")), [hang, good], new MonitorOptions { ReadTimeout = TimeSpan.FromMilliseconds(100) });

        var discovered = await svc.DiscoverAsync(CancellationToken.None);
        var statuses = await svc.ReadAllAsync(discovered.Devices, ignoreBackoff: true, CancellationToken.None);

        Assert.Equal(55, statuses.Single(s => s.Device.ProviderId == "good").Current.Percentage);
        var hung = statuses.Single(s => s.Device.ProviderId == "hang").Current;
        Assert.Equal("timeout", hung.ErrorCode);
        Assert.Null(hung.Percentage);
    }

    [Fact]
    public async Task SameDeviceSeenOnTwoEndpointsIsNotDuplicated()
    {
        var p = new ScriptedProvider("p", (d, _) => Task.FromResult(Ok(d, 10, T0)), ep => [Device("p", ep.EndpointId, id: "same")]);
        var svc = new MonitorService(new StaticDiscovery(Ep("if1"), Ep("if2")), [p]);

        var result = await svc.DiscoverAsync(CancellationToken.None);

        Assert.Single(result.Devices);
    }

    [Fact]
    public async Task FailedReadKeepsLastGoodSeparatelyAndBacksOff()
    {
        var clock = new FixedClock(T0);
        var calls = 0;
        var fail = false;
        var p = new ScriptedProvider("p", (d, _) =>
        {
            calls++;
            return Task.FromResult(fail
                ? BatteryReading.Failure(d.DeviceId, ReadingQuality.Unavailable, ConnectionState.Offline, clock.UtcNow, "device-offline")
                : Ok(d, 80, clock.UtcNow));
        });
        var svc = new MonitorService(new StaticDiscovery(Ep("e")), [p], new MonitorOptions { BackoffBase = TimeSpan.FromSeconds(30) }, clock);
        var devices = (await svc.DiscoverAsync(CancellationToken.None)).Devices;

        await svc.ReadAllAsync(devices, false, CancellationToken.None);
        fail = true;
        clock.UtcNow = T0.AddSeconds(60);
        var s = (await svc.ReadAllAsync(devices, false, CancellationToken.None)).Single();

        Assert.Null(s.Current.Percentage);
        Assert.Equal(ConnectionState.Offline, s.Current.ConnectionState);
        Assert.True(s.IsStale);
        Assert.Equal(80, s.LastSuccessful!.Percentage);
        Assert.Equal(T0, s.LastSuccessful.ObservedAtUtc);

        clock.UtcNow = T0.AddSeconds(70); // inside 30 s backoff window
        await svc.ReadAllAsync(devices, false, CancellationToken.None);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ThrowingProviderDiscoveryIsIsolated()
    {
        var bad = new ScriptedProvider("bad", (d, _) => Task.FromResult(Ok(d, 1, T0)), _ => throw new IOException("boom"));
        var svc = new MonitorService(new StaticDiscovery(Ep("e")), [bad, new ScriptedProvider("good", (d, _) => Task.FromResult(Ok(d, 1, T0)))]);

        var r = await svc.DiscoverAsync(CancellationToken.None);

        Assert.Equal("good", Assert.Single(r.Devices).ProviderId);
        Assert.Contains("boom", r.Endpoints.Single().Error);
    }
}
