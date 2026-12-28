using PeripheralBattery.Core;
using PeripheralBattery.Providers.Logitech;

namespace PeripheralBattery.Tests.Unit;

public class LogitechHidppProviderTests
{
    private const byte Sw = 0x0B;

    /// <summary>Simulated Bolt receiver with one HID++ 4.5 mouse on slot 2 supporting UnifiedBattery (0x1004).</summary>
    private sealed class SimulatedReceiver
    {
        public bool MouseOnline { get; set; } = true;
        public byte StateOfCharge { get; set; } = 73;
        public byte ChargingStatus { get; set; } = 1;
        private const string Name = "MX Test Mouse";
        private static readonly Dictionary<ushort, byte> Features = new() { [0x1004] = 5, [0x0005] = 3, [0x0003] = 2 };

        public IEnumerable<FakeReply> Respond(HidCollectionInfo _, byte[] req)
        {
            byte dev = req[1], feat = req[2], funcSw = req[3];
            int func = funcSw >> 4;

            // Unsolicited notification with swId 0 must be ignored by the correlator.
            yield return Long(dev, feat, (byte)(func << 4), [0xEE]);

            if (dev != 2 || !MouseOnline)
            {
                yield return new FakeReply(0xFF00, 0x0001, [0x10, dev, 0x8F, feat, funcSw, 0x09, 0x00]);
                yield break;
            }

            byte[] p = (feat, func) switch
            {
                (0, 1) => [4, 5, req[6]],
                (0, 0) => [Features.GetValueOrDefault((ushort)((req[4] << 8) | req[5])), 0, 0],
                (3, 0) => [(byte)Name.Length],
                (3, 1) => System.Text.Encoding.UTF8.GetBytes(Name[req[4]..].PadRight(16, '\0')[..16]),
                (3, 2) => [3],
                (2, 0) => [1, 0xDE, 0xAD, 0xBE, 0xEF, 0, 0x04, 0xB0, 0x23, 0, 0, 0, 0],
                (5, 0) => [0x0F, 0x03],
                (5, 1) => [StateOfCharge, 0x04, ChargingStatus, 1],
                _ => throw new InvalidOperationException($"unexpected request feat={feat} func={func}"),
            };
            yield return Long(dev, feat, funcSw, p);
        }

        private static FakeReply Long(byte dev, byte feat, byte funcSw, byte[] p)
        {
            var r = new byte[20];
            r[0] = 0x11; r[1] = dev; r[2] = feat; r[3] = funcSw;
            p.AsSpan(0, Math.Min(p.Length, 16)).CopyTo(r.AsSpan(4));
            return new FakeReply(0xFF00, 0x0002, r);
        }
    }

    [Fact]
    public async Task DiscoversOnlyReachableSlotAndReadsExactPercentage()
    {
        var sim = new SimulatedReceiver();
        var transport = new FakeHidTransport(sim.Respond);
        var provider = new LogitechHidppProvider(transport);

        var devices = await provider.DiscoverDevicesAsync(Endpoints.LogitechReceiver(), CancellationToken.None);

        var d = Assert.Single(devices);
        Assert.Equal("MX Test Mouse", d.Model);
        Assert.Equal(DeviceCategory.Mouse, d.Category);
        Assert.StartsWith("logitech:", d.DeviceId);
        Assert.DoesNotContain("deadbeef", d.DeviceId, StringComparison.OrdinalIgnoreCase);

        var reading = await provider.ReadBatteryAsync(d, CancellationToken.None);
        Assert.Equal(73, reading.Percentage);
        Assert.Equal(PercentageAccuracy.Exact, reading.Accuracy);
        Assert.Equal(ChargeState.Charging, reading.ChargeState);
        Assert.Equal(ReadingQuality.Fresh, reading.Quality);
        Assert.All(transport.Sent, r => Assert.Equal(Sw, (byte)(r[3] & 0x0F)));
    }

    [Fact]
    public async Task OfflineMouseIsReportedOfflineNotZeroPercent()
    {
        var sim = new SimulatedReceiver();
        var provider = new LogitechHidppProvider(new FakeHidTransport(sim.Respond));
        var d = Assert.Single(await provider.DiscoverDevicesAsync(Endpoints.LogitechReceiver(), CancellationToken.None));

        sim.MouseOnline = false;
        var reading = await provider.ReadBatteryAsync(d, CancellationToken.None);

        Assert.Null(reading.Percentage);
        Assert.Equal(ConnectionState.Offline, reading.ConnectionState);
        Assert.Equal(ReadingQuality.Unavailable, reading.Quality);
    }

    [Fact]
    public void RejectsNonLogitechOrMissingLongCollection()
    {
        var provider = new LogitechHidppProvider(new FakeHidTransport((_, _) => []));
        var ep = Endpoints.LogitechReceiver();
        Assert.True(provider.CanHandle(ep));
        Assert.False(provider.CanHandle(ep with { VendorId = 0x1234 }));
        Assert.False(provider.CanHandle(ep with { Collections = [ep.Collections[0]] }));
    }

    [Theory]
    [InlineData(new byte[] { 0, 0x08, 0, 0 }, false, 90, PercentageAccuracy.Approximate)]
    [InlineData(new byte[] { 0, 0x02, 0, 0 }, false, 20, PercentageAccuracy.Approximate)]
    [InlineData(new byte[] { 0, 0x00, 0, 0 }, false, null, PercentageAccuracy.None)]
    [InlineData(new byte[] { 64, 0x04, 0, 0 }, true, 64, PercentageAccuracy.Exact)]
    public void UnifiedBatteryCoarseLevelsAreFlaggedApproximate(byte[] payload, bool soc, int? pct, PercentageAccuracy acc)
    {
        var d = HidppBatteryDecoder.DecodeUnified(payload, soc);
        Assert.Equal(pct, d.Percentage);
        Assert.Equal(acc, d.Accuracy);
    }

    [Fact]
    public void VoltageIsApproximateAndChargingFlagDecoded()
    {
        var d = HidppBatteryDecoder.DecodeVoltage([0x0F, 0x3C, 0x80]); // 3900 mV, charging
        Assert.Equal(65, d.Percentage);
        Assert.Equal(PercentageAccuracy.Approximate, d.Accuracy);
        Assert.Equal(ChargeState.Charging, d.ChargeState);
        Assert.Null(HidppBatteryDecoder.DecodeVoltage([0, 0, 0]).Percentage);
    }
}
