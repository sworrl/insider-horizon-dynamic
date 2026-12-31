using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.Engine;

public sealed class HorizonSceneData
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int MaxSkyY { get; init; }
    public required byte[] DayBgr { get; init; }
    public required byte[] NightBgr { get; init; }
    public required float[] HorizonY { get; init; }
    public required float[] CloudDensity { get; init; }
    public required float[] CloudUnderlit { get; init; }
    public required float[] StarRgb { get; init; }
}

/// <summary>
/// Pure WPF/WIC 5K OLED solar grading engine with zero GDI+/System.Drawing dependencies.
/// </summary>
public sealed class HorizonRenderer
{
    private readonly Lock _loadLock = new();
    private HorizonSceneData? _fullScene;
    private HorizonSceneData? _previewScene;

    public static (string DayPath, string NightPath) ResolveSourceImages()
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "assets", "source"),
            Path.Combine(baseDir, "..", "..", "..", "..", "..", "assets", "source"),
            Path.Combine(Environment.CurrentDirectory, "assets", "source"),
            Path.Combine(AppSettings.DataDir, "source")
        ];

        foreach (string dir in candidates)
        {
            string full = Path.GetFullPath(dir);
            string d = Path.Combine(full, "horizon_day_orig.jpg");
            string n = Path.Combine(full, "horizon_night_orig.jpg");
            if (File.Exists(d) && File.Exists(n))
                return (d, n);
        }

        var (okDay, okNight, summary) = StoreThemeInstaller.EnsureInstalledAndExtracted(allowNetworkInstall: true, AppLog.Info);
        if (okDay && okNight && File.Exists(StoreThemeInstaller.CachedDayPath) && File.Exists(StoreThemeInstaller.CachedNightPath))
            return (StoreThemeInstaller.CachedDayPath, StoreThemeInstaller.CachedNightPath);

        StoreThemeInstaller.OpenMicrosoftStoreFallback(!okDay, !okNight);
        throw new FileNotFoundException(
            $"Could not auto-install or locate both official Microsoft Store Insider Horizon themes ({summary}). " +
            $"Microsoft Store pages were opened (Daylight: {StoreThemeInstaller.DaylightStoreId}, Nighttime: {StoreThemeInstaller.NighttimeStoreId}).");
    }

    public HorizonSceneData GetFullScene()
    {
        lock (_loadLock)
        {
            if (_fullScene is not null) return _fullScene;
            var (dayPath, nightPath) = ResolveSourceImages();
            _fullScene = BuildSceneData(dayPath, nightPath, targetWidth: 0);
            return _fullScene;
        }
    }

    public HorizonSceneData GetPreviewScene(int width = 960)
    {
        lock (_loadLock)
        {
            if (_previewScene is not null && _previewScene.Width == width) return _previewScene;
            var (dayPath, nightPath) = ResolveSourceImages();
            _previewScene = BuildSceneData(dayPath, nightPath, targetWidth: width);
            return _previewScene;
        }
    }

    /// <summary>
    /// Drops the cached 5K scene buffers (~235 MB) when idling in the tray outside twilight crossfades.
    /// </summary>
    public void ReleaseFullScene()
    {
        lock (_loadLock)
        {
            _fullScene = null;
        }
    }

    private static HorizonSceneData BuildSceneData(string dayPath, string nightPath, int targetWidth)
    {
        var (dayBgr, w, h) = LoadBgr24ViaWic(dayPath, targetWidth, targetHeight: 0);
        var (nightBgr, _, _) = LoadBgr24ViaWic(nightPath, w, h);

        // 1. Sub-pixel horizon curve detection using the steep sky -> glowing ribbon rim discontinuity in Night.G
        float[] rawHy = new float[w];
        int yMinScan = Math.Max(4, (int)(h * 0.10));
        int yMaxScan = Math.Min(h - 5, (int)(h * 0.56));
        int step = Math.Max(1, (int)Math.Round(2.0 * w / 5000.0));

        Parallel.For(0, w, x =>
        {
            int bestY = -1;
            int bestScore = -999;
            for (int y = yMinScan; y < yMaxScan; y++)
            {
                int i0 = ((y - step) * w + x) * 3;
                int i1 = ((y + step) * w + x) * 3;
                int b0 = nightBgr[i0], g0 = nightBgr[i0 + 1];
                int b1 = nightBgr[i1], g1 = nightBgr[i1 + 1];
                int dg = g1 - g0;
                if (dg > bestScore && g0 < 122 && g1 > 110 && (b0 - g0) > 12 && (b1 - g1) < 40)
                {
                    bestScore = dg;
                    bestY = y;
                }
            }

            if (bestY < 0)
            {
                for (int y = yMinScan; y < yMaxScan; y++)
                {
                    int idx = (y * w + x) * 3;
                    if ((dayBgr[idx + 1] - dayBgr[idx]) + (nightBgr[idx + 1] - nightBgr[idx]) > 4)
                    {
                        bestY = y;
                        break;
                    }
                }
                if (bestY < 0) bestY = (int)(h * 0.35);
            }

            int ya = Math.Max(0, bestY - step - 1);
            int yb = Math.Min(h - 1, bestY + step + 1);
            float gSky = nightBgr[(ya * w + x) * 3 + 1];
            float gRim = nightBgr[(yb * w + x) * 3 + 1];
            float midG = 0.5f * (gSky + gRim);
            float subY = bestY;
            for (int y = Math.Max(1, bestY - step - 1); y < Math.Min(h - 1, bestY + step + 1); y++)
            {
                float ga = nightBgr[(y * w + x) * 3 + 1];
                float gb = nightBgr[((y + 1) * w + x) * 3 + 1];
                if (ga <= midG && gb >= midG && gb > ga + 1e-3f)
                {
                    subY = y + (midG - ga) / (gb - ga);
                    break;
                }
            }
            rawHy[x] = subY;
        });

        float[] smoothHy = new float[w];
        int hRad = Math.Max(2, (int)Math.Round(5.0 * w / 5000.0));
        for (int x = 0; x < w; x++)
        {
            double acc = 0, wSum = 0;
            for (int dx = -hRad; dx <= hRad; dx++)
            {
                int xx = Math.Clamp(x + dx, 0, w - 1);
                double wt = Math.Exp(-(dx * dx) / (2.0 * hRad * hRad * 0.35));
                acc += rawHy[xx] * wt;
                wSum += wt;
            }
            smoothHy[x] = (float)(acc / wSum);
        }

        int maxSkyY = Math.Min(h, (int)Math.Ceiling(smoothHy.Max()) + 16);

        // 2. Cloud Density extraction from DAY sky R channel
        float[] rawCloud = new float[w * maxSkyY];
        Parallel.For(0, maxSkyY, y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                if (y > smoothHy[x] + 4f) continue;
                int idx = (row + x) * 3;
                float r = dayBgr[idx + 2];
                float g = dayBgr[idx + 1];
                float b = dayBgr[idx];
                float cR = Math.Clamp((r - 2.5f) / 182f, 0f, 1f);
                float wisp = Math.Clamp(((g + b) * 0.5f - (132f + (x / (float)w) * 36f)) / 95f, 0f, 1f) * 0.16f;
                rawCloud[row + x] = Math.Clamp(MathF.Pow(cR, 0.84f) + wisp * (1f - cR), 0f, 1f);
            }
        });

        float[] cloudDensity = BoxBlur2D(rawCloud, w, maxSkyY, Math.Max(1, (int)Math.Round(2.0 * w / 5000.0)));

        float[] cloudUnderlit = new float[w * maxSkyY];
        int gradSpan = Math.Max(2, (int)Math.Round(10.0 * w / 5000.0));
        Parallel.For(0, maxSkyY, y =>
        {
            int row = y * w;
            int yUp = Math.Max(0, y - gradSpan);
            int yDn = Math.Min(maxSkyY - 1, y + gradSpan);
            for (int x = 0; x < w; x++)
            {
                float c = cloudDensity[row + x];
                if (c <= 0.001f) continue;
                float cAbove = cloudDensity[yUp * w + x];
                float cBelow = cloudDensity[yDn * w + x];
                float bottomEdge = Math.Clamp((cAbove - cBelow) * 1.9f + 0.45f, 0f, 1f);
                float thinGlow = 1f - 0.55f * c * c;
                cloudUnderlit[row + x] = Math.Clamp(bottomEdge * 0.65f + thinGlow * 0.45f, 0f, 1f);
            }
        });

        // 3. Real Starfield extraction from NIGHT sky via separable local background subtraction
        float[] ngtR = new float[w * maxSkyY];
        float[] ngtG = new float[w * maxSkyY];
        float[] ngtB = new float[w * maxSkyY];
        Parallel.For(0, maxSkyY, y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int sampleY = y > smoothHy[x] - 6f ? Math.Max(0, (int)smoothHy[x] - 8) : y;
                int sIdx = (sampleY * w + x) * 3;
                ngtB[row + x] = nightBgr[sIdx];
                ngtG[row + x] = nightBgr[sIdx + 1];
                ngtR[row + x] = nightBgr[sIdx + 2];
            }
        });

        int starBlurRad = Math.Max(3, (int)Math.Round(7.0 * w / 5000.0));
        float[] bgR = BoxBlur2D(ngtR, w, maxSkyY, starBlurRad);
        float[] bgG = BoxBlur2D(ngtG, w, maxSkyY, starBlurRad);
        float[] bgB = BoxBlur2D(ngtB, w, maxSkyY, starBlurRad);

        float[] starRgb = new float[w * maxSkyY * 3];
        Parallel.For(0, maxSkyY, y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                if (y > smoothHy[x] - 10f) continue;
                int p = row + x;
                float dR = Math.Max(0f, ngtR[p] - bgR[p]);
                float dG = Math.Max(0f, ngtG[p] - bgG[p]);
                float dB = Math.Max(0f, ngtB[p] - bgB[p]);
                float peak = Math.Max(dR, Math.Max(dG, dB));
                if (peak <= 9.5f) continue;
                float gate = Smoothstep(9.5f, 24f, peak);
                float cloudMask = 1f - Math.Clamp(cloudDensity[p] * 1.4f, 0f, 0.85f);
                float scale = (gate * cloudMask) / 255f;
                int o = p * 3;
                starRgb[o] = dR * scale;
                starRgb[o + 1] = dG * scale;
                starRgb[o + 2] = dB * scale;
            }
        });

        return new HorizonSceneData
        {
            Width = w,
            Height = h,
            MaxSkyY = maxSkyY,
            DayBgr = dayBgr,
            NightBgr = nightBgr,
            HorizonY = smoothHy,
            CloudDensity = cloudDensity,
            CloudUnderlit = cloudUnderlit,
            StarRgb = starRgb
        };
    }

    public (RenderedFrame Frame, string AdaptiveAccentHex) RenderFrameWithAccent(SolarPhaseRecipe baseRecipe, AppSettings settings, bool preview)
    {
        var scene = preview ? GetPreviewScene() : GetFullScene();
        var frame = RenderFrame(scene, baseRecipe, settings);
        string adaptiveHex = AccentColorExtractor.ExtractAdaptiveAccentHex(frame, scene.HorizonY);
        return (frame, adaptiveHex);
    }

    public RenderedFrame RenderFrame(SolarPhaseRecipe baseRecipe, AppSettings settings, bool preview)
    {
        var scene = preview ? GetPreviewScene() : GetFullScene();
        return RenderFrame(scene, baseRecipe, settings);
    }

    public static RenderedFrame RenderFrame(HorizonSceneData scene, SolarPhaseRecipe baseRecipe, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(baseRecipe);
        ArgumentNullException.ThrowIfNull(settings);

        var recipe = ApplyPresetModifiers(baseRecipe, settings);

        int w = scene.Width;
        int h = scene.Height;
        int stride = w * 3;
        byte[] output = new byte[stride * h];

        float vibranceScale = (float)Math.Clamp(settings.Vibrance, 0.4, 1.8);
        float oledScale = (float)Math.Clamp(settings.OledDepth, 0.4, 1.8);
        float glowScale = (float)Math.Clamp(settings.HorizonGlow, 0.3, 1.8);

        float invW = 1f / Math.Max(1, w - 1);
        float maxValleyY = Math.Max(1f, scene.MaxSkyY - 16f);
        float rimScale1 = 92f * (h / 2813f);
        float rimScale2 = 16f * (h / 2813f);
        float wrapScale = 3.2f * (h / 2813f);

        Parallel.For(0, h, y =>
        {
            int rowOff = y * stride;

            for (int x = 0; x < w; x++)
            {
                float hy = scene.HorizonY[x];
                float dy = y - hy;
                float skyAlpha = dy < -2f ? 1f : (dy > 2f ? 0f : Smoothstep(1.8f, -1.8f, dy));

                float sr = 0, sg = 0, sb = 0;
                if (skyAlpha > 0.0005f)
                    EvalSky(scene, recipe, x, y, hy, invW, maxValleyY, oledScale, glowScale, out sr, out sg, out sb);

                float rr = 0, rg = 0, rb = 0;
                if (skyAlpha < 0.9995f)
                {
                    EvalRibbon(scene, recipe, x, y, dy, rimScale1, rimScale2, vibranceScale, oledScale, glowScale, out rr, out rg, out rb);

                    if (dy >= -2f && dy < wrapScale * 3.5f)
                    {
                        float wrap = MathF.Exp(-Math.Max(0f, dy) / Math.Max(0.8f, wrapScale)) * 0.22f * glowScale;
                        EvalSky(scene, recipe, x, Math.Max(0, (int)hy - 3), hy, invW, maxValleyY, oledScale, glowScale, out float wr, out float wg, out float wb);
                        rr = Lerp(rr, MathF.Max(rr, wr * 0.95f + rr * 0.35f), wrap);
                        rg = Lerp(rg, MathF.Max(rg, wg * 0.95f + rg * 0.35f), wrap);
                        rb = Lerp(rb, MathF.Max(rb, wb * 0.95f + rb * 0.35f), wrap);
                    }
                }

                float fr = SoftClip(rr + (sr - rr) * skyAlpha);
                float fg = SoftClip(rg + (sg - rg) * skyAlpha);
                float fb = SoftClip(rb + (sb - rb) * skyAlpha);

                float dither = TpdfDither(x, y) * (0.85f / 255f);
                int o = rowOff + x * 3;
                output[o] = ToByte(fb + dither);
                output[o + 1] = ToByte(fg + dither);
                output[o + 2] = ToByte(fr + dither);
            }
        });

        return new RenderedFrame(w, h, output);
    }

    public static BitmapSource ToBitmapSource(RenderedFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var bs = BitmapSource.Create(
            frame.Width,
            frame.Height,
            96,
            96,
            PixelFormats.Bgr24,
            null,
            frame.Bgr24,
            frame.Stride);
        bs.Freeze();
        return bs;
    }

    public static void SavePng(RenderedFrame frame, string path)
    {
        ArgumentNullException.ThrowIfNull(frame);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(ToBitmapSource(frame)));

        string tmp = path + ".tmp.png";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            encoder.Save(fs);
        }
        File.Move(tmp, path, overwrite: true);
    }

    public static void SaveHighQualityJpeg(RenderedFrame frame, string path, int quality = 97)
    {
        ArgumentNullException.ThrowIfNull(frame);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var encoder = new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 1, 100) };
        encoder.Frames.Add(BitmapFrame.Create(ToBitmapSource(frame)));

        string tmp = path + ".tmp.jpg";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            encoder.Save(fs);
        }
        File.Move(tmp, path, overwrite: true);
    }

    private static (byte[] Bgr24, int Width, int Height) LoadBgr24ViaWic(string path, int targetWidth, int targetHeight)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource src = decoder.Frames[0];

        if (targetWidth > 0 && (src.PixelWidth != targetWidth || (targetHeight > 0 && src.PixelHeight != targetHeight)))
        {
            double sx = targetWidth / (double)src.PixelWidth;
            double sy = targetHeight > 0 ? targetHeight / (double)src.PixelHeight : sx;
            src = new TransformedBitmap(src, new ScaleTransform(sx, sy));
        }

        if (src.Format != PixelFormats.Bgr24)
            src = new FormatConvertedBitmap(src, PixelFormats.Bgr24, null, 0);

        int w = src.PixelWidth;
        int h = src.PixelHeight;
        int stride = w * 3;
        byte[] buf = new byte[stride * h];
        src.CopyPixels(buf, stride, 0);
        return (buf, w, h);
    }

    private static void EvalSky(
        HorizonSceneData scene,
        SolarPhaseRecipe r,
        int x,
        int y,
        float hy,
        float invW,
        float maxValleyY,
        float oledScale,
        float glowScale,
        out float outR,
        out float outG,
        out float outB)
    {
        float u = x * invW;
        float contourElev = Math.Clamp((hy - y) / Math.Max(320f * (scene.Height / 2813f), hy), 0f, 1f);
        float absElev = Math.Clamp((maxValleyY - y) / maxValleyY, 0f, 1f);
        float elev = 0.56f * absElev + 0.44f * contourElev;

        RgbF sky;
        if (elev < r.MidStop)
        {
            float t = Smoothstep(0f, r.MidStop, elev);
            sky = RgbF.Lerp(r.SkyHorizon, r.SkyMid, t);
        }
        else
        {
            float t = Smoothstep(r.MidStop, 1f, elev);
            sky = RgbF.Lerp(r.SkyMid, r.SkyZenith, t);
        }

        if (!r.IsLightMode && oledScale > 0.5f)
        {
            float darkWeight = Smoothstep(0.25f, 0.95f, elev) * Math.Clamp((oledScale - 0.6f) * 0.45f, 0f, 0.55f);
            sky *= 1f - darkWeight;
        }

        float du = (u - r.SunU) / Math.Max(0.12f, r.SunSpreadU);
        float dv = elev / Math.Max(0.12f, r.SunSpreadV);
        float lobe = MathF.Exp(-(du * du * 0.85f + dv * dv * 1.45f)) * r.SunGlowStrength * glowScale;
        sky = new RgbF(
            sky.R + r.SunGlowColor.R * lobe * (1f - sky.R * 0.42f),
            sky.G + r.SunGlowColor.G * lobe * (1f - sky.G * 0.42f),
            sky.B + r.SunGlowColor.B * lobe * (1f - sky.B * 0.42f)
        );

        if (r.AuroraStrength > 0.005f)
        {
            float wave1 = MathF.Sin(u * 5.8f + 0.6f) * 0.12f + MathF.Sin(u * 11.5f - 1.2f) * 0.05f;
            float bandCenter = 0.52f + wave1;
            float bandDist = (elev - bandCenter) / 0.16f;
            float curtain = MathF.Exp(-bandDist * bandDist);
            float shimmer = 0.72f + 0.28f * MathF.Sin(u * 26f + elev * 14f);
            float sideFade = Smoothstep(0.02f, 0.25f, u) * Smoothstep(0.98f, 0.58f, u);
            float aAmt = curtain * shimmer * sideFade * r.AuroraStrength * glowScale;
            sky = new RgbF(
                sky.R + r.AuroraColor.R * aAmt,
                sky.G + r.AuroraColor.G * aAmt,
                sky.B + r.AuroraColor.B * aAmt
            );
        }

        int sy = Math.Clamp(y, 0, scene.MaxSkyY - 1);
        int p = sy * scene.Width + x;

        if (r.StarStrength > 0.005f)
        {
            int so = p * 3;
            float stR = scene.StarRgb[so];
            float stG = scene.StarRgb[so + 1];
            float stB = scene.StarRgb[so + 2];
            if (stR + stG + stB > 0.001f)
            {
                float horizonAtten = Smoothstep(0.06f, 0.36f, elev);
                float k = r.StarStrength * horizonAtten * 1.15f;
                sky = new RgbF(sky.R + stR * k, sky.G + stG * k, sky.B + stB * k);
            }
        }

        float cDens = scene.CloudDensity[p] * r.CloudOpacity;
        if (cDens > 0.002f)
        {
            float under = scene.CloudUnderlit[p];
            float sunBoost = Math.Clamp(lobe * 1.35f + (1f - elev) * 0.45f * r.CloudWarmth, 0f, 1f);
            float litMix = Math.Clamp(under * 0.72f + sunBoost * 0.55f, 0f, 1f);

            RgbF cloudCol = RgbF.Lerp(r.CloudShadowColor, r.CloudLitColor, litMix);
            if (r.CloudWarmth > 0.4f)
            {
                float rimGlow = under * sunBoost * r.CloudWarmth * 0.35f * glowScale;
                cloudCol += r.SunGlowColor * rimGlow;
            }

            float alpha = Math.Clamp(cDens * (0.88f + 0.12f * litMix), 0f, 0.96f);
            sky = RgbF.Lerp(sky, cloudCol, alpha);
        }

        outR = sky.R;
        outG = sky.G;
        outB = sky.B;
    }

    private static void EvalRibbon(
        HorizonSceneData scene,
        SolarPhaseRecipe r,
        int x,
        int y,
        float dy,
        float rimScale1,
        float rimScale2,
        float vibranceScale,
        float oledScale,
        float glowScale,
        out float outR,
        out float outG,
        out float outB)
    {
        int idx = (y * scene.Width + x) * 3;
        float dB = scene.DayBgr[idx] / 255f;
        float dG = scene.DayBgr[idx + 1] / 255f;
        float dR = scene.DayBgr[idx + 2] / 255f;

        float nB = scene.NightBgr[idx] / 255f;
        float nG = scene.NightBgr[idx + 1] / 255f;
        float nR = scene.NightBgr[idx + 2] / 255f;

        float m = r.RibbonDayMix;
        float cr = Lerp(nR, dR, m);
        float cg = Lerp(nG, dG, m);
        float cb = Lerp(nB, dB, m);

        float dayLum = 0.2126f * dR + 0.7152f * dG + 0.0722f * dB;
        float ngtLum = 0.2126f * nR + 0.7152f * nG + 0.0722f * nB;
        float baseLum = 0.2126f * cr + 0.7152f * cg + 0.0722f * cb;

        float sunHit = Math.Clamp(((dR - nR) * 1.45f + Math.Max(0f, dG - nG) * 0.55f) * 1.15f, 0f, 1f);
        float broadRim = MathF.Exp(-Math.Max(0f, dy) / Math.Max(1f, rimScale1));
        float tightRim = MathF.Exp(-Math.Max(0f, dy) / Math.Max(1f, rimScale2));
        float valleyCyan = Math.Clamp((nB - 0.52f * nG) * 2.2f, 0f, 1f) * Math.Clamp(nG * 1.6f, 0f, 1f);

        float shadowFactor = 1f - Smoothstep(0.06f, 0.52f, baseLum);
        float crush = r.RibbonShadowCrush * oledScale;
        float exposure = r.RibbonExposure * (1f - shadowFactor * crush * 0.58f);
        exposure += Smoothstep(0.45f, 0.88f, baseLum) * 0.09f * glowScale;

        cr *= exposure;
        cg *= exposure;
        cb *= exposure;

        float stAmt = shadowFactor * r.RibbonShadowTintStrength * (0.65f + 0.35f * oledScale);
        cr = Lerp(cr, r.RibbonShadowTint.R + cr * 0.35f, stAmt * 0.55f);
        cg = Lerp(cg, r.RibbonShadowTint.G + cg * 0.55f, stAmt * 0.45f);
        cb = Lerp(cb, r.RibbonShadowTint.B + cb * 0.65f, stAmt * 0.60f);

        if (valleyCyan > 0.01f)
        {
            if (r.ValleyCyanBoost > 0.005f)
            {
                float vc = valleyCyan * r.ValleyCyanBoost * (0.7f + 0.3f * vibranceScale);
                cg += 0.14f * vc;
                cb += 0.22f * vc;
            }
            if (r.CloudWarmth > 0.35f)
            {
                float skyReflectMask = valleyCyan * Math.Clamp(broadRim * 0.85f + 0.30f, 0f, 1f) * Smoothstep(0.35f, 0.90f, r.CloudWarmth) * glowScale;
                float reflAmt = Math.Clamp(skyReflectMask * 0.62f, 0f, 0.68f);
                float specLuma = Math.Max(cb, cg * 0.82f);
                RgbF targetSpec = new(
                    MathF.Max(cr, r.RibbonRimColor.R * specLuma * 1.10f),
                    Lerp(cg, r.RibbonRimColor.G * specLuma * 1.04f, 0.42f),
                    Lerp(cb, r.RibbonRimColor.B * specLuma * 0.92f, 0.82f)
                );
                cr = Lerp(cr, targetSpec.R, reflAmt);
                cg = Lerp(cg, targetSpec.G, reflAmt);
                cb = Lerp(cb, targetSpec.B, reflAmt);
            }
        }

        if (r.RibbonSunTintStrength > 0.005f)
        {
            float sunWeight = Math.Clamp((sunHit * 0.72f + broadRim * 0.42f) * Smoothstep(0.16f, 0.75f, Math.Max(dayLum, ngtLum)), 0f, 1f);
            float sAmt = sunWeight * r.RibbonSunTintStrength * glowScale;
            cr += r.RibbonSunTint.R * sAmt * 0.56f;
            cg += r.RibbonSunTint.G * sAmt * 0.28f;
            cb += r.RibbonSunTint.B * sAmt * 0.08f;
            if (r.CloudWarmth > 0.55f)
                cb *= 1f - Math.Clamp(sAmt * 0.38f, 0f, 0.32f);
        }

        if (r.RibbonRimStrength > 0.005f && tightRim > 0.01f)
        {
            float rimAmt = tightRim * r.RibbonRimStrength * glowScale * (0.48f + 0.52f * Smoothstep(0.22f, 0.85f, Math.Max(dayLum, ngtLum)));
            cr = Lerp(cr, MathF.Max(cr, r.RibbonRimColor.R * 0.96f), rimAmt * 0.68f);
            cg = Lerp(cg, MathF.Max(cg, r.RibbonRimColor.G * 0.95f), rimAmt * 0.60f);
            cb = Lerp(cb, r.RibbonRimColor.B * 0.92f, rimAmt * (r.CloudWarmth > 0.45f ? 0.65f : 0.40f));
        }

        float vib = r.RibbonVibrance * (vibranceScale - 0.15f);
        if (MathF.Abs(vib) > 0.01f)
        {
            float maxC = MathF.Max(cr, MathF.Max(cg, cb));
            float minC = MathF.Min(cr, MathF.Min(cg, cb));
            float sat = maxC > 1e-4f ? (maxC - minC) / maxC : 0f;
            float avg = (cr + cg + cb) / 3f;
            float boost = vib * (1f - sat * 0.55f);
            cr = Math.Max(0f, cr + (cr - avg) * boost);
            cg = Math.Max(0f, cg + (cg - avg) * boost);
            cb = Math.Max(0f, cb + (cb - avg) * boost);
        }

        outR = cr;
        outG = cg;
        outB = cb;
    }

    private static SolarPhaseRecipe ApplyPresetModifiers(SolarPhaseRecipe r, AppSettings settings) =>
        settings.GradingPreset switch
        {
            GradingPreset.BalancedNatural => r with
            {
                SunGlowStrength = r.SunGlowStrength * 0.72f,
                RibbonShadowCrush = r.RibbonShadowCrush * 0.62f,
                RibbonVibrance = r.RibbonVibrance * 0.58f,
                RibbonSunTintStrength = r.RibbonSunTintStrength * 0.65f,
                RibbonRimStrength = r.RibbonRimStrength * 0.65f,
                AuroraStrength = 0f,
                StarStrength = r.StarStrength * 0.85f
            },
            GradingPreset.ElectricAurora => r with
            {
                SunGlowStrength = r.SunGlowStrength * 1.18f,
                RibbonShadowCrush = r.RibbonShadowCrush * 1.18f,
                RibbonVibrance = r.RibbonVibrance * 1.28f,
                ValleyCyanBoost = r.ValleyCyanBoost * 1.45f,
                RibbonRimStrength = r.RibbonRimStrength * 1.35f,
                AuroraStrength = r.IsLightMode ? 0f : Math.Max(r.AuroraStrength * 3.4f, r.StarStrength > 0.3f ? 0.28f : 0.14f),
                AuroraColor = r.Id == SolarPhaseId.Twilight ? RgbF.FromHex("#9D4BFF") : RgbF.FromHex("#00F0B5"),
                StarStrength = r.StarStrength * 1.25f
            },
            _ => r
        };

    private static float[] BoxBlur2D(float[] src, int w, int h, int radius)
    {
        if (radius <= 0) return (float[])src.Clone();
        float[] tmp = new float[w * h];
        float[] dst = new float[w * h];
        float invSpan = 1f / (2 * radius + 1);

        Parallel.For(0, h, y =>
        {
            int row = y * w;
            float sum = 0f;
            for (int dx = -radius; dx <= radius; dx++)
                sum += src[row + Math.Clamp(dx, 0, w - 1)];
            tmp[row] = sum * invSpan;
            for (int x = 1; x < w; x++)
            {
                sum += src[row + Math.Min(w - 1, x + radius)] - src[row + Math.Max(0, x - radius - 1)];
                tmp[row + x] = sum * invSpan;
            }
        });

        Parallel.For(0, w, x =>
        {
            float sum = 0f;
            for (int dy = -radius; dy <= radius; dy++)
                sum += tmp[Math.Clamp(dy, 0, h - 1) * w + x];
            dst[x] = sum * invSpan;
            for (int y = 1; y < h; y++)
            {
                sum += tmp[Math.Min(h - 1, y + radius) * w + x] - tmp[Math.Max(0, y - radius - 1) * w + x];
                dst[y * w + x] = sum * invSpan;
            }
        });

        return dst;
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float Smoothstep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float SoftClip(float v)
    {
        if (v <= 0f) return 0f;
        if (v <= 0.90f) return v;
        float excess = v - 0.90f;
        return 0.90f + 0.10f * (excess / (excess + 0.10f));
    }

    private static float TpdfDither(int x, int y)
    {
        uint h1 = (uint)(x * 374761393 + y * 668265263);
        h1 = (h1 ^ (h1 >> 13)) * 1274126177U;
        h1 ^= h1 >> 16;

        uint h2 = (uint)(x * 2246822519U + y * 3266489917U + 1013904223U);
        h2 = (h2 ^ (h2 >> 13)) * 1274126177U;
        h2 ^= h2 >> 16;

        float u1 = (h1 & 0xFFFF) / 65535f;
        float u2 = (h2 & 0xFFFF) / 65535f;
        return u1 - u2;
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}
