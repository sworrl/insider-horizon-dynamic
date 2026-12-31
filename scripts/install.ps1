param(
    [switch]$NoAutostart,
    [switch]$NoLaunch,
    [switch]$ExportThemes,
    [switch]$SkipLauncher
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

Write-Host "Building single-file InsiderHorizonDynamic.exe (Release)..."
$StageDir = Join-Path $env:TEMP ("ihd_stage_" + [guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Force -Path $StageDir | Out-Null
try {
    dotnet publish $ProjPath -c Release -r win-x64 --no-self-contained `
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

# Copy original 5K Horizon masters if present in repo (optional; auto-discovered from Windows Themes otherwise)
$RepoSource = Join-Path $RepoRoot 'assets\source'
if (Test-Path $RepoSource) {
    New-Item -ItemType Directory -Force -Path $SourceDest | Out-Null
    Copy-Item (Join-Path $RepoSource '*.jpg') $SourceDest -Force -ErrorAction SilentlyContinue
}

$ExePath = Join-Path $InstallDir 'InsiderHorizonDynamic.exe'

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
