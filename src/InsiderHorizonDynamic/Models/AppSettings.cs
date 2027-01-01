using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using InsiderHorizonDynamic.Engine;

namespace InsiderHorizonDynamic.Models;

public sealed class AppSettings
{
    public ScheduleMode ScheduleMode { get; set; } = ScheduleMode.AutoSolar;
    public SolarPhaseId ManualPhase { get; set; } = SolarPhaseId.DeepNight;

    // Default location (Eastern US fallback until auto-detected or edited)
    public double Latitude { get; set; } = 40.7128;
    public double Longitude { get; set; } = -74.0060;
    public string LocationLabel { get; set; } = "Auto / Eastern US";
    public bool LocationInitialized { get; set; }

    // Fixed schedule hours (local time)
    public double FixedSunriseHour { get; set; } = 7.0;
    public double FixedSunsetHour { get; set; } = 19.0;

    // Color grading controls
    public GradingPreset GradingPreset { get; set; } = GradingPreset.VividOled;
    public double Vibrance { get; set; } = 1.0;        // 0.5 .. 1.6
    public double OledDepth { get; set; } = 1.0;       // 0.5 .. 1.6
    public double HorizonGlow { get; set; } = 1.0;     // 0.4 .. 1.6
    public bool SmoothInterpolation { get; set; } = true;
    public int UpdateIntervalMinutes { get; set; } = 5;
    public bool UseNativeDisplayResolution { get; set; } = true;

    // Apple-style Twilight / Dusk smooth crossfade engine
    public bool TwilightCrossfadeEnabled { get; set; } = true;
    public int TwilightCrossfadeSeconds { get; set; } = 20;     // 10 .. 60s cadence during dawn & dusk
    public bool AnimatedPhaseTransitions { get; set; } = true;  // smooth multi-step fade on manual jump / wake

    // Windows 11 sync options
    public bool LockDarkMode { get; set; }
    public bool SyncAppsTheme { get; set; } = true;
    public bool SyncSystemTheme { get; set; } = true;
    public bool SyncAccentColor { get; set; } = true;
    public AccentStyle AccentStyle { get; set; } = AccentStyle.AutoAdaptive;
    public bool ApplyAccentToTaskbarAndTitlebars { get; set; } = true;
    public bool KeepAccentedTaskbarInDaylight { get; set; } = true;
    public bool WindowsToastsEnabled { get; set; } = true;

    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InsiderHorizonDynamic");

    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string CacheDir => Path.Combine(DataDir, "cache");
    public static string ActiveWallpaperPath => Path.Combine(DataDir, "active_horizon.png");
    public static string BackupPath => Path.Combine(DataDir, "original_windows_theme_backup.json");
    public static string JournalPath => Path.Combine(DataDir, "registry_change_journal.json");

    public static AppSettings Load() => LoadFrom(SettingsPath);

    public static AppSettings LoadFrom(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                return JsonSerializer.Deserialize(json, AppJsonContext.Default.AppSettings) ?? new AppSettings();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Warn($"Failed to read settings from '{path}'; falling back to defaults.", ex);
        }
        return new AppSettings();
    }

    public void Save() => SaveTo(SettingsPath);

    public void SaveTo(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string json = JsonSerializer.Serialize(this, AppJsonContext.Default.AppSettings);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    public string GetGradingSignature() =>
        $"{GradingPreset}_v{(int)Math.Round(Vibrance * 100)}_d{(int)Math.Round(OledDepth * 100)}_g{(int)Math.Round(HorizonGlow * 100)}";
}

public sealed class OriginalWindowsThemeBackup
{
    public string? WallpaperPath { get; set; }
    public int? AppsUseLightTheme { get; set; }
    public int? SystemUsesLightTheme { get; set; }
    public int? PersonalizeColorPrevalence { get; set; }
    public uint? DwmAccentColor { get; set; }
    public uint? DwmColorizationColor { get; set; }
    public uint? DwmColorizationAfterglow { get; set; }
    public int? DwmColorPrevalence { get; set; }
    public uint? AccentColorMenu { get; set; }
    public uint? StartColorMenu { get; set; }
    public string? AccentPaletteBase64 { get; set; }
    public string? Hilight { get; set; }
    public string? HotTrackingColor { get; set; }
    public int? AutoColorization { get; set; }
    public string? WallpaperStyle { get; set; }
    public string? TileWallpaper { get; set; }
}

public enum RegistryEntryKind
{
    DWord,
    Text,
    Binary
}

public sealed class RegistryJournalEntry
{
    public string SubKey { get; set; } = "";
    public string ValueName { get; set; } = "";
    public RegistryEntryKind Kind { get; set; }
    public bool ExistedBefore { get; set; }
    public string? PreviousValue { get; set; }
    public string? LastWrittenValue { get; set; }
    public bool OwnedByApp { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed class RegistryChangeJournal
{
    public int SchemaVersion { get; set; } = 1;
    public string? OriginalWallpaperPath { get; set; }
    public string? LastWrittenWallpaperPath { get; set; }
    public bool WallpaperOwnedByApp { get; set; }
    public Dictionary<string, RegistryJournalEntry> Entries { get; init; } = [];

    public string ToJson() =>
        JsonSerializer.Serialize(this, AppJsonContext.Default.RegistryChangeJournal);

    public static RegistryChangeJournal? FromJson(string json) =>
        JsonSerializer.Deserialize(json, AppJsonContext.Default.RegistryChangeJournal);
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(OriginalWindowsThemeBackup))]
[JsonSerializable(typeof(RegistryChangeJournal))]
[JsonSerializable(typeof(RegistryJournalEntry))]
[JsonSerializable(typeof(Dictionary<string, RegistryJournalEntry>))]
internal sealed partial class AppJsonContext : JsonSerializerContext
{
}
