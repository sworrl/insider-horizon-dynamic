using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.Engine;

public interface IRegistryBackend
{
    string? ReadCanonicalValue(string subKey, string valueName, RegistryEntryKind kind);
    void WriteCanonicalValue(string subKey, string valueName, RegistryEntryKind kind, string canonicalValue);
    void DeleteValue(string subKey, string valueName);
}

public static partial class WindowsThemeSync
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmKeyPath = @"Software\Microsoft\Windows\DWM";
    private const string AccentKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    private const string ColorsKeyPath = @"Control Panel\Colors";
    private const string DesktopKeyPath = @"Control Panel\Desktop";

    private static readonly object JournalSync = new();
    private static readonly HkcuRegistryBackend HkcuBackend = new();

    private sealed class HkcuRegistryBackend : IRegistryBackend
    {
        public string? ReadCanonicalValue(string subKey, string valueName, RegistryEntryKind kind)
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: false);
            object? raw = key?.GetValue(valueName);
            if (raw is null) return null;

            return kind switch
            {
                RegistryEntryKind.DWord => raw switch
                {
                    int iv => iv.ToString(CultureInfo.InvariantCulture),
                    long lv => unchecked((int)lv).ToString(CultureInfo.InvariantCulture),
                    _ => null
                },
                RegistryEntryKind.Text => raw as string,
                RegistryEntryKind.Binary => raw is byte[] bytes ? Convert.ToBase64String(bytes) : null,
                _ => null
            };
        }

        public void WriteCanonicalValue(string subKey, string valueName, RegistryEntryKind kind, string canonicalValue)
        {
            using var key = Registry.CurrentUser.CreateSubKey(subKey);
            switch (kind)
            {
                case RegistryEntryKind.DWord:
                    int iv = int.Parse(canonicalValue, NumberStyles.Integer, CultureInfo.InvariantCulture);
                    key.SetValue(valueName, iv, RegistryValueKind.DWord);
                    break;
                case RegistryEntryKind.Text:
                    key.SetValue(valueName, canonicalValue, RegistryValueKind.String);
                    break;
                case RegistryEntryKind.Binary:
                    key.SetValue(valueName, Convert.FromBase64String(canonicalValue), RegistryValueKind.Binary);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported registry entry kind.");
            }
        }

        public void DeleteValue(string subKey, string valueName)
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: true);
            key?.DeleteValue(valueName, throwOnMissingValue: false);
        }
    }
    private const uint SPI_SETDESKWALLPAPER = 0x0014;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;

    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "InsiderHorizonDynamic";

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfoW(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr SendMessageTimeoutW(
        IntPtr hWnd, uint msg, UIntPtr wParam, string? lParam,
        uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    private static partial IntPtr SendMessageTimeoutW(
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

    public static string MakeJournalKey(string subKey, string valueName)
    {
        ArgumentNullException.ThrowIfNull(subKey);
        ArgumentNullException.ThrowIfNull(valueName);
        return $"{subKey}\\{valueName}".ToUpperInvariant();
    }

    public static bool WriteTrackedRegistryValue(
        RegistryChangeJournal journal,
        IRegistryBackend backend,
        string subKey,
        string valueName,
        RegistryEntryKind kind,
        string desiredCanonicalValue)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(subKey);
        ArgumentNullException.ThrowIfNull(valueName);
        ArgumentNullException.ThrowIfNull(desiredCanonicalValue);

        string journalKey = MakeJournalKey(subKey, valueName);
        string? current = backend.ReadCanonicalValue(subKey, valueName, kind);

        if (!journal.Entries.TryGetValue(journalKey, out var entry))
        {
            entry = new RegistryJournalEntry
            {
                SubKey = subKey,
                ValueName = valueName,
                Kind = kind,
                ExistedBefore = current is not null,
                PreviousValue = current
            };
            journal.Entries[journalKey] = entry;
        }
        else if (!entry.OwnedByApp)
        {
            entry.SubKey = subKey;
            entry.ValueName = valueName;
            entry.Kind = kind;
            entry.ExistedBefore = current is not null;
            entry.PreviousValue = current;
        }

        if (entry.OwnedByApp
            && string.Equals(current, desiredCanonicalValue, StringComparison.Ordinal)
            && string.Equals(entry.LastWrittenValue, desiredCanonicalValue, StringComparison.Ordinal))
        {
            return false;
        }

        backend.WriteCanonicalValue(subKey, valueName, kind, desiredCanonicalValue);
        entry.LastWrittenValue = desiredCanonicalValue;
        entry.OwnedByApp = true;
        entry.UpdatedAtUtc = DateTimeOffset.UtcNow;
        return true;
    }

    public static int RestoreJournalValues(RegistryChangeJournal journal, IRegistryBackend backend)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(backend);

        int restored = 0;
        foreach (var entry in journal.Entries.Values)
        {
            if (!entry.OwnedByApp) continue;

            string? current = backend.ReadCanonicalValue(entry.SubKey, entry.ValueName, entry.Kind);
            if (entry.LastWrittenValue is not null && !string.Equals(current, entry.LastWrittenValue, StringComparison.Ordinal))
            {
                entry.OwnedByApp = false;
                entry.UpdatedAtUtc = DateTimeOffset.UtcNow;
                AppLog.Info($"Skipping restore of '{entry.SubKey}\\{entry.ValueName}' because it changed outside Insider Horizon Dynamic.");
                continue;
            }

            if (entry.ExistedBefore && entry.PreviousValue is not null)
                backend.WriteCanonicalValue(entry.SubKey, entry.ValueName, entry.Kind, entry.PreviousValue);
            else
                backend.DeleteValue(entry.SubKey, entry.ValueName);

            entry.OwnedByApp = false;
            entry.UpdatedAtUtc = DateTimeOffset.UtcNow;
            restored++;
        }

        return restored;
    }

    public static void EnsureBackupSaved()
    {
        if (File.Exists(AppSettings.BackupPath)) return;
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            var b = new OriginalWindowsThemeBackup();

            using (var desk = Registry.CurrentUser.OpenSubKey(DesktopKeyPath))
            {
                b.WallpaperPath = desk?.GetValue("Wallpaper") as string;
                b.AutoColorization = desk?.GetValue("AutoColorization") as int?;
                b.WallpaperStyle = desk?.GetValue("WallpaperStyle") as string;
                b.TileWallpaper = desk?.GetValue("TileWallpaper") as string;
            }

            using (var pers = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath))
            {
                b.AppsUseLightTheme = pers?.GetValue("AppsUseLightTheme") as int?;
                b.SystemUsesLightTheme = pers?.GetValue("SystemUsesLightTheme") as int?;
                b.PersonalizeColorPrevalence = pers?.GetValue("ColorPrevalence") as int?;
            }

            using (var dwm = Registry.CurrentUser.OpenSubKey(DwmKeyPath))
            {
                b.DwmAccentColor = ReadUInt(dwm, "AccentColor");
                b.DwmColorizationColor = ReadUInt(dwm, "ColorizationColor");
                b.DwmColorizationAfterglow = ReadUInt(dwm, "ColorizationAfterglow");
                b.DwmColorPrevalence = dwm?.GetValue("ColorPrevalence") as int?;
            }

            using (var acc = Registry.CurrentUser.OpenSubKey(AccentKeyPath))
            {
                b.AccentColorMenu = ReadUInt(acc, "AccentColorMenu");
                b.StartColorMenu = ReadUInt(acc, "StartColorMenu");
                if (acc?.GetValue("AccentPalette") is byte[] pal)
                    b.AccentPaletteBase64 = Convert.ToBase64String(pal);
            }

            using (var colors = Registry.CurrentUser.OpenSubKey(ColorsKeyPath))
            {
                b.Hilight = colors?.GetValue("Hilight") as string;
                b.HotTrackingColor = colors?.GetValue("HotTrackingColor") as string;
            }

            string json = JsonSerializer.Serialize(b, AppJsonContext.Default.OriginalWindowsThemeBackup);
            string tmp = AppSettings.BackupPath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, AppSettings.BackupPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            AppLog.Warn("Failed to save original Windows theme backup.", ex);
        }
    }

    private static RegistryChangeJournal LoadOrCreateJournalLocked(IRegistryBackend backend)
    {
        if (File.Exists(AppSettings.JournalPath))
        {
            try
            {
                var existing = JsonSerializer.Deserialize(
                    File.ReadAllText(AppSettings.JournalPath),
                    AppJsonContext.Default.RegistryChangeJournal);
                if (existing is not null)
                    return existing;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                AppLog.Warn("Failed to read registry change journal; rebuilding from backup or current state.", ex);
            }
        }

        var journal = new RegistryChangeJournal();
        if (File.Exists(AppSettings.BackupPath))
        {
            try
            {
                var b = JsonSerializer.Deserialize(
                    File.ReadAllText(AppSettings.BackupPath),
                    AppJsonContext.Default.OriginalWindowsThemeBackup);
                if (b is not null)
                {
                    journal.OriginalWallpaperPath = b.WallpaperPath;
                    string? currentWallpaper = TryGetCurrentWallpaperPath();
                    if (!string.IsNullOrWhiteSpace(currentWallpaper) && currentWallpaper.StartsWith(AppSettings.DataDir, StringComparison.OrdinalIgnoreCase))
                    {
                        journal.LastWrittenWallpaperPath = currentWallpaper;
                        journal.WallpaperOwnedByApp = true;
                    }

                    MigrateLegacyEntry(journal, backend, PersonalizeKeyPath, "AppsUseLightTheme", RegistryEntryKind.DWord, FormatNullableInt(b.AppsUseLightTheme));
                    MigrateLegacyEntry(journal, backend, PersonalizeKeyPath, "SystemUsesLightTheme", RegistryEntryKind.DWord, FormatNullableInt(b.SystemUsesLightTheme));
                    MigrateLegacyEntry(journal, backend, PersonalizeKeyPath, "ColorPrevalence", RegistryEntryKind.DWord, FormatNullableInt(b.PersonalizeColorPrevalence));
                    MigrateLegacyEntry(journal, backend, DwmKeyPath, "AccentColor", RegistryEntryKind.DWord, FormatNullableUInt(b.DwmAccentColor));
                    MigrateLegacyEntry(journal, backend, DwmKeyPath, "ColorizationColor", RegistryEntryKind.DWord, FormatNullableUInt(b.DwmColorizationColor));
                    MigrateLegacyEntry(journal, backend, DwmKeyPath, "ColorizationAfterglow", RegistryEntryKind.DWord, FormatNullableUInt(b.DwmColorizationAfterglow));
                    MigrateLegacyEntry(journal, backend, DwmKeyPath, "ColorPrevalence", RegistryEntryKind.DWord, FormatNullableInt(b.DwmColorPrevalence));
                    MigrateLegacyEntry(journal, backend, AccentKeyPath, "AccentColorMenu", RegistryEntryKind.DWord, FormatNullableUInt(b.AccentColorMenu));
                    MigrateLegacyEntry(journal, backend, AccentKeyPath, "StartColorMenu", RegistryEntryKind.DWord, FormatNullableUInt(b.StartColorMenu));
                    MigrateLegacyEntry(journal, backend, AccentKeyPath, "AccentPalette", RegistryEntryKind.Binary, b.AccentPaletteBase64);
                    if (b.Hilight is not null)
                        MigrateLegacyEntry(journal, backend, ColorsKeyPath, "Hilight", RegistryEntryKind.Text, b.Hilight);
                    if (b.HotTrackingColor is not null)
                        MigrateLegacyEntry(journal, backend, ColorsKeyPath, "HotTrackingColor", RegistryEntryKind.Text, b.HotTrackingColor);
                    if (b.AutoColorization.HasValue)
                        MigrateLegacyEntry(journal, backend, DesktopKeyPath, "AutoColorization", RegistryEntryKind.DWord, FormatNullableInt(b.AutoColorization));
                    if (b.WallpaperStyle is not null)
                        MigrateLegacyEntry(journal, backend, DesktopKeyPath, "WallpaperStyle", RegistryEntryKind.Text, b.WallpaperStyle);
                    if (b.TileWallpaper is not null)
                        MigrateLegacyEntry(journal, backend, DesktopKeyPath, "TileWallpaper", RegistryEntryKind.Text, b.TileWallpaper);

                    SaveJournalAtomicallyLocked(journal);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or JsonException or FormatException)
            {
                AppLog.Warn("Failed to migrate legacy Windows theme backup into registry journal.", ex);
            }
        }

        return journal;
    }

    private static void MigrateLegacyEntry(
        RegistryChangeJournal journal,
        IRegistryBackend backend,
        string subKey,
        string valueName,
        RegistryEntryKind kind,
        string? legacyPreviousValue)
    {
        string? current = backend.ReadCanonicalValue(subKey, valueName, kind);
        bool differs = !string.Equals(current, legacyPreviousValue, StringComparison.Ordinal);
        journal.Entries[MakeJournalKey(subKey, valueName)] = new RegistryJournalEntry
        {
            SubKey = subKey,
            ValueName = valueName,
            Kind = kind,
            ExistedBefore = legacyPreviousValue is not null,
            PreviousValue = legacyPreviousValue,
            LastWrittenValue = differs ? current : null,
            OwnedByApp = differs,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
    }

    private static void SaveJournalAtomicallyLocked(RegistryChangeJournal journal)
    {
        Directory.CreateDirectory(AppSettings.DataDir);
        string json = JsonSerializer.Serialize(journal, AppJsonContext.Default.RegistryChangeJournal);
        string tmp = AppSettings.JournalPath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, AppSettings.JournalPath, overwrite: true);
    }

    private static string? TryGetCurrentWallpaperPath()
    {
        try
        {
            using var desk = Registry.CurrentUser.OpenSubKey(DesktopKeyPath, writable: false);
            return desk?.GetValue("Wallpaper") as string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }

    private static string FormatDWord(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string FormatUIntDWord(uint value) => unchecked((int)value).ToString(CultureInfo.InvariantCulture);
    private static string? FormatNullableInt(int? value) => value.HasValue ? FormatDWord(value.Value) : null;
    private static string? FormatNullableUInt(uint? value) => value.HasValue ? FormatUIntDWord(value.Value) : null;

    public static bool RestoreOriginalBackup()
    {
        if (!File.Exists(AppSettings.JournalPath) && !File.Exists(AppSettings.BackupPath))
            return false;

        try
        {
            string? wallpaperToRestore = null;
            uint broadcastArgb = 0xC40078D4;

            lock (JournalSync)
            {
                var journal = LoadOrCreateJournalLocked(HkcuBackend);
                _ = RestoreJournalValues(journal, HkcuBackend);

                if (journal.WallpaperOwnedByApp)
                {
                    string? currentWallpaper = TryGetCurrentWallpaperPath();
                    bool stillOwned = string.Equals(currentWallpaper, journal.LastWrittenWallpaperPath, StringComparison.OrdinalIgnoreCase)
                        || (currentWallpaper is not null && currentWallpaper.StartsWith(AppSettings.DataDir, StringComparison.OrdinalIgnoreCase));

                    if (stillOwned && !string.IsNullOrWhiteSpace(journal.OriginalWallpaperPath) && File.Exists(journal.OriginalWallpaperPath))
                        wallpaperToRestore = journal.OriginalWallpaperPath;
                    else if (!stillOwned)
                        AppLog.Info("Skipping wallpaper restore because wallpaper changed outside Insider Horizon Dynamic.");

                    journal.WallpaperOwnedByApp = false;
                }

                string dwmKey = MakeJournalKey(DwmKeyPath, "ColorizationColor");
                if (journal.Entries.TryGetValue(dwmKey, out var colEntry)
                    && colEntry.ExistedBefore
                    && int.TryParse(colEntry.PreviousValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    broadcastArgb = unchecked((uint)parsed);
                }

                SaveJournalAtomicallyLocked(journal);
            }

            if (wallpaperToRestore is not null)
                ApplyWallpaperRaw(wallpaperToRestore);

            BroadcastThemeChanged(broadcastArgb);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or JsonException or FormatException)
        {
            AppLog.Error("Failed to restore original Windows theme from registry change journal.", ex);
            return false;
        }
    }

    public static void PrepareBeforeWallpaper(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.SyncAccentColor) return;
        try
        {
            EnsureBackupSaved();
            lock (JournalSync)
            {
                var journal = LoadOrCreateJournalLocked(HkcuBackend);
                string desired = FormatDWord(settings.AccentStyle == AccentStyle.WindowsNativeAuto ? 1 : 0);
                if (WriteTrackedRegistryValue(journal, HkcuBackend, DesktopKeyPath, "AutoColorization", RegistryEntryKind.DWord, desired))
                    SaveJournalAtomicallyLocked(journal);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            AppLog.Warn("Failed to update AutoColorization registry value.", ex);
        }
    }

    public static void SetWallpaper(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        EnsureBackupSaved();
        try
        {
            lock (JournalSync)
            {
                var journal = LoadOrCreateJournalLocked(HkcuBackend);
                if (!journal.WallpaperOwnedByApp)
                    journal.OriginalWallpaperPath = TryGetCurrentWallpaperPath();
                journal.LastWrittenWallpaperPath = fullPath;
                journal.WallpaperOwnedByApp = true;
                SaveJournalAtomicallyLocked(journal);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            AppLog.Warn("Failed to record wallpaper ownership in registry change journal.", ex);
        }

        bool usedFallback = ApplyWallpaperRaw(fullPath);
        if (usedFallback)
        {
            try
            {
                lock (JournalSync)
                {
                    var journal = LoadOrCreateJournalLocked(HkcuBackend);
                    bool changed = false;
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, DesktopKeyPath, "WallpaperStyle", RegistryEntryKind.Text, "10");
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, DesktopKeyPath, "TileWallpaper", RegistryEntryKind.Text, "0");
                    if (changed) SaveJournalAtomicallyLocked(journal);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                AppLog.Warn("Failed to track WallpaperStyle/TileWallpaper in registry change journal.", ex);
            }
        }
    }

    private static bool ApplyWallpaperRaw(string fullPath)
    {
        try
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperCom();
            try
            {
                dw.SetPosition(DesktopWallpaperPosition.Fill);
                dw.SetWallpaper(null, fullPath);
                return false;
            }
            finally
            {
                Marshal.FinalReleaseComObject(dw);
            }
        }
        catch (COMException ex)
        {
            AppLog.Warn("IDesktopWallpaper COM call failed; falling back to SystemParametersInfoW.", ex);
        }

        SystemParametersInfoW(SPI_SETDESKWALLPAPER, 0, fullPath, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
        return true;
    }

    public static void ApplyWindowsThemeState(string accentHex, bool targetLightMode, AppSettings settings, bool forceAccentBroadcast = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnsureBackupSaved();
        bool changed = false;
        uint broadcastArgb = 0xC40078D4;

        bool effectiveAppLight = !settings.LockDarkMode && targetLightMode;
        bool keepDarkShellForAccent = settings.SyncAccentColor
                                   && settings.ApplyAccentToTaskbarAndTitlebars
                                   && settings.KeepAccentedTaskbarInDaylight;
        bool effectiveSystemLight = !settings.LockDarkMode && !keepDarkShellForAccent && targetLightMode;

        lock (JournalSync)
        {
            var journal = LoadOrCreateJournalLocked(HkcuBackend);

            if (settings.SyncAppsTheme || settings.LockDarkMode)
                changed |= WriteTrackedRegistryValue(journal, HkcuBackend, PersonalizeKeyPath, "AppsUseLightTheme", RegistryEntryKind.DWord, FormatDWord(effectiveAppLight ? 1 : 0));

            if (settings.SyncSystemTheme || settings.LockDarkMode || keepDarkShellForAccent)
                changed |= WriteTrackedRegistryValue(journal, HkcuBackend, PersonalizeKeyPath, "SystemUsesLightTheme", RegistryEntryKind.DWord, FormatDWord(effectiveSystemLight ? 1 : 0));

            if (settings.SyncAccentColor)
            {
                int prevalence = settings.ApplyAccentToTaskbarAndTitlebars ? 1 : 0;

                if (settings.AccentStyle == AccentStyle.WindowsNativeAuto)
                {
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, DesktopKeyPath, "AutoColorization", RegistryEntryKind.DWord, "1");
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, DwmKeyPath, "ColorPrevalence", RegistryEntryKind.DWord, FormatDWord(prevalence));
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, PersonalizeKeyPath, "ColorPrevalence", RegistryEntryKind.DWord, FormatDWord(effectiveSystemLight ? 0 : prevalence));
                }
                else
                {
                    var baseCol = Rgb24.FromHex(accentHex);
                    byte[] palette = BuildWindows11AccentPalette(baseCol, out Rgb24 dark1);

                    uint abgrBase = PackAbgr(baseCol.R, baseCol.G, baseCol.B, 0xFF);
                    uint abgrStart = PackAbgr(dark1.R, dark1.G, dark1.B, 0xFF);
                    uint argbColorization = PackArgb(0xC4, baseCol.R, baseCol.G, baseCol.B);
                    broadcastArgb = argbColorization;

                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, DwmKeyPath, "AccentColor", RegistryEntryKind.DWord, FormatUIntDWord(abgrBase));
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, DwmKeyPath, "ColorizationColor", RegistryEntryKind.DWord, FormatUIntDWord(argbColorization));
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, DwmKeyPath, "ColorizationAfterglow", RegistryEntryKind.DWord, FormatUIntDWord(argbColorization));
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, DwmKeyPath, "ColorPrevalence", RegistryEntryKind.DWord, FormatDWord(prevalence));

                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, AccentKeyPath, "AccentColorMenu", RegistryEntryKind.DWord, FormatUIntDWord(abgrBase));
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, AccentKeyPath, "StartColorMenu", RegistryEntryKind.DWord, FormatUIntDWord(abgrStart));
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, AccentKeyPath, "AccentPalette", RegistryEntryKind.Binary, Convert.ToBase64String(palette));

                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, PersonalizeKeyPath, "ColorPrevalence", RegistryEntryKind.DWord, FormatDWord(effectiveSystemLight ? 0 : prevalence));

                    string rgbStr = $"{baseCol.R} {baseCol.G} {baseCol.B}";
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, ColorsKeyPath, "Hilight", RegistryEntryKind.Text, rgbStr);
                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, ColorsKeyPath, "HotTrackingColor", RegistryEntryKind.Text, rgbStr);

                    changed |= WriteTrackedRegistryValue(journal, HkcuBackend, DesktopKeyPath, "AutoColorization", RegistryEntryKind.DWord, "0");
                }
            }

            if (changed)
                SaveJournalAtomicallyLocked(journal);
        }

        if (changed || forceAccentBroadcast)
            BroadcastThemeChanged(broadcastArgb);
    }

    public static byte[] BuildWindows11AccentPalette(Rgb24 baseColor, out Rgb24 dark1Color)
    {
        RgbToHsl(baseColor, out double h, out double s, out double l);
        l = Math.Clamp(l, 0.24, 0.56);
        s = Math.Clamp(s, 0.35, 0.95);

        double[] lStops =
        [
            Math.Clamp(l + 0.25, 0.55, 0.84), // Light3
            Math.Clamp(l + 0.16, 0.46, 0.74), // Light2
            Math.Clamp(l + 0.08, 0.38, 0.64), // Light1
            l,                                 // Base
            Math.Clamp(l - 0.08, 0.16, 0.46), // Dark1 (StartColorMenu)
            Math.Clamp(l - 0.16, 0.10, 0.36), // Dark2
            Math.Clamp(l - 0.25, 0.05, 0.24)  // Dark3
        ];

        byte[] pal = new byte[32];
        dark1Color = baseColor;
        for (int i = 0; i < 7; i++)
        {
            double si = i < 3 ? Math.Min(1.0, s * 1.04) : s;
            Rgb24 c = HslToRgb(h, si, lStops[i]);
            if (i == 4) dark1Color = c;
            pal[i * 4 + 0] = c.R;
            pal[i * 4 + 1] = c.G;
            pal[i * 4 + 2] = c.B;
            pal[i * 4 + 3] = 0xFF;
        }
        pal[28] = 0x88;
        pal[29] = 0x17;
        pal[30] = 0x98;
        pal[31] = 0x00;
        return pal;
    }

    private static void BroadcastThemeChanged(uint argbColorization)
    {
        _ = SendMessageTimeoutW(HWND_BROADCAST, WM_DWMCOLORIZATIONCOLORCHANGED, (UIntPtr)argbColorization, (IntPtr)1, SMTO_ABORTIFHUNG, 1500, out _);
        _ = SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, UIntPtr.Zero, "ImmersiveColorSet", SMTO_ABORTIFHUNG, 1500, out _);
        _ = SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, UIntPtr.Zero, "WindowsThemeElement", SMTO_ABORTIFHUNG, 1500, out _);
    }

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessWorkingSetSizeEx(IntPtr hProcess, nint dwMinimumWorkingSetSize, nint dwMaximumWorkingSetSize, uint flags);

    [LibraryImport("user32.dll")]
    private static unsafe partial int EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, delegate* unmanaged<IntPtr, IntPtr, RECT*, IntPtr, int> lpfnEnum, IntPtr dwData);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetMonitorInfoW(IntPtr hMonitor, MONITORINFOEXW* lpmi);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplaySettingsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumDisplaySettingsW(char* lpszDeviceName, int iModeNum, DEVMODEW* lpDevMode);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct MONITORINFOEXW
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        public fixed char szDevice[32];
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct DEVMODEW
    {
        public fixed char dmDeviceName[32];
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        public fixed char dmFormName[32];
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    private static int _maxMonitorWidthScratch;

    [UnmanagedCallersOnly]
    private static unsafe int MonitorEnumCallback(IntPtr hMonitor, IntPtr hdcMonitor, RECT* lprcMonitor, IntPtr dwData)
    {
        MONITORINFOEXW mi = default;
        mi.cbSize = (uint)sizeof(MONITORINFOEXW);
        if (GetMonitorInfoW(hMonitor, &mi))
        {
            DEVMODEW dm = default;
            dm.dmSize = (ushort)sizeof(DEVMODEW);
            const int ENUM_CURRENT_SETTINGS = -1;
            if (EnumDisplaySettingsW(mi.szDevice, ENUM_CURRENT_SETTINGS, &dm) && dm.dmPelsWidth > 0)
            {
                if ((int)dm.dmPelsWidth > _maxMonitorWidthScratch)
                    _maxMonitorWidthScratch = (int)dm.dmPelsWidth;
            }
        }
        return 1;
    }

    /// <summary>
    /// Returns the largest physical horizontal resolution across connected monitors (e.g. 3840, 2560, 1920).
    /// </summary>
    public static unsafe int GetMaxMonitorPhysicalWidth()
    {
        _maxMonitorWidthScratch = 0;
        _ = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, &MonitorEnumCallback, IntPtr.Zero);
        return _maxMonitorWidthScratch > 0 ? Math.Clamp(_maxMonitorWidthScratch, 1280, 7680) : 3840;
    }

    /// <summary>
    /// Aggressively compacts managed LOH and trims physical OS working set when idling in the tray.
    /// </summary>
    public static void TrimProcessMemory()
    {
        try
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            _ = SetProcessWorkingSetSizeEx(GetCurrentProcess(), -1, -1, 0);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            AppLog.Warn("Failed to trim process working set.", ex);
        }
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

    private static void RgbToHsl(Rgb24 c, out double h, out double s, out double l)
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

    private static Rgb24 HslToRgb(double h, double s, double l)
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
        return new Rgb24(
            (byte)Math.Clamp((int)Math.Round(r * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round(g * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round(b * 255), 0, 255));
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
