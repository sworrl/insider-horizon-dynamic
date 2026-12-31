using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.Engine;

public sealed class OriginalWindowsThemeBackup
{
    public string? WallpaperPath { get; set; }
    public int? AppsUseLightTheme { get; set; }
    public int? SystemUsesLightTheme { get; set; }
    public int? PersonalizeColorPrevalence { get; set; }
    public uint? DwmAccentColor { get; set; }
    public uint? DwmColorizationColor { get; set; }
    public uint? DwmColorizationAfterglow { get; set; }
    public int? DwmColorPrevalence { get; set; }
    public uint? AccentColorMenu { get; set; }
    public uint? StartColorMenu { get; set; }
    public string? AccentPaletteBase64 { get; set; }
}

public static class WindowsThemeSync
{
    private const uint SPI_SETDESKWALLPAPER = 0x0014;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;

    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "InsiderHorizonDynamic";

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd, uint msg, UIntPtr wParam, string? lParam,
        uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam,
        uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID);
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint monitorIndex);
        uint GetMonitorDevicePathCount();
        void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID, out RECT displayRect);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(DesktopWallpaperPosition position);
        DesktopWallpaperPosition GetPosition();
    }

    [ComImport]
    [Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaperCom { }

    private enum DesktopWallpaperPosition
    {
        Center = 0,
        Tile = 1,
        Stretch = 2,
        Fit = 3,
        Fill = 4,
        Span = 5
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    public static void EnsureBackupSaved()
    {
        if (File.Exists(AppSettings.BackupPath)) return;
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            var b = new OriginalWindowsThemeBackup();

            using (var desk = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                b.WallpaperPath = desk?.GetValue("Wallpaper") as string;

            using (var pers = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                b.AppsUseLightTheme = pers?.GetValue("AppsUseLightTheme") as int?;
                b.SystemUsesLightTheme = pers?.GetValue("SystemUsesLightTheme") as int?;
                b.PersonalizeColorPrevalence = pers?.GetValue("ColorPrevalence") as int?;
            }

            using (var dwm = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
            {
                b.DwmAccentColor = ReadUInt(dwm, "AccentColor");
                b.DwmColorizationColor = ReadUInt(dwm, "ColorizationColor");
                b.DwmColorizationAfterglow = ReadUInt(dwm, "ColorizationAfterglow");
                b.DwmColorPrevalence = dwm?.GetValue("ColorPrevalence") as int?;
            }

            using (var acc = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
            {
                b.AccentColorMenu = ReadUInt(acc, "AccentColorMenu");
                b.StartColorMenu = ReadUInt(acc, "StartColorMenu");
                if (acc?.GetValue("AccentPalette") is byte[] pal)
                    b.AccentPaletteBase64 = Convert.ToBase64String(pal);
            }

            File.WriteAllText(AppSettings.BackupPath, JsonSerializer.Serialize(b, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public static bool RestoreOriginalBackup()
    {
        if (!File.Exists(AppSettings.BackupPath)) return false;
        try
        {
            var b = JsonSerializer.Deserialize<OriginalWindowsThemeBackup>(File.ReadAllText(AppSettings.BackupPath));
            if (b is null) return false;

            if (!string.IsNullOrWhiteSpace(b.WallpaperPath) && File.Exists(b.WallpaperPath))
                SetWallpaper(b.WallpaperPath);

            using (var pers = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (b.AppsUseLightTheme.HasValue) pers.SetValue("AppsUseLightTheme", b.AppsUseLightTheme.Value, RegistryValueKind.DWord);
                if (b.SystemUsesLightTheme.HasValue) pers.SetValue("SystemUsesLightTheme", b.SystemUsesLightTheme.Value, RegistryValueKind.DWord);
                if (b.PersonalizeColorPrevalence.HasValue) pers.SetValue("ColorPrevalence", b.PersonalizeColorPrevalence.Value, RegistryValueKind.DWord);
            }

            using (var dwm = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\DWM"))
            {
                if (b.DwmAccentColor.HasValue) dwm.SetValue("AccentColor", unchecked((int)b.DwmAccentColor.Value), RegistryValueKind.DWord);
                if (b.DwmColorizationColor.HasValue) dwm.SetValue("ColorizationColor", unchecked((int)b.DwmColorizationColor.Value), RegistryValueKind.DWord);
                if (b.DwmColorizationAfterglow.HasValue) dwm.SetValue("ColorizationAfterglow", unchecked((int)b.DwmColorizationAfterglow.Value), RegistryValueKind.DWord);
                if (b.DwmColorPrevalence.HasValue) dwm.SetValue("ColorPrevalence", b.DwmColorPrevalence.Value, RegistryValueKind.DWord);
            }

            using (var acc = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
            {
                if (b.AccentColorMenu.HasValue) acc.SetValue("AccentColorMenu", unchecked((int)b.AccentColorMenu.Value), RegistryValueKind.DWord);
                if (b.StartColorMenu.HasValue) acc.SetValue("StartColorMenu", unchecked((int)b.StartColorMenu.Value), RegistryValueKind.DWord);
                if (!string.IsNullOrEmpty(b.AccentPaletteBase64))
                    acc.SetValue("AccentPalette", Convert.FromBase64String(b.AccentPaletteBase64), RegistryValueKind.Binary);
            }

            BroadcastThemeChanged(b.DwmColorizationColor ?? 0xC40078D4);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void PrepareBeforeWallpaper(AppSettings settings)
    {
        if (!settings.SyncAccentColor) return;
        try
        {
            using var cp = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop");
            cp.SetValue("AutoColorization", settings.AccentStyle == AccentStyle.WindowsNativeAuto ? 1 : 0, RegistryValueKind.DWord);
        }
        catch { }
    }

    public static void SetWallpaper(string fullPath)
    {
        EnsureBackupSaved();
        try
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperCom();
            dw.SetPosition(DesktopWallpaperPosition.Fill);
            dw.SetWallpaper(null, fullPath);
            Marshal.FinalReleaseComObject(dw);
            return;
        }
        catch
        {
            // Fallback to classic Win32 SPI
        }

        using (var desk = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
        {
            desk.SetValue("WallpaperStyle", "10", RegistryValueKind.String); // Fill
            desk.SetValue("TileWallpaper", "0", RegistryValueKind.String);
        }
        SystemParametersInfoW(SPI_SETDESKWALLPAPER, 0, fullPath, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
    }

    public static void ApplyWindowsThemeState(string accentHex, bool targetLightMode, AppSettings settings, bool forceAccentBroadcast = false)
    {
        EnsureBackupSaved();
        bool changed = false;
        uint broadcastArgb = 0xC40078D4;

        // 1. Light / Dark mode sync (respects LockDarkMode AND KeepAccentedTaskbarInDaylight!)
        // On Windows 11, Taskbar & Start accent tinting (Personalize\ColorPrevalence=1) only renders when
        // SystemUsesLightTheme=0 (Custom Dark Shell). Keeping SystemUsesLightTheme=0 when accented taskbar
        // is enabled lets Apps switch Light/Dark naturally while Taskbar + Titlebars stay vividly accented all day!
        bool effectiveAppLight = !settings.LockDarkMode && targetLightMode;
        bool keepDarkShellForAccent = settings.SyncAccentColor
                                   && settings.ApplyAccentToTaskbarAndTitlebars
                                   && settings.KeepAccentedTaskbarInDaylight;
        bool effectiveSystemLight = !settings.LockDarkMode && !keepDarkShellForAccent && targetLightMode;

        if (settings.SyncAppsTheme || settings.SyncSystemTheme || settings.LockDarkMode || keepDarkShellForAccent)
        {
            using var pers = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (settings.SyncAppsTheme || settings.LockDarkMode)
            {
                int desired = effectiveAppLight ? 1 : 0;
                if ((pers.GetValue("AppsUseLightTheme") as int?) != desired)
                {
                    pers.SetValue("AppsUseLightTheme", desired, RegistryValueKind.DWord);
                    changed = true;
                }
            }
            if (settings.SyncSystemTheme || settings.LockDarkMode || keepDarkShellForAccent)
            {
                int desired = effectiveSystemLight ? 1 : 0;
                if ((pers.GetValue("SystemUsesLightTheme") as int?) != desired)
                {
                    pers.SetValue("SystemUsesLightTheme", desired, RegistryValueKind.DWord);
                    changed = true;
                }
            }
        }

        // 2. Dynamic Windows 11 Accent Color + full 8-shade AccentPalette (or Native Windows Auto-Colorization)
        if (settings.SyncAccentColor)
        {
            int prevalence = settings.ApplyAccentToTaskbarAndTitlebars ? 1 : 0;

            if (settings.AccentStyle == AccentStyle.WindowsNativeAuto)
            {
                // Delegate color extraction directly to Windows 11's native wallpaper AutoColorization
                using (var cp = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
                    cp.SetValue("AutoColorization", 1, RegistryValueKind.DWord);
                using (var dwm = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\DWM"))
                    dwm.SetValue("ColorPrevalence", prevalence, RegistryValueKind.DWord);
                using (var pers = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    pers.SetValue("ColorPrevalence", effectiveSystemLight ? 0 : prevalence, RegistryValueKind.DWord);

                changed = true;
            }
            else
            {
                var baseCol = ColorTranslator.FromHtml(accentHex);
                byte[] palette = BuildWindows11AccentPalette(baseCol, out Color dark1);

                uint abgrBase = PackAbgr(baseCol.R, baseCol.G, baseCol.B, 0xFF);
                uint abgrStart = PackAbgr(dark1.R, dark1.G, dark1.B, 0xFF);
                uint argbColorization = PackArgb(0xC4, baseCol.R, baseCol.G, baseCol.B);
                broadcastArgb = argbColorization;

                using (var dwm = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\DWM"))
                {
                    dwm.SetValue("AccentColor", unchecked((int)abgrBase), RegistryValueKind.DWord);
                    dwm.SetValue("ColorizationColor", unchecked((int)argbColorization), RegistryValueKind.DWord);
                    dwm.SetValue("ColorizationAfterglow", unchecked((int)argbColorization), RegistryValueKind.DWord);
                    dwm.SetValue("ColorPrevalence", prevalence, RegistryValueKind.DWord);
                }

                using (var acc = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    acc.SetValue("AccentColorMenu", unchecked((int)abgrBase), RegistryValueKind.DWord);
                    acc.SetValue("StartColorMenu", unchecked((int)abgrStart), RegistryValueKind.DWord);
                    acc.SetValue("AccentPalette", palette, RegistryValueKind.Binary);
                }

                using (var pers = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    pers.SetValue("ColorPrevalence", effectiveSystemLight ? 0 : prevalence, RegistryValueKind.DWord);
                }

                using (var colors = Registry.CurrentUser.CreateSubKey(@"Control Panel\Colors"))
                {
                    string rgbStr = $"{baseCol.R} {baseCol.G} {baseCol.B}";
                    colors.SetValue("Hilight", rgbStr, RegistryValueKind.String);
                    colors.SetValue("HotTrackingColor", rgbStr, RegistryValueKind.String);
                }

                using (var cp = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
                {
                    cp.SetValue("AutoColorization", 0, RegistryValueKind.DWord);
                }

                changed = true;
            }
        }

        if (changed || forceAccentBroadcast)
            BroadcastThemeChanged(broadcastArgb);
    }

    public static byte[] BuildWindows11AccentPalette(Color baseColor, out Color dark1Color)
    {
        RgbToHsl(baseColor, out double h, out double s, out double l);
        l = Math.Clamp(l, 0.24, 0.56);
        s = Math.Clamp(s, 0.35, 0.95);

        // Matches verified Windows 11 Build 29728 32-byte AccentPalette layout:
        // [Light3, Light2, Light1, Base, Dark1, Dark2, Dark3, Companion(alpha=0)]
        double[] lStops =
        {
            Math.Clamp(l + 0.25, 0.55, 0.84), // Light3
            Math.Clamp(l + 0.16, 0.46, 0.74), // Light2
            Math.Clamp(l + 0.08, 0.38, 0.64), // Light1
            l,                                 // Base
            Math.Clamp(l - 0.08, 0.16, 0.46), // Dark1 (StartColorMenu)
            Math.Clamp(l - 0.16, 0.10, 0.36), // Dark2
            Math.Clamp(l - 0.25, 0.05, 0.24)  // Dark3
        };

        byte[] pal = new byte[32];
        dark1Color = baseColor;
        for (int i = 0; i < 7; i++)
        {
            double si = i < 3 ? Math.Min(1.0, s * 1.04) : s;
            Color c = HslToRgb(h, si, lStops[i]);
            if (i == 4) dark1Color = c;
            pal[i * 4 + 0] = c.R;
            pal[i * 4 + 1] = c.G;
            pal[i * 4 + 2] = c.B;
            pal[i * 4 + 3] = 0xFF;
        }
        // Slot 7: companion signature byte (alpha 0x00)
        pal[28] = 0x88;
        pal[29] = 0x17;
        pal[30] = 0x98;
        pal[31] = 0x00;
        return pal;
    }

    private static void BroadcastThemeChanged(uint argbColorization)
    {
        SendMessageTimeoutW(HWND_BROADCAST, WM_DWMCOLORIZATIONCOLORCHANGED, (UIntPtr)argbColorization, (IntPtr)1, SMTO_ABORTIFHUNG, 1500, out _);
        SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, UIntPtr.Zero, "ImmersiveColorSet", SMTO_ABORTIFHUNG, 1500, out _);
        SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, UIntPtr.Zero, "WindowsThemeElement", SMTO_ABORTIFHUNG, 1500, out _);
    }

    public static bool IsAutostartEnabled()
    {
        using var rk = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return rk?.GetValue(RunValueName) is string s && !string.IsNullOrWhiteSpace(s);
    }

    public static void SetAutostart(bool enabled, string? exePathOverride = null)
    {
        using var rk = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (enabled)
        {
            string exe = exePathOverride ?? Environment.ProcessPath ?? "";
            if (!string.IsNullOrWhiteSpace(exe))
                rk.SetValue(RunValueName, $"\"{exe}\" --tray", RegistryValueKind.String);
        }
        else
        {
            rk.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
    }

    private static uint PackAbgr(byte r, byte g, byte b, byte a) =>
        ((uint)a << 24) | ((uint)b << 16) | ((uint)g << 8) | r;

    private static uint PackArgb(byte a, byte r, byte g, byte b) =>
        ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;

    private static uint? ReadUInt(RegistryKey? key, string name)
    {
        object? v = key?.GetValue(name);
        return v is int iv ? unchecked((uint)iv) : null;
    }

    private static void RgbToHsl(Color c, out double h, out double s, out double l)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        l = (max + min) / 2.0;
        if (Math.Abs(max - min) < 1e-6)
        {
            h = 0; s = 0; return;
        }
        double d = max - min;
        s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h /= 6.0;
    }

    private static Color HslToRgb(double h, double s, double l)
    {
        double r, g, b;
        if (s <= 1e-6)
        {
            r = g = b = l;
        }
        else
        {
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            r = Hue2Rgb(p, q, h + 1.0 / 3.0);
            g = Hue2Rgb(p, q, h);
            b = Hue2Rgb(p, q, h - 1.0 / 3.0);
        }
        return Color.FromArgb(
            Math.Clamp((int)Math.Round(r * 255), 0, 255),
            Math.Clamp((int)Math.Round(g * 255), 0, 255),
            Math.Clamp((int)Math.Round(b * 255), 0, 255));
    }

    private static double Hue2Rgb(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6.0) return p + (q - p) * 6 * t;
        if (t < 1.0 / 2.0) return q;
        if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6;
        return p;
    }
}
