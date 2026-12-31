param(
    [switch]$NoAutostart,
    [switch]$NoLaunch,
    [switch]$ExportThemes,
    [switch]$SkipLauncher,
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjPath = Join-Path $RepoRoot 'src\InsiderHorizonDynamic\InsiderHorizonDynamic.csproj'
$LauncherManifest = Join-Path $RepoRoot 'launcher\Cargo.toml'
$InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\insider-horizon-dynamic'
$SourceDest = Join-Path $InstallDir 'assets\source'

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null

# Stop running instances cleanly before swapping executables
Get-Process -Name 'InsiderHorizonDynamic', 'insider-horizon-launcher' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

if ($SelfContained) {
    Write-Host "Building self-contained single-file InsiderHorizonDynamic.exe (Release, net10.0-windows)..."
} else {
    Write-Host "Building framework-dependent single-file InsiderHorizonDynamic.exe (Release, net10.0-windows + LatestMajor roll-forward for .NET 10/11)..."
}
$StageDir = Join-Path $env:TEMP ("ihd_stage_" + [guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Force -Path $StageDir | Out-Null
try {
    $scArg = if ($SelfContained) { '--self-contained' } else { '--no-self-contained' }
    dotnet publish $ProjPath -f net10.0-windows -c Release -r win-x64 $scArg `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $StageDir --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }
    Copy-Item (Join-Path $StageDir 'InsiderHorizonDynamic.exe') (Join-Path $InstallDir 'InsiderHorizonDynamic.exe') -Force
} finally {
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $StageDir
}

$LauncherDest = Join-Path $InstallDir 'insider-horizon-launcher.exe'
if (-not $SkipLauncher -and (Test-Path $LauncherManifest)) {
    Write-Host "Building Gantry launcher (insider-horizon-launcher.exe)..."
    cargo build --release --manifest-path $LauncherManifest
    if ($LASTEXITCODE -ne 0) { throw "cargo build failed with exit code $LASTEXITCODE" }
    Copy-Item (Join-Path $RepoRoot 'launcher\target\release\insider-horizon-launcher.exe') $LauncherDest -Force
}

# Ensure official Microsoft Store Windows Insider Horizon themes (daylight + nighttime) are installed
Write-Host "Checking official Microsoft Store Windows Insider Horizon themes..."
$storeThemes = @(
    @{ Pkg = 'Microsoft.WindowsInsiderHorizonThemedaylight';  Id = '9MZCR966GB9J'; Name = 'Windows Insider Horizon Theme, daylight' }
    @{ Pkg = 'Microsoft.WindowsInsiderHorizonThemenighttime'; Id = '9NT4725Q8N9H'; Name = 'Windows Insider Horizon Theme, nighttime' }
)
foreach ($st in $storeThemes) {
    $found = Get-AppxPackage -Name $st.Pkg -ErrorAction SilentlyContinue
    if (-not $found) {
        Write-Host "Installing $($st.Name) ($($st.Id)) from Microsoft Store via winget..."
        $prevEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        & winget install --id $st.Id --source msstore --accept-source-agreements --accept-package-agreements --silent
        $ErrorActionPreference = $prevEap
    }
}

$ExePath = Join-Path $InstallDir 'InsiderHorizonDynamic.exe'

# Extract and cache 5K masters directly from installed Store packages (.deskthemepack)
Start-Process -FilePath $ExePath -ArgumentList '--install-themes' -Wait

# Create Start Menu shortcuts for both Insider Horizon Dynamic and Gantry Launcher
$StartMenuDir = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$wsh = New-Object -ComObject WScript.Shell

$sc = $wsh.CreateShortcut((Join-Path $StartMenuDir 'Insider Horizon Dynamic.lnk'))
$sc.TargetPath = $ExePath
$sc.WorkingDirectory = $InstallDir
$sc.Description = 'Dynamic solar day/night Windows 11 theme for Windows Insider Horizon'
$sc.Save()

if (Test-Path $LauncherDest) {
    $sc2 = $wsh.CreateShortcut((Join-Path $StartMenuDir 'Insider Horizon Launcher (Gantry).lnk'))
    $sc2.TargetPath = $LauncherDest
    $sc2.WorkingDirectory = $InstallDir
    $sc2.Description = 'Gantry suite launcher and SHA-256 auto-updater for Insider Horizon Dynamic'
    $sc2.Save()
}

if (-not $NoAutostart) {
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    Set-ItemProperty -Path $runKey -Name 'InsiderHorizonDynamic' -Value "`"$ExePath`" --tray"
    Write-Host "Registered Windows startup key (tray mode)."
}

if ($ExportThemes) {
    Write-Host "Exporting standalone enhanced Windows .theme files..."
    Start-Process -FilePath $ExePath -ArgumentList '--export-themes' -Wait
}

if (-not $NoLaunch) {
    Write-Host "Launching Insider Horizon Dynamic..."
    Start-Process -FilePath $ExePath
}

Write-Host "Installed to $InstallDir"
