# Insider Horizon Dynamic

Windows 11 system tray app and 5K color-grading engine that turns the static Microsoft Windows Insider Horizon themes (daylight + nighttime) into a live, solar-driven day/night theme with synced Windows accent colors and Light/Dark mode switching.

## What it does

- **5K pixel-exact sky/ribbon synthesis**: Extracts the sub-pixel horizon boundary, real cloud density from the daylight master, and real multi-spectral stars from the nighttime master (both 5000x2813). Renders all 10 solar phases (Deep Night, Pre-Dawn, Dawn, Sunrise, Morning, Daylight, Golden Hour, Sunset, Twilight, Blue Hour) plus smooth continuous blending in ~60 ms on CPU with triangular dithering to avoid OLED banding.
- **Apple-style Dusk & Dawn crossfade engine**: Automatically shifts to a 20-second micro-step crossfade cadence (configurable 10s to 60s, 400 steps per phase) whenever the sun is in the Dawn or Dusk twilight band (`-14.5°` to `+14.5°`), fading continuously via `IDesktopWallpaper` A/B slots. Also supports multi-step animated crossfades on manual phase jumps and wake-from-sleep, plus built-in **Preview Dusk Crossfade**, **Preview 24h Cycle**, and **Live Desktop Dusk Fade** demos.
- **Offline NOAA solar tracking**: Computes real sun elevation, sunrise, solar noon, and sunset for your coordinates with no API keys required. Also supports a Fixed Clock Schedule or Manual Phase Hold.
- **Color enhancement controls**: Includes three grading presets (`Vivid OLED`, `Balanced Natural`, `Electric Aurora`) plus live sliders for Vibrance, OLED Black Depth, and Horizon/Rim Glow.
- **Automatic Windows 11 color accenting**:
  - **Auto from Wallpaper Colors (default)**: Extracts the dominant vivid sky/horizon or ribbon accent directly from each rendered frame (including slider/preset shifts) and updates `AccentColor`, `ColorizationColor`, `AccentColorMenu`, `StartColorMenu`, `Hilight`, and the full 32-byte 8-shade `AccentPalette`.
  - **Keep Taskbar Accented in Daylight**: Keeps Windows 11 in Custom Dark Shell (`SystemUsesLightTheme=0`, `ColorPrevalence=1`) while apps still follow Light/Dark mode, so your Taskbar, Start menu, Titlebars, and Window borders stay accented with the live wallpaper colors all day and night.
  - Also supports **Windows Native Auto-Colorization** (`AutoColorization=1`), **Curated Sky & Horizon**, and **Curated Insider Emerald**, plus a one-click **Lock Dark Mode** toggle and automatic backup/restore of your original Windows theme registry settings.
- **Standalone `.theme` export**: Optionally writes enhanced Daylight, Sunset, and Nighttime `.theme` files into `%LOCALAPPDATA%\Microsoft\Windows\Themes\InsiderHorizonEnhanced`.

## Requirements

- Windows 11
- .NET 8 Desktop Runtime (`Microsoft.WindowsDesktop.App 8.0`)
- Microsoft Store `Windows Insider Horizon Theme` (daylight + nighttime) installed locally. The app auto-discovers both 5K masters from `%LOCALAPPDATA%\Microsoft\Windows\Themes\` (or you can place copies at `assets/source/horizon_day_orig.jpg` and `assets/source/horizon_night_orig.jpg`). Microsoft's original wallpaper images are not redistributed in this repository.

## Build & Install

```powershell
# Build and install to %LOCALAPPDATA%\InsiderHorizonDynamic\app, add Start Menu shortcut, register autostart, export .theme files, and launch
.\scripts\install.ps1 -ExportThemes
```

CLI flags supported by `InsiderHorizonDynamic.exe`:

- `--tray`: start minimized in the system tray (used by Windows autostart)
- `--apply-once`: compute the current solar state, apply wallpaper/accent/mode once, and exit
- `--export-themes`: export the enhanced Daylight, Sunset, and Nighttime Windows `.theme` files and exit
- `--render-verify --out <dir>`: render contact sheets and 5K verification samples for all grading presets

## License

Licensed under the GNU General Public License v3.0. See [LICENSE](LICENSE) for the full text.

Windows Insider Horizon source wallpapers are copyright Microsoft Corporation and are not included in this repository; this project reads them locally from your installed Microsoft Store themes.
