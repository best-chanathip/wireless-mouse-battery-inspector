using System.Text.RegularExpressions;
using HidSharp;
using HidSharp.Reports;
using PeripheralBattery.Core;

namespace PeripheralBattery.Platforms.Windows;

/// <summary>Enumerates HID collections via HidSharp and groups them per physical USB interface.</summary>
public sealed partial class WindowsHidDiscovery : IDeviceDiscovery
{
    public Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken ct) =>
        Task.Run<IReadOnlyList<DeviceEndpoint>>(() =>
        {
            var groups = new Dictionary<string, List<(HidDevice Dev, HidCollectionInfo Info)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var dev in DeviceList.Local.GetHidDevices())
            {
                ct.ThrowIfCancellationRequested();
                var info = Describe(dev);
                var key = InterfaceKey(dev.DevicePath);
                if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
                list.Add((dev, info));
            }

            return groups
                .Select(g => BuildEndpoint(g.Key, g.Value))
                .OrderBy(e => e.VidPid).ThenBy(e => e.InterfaceNumber)
                .ToList();
        }, ct);

    private static DeviceEndpoint BuildEndpoint(string key, List<(HidDevice Dev, HidCollectionInfo Info)> items)
    {
        var first = items[0].Dev;
        return new DeviceEndpoint(
            EndpointId: key,
            Platform: "windows",
            TransportKind: TransportKind.Hid,
            VendorId: (ushort)first.VendorID,
            ProductId: (ushort)first.ProductID,
            InterfaceNumber: ParseInterfaceNumber(first.DevicePath),
            ProductName: items.Select(i => TryGet(i.Dev.GetProductName)).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
            ManufacturerName: items.Select(i => TryGet(i.Dev.GetManufacturer)).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
            Collections: items.Select(i => i.Info).OrderBy(c => c.UsagePage).ThenBy(c => c.Usage).ToList());
    }

    private static HidCollectionInfo Describe(HidDevice dev)
    {
        ushort page = 0, usage = 0;
        try
        {
            var top = dev.GetReportDescriptor().DeviceItems.FirstOrDefault();
            var raw = top?.Usages.GetAllValues().FirstOrDefault() ?? 0u;
            page = (ushort)(raw >> 16);
            usage = (ushort)(raw & 0xFFFF);
        }
        catch (Exception)
        {
            // Some system collections (e.g. keyboards) deny descriptor access; keep zeros.
        }

        return new HidCollectionInfo(dev.DevicePath, page, usage,
            SafeLen(dev.GetMaxInputReportLength), SafeLen(dev.GetMaxOutputReportLength), SafeLen(dev.GetMaxFeatureReportLength));
    }

    /// <summary>
    /// Collections of one interface share the path except for "&amp;colNN" and the trailing instance ordinal,
    /// e.g. hid#vid_046d&amp;pid_c548&amp;mi_02&amp;col01#8&amp;2a6e8f5&amp;0&amp;0000#{guid}.
    /// </summary>
    internal static string InterfaceKey(string path)
    {
        var p = path.ToLowerInvariant();
        var parts = p.Split('#');
        if (parts.Length < 3) return p;
        parts[1] = ColRegex().Replace(parts[1], "");
        if (ColRegex().IsMatch(p)) parts[2] = TrailingOrdinalRegex().Replace(parts[2], "");
        return string.Join('#', parts.Take(3));
    }

    private static int? ParseInterfaceNumber(string path)
    {
        var m = InterfaceRegex().Match(path);
        return m.Success ? Convert.ToInt32(m.Groups[1].Value, 16) : null;
    }

    private static string? TryGet(Func<string> f)
    {
        try { return f(); } catch { return null; }
    }

    private static int SafeLen(Func<int> f)
    {
        try { return f(); } catch { return 0; }
    }

    [GeneratedRegex("&col[0-9a-f]{2}", RegexOptions.IgnoreCase)]
    private static partial Regex ColRegex();

    [GeneratedRegex("&[0-9a-f]{4}$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingOrdinalRegex();

    [GeneratedRegex("mi_([0-9a-f]{2})", RegexOptions.IgnoreCase)]
    private static partial Regex InterfaceRegex();
}
