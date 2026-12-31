using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InsiderHorizonDynamic.Models;

public sealed class AppSettings
{
    public ScheduleMode ScheduleMode { get; set; } = ScheduleMode.AutoSolar;
    public SolarPhaseId ManualPhase { get; set; } = SolarPhaseId.DeepNight;

    // Default location (Eastern US fallback until auto-detected or edited)
    public double Latitude { get; set; } = 40.7128;
    public double Longitude { get; set; } = -74.0060;
    public string LocationLabel { get; set; } = "Auto / Eastern US";
    public bool LocationInitialized { get; set; } = false;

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

    // Apple-style Twilight / Dusk smooth crossfade engine
    public bool TwilightCrossfadeEnabled { get; set; } = true;
    public int TwilightCrossfadeSeconds { get; set; } = 20;     // 10 .. 60s cadence during dawn & dusk
    public bool AnimatedPhaseTransitions { get; set; } = true;  // smooth multi-step fade on manual jump / wake

    // Windows 11 sync options
    public bool LockDarkMode { get; set; } = false;
    public bool SyncAppsTheme { get; set; } = true;
    public bool SyncSystemTheme { get; set; } = true;
    public bool SyncAccentColor { get; set; } = true;
    public AccentStyle AccentStyle { get; set; } = AccentStyle.AutoAdaptive;
    public bool ApplyAccentToTaskbarAndTitlebars { get; set; } = true;
    public bool KeepAccentedTaskbarInDaylight { get; set; } = true;

    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InsiderHorizonDynamic");

    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string CacheDir => Path.Combine(DataDir, "cache");
    public static string ActiveWallpaperPath => Path.Combine(DataDir, "active_horizon.png");
    public static string BackupPath => Path.Combine(DataDir, "original_windows_theme_backup.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOpts) ?? new AppSettings();
            }
        }
        catch
        {
            // Fall back to defaults on corrupt file
        }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, JsonOpts));
    }

    public string GetGradingSignature() =>
        $"{GradingPreset}_v{(int)Math.Round(Vibrance * 100)}_d{(int)Math.Round(OledDepth * 100)}_g{(int)Math.Round(HorizonGlow * 100)}";
}
