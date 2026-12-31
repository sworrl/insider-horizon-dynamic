using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using InsiderHorizonDynamic.Engine;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.UI;

public partial class MainWindow : Window
{
    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint ExtractIconExW(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr hIcon);

    private readonly HorizonService _service;
    private readonly DispatcherTimer _previewDebounce;
    private readonly List<Button> _phaseButtons = [];
    private CancellationTokenSource? _previewPlaybackCts;
    private bool _suppressEvents = true;
    private bool _allowClose;
    private bool _isScrubbing;
    private SolarPhaseRecipe _previewRecipe;
    private SolarSnapshot _previewSnapshot;
    private string _previewAccentHex;
    private int _renderGeneration;

    public MainWindow(HorizonService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        InitializeComponent();
        _service = service;
        _previewSnapshot = service.CurrentState.Snapshot;
        _previewRecipe = service.CurrentState.EffectiveRecipe;
        _previewAccentHex = service.CurrentState.EffectiveAccentHex;

        _previewDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _previewDebounce.Tick += (_, _) =>
        {
            _previewDebounce.Stop();
            RenderPreviewAsync(_previewRecipe, _previewSnapshot, crossfadeMs: 260);
        };

        BuildPhasePills();
        LoadSettingsToUi();

        _service.StateChanged += OnServiceStateChanged;
        _service.StatusMessage += OnServiceStatusMessage;

        SourceInitialized += (_, _) =>
        {
            ApplyDarkWindowChrome();
            TrySetWindowIcon();
        };
        Loaded += (_, _) => SyncPreviewFromState(_service.CurrentState);
    }

    public void ForceClose()
    {
        StopPreviewPlayback();
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!_allowClose)
        {
            StopPreviewPlayback();
            e.Cancel = true;
            Hide();
            // Free preview bitmaps & caches while hidden in the tray
            PreviewImageFront.Source = null;
            PreviewImageBack.Source = null;
            _service.Renderer.ReleasePreviewScene();
            WindowsThemeSync.TrimProcessMemory();
            return;
        }
        StopPreviewPlayback();
        _service.StateChanged -= OnServiceStateChanged;
        _service.StatusMessage -= OnServiceStatusMessage;
        base.OnClosing(e);
    }

    private void OnServiceStatusMessage(string msg) =>
        Dispatcher.BeginInvoke(() => StatusFooter.Text = msg);

    private void TrySetWindowIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return;

            IntPtr[] largeIcons = new IntPtr[1];
            uint count = ExtractIconExW(exe, 0, largeIcons, null, 1);
            if (count > 0 && largeIcons[0] != IntPtr.Zero)
            {
                try
                {
                    Icon = Imaging.CreateBitmapSourceFromHIcon(
                        largeIcons[0],
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                }
                finally
                {
                    DestroyIcon(largeIcons[0]);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ExternalException)
        {
            AppLog.Warn("Failed to load embedded window icon.", ex);
        }
    }

    private void ApplyDarkWindowChrome()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int useDark = 1;
            _ = DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int));
            int round = 2;
            _ = DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
        }
        catch (ExternalException ex)
        {
            AppLog.Warn("Failed to apply DWM dark window attributes.", ex);
        }
    }

    private void BuildPhasePills()
    {
        PhasePillsGrid.Children.Clear();
        _phaseButtons.Clear();

        foreach (var phase in SolarPhaseCatalog.All)
        {
            var pid = phase.Id;
            var dot = new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(phase.SkyAccentHex)),
                Margin = new Thickness(0, 0, 5, 0)
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(dot);
            sp.Children.Add(new TextBlock { Text = phase.ShortLabel, FontSize = 11.5 });

            var btn = new Button
            {
                Content = sp,
                Tag = pid,
                Margin = new Thickness(3),
                Padding = new Thickness(6, 5, 6, 5),
                Style = (Style)FindResource("SecondaryButton")
            };
            btn.Click += (_, _) => OnPhasePillClicked(pid);
            _phaseButtons.Add(btn);
            PhasePillsGrid.Children.Add(btn);
        }
    }

    private void LoadSettingsToUi()
    {
        _suppressEvents = true;
        var s = _service.Settings;

        SelectComboByTag(PresetCombo, s.GradingPreset.ToString());
        VibranceSlider.Value = Math.Round(s.Vibrance * 100);
        OledSlider.Value = Math.Round(s.OledDepth * 100);
        GlowSlider.Value = Math.Round(s.HorizonGlow * 100);
        UpdateSliderLabels();

        LockDarkCheck.IsChecked = s.LockDarkMode;
        SyncAppsCheck.IsChecked = s.SyncAppsTheme;
        SyncSystemCheck.IsChecked = s.SyncSystemTheme;
        SyncAccentCheck.IsChecked = s.SyncAccentColor;
        TaskbarAccentCheck.IsChecked = s.ApplyAccentToTaskbarAndTitlebars;
        KeepTaskbarAccentCheck.IsChecked = s.KeepAccentedTaskbarInDaylight;
        SelectComboByTag(AccentStyleCombo, s.AccentStyle.ToString());
        AutostartCheck.IsChecked = WindowsThemeSync.IsAutostartEnabled();

        TwilightCrossfadeCheck.IsChecked = s.TwilightCrossfadeEnabled;
        AnimatedJumpCheck.IsChecked = s.AnimatedPhaseTransitions;
        SmoothBlendCheck.IsChecked = s.SmoothInterpolation;
        SelectComboByTag(TwilightCadenceCombo, s.TwilightCrossfadeSeconds.ToString(CultureInfo.InvariantCulture));
        SelectComboByTag(ScheduleModeCombo, s.ScheduleMode.ToString());
        LatBox.Text = s.Latitude.ToString("F4", CultureInfo.InvariantCulture);
        LonBox.Text = s.Longitude.ToString("F4", CultureInfo.InvariantCulture);
        LocationLabelText.Text = $"Location: {s.LocationLabel}";
        FixedSunriseBox.Text = s.FixedSunriseHour.ToString("F1", CultureInfo.InvariantCulture);
        FixedSunsetBox.Text = s.FixedSunsetHour.ToString("F1", CultureInfo.InvariantCulture);
        IntervalBox.Text = s.UpdateIntervalMinutes.ToString(CultureInfo.InvariantCulture);
        FixedHoursPanel.Visibility = s.ScheduleMode == ScheduleMode.FixedSchedule ? Visibility.Visible : Visibility.Collapsed;

        _suppressEvents = false;
    }

    private void OnServiceStateChanged(ActiveHorizonState state)
    {
        Dispatcher.BeginInvoke(() =>
        {
            LoadSettingsToUi();
            LiveDuskDesktopBtn.Content = _service.IsTransitionPlaying ? "Stop Desktop Fade" : "Live Desktop Dusk Fade";
            if (!_isScrubbing || _service.IsTransitionPlaying)
                SyncPreviewFromState(state);
        });
    }

    private void SyncPreviewFromState(ActiveHorizonState state)
    {
        _suppressEvents = true;
        _previewSnapshot = state.Snapshot;
        _previewRecipe = state.EffectiveRecipe;
        _previewAccentHex = state.EffectiveAccentHex;

        int mins = (int)Math.Round(state.Snapshot.LocalTime.TimeOfDay.TotalMinutes);
        TimeScrubber.Value = Math.Clamp(mins, 0, 1439);
        ScrubberTimeLabel.Text = $"{mins / 60:D2}:{mins % 60:D2}";

        UpdateHeaderAndOverlays(state.Snapshot, state.EffectiveRecipe, state.EffectiveAccentHex);
        DrawSolarArc(state.Snapshot);
        HighlightPhasePill(state.EffectiveRecipe.Id);
        _suppressEvents = false;

        RenderPreviewAsync(state.EffectiveRecipe, state.Snapshot, crossfadeMs: 420);
    }

    private void UpdateHeaderAndOverlays(SolarSnapshot snap, SolarPhaseRecipe recipe, string accentHex)
    {
        bool effLight = !_service.Settings.LockDarkMode && snap.RecommendedLightMode;

        var accentBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accentHex));
        HeaderAccentDot.Background = accentBrush;
        PreviewAccentSwatch.Background = accentBrush;

        string accentModeSuffix = _service.Settings.AccentStyle == AccentStyle.AutoAdaptive ? "Auto " : "";
        PreviewPhaseTitle.Text = recipe.DisplayName;
        PreviewMetaText.Text = $"  ·  {(effLight ? "Light Mode" : "Dark Mode")}  ·  {accentModeSuffix}{accentHex}";
        PreviewTimeOverlay.Text = $"{snap.LocalTime:HH:mm}  ·  Sun {snap.ElevationDeg:+0.0;-0.0}°";

        bool inTw = HorizonService.IsInTwilightWindow(snap) && _service.Settings.TwilightCrossfadeEnabled;
        LiveModeBadge.Text = _service.IsTransitionPlaying ? "DUSK CROSSFADE"
                           : _isScrubbing ? "PREVIEWING"
                           : inTw ? "TWILIGHT FADE"
                           : _service.Settings.ScheduleMode switch
                           {
                               ScheduleMode.AutoSolar => "AUTO SOLAR",
                               ScheduleMode.FixedSchedule => "FIXED SCHEDULE",
                               _ => "MANUAL PHASE"
                           };
        LiveSunReadout.Text = $"Sun {snap.ElevationDeg:+0.0;-0.0}°";

        string sr = snap.Sunrise?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "--:--";
        string sn = snap.SolarNoon?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "--:--";
        string ss = snap.Sunset?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "--:--";
        SunTimesText.Text = $"Sunrise {sr}  ·  Noon {sn}  ·  Sunset {ss}";
    }

    private void HighlightPhasePill(SolarPhaseId activeId)
    {
        foreach (var btn in _phaseButtons)
        {
            bool match = btn.Tag is SolarPhaseId id && id == activeId;
            btn.BorderBrush = match
                ? new SolidColorBrush(Color.FromRgb(0, 212, 155))
                : (Brush)FindResource("ControlBorder");
            btn.Background = match
                ? new SolidColorBrush(Color.FromRgb(22, 48, 44))
                : (Brush)FindResource("ControlBg");
        }
    }

    private void RenderPreviewAsync(SolarPhaseRecipe recipe, SolarSnapshot snap, int crossfadeMs = 380)
    {
        int gen = Interlocked.Increment(ref _renderGeneration);
        var settingsCopy = CloneSettingsForPreview();

        AppLog.FireAndForget(Task.Run(() =>
        {
            var (frame, extractedHex) = _service.Renderer.RenderFrameWithAccent(recipe, settingsCopy, preview: true);
            // Zero-copy BitmapSource straight from BGR24 buffer (no PNG encode/decode round-trip)
            var bs = HorizonRenderer.ToBitmapSource(frame);
            string resolvedAccent = _service.ResolveAccentHex(recipe, extractedHex);

            if (gen == Volatile.Read(ref _renderGeneration))
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _previewAccentHex = resolvedAccent;
                    UpdateHeaderAndOverlays(snap, recipe, resolvedAccent);

                    if (PreviewImageFront.Source is not null && crossfadeMs > 0)
                    {
                        PreviewImageBack.Source = PreviewImageFront.Source;
                        PreviewImageFront.BeginAnimation(OpacityProperty, null);
                        PreviewImageFront.Opacity = 0.0;
                        PreviewImageFront.Source = bs;
                        var anim = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(crossfadeMs))
                        {
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
                        };
                        PreviewImageFront.BeginAnimation(OpacityProperty, anim);
                    }
                    else
                    {
                        PreviewImageFront.Opacity = 1.0;
                        PreviewImageFront.Source = bs;
                    }
                });
            }
        }), "MainWindow.RenderPreview", OnServiceStatusMessage);
    }

    private AppSettings CloneSettingsForPreview() => new()
    {
        GradingPreset = _service.Settings.GradingPreset,
        Vibrance = _service.Settings.Vibrance,
        OledDepth = _service.Settings.OledDepth,
        HorizonGlow = _service.Settings.HorizonGlow,
        AccentStyle = _service.Settings.AccentStyle
    };

    private void DrawSolarArc(SolarSnapshot snap)
    {
        SolarArcCanvas.Children.Clear();
        double w = SolarArcCanvas.ActualWidth;
        double h = SolarArcCanvas.ActualHeight;
        if (w < 40 || h < 20) return;

        double horizonY = h * 0.56;
        SolarArcCanvas.Children.Add(new Line
        {
            X1 = 0, Y1 = horizonY, X2 = w, Y2 = horizonY,
            Stroke = new SolidColorBrush(Color.FromArgb(80, 140, 165, 195)),
            StrokeThickness = 1,
            StrokeDashArray = [4, 4]
        });

        if (snap.Sunset.HasValue)
        {
            double ssFrac = snap.Sunset.Value.TimeOfDay.TotalHours / 24.0;
            double bandW = w * (2.2 / 24.0);
            var duskBand = new Rectangle
            {
                Width = bandW,
                Height = h,
                Fill = new SolidColorBrush(Color.FromArgb(26, 255, 118, 72))
            };
            Canvas.SetLeft(duskBand, Math.Clamp(ssFrac * w - bandW * 0.5, 0, Math.Max(0, w - bandW)));
            SolarArcCanvas.Children.Add(duskBand);
        }

        var poly = new Polyline
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0, 196, 140)),
            StrokeThickness = 2
        };

        var dayStart = new DateTimeOffset(snap.LocalTime.Date, snap.LocalTime.Offset);
        double maxAbs = Math.Max(30.0, Math.Abs(snap.NoonElevationDeg) + 12.0);
        for (int i = 0; i <= 72; i++)
        {
            double frac = i / 72.0;
            var t = dayStart.AddHours(frac * 24.0);
            double elev = SolarCalculator.ComputeSunPosition(t, _service.Settings.Latitude, _service.Settings.Longitude).ElevationDeg;
            double x = frac * w;
            double y = Math.Clamp(horizonY - (elev / maxAbs) * (h * 0.42), 4, h - 4);
            poly.Points.Add(new Point(x, y));
        }
        SolarArcCanvas.Children.Add(poly);

        double curFrac = snap.LocalTime.TimeOfDay.TotalHours / 24.0;
        double cx = curFrac * w;
        double cy = Math.Clamp(horizonY - (snap.ElevationDeg / maxAbs) * (h * 0.42), 4, h - 4);

        Color dotColor = snap.ElevationDeg >= 4.0
            ? Color.FromRgb(255, 206, 94)
            : snap.ElevationDeg >= -6.0
                ? Color.FromRgb(255, 128, 86)
                : Color.FromRgb(120, 184, 255);

        var dot = new Ellipse
        {
            Width = 10, Height = 10,
            Fill = new SolidColorBrush(dotColor),
            Stroke = Brushes.White,
            StrokeThickness = 1.5
        };
        Canvas.SetLeft(dot, cx - 5);
        Canvas.SetTop(dot, cy - 5);
        SolarArcCanvas.Children.Add(dot);
    }

    private void OnSolarCanvasSizeChanged(object sender, SizeChangedEventArgs e) => DrawSolarArc(_previewSnapshot);

    private void OnTimeScrubberChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || !IsLoaded) return;
        StopPreviewPlayback();
        _isScrubbing = true;
        int mins = (int)Math.Round(TimeScrubber.Value);
        ScrubberTimeLabel.Text = $"{mins / 60:D2}:{mins % 60:D2}";
        UpdateScrubbedTime(mins, immediateRender: false);
    }

    private void UpdateScrubbedTime(int totalMinutes, bool immediateRender, int crossfadeMs = 260)
    {
        var now = DateTimeOffset.Now;
        var customTime = new DateTimeOffset(now.Date, now.Offset).AddMinutes(totalMinutes);
        var tempSettings = new AppSettings
        {
            ScheduleMode = _service.Settings.ScheduleMode == ScheduleMode.ManualPhase ? ScheduleMode.AutoSolar : _service.Settings.ScheduleMode,
            Latitude = _service.Settings.Latitude,
            Longitude = _service.Settings.Longitude,
            FixedSunriseHour = _service.Settings.FixedSunriseHour,
            FixedSunsetHour = _service.Settings.FixedSunsetHour,
            SmoothInterpolation = _service.Settings.SmoothInterpolation
        };

        _previewSnapshot = SolarCalculator.Evaluate(customTime, tempSettings);
        _previewRecipe = _service.ResolveRecipe(_previewSnapshot);
        UpdateHeaderAndOverlays(_previewSnapshot, _previewRecipe, _previewAccentHex);
        DrawSolarArc(_previewSnapshot);
        HighlightPhasePill(_previewRecipe.Id);

        if (immediateRender)
        {
            RenderPreviewAsync(_previewRecipe, _previewSnapshot, crossfadeMs);
        }
        else
        {
            _previewDebounce.Stop();
            _previewDebounce.Start();
        }
    }

    private void StopPreviewPlayback()
    {
        try
        {
            _previewPlaybackCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        _previewPlaybackCts = null;
        PlayDuskBtn.Content = "Preview Dusk Crossfade";
        Play24hBtn.Content = "Preview 24h Cycle";
    }

    private void OnPlayDuskPreviewClick(object sender, RoutedEventArgs e)
    {
        if (_previewPlaybackCts is not null)
        {
            StopPreviewPlayback();
            return;
        }
        AppLog.FireAndForget(PlayDuskPreviewAsync(), "MainWindow.PlayDuskPreview", OnServiceStatusMessage);
    }

    private async Task PlayDuskPreviewAsync()
    {
        _isScrubbing = true;
        using var cts = new CancellationTokenSource();
        _previewPlaybackCts = cts;
        PlayDuskBtn.Content = "Stop Dusk Preview";

        try
        {
            var now = DateTimeOffset.Now;
            var (_, _, sunset, _) = SolarCalculator.FindDayEvents(now, _service.Settings.Latitude, _service.Settings.Longitude);
            int ssMin = sunset.HasValue ? (int)Math.Round(sunset.Value.TimeOfDay.TotalMinutes) : 17 * 60;
            int startMin = Math.Clamp(ssMin - 75, 0, 1439);
            int endMin = Math.Clamp(ssMin + 75, 0, 1439);

            StatusFooter.Text = "Playing Apple-style Dusk crossfade preview (Golden Hour -> Sunset -> Twilight -> Night)...";
            const int frames = 42;
            for (int i = 0; i <= frames; i++)
            {
                if (cts.Token.IsCancellationRequested) break;
                int m = (int)Math.Round(startMin + (endMin - startMin) * (i / (double)frames));
                _suppressEvents = true;
                TimeScrubber.Value = m;
                ScrubberTimeLabel.Text = $"{m / 60:D2}:{m % 60:D2}";
                _suppressEvents = false;
                UpdateScrubbedTime(m, immediateRender: true, crossfadeMs: 280);
                await Task.Delay(320, cts.Token);
            }
            if (!cts.Token.IsCancellationRequested)
                StatusFooter.Text = "Dusk preview complete · Click 'Live Desktop Dusk Fade' to watch it on your real desktop";
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_previewPlaybackCts, cts))
                _previewPlaybackCts = null;
            PlayDuskBtn.Content = "Preview Dusk Crossfade";
            Play24hBtn.Content = "Preview 24h Cycle";
        }
    }

    private void OnPlay24hPreviewClick(object sender, RoutedEventArgs e)
    {
        if (_previewPlaybackCts is not null)
        {
            StopPreviewPlayback();
            return;
        }
        AppLog.FireAndForget(Play24hPreviewAsync(), "MainWindow.Play24hPreview", OnServiceStatusMessage);
    }

    private async Task Play24hPreviewAsync()
    {
        _isScrubbing = true;
        using var cts = new CancellationTokenSource();
        _previewPlaybackCts = cts;
        Play24hBtn.Content = "Stop 24h Preview";

        try
        {
            StatusFooter.Text = "Playing 24-hour solar cycle preview...";
            for (int m = 0; m < 1440; m += 20)
            {
                if (cts.Token.IsCancellationRequested) break;
                _suppressEvents = true;
                TimeScrubber.Value = m;
                ScrubberTimeLabel.Text = $"{m / 60:D2}:{m % 60:D2}";
                _suppressEvents = false;
                UpdateScrubbedTime(m, immediateRender: true, crossfadeMs: 240);
                await Task.Delay(260, cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_previewPlaybackCts, cts))
                _previewPlaybackCts = null;
            PlayDuskBtn.Content = "Preview Dusk Crossfade";
            Play24hBtn.Content = "Preview 24h Cycle";
        }
    }

    private void OnPlayLiveDuskDesktopClick(object sender, RoutedEventArgs e)
    {
        StopPreviewPlayback();
        if (_service.IsTransitionPlaying)
        {
            _service.CancelActiveTransition();
            LiveDuskDesktopBtn.Content = "Live Desktop Dusk Fade";
            return;
        }

        LiveDuskDesktopBtn.Content = "Stop Desktop Fade";
        AppLog.FireAndForget(RunLiveDuskDesktopAsync(), "MainWindow.LiveDuskDesktop", OnServiceStatusMessage);
    }

    private async Task RunLiveDuskDesktopAsync()
    {
        try
        {
            await _service.PlayDuskDesktopCrossfadeAsync(returnToLiveAfter: false);
        }
        finally
        {
            LiveDuskDesktopBtn.Content = "Live Desktop Dusk Fade";
        }
    }

    private void OnPhasePillClicked(SolarPhaseId pid)
    {
        StopPreviewPlayback();
        _isScrubbing = true;
        _previewRecipe = SolarPhaseCatalog.Get(pid);
        _previewSnapshot = _previewSnapshot with
        {
            PrimaryPhase = pid,
            SecondaryPhase = pid,
            BlendFactor = 0f,
            RecommendedLightMode = _previewRecipe.IsLightMode
        };
        HighlightPhasePill(pid);
        RenderPreviewAsync(_previewRecipe, _previewSnapshot, crossfadeMs: 420);
        StatusFooter.Text = $"Previewing {_previewRecipe.DisplayName} · Click 'Apply to Desktop' to crossfade live";
    }

    private void OnApplyNowClick(object sender, RoutedEventArgs e)
    {
        StopPreviewPlayback();
        Task work = _isScrubbing
            ? (_previewSnapshot.PrimaryPhase == _previewSnapshot.SecondaryPhase && _previewSnapshot.BlendFactor == 0f
                ? _service.ApplyPhaseAsync(_previewRecipe.Id, setManualMode: false, animateTransition: true)
                : _service.ApplyCustomTimeAsync(_previewSnapshot.LocalTime, animateTransition: true))
            : _service.ApplyLiveAsync(force: true, animateTransition: true);
        AppLog.FireAndForget(work, "MainWindow.ApplyNow", OnServiceStatusMessage);
    }

    private void OnResumeLiveClick(object sender, RoutedEventArgs e)
    {
        StopPreviewPlayback();
        _service.CancelActiveTransition();
        _isScrubbing = false;
        if (_service.Settings.ScheduleMode == ScheduleMode.ManualPhase)
        {
            _service.Settings.ScheduleMode = ScheduleMode.AutoSolar;
            _service.Settings.Save();
        }
        AppLog.FireAndForget(ResumeLiveAsync(), "MainWindow.ResumeLive", OnServiceStatusMessage);
    }

    private async Task ResumeLiveAsync()
    {
        await _service.ApplyLiveAsync(force: true, animateTransition: true);
        SyncPreviewFromState(_service.CurrentState);
    }

    private void OnGradingControlChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || !IsLoaded) return;
        if (PresetCombo.SelectedItem is ComboBoxItem ci && Enum.TryParse<GradingPreset>(ci.Tag?.ToString(), out var preset))
        {
            _service.Settings.GradingPreset = preset;
            _service.Settings.Save();
            RenderPreviewAsync(_previewRecipe, _previewSnapshot, crossfadeMs: 320);
        }
    }

    private void OnGradingSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || !IsLoaded) return;
        _service.Settings.Vibrance = VibranceSlider.Value / 100.0;
        _service.Settings.OledDepth = OledSlider.Value / 100.0;
        _service.Settings.HorizonGlow = GlowSlider.Value / 100.0;
        UpdateSliderLabels();
        _service.Settings.Save();
        _previewDebounce.Stop();
        _previewDebounce.Start();
    }

    private void UpdateSliderLabels()
    {
        VibranceValText.Text = $"{Math.Round(VibranceSlider.Value)}%";
        OledValText.Text = $"{Math.Round(OledSlider.Value)}%";
        GlowValText.Text = $"{Math.Round(GlowSlider.Value)}%";
    }

    private void OnResetGradingClick(object sender, RoutedEventArgs e)
    {
        _service.Settings.GradingPreset = GradingPreset.VividOled;
        _service.Settings.Vibrance = 1.0;
        _service.Settings.OledDepth = 1.0;
        _service.Settings.HorizonGlow = 1.0;
        _service.Settings.Save();
        LoadSettingsToUi();
        RenderPreviewAsync(_previewRecipe, _previewSnapshot, crossfadeMs: 320);
        if (!_isScrubbing)
            AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: false), "MainWindow.ResetGrading", OnServiceStatusMessage);
    }

    private void OnSyncSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || !IsLoaded) return;
        var s = _service.Settings;
        s.LockDarkMode = LockDarkCheck.IsChecked == true;
        s.SyncAppsTheme = SyncAppsCheck.IsChecked == true;
        s.SyncSystemTheme = SyncSystemCheck.IsChecked == true;
        s.SyncAccentColor = SyncAccentCheck.IsChecked == true;
        s.ApplyAccentToTaskbarAndTitlebars = TaskbarAccentCheck.IsChecked == true;
        s.KeepAccentedTaskbarInDaylight = KeepTaskbarAccentCheck.IsChecked == true;
        if (AccentStyleCombo.SelectedItem is ComboBoxItem ci && Enum.TryParse<AccentStyle>(ci.Tag?.ToString(), out var st))
            s.AccentStyle = st;
        s.Save();

        RenderPreviewAsync(_previewRecipe, _previewSnapshot, crossfadeMs: 180);
        AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: false), "MainWindow.SyncSetting", OnServiceStatusMessage);
    }

    private void OnAutostartToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || !IsLoaded) return;
        WindowsThemeSync.SetAutostart(AutostartCheck.IsChecked == true);
        StatusFooter.Text = AutostartCheck.IsChecked == true
            ? "Enabled startup in Windows Run registry"
            : "Disabled startup with Windows";
    }

    private void OnScheduleSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || !IsLoaded) return;
        var s = _service.Settings;
        s.TwilightCrossfadeEnabled = TwilightCrossfadeCheck.IsChecked == true;
        s.AnimatedPhaseTransitions = AnimatedJumpCheck.IsChecked == true;
        s.SmoothInterpolation = SmoothBlendCheck.IsChecked == true;
        if (TwilightCadenceCombo.SelectedItem is ComboBoxItem tw && int.TryParse(tw.Tag?.ToString(), out int secs))
            s.TwilightCrossfadeSeconds = Math.Clamp(secs, 10, 60);
        if (ScheduleModeCombo.SelectedItem is ComboBoxItem ci && Enum.TryParse<ScheduleMode>(ci.Tag?.ToString(), out var mode))
            s.ScheduleMode = mode;
        s.Save();
        FixedHoursPanel.Visibility = s.ScheduleMode == ScheduleMode.FixedSchedule ? Visibility.Visible : Visibility.Collapsed;
        _isScrubbing = false;
        AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: false), "MainWindow.ScheduleSetting", OnServiceStatusMessage);
    }

    private void OnDetectLocationClick(object sender, RoutedEventArgs e)
    {
        StatusFooter.Text = "Detecting coordinates...";
        AppLog.FireAndForget(DetectLocationAsync(), "MainWindow.DetectLocation", OnServiceStatusMessage);
    }

    private async Task DetectLocationAsync()
    {
        var loc = await LocationDetector.DetectAsync();
        _service.Settings.Latitude = Math.Round(loc.Latitude, 4);
        _service.Settings.Longitude = Math.Round(loc.Longitude, 4);
        _service.Settings.LocationLabel = loc.Label;
        _service.Settings.LocationInitialized = true;
        _service.Settings.Save();
        LoadSettingsToUi();
        _isScrubbing = false;
        await _service.ApplyLiveAsync(force: true, animateTransition: false);
        StatusFooter.Text = $"Location updated: {loc.Label} ({_service.Settings.Latitude:F2}, {_service.Settings.Longitude:F2})";
    }

    private void OnSaveLocationClick(object sender, RoutedEventArgs e)
    {
        var s = _service.Settings;
        if (double.TryParse(LatBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat))
            s.Latitude = Math.Clamp(lat, -89.9, 89.9);
        if (double.TryParse(LonBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
            s.Longitude = Math.Clamp(lon, -180, 180);
        if (double.TryParse(FixedSunriseBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double sr))
            s.FixedSunriseHour = Math.Clamp(sr, 3, 11);
        if (double.TryParse(FixedSunsetBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double ss))
            s.FixedSunsetHour = Math.Clamp(ss, 13, 23);
        if (int.TryParse(IntervalBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iv))
            s.UpdateIntervalMinutes = Math.Clamp(iv, 1, 60);

        s.LocationLabel = $"Custom ({s.Latitude:F2}, {s.Longitude:F2})";
        s.LocationInitialized = true;
        s.Save();
        LoadSettingsToUi();
        _isScrubbing = false;
        AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: false), "MainWindow.SaveLocation", OnServiceStatusMessage);
    }

    private void OnInstallStoreThemesClick(object sender, RoutedEventArgs e)
    {
        StatusFooter.Text = "Checking and installing official Microsoft Store Horizon themes via winget...";
        AppLog.FireAndForget(InstallStoreThemesAsync(), "MainWindow.InstallStoreThemes", OnServiceStatusMessage);
    }

    private async Task InstallStoreThemesAsync()
    {
        var (okD, okN, summary) = await Task.Run(() => StoreThemeInstaller.EnsureInstalledAndExtracted(allowNetworkInstall: true, AppLog.Info));
        if (!okD || !okN)
            StoreThemeInstaller.OpenMicrosoftStoreFallback(!okD, !okN);
        StatusFooter.Text = summary;
    }

    private void OnExportThemesClick(object sender, RoutedEventArgs e)
    {
        StatusFooter.Text = "Exporting 5K enhanced Windows .theme files...";
        AppLog.FireAndForget(ExportThemesAsync(), "MainWindow.ExportThemes", OnServiceStatusMessage);
    }

    private async Task ExportThemesAsync()
    {
        var files = await Task.Run(() => ThemeExporter.ExportWindowsThemes(_service.Renderer, _service.Settings));
        StatusFooter.Text = $"Exported {files.Count} Windows .theme files to LocalAppData\\Microsoft\\Windows\\Themes\\InsiderHorizonEnhanced";
    }

    private void OnRestoreOriginalClick(object sender, RoutedEventArgs e)
    {
        bool ok = WindowsThemeSync.RestoreOriginalBackup();
        StatusFooter.Text = ok
            ? "Restored original Windows wallpaper, accent, and Light/Dark settings from backup"
            : "No original backup file found yet";
    }

    private static void SelectComboByTag(ComboBox cb, string tag)
    {
        foreach (ComboBoxItem item in cb.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                cb.SelectedItem = item;
                return;
            }
        }
    }
}
