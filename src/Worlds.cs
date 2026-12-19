using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FoundryTunnelLauncher;

/// <summary>A Foundry world found on disk.</summary>
public sealed record WorldInfo(string Id, string Title, string System, DateTime? LastPlayed);

/// <summary>Reads the worlds in Foundry's user data folder and the "default world" setting.</summary>
public static class Worlds
{
    /// <summary>Lists {dataPath}\Data\worlds\*\world.json, most recently played first.</summary>
    public static List<WorldInfo> List(string? dataPath)
    {
        var result = new List<WorldInfo>();
        try
        {
            var root = string.IsNullOrWhiteSpace(dataPath) ? FoundryLocator.DefaultDataPath : dataPath;
            var worldsDir = Path.Combine(root, "Data", "worlds");
            if (!Directory.Exists(worldsDir)) return result;

            var systemTitles = ReadSystemTitles(Path.Combine(root, "Data", "systems"));

            foreach (var dir in Directory.EnumerateDirectories(worldsDir))
            {
                var manifest = Path.Combine(dir, "world.json");
                if (!File.Exists(manifest)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
                    var r = doc.RootElement;
                    var id = GetString(r, "id") ?? Path.GetFileName(dir);
                    var title = GetString(r, "title") ?? id;
                    var system = GetString(r, "system") ?? "";
                    if (systemTitles.TryGetValue(system, out var sysTitle)) system = sysTitle;
                    result.Add(new WorldInfo(id, title, system, ParseLastPlayed(GetString(r, "lastPlayed"))));
                }
                catch
                {
                    // Skip a world whose manifest can't be read.
                }
            }
        }
        catch
        {
            // Data folder not readable: show no worlds.
        }

        return result
            .OrderByDescending(w => w.LastPlayed ?? DateTime.MinValue)
            .ThenBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static Dictionary<string, string> ReadSystemTitles(string systemsDir)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(systemsDir)) return map;
            foreach (var dir in Directory.EnumerateDirectories(systemsDir))
            {
                try
                {
                    var manifest = Path.Combine(dir, "system.json");
                    if (!File.Exists(manifest)) continue;
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
                    var id = GetString(doc.RootElement, "id") ?? Path.GetFileName(dir);
                    var title = GetString(doc.RootElement, "title");
                    if (!string.IsNullOrWhiteSpace(title)) map[id] = title;
                }
                catch
                {
                    // Ignore a broken system manifest.
                }
            }
        }
        catch
        {
            // Ignore.
        }
        return map;
    }

    private static string? GetString(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static readonly Regex JsDate = new(
        @"^\w{3} (\w{3}) (\d{1,2}) (\d{4}) (\d{2}):(\d{2}):(\d{2}) GMT([+-])(\d{2})(\d{2})",
        RegexOptions.Compiled);

    /// <summary>
    /// Foundry stores lastPlayed as a JavaScript date string, e.g.
    /// "Fri Dec 18 2026 13:56:57 GMT-0800 (Pacific Standard Time)". Older versions used ISO dates.
    /// </summary>
    public static DateTime? ParseLastPlayed(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;

        var m = JsDate.Match(s);
        if (m.Success)
        {
            var text = $"{m.Groups[2].Value.PadLeft(2, '0')} {m.Groups[1].Value} {m.Groups[3].Value} " +
                       $"{m.Groups[4].Value}:{m.Groups[5].Value}:{m.Groups[6].Value} " +
                       $"{m.Groups[7].Value}{m.Groups[8].Value}:{m.Groups[9].Value}";
            if (DateTimeOffset.TryParseExact(text, "dd MMM yyyy HH:mm:ss zzz", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var dto))
                return dto.LocalDateTime;
        }

        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var iso))
            return iso.LocalDateTime;
        return null;
    }

    private static string OptionsPath(string? dataPath) =>
        Path.Combine(string.IsNullOrWhiteSpace(dataPath) ? FoundryLocator.DefaultDataPath : dataPath, "Config", "options.json");

    /// <summary>The "world" Foundry launches by itself on start-up (Setup > Configuration > Default World), if any.</summary>
    public static string? ReadDefaultWorld(string? dataPath)
    {
        try
        {
            var path = OptionsPath(dataPath);
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var w = GetString(doc.RootElement, "world");
            return string.IsNullOrWhiteSpace(w) ? null : w;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Starting Foundry with --world can make Foundry save that world as its default in options.json.
    /// After Foundry closes, put the default back to what it was before we launched it.
    /// Only touches the "world" key, and only if it changed to the world we launched.
    /// </summary>
    public static void RestoreDefaultWorld(string? dataPath, string launchedWorld, string? previousDefault)
    {
        try
        {
            var path = OptionsPath(dataPath);
            if (!File.Exists(path)) return;
            var node = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            if (node == null) return;

            var current = node["world"]?.GetValueKind() == JsonValueKind.String ? node["world"]!.GetValue<string>() : null;
            if (!string.Equals(current, launchedWorld, StringComparison.Ordinal)) return;
            if (string.Equals(current, previousDefault, StringComparison.Ordinal)) return;

            node["world"] = previousDefault == null ? null : JsonValue.Create(previousDefault);
            File.WriteAllText(path, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Not fatal.
        }
    }
}
