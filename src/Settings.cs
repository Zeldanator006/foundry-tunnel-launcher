using System.Text.Json;

namespace FoundryTunnelLauncher;

/// <summary>User settings, stored in %LOCALAPPDATA%\FoundryTunnelLauncher\settings.json.</summary>
public sealed class Settings
{
    /// <summary>Path to "Foundry Virtual Tabletop.exe", or to resources\app\main.js / main.mjs (run with Node).</summary>
    public string FoundryPath { get; set; } = "";

    /// <summary>Optional Foundry user data folder. Empty = Foundry's default.</summary>
    public string DataPath { get; set; } = "";

    /// <summary>World id picked last time; empty = normal start-up (Foundry's Setup screen).</summary>
    public string LastWorld { get; set; } = "";

    /// <summary>Port Foundry listens on.</summary>
    public int Port { get; set; } = 30000;

    public static string AppFolder
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FoundryTunnelLauncher");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string FilePath => Path.Combine(AppFolder, "settings.json");

    public static Settings Load()
    {
        Settings s;
        try
        {
            s = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings()
                : new Settings();
        }
        catch
        {
            s = new Settings();
        }

        if (string.IsNullOrWhiteSpace(s.FoundryPath) || !File.Exists(s.FoundryPath))
            s.FoundryPath = FoundryLocator.FindFoundry() ?? s.FoundryPath;

        if (!File.Exists(FilePath))
            s.Port = FoundryLocator.ReadConfiguredPort(s.DataPath) ?? s.Port;

        return s;
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Not fatal: settings just won't persist.
        }
    }
}
