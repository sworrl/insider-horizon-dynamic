using System.Runtime.InteropServices;
using System.Windows.Interop;
using InsiderHorizonDynamic.Engine;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.UI;

/// <summary>
/// Native Win32 Shell_NotifyIconW system tray icon and popup menu using HwndSource.
/// Zero Windows Forms or System.Drawing dependencies.
/// </summary>
public sealed partial class TrayController : IDisposable
{
    private const uint WM_APP = 0x8000;
    private const uint WM_TRAY_CALLBACK = WM_APP + 101;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_CONTEXTMENU = 0x007B;
    private const uint WM_NULL = 0x0000;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;
    private const uint NIIF_INFO = 0x00000001;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_GRAYED = 0x00000001;
    private const uint MF_DISABLED = 0x00000002;
    private const uint MF_CHECKED = 0x00000008;
    private const uint MF_POPUP = 0x00000010;
    private const uint MF_SEPARATOR = 0x00000800;

    private const uint TPM_LEFTALIGN = 0x0000;
    private const uint TPM_BOTTOMALIGN = 0x0020;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;

    private const int CMD_OPEN = 1001;
    private const int CMD_DUSK_DEMO = 1002;
    private const int CMD_TOGGLE_TWILIGHT = 1003;
    private const int CMD_TOGGLE_LOCK_DARK = 1004;
    private const int CMD_TOGGLE_SYNC_ACCENT = 1005;
    private const int CMD_TOGGLE_KEEP_TASKBAR = 1006;
    private const int CMD_TOGGLE_TOASTS = 1007;
    private const int CMD_MODE_AUTO = 1010;
    private const int CMD_MODE_FIXED = 1011;
    private const int CMD_REFRESH_LIVE = 1020;
    private const int CMD_TOGGLE_AUTOSTART = 1021;
    private const int CMD_EXIT = 1022;

    private const int CMD_ACCENT_BASE = 2000;
    private const int CMD_PRESET_BASE = 2100;
    private const int CMD_PHASE_BASE = 2200;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public int fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        public fixed char szTip[128];
        public uint dwState;
        public uint dwStateMask;
        public fixed char szInfo[256];
        public uint uTimeoutOrVersion;
        public fixed char szInfoTitle[64];
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool Shell_NotifyIconW(uint dwMessage, NOTIFYICONDATAW* lpData);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessageW(string lpString);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CreatePopupMenu();

    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenuW(IntPtr hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyMenu(IntPtr hMenu);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out POINT lpPoint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    private static partial int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(IntPtr hWnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr hIcon);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, IntPtr lpBits);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr ho);

    private readonly HorizonService _service;
    private readonly Action _openWindow;
    private readonly Action _exitApp;
    private readonly HwndSource _hwndSource;
    private readonly uint _taskbarCreatedMsg;
    private IntPtr _currentIcon;
    private string _currentTip = "Insider Horizon Dynamic";
    private bool _disposed;

    public TrayController(HorizonService service, Action openWindow, Action exitApp)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(openWindow);
        ArgumentNullException.ThrowIfNull(exitApp);

        _service = service;
        _openWindow = openWindow;
        _exitApp = exitApp;

        var parameters = new HwndSourceParameters("InsiderHorizonDynamicTray")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");

        _currentIcon = CreatePhaseIcon(_service.CurrentState.EffectiveRecipe);
        AddOrModifyIcon(NIM_ADD, _service.CurrentState);

        _service.StateChanged += OnStateChanged;
        OnStateChanged(_service.CurrentState);
    }

    private void OnStateChanged(ActiveHorizonState state)
    {
        if (_disposed) return;
        if (System.Windows.Application.Current?.Dispatcher is { } disp)
        {
            disp.BeginInvoke(() =>
            {
                if (_disposed) return;
                IntPtr nextIcon = CreatePhaseIcon(state.EffectiveRecipe);
                IntPtr oldIcon = _currentIcon;
                _currentIcon = nextIcon;

                AddOrModifyIcon(NIM_MODIFY, state);
                if (oldIcon != IntPtr.Zero)
                    DestroyIcon(oldIcon);
            });
        }
    }

    public unsafe void ShowBalloon(string title, string body)
    {
        if (_disposed) return;
        NOTIFYICONDATAW nid = default;
        nid.cbSize = (uint)sizeof(NOTIFYICONDATAW);
        nid.hWnd = _hwndSource.Handle;
        nid.uID = 1;
        nid.uFlags = NIF_INFO | NIF_TIP;
        nid.dwInfoFlags = NIIF_INFO;
        WriteTip(nid.szTip, 128, _currentTip);
        WriteTip(nid.szInfoTitle, 64, title);
        WriteTip(nid.szInfo, 256, body);
        _ = Shell_NotifyIconW(NIM_MODIFY, &nid);
    }

    private unsafe void AddOrModifyIcon(uint message, ActiveHorizonState state)
    {
        string tip = $"Insider Horizon: {state.EffectiveRecipe.DisplayName} ({state.EffectiveAccentHex})";
        _currentTip = tip.Length > 127 ? tip[..127] : tip;

        NOTIFYICONDATAW nid = default;
        nid.cbSize = (uint)sizeof(NOTIFYICONDATAW);
        nid.hWnd = _hwndSource.Handle;
        nid.uID = 1;
        nid.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        nid.uCallbackMessage = WM_TRAY_CALLBACK;
        nid.hIcon = _currentIcon;
        WriteTip(nid.szTip, 128, _currentTip);

        if (!Shell_NotifyIconW(message, &nid))
            AppLog.Warn($"Shell_NotifyIconW({message}) failed (err={Marshal.GetLastPInvokeError()}).");
    }

    private unsafe void RemoveIcon()
    {
        NOTIFYICONDATAW nid = default;
        nid.cbSize = (uint)sizeof(NOTIFYICONDATAW);
        nid.hWnd = _hwndSource.Handle;
        nid.uID = 1;
        Shell_NotifyIconW(NIM_DELETE, &nid);
    }

    private static unsafe void WriteTip(char* dst, int capacity, string text)
    {
        var span = new Span<char>(dst, capacity);
        span.Clear();
        int len = Math.Min(text.Length, capacity - 1);
        text.AsSpan(0, len).CopyTo(span);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        uint uMsg = (uint)msg;
        if (_taskbarCreatedMsg != 0 && uMsg == _taskbarCreatedMsg)
        {
            AddOrModifyIcon(NIM_ADD, _service.CurrentState);
            handled = true;
            return IntPtr.Zero;
        }

        if (uMsg == WM_TRAY_CALLBACK)
        {
            uint ev = (uint)lParam.ToInt64() & 0xFFFF;
            if (ev is WM_LBUTTONUP or WM_LBUTTONDBLCLK)
            {
                _openWindow();
                handled = true;
            }
            else if (ev is WM_RBUTTONUP or WM_CONTEXTMENU)
            {
                ShowContextMenu();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        var state = _service.CurrentState;
        var s = _service.Settings;

        IntPtr root = CreatePopupMenu();
        IntPtr accentSub = CreatePopupMenu();
        IntPtr modeSub = CreatePopupMenu();
        IntPtr manualSub = CreatePopupMenu();
        IntPtr presetSub = CreatePopupMenu();

        try
        {
            string modeShort = state.IsTwilightCrossfadeActive ? "Dusk/Dawn Crossfade" : s.ScheduleMode switch
            {
                ScheduleMode.AutoSolar => "Auto Solar",
                ScheduleMode.FixedSchedule => "Fixed",
                _ => "Manual"
            };
            string header = $"{state.EffectiveRecipe.DisplayName} ({state.Snapshot.ElevationDeg:+0.0;-0.0}°) · {modeShort}";
            AppendMenuW(root, MF_STRING | MF_DISABLED | MF_GRAYED, 0, header);
            AppendMenuW(root, MF_STRING, CMD_OPEN, "Open Control Panel");
            AppendMenuW(root, MF_STRING, CMD_DUSK_DEMO, _service.IsTransitionPlaying ? "Stop Dusk Crossfade" : "Play Dusk Crossfade (Live Desktop)");
            AppendMenuW(root, MF_SEPARATOR, 0, null);

            AppendMenuW(root, CheckedFlag(s.TwilightCrossfadeEnabled), CMD_TOGGLE_TWILIGHT, "Apple-Style Dusk & Dawn Crossfade");
            AppendMenuW(root, CheckedFlag(s.LockDarkMode), CMD_TOGGLE_LOCK_DARK, "Lock Dark Mode");
            AppendMenuW(root, CheckedFlag(s.SyncAccentColor), CMD_TOGGLE_SYNC_ACCENT, "Auto-Sync Windows Accent Color");
            AppendMenuW(root, CheckedFlag(s.KeepAccentedTaskbarInDaylight), CMD_TOGGLE_KEEP_TASKBAR, "Keep Taskbar Accented in Daylight");
            AppendMenuW(root, CheckedFlag(s.WindowsToastsEnabled), CMD_TOGGLE_TOASTS, "Native Windows 11 Toast Notifications");

            (AccentStyle Style, string Label)[] accentOptions =
            [
                (AccentStyle.AutoAdaptive, "Auto from Wallpaper Colors (Recommended)"),
                (AccentStyle.WindowsNativeAuto, "Windows Native Auto-Colorization"),
                (AccentStyle.SkyAndHorizon, "Curated Sky & Horizon"),
                (AccentStyle.InsiderEmerald, "Curated Insider Emerald")
            ];
            for (int i = 0; i < accentOptions.Length; i++)
                AppendMenuW(accentSub, CheckedFlag(s.AccentStyle == accentOptions[i].Style), (nuint)(CMD_ACCENT_BASE + i), accentOptions[i].Label);
            AppendMenuW(root, MF_POPUP, (nuint)accentSub, "Windows Accent Mode");
            AppendMenuW(root, MF_SEPARATOR, 0, null);

            AppendMenuW(modeSub, CheckedFlag(s.ScheduleMode == ScheduleMode.AutoSolar), CMD_MODE_AUTO, "Auto Solar (Sun Position)");
            AppendMenuW(modeSub, CheckedFlag(s.ScheduleMode == ScheduleMode.FixedSchedule), CMD_MODE_FIXED, "Fixed Clock Schedule");
            AppendMenuW(modeSub, MF_SEPARATOR, 0, null);
            for (int i = 0; i < SolarPhaseCatalog.All.Count; i++)
            {
                var p = SolarPhaseCatalog.All[i];
                AppendMenuW(manualSub, CheckedFlag(s.ScheduleMode == ScheduleMode.ManualPhase && s.ManualPhase == p.Id), (nuint)(CMD_PHASE_BASE + i), p.DisplayName);
            }
            AppendMenuW(modeSub, MF_POPUP, (nuint)manualSub, "Manual Phase Hold");
            AppendMenuW(root, MF_POPUP, (nuint)modeSub, "Schedule Mode");

            (GradingPreset Preset, string Label)[] presetOptions =
            [
                (GradingPreset.VividOled, "Vivid OLED (Default)"),
                (GradingPreset.BalancedNatural, "Balanced Natural"),
                (GradingPreset.ElectricAurora, "Electric Aurora")
            ];
            for (int i = 0; i < presetOptions.Length; i++)
                AppendMenuW(presetSub, CheckedFlag(s.GradingPreset == presetOptions[i].Preset), (nuint)(CMD_PRESET_BASE + i), presetOptions[i].Label);
            AppendMenuW(root, MF_POPUP, (nuint)presetSub, "Color Grading Preset");
            AppendMenuW(root, MF_SEPARATOR, 0, null);

            AppendMenuW(root, MF_STRING, CMD_REFRESH_LIVE, "Refresh / Resume Live Now");
            AppendMenuW(root, CheckedFlag(WindowsThemeSync.IsAutostartEnabled()), CMD_TOGGLE_AUTOSTART, "Start with Windows");
            AppendMenuW(root, MF_SEPARATOR, 0, null);
            AppendMenuW(root, MF_STRING, CMD_EXIT, "Exit");

            GetCursorPos(out POINT pt);
            SetForegroundWindow(_hwndSource.Handle);
            int cmd = TrackPopupMenuEx(root, TPM_LEFTALIGN | TPM_BOTTOMALIGN | TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.X, pt.Y, _hwndSource.Handle, IntPtr.Zero);
            PostMessageW(_hwndSource.Handle, WM_NULL, 0, 0);

            HandleMenuCommand(cmd, accentOptions, presetOptions);
        }
        finally
        {
            DestroyMenu(root);
        }
    }

    private void HandleMenuCommand(
        int cmd,
        (AccentStyle Style, string Label)[] accentOptions,
        (GradingPreset Preset, string Label)[] presetOptions)
    {
        if (cmd <= 0) return;

        switch (cmd)
        {
            case CMD_OPEN:
                _openWindow();
                break;
            case CMD_DUSK_DEMO:
                if (_service.IsTransitionPlaying)
                    _service.CancelActiveTransition();
                else
                    AppLog.FireAndForget(_service.PlayDuskDesktopCrossfadeAsync(returnToLiveAfter: false), "Tray.DuskCrossfade");
                break;
            case CMD_TOGGLE_TWILIGHT:
                _service.Settings.TwilightCrossfadeEnabled = !_service.Settings.TwilightCrossfadeEnabled;
                _service.Settings.Save();
                break;
            case CMD_TOGGLE_LOCK_DARK:
                _service.Settings.LockDarkMode = !_service.Settings.LockDarkMode;
                _service.Settings.Save();
                AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: false), "Tray.ToggleLockDark");
                break;
            case CMD_TOGGLE_SYNC_ACCENT:
                _service.Settings.SyncAccentColor = !_service.Settings.SyncAccentColor;
                _service.Settings.Save();
                AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: false), "Tray.ToggleSyncAccent");
                break;
            case CMD_TOGGLE_KEEP_TASKBAR:
                _service.Settings.KeepAccentedTaskbarInDaylight = !_service.Settings.KeepAccentedTaskbarInDaylight;
                _service.Settings.Save();
                AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: false), "Tray.ToggleKeepTaskbar");
                break;
            case CMD_TOGGLE_TOASTS:
                _service.Settings.WindowsToastsEnabled = !_service.Settings.WindowsToastsEnabled;
                _service.Settings.Save();
                break;
            case CMD_MODE_AUTO:
                _service.Settings.ScheduleMode = ScheduleMode.AutoSolar;
                _service.Settings.Save();
                AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: true), "Tray.ModeAuto");
                break;
            case CMD_MODE_FIXED:
                _service.Settings.ScheduleMode = ScheduleMode.FixedSchedule;
                _service.Settings.Save();
                AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: true), "Tray.ModeFixed");
                break;
            case CMD_REFRESH_LIVE:
                if (_service.Settings.ScheduleMode == ScheduleMode.ManualPhase)
                {
                    _service.Settings.ScheduleMode = ScheduleMode.AutoSolar;
                    _service.Settings.Save();
                }
                AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: true), "Tray.RefreshLive");
                break;
            case CMD_TOGGLE_AUTOSTART:
                WindowsThemeSync.SetAutostart(!WindowsThemeSync.IsAutostartEnabled());
                break;
            case CMD_EXIT:
                _exitApp();
                break;
            default:
                if (cmd >= CMD_ACCENT_BASE && cmd < CMD_ACCENT_BASE + accentOptions.Length)
                {
                    _service.Settings.AccentStyle = accentOptions[cmd - CMD_ACCENT_BASE].Style;
                    _service.Settings.Save();
                    AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: false), "Tray.AccentStyle");
                }
                else if (cmd >= CMD_PRESET_BASE && cmd < CMD_PRESET_BASE + presetOptions.Length)
                {
                    _service.Settings.GradingPreset = presetOptions[cmd - CMD_PRESET_BASE].Preset;
                    _service.Settings.Save();
                    AppLog.FireAndForget(_service.ApplyLiveAsync(force: true, animateTransition: false), "Tray.Preset");
                }
                else if (cmd >= CMD_PHASE_BASE && cmd < CMD_PHASE_BASE + SolarPhaseCatalog.All.Count)
                {
                    var pid = SolarPhaseCatalog.All[cmd - CMD_PHASE_BASE].Id;
                    AppLog.FireAndForget(_service.ApplyPhaseAsync(pid, setManualMode: true, animateTransition: true), "Tray.ManualPhase");
                }
                break;
        }
    }

    private static uint CheckedFlag(bool isChecked) => MF_STRING | (isChecked ? MF_CHECKED : 0);

    private static unsafe IntPtr CreatePhaseIcon(SolarPhaseRecipe recipe)
    {
        const int size = 32;
        byte[] bgra = new byte[size * size * 4];

        var (zr, zg, zb) = recipe.SkyZenith.ToBytes();
        var (hr, hg, hb) = recipe.SkyHorizon.ToBytes();
        bool showSun = recipe.IsLightMode || recipe.Id is SolarPhaseId.Sunset or SolarPhaseId.Dawn;
        byte ribTopR = recipe.IsLightMode ? (byte)16 : (byte)10;
        byte ribTopG = recipe.IsLightMode ? (byte)218 : (byte)198;
        byte ribTopB = recipe.IsLightMode ? (byte)146 : (byte)158;
        byte ribBotR = recipe.IsLightMode ? (byte)0 : (byte)2;
        byte ribBotG = recipe.IsLightMode ? (byte)118 : (byte)62;
        byte ribBotB = recipe.IsLightMode ? (byte)76 : (byte)42;

        const float cx = 15.5f, cy = 15.5f, outerR = 14.8f;

        for (int y = 0; y < size; y++)
        {
            float tSky = Math.Clamp(y / 23f, 0f, 1f);
            for (int x = 0; x < size; x++)
            {
                float dx = x - cx, dy = y - cy;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist > outerR + 0.8f) continue;

                float alphaF = Math.Clamp(outerR + 0.8f - dist, 0f, 1f);
                float r = zr + (hr - zr) * tSky;
                float g = zg + (hg - zg) * tSky;
                float b = zb + (hb - zb) * tSky;

                if (showSun)
                {
                    float sDist = MathF.Sqrt((x - 21f) * (x - 21f) + (y - 9f) * (y - 9f));
                    if (sDist < 3.4f)
                    {
                        float sa = Math.Clamp(3.4f - sDist, 0f, 1f);
                        r = r + (255f - r) * sa;
                        g = g + (218f - g) * sa;
                        b = b + (128f - b) * sa;
                    }
                }
                else
                {
                    foreach (var (sx, sy) in ((float, float)[])[(9f, 8f), (16f, 6f), (22.5f, 10f)])
                    {
                        float sDist = MathF.Sqrt((x - sx) * (x - sx) + (y - sy) * (y - sy));
                        if (sDist < 1.5f)
                        {
                            float sa = Math.Clamp((1.5f - sDist) * 0.9f, 0f, 1f);
                            r = r + (225f - r) * sa;
                            g = g + (238f - g) * sa;
                            b = b + (255f - b) * sa;
                        }
                    }
                }

                float u = x / (float)(size - 1);
                float waveY = 17.5f + 4.5f * MathF.Sin(u * MathF.PI * 1.15f) - u * 4.2f;
                if (y >= waveY - 0.6f)
                {
                    float wa = Math.Clamp(y - (waveY - 0.6f), 0f, 1f);
                    float tr = Math.Clamp((y - 13f) / 19f, 0f, 1f);
                    float rr = ribTopR + (ribBotR - ribTopR) * tr;
                    float rg = ribTopG + (ribBotG - ribTopG) * tr;
                    float rb = ribTopB + (ribBotB - ribTopB) * tr;
                    r = r + (rr - r) * wa;
                    g = g + (rg - g) * wa;
                    b = b + (rb - b) * wa;
                }

                // Subtle white rim ring
                if (dist > outerR - 1.25f)
                {
                    float ra = Math.Clamp(1f - MathF.Abs(dist - (outerR - 0.45f)) / 0.9f, 0f, 1f) * 0.48f;
                    r = r + (255f - r) * ra;
                    g = g + (255f - g) * ra;
                    b = b + (255f - b) * ra;
                }

                int o = (y * size + x) * 4;
                bgra[o] = (byte)Math.Clamp((int)MathF.Round(b), 0, 255);
                bgra[o + 1] = (byte)Math.Clamp((int)MathF.Round(g), 0, 255);
                bgra[o + 2] = (byte)Math.Clamp((int)MathF.Round(r), 0, 255);
                bgra[o + 3] = (byte)Math.Clamp((int)MathF.Round(alphaF * 255f), 0, 255);
            }
        }

        byte[] mask = new byte[(size / 8) * size];
        fixed (byte* pBgra = bgra)
        fixed (byte* pMask = mask)
        {
            IntPtr hColor = CreateBitmap(size, size, 1, 32, (IntPtr)pBgra);
            IntPtr hMask = CreateBitmap(size, size, 1, 1, (IntPtr)pMask);
            try
            {
                var info = new ICONINFO
                {
                    fIcon = 1,
                    xHotspot = 0,
                    yHotspot = 0,
                    hbmColor = hColor,
                    hbmMask = hMask
                };
                return CreateIconIndirect(ref info);
            }
            finally
            {
                if (hColor != IntPtr.Zero) DeleteObject(hColor);
                if (hMask != IntPtr.Zero) DeleteObject(hMask);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _service.StateChanged -= OnStateChanged;
        RemoveIcon();
        if (_currentIcon != IntPtr.Zero)
        {
            DestroyIcon(_currentIcon);
            _currentIcon = IntPtr.Zero;
        }
        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }
}
