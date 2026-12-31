using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using InsiderHorizonDynamic.Engine;
using InsiderHorizonDynamic.Models;
using InsiderHorizonDynamic.UI;

namespace InsiderHorizonDynamic;

public partial class App : System.Windows.Application
{
    private const string MutexName = "Local\\InsiderHorizonDynamic_SingleInstance";
    private const string ShowEventName = "Local\\InsiderHorizonDynamic_ShowWindow";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private CancellationTokenSource? _ipcCts;
    private HorizonService? _service;
    private TrayController? _tray;
    private MainWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, ex) =>
        {
            WriteCrashLog("DispatcherUnhandledException", ex.Exception);
            ex.Handled = false;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            WriteCrashLog("UnhandledException", ex.ExceptionObject as Exception);
        };

        try
        {
            base.OnStartup(e);
            RunStartup(e);
        }
        catch (Exception ex)
        {
            WriteCrashLog("OnStartup", ex);
            Shutdown(1);
        }
    }

    private static void WriteCrashLog(string source, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            File.AppendAllText(
                Path.Combine(AppSettings.DataDir, "crash.log"),
                $"[{DateTimeOffset.Now:O}] {source}: {ex}\r\n\r\n");
        }
        catch { }
    }

    private void RunStartup(StartupEventArgs e)
    {

        if (e.Args.Contains("--version", StringComparer.OrdinalIgnoreCase) || e.Args.Contains("-V"))
        {
            Console.WriteLine($"1.1.1 (.NET {Environment.Version})");
            Shutdown(0);
            return;
        }

        if (e.Args.Contains("--install-themes", StringComparer.OrdinalIgnoreCase))
        {
            var (okD, okN, summary) = StoreThemeInstaller.EnsureInstalledAndExtracted(allowNetworkInstall: true, Console.WriteLine);
            Console.WriteLine(summary);
            if (!okD || !okN) StoreThemeInstaller.OpenMicrosoftStoreFallback(!okD, !okN);
            Shutdown(okD && okN ? 0 : 1);
            return;
        }

        if (e.Args.Contains("--render-verify", StringComparer.OrdinalIgnoreCase))
        {
            RunRenderVerify(e.Args);
            Shutdown(0);
            return;
        }

        if (e.Args.Contains("--render-docs", StringComparer.OrdinalIgnoreCase))
        {
            RunRenderDocs(e.Args);
            Shutdown(0);
            return;
        }

        if (e.Args.Contains("--export-themes", StringComparer.OrdinalIgnoreCase))
        {
            var settings = AppSettings.Load();
            var renderer = new HorizonRenderer();
            ThemeExporter.ExportWindowsThemes(renderer, settings);
            Shutdown(0);
            return;
        }

        if (e.Args.Contains("--apply-once", StringComparer.OrdinalIgnoreCase))
        {
            _ = RunApplyOnceAndExitAsync();
            return;
        }

        // Single-instance check: if already running, signal existing tray process to open its window
        _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool isFirst);
        if (!isFirst)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                ev.Set();
            }
            catch { }
            Shutdown(0);
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _ipcCts = new CancellationTokenSource();
        StartShowWindowListener(_ipcCts.Token);

        var loadedSettings = AppSettings.Load();
        _service = new HorizonService(loadedSettings);
        _tray = new TrayController(_service, ShowControlWindow, ExitCompletely);
        _service.Start();

        bool startInTray = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        if (!startInTray)
            ShowControlWindow();
    }

    private async Task RunApplyOnceAndExitAsync()
    {
        try
        {
            var settings = AppSettings.Load();
            using var svc = new HorizonService(settings);
            await svc.ApplyLiveAsync(force: true);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            WriteCrashLog("ApplyOnce", ex);
            Shutdown(1);
        }
    }

    private void StartShowWindowListener(CancellationToken ct)
    {
        Task.Run(() =>
        {
            var handles = new WaitHandle[] { _showEvent!, ct.WaitHandle };
            while (!ct.IsCancellationRequested)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0)
                    Dispatcher.BeginInvoke(ShowControlWindow);
                else
                    break;
            }
        }, ct);
    }

    private void ShowControlWindow()
    {
        if (_service is null) return;
        if (_window is null)
        {
            _window = new MainWindow(_service);
            _window.Closed += (_, _) => _window = null;
        }
        if (!_window.IsVisible)
            _window.Show();
        if (_window.WindowState == WindowState.Minimized)
            _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
        _window.Focus();
    }

    private void ExitCompletely()
    {
        _ipcCts?.Cancel();
        _window?.ForceClose();
        _tray?.Dispose();
        _service?.Dispose();
        _showEvent?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        Shutdown(0);
    }

    private static void RunRenderVerify(string[] args)
    {
        string outDir = Path.Combine(Environment.CurrentDirectory, "assets", "verify");
        int idx = Array.FindIndex(args, a => a.Equals("--out", StringComparison.OrdinalIgnoreCase));
        if (idx >= 0 && idx + 1 < args.Length) outDir = args[idx + 1];
        Directory.CreateDirectory(outDir);

        var renderer = new HorizonRenderer();
        var settings = new AppSettings { GradingPreset = GradingPreset.VividOled };
        renderer.RenderContactSheet(settings, Path.Combine(outDir, "contact_vivid_oled.jpg"));

        var nat = new AppSettings { GradingPreset = GradingPreset.BalancedNatural };
        renderer.RenderContactSheet(nat, Path.Combine(outDir, "contact_balanced_natural.jpg"));
        var aur = new AppSettings { GradingPreset = GradingPreset.ElectricAurora };
        renderer.RenderContactSheet(aur, Path.Combine(outDir, "contact_electric_aurora.jpg"));

        var log = new List<string>();
        foreach (var phase in SolarPhaseCatalog.All)
        {
            var (pbmp, autoHex) = renderer.RenderBitmapWithAccent(phase, settings, preview: true);
            pbmp.Dispose();
            log.Add($"AutoAccent {phase.Key,-16}: extracted={autoHex} (curated sky={phase.SkyAccentHex}, emerald={phase.EmeraldAccentHex})");
        }
        foreach (var pid in new[] { SolarPhaseId.DeepNight, SolarPhaseId.Sunrise, SolarPhaseId.Daylight, SolarPhaseId.Sunset })
        {
            var t0 = Stopwatch.StartNew();
            var recipe = SolarPhaseCatalog.Get(pid);
            using var bmp = renderer.RenderBitmap(recipe, settings, preview: false);
            string p = Path.Combine(outDir, $"full5k_{recipe.Key}.jpg");
            HorizonRenderer.SaveHighQualityJpeg(bmp, p, 95L);
            log.Add($"{recipe.Key}: {bmp.Width}x{bmp.Height} rendered in {t0.ElapsedMilliseconds} ms");
        }
        File.WriteAllLines(Path.Combine(outDir, "timing.log"), log);
    }

    private static void RunRenderDocs(string[] args)
    {
        string docsMedia = Path.Combine(Environment.CurrentDirectory, "docs", "media");
        string framesDir = Path.Combine(Environment.CurrentDirectory, "assets", "verify", "dusk_frames");
        Directory.CreateDirectory(docsMedia);
        Directory.CreateDirectory(framesDir);

        var renderer = new HorizonRenderer();
        var vivid = new AppSettings { GradingPreset = GradingPreset.VividOled, Latitude = 39.9524, Longitude = -75.1636 };

        // 1. 10-phase Vivid OLED contact sheet
        renderer.RenderContactSheet(vivid, Path.Combine(docsMedia, "solar-phases-vivid-oled.jpg"), tileW: 600, tileH: 338);

        // 2. 3-preset comparison strip (Balanced Natural vs Vivid OLED vs Electric Aurora on Deep Night & Sunset)
        RenderPresetComparison(renderer, Path.Combine(docsMedia, "presets-comparison.jpg"));

        // 3. Render 36 smooth Dusk Crossfade frames (Golden Hour -> Sunset -> Twilight -> Blue Hour -> Deep Night)
        var baseDate = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.FromHours(-5));
        var (_, _, sunset, _) = SolarCalculator.FindDayEvents(baseDate, vivid.Latitude, vivid.Longitude);
        var anchor = sunset ?? new DateTimeOffset(2026, 12, 31, 16, 45, 0, TimeSpan.FromHours(-5));
        var startT = anchor.AddMinutes(-72);
        var endT = anchor.AddMinutes(78);

        const int total = 36;
        for (int i = 0; i < total; i++)
        {
            double frac = i / (double)(total - 1);
            var simT = startT.AddMinutes((endT - startT).TotalMinutes * frac);
            var snap = SolarCalculator.Evaluate(simT, vivid);
            var recipe = snap.PrimaryPhase == snap.SecondaryPhase
                ? SolarPhaseCatalog.Get(snap.PrimaryPhase)
                : SolarPhaseCatalog.Interpolate(SolarPhaseCatalog.Get(snap.PrimaryPhase), SolarPhaseCatalog.Get(snap.SecondaryPhase), snap.BlendFactor);

            var (bmp, autoHex) = renderer.RenderBitmapWithAccent(recipe, vivid, preview: true);
            using (bmp)
            {
                // Scale cleanly to 800x450 with subtle HUD strip showing live time, sun elevation, phase, and auto-extracted Windows accent
                using var frame = new System.Drawing.Bitmap(800, 488, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                using var g = System.Drawing.Graphics.FromImage(frame);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                g.Clear(System.Drawing.Color.FromArgb(12, 16, 23));
                g.DrawImage(bmp, 0, 0, 800, 450);

                // Bottom sleek HUD bar with live auto-accent color swatch and progress bar
                var accentCol = System.Drawing.ColorTranslator.FromHtml(autoHex);
                using var accentBrush = new System.Drawing.SolidBrush(accentCol);
                using var barBg = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(26, 34, 48));
                g.FillRectangle(barBg, 0, 450, 800, 4);
                g.FillRectangle(accentBrush, 0, 450, (int)(800 * frac), 4);

                g.FillRectangle(accentBrush, 14, 462, 16, 16);
                using var fontBold = new System.Drawing.Font("Segoe UI Semibold", 13f, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel);
                using var fontSub = new System.Drawing.Font("Segoe UI", 12f, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel);
                using var whiteBrush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(236, 242, 248));
                using var mutedBrush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(150, 168, 190));

                g.DrawString($"{recipe.DisplayName}", fontBold, whiteBrush, 38, 461);
                g.DrawString($"Windows Auto-Accent {autoHex}", fontSub, mutedBrush, 165, 462);
                string rightText = $"{simT:HH:mm}  |  Sun {snap.ElevationDeg:+0.0;-0.0}°";
                var sz = g.MeasureString(rightText, fontBold);
                g.DrawString(rightText, fontBold, whiteBrush, 786 - sz.Width, 461);

                frame.Save(Path.Combine(framesDir, $"frame_{i:D3}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }

    private static void RenderPresetComparison(HorizonRenderer renderer, string outPath)
    {
        var presets = new[]
        {
            (GradingPreset.BalancedNatural, "Balanced Natural"),
            (GradingPreset.VividOled, "Vivid OLED (Default)"),
            (GradingPreset.ElectricAurora, "Electric Aurora")
        };
        var phases = new[] { SolarPhaseId.DeepNight, SolarPhaseId.Sunset };

        int tileW = 460, tileH = 259, pad = 14, labelH = 28;
        int totalW = presets.Length * tileW + (presets.Length + 1) * pad;
        int totalH = phases.Length * (tileH + labelH) + (phases.Length + 1) * pad;

        using var sheet = new System.Drawing.Bitmap(totalW, totalH, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using var g = System.Drawing.Graphics.FromImage(sheet);
        g.Clear(System.Drawing.Color.FromArgb(11, 14, 21));
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using var font = new System.Drawing.Font("Segoe UI Semibold", 13f, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel);
        using var textBrush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(234, 240, 248));

        for (int r = 0; r < phases.Length; r++)
        {
            var recipe = SolarPhaseCatalog.Get(phases[r]);
            for (int c = 0; c < presets.Length; c++)
            {
                var st = new AppSettings { GradingPreset = presets[c].Item1 };
                var (bmp, hex) = renderer.RenderBitmapWithAccent(recipe, st, preview: true);
                using (bmp)
                {
                    int x = pad + c * (tileW + pad);
                    int y = pad + r * (tileH + labelH + pad);
                    g.DrawImage(bmp, x, y, tileW, tileH);
                    using var sw = new System.Drawing.SolidBrush(System.Drawing.ColorTranslator.FromHtml(hex));
                    g.FillRectangle(sw, x + 2, y + tileH + 6, 14, 14);
                    g.DrawString($"{presets[c].Item2} - {recipe.DisplayName} ({hex})", font, textBrush, x + 22, y + tileH + 5);
                }
            }
        }
        HorizonRenderer.SaveHighQualityJpeg(sheet, outPath, 94L);
    }
}
