using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PeripheralBattery.Application;

namespace PeripheralBattery.Infrastructure;

/// <summary>
/// Versioned JSON configuration. Unreadable or newer-schema files are backed up (never silently overwritten)
/// and defaults are used. Writes are atomic (temp file + replace).
/// </summary>
public sealed class JsonConfigStore(string path) : IConfigStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Migrations keyed by source version; each upgrades the JSON tree by one version.</summary>
    private static readonly Dictionary<int, Action<JsonObject>> Migrations = new()
    {
        // v0 = file without schemaVersion; same shape as v1.
        [0] = _ => { },
    };

    public string Path => path;

    public static string DefaultWindowsPath() => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WirelessMouseBatteryHub", "config.json");

    /// <summary>Location used before the rename to "Wireless Mouse Battery Hub".</summary>
    public static string LegacyWindowsPath() => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PeripheralBattery", "config.json");

    /// <summary>Copies a config from an older location once, if this store has none yet. The old file is left in place.</summary>
    public void ImportIfMissing(string legacyPath)
    {
        if (File.Exists(path) || !File.Exists(legacyPath)) return;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.Copy(legacyPath, path);
    }

    public AppConfig Load()
    {
        if (!File.Exists(path)) return new AppConfig();
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject root) throw new JsonException("Root is not an object");
            var version = root["schemaVersion"]?.GetValue<int>() ?? 0;
            if (version > AppConfig.CurrentSchemaVersion)
            {
                Backup($"v{version}");
                return new AppConfig();
            }
            for (var v = version; v < AppConfig.CurrentSchemaVersion; v++) Migrations[v](root);
            root["schemaVersion"] = AppConfig.CurrentSchemaVersion;
            return (root.Deserialize<AppConfig>(Options) ?? new AppConfig()).Normalize();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            Backup("corrupt");
            return new AppConfig();
        }
    }

    public void Save(AppConfig config)
    {
        config.Normalize();
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, Options));
        File.Move(tmp, path, overwrite: true);
    }

    private void Backup(string reason)
    {
        var target = $"{path}.{reason}-{DateTime.Now:yyyyMMddHHmmss}.bak";
        try { File.Move(path, target, overwrite: true); } catch (IOException) { }
    }
}
