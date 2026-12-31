using System.Drawing;
using System.Drawing.Imaging;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.Engine;

/// <summary>
/// Extracts a vivid, Windows-11-legible dominant accent color directly from the rendered
/// Horizon wallpaper pixels (balancing luminous sky/horizon glow with glowing ribbon ridges).
/// </summary>
public static class AccentColorExtractor
{
    public static string ExtractAdaptiveAccentHex(Bitmap bmp, float[]? horizonY = null)
    {
        int w = bmp.Width;
        int h = bmp.Height;
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);

        const int Bins = 36; // 10-degree hue bins
        double[] binWeight = new double[Bins];
        double[] binR = new double[Bins];
        double[] binG = new double[Bins];
        double[] binB = new double[Bins];

        int stepX = Math.Max(4, w / 260);
        int stepY = Math.Max(4, h / 150);

        try
        {
            unsafe
            {
                byte* basePtr = (byte*)bd.Scan0;
                int stride = bd.Stride;

                for (int y = 0; y < h; y += stepY)
                {
                    byte* row = basePtr + y * stride;
                    float yNorm = y / (float)h;

                    for (int x = 0; x < w; x += stepX)
                    {
                        int o = x * 3;
                        float b = row[o] / 255f;
                        float g = row[o + 1] / 255f;
                        float r = row[o + 2] / 255f;

                        RgbToHsl(r, g, b, out float hue, out float sat, out float lum);
                        if (sat < 0.16f || lum < 0.08f || lum > 0.90f)
                            continue;

                        float hy = horizonY is not null && x < horizonY.Length ? horizonY[x] : h * 0.36f;
                        bool isSky = y < hy;

                        // Weight luminous sky & horizon atmosphere strongly when bright/colorful,
                        // boost warm sunrise/golden/sunset horizon hues near the valley ridge,
                        // and let glowing emerald/cyan ribbon ridges take over naturally in Deep Night!
                        double regionWeight;
                        if (isSky)
                        {
                            float distFromHorizon = Math.Clamp((hy - y) / Math.Max(1f, hy), 0f, 1f);
                            float horizonBand = 1.0f + 2.2f * MathF.Exp(-MathF.Pow((distFromHorizon - 0.20f) / 0.28f, 2f));
                            // Gate out dark night sky cleanly (Deep Night sky lum < 0.22 -> lets glowing emerald ribbons lead)
                            float skyLuminanceGate = Math.Clamp((lum - 0.20f) / 0.26f, 0f, 1f);
                            // Warm sunset/sunrise/golden glow right above the horizon carries extra visual salience
                            bool isWarmSky = r > b + 0.04f && distFromHorizon < 0.55f;
                            float warmBoost = isWarmSky ? 3.2f : 1.0f;
                            regionWeight = 2.4 * horizonBand * skyLuminanceGate * warmBoost;
                        }
                        else
                        {
                            // Ribbon crests near the horizon and luminous highlights
                            float dy = (y - hy) / Math.Max(1f, h - hy);
                            float crestWeight = 0.65f + 1.15f * MathF.Exp(-dy * 3.5f);
                            regionWeight = 0.95 * crestWeight * (lum > 0.16f ? 1.0 : 0.35);
                        }

                        // Bell curve favoring rich midtone luminance (0.25 .. 0.72)
                        double lumBell = Math.Exp(-Math.Pow((lum - 0.48) / 0.26, 2.0));
                        double weight = regionWeight * Math.Pow(sat, 1.65) * lumBell;
                        if (weight <= 1e-6) continue;

                        int bin = ((int)Math.Floor(hue * Bins)) % Bins;
                        if (bin < 0) bin += Bins;
                        binWeight[bin] += weight;
                        binR[bin] += r * weight;
                        binG[bin] += g * weight;
                        binB[bin] += b * weight;
                    }
                }
            }
        }
        finally
        {
            bmp.UnlockBits(bd);
        }

        // Smooth circularly across neighboring 3 bins so colors near bin boundaries never jump
        int bestBin = 0;
        double bestScore = -1;
        for (int i = 0; i < Bins; i++)
        {
            int prev = (i + Bins - 1) % Bins;
            int next = (i + 1) % Bins;
            double score = binWeight[prev] * 0.45 + binWeight[i] + binWeight[next] * 0.45;
            if (score > bestScore)
            {
                bestScore = score;
                bestBin = i;
            }
        }

        if (bestScore <= 1e-5)
            return "#008B74";

        int bPrev = (bestBin + Bins - 1) % Bins;
        int bNext = (bestBin + 1) % Bins;
        double sumW = binWeight[bPrev] * 0.45 + binWeight[bestBin] + binWeight[bNext] * 0.45;
        float avgR = (float)((binR[bPrev] * 0.45 + binR[bestBin] + binR[bNext] * 0.45) / sumW);
        float avgG = (float)((binG[bPrev] * 0.45 + binG[bestBin] + binG[bNext] * 0.45) / sumW);
        float avgB = (float)((binB[bPrev] * 0.45 + binB[bestBin] + binB[bNext] * 0.45) / sumW);

        // Normalize into Windows 11's crisp, legible UI accent envelope (vibrant on taskbar/titlebars, readable white text)
        RgbToHsl(avgR, avgG, avgB, out float outH, out float outS, out float outL);
        outS = Math.Clamp(outS * 1.12f, 0.56f, 0.88f);
        outL = Math.Clamp(outL, 0.33f, 0.46f);

        // Slightly deepen yellow/amber/orange hues so white titlebar text keeps high contrast
        if (outH is > 0.08f and < 0.22f)
            outL = Math.Min(outL, 0.40f);

        HslToRgb(outH, outS, outL, out float fr, out float fg, out float fb);
        return new RgbF(fr, fg, fb).ToHex();
    }

    public static double ColorDistance(string hexA, string hexB)
    {
        if (string.IsNullOrWhiteSpace(hexA) || string.IsNullOrWhiteSpace(hexB)) return 999;
        var a = RgbF.FromHex(hexA).ToBytes();
        var b = RgbF.FromHex(hexB).ToBytes();
        double dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt(dr * dr * 0.30 + dg * dg * 0.59 + db * db * 0.11);
    }

    private static void RgbToHsl(float r, float g, float b, out float h, out float s, out float l)
    {
        float max = MathF.Max(r, MathF.Max(g, b));
        float min = MathF.Min(r, MathF.Min(g, b));
        l = 0.5f * (max + min);
        if (max - min < 1e-5f) { h = 0; s = 0; return; }
        float d = max - min;
        s = l > 0.5f ? d / (2f - max - min) : d / (max + min);
        if (max == r) h = (g - b) / d + (g < b ? 6f : 0f);
        else if (max == g) h = (b - r) / d + 2f;
        else h = (r - g) / d + 4f;
        h /= 6f;
    }

    private static void HslToRgb(float h, float s, float l, out float r, out float g, out float b)
    {
        if (s < 1e-5f) { r = g = b = l; return; }
        float q = l < 0.5f ? l * (1f + s) : l + s - l * s;
        float p = 2f * l - q;
        r = Hue2Rgb(p, q, h + 1f / 3f);
        g = Hue2Rgb(p, q, h);
        b = Hue2Rgb(p, q, h - 1f / 3f);
    }

    private static float Hue2Rgb(float p, float q, float t)
    {
        if (t < 0f) t += 1f;
        if (t > 1f) t -= 1f;
        if (t < 1f / 6f) return p + (q - p) * 6f * t;
        if (t < 0.5f) return q;
        if (t < 2f / 3f) return p + (q - p) * (2f / 3f - t) * 6f;
        return p;
    }
}
