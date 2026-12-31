param(
    [switch]$NoAutostart,
    [switch]$NoLaunch,
    [switch]$ExportThemes
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjPath = Join-Path $RepoRoot 'src\InsiderHorizonDynamic\InsiderHorizonDynamic.csproj'
$InstallDir = Join-Path $env:LOCALAPPDATA 'InsiderHorizonDynamic\app'
$SourceDest = Join-Path $InstallDir 'assets\source'

Write-Host "Building Insider Horizon Dynamic (Release)..."
dotnet publish $ProjPath -c Release -r win-x64 --no-self-contained -o $InstallDir --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

# Copy original 5K Horizon masters if present in repo
$RepoSource = Join-Path $RepoRoot 'assets\source'
if (Test-Path $RepoSource) {
    New-Item -ItemType Directory -Force -Path $SourceDest | Out-Null
    Copy-Item (Join-Path $RepoSource '*.jpg') $SourceDest -Force
}

$ExePath = Join-Path $InstallDir 'InsiderHorizonDynamic.exe'

# Create Start Menu shortcut
$StartMenuDir = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$ShortcutPath = Join-Path $StartMenuDir 'Insider Horizon Dynamic.lnk'
$wsh = New-Object -ComObject WScript.Shell
$sc = $wsh.CreateShortcut($ShortcutPath)
$sc.TargetPath = $ExePath
$sc.WorkingDirectory = $InstallDir
$sc.Description = 'Dynamic solar day/night Windows 11 theme for Windows Insider Horizon'
$sc.Save()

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
