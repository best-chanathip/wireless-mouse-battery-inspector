using System.Threading.Channels;
using PeripheralBattery.Core;

namespace PeripheralBattery.Providers.Logitech;

/// <summary>
/// Minimal HID++ request/response channel over a receiver's vendor interface.
/// Requests go out as long reports (0x11); replies/errors may arrive on the short (0x10) or long collection,
/// so both are read concurrently.
/// </summary>
internal sealed class HidppChannel : IAsyncDisposable
{
    public const byte ShortReportId = 0x10;
    public const byte LongReportId = 0x11;
    public const int LongReportLength = 20;
    public const byte SoftwareId = 0x0B;

    private readonly List<IHidSession> _sessions;
    private readonly IHidSession _writer;
    private readonly Channel<byte[]> _inbox = Channel.CreateUnbounded<byte[]>();
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _readers = [];

    private HidppChannel(List<IHidSession> sessions, IHidSession writer)
    {
        _sessions = sessions;
        _writer = writer;
        foreach (var s in sessions) _readers.Add(Task.Run(() => PumpAsync(s)));
    }

    public static async Task<HidppChannel> OpenAsync(IHidTransport transport, DeviceEndpoint endpoint, CancellationToken ct)
    {
        var longCol = endpoint.FindCollection(0xFF00, 0x0002)
            ?? throw new NotSupportedException("Endpoint has no HID++ long report collection");
        var shortCol = endpoint.FindCollection(0xFF00, 0x0001);

        var sessions = new List<IHidSession>();
        try
        {
            var writer = await transport.OpenAsync(endpoint, longCol, ct).ConfigureAwait(false);
            sessions.Add(writer);
            if (shortCol is not null) sessions.Add(await transport.OpenAsync(endpoint, shortCol, ct).ConfigureAwait(false));
            return new HidppChannel(sessions, writer);
        }
        catch
        {
            foreach (var s in sessions) await s.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task PumpAsync(IHidSession session)
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var report = await session.ReadAsync(_cts.Token).ConfigureAwait(false);
                if (report.Length >= 4 && report[0] is ShortReportId or LongReportId) _inbox.Writer.TryWrite(report);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { /* session closed or device removed; requests will time out */ }
    }

    /// <summary>Sends a HID++ 2.0 request and returns the 16 (or fewer) parameter bytes of the reply.</summary>
    public async Task<byte[]> RequestAsync(byte deviceIndex, byte featureIndex, byte function, ReadOnlyMemory<byte> parameters,
        TimeSpan timeout, CancellationToken ct)
    {
        var funcSw = (byte)((function << 4) | SoftwareId);
        var req = new byte[LongReportLength];
        req[0] = LongReportId;
        req[1] = deviceIndex;
        req[2] = featureIndex;
        req[3] = funcSw;
        parameters.Span[..Math.Min(parameters.Length, 16)].CopyTo(req.AsSpan(4));

        while (_inbox.Reader.TryRead(out _)) { }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await _writer.WriteAsync(req, timeoutCts.Token).ConfigureAwait(false);
            while (true)
            {
                var r = await _inbox.Reader.ReadAsync(timeoutCts.Token).ConfigureAwait(false);
                if (r[1] != deviceIndex) continue;
                var result = HidppMessages.Match(r, featureIndex, funcSw);
                switch (result.Kind)
                {
                    case HidppMatchKind.Response: return result.Parameters;
                    case HidppMatchKind.Hidpp10Error: throw new HidppException(result.ErrorCode, isHidpp10: true);
                    case HidppMatchKind.Hidpp20Error: throw new HidppException(result.ErrorCode, isHidpp10: false);
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"HID++ request to device {deviceIndex} timed out");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        try { await Task.WhenAll(_readers).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        foreach (var s in _sessions) await s.DisposeAsync().ConfigureAwait(false);
        _cts.Dispose();
    }
}

internal enum HidppMatchKind { NoMatch, Response, Hidpp10Error, Hidpp20Error }

internal readonly record struct HidppMatch(HidppMatchKind Kind, byte[] Parameters, byte ErrorCode);

internal static class HidppMessages
{
    public static HidppMatch Match(byte[] r, byte featureIndex, byte funcSw)
    {
        if (r.Length < 4) return default;
        if (r[0] == HidppChannel.ShortReportId && r[2] == 0x8F && r.Length >= 6 && r[3] == featureIndex && r[4] == funcSw)
            return new(HidppMatchKind.Hidpp10Error, [], r[5]);
        if (r[2] == 0xFF && r.Length >= 6 && r[3] == featureIndex && r[4] == funcSw)
            return new(HidppMatchKind.Hidpp20Error, [], r[5]);
        if (r[2] == featureIndex && r[3] == funcSw)
            return new(HidppMatchKind.Response, r.AsSpan(4).ToArray(), 0);
        return default;
    }
}

public sealed class HidppException(byte errorCode, bool isHidpp10)
    : Exception($"HID++ {(isHidpp10 ? "1.0" : "2.0")} error 0x{errorCode:X2}")
{
    public byte ErrorCode { get; } = errorCode;
    public bool IsHidpp10 { get; } = isHidpp10;

    /// <summary>HID++ 1.0 receiver errors meaning the paired device is not reachable / slot empty.</summary>
    public bool IsDeviceUnreachable => IsHidpp10 && ErrorCode is 0x04 or 0x08 or 0x09;
}
