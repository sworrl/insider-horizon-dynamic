using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using InsiderHorizonDynamic.Engine;
using InsiderHorizonDynamic.Models;
using InsiderHorizonDynamic.UI;

namespace InsiderHorizonDynamic;

public partial class App : Application, IDisposable
{
    private const uint ATTACH_PARENT_PROCESS = 0xFFFFFFFF;
    private const string MutexName = "Local\\InsiderHorizonDynamic_SingleInstance";
    private const string ShowEventName = "Local\\InsiderHorizonDynamic_ShowWindow";

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint dwProcessId);

    private Mutex? _instanceMutex;
    private bool _ownsMutex;
    private EventWaitHandle? _showEvent;
    private CancellationTokenSource? _ipcCts;
    private HorizonService? _service;
    private TrayController? _tray;
    private WindowsToastService? _toasts;
    private MainWindow? _window;
    private bool _disposed;

    protected override void OnStartup(StartupEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        DispatcherUnhandledException += (_, ex) =>
        {
            AppLog.Error("DispatcherUnhandledException", ex.Exception);
            ex.Handled = false;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            AppLog.Error("UnhandledException", ex.ExceptionObject as Exception);
        };

        try
        {
            base.OnStartup(e);
            RunStartup(e);
        }
        catch (Exception ex)
        {
            AppLog.Error("OnStartup", ex);
            Shutdown(1);
        }
    }

    public static string GetAppVersion()
    {
        var infoAttr = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        string raw = infoAttr?.InformationalVersion ?? typeof(App).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        int plusIdx = raw.IndexOf('+', StringComparison.Ordinal);
        return plusIdx >= 0 ? raw[..plusIdx] : raw;
    }

    private void RunStartup(StartupEventArgs e)
    {
        if (e.Args.Contains("--version", StringComparer.OrdinalIgnoreCase) || e.Args.Contains("-V", StringComparer.Ordinal))
        {
            _ = AttachConsole(ATTACH_PARENT_PROCESS);
            Console.WriteLine($"{GetAppVersion()} (.NET {Environment.Version})");
            Shutdown(0);
            return;
        }

        if (e.Args.Contains("--test-toast", StringComparer.OrdinalIgnoreCase))
        {
            _ = AttachConsole(ATTACH_PARENT_PROCESS);
            var req = ToastRequest.Info(
                    "Insider Horizon Dynamic Ready",
                    "Native Windows 11 WinRT toast notifications are active.")
                .WithAttribution(WindowsToastService.AppDisplayName)
                .WithAction("Open Control Panel", "open")
                .WithTag("test-toast")
                .WithGroup("ihd");
            bool ok = WindowsToastService.SendSync(req, out string? err);
            Console.WriteLine(ok ? "TOAST_TEST=OK" : $"TOAST_TEST=FAIL {err}");
            Shutdown(ok ? 0 : 1);
            return;
        }

        if (e.Args.Contains("--install-themes", StringComparer.OrdinalIgnoreCase))
        {
            _ = AttachConsole(ATTACH_PARENT_PROCESS);
            var (okD, okN, summary) = StoreThemeInstaller.EnsureInstalledAndExtracted(allowNetworkInstall: true, Console.WriteLine);
            Console.WriteLine(summary);
            if (!okD || !okN) StoreThemeInstaller.OpenMicrosoftStoreFallback(!okD, !okN);
            Shutdown(okD && okN ? 0 : 1);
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
            AppLog.FireAndForget(RunApplyOnceAndExitAsync(), "App.ApplyOnce");
            return;
        }

        _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool isFirst);
        _ownsMutex = isFirst;
        if (!isFirst)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                ev.Set();
            }
            catch (WaitHandleCannotBeOpenedException ex)
            {
                AppLog.Warn("Primary instance show event was unavailable.", ex);
            }
            Shutdown(0);
            return;
        }

        WindowsToastService.RegisterProcessAumid();

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _ipcCts = new CancellationTokenSource();
        StartShowWindowListener(_ipcCts.Token);

        var loadedSettings = AppSettings.Load();
        _service = new HorizonService(loadedSettings);
        _tray = new TrayController(_service, ShowControlWindow, ExitCompletely);
        _toasts = new WindowsToastService(
            onActivate: arg => Dispatcher.BeginInvoke(() => HandleToastActivation(arg)),
            onFallback: (title, body) => Dispatcher.BeginInvoke(() => _tray?.ShowBalloon(title, body)));
        _service.ToastRequested += req => _toasts?.Send(req);
        _service.Start();

        bool startInTray = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        if (!startInTray)
            ShowControlWindow();
    }

    private void HandleToastActivation(string argument)
    {
        if (_service is null) return;
        switch (argument)
        {
            case "resume_live":
                if (_service.Settings.ScheduleMode == ScheduleMode.ManualPhase)
                {
                    _service.Settings.ScheduleMode = ScheduleMode.AutoSolar;
                    _service.Settings.Save();
                }
                AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: true), "Toast.ResumeLive");
                ShowControlWindow();
                break;
            case "dusk_fade":
                AppLog.FireAndForget(_service.PlayDuskDesktopCrossfadeAsync(returnToLiveAfter: false), "Toast.DuskFade");
                break;
            default:
                ShowControlWindow();
                break;
        }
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Error("ApplyOnce", ex);
            Shutdown(1);
        }
    }

    private void StartShowWindowListener(CancellationToken ct)
    {
        AppLog.FireAndForget(Task.Run(() =>
        {
            WaitHandle[] handles = [_showEvent!, ct.WaitHandle];
            while (!ct.IsCancellationRequested)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0)
                    Dispatcher.BeginInvoke(ShowControlWindow);
                else
                    break;
            }
        }, ct), "App.ShowWindowListener");
    }

    private void ShowControlWindow()
    {
        if (_service is null) return;
        if (_window is null)
        {
            _window = new MainWindow(_service, SendToast);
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

    private void SendToast(ToastRequest request)
    {
        if (_service?.Settings.WindowsToastsEnabled == true)
            _toasts?.Send(request);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Dispose();
        base.OnExit(e);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _ipcCts?.Cancel();
        _window?.ForceClose();
        _toasts?.Dispose();
        _tray?.Dispose();
        _service?.Dispose();
        _showEvent?.Dispose();
        _ipcCts?.Dispose();
        if (_instanceMutex is not null)
        {
            if (_ownsMutex)
            {
                _instanceMutex.ReleaseMutex();
                _ownsMutex = false;
            }
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }
        GC.SuppressFinalize(this);
    }

    private void ExitCompletely()
    {
        Dispose();
        Shutdown(0);
    }
}
