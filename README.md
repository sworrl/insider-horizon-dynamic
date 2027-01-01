# Insider Horizon Dynamic

<img src="assets/icon-256.png" alt="Insider Horizon Dynamic Icon" width="96" height="96">

Windows 11 system tray app, 5K OLED color-grading engine, and automatic accent color synchronizer built on top of Microsoft's static `Windows Insider Horizon Theme` (daylight and nighttime, both 5000x2813). It replaces the two separate static Microsoft Store themes with a continuous 10-phase solar cycle, Apple-style micro-step crossfades through Dawn and Dusk, and live Windows 11 Taskbar, Start, Titlebar, and `AccentPalette` color syncing derived directly from each rendered frame.

## Live Dusk Crossfade Demo

Continuous solar interpolation from Golden Hour (`+11°`) through Sunset, Civil Twilight, and Blue Hour into Deep Night (`-14°`), with the bottom bar showing the live auto-extracted Windows 11 accent color updating alongside the sky.

![Apple-style Dusk crossfade from Golden Hour through Sunset and Twilight to Deep Night](docs/media/dusk-crossfade-demo.gif)

## Control Panel Screenshots

Notice the native Windows 11 title bar updating live with the auto-extracted accent color for each solar phase (`#1683D4` Daylight Sapphire, `#DD610E` Sunset Coral, and `#0A9E4A` Deep Night Emerald).

### Daylight (`Auto Solar`, Live Sapphire Titlebar `#1683D4`)

![Insider Horizon Dynamic Control Panel in Daylight mode](docs/screenshots/control-panel-daylight.png)

| Sunset (`Auto #DD610E` Titlebar) | Deep Night (`Auto #0A9E4A` Titlebar) |
| --- | --- |
| ![Control Panel in Sunset mode with live orange titlebar](docs/screenshots/control-panel-sunset.png) | ![Control Panel in Deep Night mode with live emerald titlebar](docs/screenshots/control-panel-night.png) |

## All 10 Solar Phases and Grading Presets

### Vivid OLED 10-Phase Solar Cycle

![All 10 Vivid OLED solar phases from Deep Night to Blue Hour](docs/media/solar-phases-vivid-oled.jpg)

### Grading Preset Comparison (`Balanced Natural` vs `Vivid OLED` vs `Electric Aurora`)

![Comparison of Balanced Natural, Vivid OLED, and Electric Aurora presets on Deep Night and Sunset](docs/media/presets-comparison.jpg)

| # | Phase | Solar Elevation | Sky and Ribbon Treatment | Auto Accent | Curated Sky / Emerald | App Mode |
| --- | --- | --- | --- | --- | --- | --- |
| 01 | **Deep Night** | `< -12°` | OLED obsidian-indigo zenith, boosted real multi-spectral starfield, subtle moonlit clouds, deep velvety emerald shadows, glowing cyan-aqua valley crest | `#0A9E4A` | `#008B74` / `#00995C` | Dark |
| 02 | **Pre-Dawn** | `-12°` to `-6°` (rising) | Astronomical/nautical twilight indigo lifting behind the east ridge, fading stars, cool sapphire-teal ribbon fill | `#2F3AA6` | `#2969B0` / `#00917B` | Dark |
| 03 | **Dawn** | `-6°` to `-0.8°` (rising) | Velvet cobalt-plum zenith sweeping into rose-apricot horizon glow, real clouds under-lit rose-gold, warm mint-peach upper ribbon rim | `#CD2E1D` | `#B0526C` / `#099974` | Dark |
| 04 | **Sunrise** | `-0.8°` to `+6°` (rising) | Lavender-cerulean morning sky breaking into warm apricot-gold from the right slope, sunlit champagne-emerald specular valley sheen | `#2F4EA7` | `#C86B26` / `#0A965E` | Light |
| 05 | **Morning** | `+6°` to `+18°` (rising) | Bright azure-aqua sky with airy sunlit ivory horizon mist and dew-fresh spring-emerald ribbons | `#1486D7` | `#0088BA` / `#009A6A` | Light |
| 06 | **Daylight** | Solar noon peak | Deeper royal-cerulean sky fixing stock washout, crisp white cirrus clouds, higher shadow contrast and jewel-emerald/aqua ribbon clarity | `#1882D3` | `#0074D4` / `#008B58` | Light |
| 07 | **Golden Hour** | `+16°` to `+6°` (setting) | Deep cobalt zenith warming into syrupy honey-amber low in the valley, golden-emerald ribbon ridges | `#BF960D` | `#C27220` / `#108A4E` | Light |
| 08 | **Sunset** | `+6°` to `-0.8°` (setting) | Deep indigo zenith rolling through magenta-violet into blazing coral-orange horizon, backlit clouds, warm coral-gold specular reflection on the emerald valley saddle | `#DD610E` | `#C44736` / `#008D68` | Dark |
| 09 | **Twilight** | `-0.8°` to `-6°` (setting) | Electric indigo-violet sky with smoldering magenta-rose valley afterglow, emerging stars, orchid-violet rim reflection | `#B93281` | `#763DB0` / `#008A78` | Dark |
| 10 | **Blue Hour** | `-6°` to `-12°` (setting) | Deep cobalt-navy twilight with crisp stars, moonlit silver-blue wisps, luminous cyan-teal valley fading into Deep Night | `#1951A1` | `#1B6BB0` / `#00916A` | Dark |

Midday peak thresholds scale dynamically against today's actual solar noon altitude (`clamp(noonElev * 0.72, 10°, 22°)`), so northern winter days still reach full Daylight cleanly at solar noon.

## Gantry Launcher and Auto-Updater

Includes a native Rust **Gantry Launcher** (`insider-horizon-launcher.exe`, built on [sworrl/Gantry](https://github.com/sworrl/Gantry) `v0.3.0`) that tracks `https://github.com/sworrl/insider-horizon-dynamic/releases/latest/download/releases.json`, verifies SHA-256 checksums before swapping binaries in place, keeps `.bak` backups, and provides one-click cards for the Control Panel, background Solar Tray daemon, Windows `.theme` pack exporter, and update settings.

![Gantry Launcher for Insider Horizon Dynamic](docs/screenshots/gantry-launcher.png)

## One-Line Install (via Gantry)

Installs both `insider-horizon-launcher.exe` and single-file `InsiderHorizonDynamic.exe` into `%LOCALAPPDATA%\Programs\insider-horizon-dynamic` with SHA-256 verification against the latest [GitHub Release](https://github.com/sworrl/insider-horizon-dynamic/releases/latest). On first launch, the app automatically installs both free official Microsoft Store Insider Horizon themes (`9MZCR966GB9J` daylight and `9NT4725Q8N9H` nighttime) via `winget --source msstore` if missing and extracts their 5K masters directly from `.deskthemepack`:

```powershell
$env:GANTRY_REPO="sworrl/insider-horizon-dynamic"; irm https://raw.githubusercontent.com/sworrl/Gantry/main/scripts/install.ps1 | iex
```

## Quick Start and Build from Source

### Prerequisites

- Windows 11 (x64)
- Pure WPF + WIC + native Win32 (`Shell_NotifyIconW` tray, `[LibraryImport]` interop, source-generated `System.Text.Json`); zero WinForms or `System.Drawing`/GDI+ dependencies
- For the compact framework-dependent build (~470 KB): .NET 10 LTS or .NET 11 Desktop Runtime (Windows 11 does not ship .NET by default; project targets `net10.0-windows;net11.0-windows` with `RollForward=LatestMajor`, and the apphost prompts to install the runtime if missing)
- For zero prerequisites: download the self-contained release zip (`InsiderHorizonDynamic-v1.4.1-win64-self-contained.zip`) or pass `-SelfContained` to `scripts\install.ps1`
- Rust stable toolchain (`1.80+`, only needed when building `launcher/` from source)

Microsoft's two free official Store themes (`Windows Insider Horizon Theme, daylight` [`9MZCR966GB9J`] and `Windows Insider Horizon Theme, nighttime` [`9NT4725Q8N9H`]) are **auto-installed** via `winget --source msstore` and unpacked directly from their `.deskthemepack` CAB archives into `%LOCALAPPDATA%\InsiderHorizonDynamic\source\` (with a fallback that opens both Microsoft Store pages if `winget` is unavailable). Microsoft's original wallpaper images are not redistributed in this repository.

### Clone, Build, and Install (PowerShell)

```powershell
git clone https://github.com/sworrl/insider-horizon-dynamic.git
cd insider-horizon-dynamic
.\scripts\install.ps1 -ExportThemes
```

`scripts\install.ps1` builds single-file `InsiderHorizonDynamic.exe` and `insider-horizon-launcher.exe` into `%LOCALAPPDATA%\Programs\insider-horizon-dynamic\`, creates Start Menu shortcuts for both the app and Gantry Launcher, registers `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\InsiderHorizonDynamic` with `--tray`, exports standalone enhanced Windows `.theme` files, and launches the app.

Installer switches:

| Switch | Behavior |
| --- | --- |
| `-ExportThemes` | Also renders and exports standalone 5K Daylight, Sunset, and Nighttime `.theme` files into `%LOCALAPPDATA%\Microsoft\Windows\Themes\InsiderHorizonEnhanced\` |
| `-NoAutostart` | Skips writing the `HKCU\...\Run` startup entry |
| `-NoLaunch` | Builds and installs without launching immediately |
| `-SkipLauncher` | Builds and installs only `InsiderHorizonDynamic.exe` without compiling the Rust Gantry launcher |

### Packaging and Publishing a Gantry Release

```powershell
# Builds dist/InsiderHorizonDynamic.exe, dist/insider-horizon-launcher.exe, zip, SHA256SUMS.txt, and releases.json
.\scripts\publish-release.ps1 -Version "1.0.0"

# Same, plus uploads all release assets to GitHub Releases
.\scripts\publish-release.ps1 -Version "1.0.0" -PublishGitHub
```

## System Architecture

```mermaid
flowchart TD
    subgraph Clock["Solar & Schedule Engine"]
        S["SolarCalculator (Offline NOAA Elevation & Azimuth)"]
        L["LocationDetector (On-Demand IP Geolocation / Timezone Fallback)"]
        H["HorizonService (5s Heartbeat + PowerMode Resume + TimeChanged)"]
    end

    subgraph Render["5K Multithreaded OLED Pipeline"]
        M["Dual 5K Masters (Day + Night 5000x2813)"]
        D["Scene Decomposition (HorizonY Curve + Day.R Cloud Map + 13x13 Starfield)"]
        G["HorizonRenderer (Parallel Unsafe BGR24 + Sky-Bounce Specular + TPDF Dither)"]
        E["AccentColorExtractor (36-Bin HSL Sky/Ribbon Dominant Color)"]
    end

    subgraph Win11["Windows 11 Shell Integration"]
        W["IDesktopWallpaper COM (Alternating A/B Path for Native DWM Crossfade)"]
        R["WindowsThemeSync (DWM + 32-Byte AccentPalette + Personalize + Hilight)"]
        B["Original Theme Backup & One-Click Restore"]
    end

    subgraph UI["Desktop Interface & Gantry Updater"]
        T["TrayController (Dynamic Live Sky/Ribbon Icon + Quick Menu)"]
        P["MainWindow (WPF Dual-Layer Crossfade Stage + 24h Scrubber + Dusk Player)"]
        U["insider-horizon-launcher.exe (Gantry v0.3.0 Suite Launcher + SHA-256 Updater)"]
    end

    L --> S
    S --> H
    M --> D --> G
    H --> G
    G --> E
    G --> W
    E --> R
    H --> R
    R --> B
    H <--> T
    H <--> P
    U -->|"releases.json + SHA-256"| P
    U -->|"releases.json + SHA-256"| T
```

## How the 5K Pixel-Exact Pipeline Works

Because Microsoft rendered both the daylight and nighttime Insider Horizon 5000x2813 masters from the exact same 3D scene geometry, `HorizonRenderer.cs` decomposes the pair into physical layers rather than applying a flat global color filter:

1. **Sub-pixel horizon contour (`HorizonY[5000]`)**: Scans each of the 5,000 columns in the nighttime master for the sharp positive step discontinuity in the green channel between dark sky and the glowing ribbon crest (`max adjacent column jump <= 2 px`, zero failed columns), refines the sub-pixel crossing, and smooths with a Gaussian kernel for a 3-pixel antialiased sky/ribbon blend plus a subtle atmospheric light-wrap.
2. **Real cloud extraction and under-lighting**: In Microsoft's daylight master, clear sky pixels have `R = 0..1` while clouds scale smoothly up to `R = 217`. The renderer extracts `CloudDensity` directly from `Day.R`, denoises JPEG chroma artifacts with a 2D running-sum box filter, and computes vertical cloud density gradients (`CloudUnderlit`) so cloud undersides and thin wisps catch warm gold/coral light at Sunrise and Sunset while thick cloud cores hold cooler violet/indigo shadow.
3. **Real multi-spectral starfield**: Extracts Microsoft's actual tinted stars from the nighttime sky via a separable `13x13` local background subtraction (`max(0, Night - BlurredNight)`), gated above JPEG dark-sky compression noise and masked beneath dense clouds, then fades stars smoothly by solar elevation.
4. **Physically coupled ribbon speculars**: Uses `Day - Night` luminance deltas to identify 3D sun-facing crests (`sunHit`) and the glossy valley saddle (`valleyCyan`). During warm and twilight phases (`Dawn`, `Sunrise`, `Golden Hour`, `Sunset`, `Twilight`), the valley saddle's specular reflection shifts from cold daytime cyan to reflect the live sky color above while keeping the emerald ribbon body intact.
5. **OLED anti-banding dithering**: Applies deterministic Triangular-PDF (TPDF, `+/- 0.85/255`) dithering before 8-bit quantization so dark night and twilight gradients render cleanly on high-DPI OLED panels.

Measured full 5000x2813 (14.06 MP) CPU render times in Release build:

| Phase | Resolution | Render Time |
| --- | --- | --- |
| Daylight | 5000x2813 | ~51 ms |
| Sunset | 5000x2813 | ~99 ms |
| Sunrise | 5000x2813 | ~120 ms |
| Deep Night (incl. initial scene load) | 5000x2813 | ~311 ms |

## Apple-Style Dusk and Dawn Crossfade Engine

- **Automatic Twilight Micro-Crossfade**: A lightweight 5-second heartbeat watches solar elevation with near-zero idle CPU. While the sun sits between `-14.5°` and `+14.5°` (Dawn/Sunrise and Golden Hour/Sunset/Twilight/Blue Hour), the engine automatically switches from its 5-minute steady interval to a **20-second micro-step crossfade** (configurable to `10s`, `20s`, `30s`, or `60s`) with 400 interpolation steps per phase.
- **Native DWM Crossfade Slots**: Windows `IDesktopWallpaper.SetWallpaper` skips its GPU fade animation when handed the same file path twice. Alternating `active_horizon_a` and `active_horizon_b` triggers Windows 11's native smooth crossfade on every step. Twilight micro-steps encode fast Q97 5K JPEGs (~100 ms total render + write); steady daytime and nighttime frames write lossless 5K PNGs.
- **Smooth Phase Jumps and Resume**: Manual phase jumps and laptop wake-from-sleep events sweep through 5 eased intermediate crossfade frames instead of snapping abruptly.
- **Interactive Playback**: Use **Preview Dusk Crossfade** or **Preview 24h Cycle** inside the dual-layer WPF preview stage, or click **Live Desktop Dusk Fade** (also available from the system tray menu) to watch a live ~16-step dusk crossfade run across your actual Windows desktop and taskbar.

## Windows 11 Auto-Accent and Registry Behavior

Windows 11 accent syncing updates the full Shell/DWM color stack and broadcasts `WM_DWMCOLORIZATIONCOLORCHANGED`, `WM_SETTINGCHANGE("ImmersiveColorSet")`, and `WM_SETTINGCHANGE("WindowsThemeElement")`:

| Registry Path | Values Managed | Purpose |
| --- | --- | --- |
| `HKCU\Software\Microsoft\Windows\DWM` | `AccentColor`, `ColorizationColor`, `ColorizationAfterglow`, `ColorPrevalence` | Active title bars, window borders, and DWM colorization |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent` | `AccentColorMenu`, `StartColorMenu`, `AccentPalette` (32-byte 8-shade RGBA blob) | Taskbar, Start menu, Quick Settings, focus rings, and WinUI/Fluent controls |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize` | `AppsUseLightTheme`, `SystemUsesLightTheme`, `ColorPrevalence` | App/System Light & Dark mode and Taskbar accent prevalence |
| `HKCU\Control Panel\Colors` | `Hilight`, `HotTrackingColor` | Classic Win32 selection highlight and hover accents |
| `HKCU\Control Panel\Desktop` | `AutoColorization` | Toggled to `1` only when `Windows Native Auto-Colorization` mode is selected |

### Why "Keep Taskbar Accented in Daylight" Is On by Default

Windows 11 disables Taskbar and Start menu accent tinting (`Personalize\ColorPrevalence`) whenever `SystemUsesLightTheme = 1`. Leaving **Keep Taskbar accented in Daylight (Custom Dark Shell)** enabled keeps `SystemUsesLightTheme = 0` with `ColorPrevalence = 1` while still letting `AppsUseLightTheme` switch automatically between Light and Dark (unless **Lock Dark Mode** is checked). Uncheck it if you prefer a plain light taskbar during daytime.

### Accent Color Modes

1. **Auto from Wallpaper Colors (Recommended)**: Samples each rendered frame with a 36-bin perceptual HSL histogram (weighting horizon glow and warm twilight bands when bright, and glowing emerald ribbon ridges when the OLED night sky drops dark) and normalizes lightness/saturation for legible white titlebar text. During rapid twilight crossfades, broadcasts are throttled to perceptual color deltas `>= 9.0` to avoid UI stutter.
2. **Windows Native Auto-Colorization**: Enables Windows 11's built-in `AutoColorization = 1` so Windows Shell extracts the accent color itself on every wallpaper update.
3. **Curated Sky & Horizon Palette**: Uses hand-tuned hex accents per solar phase.
4. **Curated Insider Emerald Palette**: Stays within the green/teal/cyan Insider Horizon ribbon spectrum all day.

### Automatic Backup and Restore

Before its first write to Windows theme settings, the app saves an atomic baseline snapshot to `%LOCALAPPDATA%\InsiderHorizonDynamic\original_windows_theme_backup.json` and maintains a per-key change journal at `%LOCALAPPDATA%\InsiderHorizonDynamic\registry_change_journal.json`. Every modified value (including `DWM`, `Explorer\Accent`, `Themes\Personalize`, `Control Panel\Colors\Hilight`, `HotTrackingColor`, `AutoColorization`, and SPI fallback `WallpaperStyle`/`TileWallpaper`) records `ExistedBefore`, `PreviousValue`, `LastWrittenValue`, and `OwnedByApp`. Clicking **Restore Original** only reverts entries the app actually changed and still owns, deletes values that did not exist before first launch, and leaves settings modified outside the app untouched. Legacy backups from `v1.4.0` and earlier migrate automatically into the journal.

## CLI Flags and Configuration

Settings are stored at `%LOCALAPPDATA%\InsiderHorizonDynamic\settings.json`.

| Flag | Description |
| --- | --- |
| *(none)* | Starts the app (or focuses the already-running single instance) and opens the Control Panel |
| `--tray` | Starts minimized in the Windows System Tray (used by autostart) |
| `--install-themes` | Auto-installs missing Microsoft Store Horizon themes (`9MZCR966GB9J`, `9NT4725Q8N9H`) via `winget` and extracts both 5K masters from `.deskthemepack` |
| `--apply-once` | Computes the current solar phase, applies wallpaper/accent/mode once, and exits |
| `--export-themes` | Renders and exports standalone 5K Daylight, Sunset, and Nighttime `.theme` files and exits |
| `--render-verify --out <dir>` | Generates 10-phase preset contact sheets, 5K sample renders, and timing/auto-accent logs |
| `--render-docs` | Regenerates documentation grids and Dusk crossfade frames under `docs/media/` |

## Repository Layout

```text
InsiderHorizonDynamic.sln
assets/
  app.ico                                 # Multi-resolution app icon (16..256px)
  icon-256.png                            # README / badge icon
docs/
  media/                                  # Animated Dusk GIF, 10-phase grid, preset comparisons
  screenshots/                            # Live Control Panel and Gantry Launcher screenshots
launcher/
  Cargo.toml                              # Rust crate embedding sworrl/Gantry v0.3.0
  build.rs                                # Embeds assets/app.ico and VERSIONINFO resources
  src/main.rs                             # SuiteConfig, 4 launcher cards, install-dir & feed sync
scripts/
  install.ps1                             # Local build, install, shortcuts, autostart, and theme export
  publish-release.ps1                     # Single-file + Gantry build, SHA256SUMS, releases.json, gh release
src/InsiderHorizonDynamic/
  App.xaml / App.xaml.cs                  # Single-instance mutex, IPC show-window, CLI entrypoints
  Models/
    AppSettings.cs                        # Persistent JSON settings and grading signature
    SolarPhase.cs                         # 10 solar phase grading recipes and linear interpolator
  Engine/
    SolarCalculator.cs                    # Offline NOAA solar elevation, azimuth, and day-event solver
    HorizonRenderer.cs                    # 5K multithreaded sky/cloud/star/ribbon compositor + TPDF dither
    StoreThemeInstaller.cs                # Auto-installs official Store themes via winget & expands .deskthemepack
    AccentColorExtractor.cs               # Live 36-bin perceptual HSL wallpaper accent extractor
    HorizonService.cs                     # Twilight crossfade scheduler, A/B slot manager, and dusk demo
    WindowsThemeSync.cs                   # IDesktopWallpaper COM, 32-byte AccentPalette, DWM, backup/restore
    ThemeExporter.cs                      # Standalone Windows .theme pack generator
    LocationDetector.cs                   # On-demand IP geolocation with timezone longitude fallback
  UI/
    MainWindow.xaml / MainWindow.xaml.cs  # Dark WPF Control Panel, dual-layer crossfade preview, 24h scrubber
    TrayController.cs                     # Dynamic GDI tray icon and dark context menu
```

## License

Licensed under the GNU General Public License v3.0. See [LICENSE](LICENSE) for the full text.

Windows Insider Horizon source wallpapers are copyright Microsoft Corporation and are not included in this repository; this project reads them locally from your installed Microsoft Store themes.
