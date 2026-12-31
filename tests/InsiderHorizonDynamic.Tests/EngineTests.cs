using System.Drawing;
using System.Text.RegularExpressions;
using InsiderHorizonDynamic.Engine;
using InsiderHorizonDynamic.Models;
using Xunit;

namespace InsiderHorizonDynamic.Tests;

public class EngineTests
{
    [Fact]
    public void SolarPosition_SummerMiddayAboveHorizon_MidnightBelow()
    {
        // Chicago summer solstice (approx)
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

        var morning = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.FromHours(-6));
        var night = new DateTimeOffset(2026, 12, 21, 22, 0, 0, TimeSpan.FromHours(-6));

        var snapDay = SolarCalculator.Evaluate(morning, settings);
        var snapNight = SolarCalculator.Evaluate(night, settings);

        Assert.InRange(snapDay.BlendFactor, 0f, 1f);
        Assert.InRange(snapDay.NormalizedDayCycle, 0.0, 1.0);
        Assert.InRange(snapNight.BlendFactor, 0f, 1f);
        Assert.Equal(SolarPhaseId.Daylight, snapDay.PrimaryPhase);
        Assert.Equal(SolarPhaseId.DeepNight, snapNight.PrimaryPhase);
        Assert.True(snapDay.RecommendedLightMode);
        Assert.False(snapNight.RecommendedLightMode);
    }

    [Fact]
    public void AccentExtractor_BrightBlueSky_ReturnsValidBlueishHex()
    {
        using var bmp = new Bitmap(160, 90, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(20, 120, 220));
        }

        string hex = AccentColorExtractor.ExtractAdaptiveAccentHex(bmp);
        Assert.Matches(new Regex("^#[0-9A-F]{6}$"), hex);

        var c = ColorTranslator.FromHtml(hex);
        Assert.True(c.B > c.R, $"Expected blue-dominant accent from blue sky, got {hex}");
    }

    [Fact]
    public void AccentExtractor_DarkSkyEmeraldRibbon_FavorsEmerald()
    {
        using var bmp = new Bitmap(160, 90, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(8, 12, 26));
            g.FillRectangle(new SolidBrush(Color.FromArgb(10, 180, 100)), 0, 40, 160, 50);
        }

        string hex = AccentColorExtractor.ExtractAdaptiveAccentHex(bmp);
        Assert.Matches(new Regex("^#[0-9A-F]{6}$"), hex);

        var c = ColorTranslator.FromHtml(hex);
        Assert.True(c.G > c.R, $"Expected emerald-leaning accent from dark sky + green ribbon, got {hex}");
    }
}
