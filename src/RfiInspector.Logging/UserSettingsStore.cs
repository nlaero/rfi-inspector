using System.Text.Json;
using System.Text.Json.Serialization;

namespace RfiInspector.Logging;

/// <summary>
/// Load/save <see cref="UserSettings"/> as JSON under LocalAppData/RfiInspector/settings.json.
/// </summary>
public sealed class UserSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public UserSettingsStore(string? settingsPath = null)
    {
        SettingsPath = string.IsNullOrWhiteSpace(settingsPath)
            ? DefaultSettingsPath
            : Path.GetFullPath(settingsPath);
    }

    public string SettingsPath { get; }

    public static string DefaultSettingsPath
    {
        get
        {
            string root = AppDataRoot;
            return Path.Combine(root, "settings.json");
        }
    }

    public static string DefaultClipDirectory
    {
        get
        {
            string root = AppDataRoot;
            return Path.Combine(root, "clips");
        }
    }

    public static string AppDataRoot
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.Combine(Path.GetTempPath(), "RfiInspector");
            }

            return Path.Combine(root, "RfiInspector");
        }
    }

    /// <summary>
    /// Loads settings, or returns defaults when the file is missing/corrupt.
    /// </summary>
    public UserSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new UserSettings();
            }

            string json = File.ReadAllText(SettingsPath);
            var loaded = JsonSerializer.Deserialize<UserSettings>(json, JsonOptions);
            if (loaded is null)
            {
                return new UserSettings();
            }

            Normalize(loaded);
            return loaded;
        }
        catch
        {
            return new UserSettings();
        }
    }

    /// <summary>Writes settings atomically (temp file + replace).</summary>
    public void Save(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Normalize(settings);

        string? dir = Path.GetDirectoryName(SettingsPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(settings, JsonOptions);
        string temp = SettingsPath + ".tmp";
        File.WriteAllText(temp, json);
        File.Copy(temp, SettingsPath, overwrite: true);
        try
        {
            File.Delete(temp);
        }
        catch
        {
            // Best-effort cleanup of temp.
        }
    }

    /// <summary>Resolves the effective clip directory (configured or default).</summary>
    public static string ResolveClipDirectory(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!string.IsNullOrWhiteSpace(settings.ClipDirectory))
        {
            return Path.GetFullPath(settings.ClipDirectory.Trim());
        }

        return DefaultClipDirectory;
    }

    private static void Normalize(UserSettings s)
    {
        if (s.SnrThresholdDb < 3f)
        {
            s.SnrThresholdDb = 3f;
        }
        else if (s.SnrThresholdDb > 40f)
        {
            s.SnrThresholdDb = 40f;
        }

        if (s.WindowWidth < 640)
        {
            s.WindowWidth = 640;
        }

        if (s.WindowHeight < 480)
        {
            s.WindowHeight = 480;
        }

        if (string.IsNullOrWhiteSpace(s.WindowState)
            || (!string.Equals(s.WindowState, "Normal", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(s.WindowState, "Maximized", StringComparison.OrdinalIgnoreCase)))
        {
            s.WindowState = "Normal";
        }
        else
        {
            s.WindowState = string.Equals(s.WindowState, "Maximized", StringComparison.OrdinalIgnoreCase)
                ? "Maximized"
                : "Normal";
        }

        if (string.IsNullOrWhiteSpace(s.FrequencySource))
        {
            s.FrequencySource = "Manual";
        }

        if (string.IsNullOrWhiteSpace(s.HamlibHost))
        {
            s.HamlibHost = "127.0.0.1";
        }

        if (s.HamlibPort is <= 0 or >= 65536)
        {
            s.HamlibPort = 4532;
        }

        if (string.IsNullOrWhiteSpace(s.HrdHost))
        {
            s.HrdHost = "127.0.0.1";
        }

        if (s.HrdPort is <= 0 or >= 65536)
        {
            s.HrdPort = 7809;
        }

        if (s.ManualFrequencyMhz <= 0)
        {
            s.ManualFrequencyMhz = 14.250;
        }

        if (string.IsNullOrWhiteSpace(s.ManualMode))
        {
            s.ManualMode = "USB";
        }

        if (s.ClipDurationSeconds < 1.0)
        {
            s.ClipDurationSeconds = 1.0;
        }
        else if (s.ClipDurationSeconds > 10.0)
        {
            s.ClipDurationSeconds = 10.0;
        }

        if (s.ClipMinIntervalSeconds < 1.0)
        {
            s.ClipMinIntervalSeconds = 1.0;
        }

        if (s.ClipCategories is null || s.ClipCategories.Count == 0)
        {
            s.ClipCategories = UserSettings.CreateDefaultClipCategories();
        }
        else
        {
            s.ClipCategories = s.ClipCategories
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (s.ClipCategories.Count == 0)
            {
                s.ClipCategories = UserSettings.CreateDefaultClipCategories();
            }
        }
    }
}
