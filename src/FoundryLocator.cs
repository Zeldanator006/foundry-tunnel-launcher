using System.Text.Json;

namespace FoundryTunnelLauncher;

/// <summary>Finds a Foundry VTT install and its configured port.</summary>
public static class FoundryLocator
{
    private const string ExeName = "Foundry Virtual Tabletop.exe";

    public static string? FindFoundry()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        string[] candidates =
        {
            Path.Combine(localAppData, "Programs", "Foundry Virtual Tabletop", ExeName),
            Path.Combine(localAppData, "Programs", "FoundryVTT", ExeName),
            Path.Combine(programFiles, "Foundry Virtual Tabletop", ExeName),
            Path.Combine(programFilesX86, "Foundry Virtual Tabletop", ExeName),
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>Foundry's default user data folder on Windows.</summary>
    public static string DefaultDataPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FoundryVTT");

    /// <summary>
    /// True if Foundry has an Administrator Password set. Foundry stores its hash in
    /// {dataPath}\Config\admin.txt; without it, anyone with the link reaches the Setup screen.
    /// Returns null if the data folder can't be found, so we don't warn on a guess.
    /// </summary>
    public static bool? HasAdminPassword(string? dataPath)
    {
        try
        {
            var root = string.IsNullOrWhiteSpace(dataPath) ? DefaultDataPath : dataPath;
            var config = Path.Combine(root, "Config");
            if (!Directory.Exists(config)) return null;
            var admin = Path.Combine(config, "admin.txt");
            return File.Exists(admin) && new FileInfo(admin).Length > 0;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Reads "port" from {dataPath}\Config\options.json, if present.</summary>
    public static int? ReadConfiguredPort(string? dataPath)
    {
        try
        {
            var root = string.IsNullOrWhiteSpace(dataPath) ? DefaultDataPath : dataPath;
            var options = Path.Combine(root, "Config", "options.json");
            if (!File.Exists(options)) return null;

            using var doc = JsonDocument.Parse(File.ReadAllText(options));
            if (doc.RootElement.TryGetProperty("port", out var port) && port.TryGetInt32(out var p) && p is > 0 and < 65536)
                return p;
        }
        catch
        {
            // Ignore unreadable config.
        }
        return null;
    }
}
