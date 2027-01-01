using System.IO;
using System.Text.RegularExpressions;
using InsiderHorizonDynamic.Engine;
using InsiderHorizonDynamic.Models;
using Xunit;

namespace InsiderHorizonDynamic.Tests;

public partial class EngineTests
{
    [GeneratedRegex("^#[0-9A-F]{6}$")]
    private static partial Regex HexColorRegex();

    [Fact]
    public void SolarPosition_SummerMiddayAboveHorizon_MidnightBelow()
    {
        var noonLocal = new DateTimeOffset(2026, 6, 21, 13, 0, 0, TimeSpan.FromHours(-5));
        var midnightLocal = new DateTimeOffset(2026, 6, 21, 1, 0, 0, TimeSpan.FromHours(-5));

        var (noonElev, noonAz) = SolarCalculator.ComputeSunPosition(noonLocal, 41.88, -87.63);
        var (nightElev, nightAz) = SolarCalculator.ComputeSunPosition(midnightLocal, 41.88, -87.63);

        Assert.True(noonElev > 60.0, $"Expected high midday sun, got {noonElev:F2}");
        Assert.True(nightElev < -15.0, $"Expected midnight sun well below horizon, got {nightElev:F2}");
        Assert.InRange(noonAz, 0.0, 360.0);
        Assert.InRange(nightAz, 0.0, 360.0);
    }

    [Fact]
    public void Evaluate_AutoSolar_ReturnsValidPhaseAndBlendFactor()
    {
        var settings = new AppSettings
        {
            ScheduleMode = ScheduleMode.AutoSolar,
            Latitude = 41.88,
            Longitude = -87.63
        };

        var midday = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.FromHours(-6));
        var night = new DateTimeOffset(2026, 12, 21, 22, 0, 0, TimeSpan.FromHours(-6));

        var snapDay = SolarCalculator.Evaluate(midday, settings);
        var snapNight = SolarCalculator.Evaluate(night, settings);

        Assert.InRange(snapDay.BlendFactor, 0f, 1f);
        Assert.InRange(snapDay.NormalizedDayCycle, 0.0, 1.0);
        Assert.InRange(snapNight.BlendFactor, 0f, 1f);
        Assert.Equal(SolarPhaseId.Daylight, snapDay.PrimaryPhase);
        Assert.Equal(SolarPhaseId.DeepNight, snapNight.PrimaryPhase);
        Assert.True(snapDay.RecommendedLightMode);
        Assert.False(snapNight.RecommendedLightMode);
        Assert.True(HorizonService.IsInTwilightWindow(snapNight with { ElevationDeg = -2.0 }));
        Assert.False(HorizonService.IsInTwilightWindow(snapDay with { ElevationDeg = 42.0 }));
    }

    [Fact]
    public void Interpolate_EndpointsAndClamping_MatchExpectedRecipes()
    {
        var a = SolarPhaseCatalog.Get(SolarPhaseId.DeepNight);
        var b = SolarPhaseCatalog.Get(SolarPhaseId.Daylight);

        var start = SolarPhaseCatalog.Interpolate(a, b, -0.5f);
        var end = SolarPhaseCatalog.Interpolate(a, b, 1.5f);
        var mid = SolarPhaseCatalog.Interpolate(a, b, 0.5f);

        Assert.Equal(a.RibbonDayMix, start.RibbonDayMix, 4);
        Assert.Equal(b.RibbonDayMix, end.RibbonDayMix, 4);
        Assert.Equal((a.RibbonDayMix + b.RibbonDayMix) * 0.5f, mid.RibbonDayMix, 4);
    }

    [Fact]
    public void AccentExtractor_BrightBlueSky_ReturnsValidBlueishHex()
    {
        var frame = CreateSolidFrame(160, 90, new Rgb24(20, 120, 220));
        string hex = AccentColorExtractor.ExtractAdaptiveAccentHex(frame);

        Assert.Matches(HexColorRegex(), hex);
        var c = Rgb24.FromHex(hex);
        Assert.True(c.B > c.R, $"Expected blue-dominant accent from blue sky, got {hex}");
        Assert.Equal(0.0, AccentColorExtractor.ColorDistance(hex, hex), 5);
    }

    [Fact]
    public void AccentExtractor_DarkSkyEmeraldRibbon_FavorsEmerald()
    {
        int w = 160, h = 90;
        byte[] buf = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            Rgb24 px = y < 40 ? new Rgb24(8, 12, 26) : new Rgb24(10, 180, 100);
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 3;
                buf[o] = px.B;
                buf[o + 1] = px.G;
                buf[o + 2] = px.R;
            }
        }

        var frame = new RenderedFrame(w, h, buf);
        string hex = AccentColorExtractor.ExtractAdaptiveAccentHex(frame);

        Assert.Matches(HexColorRegex(), hex);
        var c = Rgb24.FromHex(hex);
        Assert.True(c.G > c.R, $"Expected emerald-leaning accent from dark sky + green ribbon, got {hex}");
    }

    [Fact]
    public void AccentPalette_Produces32BytesWithDecreasingLuminance()
    {
        byte[] pal = WindowsThemeSync.BuildWindows11AccentPalette(new Rgb24(22, 131, 212), out Rgb24 dark1);

        Assert.Equal(32, pal.Length);
        double prevLuma = 256.0;
        for (int i = 0; i < 7; i++)
        {
            byte r = pal[i * 4 + 0];
            byte g = pal[i * 4 + 1];
            byte b = pal[i * 4 + 2];
            byte a = pal[i * 4 + 3];
            Assert.Equal(0xFF, a);
            double luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            Assert.True(luma <= prevLuma, $"Expected monotonically decreasing luminance at slot {i}: {luma:F1} > {prevLuma:F1}");
            prevLuma = luma;
        }

        Assert.Equal(new Rgb24(pal[16], pal[17], pal[18]), dark1);
        Assert.Equal(0x00, pal[31]);
    }

    [Fact]
    public void RenderFrame_SyntheticScene_ProducesDistinctPresetOutputs()
    {
        const int w = 64, h = 36, maxSky = 20, minRibbonY = 12;
        int ribbonRows = h - minRibbonY;
        byte[] day = new byte[w * ribbonRows * 3];
        byte[] night = new byte[w * ribbonRows * 3];
        float[] hy = new float[w];
        byte[] cloud = new byte[w * maxSky];
        byte[] under = new byte[w * maxSky];

        Array.Fill(hy, 14f);
        for (int y = 0; y < maxSky; y++)
        {
            for (int x = 0; x < w; x++)
            {
                cloud[y * w + x] = 52;
                under[y * w + x] = 128;
            }
        }
        for (int ry = 0; ry < ribbonRows; ry++)
        {
            for (int x = 0; x < w; x++)
            {
                int o = (ry * w + x) * 3;
                day[o] = 110; day[o + 1] = 175; day[o + 2] = 30;
                night[o] = 75; night[o + 1] = 120; night[o + 2] = 12;
            }
        }

        var scene = new HorizonSceneData
        {
            Width = w,
            Height = h,
            MaxSkyY = maxSky,
            MinRibbonY = minRibbonY,
            DayRibbonBgr = day,
            NightRibbonBgr = night,
            HorizonY = hy,
            CloudDensity = cloud,
            CloudUnderlit = under,
            Stars = [new StarPixel(10, 4, 200, 225, 255)]
        };

        var recipe = SolarPhaseCatalog.Get(SolarPhaseId.DeepNight);
        var nat = HorizonRenderer.RenderFrame(scene, recipe, new AppSettings { GradingPreset = GradingPreset.BalancedNatural });
        var aurora = HorizonRenderer.RenderFrame(scene, recipe, new AppSettings { GradingPreset = GradingPreset.ElectricAurora });

        Assert.Equal(w, nat.Width);
        Assert.Equal(h, nat.Height);
        Assert.Equal(w * h * 3, nat.Bgr24.Length);
        Assert.False(nat.Bgr24.AsSpan().SequenceEqual(aurora.Bgr24));
    }

    [Fact]
    public void FindDayEvents_CachedRepeat_ReturnsIdenticalValues()
    {
        var day = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.FromHours(-5));
        var first = SolarCalculator.FindDayEvents(day, 39.9524, -75.1636);
        var second = SolarCalculator.FindDayEvents(day, 39.9524, -75.1636);
        Assert.Equal(first, second);
        Assert.NotNull(first.Sunrise);
        Assert.NotNull(first.Sunset);
    }

    [Fact]
    public void ToastXml_EscapesReservedCharsAndBuildsFullPayload()
    {
        Assert.Equal("A &amp; B &lt;C&gt; &quot;D&quot; &apos;E&apos;", WindowsToastService.XmlEscape("A & B <C> \"D\" 'E'"));

        var req = ToastRequest.Info("Dusk Crossfade Complete", "Sunset & Night <active>")
            .WithAttribution("Insider Horizon Dynamic")
            .WithAction("Resume Live", "resume_live")
            .WithAction("Open Control Panel", "open")
            .WithSilent(true);

        string xml = WindowsToastService.BuildToastXml(req, @"C:\Users\Test\toast-icon.png");
        Assert.Contains("template=\"ToastGeneric\"", xml, StringComparison.Ordinal);
        Assert.Contains("src=\"file:///C:/Users/Test/toast-icon.png\"", xml, StringComparison.Ordinal);
        Assert.Contains("<text>Dusk Crossfade Complete</text>", xml, StringComparison.Ordinal);
        Assert.Contains("<text>Sunset &amp; Night &lt;active&gt;</text>", xml, StringComparison.Ordinal);
        Assert.Contains("<text placement=\"attribution\">Insider Horizon Dynamic</text>", xml, StringComparison.Ordinal);
        Assert.Contains("<action content=\"Resume Live\" arguments=\"resume_live\" activationType=\"foreground\"/>", xml, StringComparison.Ordinal);
        Assert.Contains("<action content=\"Open Control Panel\" arguments=\"open\" activationType=\"foreground\"/>", xml, StringComparison.Ordinal);
        Assert.Contains("<audio silent=\"true\"/>", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void AppSettings_RoundTripAndCorruptFallback_WorkCleanly()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"ihd_test_{Guid.NewGuid():N}.json");
        try
        {
            var original = new AppSettings
            {
                ScheduleMode = ScheduleMode.FixedSchedule,
                GradingPreset = GradingPreset.ElectricAurora,
                Latitude = 37.7749,
                Longitude = -122.4194,
                TwilightCrossfadeSeconds = 30,
                LockDarkMode = true
            };
            original.SaveTo(tmp);

            var loaded = AppSettings.LoadFrom(tmp);
            Assert.Equal(ScheduleMode.FixedSchedule, loaded.ScheduleMode);
            Assert.Equal(GradingPreset.ElectricAurora, loaded.GradingPreset);
            Assert.Equal(37.7749, loaded.Latitude, 4);
            Assert.Equal(-122.4194, loaded.Longitude, 4);
            Assert.Equal(30, loaded.TwilightCrossfadeSeconds);
            Assert.True(loaded.LockDarkMode);

            File.WriteAllText(tmp, "{ not valid json");
            var fallback = AppSettings.LoadFrom(tmp);
            Assert.Equal(GradingPreset.VividOled, fallback.GradingPreset);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            if (File.Exists(tmp + ".tmp")) File.Delete(tmp + ".tmp");
        }
    }

    [Fact]
    public void RegistryJournal_RestoresExistingAndDeletesOriginallyMissingValues()
    {
        var backend = new FakeRegistryBackend();
        backend.Seed(@"Software\Microsoft\Windows\DWM", "AccentColor", RegistryEntryKind.DWord, "-16746284");
        backend.Seed(@"Control Panel\Colors", "Hilight", RegistryEntryKind.Text, "0 120 212");
        backend.Seed(@"Control Panel\Colors", "HotTrackingColor", RegistryEntryKind.Text, "0 102 204");

        var journal = new RegistryChangeJournal();
        Assert.True(WindowsThemeSync.WriteTrackedRegistryValue(journal, backend, @"Software\Microsoft\Windows\DWM", "AccentColor", RegistryEntryKind.DWord, "-111111"));
        Assert.True(WindowsThemeSync.WriteTrackedRegistryValue(journal, backend, @"Control Panel\Colors", "Hilight", RegistryEntryKind.Text, "221 97 14"));
        Assert.True(WindowsThemeSync.WriteTrackedRegistryValue(journal, backend, @"Control Panel\Colors", "HotTrackingColor", RegistryEntryKind.Text, "221 97 14"));
        // Originally missing values on a clean Windows profile.
        Assert.True(WindowsThemeSync.WriteTrackedRegistryValue(journal, backend, @"Software\Microsoft\Windows\DWM", "ColorizationAfterglow", RegistryEntryKind.DWord, "-222222"));
        Assert.True(WindowsThemeSync.WriteTrackedRegistryValue(journal, backend, @"Control Panel\Desktop", "AutoColorization", RegistryEntryKind.DWord, "0"));

        int restored = WindowsThemeSync.RestoreJournalValues(journal, backend);
        Assert.Equal(5, restored);
        Assert.Equal("-16746284", backend.ReadCanonicalValue(@"Software\Microsoft\Windows\DWM", "AccentColor", RegistryEntryKind.DWord));
        Assert.Equal("0 120 212", backend.ReadCanonicalValue(@"Control Panel\Colors", "Hilight", RegistryEntryKind.Text));
        Assert.Equal("0 102 204", backend.ReadCanonicalValue(@"Control Panel\Colors", "HotTrackingColor", RegistryEntryKind.Text));
        Assert.Null(backend.ReadCanonicalValue(@"Software\Microsoft\Windows\DWM", "ColorizationAfterglow", RegistryEntryKind.DWord));
        Assert.Null(backend.ReadCanonicalValue(@"Control Panel\Desktop", "AutoColorization", RegistryEntryKind.DWord));
        Assert.Equal(2, backend.DeleteCalls);
    }

    [Fact]
    public void RegistryJournal_SkipsValuesModifiedExternallyAfterAppWrite()
    {
        var backend = new FakeRegistryBackend();
        backend.Seed(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", RegistryEntryKind.DWord, "1");
        backend.Seed(@"Software\Microsoft\Windows\DWM", "ColorPrevalence", RegistryEntryKind.DWord, "0");

        var journal = new RegistryChangeJournal();
        WindowsThemeSync.WriteTrackedRegistryValue(journal, backend, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", RegistryEntryKind.DWord, "0");
        WindowsThemeSync.WriteTrackedRegistryValue(journal, backend, @"Software\Microsoft\Windows\DWM", "ColorPrevalence", RegistryEntryKind.DWord, "1");

        // User or Auto Dark Mode changes AppsUseLightTheme externally.
        backend.Seed(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", RegistryEntryKind.DWord, "1");
        backend.ResetWriteCount();

        int restored = WindowsThemeSync.RestoreJournalValues(journal, backend);
        Assert.Equal(1, restored);
        Assert.Equal("1", backend.ReadCanonicalValue(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", RegistryEntryKind.DWord));
        Assert.Equal("0", backend.ReadCanonicalValue(@"Software\Microsoft\Windows\DWM", "ColorPrevalence", RegistryEntryKind.DWord));
        Assert.Equal(1, backend.WriteCalls);
        Assert.False(journal.Entries[WindowsThemeSync.MakeJournalKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme")].OwnedByApp);
    }

    [Fact]
    public void RegistryJournal_UntouchedKeysAreNeverRestored()
    {
        var backend = new FakeRegistryBackend();
        backend.Seed(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", RegistryEntryKind.DWord, "1");

        var journal = new RegistryChangeJournal();
        backend.ResetWriteCount();

        int restored = WindowsThemeSync.RestoreJournalValues(journal, backend);
        Assert.Equal(0, restored);
        Assert.Equal(0, backend.WriteCalls);
        Assert.Equal(0, backend.DeleteCalls);
        Assert.Equal("1", backend.ReadCanonicalValue(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", RegistryEntryKind.DWord));
    }

    [Fact]
    public void RegistryJournal_JsonRoundTrip_PreservesEntriesAndOwnership()
    {
        var journal = new RegistryChangeJournal
        {
            OriginalWallpaperPath = @"C:\Wallpapers\original.jpg",
            LastWrittenWallpaperPath = @"C:\AppData\active_horizon_a.png",
            WallpaperOwnedByApp = true
        };
        string key = WindowsThemeSync.MakeJournalKey(@"Software\Microsoft\Windows\DWM", "AccentColor");
        journal.Entries[key] = new RegistryJournalEntry
        {
            SubKey = @"Software\Microsoft\Windows\DWM",
            ValueName = "AccentColor",
            Kind = RegistryEntryKind.DWord,
            ExistedBefore = true,
            PreviousValue = "-16746284",
            LastWrittenValue = "-111111",
            OwnedByApp = true,
            UpdatedAtUtc = new DateTimeOffset(2027, 1, 1, 6, 0, 0, TimeSpan.Zero)
        };

        string json = journal.ToJson();
        var loaded = RegistryChangeJournal.FromJson(json);
        Assert.NotNull(loaded);
        Assert.Equal(1, loaded.SchemaVersion);
        Assert.True(loaded.WallpaperOwnedByApp);
        Assert.Equal(journal.OriginalWallpaperPath, loaded.OriginalWallpaperPath);
        Assert.True(loaded.Entries.TryGetValue(key, out var entry));
        Assert.True(entry.ExistedBefore);
        Assert.True(entry.OwnedByApp);
        Assert.Equal("-16746284", entry.PreviousValue);
        Assert.Equal("-111111", entry.LastWrittenValue);
    }

    private sealed class FakeRegistryBackend : IRegistryBackend
    {
        private readonly Dictionary<string, string> _store = new(StringComparer.OrdinalIgnoreCase);

        public int WriteCalls { get; private set; }
        public int DeleteCalls { get; private set; }

        public void Seed(string subKey, string valueName, RegistryEntryKind kind, string value)
        {
            _ = kind;
            _store[WindowsThemeSync.MakeJournalKey(subKey, valueName)] = value;
        }

        public void ResetWriteCount()
        {
            WriteCalls = 0;
            DeleteCalls = 0;
        }

        public string? ReadCanonicalValue(string subKey, string valueName, RegistryEntryKind kind)
        {
            _ = kind;
            return _store.TryGetValue(WindowsThemeSync.MakeJournalKey(subKey, valueName), out var v) ? v : null;
        }

        public void WriteCanonicalValue(string subKey, string valueName, RegistryEntryKind kind, string canonicalValue)
        {
            _ = kind;
            WriteCalls++;
            _store[WindowsThemeSync.MakeJournalKey(subKey, valueName)] = canonicalValue;
        }

        public void DeleteValue(string subKey, string valueName)
        {
            DeleteCalls++;
            _store.Remove(WindowsThemeSync.MakeJournalKey(subKey, valueName));
        }
    }

    private static RenderedFrame CreateSolidFrame(int w, int h, Rgb24 color)
    {
        byte[] buf = new byte[w * h * 3];
        for (int i = 0; i < buf.Length; i += 3)
        {
            buf[i] = color.B;
            buf[i + 1] = color.G;
            buf[i + 2] = color.R;
        }
        return new RenderedFrame(w, h, buf);
    }
}
