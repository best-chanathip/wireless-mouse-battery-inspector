using PeripheralBattery.Core;
using PeripheralBattery.Providers.Compx;

namespace PeripheralBattery.Tests.Unit;

public class CompxProviderTests
{
    [Fact]
    public void PowerRequestMatchesDocumentedFrame()
    {
        var r = CompxProtocol.BuildRequest(0x04);
        Assert.Equal(17, r.Length);
        Assert.Equal(new byte[] { 0x08, 0x04 }, r[..2]);
        Assert.Equal(0x49, r[16]);
    }

    [Theory]
    [InlineData(new byte[] { 0x09, 0x04, 0, 0, 0, 0, 77, 1 }, 77, true)]
    [InlineData(new byte[] { 0x08, 0x04, 0, 0, 0, 0, 5, 0 }, 5, false)]
    [InlineData(new byte[] { 0x09, 0x04, 0, 0, 0, 0, 0, 0 }, null, false)]   // level 0 = no data, never 0%
    [InlineData(new byte[] { 0x09, 0x04, 0, 0, 0, 0, 101, 0 }, null, false)]
    [InlineData(new byte[] { 0x09, 0x05, 0, 0, 0, 0, 50, 0 }, null, false)]  // other command
    public void DecodesPowerReply(byte[] reply, int? level, bool charging)
    {
        var p = CompxProtocol.TryDecodePower(reply);
        Assert.Equal(level, p?.Level);
        if (p is { } v) Assert.Equal(charging, v.Charging);
    }

    [Fact]
    public async Task ReadsBatteryAndSplitsProductName()
    {
        var transport = new FakeHidTransport((col, req) =>
            col.UsagePage == 0xFF02 && req[1] == 0x04
                ? [new FakeReply(0xFF01, 0x0000, [0x09, 0x04, 0, 0, 0, 0, 95, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0])]
                : []);
        var provider = new CompxProvider(transport);

        var d = Assert.Single(await provider.DiscoverDevicesAsync(Endpoints.CompxReceiver(), CancellationToken.None));
        Assert.Equal("Acme", d.Vendor);
        Assert.Equal("Glide Wireless", d.Model);

        var reading = await provider.ReadBatteryAsync(d, CancellationToken.None);
        Assert.Equal(95, reading.Percentage);
        Assert.Equal(ChargeState.Discharging, reading.ChargeState);
        Assert.Equal(ReadingQuality.Fresh, reading.Quality);
    }

    [Fact]
    public async Task SilentMouseIsOfflineNotZero()
    {
        var provider = new CompxProvider(new FakeHidTransport((_, _) => []));
        var d = Assert.Single(await provider.DiscoverDevicesAsync(Endpoints.CompxReceiver(), CancellationToken.None));

        var reading = await provider.ReadBatteryAsync(d, CancellationToken.None);

        Assert.Null(reading.Percentage);
        Assert.Equal(ConnectionState.Offline, reading.ConnectionState);
        Assert.Equal("no-reply", reading.ErrorCode);
    }

    [Fact]
    public async Task UnverifiedReceiverIsDiscoveryOnlyAndNothingIsSent()
    {
        var transport = new FakeHidTransport((_, _) => []);
        var provider = new CompxProvider(transport);

        Assert.False(provider.CanHandle(Endpoints.CompxReceiver(pid: 0xFA68)));
        Assert.False(provider.CanHandle(Endpoints.CompxReceiver(iface: 0)));
        Assert.Empty(await provider.DiscoverDevicesAsync(Endpoints.CompxReceiver(pid: 0xFA68), CancellationToken.None));
        Assert.Empty(transport.Sent);
    }
}
