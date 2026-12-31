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

        if (e.Args.Contains("--render-verify", StringComparer.OrdinalIgnoreCase))
        {
            RunRenderVerify(e.Args);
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
            var settings = AppSettings.Load();
            using var svc = new HorizonService(settings);
            svc.ApplyLiveAsync(force: true).GetAwaiter().GetResult();
            Shutdown(0);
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
}
