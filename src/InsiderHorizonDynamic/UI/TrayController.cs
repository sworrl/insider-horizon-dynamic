using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using InsiderHorizonDynamic.Engine;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.UI;

public sealed class TrayController : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly HorizonService _service;
    private readonly Action _openWindow;
    private readonly Action _exitApp;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private Icon? _currentIcon;

    private readonly ToolStripMenuItem _headerItem;
    private readonly ToolStripMenuItem _lockDarkItem;
    private readonly ToolStripMenuItem _syncAccentItem;
    private readonly ToolStripMenuItem _keepTaskbarAccentItem;
    private readonly ToolStripMenuItem _twilightCrossfadeItem;
    private readonly ToolStripMenuItem _autostartItem;
    private readonly ToolStripMenuItem _modeAutoItem;
    private readonly ToolStripMenuItem _modeFixedItem;
    private readonly Dictionary<SolarPhaseId, ToolStripMenuItem> _manualPhaseItems = new();
    private readonly Dictionary<GradingPreset, ToolStripMenuItem> _presetItems = new();
    private readonly Dictionary<AccentStyle, ToolStripMenuItem> _accentStyleItems = new();

    public TrayController(HorizonService service, Action openWindow, Action exitApp)
    {
        _service = service;
        _openWindow = openWindow;
        _exitApp = exitApp;

        _menu = new ContextMenuStrip { Renderer = new DarkMenuRenderer() };

        _headerItem = new ToolStripMenuItem("Insider Horizon Dynamic") { Enabled = false };
        _menu.Items.Add(_headerItem);

        var openItem = new ToolStripMenuItem("Open Control Panel", null, (_, _) => _openWindow())
        {
            Font = new Font("Segoe UI", 9f, FontStyle.Bold)
        };
        _menu.Items.Add(openItem);

        var duskDemoItem = new ToolStripMenuItem("Play Dusk Crossfade (Live Desktop)", null, async (_, _) =>
        {
            if (_service.IsTransitionPlaying)
                _service.CancelActiveTransition();
            else
                await _service.PlayDuskDesktopCrossfadeAsync(returnToLiveAfter: false);
        });
        _menu.Items.Add(duskDemoItem);
        _menu.Items.Add(new ToolStripSeparator());

        // Quick toggles
        _twilightCrossfadeItem = new ToolStripMenuItem("Apple-Style Dusk & Dawn Crossfade", null, (_, _) =>
        {
            _service.Settings.TwilightCrossfadeEnabled = !_service.Settings.TwilightCrossfadeEnabled;
            _service.Settings.Save();
            SyncMenuChecks(_service.CurrentState);
        });
        _menu.Items.Add(_twilightCrossfadeItem);

        _lockDarkItem = new ToolStripMenuItem("Lock Dark Mode", null, async (_, _) =>
        {
            _service.Settings.LockDarkMode = !_service.Settings.LockDarkMode;
            _service.Settings.Save();
            await _service.ApplyLiveAsync(force: true, animateTransition: false);
        });
        _menu.Items.Add(_lockDarkItem);

        _syncAccentItem = new ToolStripMenuItem("Auto-Sync Windows Accent Color", null, async (_, _) =>
        {
            _service.Settings.SyncAccentColor = !_service.Settings.SyncAccentColor;
            _service.Settings.Save();
            await _service.ApplyLiveAsync(force: true, animateTransition: false);
        });
        _menu.Items.Add(_syncAccentItem);

        _keepTaskbarAccentItem = new ToolStripMenuItem("Keep Taskbar Accented in Daylight", null, async (_, _) =>
        {
            _service.Settings.KeepAccentedTaskbarInDaylight = !_service.Settings.KeepAccentedTaskbarInDaylight;
            _service.Settings.Save();
            await _service.ApplyLiveAsync(force: true, animateTransition: false);
        });
        _menu.Items.Add(_keepTaskbarAccentItem);

        var accentStyleMenu = new ToolStripMenuItem("Windows Accent Mode");
        foreach (var (style, label) in new[]
        {
            (AccentStyle.AutoAdaptive, "Auto from Wallpaper Colors (Recommended)"),
            (AccentStyle.WindowsNativeAuto, "Windows Native Auto-Colorization"),
            (AccentStyle.SkyAndHorizon, "Curated Sky & Horizon"),
            (AccentStyle.InsiderEmerald, "Curated Insider Emerald")
        })
        {
            var item = new ToolStripMenuItem(label, null, async (_, _) =>
            {
                _service.Settings.AccentStyle = style;
                _service.Settings.Save();
                await _service.ApplyLiveAsync(force: true, animateTransition: false);
            });
            _accentStyleItems[style] = item;
            accentStyleMenu.DropDownItems.Add(item);
        }
        _menu.Items.Add(accentStyleMenu);
        _menu.Items.Add(new ToolStripSeparator());

        // Schedule mode submenu
        var modeMenu = new ToolStripMenuItem("Schedule Mode");
        _modeAutoItem = new ToolStripMenuItem("Auto Solar (Sun Position)", null, async (_, _) =>
        {
            _service.Settings.ScheduleMode = ScheduleMode.AutoSolar;
            _service.Settings.Save();
            await _service.ApplyLiveAsync(force: true, animateTransition: true);
        });
        _modeFixedItem = new ToolStripMenuItem("Fixed Clock Schedule", null, async (_, _) =>
        {
            _service.Settings.ScheduleMode = ScheduleMode.FixedSchedule;
            _service.Settings.Save();
            await _service.ApplyLiveAsync(force: true, animateTransition: true);
        });
        var manualSub = new ToolStripMenuItem("Manual Phase Hold");
        foreach (var phase in SolarPhaseCatalog.All)
        {
            var pid = phase.Id;
            var pItem = new ToolStripMenuItem(phase.DisplayName, null, async (_, _) =>
            {
                await _service.ApplyPhaseAsync(pid, setManualMode: true, animateTransition: true);
            });
            _manualPhaseItems[pid] = pItem;
            manualSub.DropDownItems.Add(pItem);
        }
        modeMenu.DropDownItems.Add(_modeAutoItem);
        modeMenu.DropDownItems.Add(_modeFixedItem);
        modeMenu.DropDownItems.Add(new ToolStripSeparator());
        modeMenu.DropDownItems.Add(manualSub);
        _menu.Items.Add(modeMenu);

        // Color grading preset submenu
        var presetMenu = new ToolStripMenuItem("Color Grading Preset");
        foreach (var (preset, label) in new[]
        {
            (GradingPreset.VividOled, "Vivid OLED (Default)"),
            (GradingPreset.BalancedNatural, "Balanced Natural"),
            (GradingPreset.ElectricAurora, "Electric Aurora")
        })
        {
            var item = new ToolStripMenuItem(label, null, async (_, _) =>
            {
                _service.Settings.GradingPreset = preset;
                _service.Settings.Save();
                await _service.ApplyLiveAsync(force: true, animateTransition: false);
            });
            _presetItems[preset] = item;
            presetMenu.DropDownItems.Add(item);
        }
        _menu.Items.Add(presetMenu);
        _menu.Items.Add(new ToolStripSeparator());

        _menu.Items.Add(new ToolStripMenuItem("Refresh / Resume Live Now", null, async (_, _) =>
        {
            if (_service.Settings.ScheduleMode == ScheduleMode.ManualPhase)
            {
                _service.Settings.ScheduleMode = ScheduleMode.AutoSolar;
                _service.Settings.Save();
            }
            await _service.ApplyLiveAsync(force: true, animateTransition: true);
        }));

        _autostartItem = new ToolStripMenuItem("Start with Windows", null, (_, _) =>
        {
            bool next = !WindowsThemeSync.IsAutostartEnabled();
            WindowsThemeSync.SetAutostart(next);
            SyncMenuChecks(_service.CurrentState);
        });
        _menu.Items.Add(_autostartItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => _exitApp()));

        _notifyIcon = new NotifyIcon
        {
            Visible = true,
            ContextMenuStrip = _menu,
            Text = "Insider Horizon Dynamic"
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) _openWindow();
        };

        _service.StateChanged += OnStateChanged;
        OnStateChanged(_service.CurrentState);
    }

    private void OnStateChanged(ActiveHorizonState state)
    {
        if (System.Windows.Application.Current?.Dispatcher is { } disp)
        {
            disp.BeginInvoke(() =>
            {
                UpdateTrayIcon(state.EffectiveRecipe);
                SyncMenuChecks(state);
            });
        }
    }

    private void SyncMenuChecks(ActiveHorizonState state)
    {
        var s = _service.Settings;
        string modeShort = state.IsTwilightCrossfadeActive ? "Dusk/Dawn Crossfade" : s.ScheduleMode switch
        {
            ScheduleMode.AutoSolar => "Auto Solar",
            ScheduleMode.FixedSchedule => "Fixed",
            _ => "Manual"
        };
        _headerItem.Text = $"{state.EffectiveRecipe.DisplayName} ({state.Snapshot.ElevationDeg:+0.0;-0.0}°) · {modeShort}";

        string tip = $"Insider Horizon: {state.EffectiveRecipe.DisplayName} ({state.EffectiveAccentHex})";
        _notifyIcon.Text = tip.Length > 63 ? tip[..63] : tip;

        _twilightCrossfadeItem.Checked = s.TwilightCrossfadeEnabled;
        _lockDarkItem.Checked = s.LockDarkMode;
        _syncAccentItem.Checked = s.SyncAccentColor;
        _keepTaskbarAccentItem.Checked = s.KeepAccentedTaskbarInDaylight;
        _autostartItem.Checked = WindowsThemeSync.IsAutostartEnabled();
        _modeAutoItem.Checked = s.ScheduleMode == ScheduleMode.AutoSolar;
        _modeFixedItem.Checked = s.ScheduleMode == ScheduleMode.FixedSchedule;

        foreach (var kv in _manualPhaseItems)
            kv.Value.Checked = s.ScheduleMode == ScheduleMode.ManualPhase && s.ManualPhase == kv.Key;
        foreach (var kv in _presetItems)
            kv.Value.Checked = s.GradingPreset == kv.Key;
        foreach (var kv in _accentStyleItems)
            kv.Value.Checked = s.AccentStyle == kv.Key;
    }

    private void UpdateTrayIcon(SolarPhaseRecipe recipe)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var clipPath = new GraphicsPath();
        clipPath.AddEllipse(1, 1, 30, 30);
        g.SetClip(clipPath);

        var (zr, zg, zb) = recipe.SkyZenith.ToBytes();
        var (hr, hg, hb) = recipe.SkyHorizon.ToBytes();
        using (var skyBrush = new LinearGradientBrush(
            new Rectangle(0, 0, 32, 24),
            Color.FromArgb(zr, zg, zb),
            Color.FromArgb(hr, hg, hb),
            LinearGradientMode.Vertical))
        {
            g.FillRectangle(skyBrush, 0, 0, 32, 32);
        }

        if (recipe.IsLightMode || recipe.Id is SolarPhaseId.Sunset or SolarPhaseId.Dawn)
        {
            using var sunBrush = new SolidBrush(Color.FromArgb(245, 255, 218, 128));
            g.FillEllipse(sunBrush, 18, 6, 6, 6);
        }
        else
        {
            using var starBrush = new SolidBrush(Color.FromArgb(230, 215, 232, 255));
            g.FillEllipse(starBrush, 8, 7, 2.5f, 2.5f);
            g.FillEllipse(starBrush, 15, 5, 2f, 2f);
            g.FillEllipse(starBrush, 22, 9, 2f, 2f);
        }

        using var wave = new GraphicsPath();
        wave.AddBezier(0, 17, 11, 24, 20, 22, 32, 13);
        wave.AddLine(32, 32, 0, 32);
        wave.CloseFigure();

        var ribbonTop = recipe.IsLightMode ? Color.FromArgb(16, 218, 146) : Color.FromArgb(10, 198, 158);
        var ribbonBot = recipe.IsLightMode ? Color.FromArgb(0, 118, 76) : Color.FromArgb(2, 62, 42);
        using (var waveBrush = new LinearGradientBrush(new Rectangle(0, 13, 32, 20), ribbonTop, ribbonBot, LinearGradientMode.Vertical))
        {
            g.FillPath(waveBrush, wave);
        }

        g.ResetClip();
        using var ringPen = new Pen(Color.FromArgb(120, 255, 255, 255), 1.2f);
        g.DrawEllipse(ringPen, 1.5f, 1.5f, 29f, 29f);

        IntPtr hIcon = bmp.GetHicon();
        var newIcon = (Icon)Icon.FromHandle(hIcon).Clone();
        DestroyIcon(hIcon);

        var oldIcon = _currentIcon;
        _currentIcon = newIcon;
        _notifyIcon.Icon = newIcon;
        oldIcon?.Dispose();
    }

    public void Dispose()
    {
        _service.StateChanged -= OnStateChanged;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _currentIcon?.Dispose();
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Color.FromArgb(238, 244, 250) : Color.FromArgb(135, 152, 170);
            base.OnRenderItemText(e);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(22, 27, 36);
        public override Color MenuBorder => Color.FromArgb(48, 60, 78);
        public override Color MenuItemBorder => Color.FromArgb(0, 168, 120);
        public override Color MenuItemSelected => Color.FromArgb(34, 48, 66);
        public override Color ImageMarginGradientBegin => Color.FromArgb(22, 27, 36);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(22, 27, 36);
        public override Color ImageMarginGradientEnd => Color.FromArgb(22, 27, 36);
        public override Color SeparatorDark => Color.FromArgb(46, 56, 72);
        public override Color SeparatorLight => Color.FromArgb(46, 56, 72);
        public override Color CheckBackground => Color.FromArgb(0, 148, 108);
        public override Color CheckSelectedBackground => Color.FromArgb(0, 175, 128);
    }
}
