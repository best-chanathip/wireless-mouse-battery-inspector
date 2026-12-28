using HidSharp;
using PeripheralBattery.Core;

namespace PeripheralBattery.Platforms.Windows;

public sealed class WindowsHidTransport : IHidTransport
{
    public Task<IHidSession> OpenAsync(DeviceEndpoint endpoint, HidCollectionInfo collection, CancellationToken ct) =>
        Task.Run<IHidSession>(() =>
        {
            var dev = DeviceList.Local.GetHidDevices()
                .FirstOrDefault(d => string.Equals(d.DevicePath, collection.Path, StringComparison.OrdinalIgnoreCase))
                ?? throw new DeviceUnreachableException($"HID collection not present: {collection.UsagePage:X4}/{collection.Usage:X4}");
            if (!dev.TryOpen(out var stream))
                throw new IOException($"Cannot open HID collection {collection.UsagePage:X4}/{collection.Usage:X4} (in use or access denied)");
            return new HidSharpSession(collection, stream);
        }, ct);
}

internal sealed class HidSharpSession(HidCollectionInfo collection, HidStream stream) : IHidSession
{
    private const int PollSliceMs = 100;
    private readonly SemaphoreSlim _readLock = new(1, 1);

    public HidCollectionInfo Collection => collection;

    public Task WriteAsync(ReadOnlyMemory<byte> report, CancellationToken ct) => Task.Run(() =>
    {
        var len = Math.Max(collection.OutputReportLength, report.Length);
        var buf = new byte[len];
        report.CopyTo(buf);
        stream.WriteTimeout = 1000;
        stream.Write(buf, 0, buf.Length);
    }, ct);

    public Task SetFeatureAsync(ReadOnlyMemory<byte> report, CancellationToken ct) => Task.Run(() =>
    {
        var buf = new byte[Math.Max(collection.FeatureReportLength, report.Length)];
        report.CopyTo(buf);
        stream.SetFeature(buf);
    }, ct);

    public async Task<byte[]> ReadAsync(CancellationToken ct)
    {
        await _readLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var buf = new byte[Math.Max(collection.InputReportLength, 1)];
                stream.ReadTimeout = PollSliceMs;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var n = stream.Read(buf, 0, buf.Length);
                        if (n > 0) return buf.AsSpan(0, n).ToArray();
                    }
                    catch (TimeoutException) { }
                }
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            _readLock.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        stream.Dispose();
        _readLock.Dispose();
        return ValueTask.CompletedTask;
    }
}
