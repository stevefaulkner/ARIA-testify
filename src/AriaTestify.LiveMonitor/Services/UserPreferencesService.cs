using System.IO;
using System.Text.Json;

namespace AriaTestify.LiveMonitor.Services;

public sealed class UserPreferences
{
    public bool CompactMode { get; set; }
    public bool AlwaysOnTop { get; set; }
    public bool ShowDetailsPane { get; set; } = true;
}

public static class UserPreferencesService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string SettingsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ARIA Testify",
        "Live Monitor",
        "settings.json");

    public static UserPreferences Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new UserPreferences();
            }

            var json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<UserPreferences>(json, JsonOptions) ?? new UserPreferences();
        }
        catch (Exception ex)
        {
            DiagnosticLogService.Write("Settings load failure", ex);
            return new UserPreferences();
        }
    }

    public static void Save(UserPreferences preferences)
    {
        try
        {
            var directory = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporaryPath = SettingsPath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(preferences, JsonOptions));
            File.Move(temporaryPath, SettingsPath, true);
        }
        catch (Exception ex)
        {
            DiagnosticLogService.Write("Settings save failure", ex);
        }
    }
}
