namespace InsiderHorizonDynamic.Models;

public enum SolarPhaseId
{
    DeepNight = 0,
    PreDawn = 1,
    Dawn = 2,
    Sunrise = 3,
    Morning = 4,
    Daylight = 5,
    GoldenHour = 6,
    Sunset = 7,
    Twilight = 8,
    BlueHour = 9
}

public enum GradingPreset
{
    VividOled = 0,
    BalancedNatural = 1,
    ElectricAurora = 2
}

public enum ScheduleMode
{
    AutoSolar = 0,
    FixedSchedule = 1,
    ManualPhase = 2
}

public enum AccentStyle
{
    AutoAdaptive = 0,
    WindowsNativeAuto = 1,
    SkyAndHorizon = 2,
    InsiderEmerald = 3
}

public readonly record struct RgbF(float R, float G, float B)
{
    public static RgbF FromHex(string hex)
    {
        var s = hex.TrimStart('#');
        byte r = Convert.ToByte(s[..2], 16);
        byte g = Convert.ToByte(s[2..4], 16);
        byte b = Convert.ToByte(s[4..6], 16);
        return new RgbF(r / 255f, g / 255f, b / 255f);
    }

    public static RgbF Lerp(RgbF a, RgbF b, float t) =>
        new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);

    public static RgbF operator +(RgbF a, RgbF b) => new(a.R + b.R, a.G + b.G, a.B + b.B);
    public static RgbF operator *(RgbF a, float k) => new(a.R * k, a.G * k, a.B * k);
    public static RgbF operator *(RgbF a, RgbF b) => new(a.R * b.R, a.G * b.G, a.B * b.B);

    public (byte R, byte G, byte B) ToBytes() => (
        (byte)Math.Clamp((int)MathF.Round(R * 255f), 0, 255),
        (byte)Math.Clamp((int)MathF.Round(G * 255f), 0, 255),
        (byte)Math.Clamp((int)MathF.Round(B * 255f), 0, 255)
    );

    public string ToHex()
    {
        var (r, g, b) = ToBytes();
        return $"#{r:X2}{g:X2}{b:X2}";
    }
}

public sealed record SolarPhaseRecipe
{
    public required SolarPhaseId Id { get; init; }
    public required string Key { get; init; }
    public required string DisplayName { get; init; }
    public required string ShortLabel { get; init; }
    public required bool IsLightMode { get; init; }

    // Sky vertical dome gradient (Zenith -> Mid -> Horizon)
    public required RgbF SkyZenith { get; init; }
    public required RgbF SkyMid { get; init; }
    public required RgbF SkyHorizon { get; init; }
    public required float MidStop { get; init; }

    // Directional solar / horizon glow lobe
    public required RgbF SunGlowColor { get; init; }
    public required float SunGlowStrength { get; init; }
    public required float SunU { get; init; }
    public required float SunSpreadU { get; init; }
    public required float SunSpreadV { get; init; }

    // Real cloud relighting (extracted from Day R channel)
    public required RgbF CloudLitColor { get; init; }
    public required RgbF CloudShadowColor { get; init; }
    public required float CloudOpacity { get; init; }
    public required float CloudWarmth { get; init; }

    // Real starfield (extracted from Night sky)
    public required float StarStrength { get; init; }

    // Optional subtle aurora band in dark phases (used mainly in ElectricAurora preset, subtle in DeepNight)
    public required RgbF AuroraColor { get; init; }
    public required float AuroraStrength { get; init; }

    // Ribbon blending & physically inspired relighting
    public required float RibbonDayMix { get; init; }
    public required float RibbonExposure { get; init; }
    public required float RibbonShadowCrush { get; init; }
    public required float RibbonVibrance { get; init; }
    public required float ValleyCyanBoost { get; init; }
    public required RgbF RibbonShadowTint { get; init; }
    public required float RibbonShadowTintStrength { get; init; }
    public required RgbF RibbonSunTint { get; init; }
    public required float RibbonSunTintStrength { get; init; }
    public required RgbF RibbonRimColor { get; init; }
    public required float RibbonRimStrength { get; init; }

    // Windows 11 curated accents
    public required string SkyAccentHex { get; init; }
    public required string EmeraldAccentHex { get; init; }
}

public static class SolarPhaseCatalog
{
    public static readonly IReadOnlyList<SolarPhaseRecipe> All = new[]
    {
        new SolarPhaseRecipe
        {
            Id = SolarPhaseId.DeepNight,
            Key = "01_deep_night",
            DisplayName = "Deep Night",
            ShortLabel = "Night",
            IsLightMode = false,
            SkyZenith = RgbF.FromHex("#010309"),
            SkyMid = RgbF.FromHex("#030E29"),
            SkyHorizon = RgbF.FromHex("#08295C"),
            MidStop = 0.48f,
            SunGlowColor = RgbF.FromHex("#0D4878"),
            SunGlowStrength = 0.28f,
            SunU = 0.56f,
            SunSpreadU = 0.42f,
            SunSpreadV = 0.34f,
            CloudLitColor = RgbF.FromHex("#2E5B96"),
            CloudShadowColor = RgbF.FromHex("#071633"),
            CloudOpacity = 0.32f,
            CloudWarmth = 0.0f,
            StarStrength = 1.95f,
            AuroraColor = RgbF.FromHex("#00D8A4"),
            AuroraStrength = 0.05f,
            RibbonDayMix = 0.00f,
            RibbonExposure = 1.03f,
            RibbonShadowCrush = 0.28f,
            RibbonVibrance = 0.28f,
            ValleyCyanBoost = 0.30f,
            RibbonShadowTint = RgbF.FromHex("#011320"),
            RibbonShadowTintStrength = 0.24f,
            RibbonSunTint = RgbF.FromHex("#00E6B4"),
            RibbonSunTintStrength = 0.10f,
            RibbonRimColor = RgbF.FromHex("#18E0CC"),
            RibbonRimStrength = 0.24f,
            SkyAccentHex = "#008B74",
            EmeraldAccentHex = "#00995C"
        },
        new SolarPhaseRecipe
        {
            Id = SolarPhaseId.PreDawn,
            Key = "02_predawn",
            DisplayName = "Pre-Dawn",
            ShortLabel = "Pre-Dawn",
            IsLightMode = false,
            SkyZenith = RgbF.FromHex("#04091E"),
            SkyMid = RgbF.FromHex("#132058"),
            SkyHorizon = RgbF.FromHex("#3A4890"),
            MidStop = 0.46f,
            SunGlowColor = RgbF.FromHex("#7B5298"),
            SunGlowStrength = 0.46f,
            SunU = 0.68f,
            SunSpreadU = 0.38f,
            SunSpreadV = 0.38f,
            CloudLitColor = RgbF.FromHex("#7C88C4"),
            CloudShadowColor = RgbF.FromHex("#1A2658"),
            CloudOpacity = 0.40f,
            CloudWarmth = 0.28f,
            StarStrength = 0.85f,
            AuroraColor = RgbF.FromHex("#24B8C8"),
            AuroraStrength = 0.03f,
            RibbonDayMix = 0.09f,
            RibbonExposure = 1.03f,
            RibbonShadowCrush = 0.22f,
            RibbonVibrance = 0.24f,
            ValleyCyanBoost = 0.22f,
            RibbonShadowTint = RgbF.FromHex("#091A38"),
            RibbonShadowTintStrength = 0.25f,
            RibbonSunTint = RgbF.FromHex("#58B4D8"),
            RibbonSunTintStrength = 0.16f,
            RibbonRimColor = RgbF.FromHex("#88A4E6"),
            RibbonRimStrength = 0.28f,
            SkyAccentHex = "#2969B0",
            EmeraldAccentHex = "#00917B"
        },
        new SolarPhaseRecipe
        {
            Id = SolarPhaseId.Dawn,
            Key = "03_dawn",
            DisplayName = "Dawn",
            ShortLabel = "Dawn",
            IsLightMode = false,
            SkyZenith = RgbF.FromHex("#121D54"),
            SkyMid = RgbF.FromHex("#583E80"),
            SkyHorizon = RgbF.FromHex("#E47E7A"),
            MidStop = 0.42f,
            SunGlowColor = RgbF.FromHex("#FFA676"),
            SunGlowStrength = 0.66f,
            SunU = 0.68f,
            SunSpreadU = 0.36f,
            SunSpreadV = 0.42f,
            CloudLitColor = RgbF.FromHex("#FFBA94"),
            CloudShadowColor = RgbF.FromHex("#5E457E"),
            CloudOpacity = 0.68f,
            CloudWarmth = 0.78f,
            StarStrength = 0.22f,
            AuroraColor = RgbF.FromHex("#000000"),
            AuroraStrength = 0.0f,
            RibbonDayMix = 0.25f,
            RibbonExposure = 1.03f,
            RibbonShadowCrush = 0.19f,
            RibbonVibrance = 0.22f,
            ValleyCyanBoost = 0.06f,
            RibbonShadowTint = RgbF.FromHex("#10203C"),
            RibbonShadowTintStrength = 0.22f,
            RibbonSunTint = RgbF.FromHex("#F4B284"),
            RibbonSunTintStrength = 0.30f,
            RibbonRimColor = RgbF.FromHex("#FFBA9A"),
            RibbonRimStrength = 0.38f,
            SkyAccentHex = "#B0526C",
            EmeraldAccentHex = "#099974"
        },
        new SolarPhaseRecipe
        {
            Id = SolarPhaseId.Sunrise,
            Key = "04_sunrise",
            DisplayName = "Sunrise",
            ShortLabel = "Sunrise",
            IsLightMode = true,
            SkyZenith = RgbF.FromHex("#1A3F8E"),
            SkyMid = RgbF.FromHex("#7A7AB8"),
            SkyHorizon = RgbF.FromHex("#F99E6C"),
            MidStop = 0.44f,
            SunGlowColor = RgbF.FromHex("#FFD28E"),
            SunGlowStrength = 0.80f,
            SunU = 0.72f,
            SunSpreadU = 0.38f,
            SunSpreadV = 0.44f,
            CloudLitColor = RgbF.FromHex("#FFD6A4"),
            CloudShadowColor = RgbF.FromHex("#8874A4"),
            CloudOpacity = 0.84f,
            CloudWarmth = 0.86f,
            StarStrength = 0.0f,
            AuroraColor = RgbF.FromHex("#000000"),
            AuroraStrength = 0.0f,
            RibbonDayMix = 0.56f,
            RibbonExposure = 1.04f,
            RibbonShadowCrush = 0.16f,
            RibbonVibrance = 0.24f,
            ValleyCyanBoost = 0.04f,
            RibbonShadowTint = RgbF.FromHex("#0B2D3A"),
            RibbonShadowTintStrength = 0.18f,
            RibbonSunTint = RgbF.FromHex("#FFD07A"),
            RibbonSunTintStrength = 0.36f,
            RibbonRimColor = RgbF.FromHex("#FFD292"),
            RibbonRimStrength = 0.38f,
            SkyAccentHex = "#C86B26",
            EmeraldAccentHex = "#0A965E"
        },
        new SolarPhaseRecipe
        {
            Id = SolarPhaseId.Morning,
            Key = "05_morning",
            DisplayName = "Morning",
            ShortLabel = "Morning",
            IsLightMode = true,
            SkyZenith = RgbF.FromHex("#0A6AC8"),
            SkyMid = RgbF.FromHex("#36A4EA"),
            SkyHorizon = RgbF.FromHex("#B0E8FA"),
            MidStop = 0.46f,
            SunGlowColor = RgbF.FromHex("#FFF7E4"),
            SunGlowStrength = 0.46f,
            SunU = 0.74f,
            SunSpreadU = 0.44f,
            SunSpreadV = 0.48f,
            CloudLitColor = RgbF.FromHex("#FFFDF6"),
            CloudShadowColor = RgbF.FromHex("#92CBEB"),
            CloudOpacity = 0.90f,
            CloudWarmth = 0.22f,
            StarStrength = 0.0f,
            AuroraColor = RgbF.FromHex("#000000"),
            AuroraStrength = 0.0f,
            RibbonDayMix = 0.92f,
            RibbonExposure = 1.06f,
            RibbonShadowCrush = 0.10f,
            RibbonVibrance = 0.22f,
            ValleyCyanBoost = 0.22f,
            RibbonShadowTint = RgbF.FromHex("#06423A"),
            RibbonShadowTintStrength = 0.10f,
            RibbonSunTint = RgbF.FromHex("#D6FFE4"),
            RibbonSunTintStrength = 0.18f,
            RibbonRimColor = RgbF.FromHex("#B6F8F2"),
            RibbonRimStrength = 0.22f,
            SkyAccentHex = "#0088BA",
            EmeraldAccentHex = "#009A6A"
        },
        new SolarPhaseRecipe
        {
            Id = SolarPhaseId.Daylight,
            Key = "06_daylight",
            DisplayName = "Daylight",
            ShortLabel = "Day",
            IsLightMode = true,
            SkyZenith = RgbF.FromHex("#0044A6"),
            SkyMid = RgbF.FromHex("#0076D2"),
            SkyHorizon = RgbF.FromHex("#48B6EA"),
            MidStop = 0.48f,
            SunGlowColor = RgbF.FromHex("#AEE6FF"),
            SunGlowStrength = 0.26f,
            SunU = 0.56f,
            SunSpreadU = 0.50f,
            SunSpreadV = 0.48f,
            CloudLitColor = RgbF.FromHex("#FFFFFF"),
            CloudShadowColor = RgbF.FromHex("#7EBCE6"),
            CloudOpacity = 0.96f,
            CloudWarmth = 0.02f,
            StarStrength = 0.0f,
            AuroraColor = RgbF.FromHex("#000000"),
            AuroraStrength = 0.0f,
            RibbonDayMix = 1.00f,
            RibbonExposure = 1.02f,
            RibbonShadowCrush = 0.20f,
            RibbonVibrance = 0.28f,
            ValleyCyanBoost = 0.28f,
            RibbonShadowTint = RgbF.FromHex("#00342A"),
            RibbonShadowTintStrength = 0.16f,
            RibbonSunTint = RgbF.FromHex("#8CFFE0"),
            RibbonSunTintStrength = 0.14f,
            RibbonRimColor = RgbF.FromHex("#7EF2E8"),
            RibbonRimStrength = 0.20f,
            SkyAccentHex = "#0074D4",
            EmeraldAccentHex = "#008B58"
        },
        new SolarPhaseRecipe
        {
            Id = SolarPhaseId.GoldenHour,
            Key = "07_golden_hour",
            DisplayName = "Golden Hour",
            ShortLabel = "Golden",
            IsLightMode = true,
            SkyZenith = RgbF.FromHex("#0A3F8C"),
            SkyMid = RgbF.FromHex("#3A6EA6"),
            SkyHorizon = RgbF.FromHex("#F29C38"),
            MidStop = 0.42f,
            SunGlowColor = RgbF.FromHex("#FFB848"),
            SunGlowStrength = 0.78f,
            SunU = 0.36f,
            SunSpreadU = 0.40f,
            SunSpreadV = 0.42f,
            CloudLitColor = RgbF.FromHex("#FFCC6C"),
            CloudShadowColor = RgbF.FromHex("#726A8E"),
            CloudOpacity = 0.88f,
            CloudWarmth = 0.90f,
            StarStrength = 0.0f,
            AuroraColor = RgbF.FromHex("#000000"),
            AuroraStrength = 0.0f,
            RibbonDayMix = 0.74f,
            RibbonExposure = 1.02f,
            RibbonShadowCrush = 0.20f,
            RibbonVibrance = 0.26f,
            ValleyCyanBoost = 0.02f,
            RibbonShadowTint = RgbF.FromHex("#062A2E"),
            RibbonShadowTintStrength = 0.20f,
            RibbonSunTint = RgbF.FromHex("#FFC448"),
            RibbonSunTintStrength = 0.40f,
            RibbonRimColor = RgbF.FromHex("#FFC464"),
            RibbonRimStrength = 0.38f,
            SkyAccentHex = "#C27220",
            EmeraldAccentHex = "#108A4E"
        },
        new SolarPhaseRecipe
        {
            Id = SolarPhaseId.Sunset,
            Key = "08_sunset",
            DisplayName = "Sunset",
            ShortLabel = "Sunset",
            IsLightMode = false,
            SkyZenith = RgbF.FromHex("#0D184A"),
            SkyMid = RgbF.FromHex("#6E2A74"),
            SkyHorizon = RgbF.FromHex("#EE5E34"),
            MidStop = 0.42f,
            SunGlowColor = RgbF.FromHex("#FF8F3E"),
            SunGlowStrength = 0.84f,
            SunU = 0.42f,
            SunSpreadU = 0.36f,
            SunSpreadV = 0.42f,
            CloudLitColor = RgbF.FromHex("#FF9654"),
            CloudShadowColor = RgbF.FromHex("#4E245C"),
            CloudOpacity = 0.84f,
            CloudWarmth = 0.96f,
            StarStrength = 0.06f,
            AuroraColor = RgbF.FromHex("#000000"),
            AuroraStrength = 0.0f,
            RibbonDayMix = 0.34f,
            RibbonExposure = 1.01f,
            RibbonShadowCrush = 0.24f,
            RibbonVibrance = 0.26f,
            ValleyCyanBoost = 0.00f,
            RibbonShadowTint = RgbF.FromHex("#0E1832"),
            RibbonShadowTintStrength = 0.28f,
            RibbonSunTint = RgbF.FromHex("#FF9A48"),
            RibbonSunTintStrength = 0.44f,
            RibbonRimColor = RgbF.FromHex("#FF8C5A"),
            RibbonRimStrength = 0.46f,
            SkyAccentHex = "#C44736",
            EmeraldAccentHex = "#008D68"
        },
        new SolarPhaseRecipe
        {
            Id = SolarPhaseId.Twilight,
            Key = "09_twilight",
            DisplayName = "Twilight",
            ShortLabel = "Twilight",
            IsLightMode = false,
            SkyZenith = RgbF.FromHex("#050A24"),
            SkyMid = RgbF.FromHex("#241B5E"),
            SkyHorizon = RgbF.FromHex("#942C6A"),
            MidStop = 0.45f,
            SunGlowColor = RgbF.FromHex("#D6467C"),
            SunGlowStrength = 0.58f,
            SunU = 0.44f,
            SunSpreadU = 0.36f,
            SunSpreadV = 0.36f,
            CloudLitColor = RgbF.FromHex("#C65288"),
            CloudShadowColor = RgbF.FromHex("#1C184A"),
            CloudOpacity = 0.54f,
            CloudWarmth = 0.65f,
            StarStrength = 0.52f,
            AuroraColor = RgbF.FromHex("#5440D8"),
            AuroraStrength = 0.05f,
            RibbonDayMix = 0.13f,
            RibbonExposure = 1.02f,
            RibbonShadowCrush = 0.25f,
            RibbonVibrance = 0.26f,
            ValleyCyanBoost = 0.12f,
            RibbonShadowTint = RgbF.FromHex("#0A1332"),
            RibbonShadowTintStrength = 0.28f,
            RibbonSunTint = RgbF.FromHex("#C864A8"),
            RibbonSunTintStrength = 0.22f,
            RibbonRimColor = RgbF.FromHex("#D462A8"),
            RibbonRimStrength = 0.38f,
            SkyAccentHex = "#763DB0",
            EmeraldAccentHex = "#008A78"
        },
        new SolarPhaseRecipe
        {
            Id = SolarPhaseId.BlueHour,
            Key = "10_blue_hour",
            DisplayName = "Blue Hour",
            ShortLabel = "Blue Hr",
            IsLightMode = false,
            SkyZenith = RgbF.FromHex("#020616"),
            SkyMid = RgbF.FromHex("#081C50"),
            SkyHorizon = RgbF.FromHex("#184A8E"),
            MidStop = 0.47f,
            SunGlowColor = RgbF.FromHex("#2862B2"),
            SunGlowStrength = 0.40f,
            SunU = 0.48f,
            SunSpreadU = 0.42f,
            SunSpreadV = 0.36f,
            CloudLitColor = RgbF.FromHex("#4C80C2"),
            CloudShadowColor = RgbF.FromHex("#0A1A42"),
            CloudOpacity = 0.36f,
            CloudWarmth = 0.05f,
            StarStrength = 1.25f,
            AuroraColor = RgbF.FromHex("#00D4A8"),
            AuroraStrength = 0.06f,
            RibbonDayMix = 0.04f,
            RibbonExposure = 1.02f,
            RibbonShadowCrush = 0.26f,
            RibbonVibrance = 0.26f,
            ValleyCyanBoost = 0.28f,
            RibbonShadowTint = RgbF.FromHex("#03152A"),
            RibbonShadowTintStrength = 0.25f,
            RibbonSunTint = RgbF.FromHex("#1EE2B0"),
            RibbonSunTintStrength = 0.12f,
            RibbonRimColor = RgbF.FromHex("#3CBEE0"),
            RibbonRimStrength = 0.26f,
            SkyAccentHex = "#1B6BB0",
            EmeraldAccentHex = "#00916A"
        }
    };

    public static SolarPhaseRecipe Get(SolarPhaseId id) => All[(int)id];

    public static SolarPhaseRecipe Interpolate(SolarPhaseRecipe a, SolarPhaseRecipe b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float Lerp(float x, float y) => x + (y - x) * t;
        var skyHex = RgbF.Lerp(RgbF.FromHex(a.SkyAccentHex), RgbF.FromHex(b.SkyAccentHex), t).ToHex();
        var emHex = RgbF.Lerp(RgbF.FromHex(a.EmeraldAccentHex), RgbF.FromHex(b.EmeraldAccentHex), t).ToHex();

        return new SolarPhaseRecipe
        {
            Id = t < 0.5f ? a.Id : b.Id,
            Key = t < 0.5f ? a.Key : b.Key,
            DisplayName = t < 0.5f ? a.DisplayName : b.DisplayName,
            ShortLabel = t < 0.5f ? a.ShortLabel : b.ShortLabel,
            IsLightMode = t < 0.5f ? a.IsLightMode : b.IsLightMode,
            SkyZenith = RgbF.Lerp(a.SkyZenith, b.SkyZenith, t),
            SkyMid = RgbF.Lerp(a.SkyMid, b.SkyMid, t),
            SkyHorizon = RgbF.Lerp(a.SkyHorizon, b.SkyHorizon, t),
            MidStop = Lerp(a.MidStop, b.MidStop),
            SunGlowColor = RgbF.Lerp(a.SunGlowColor, b.SunGlowColor, t),
            SunGlowStrength = Lerp(a.SunGlowStrength, b.SunGlowStrength),
            SunU = Lerp(a.SunU, b.SunU),
            SunSpreadU = Lerp(a.SunSpreadU, b.SunSpreadU),
            SunSpreadV = Lerp(a.SunSpreadV, b.SunSpreadV),
            CloudLitColor = RgbF.Lerp(a.CloudLitColor, b.CloudLitColor, t),
            CloudShadowColor = RgbF.Lerp(a.CloudShadowColor, b.CloudShadowColor, t),
            CloudOpacity = Lerp(a.CloudOpacity, b.CloudOpacity),
            CloudWarmth = Lerp(a.CloudWarmth, b.CloudWarmth),
            StarStrength = Lerp(a.StarStrength, b.StarStrength),
            AuroraColor = RgbF.Lerp(a.AuroraColor, b.AuroraColor, t),
            AuroraStrength = Lerp(a.AuroraStrength, b.AuroraStrength),
            RibbonDayMix = Lerp(a.RibbonDayMix, b.RibbonDayMix),
            RibbonExposure = Lerp(a.RibbonExposure, b.RibbonExposure),
            RibbonShadowCrush = Lerp(a.RibbonShadowCrush, b.RibbonShadowCrush),
            RibbonVibrance = Lerp(a.RibbonVibrance, b.RibbonVibrance),
            ValleyCyanBoost = Lerp(a.ValleyCyanBoost, b.ValleyCyanBoost),
            RibbonShadowTint = RgbF.Lerp(a.RibbonShadowTint, b.RibbonShadowTint, t),
            RibbonShadowTintStrength = Lerp(a.RibbonShadowTintStrength, b.RibbonShadowTintStrength),
            RibbonSunTint = RgbF.Lerp(a.RibbonSunTint, b.RibbonSunTint, t),
            RibbonSunTintStrength = Lerp(a.RibbonSunTintStrength, b.RibbonSunTintStrength),
            RibbonRimColor = RgbF.Lerp(a.RibbonRimColor, b.RibbonRimColor, t),
            RibbonRimStrength = Lerp(a.RibbonRimStrength, b.RibbonRimStrength),
            SkyAccentHex = skyHex,
            EmeraldAccentHex = emHex
        };
    }
}
