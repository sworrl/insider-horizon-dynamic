param(
    [string]$Version = "1.1.1",
    [string]$Notes = "Insider Horizon Dynamic v1.1.1: Multi-targets .NET 11, .NET 10 LTS, and .NET 8 LTS with LatestMajor roll-forward so the 475 KB single-file release binary runs automatically on the newest installed .NET Desktop Runtime (.NET 8, 9, 10, or 11).",
    [switch]$PublishGitHub
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjPath = Join-Path $RepoRoot 'src\InsiderHorizonDynamic\InsiderHorizonDynamic.csproj'
$LauncherManifest = Join-Path $RepoRoot 'launcher\Cargo.toml'
$DistDir = Join-Path $RepoRoot 'dist'
$StageDotnet = Join-Path $DistDir '_stage_app'
$Tag = "v$Version"

if (Test-Path $DistDir) { Remove-Item -Recurse -Force $DistDir }
New-Item -ItemType Directory -Force -Path $DistDir, $StageDotnet | Out-Null

Write-Host "1/4 Verifying multi-target build (net11.0-windows, net10.0-windows, net8.0-windows) & publishing universal single-file InsiderHorizonDynamic.exe ($Version)..."
dotnet build $ProjPath -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet multi-target build failed ($LASTEXITCODE)" }

dotnet publish $ProjPath -f net8.0-windows -c Release -r win-x64 --no-self-contained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -o $StageDotnet --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

$AppExe = Join-Path $DistDir 'InsiderHorizonDynamic.exe'
Copy-Item (Join-Path $StageDotnet 'InsiderHorizonDynamic.exe') $AppExe -Force
Remove-Item -Recurse -Force $StageDotnet

Write-Host "2/4 Building Gantry launcher (insider-horizon-launcher.exe)..."
cargo build --release --manifest-path $LauncherManifest
if ($LASTEXITCODE -ne 0) { throw "cargo build failed ($LASTEXITCODE)" }

$LauncherExe = Join-Path $DistDir 'insider-horizon-launcher.exe'
Copy-Item (Join-Path $RepoRoot 'launcher\target\release\insider-horizon-launcher.exe') $LauncherExe -Force

Write-Host "3/4 Packaging release zip, SHA256SUMS.txt, and Gantry releases.json..."
$ZipName = "InsiderHorizonDynamic-$Tag-win64.zip"
$ZipPath = Join-Path $DistDir $ZipName
$ZipStage = Join-Path $DistDir '_zip_stage'
New-Item -ItemType Directory -Force -Path $ZipStage | Out-Null
Copy-Item $AppExe, $LauncherExe, (Join-Path $RepoRoot 'LICENSE'), (Join-Path $RepoRoot 'README.md') $ZipStage -Force
Compress-Archive -Path (Join-Path $ZipStage '*') -DestinationPath $ZipPath -Force
Remove-Item -Recurse -Force $ZipStage

function Get-Sha256Lower([string]$Path) {
    return (Get-FileHash -Path $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

$appHash = Get-Sha256Lower $AppExe
$launcherHash = Get-Sha256Lower $LauncherExe
$zipHash = Get-Sha256Lower $ZipPath
$appSize = (Get-Item $AppExe).Length
$launcherSize = (Get-Item $LauncherExe).Length

$sumsContent = @(
    "$appHash  InsiderHorizonDynamic.exe"
    "$launcherHash  insider-horizon-launcher.exe"
    "$zipHash  $ZipName"
) -join "`n"
$SumsPath = Join-Path $DistDir 'SHA256SUMS.txt'
[System.IO.File]::WriteAllText($SumsPath, $sumsContent + "`n", (New-Object System.Text.UTF8Encoding($false)))

$publishedAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
$feedObj = [ordered]@{
    version      = $Version
    tag          = $Tag
    channel      = "stable"
    published_at = $publishedAt
    notes        = $Notes
    components   = @(
        [ordered]@{
            id           = "insider-horizon-launcher"
            display_name = "Gantry Launcher"
            exe_name     = "insider-horizon-launcher.exe"
            version      = $Version
            tag          = $Tag
            url          = "insider-horizon-launcher.exe"
            sha256       = $launcherHash
            thumbprint   = ""
            size         = $launcherSize
            notes        = "Gantry suite launcher, tray companion, and SHA-256 verified self-updater."
            platform     = "windows"
        },
        [ordered]@{
            id           = "insider-horizon-app"
            display_name = "Insider Horizon Dynamic"
            exe_name     = "InsiderHorizonDynamic.exe"
            version      = $Version
            tag          = $Tag
            url          = "InsiderHorizonDynamic.exe"
            sha256       = $appHash
            thumbprint   = ""
            size         = $appSize
            notes        = "5K OLED 10-phase solar renderer, Apple-style dusk/dawn crossfade engine, and Windows 11 auto-accent sync."
            platform     = "windows"
        }
    )
}
$ReleasesPath = Join-Path $DistDir 'releases.json'
$feedJson = ($feedObj | ConvertTo-Json -Depth 6)
[System.IO.File]::WriteAllText($ReleasesPath, $feedJson + "`n", (New-Object System.Text.UTF8Encoding($false)))

Write-Host "4/4 Release artifacts ready in ${DistDir}:"
Get-ChildItem $DistDir | Select-Object Name, Length | Format-Table -AutoSize

if ($PublishGitHub) {
    Write-Host "Publishing GitHub Release $Tag..."
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & gh release view $Tag 1>$null 2>$null
    $exists = ($LASTEXITCODE -eq 0)
    $ErrorActionPreference = $prevEap

    if ($exists) {
        gh release upload $Tag $AppExe $LauncherExe $ZipPath $SumsPath $ReleasesPath --clobber
    } else {
        gh release create $Tag $AppExe $LauncherExe $ZipPath $SumsPath $ReleasesPath `
            --title "Insider Horizon Dynamic $Tag" `
            --notes $Notes `
            --latest
    }
    if ($LASTEXITCODE -ne 0) { throw "gh release publish failed ($LASTEXITCODE)" }
    Write-Host "Published GitHub Release $Tag successfully."
}
