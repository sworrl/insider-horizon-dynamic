using System.Diagnostics;
using System.IO;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.Engine;

/// <summary>
/// Automatically locates, installs (via official Microsoft Store / winget), and extracts
/// Microsoft's free Windows Insider Horizon daylight (9MZCR966GB9J) and nighttime (9NT4725Q8N9H)
/// 5K source masters into %LOCALAPPDATA%\InsiderHorizonDynamic\source\.
/// </summary>
public static class StoreThemeInstaller
{
    public const string DaylightStoreId = "9MZCR966GB9J";
    public const string NighttimeStoreId = "9NT4725Q8N9H";
    public const string DaylightPackageName = "Microsoft.WindowsInsiderHorizonThemedaylight";
    public const string NighttimePackageName = "Microsoft.WindowsInsiderHorizonThemenighttime";

    public static string SourceCacheDir => Path.Combine(AppSettings.DataDir, "source");
    public static string CachedDayPath => Path.Combine(SourceCacheDir, "horizon_day_orig.jpg");
    public static string CachedNightPath => Path.Combine(SourceCacheDir, "horizon_night_orig.jpg");

    public static (bool InstalledDay, bool InstalledNight, string Summary) EnsureInstalledAndExtracted(
        bool allowNetworkInstall = true,
        Action<string>? log = null)
    {
        Directory.CreateDirectory(SourceCacheDir);

        bool hasDay = File.Exists(CachedDayPath);
        bool hasNight = File.Exists(CachedNightPath);

        if (hasDay && hasNight)
            return (true, true, "Both Insider Horizon 5K source masters are already cached.");

        // 1. Try copying from unpacked Windows Themes folders first (instant)
        TryCopyFromWindowsThemes(ref hasDay, ref hasNight);
        if (hasDay && hasNight)
            return (true, true, "Extracted both Insider Horizon 5K themes from Windows Themes.");

        // 2. Try extracting directly from installed Microsoft Store Appx packages (.deskthemepack CAB)
        if (!hasDay) hasDay = TryExtractFromAppx(DaylightPackageName, CachedDayPath, log);
        if (!hasNight) hasNight = TryExtractFromAppx(NighttimePackageName, CachedNightPath, log);
        if (hasDay && hasNight)
            return (true, true, "Extracted both Insider Horizon 5K themes from installed Store packages.");

        // 3. Auto-install missing official Microsoft Store theme packs via winget (--source msstore)
        if (allowNetworkInstall)
        {
            if (!hasDay)
            {
                log?.Invoke("Installing Windows Insider Horizon Theme (daylight) from Microsoft Store...");
                if (TryWingetInstallStorePackage(DaylightStoreId, log))
                    hasDay = TryExtractFromAppx(DaylightPackageName, CachedDayPath, log);
            }
            if (!hasNight)
            {
                log?.Invoke("Installing Windows Insider Horizon Theme (nighttime) from Microsoft Store...");
                if (TryWingetInstallStorePackage(NighttimeStoreId, log))
                    hasNight = TryExtractFromAppx(NighttimePackageName, CachedNightPath, log);
            }

            if (hasDay && hasNight)
                return (true, true, "Installed both official Microsoft Store Horizon themes and extracted 5K masters.");

            // Final check in Windows Themes in case Store unpacked them there
            TryCopyFromWindowsThemes(ref hasDay, ref hasNight);
            if (hasDay && hasNight)
                return (true, true, "Installed and located both Microsoft Store Horizon themes.");
        }

        return (hasDay, hasNight,
            $"Missing Microsoft Store themes (daylight={(hasDay ? "ok" : "missing")}, nighttime={(hasNight ? "ok" : "missing")}).");
    }

    public static void OpenMicrosoftStoreFallback(bool needDay, bool needNight)
    {
        try
        {
            if (needDay)
                Process.Start(new ProcessStartInfo($"ms-windows-store://pdp/?ProductId={DaylightStoreId}") { UseShellExecute = true });
            if (needNight)
                Process.Start(new ProcessStartInfo($"ms-windows-store://pdp/?ProductId={NighttimeStoreId}") { UseShellExecute = true });
        }
        catch { }
    }

    private static void TryCopyFromWindowsThemes(ref bool hasDay, ref bool hasNight)
    {
        string themesRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Windows", "Themes");

        if (!Directory.Exists(themesRoot)) return;

        foreach (var themeFile in Directory.EnumerateFiles(themesRoot, "*.theme", SearchOption.AllDirectories))
        {
            try
            {
                var text = File.ReadAllText(themeFile);
                bool isDay = text.Contains("Windows Insider Horizon Theme, daylight", StringComparison.OrdinalIgnoreCase);
                bool isNight = text.Contains("Windows Insider Horizon Theme, nighttime", StringComparison.OrdinalIgnoreCase);
                if (!isDay && !isNight) continue;

                var wp = Path.Combine(Path.GetDirectoryName(themeFile)!, "DesktopBackground", "01.jpg");
                if (!File.Exists(wp)) continue;

                if (isDay && !hasDay)
                {
                    File.Copy(wp, CachedDayPath, overwrite: true);
                    hasDay = true;
                }
                if (isNight && !hasNight)
                {
                    File.Copy(wp, CachedNightPath, overwrite: true);
                    hasNight = true;
                }
                if (hasDay && hasNight) return;
            }
            catch { }
        }
    }

    private static bool TryExtractFromAppx(string packageName, string destJpgPath, Action<string>? log)
    {
        try
        {
            string? installLoc = QueryAppxInstallLocation(packageName);
            if (string.IsNullOrWhiteSpace(installLoc)) return false;

            string packPath = Path.Combine(installLoc, "Theme", "theme.deskthemepack");
            if (!File.Exists(packPath)) return false;

            string tmpDir = Path.Combine(Path.GetTempPath(), "ihd_extract_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tmpDir);
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "expand.exe",
                    Arguments = $"\"{packPath}\" -F:*.jpg \"{tmpDir}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var proc = Process.Start(psi);
                proc?.WaitForExit(15000);

                var extracted = Directory.EnumerateFiles(tmpDir, "*.jpg", SearchOption.AllDirectories)
                    .OrderByDescending(f => new FileInfo(f).Length)
                    .FirstOrDefault();

                if (extracted is not null && File.Exists(extracted))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destJpgPath)!);
                    File.Copy(extracted, destJpgPath, overwrite: true);
                    log?.Invoke($"Extracted 5K wallpaper from {packageName}");
                    return true;
                }
            }
            finally
            {
                try { Directory.Delete(tmpDir, recursive: true); } catch { }
            }
        }
        catch { }

        return false;
    }

    private static string? QueryAppxInstallLocation(string packageName)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -Command \"(Get-AppxPackage -Name '{packageName}' -ErrorAction SilentlyContinue | Select-Object -First 1).InstallLocation\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            string output = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(10000);
            return string.IsNullOrWhiteSpace(output) ? null : output;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryWingetInstallStorePackage(string productId, Action<string>? log)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "winget.exe",
                Arguments = $"install --id {productId} --source msstore --accept-source-agreements --accept-package-agreements --silent",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            proc.WaitForExit(90000);
            log?.Invoke($"winget msstore install {productId} exited with code {proc.ExitCode}");
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
