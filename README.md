<!-- Modified in 2026 by EmikoTabaka - Borderless Gaming Modern (.NET 8 x64 fork) -->
# Borderless Gaming Modern

[![CI](https://github.com/EmikoTabaka/BorderlessGaming-Modern/actions/workflows/ci.yml/badge.svg)](https://github.com/EmikoTabaka/BorderlessGaming-Modern/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/EmikoTabaka/BorderlessGaming-Modern?include_prereleases&label=Release)](https://github.com/EmikoTabaka/BorderlessGaming-Modern/releases/latest)
[![.NET 8.0](https://img.shields.io/badge/.NET-8.0%20Desktop-512BD4)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![Platform](https://img.shields.io/badge/Platform-Windows%20x64-0078D6)](#)
[![License: GPLv2](https://img.shields.io/badge/License-GPLv2-blue.svg)](LICENSE)

**Borderless Gaming Modern** is a native 64-bit `.NET 8` (`win-x64`) fork of `Borderless Gaming v9.6.0` built for Windows 10 and Windows 11 multi-monitor setups. It replaces legacy polling loops and 32-bit `.NET Framework` dependencies with an event-driven Win32 windowing engine, mixed-DPI positioning, resilient per-process audio muting, and a dark WebView2 interface that suspends itself in the system tray while you play.

> [!NOTE]
> **Unofficial Fork Disclaimer:** **Borderless Gaming Modern** is an independent community fork maintained by **EmikoTabaka** under the GNU General Public License v2.0 (GPLv2). It is not affiliated with, endorsed by, or connected to Andrew Sampson (`andrewmd5`) or the commercial Steam edition of *Borderless Gaming*.

---

## Why This Fork Exists

Upstream open-source `v9.6.0` served PC gamers well for years, but aged poorly on modern Windows 11 configurations:
- **32-bit `.NET Framework 4.8` & polling timers:** constant process polling and UI-thread sync-over-async waits could hang or miss fast-spawning game windows.
- **Mixed-DPI & secondary taskbars:** dragging or snapping borderless windows across 100% / 125% / 150% monitors often left 1–2 px borders, cursor offsets, or visible secondary taskbars.
- **Fragile binary config (`config.bin`) & bundled promotions:** binary serialization broke easily across versions, and old menus still carried promotional links.

This fork rewrites the desktop runtime on `.NET 8` (`win-x64`), stores profiles in clean human-readable JSON, runs 100% offline (aside from an optional 24 h GitHub release check), and keeps its folders, mutex, and startup entries isolated so it never conflicts with an existing `v9.6.0` installation.

---

## Screenshots

| Main Window (`Running Windows` + `.exe` chips & quick `+ Profile`) | Offline Multi-Launcher Library Scanner | Per-Game Profile Settings |
| :---: | :---: | :---: |
| ![Main window with live .exe chips and quick profile creation](docs/screenshots/main-window.png) | ![Offline game library scanner modal](docs/screenshots/library-scanner.png) | ![Per-game profile settings and positioning options](docs/screenshots/profile-settings.png) |

---

## Download & Installation

1. Download `BorderlessGaming-win-x64.zip` from the [Latest Release](https://github.com/EmikoTabaka/BorderlessGaming-Modern/releases/latest).
2. Extract the archive anywhere on your PC (the build is **self-contained**, so no `.NET 8` runtime installation is required).
3. Run `BorderlessGaming.exe` (Windows 10/11 already includes the Microsoft Edge WebView2 Runtime).

### Windows SmartScreen, SHA-256 & VirusTotal Verification

Release archives are unsigned open-source community builds (`GNU GPLv2`), so Windows Defender SmartScreen may display an *"Unknown publisher"* prompt on first launch. You can verify the archive before running it:

1. Download `BorderlessGaming-win-x64.zip.sha256` next to `BorderlessGaming-win-x64.zip` and compare hashes in PowerShell:
   ```powershell
   (Get-FileHash .\BorderlessGaming-win-x64.zip -Algorithm SHA256).Hash.ToLowerInvariant()
   Get-Content .\BorderlessGaming-win-x64.zip.sha256
   ```
2. Check **VirusTotal**: when automated CI submission is active, the release notes link the direct scan report (`https://www.virustotal.com/gui/file/<SHA256>`); otherwise, search the SHA-256 hash or upload the archive at https://www.virustotal.com/gui/home/search before extracting.
3. Once verified, choose **More info -> Run anyway** in SmartScreen (or unblock the `.zip` in File Properties before extracting).

---

## Features

- **Automatic & On-Demand Borderless Fullscreen:** strips window borders and extended frame styles cleanly, supports custom pixel bounds/margins, an interactive screen-region selector, and multi-monitor targeting (including `SuperSize` across displays).
- **Focus-Aware Cursor Lock & Background Audio Mute:** confines the mouse cursor to the active game window (`ClipCursor`, automatically releasing on `Alt+Tab`) and mutes background game audio across parent/child processes (such as Unreal Engine `*-Win64-Shipping.exe` workers), restoring audio automatically even if you switch headphones mid-session.
- **Live Running Windows + Offline Game Scanner:** separates currently open desktop windows from an optional offline library scanner for **Steam**, **Epic Games**, **GOG Galaxy**, and **Xbox / PC Game Pass**.
- **Smart Elevation Handling (`asInvoker`):** runs under standard user permissions by default, flags Administrator-elevated games blocked by Windows UIPI, and offers a one-click UAC restart when needed.
- **JSON Profiles & Drag-and-Drop Sharing:** import and export single profiles or full bundles (`.json`) with `Overwrite`, `KeepBoth`, or `Skip` conflict resolution.
- **Customizable Global Hotkeys & Gaming Controls:** interactive shortcut recorder in Settings, optional display-sleep prevention while a game is focused, per-profile CPU priority (`Normal`, `AboveNormal`, `High`), and monitor cycling.
- **12 Languages + Drop-In JSON Packs:** includes `EN` and `PL` plus 10 machine-assisted community packs (`DE`, `ES`, `FR`, `IT`, `JA`, `KO`, `RU`, `SL`, `ZH-CN`, `ZH-TW`) with automatic OS language detection on first run. Native-speaker improvements and custom `.json` overrides are supported without rebuilding (see [Languages/readme-how-to-translate.md](Languages/readme-how-to-translate.md)).

### Under the Hood

- **Win32 Event Hooks:** `SetWinEventHook` replaces legacy timer loops (`SlowWindowDetection` remains available as an optional fallback) and filters DWM cloaked (`DWMWA_CLOAKED`) and background shell windows.
- **Mixed-DPI & Independent Flip:** `PerMonitorV2` awareness with two-stage cross-DPI `SetWindowPos` relocation, `AutoScaleMode.None` physical pixel region selection, and primary + secondary taskbar (`Shell_SecondaryTrayWnd`) restoration guarantees.
- **Low Tray Overhead:** WebView2 assets are served locally with `DenyCors` host isolation, and minimizing to the tray suspends the renderer via `TrySuspendAsync()`.
- **Side-by-Side Isolation:** uses `%LocalAppData%\BorderlessGamingModern\`, mutex `Local\BorderlessGaming_Modern_SingleInstance_v1`, and startup key `BorderlessGamingModern`.

---

## Command-Line Flags

| Flag | Aliases | Description |
| :--- | :--- | :--- |
| `--minimize` | `-m`, `/m`, `/minimize` | Start directly minimized to the system tray and suspend WebView2 until opened |
| `--silent` | `-s`, `/s`, `/silent` | Suppress tray balloon notifications on startup and second-instance activation |
| `--portable` | `-p`, `/portable` | Store `config.json`, `settings.json`, `Languages\`, and `WebView2` cache beside the executable in `.\data\` |
| `--restart` | `/restart` | Internal handoff flag used when elevating to Administrator |

---

## Default Global Hotkeys

All shortcuts can be rebound or cleared in **Settings -> Global Hotkeys**:

| Action | Default Shortcut |
| :--- | :--- |
| Toggle borderless mode on active window | `Win + F6` |
| Toggle cursor clip lock in game window | `ScrollLock` |
| Toggle mute for foreground game process | `Win + ScrollLock` |
| Pause / resume automatic processing | Unbound |
| Move active window to next monitor | Unbound |

---

## Portable Mode & Storage Paths

In **Standard mode**, configuration (`config.json`, `settings.json`), WebView2 profiles (`WebView2\`, `WebView2-Admin\`), and user language overrides (`Languages\`) live inside **`%LocalAppData%\BorderlessGamingModern\`**.

To enable **Portable Mode** (storing all runtime files next to `BorderlessGaming.exe` in **`.\data\`**):
1. Create an empty `portable.flag` (or `portable.txt` / `.portable`) file next to `BorderlessGaming.exe`, **or**
2. Launch with `--portable` (or `-p` / `/portable`).

---

## Building, Testing & Publishing (`net8.0-windows`, `x64`)

Prerequisites: **.NET 8 SDK (`win-x64`)**, **Microsoft Edge WebView2 Runtime**, and optionally **Node.js 20+** (for JS syntax checks).

```powershell
# Restore dependencies
dotnet restore .\BorderlessGaming.sln
dotnet restore .\BorderlessGaming\BorderlessGaming.csproj -r win-x64

# Verify WebView2 JS syntax
node --check .\BorderlessGaming\UI\i18n.js
node --check .\BorderlessGaming\UI\app.js

# Build (Release, x64)
dotnet build .\BorderlessGaming.sln -c Release

# Run xUnit test suite
dotnet test .\BorderlessGaming.Tests\BorderlessGaming.Tests.csproj -c Release -m:1

# Publish self-contained win-x64 release folder + zip + SHA-256
.\publish-x64.ps1 -Version 1.0.0
```

---

## Documentation, Security & Notices

- [CONTRIBUTING.md](CONTRIBUTING.md) - local build setup, `Languages/` guidelines, and GPLv2 Section 2(a) checklist.
- [SECURITY.md](SECURITY.md) - private vulnerability reporting and Windows UIPI / WebView2 security boundaries.
- [CHANGELOG.md](CHANGELOG.md) - release history and comparison against upstream `v9.6.0`.
- [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) - runtime and NuGet license notices (`.NET 8`, `Microsoft.Web.WebView2`, `TaskScheduler`, and test-only dependencies).

---

## License & Attribution

Licensed under the **GNU General Public License, Version 2 (GPLv2)** - see [LICENSE](LICENSE).

Based on the original **Borderless Gaming (v9.6.0)** project (Copyright © 2014-2018 Andrew Sampson, [`andrewmd5/Borderless-Gaming`](https://github.com/andrewmd5/Borderless-Gaming)). Modified and modernized for `.NET 8` (`win-x64`) in 2026 by **EmikoTabaka**.
