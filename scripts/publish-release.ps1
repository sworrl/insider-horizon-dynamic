param(
    [string]$Version = "1.3.0",
    [string]$Notes = "Insider Horizon Dynamic v1.3.0: Removes WinForms and System.Drawing/GDI+ completely (pure WPF, WIC, and native Win32 Shell_NotifyIconW tray), converts P/Invokes to source-generated [LibraryImport], switches JSON to source-generated AppJsonContext, enables AnalysisLevel=latest-recommended with TreatWarningsAsErrors, evicts cached 5K scene buffers when idle, fixes StoreThemeInstaller pipe draining, adds expanded unit tests, and adds tag-triggered GitHub Actions provenance releases.",
    [switch]$PublishGitHub
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$SlnPath = Join-Path $RepoRoot 'InsiderHorizonDynamic.sln'
$ProjPath = Join-Path $RepoRoot 'src\InsiderHorizonDynamic\InsiderHorizonDynamic.csproj'
$LauncherManifest = Join-Path $RepoRoot 'launcher\Cargo.toml'
$DistDir = Join-Path $RepoRoot 'dist'
$StageFdd = Join-Path $DistDir '_stage_fdd'
$StageSc = Join-Path $DistDir '_stage_sc'
$Tag = "v$Version"

if (Test-Path $DistDir) { Remove-Item -Recurse -Force $DistDir }
New-Item -ItemType Directory -Force -Path $DistDir, $StageFdd, $StageSc | Out-Null

Write-Host "1/5 Building multi-target solution (net10.0-windows, net11.0-windows) and running tests..."
dotnet build $ProjPath -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet multi-target build failed ($LASTEXITCODE)" }

dotnet test $SlnPath -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet test failed ($LASTEXITCODE)" }

Write-Host "2/5 Publishing framework-dependent and self-contained single-file binaries ($Version, net10.0-windows)..."
dotnet publish $ProjPath -f net10.0-windows -c Release -r win-x64 --no-self-contained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -o $StageFdd --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet framework-dependent publish failed ($LASTEXITCODE)" }

$AppExe = Join-Path $DistDir 'InsiderHorizonDynamic.exe'
Copy-Item (Join-Path $StageFdd 'InsiderHorizonDynamic.exe') $AppExe -Force
Remove-Item -Recurse -Force $StageFdd

dotnet publish $ProjPath -f net10.0-windows -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -o $StageSc --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet self-contained publish failed ($LASTEXITCODE)" }

$ScExe = Join-Path $StageSc 'InsiderHorizonDynamic.exe'

Write-Host "3/5 Building Gantry launcher (insider-horizon-launcher.exe)..."
cargo build --release --manifest-path $LauncherManifest
if ($LASTEXITCODE -ne 0) { throw "cargo build failed ($LASTEXITCODE)" }

$LauncherExe = Join-Path $DistDir 'insider-horizon-launcher.exe'
Copy-Item (Join-Path $RepoRoot 'launcher\target\release\insider-horizon-launcher.exe') $LauncherExe -Force

Write-Host "4/5 Packaging zips, SHA256SUMS.txt, and Gantry releases.json..."
$ZipName = "InsiderHorizonDynamic-$Tag-win64.zip"
$ZipPath = Join-Path $DistDir $ZipName
$ZipStage = Join-Path $DistDir '_zip_stage'
New-Item -ItemType Directory -Force -Path $ZipStage | Out-Null
Copy-Item $AppExe, $LauncherExe, (Join-Path $RepoRoot 'LICENSE'), (Join-Path $RepoRoot 'README.md') $ZipStage -Force
Compress-Archive -Path (Join-Path $ZipStage '*') -DestinationPath $ZipPath -Force
Remove-Item -Recurse -Force $ZipStage

$ScZipName = "InsiderHorizonDynamic-$Tag-win64-self-contained.zip"
$ScZipPath = Join-Path $DistDir $ScZipName
$ScZipStage = Join-Path $DistDir '_sc_zip_stage'
New-Item -ItemType Directory -Force -Path $ScZipStage | Out-Null
Copy-Item $ScExe, $LauncherExe, (Join-Path $RepoRoot 'LICENSE'), (Join-Path $RepoRoot 'README.md') $ScZipStage -Force
Compress-Archive -Path (Join-Path $ScZipStage '*') -DestinationPath $ScZipPath -Force
Remove-Item -Recurse -Force $ScZipStage
Remove-Item -Recurse -Force $StageSc

function Get-Sha256Lower([string]$Path) {
    return (Get-FileHash -Path $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

$appHash = Get-Sha256Lower $AppExe
$launcherHash = Get-Sha256Lower $LauncherExe
$zipHash = Get-Sha256Lower $ZipPath
$scZipHash = Get-Sha256Lower $ScZipPath
$appSize = (Get-Item $AppExe).Length
$launcherSize = (Get-Item $LauncherExe).Length

$sumsContent = @(
    "$appHash  InsiderHorizonDynamic.exe"
    "$launcherHash  insider-horizon-launcher.exe"
    "$zipHash  $ZipName"
    "$scZipHash  $ScZipName"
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
            notes        = "5K OLED 10-phase solar renderer (.NET 10 LTS / .NET 11), dusk/dawn crossfade engine, and Windows 11 auto-accent sync."
            platform     = "windows"
        }
    )
}
$ReleasesPath = Join-Path $DistDir 'releases.json'
$feedJson = ($feedObj | ConvertTo-Json -Depth 6)
[System.IO.File]::WriteAllText($ReleasesPath, $feedJson + "`n", (New-Object System.Text.UTF8Encoding($false)))

Write-Host "5/5 Release artifacts ready in ${DistDir}:"
Get-ChildItem $DistDir | Select-Object Name, Length | Format-Table -AutoSize

if ($PublishGitHub) {
    Write-Host "Publishing GitHub Release $Tag..."
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & gh release view $Tag 1>$null 2>$null
    $exists = ($LASTEXITCODE -eq 0)
    $ErrorActionPreference = $prevEap

    if ($exists) {
        gh release upload $Tag $AppExe $LauncherExe $ZipPath $ScZipPath $SumsPath $ReleasesPath --clobber
    } else {
        gh release create $Tag $AppExe $LauncherExe $ZipPath $ScZipPath $SumsPath $ReleasesPath `
            --title "Insider Horizon Dynamic $Tag" `
            --notes $Notes `
            --latest
    }
    if ($LASTEXITCODE -ne 0) { throw "gh release publish failed ($LASTEXITCODE)" }
    Write-Host "Published GitHub Release $Tag successfully."
}
