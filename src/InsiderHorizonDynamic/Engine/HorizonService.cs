using System.IO;
using System.Windows.Threading;
using Microsoft.Win32;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.Engine;

public sealed record ActiveHorizonState(
    SolarSnapshot Snapshot,
    SolarPhaseRecipe EffectiveRecipe,
    string EffectiveAccentHex,
    bool EffectiveLightMode,
    bool IsTwilightCrossfadeActive,
    DateTimeOffset LastAppliedAt,
    bool IsPreviewScrubbed
);

public sealed class HorizonService : IDisposable
{
    public AppSettings Settings { get; }
    public HorizonRenderer Renderer { get; } = new();
    public ActiveHorizonState CurrentState { get; private set; }
    public bool IsTransitionPlaying { get; private set; }

    public event Action<ActiveHorizonState>? StateChanged;
    public event Action<string>? StatusMessage;
    public event Action<ToastRequest>? ToastRequested;

    private readonly DispatcherTimer _timer;
    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private CancellationTokenSource? _transitionCts;
    private bool _useSlotA = true;
    private DateTimeOffset _lastWallpaperWrite = DateTimeOffset.MinValue;
    private string? _lastAppliedSignature;
    private string? _lastAppliedAccentHex;
    private bool? _lastAppliedLightMode;
    private SolarPhaseRecipe? _lastRenderedRecipe;
    private bool _disposed;

    public HorizonService(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Settings = settings;
        var snap = SolarCalculator.Evaluate(DateTimeOffset.Now, Settings);
        var recipe = ResolveRecipe(snap);
        CurrentState = new ActiveHorizonState(
            snap, recipe,
            ResolveFallbackAccentHex(recipe),
            !Settings.LockDarkMode && snap.RecommendedLightMode,
            IsInTwilightWindow(snap),
            DateTimeOffset.MinValue,
            false);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _timer.Tick += (_, _) => AppLog.FireAndForget(TickAsync(), "HorizonService.Tick", msg => StatusMessage?.Invoke(msg));

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;
    }

    public static bool IsInTwilightWindow(SolarSnapshot snap)
    {
        ArgumentNullException.ThrowIfNull(snap);
        return snap.ElevationDeg is >= -14.5 and <= 14.5;
    }

    public void Start()
    {
        _timer.Start();
        AppLog.FireAndForget(InitializeAsync(), "HorizonService.Initialize", msg => StatusMessage?.Invoke(msg));
    }

    private async Task InitializeAsync()
    {
        if (!Settings.LocationInitialized)
        {
            var loc = await LocationDetector.DetectAsync();
            Settings.Latitude = Math.Round(loc.Latitude, 4);
            Settings.Longitude = Math.Round(loc.Longitude, 4);
            Settings.LocationLabel = loc.Label;
            Settings.LocationInitialized = true;
            Settings.Save();
            StatusMessage?.Invoke($"Location set to {loc.Label} ({Settings.Latitude:F2}, {Settings.Longitude:F2})");
        }

        await ApplyLiveAsync(force: true, animateTransition: false);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        AppLog.FireAndForget(HandleResumeAsync(), "HorizonService.PowerResume", msg => StatusMessage?.Invoke(msg));
    }

    private async Task HandleResumeAsync()
    {
        await Task.Delay(2500);
        await ApplyLiveAsync(force: true, animateTransition: Settings.AnimatedPhaseTransitions);
    }

    private void OnTimeChanged(object? sender, EventArgs e)
    {
        AppLog.FireAndForget(
            ApplyLiveAsync(force: true, animateTransition: Settings.AnimatedPhaseTransitions),
            "HorizonService.TimeChanged",
            msg => StatusMessage?.Invoke(msg));
    }

    private async Task TickAsync()
    {
        if (IsTransitionPlaying || _disposed) return;
        var now = DateTimeOffset.Now;
        var snap = SolarCalculator.Evaluate(now, Settings);
        bool inTwilight = Settings.TwilightCrossfadeEnabled
                       && Settings.ScheduleMode != ScheduleMode.ManualPhase
                       && IsInTwilightWindow(snap);

        UpdateTimerCadence(inTwilight);

        double requiredSeconds = inTwilight
            ? Math.Clamp(Settings.TwilightCrossfadeSeconds, 10, 60)
            : Math.Clamp(Settings.UpdateIntervalMinutes, 1, 60) * 60.0;

        if ((now - _lastWallpaperWrite).TotalSeconds < requiredSeconds)
        {
            if (!inTwilight)
            {
                Renderer.ReleaseFullScene();
                WindowsThemeSync.TrimProcessMemory();
            }
            return;
        }

        await ApplyLiveAsync(force: inTwilight, animateTransition: false, fastCrossfadeFormat: inTwilight);
    }

    private void UpdateTimerCadence(bool inTwilight)
    {
        var desired = inTwilight
            ? TimeSpan.FromSeconds(Math.Clamp(Settings.TwilightCrossfadeSeconds, 10, 60))
            : TimeSpan.FromSeconds(60);
        if (_timer.Interval != desired)
            _timer.Interval = desired;
    }

    public SolarPhaseRecipe ResolveRecipe(SolarSnapshot snap)
    {
        ArgumentNullException.ThrowIfNull(snap);
        if (!Settings.SmoothInterpolation || Settings.ScheduleMode == ScheduleMode.ManualPhase || snap.PrimaryPhase == snap.SecondaryPhase)
        {
            var picked = snap.BlendFactor >= 0.5f ? snap.SecondaryPhase : snap.PrimaryPhase;
            return SolarPhaseCatalog.Get(picked);
        }
        return SolarPhaseCatalog.Interpolate(
            SolarPhaseCatalog.Get(snap.PrimaryPhase),
            SolarPhaseCatalog.Get(snap.SecondaryPhase),
            snap.BlendFactor);
    }

    public string ResolveAccentHex(SolarPhaseRecipe recipe, string? adaptiveExtractedHex = null)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        return Settings.AccentStyle switch
        {
            AccentStyle.InsiderEmerald => recipe.EmeraldAccentHex,
            AccentStyle.SkyAndHorizon => recipe.SkyAccentHex,
            _ => !string.IsNullOrWhiteSpace(adaptiveExtractedHex) ? adaptiveExtractedHex : recipe.SkyAccentHex
        };
    }

    private string ResolveFallbackAccentHex(SolarPhaseRecipe recipe) =>
        Settings.AccentStyle == AccentStyle.InsiderEmerald ? recipe.EmeraldAccentHex : recipe.SkyAccentHex;

    public void CancelActiveTransition()
    {
        try
        {
            _transitionCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public async Task ApplyLiveAsync(bool force = false, bool animateTransition = false, bool fastCrossfadeFormat = false)
    {
        CancelActiveTransition();
        var snap = SolarCalculator.Evaluate(DateTimeOffset.Now, Settings);
        var recipe = ResolveRecipe(snap);
        await ApplyWithOptionalCrossfadeAsync(snap, recipe, isScrubbed: false, force: force, animateTransition: animateTransition, fastFormat: fastCrossfadeFormat);
    }

    public async Task ApplyCustomTimeAsync(DateTimeOffset customLocalTime, bool animateTransition = true)
    {
        CancelActiveTransition();
        var temp = CloneForSolarEval();
        var snap = SolarCalculator.Evaluate(customLocalTime, temp);
        var recipe = ResolveRecipe(snap);
        await ApplyWithOptionalCrossfadeAsync(snap, recipe, isScrubbed: true, force: true, animateTransition: animateTransition, fastFormat: false);
    }

    public async Task ApplyPhaseAsync(SolarPhaseId phaseId, bool setManualMode, bool animateTransition = true)
    {
        CancelActiveTransition();
        if (setManualMode)
        {
            Settings.ScheduleMode = ScheduleMode.ManualPhase;
            Settings.ManualPhase = phaseId;
            Settings.Save();
        }
        var snap = SolarCalculator.Evaluate(DateTimeOffset.Now, Settings) with
        {
            PrimaryPhase = phaseId,
            SecondaryPhase = phaseId,
            BlendFactor = 0f,
            RecommendedLightMode = SolarPhaseCatalog.Get(phaseId).IsLightMode
        };
        var recipe = SolarPhaseCatalog.Get(phaseId);
        await ApplyWithOptionalCrossfadeAsync(snap, recipe, isScrubbed: !setManualMode, force: true, animateTransition: animateTransition, fastFormat: false);
    }

    public async Task PlayDuskDesktopCrossfadeAsync(bool returnToLiveAfter = false)
    {
        CancelActiveTransition();
        using var cts = new CancellationTokenSource();
        _transitionCts = cts;
        IsTransitionPlaying = true;

        try
        {
            var now = DateTimeOffset.Now;
            var (_, _, sunset, _) = SolarCalculator.FindDayEvents(now, Settings.Latitude, Settings.Longitude);
            var anchor = sunset ?? new DateTimeOffset(now.Date.AddHours(17.0), now.Offset);
            var startT = anchor.AddMinutes(-70);
            var endT = anchor.AddMinutes(75);
            const int steps = 16;

            StatusMessage?.Invoke("Playing Apple-style Dusk crossfade across desktop...");
            var temp = CloneForSolarEval();

            for (int i = 0; i <= steps; i++)
            {
                if (cts.Token.IsCancellationRequested) break;
                double frac = i / (double)steps;
                var simTime = startT.AddMinutes((endT - startT).TotalMinutes * frac);
                var snap = SolarCalculator.Evaluate(simTime, temp);
                var recipe = ResolveRecipe(snap);

                bool isLast = i == steps;
                bool updateAccent = i == 0 || i % 3 == 0 || isLast;
                await ApplySingleFrameAsync(snap, recipe, isScrubbed: true, force: true, fastFormat: !isLast, allowAccentUpdate: updateAccent, ct: cts.Token);

                if (!isLast)
                    await Task.Delay(950, cts.Token);
            }

            if (!cts.Token.IsCancellationRequested && returnToLiveAfter)
            {
                await Task.Delay(1200, cts.Token);
                await ApplyLiveAsync(force: true, animateTransition: false);
            }
            else if (!cts.Token.IsCancellationRequested)
            {
                StatusMessage?.Invoke("Dusk crossfade complete · Click 'Resume Live' anytime to return to current sun time");
                if (Settings.WindowsToastsEnabled)
                {
                    ToastRequested?.Invoke(
                        ToastRequest.Info(
                            "Dusk Crossfade Complete",
                            "Desktop is holding at Deep Night. Click Resume Live anytime to return to live sun time.")
                        .WithAttribution(WindowsToastService.AppDisplayName)
                        .WithAction("Resume Live", "resume_live")
                        .WithAction("Open Control Panel", "open")
                        .WithTag("dusk-demo")
                        .WithGroup("ihd")
                        .WithSilent(true));
                }
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage?.Invoke("Crossfade stopped");
        }
        finally
        {
            if (ReferenceEquals(_transitionCts, cts))
                _transitionCts = null;
            IsTransitionPlaying = false;
        }
    }

    private async Task ApplyWithOptionalCrossfadeAsync(
        SolarSnapshot snap,
        SolarPhaseRecipe targetRecipe,
        bool isScrubbed,
        bool force,
        bool animateTransition,
        bool fastFormat)
    {
        bool shouldSweep = animateTransition
                        && Settings.AnimatedPhaseTransitions
                        && _lastRenderedRecipe is not null
                        && RecipesDifferSignificantly(_lastRenderedRecipe, targetRecipe);

        if (!shouldSweep)
        {
            await ApplySingleFrameAsync(snap, targetRecipe, isScrubbed, force, fastFormat, allowAccentUpdate: true, CancellationToken.None);
            return;
        }

        using var cts = new CancellationTokenSource();
        _transitionCts = cts;
        IsTransitionPlaying = true;
        var startRecipe = _lastRenderedRecipe!;

        try
        {
            const int steps = 5;
            StatusMessage?.Invoke($"Crossfading to {targetRecipe.DisplayName}...");

            for (int i = 1; i <= steps; i++)
            {
                if (cts.Token.IsCancellationRequested) return;
                float u = i / (float)steps;
                float eased = u * u * (3f - 2f * u);
                bool isLast = i == steps;
                var frameRecipe = isLast ? targetRecipe : SolarPhaseCatalog.Interpolate(startRecipe, targetRecipe, eased);
                bool updateAccent = i == 3 || isLast;
                await ApplySingleFrameAsync(snap, frameRecipe, isScrubbed, force: true, fastFormat: !isLast, allowAccentUpdate: updateAccent, ct: cts.Token);
                if (!isLast)
                    await Task.Delay(650, cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_transitionCts, cts))
                _transitionCts = null;
            IsTransitionPlaying = false;
        }
    }

    private async Task ApplySingleFrameAsync(
        SolarSnapshot snap,
        SolarPhaseRecipe recipe,
        bool isScrubbed,
        bool force,
        bool fastFormat,
        bool allowAccentUpdate,
        CancellationToken ct)
    {
        bool effectiveLight = !Settings.LockDarkMode && snap.RecommendedLightMode;
        bool inTwilight = Settings.TwilightCrossfadeEnabled && IsInTwilightWindow(snap);

        int blendSteps = inTwilight ? 400 : 20;
        int blendBucket = (int)Math.Round(snap.BlendFactor * blendSteps);
        string sig = $"{snap.PrimaryPhase}_{snap.SecondaryPhase}_{blendBucket}_{Settings.GetGradingSignature()}_{Settings.AccentStyle}_{effectiveLight}_{Settings.SyncAccentColor}_{Settings.ApplyAccentToTaskbarAndTitlebars}_{Settings.KeepAccentedTaskbarInDaylight}";

        if (!force && sig == _lastAppliedSignature)
        {
            CurrentState = CurrentState with { Snapshot = snap, IsTwilightCrossfadeActive = inTwilight, IsPreviewScrubbed = isScrubbed };
            StateChanged?.Invoke(CurrentState);
            return;
        }

        await _applyLock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            string ext = fastFormat ? ".jpg" : ".png";
            string wpPath = Path.Combine(AppSettings.DataDir, (_useSlotA ? "active_horizon_a" : "active_horizon_b") + ext);
            _useSlotA = !_useSlotA;

            string adaptiveHex = recipe.SkyAccentHex;
            await Task.Run(() =>
            {
                adaptiveHex = Renderer.RenderAndSave(recipe, Settings, wpPath, saveJpeg: fastFormat, jpegQuality: 97);
            }, ct);

            string accentHex = ResolveAccentHex(recipe, adaptiveHex);

            WindowsThemeSync.PrepareBeforeWallpaper(Settings);
            WindowsThemeSync.SetWallpaper(wpPath);

            bool modeChanged = _lastAppliedLightMode != effectiveLight;
            bool accentShifted = AccentColorExtractor.ColorDistance(accentHex, _lastAppliedAccentHex ?? "") >= 9.0;
            bool shouldSyncTheme = allowAccentUpdate && (force && !fastFormat || modeChanged || accentShifted || _lastAppliedAccentHex is null);

            if (shouldSyncTheme)
            {
                WindowsThemeSync.ApplyWindowsThemeState(accentHex, snap.RecommendedLightMode, Settings, forceAccentBroadcast: force && !fastFormat);
                _lastAppliedAccentHex = accentHex;
                _lastAppliedLightMode = effectiveLight;
            }

            _lastWallpaperWrite = DateTimeOffset.Now;
            _lastAppliedSignature = sig;
            _lastRenderedRecipe = recipe;

            UpdateTimerCadence(inTwilight);
            if (!inTwilight && !IsTransitionPlaying)
            {
                Renderer.ReleaseFullScene();
                WindowsThemeSync.TrimProcessMemory();
            }

            CurrentState = new ActiveHorizonState(
                snap, recipe, accentHex, effectiveLight, inTwilight, _lastWallpaperWrite, isScrubbed);
            StateChanged?.Invoke(CurrentState);

            string twTag = inTwilight ? " · Twilight Crossfade" : "";
            string accentLabel = Settings.AccentStyle == AccentStyle.WindowsNativeAuto ? "Win Auto" : accentHex;
            StatusMessage?.Invoke($"Applied {recipe.DisplayName} ({accentLabel}, {(effectiveLight ? "Light" : "Dark")}){twTag}");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Error("Failed to apply Horizon frame.", ex);
            StatusMessage?.Invoke($"Update failed: {ex.Message}");
        }
        finally
        {
            _applyLock.Release();
        }
    }

    private static bool RecipesDifferSignificantly(SolarPhaseRecipe a, SolarPhaseRecipe b)
    {
        float dSky = MathF.Abs(a.SkyHorizon.R - b.SkyHorizon.R)
                   + MathF.Abs(a.SkyHorizon.G - b.SkyHorizon.G)
                   + MathF.Abs(a.SkyHorizon.B - b.SkyHorizon.B);
        float dRib = MathF.Abs(a.RibbonDayMix - b.RibbonDayMix);
        return dSky > 0.25f || dRib > 0.16f;
    }

    private AppSettings CloneForSolarEval() => new()
    {
        ScheduleMode = Settings.ScheduleMode == ScheduleMode.ManualPhase ? ScheduleMode.AutoSolar : Settings.ScheduleMode,
        Latitude = Settings.Latitude,
        Longitude = Settings.Longitude,
        FixedSunriseHour = Settings.FixedSunriseHour,
        FixedSunsetHour = Settings.FixedSunsetHour,
        SmoothInterpolation = Settings.SmoothInterpolation,
        GradingPreset = Settings.GradingPreset,
        Vibrance = Settings.Vibrance,
        OledDepth = Settings.OledDepth,
        HorizonGlow = Settings.HorizonGlow,
        LockDarkMode = Settings.LockDarkMode,
        SyncAppsTheme = Settings.SyncAppsTheme,
        SyncSystemTheme = Settings.SyncSystemTheme,
        SyncAccentColor = Settings.SyncAccentColor,
        AccentStyle = Settings.AccentStyle,
        ApplyAccentToTaskbarAndTitlebars = Settings.ApplyAccentToTaskbarAndTitlebars,
        KeepAccentedTaskbarInDaylight = Settings.KeepAccentedTaskbarInDaylight
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelActiveTransition();
        _timer.Stop();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.TimeChanged -= OnTimeChanged;
        _applyLock.Dispose();
    }
}
