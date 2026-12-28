using System.Text.Json;
using System.Text.Json.Serialization;
using PeripheralBattery.Application;
using PeripheralBattery.Core;
using PeripheralBattery.Platforms.Windows;
using PeripheralBattery.Providers.Compx;
using PeripheralBattery.Providers.Logitech;

var cmd = args.FirstOrDefault()?.ToLowerInvariant() ?? "help";
var json = args.Contains("--json");
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

var transport = new WindowsHidTransport();
var monitor = new MonitorService(new WindowsHidDiscovery(), [new LogitechHidppProvider(transport), new CompxProvider(transport)]);

try
{
    switch (cmd)
    {
        case "scan":
            await Scan(args.Contains("--all"), cts.Token);
            return 0;
        case "read":
            await Read(monitor, json, cts.Token);
            return 0;
        case "probe-compx":
            await ProbeCompx(transport, cts.Token);
            return 0;
        case "watch":
            var interval = TimeSpan.FromSeconds(int.TryParse(OptionValue("--interval"), out var s) && s >= 5 ? s : 60);
            await Watch(monitor, interval, cts.Token);
            return 0;
        default:
            Console.WriteLine("""
                Wireless Mouse Battery Hub - diagnostic CLI
                Usage:
                  pbm scan [--all]           List HID endpoints (vendor collections only unless --all). Discovery-only, sends nothing.
                  pbm read [--json]          Discover supported devices and read battery once.
                  pbm watch [--interval N]   Re-read every N seconds (default 60, min 5). Ctrl+C to stop.
                  pbm probe-compx            Diagnostic: send the verified Compx get-power query and dump raw replies.
                """);
            return cmd == "help" ? 0 : 1;
    }
}
catch (OperationCanceledException)
{
    return 130;
}

string? OptionValue(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static async Task Scan(bool all, CancellationToken ct)
{
    var endpoints = await new WindowsHidDiscovery().DiscoverAsync(ct);
    foreach (var e in endpoints)
    {
        if (!all && e.Collections.All(c => c.UsagePage < 0xFF00)) continue;
        Console.WriteLine($"{e.VidPid} MI={e.InterfaceNumber?.ToString() ?? "-"} \"{e.ManufacturerName}\" \"{e.ProductName}\"");
        Console.WriteLine($"  endpoint: {e.EndpointId}");
        foreach (var c in e.Collections)
            Console.WriteLine($"  usage {c.UsagePage:X4}/{c.Usage:X4} in={c.InputReportLength} out={c.OutputReportLength} feat={c.FeatureReportLength}");
    }
}

// Diagnostic: sends the verified get-power request and dumps every raw input report for 1.5 s.
static async Task ProbeCompx(IHidTransport transport, CancellationToken ct)
{
    var provider = new CompxProvider(transport);
    var endpoints = await new WindowsHidDiscovery().DiscoverAsync(ct);
    foreach (var ep in endpoints.Where(provider.CanHandle))
    {
        Console.WriteLine($"{ep.VidPid} {ep.ProductName}");
        await using var input = await transport.OpenAsync(ep, ep.FindCollection(0xFF01, 0x0000)!, ct);
        await using var feature = await transport.OpenAsync(ep, ep.FindCollection(0xFF02, 0x0002)!, ct);
        using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
        window.CancelAfter(1500);
        var started = DateTime.UtcNow;
        var reader = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var r = await input.ReadAsync(window.Token);
                    Console.WriteLine($"  +{(DateTime.UtcNow - started).TotalMilliseconds,5:F0}ms in : {Convert.ToHexString(r)}");
                }
            }
            catch (OperationCanceledException) { }
        });
        var req = CompxProvider.BuildPowerRequest();
        Console.WriteLine($"  out feature: {Convert.ToHexString(req)}");
        await feature.SetFeatureAsync(req, ct);
        await reader;
    }
}

static async Task Read(MonitorService monitor, bool json, CancellationToken ct)
{
    var discovery = await monitor.DiscoverAsync(ct);
    var statuses = await monitor.ReadAllAsync(discovery.Devices, ignoreBackoff: true, ct);

    if (json)
    {
        var opts = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            generatedAtUtc = DateTimeOffset.UtcNow,
            endpoints = discovery.Endpoints
                .Where(e => e.ProviderIds.Count > 0 || e.Endpoint.Collections.Any(c => c.UsagePage >= 0xFF00))
                .Select(e => new { e.Endpoint.VidPid, e.Endpoint.InterfaceNumber, e.Endpoint.ProductName, providers = e.ProviderIds, e.Error, supported = e.ProviderIds.Count > 0 }),
            devices = statuses.Select(s => new { s.Device.DeviceId, s.Device.Vendor, s.Device.Model, s.Device.Category, s.Device.ConnectionMode, s.Device.ProviderId, current = s.Current, s.LastSuccessful }),
        }, opts));
        return;
    }

    Console.WriteLine("Endpoints:");
    foreach (var e in discovery.Endpoints.Where(e => e.ProviderIds.Count > 0 || e.Endpoint.Collections.Any(c => c.UsagePage >= 0xFF00)))
    {
        var state = e.ProviderIds.Count > 0 ? $"supported by {string.Join(",", e.ProviderIds)}" : "discovery-only (no verified protocol)";
        Console.WriteLine($"  {e.Endpoint.VidPid} MI={e.Endpoint.InterfaceNumber} {e.Endpoint.ProductName} - {state}{(e.Error is null ? "" : $" [error: {e.Error}]")}");
    }
    Console.WriteLine();
    PrintStatuses(statuses);
}

static async Task Watch(MonitorService monitor, TimeSpan interval, CancellationToken ct)
{
    var discovery = await monitor.DiscoverAsync(ct);
    var lastDiscovery = DateTimeOffset.UtcNow;
    while (!ct.IsCancellationRequested)
    {
        // Periodic rediscovery picks up devices that were asleep/offline or newly plugged.
        if (discovery.Devices.Count == 0 || DateTimeOffset.UtcNow - lastDiscovery > TimeSpan.FromMinutes(5))
        {
            discovery = await monitor.DiscoverAsync(ct);
            lastDiscovery = DateTimeOffset.UtcNow;
        }
        Console.WriteLine($"--- {DateTime.Now:HH:mm:ss} ---");
        PrintStatuses(await monitor.ReadAllAsync(discovery.Devices, ignoreBackoff: false, ct));
        await Task.Delay(interval, ct);
    }
}

static void PrintStatuses(IReadOnlyList<DeviceStatus> statuses)
{
    if (statuses.Count == 0)
    {
        Console.WriteLine("No supported devices online.");
        return;
    }
    foreach (var s in statuses)
    {
        var c = s.Current;
        var pct = c.Percentage is { } p ? $"{(c.Accuracy == PercentageAccuracy.Approximate ? "~" : "")}{p}%" : "--";
        var line = $"{s.Device.Vendor} {s.Device.Model} [{s.Device.DeviceId}]: {pct} {c.ChargeState} {c.ConnectionState} {c.Quality}";
        if (c.ErrorCode is not null) line += $" ({c.ErrorCode})";
        if (c.Detail is not null) line += $" {c.Detail}";
        if (s.IsStale && s.LastSuccessful is { } last)
            line += $" | last good {last.Percentage}% at {last.ObservedAtUtc.ToLocalTime():HH:mm:ss}";
        Console.WriteLine("  " + line);
    }
}
