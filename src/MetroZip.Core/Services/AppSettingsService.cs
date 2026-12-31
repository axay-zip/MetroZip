using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MetroZip.Core.Models;

namespace MetroZip.Core.Services;

public sealed class AppSettings
{
    public string ThemeBase { get; set; } = "System"; // "System", "Dark", or "Light"
    public string AccentColor { get; set; } = "Cobalt";
    public string CustomSevenZipPath { get; set; } = string.Empty;
    public string DefaultCreateFormat { get; set; } = "7z";
    public int DefaultCompressionLevel { get; set; } = 5;
    public ExtractPathMode DefaultExtractPathMode { get; set; } = ExtractPathMode.SmartRootStrip;
    public OverwriteMode DefaultOverwriteMode { get; set; } = OverwriteMode.OverwriteAll;
    public bool OpenFolderAfterExtract { get; set; } = true;
    public ZipBombSettings ZipBomb { get; set; } = new();
    public List<string> RecentArchives { get; set; } = [];
    public Dictionary<string, string> RecentSafety { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Persists MetroZip preferences to JSON and applies optional environment variable overrides
/// (from process environment or an adjacent .env file).
/// </summary>
public sealed class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string SettingsFilePath { get; }

    public AppSettingsService(string? customDirectory = null)
    {
        LoadDotEnvIfPresent();

        string? envDir = Environment.GetEnvironmentVariable("METROZIP_SETTINGS_DIR");
        string dir = !string.IsNullOrWhiteSpace(customDirectory)
            ? customDirectory
            : !string.IsNullOrWhiteSpace(envDir)
                ? envDir.Trim()
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MetroZip");

        SettingsFilePath = Path.Combine(dir, "settings.json");
    }

    public AppSettings Load()
    {
        AppSettings? settings = null;
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            }
        }
        catch
        {
            // Fall back to defaults if settings file is unreadable or corrupted
        }

        settings ??= new AppSettings();
        settings.ZipBomb ??= new ZipBombSettings();
        settings.RecentArchives ??= [];
        settings.RecentSafety ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        ApplyEnvironmentOverrides(settings);
        return settings;
    }

    public void Save(AppSettings settings)
    {
        string? dir = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(SettingsFilePath, json);
    }

    public void RecordRecentArchive(AppSettings settings, string archivePath, string safety = "Unknown")
    {
        if (string.IsNullOrWhiteSpace(archivePath)) return;
        settings.RecentArchives.RemoveAll(p => string.Equals(p, archivePath, StringComparison.OrdinalIgnoreCase));
        settings.RecentArchives.Insert(0, archivePath);
        if (settings.RecentArchives.Count > 12)
        {
            settings.RecentArchives.RemoveRange(12, settings.RecentArchives.Count - 12);
        }

        settings.RecentSafety ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        settings.RecentSafety[archivePath] = safety;
        var keep = new HashSet<string>(settings.RecentArchives, StringComparer.OrdinalIgnoreCase);
        foreach (string stale in settings.RecentSafety.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            settings.RecentSafety.Remove(stale);
        }
        Save(settings);
    }

    private static void ApplyEnvironmentOverrides(AppSettings settings)
    {
        string? enginePath = Environment.GetEnvironmentVariable("METROZIP_ENGINE_PATH");
        if (!string.IsNullOrWhiteSpace(enginePath))
        {
            settings.CustomSevenZipPath = enginePath.Trim();
        }

        string? defaultFormat = Environment.GetEnvironmentVariable("METROZIP_DEFAULT_FORMAT");
        if (!string.IsNullOrWhiteSpace(defaultFormat))
        {
            settings.DefaultCreateFormat = defaultFormat.Trim();
        }

        if (bool.TryParse(Environment.GetEnvironmentVariable("METROZIP_BOMB_GUARD_ENABLED"), out bool guardEnabled))
        {
            settings.ZipBomb.Enabled = guardEnabled;
        }

        if (long.TryParse(Environment.GetEnvironmentVariable("METROZIP_BOMB_MAX_SIZE_MB"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long maxSizeMb) && maxSizeMb > 0)
        {
            settings.ZipBomb.MaxUncompressedSizeMb = maxSizeMb;
        }

        if (double.TryParse(Environment.GetEnvironmentVariable("METROZIP_BOMB_MAX_RATIO"), NumberStyles.Float, CultureInfo.InvariantCulture, out double maxRatio) && maxRatio > 1)
        {
            settings.ZipBomb.MaxCompressionRatio = maxRatio;
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("METROZIP_BOMB_MAX_ENTRIES"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxEntries) && maxEntries > 0)
        {
            settings.ZipBomb.MaxEntryCount = maxEntries;
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("METROZIP_BOMB_MAX_NESTED"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxNested) && maxNested >= 0)
        {
            settings.ZipBomb.MaxNestedArchives = maxNested;
        }
    }

    private static void LoadDotEnvIfPresent()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, ".env"),
            Path.Combine(Environment.CurrentDirectory, ".env")
        ];

        foreach (string path in candidates)
        {
            try
            {
                if (!File.Exists(path)) continue;
                foreach (string rawLine in File.ReadAllLines(path))
                {
                    string line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;

                    string key = line[..eq].Trim();
                    string val = line[(eq + 1)..].Trim().Trim('"');
                    if (!string.IsNullOrEmpty(key) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                    {
                        Environment.SetEnvironmentVariable(key, val);
                    }
                }
            }
            catch
            {
                // Ignore inaccessible .env files
            }
        }
    }
}
