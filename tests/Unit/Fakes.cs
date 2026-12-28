using System.Threading.Channels;
using PeripheralBattery.Core;

namespace PeripheralBattery.Tests.Unit;

/// <summary>
/// In-memory HID transport. The responder receives (target collection, outgoing report) and returns replies,
/// each routed to the open session whose collection matches the given usage page/usage.
/// </summary>
internal sealed class FakeHidTransport(Func<HidCollectionInfo, byte[], IEnumerable<FakeReply>> responder) : IHidTransport
{
    private readonly List<FakeSession> _sessions = [];
    public List<byte[]> Sent { get; } = [];

    public Task<IHidSession> OpenAsync(DeviceEndpoint endpoint, HidCollectionInfo collection, CancellationToken ct)
    {
        var s = new FakeSession(this, collection);
        lock (_sessions) _sessions.Add(s);
        return Task.FromResult<IHidSession>(s);
    }

    internal void Dispatch(HidCollectionInfo from, byte[] report)
    {
        lock (Sent) Sent.Add(report);
        foreach (var reply in responder(from, report))
        {
            lock (_sessions)
                foreach (var s in _sessions.Where(s => s.Collection.UsagePage == reply.UsagePage && s.Collection.Usage == reply.Usage))
                    s.Inbox.Writer.TryWrite(reply.Report);
        }
    }

    internal void Remove(FakeSession s)
    {
        lock (_sessions) _sessions.Remove(s);
    }
}

internal sealed record FakeReply(ushort UsagePage, ushort Usage, byte[] Report);

internal sealed class FakeSession(FakeHidTransport owner, HidCollectionInfo collection) : IHidSession
{
    public Channel<byte[]> Inbox { get; } = Channel.CreateUnbounded<byte[]>();
    public HidCollectionInfo Collection => collection;

    public Task WriteAsync(ReadOnlyMemory<byte> report, CancellationToken ct)
    {
        owner.Dispatch(collection, report.ToArray());
        return Task.CompletedTask;
    }

    public Task SetFeatureAsync(ReadOnlyMemory<byte> report, CancellationToken ct) => WriteAsync(report, ct);

    public async Task<byte[]> ReadAsync(CancellationToken ct) => await Inbox.Reader.ReadAsync(ct);

    public ValueTask DisposeAsync()
    {
        owner.Remove(this);
        return ValueTask.CompletedTask;
    }
}

internal sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = now;
}

internal static class Endpoints
{
    public static DeviceEndpoint LogitechReceiver(string id = "ep-logi") => new(id, "test", TransportKind.Hid, 0x046D, 0xC548, 2,
        "USB Receiver", "Logitech",
        [
            new HidCollectionInfo("short", 0xFF00, 0x0001, 7, 7, 0),
            new HidCollectionInfo("long", 0xFF00, 0x0002, 20, 20, 0),
        ]);

    public static DeviceEndpoint CompxReceiver(ushort pid = 0xFA7C, int iface = 1) => new("ep-compx", "test", TransportKind.Hid, 0x25A7, pid, iface,
        "Acme Glide Wireless", "Compx",
        [
            new HidCollectionInfo("in", 0xFF01, 0x0000, 17, 0, 0),
            new HidCollectionInfo("feat", 0xFF02, 0x0002, 0, 0, 17),
        ]);
}
