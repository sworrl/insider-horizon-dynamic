using System.ComponentModel;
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

        TryCopyFromWindowsThemes(ref hasDay, ref hasNight);
        if (hasDay && hasNight)
            return (true, true, "Extracted both Insider Horizon 5K themes from Windows Themes.");

        if (!hasDay) hasDay = TryExtractFromAppx(DaylightPackageName, CachedDayPath, log);
        if (!hasNight) hasNight = TryExtractFromAppx(NighttimePackageName, CachedNightPath, log);
        if (hasDay && hasNight)
            return (true, true, "Extracted both Insider Horizon 5K themes from installed Store packages.");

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
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            AppLog.Warn("Failed to launch Microsoft Store fallback URI.", ex);
        }
    }

    private static void TryCopyFromWindowsThemes(ref bool hasDay, ref bool hasNight)
    {
        string themesRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Windows", "Themes");

        if (!Directory.Exists(themesRoot)) return;

        foreach (string themeFile in Directory.EnumerateFiles(themesRoot, "*.theme", SearchOption.AllDirectories))
        {
            try
            {
                string text = File.ReadAllText(themeFile);
                bool isDay = text.Contains("Windows Insider Horizon Theme, daylight", StringComparison.OrdinalIgnoreCase);
                bool isNight = text.Contains("Windows Insider Horizon Theme, nighttime", StringComparison.OrdinalIgnoreCase);
                if (!isDay && !isNight) continue;

                string? themeDir = Path.GetDirectoryName(themeFile);
                if (themeDir is null) continue;
                string wp = Path.Combine(themeDir, "DesktopBackground", "01.jpg");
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"Skipping unreadable theme file '{themeFile}'.", ex);
            }
        }
    }

    private static bool TryExtractFromAppx(string packageName, string destJpgPath, Action<string>? log)
    {
        string? installLoc = QueryAppxInstallLocation(packageName);
        if (string.IsNullOrWhiteSpace(installLoc)) return false;

        string packPath = Path.Combine(installLoc, "Theme", "theme.deskthemepack");
        if (!File.Exists(packPath)) return false;

        string tmpDir = Path.Combine(Path.GetTempPath(), "ihd_extract_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpDir);
        try
        {
            var (exitCode, _, _) = RunProcessWithDrainedStreams(
                "expand.exe",
                [packPath, "-F:*.jpg", tmpDir],
                timeoutMs: 15000);

            if (exitCode != 0)
            {
                AppLog.Warn($"expand.exe exited with code {exitCode} for '{packPath}'.");
                return false;
            }

            string? extracted = Directory.EnumerateFiles(tmpDir, "*.jpg", SearchOption.AllDirectories)
                .OrderByDescending(f => new FileInfo(f).Length)
                .FirstOrDefault();

            if (extracted is not null && File.Exists(extracted))
            {
                string? destDir = Path.GetDirectoryName(destJpgPath);
                if (!string.IsNullOrEmpty(destDir))
                    Directory.CreateDirectory(destDir);
                File.Copy(extracted, destJpgPath, overwrite: true);
                log?.Invoke($"Extracted 5K wallpaper from {packageName}");
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            AppLog.Warn($"Failed to extract theme from package '{packageName}'.", ex);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tmpDir))
                    Directory.Delete(tmpDir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"Could not clean up temp extract dir '{tmpDir}'.", ex);
            }
        }

        return false;
    }

    private static string? QueryAppxInstallLocation(string packageName)
    {
        try
        {
            string cmd = $"(Get-AppxPackage -Name '{packageName.Replace("'", "''", StringComparison.Ordinal)}' -ErrorAction SilentlyContinue | Select-Object -First 1).InstallLocation";
            var (_, stdout, _) = RunProcessWithDrainedStreams(
                "powershell.exe",
                ["-NoProfile", "-NonInteractive", "-Command", cmd],
                timeoutMs: 10000);

            string trimmed = stdout.Trim();
            return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            AppLog.Warn($"Failed to query Appx install location for '{packageName}'.", ex);
            return null;
        }
    }

    private static bool TryWingetInstallStorePackage(string productId, Action<string>? log)
    {
        try
        {
            var (exitCode, _, stderr) = RunProcessWithDrainedStreams(
                "winget.exe",
                ["install", "--id", productId, "--source", "msstore", "--accept-source-agreements", "--accept-package-agreements", "--silent"],
                timeoutMs: 90000);

            log?.Invoke($"winget msstore install {productId} exited with code {exitCode}");
            if (exitCode != 0 && !string.IsNullOrWhiteSpace(stderr))
                AppLog.Warn($"winget stderr for {productId}: {stderr.Trim()}");
            return exitCode == 0;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            AppLog.Warn($"Failed to invoke winget for Store product '{productId}'.", ex);
            return false;
        }
    }

    /// <summary>
    /// Runs a child process with ArgumentList and drains stdout/stderr concurrently to avoid pipe deadlocks.
    /// </summary>
    private static (int ExitCode, string StdOut, string StdErr) RunProcessWithDrainedStreams(
        string fileName,
        IReadOnlyList<string> args,
        int timeoutMs)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi);
        if (proc is null)
            return (-1, string.Empty, "Process failed to start.");

        Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> errTask = proc.StandardError.ReadToEndAsync();

        if (!proc.WaitForExit(timeoutMs))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                AppLog.Warn($"Failed to terminate timed-out process '{fileName}'.", ex);
            }
            return (-1, string.Empty, $"Timed out after {timeoutMs} ms.");
        }

        string stdout = outTask.GetAwaiter().GetResult();
        string stderr = errTask.GetAwaiter().GetResult();
        return (proc.ExitCode, stdout, stderr);
    }
}
