#![cfg_attr(
    all(not(debug_assertions), target_os = "windows"),
    windows_subsystem = "windows"
)]

use gantry::{CardConfig, CardKind, SuiteConfig};
use std::path::{Path, PathBuf};

const APP_VERSION: &str = env!("CARGO_PKG_VERSION");
const APP_ICON_PNG: &[u8] = include_bytes!("../../assets/icon-256.png");
const DEFAULT_FEED_URL: &str =
    "https://github.com/sworrl/insider-horizon-dynamic/releases/latest/download/releases.json";

fn local_data_root() -> PathBuf {
    std::env::var("LOCALAPPDATA")
        .map(|p| PathBuf::from(p).join("InsiderHorizonDynamic"))
        .unwrap_or_else(|_| std::env::temp_dir().join("insider-horizon-dynamic"))
}

fn default_programs_dir() -> PathBuf {
    std::env::var("LOCALAPPDATA")
        .map(|p| PathBuf::from(p).join("Programs").join("insider-horizon-dynamic"))
        .unwrap_or_else(|_| local_data_root().join("app"))
}

fn sync_launcher_install_dir(launcher_dir: &Path, install_dir: &Path, feed_url: &str) {
    let exe_args: Vec<String> = std::env::args().collect();
    if exe_args
        .iter()
        .any(|a| a == "--install-dir" || a == "--self-test-update" || a == "--version" || a == "-V")
    {
        return;
    }
    if !install_dir.join("InsiderHorizonDynamic.exe").exists() {
        return;
    }

    let state_path = launcher_dir.join("installed.json");
    let mut val = std::fs::read_to_string(&state_path)
        .ok()
        .and_then(|s| serde_json::from_str::<serde_json::Value>(&s).ok())
        .unwrap_or_else(|| serde_json::json!({}));
    let Some(obj) = val.as_object_mut() else {
        return;
    };

    let saved_dir = obj
        .get("install_dir")
        .and_then(|v| v.as_str())
        .unwrap_or("");
    let needs_dir = saved_dir.trim().is_empty()
        || !Path::new(saved_dir).join("InsiderHorizonDynamic.exe").exists();
    let saved_feed = obj.get("feed_url").and_then(|v| v.as_str()).unwrap_or("");
    let needs_feed = saved_feed.trim().is_empty();

    if !needs_dir && !needs_feed {
        return;
    }

    if needs_dir {
        obj.insert(
            "install_dir".into(),
            serde_json::Value::String(install_dir.to_string_lossy().into_owned()),
        );
    }
    if needs_feed {
        obj.insert(
            "feed_url".into(),
            serde_json::Value::String(feed_url.to_string()),
        );
    }
    if !obj.contains_key("channel") {
        obj.insert("channel".into(), serde_json::Value::String("stable".into()));
    }
    if !obj.contains_key("auto_check") {
        obj.insert("auto_check".into(), serde_json::Value::Bool(true));
    }
    if !obj.contains_key("autostart_server") {
        obj.insert("autostart_server".into(), serde_json::Value::Bool(false));
    }

    let _ = std::fs::create_dir_all(launcher_dir);
    if let Ok(pretty) = serde_json::to_string_pretty(&val) {
        let tmp = state_path.with_extension("json.tmp");
        if std::fs::write(&tmp, &pretty).is_ok() && std::fs::rename(&tmp, &state_path).is_err() {
            let _ = std::fs::write(&state_path, &pretty);
            let _ = std::fs::remove_file(&tmp);
        }
    }
}

fn build_config() -> SuiteConfig {
    let root = local_data_root();
    let launcher_dir = root.join("launcher");
    let exe_sibling_dir = std::env::current_exe().ok().and_then(|p| {
        let dir = p.parent()?.to_path_buf();
        if dir.join("InsiderHorizonDynamic.exe").exists() {
            Some(dir)
        } else {
            None
        }
    });
    let install_dir = exe_sibling_dir.unwrap_or_else(default_programs_dir);
    sync_launcher_install_dir(&launcher_dir, &install_dir, DEFAULT_FEED_URL);

    SuiteConfig {
        suite_name: "INSIDER HORIZON".into(),
        suite_tagline: "5K OLED SOLAR THEME & AUTO-ACCENT SUITE".into(),
        author_badge: "BY SWORRL".into(),
        app_slug: "insider-horizon-dynamic".into(),
        default_install_dir_name: "insider-horizon-dynamic".into(),
        launcher_component_id: "insider-horizon-launcher".into(),
        launcher_exe_name: "insider-horizon-launcher.exe".into(),
        linux_launcher_exe_name: None,
        github_owner: "sworrl".into(),
        github_repo: "insider-horizon-dynamic".into(),
        pinned_thumbprint: String::new(),
        icon_path: None,
        app_version: APP_VERSION.into(),
        version_bin_name: "insider-horizon-launcher".into(),
        feed_url_override: Some(DEFAULT_FEED_URL.into()),
        data_dir_override: Some(launcher_dir),
        app_data_root_override: Some(root),
        window_title_override: Some("Gantry Launcher for Insider Horizon Dynamic".into()),
        startup_reg_override: Some("InsiderHorizonLauncher".into()),
        app_icon_bytes: Some(APP_ICON_PNG.to_vec()),
        managed_server: None,
        cards: vec![
            CardConfig {
                id: "insider-horizon-app".into(),
                prefix: "INSIDER".into(),
                suffix: "Horizon".into(),
                accent: "#00c48c".into(),
                exe_name: Some("InsiderHorizonDynamic.exe".into()),
                linux_exe_name: None,
                kind: CardKind::Executable,
                subtitle: "5K OLED solar control panel & live scrubber".into(),
                description: "Adjust color grading presets, scrub the 24-hour solar arc, play live dusk crossfades, and tune Windows 11 auto-accent syncing.".into(),
                action_label: Some("LAUNCH".into()),
                url: None,
                args: vec![],
                badge_text: None,
                icon_bytes: Some(APP_ICON_PNG.to_vec()),
            },
            CardConfig {
                id: "insider-horizon-tray".into(),
                prefix: "SOLAR".into(),
                suffix: "Tray".into(),
                accent: "#1882d3".into(),
                exe_name: Some("InsiderHorizonDynamic.exe".into()),
                linux_exe_name: None,
                kind: CardKind::Executable,
                subtitle: "Background dusk crossfade & auto-accent daemon".into(),
                description: "Starts minimized in the Windows system tray and smoothly transitions wallpaper and accent colors on the solar clock.".into(),
                action_label: Some("START TRAY".into()),
                url: None,
                args: vec!["--tray".into()],
                badge_text: None,
                icon_bytes: Some(APP_ICON_PNG.to_vec()),
            },
            CardConfig {
                id: "insider-horizon-themes".into(),
                prefix: "THEME".into(),
                suffix: "Pack".into(),
                accent: "#dd610e".into(),
                exe_name: Some("InsiderHorizonDynamic.exe".into()),
                linux_exe_name: None,
                kind: CardKind::Executable,
                subtitle: "Standalone Windows 11 .theme exporter".into(),
                description: "Renders and exports 5K Vivid OLED Daylight, Sunset, and Nighttime .theme files into Windows Personalization.".into(),
                action_label: Some("EXPORT".into()),
                url: None,
                args: vec!["--export-themes".into()],
                badge_text: None,
                icon_bytes: Some(APP_ICON_PNG.to_vec()),
            },
            CardConfig {
                id: "insider-horizon-launcher".into(),
                prefix: "GANTRY".into(),
                suffix: "Updater".into(),
                accent: "#f59e0b".into(),
                exe_name: Some("insider-horizon-launcher.exe".into()),
                linux_exe_name: None,
                kind: CardKind::Launcher,
                subtitle: "SHA-256 verified GitHub Releases self-updater".into(),
                description: "Checks sworrl/insider-horizon-dynamic releases.json, verifies SHA-256 hashes, backs up prior builds, and updates binaries in place.".into(),
                action_label: Some("SETTINGS".into()),
                url: None,
                args: vec![],
                badge_text: None,
                icon_bytes: Some(APP_ICON_PNG.to_vec()),
            },
        ],
    }
}

fn main() {
    std::process::exit(gantry::run_cli(build_config()));
}
