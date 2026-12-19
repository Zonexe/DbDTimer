using System.IO;
using System.Text.Json;

namespace DbDTimer.Infrastructure.Configuration;

/// <summary>Loads and saves <see cref="AppConfig"/> from %APPDATA%\DbDTimer\config.json.</summary>
public sealed class AppConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string ConfigDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DbDTimer");

    public static string ConfigFilePath => Path.Combine(ConfigDirectory, "config.json");

    public AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                var json = File.ReadAllText(ConfigFilePath);
                return JsonSerializer.Deserialize<AppConfig>(json) ?? new AppConfig();
            }
        }
        catch (Exception)
        {
            // Corrupt/unreadable config: fall back to defaults rather than crash.
        }

        var defaults = new AppConfig();
        Save(defaults);
        return defaults;
    }

    public void Save(AppConfig config)
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(ConfigFilePath, JsonSerializer.Serialize(config, JsonOptions));
    }
}
