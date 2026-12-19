<div align="center">

<img src="NagaPreview/Assets/naga-128.png" alt="Naga Preview logo" width="112" height="112">

# Naga Preview

**A lightweight multiboxing companion for EVE Online on Windows.**
Live client previews, per-character alerts for incoming damage, EWAR and low tank, intel-channel and killboard warnings, module icons, and global hotkeys.

[![Build](https://github.com/bjardgjallarhorn-code/naga-preview/actions/workflows/build.yml/badge.svg)](https://github.com/bjardgjallarhorn-code/naga-preview/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-0F5C63.svg)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/bjardgjallarhorn-code/naga-preview?color=3FE0C8&label=release)](https://github.com/bjardgjallarhorn-code/naga-preview/releases/latest)
![Platform: Windows 10/11 · Linux](https://img.shields.io/badge/platform-Windows%2010%2F11%20%C2%B7%20Linux-15213F.svg)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4.svg)

[Download](https://github.com/bjardgjallarhorn-code/naga-preview/releases/latest) · [Features](#features) · [Install](#install) · [Build from source](#build-from-source) · [Changelog](CHANGELOG.md) · [All versions](#version-history)

</div>

---

> **Not affiliated with CCP Games.** Naga Preview is an independent, community project. It is not affiliated with, endorsed by, or connected to CCP Games, EVE Online, or EVE-O Preview. See [Disclaimer](#disclaimer).

## Why Naga Preview

Running several EVE clients at once means you can only watch one of them. Naga Preview shows a small live picture of every client, and tells you which one needs you: someone is shooting at it, it has been tackled, its shield is low, or a hostile was reported next door.

- **Light on your machine.** Previews are drawn by Windows (DWM), not captured frames. Quiet previews cost nothing; log polling is metadata-only and tested at about 300,000 lines a second.
- **Plain, readable alerts.** Soft edge glows, short labels (`SCRAM`, `NEUT`, `JAMMED`, `LOW ARMOR`) and a banner for intel. Nothing covers the client.
- **Safe by design.** It reads EVE's own log files and shows what Windows already draws. No injection, no memory reading, no screen scraping, no input to the game. See [Policy and safety](#policy-and-safety).

## Features

| Area | What you get |
|---|---|
| **Previews** | Live DWM thumbnails per client, drag to place, positions remembered per character, arrange in a grid, always-on-top, multi-monitor and mixed-DPI aware. |
| **Switching** | Global hotkeys: switch by character, by list position, or next/previous client. Drag-to-reorder client order with per-character hotkeys. Razer Naga side buttons work when mapped to keys. |
| **Combat alerts** | Read from the game log: incoming damage (red), point/scram (yellow), web (purple), neut/nos (orange), ECM (cyan), each as its own glow and label. |
| **Tank alerts** | Low shield / armor / hull from ship profiles and an optional external status feed, plus an approximate log-based HP estimate. Overlay bars on every preview. |
| **Intel monitoring** | Watches your intel channels and raises an Intel Alert when a report names a system within 0-5 jumps of a character, using the built-in stargate map. |
| **Abyssal / WH alerts** | Measures intel from the last known-space system when a character is in a wormhole or Abyssal deadspace. |
| **Killboard intel** | Optional alerts for kills near your characters from zKillboard's public feed. Capped at 1 request per second, keeps nothing on disk, deletes all data after 15 minutes. Off by default. |
| **Active Alerts** | Module icons beside each preview: lit when the log shows the module working, red when the log reports a failure or it goes quiet. Full module list from EVE static data. |
| **Zoomed module view** | Show a chosen part of a client (module rack, Local list) as a strip, or as the whole preview, resized to its shape. |
| **Performance** | Minimize inactive clients, idle auto-minimize, "Active" per character, software rendering for the app's own windows. |
| **Sounds** | Built-in alert sounds made for the project, Windows sounds, or your own WAV file (rewritten as a clean copy; MP3/FLAC/M4A are opt-in). Per-alert volume. |
| **Stability** | Safety net with `crash.log`, automatic restart if WPF's render thread dies, crash-report collector script. |

Everything is configurable from a tabbed settings window. The full per-version manual is in [`NagaPreview/README.md`](NagaPreview/README.md).

## Install

**Requirements:** Windows 10 or 11 (x64). No admin rights and no separate .NET install; the runtime is built into the download.

1. Download `NagaPreview-vX.Y.Z-win-x64.zip` from the [latest release](https://github.com/bjardgjallarhorn-code/naga-preview/releases/latest).
2. Extract the zip.
3. Double-click **`Install.cmd`**. It copies the app to `%LOCALAPPDATA%\Programs\NagaPreview`, adds Start menu and desktop shortcuts and an entry in *Settings > Apps*, and starts it.

Or skip installing and run `NagaPreview.exe` straight from the extracted folder. To uninstall, use *Settings > Apps > Naga Preview* or `Uninstall.cmd`. Your settings (`%LOCALAPPDATA%\NagaPreview\settings.json`) are kept.

Start one or more EVE clients in windowed or fixed-window mode, then start Naga Preview. Detected clients appear in the list and as previews automatically.

### Linux

**Requirements:** any desktop (KDE Plasma, GNOME, Cinnamon, Xfce...) on X11 or Wayland (through XWayland), GTK 3, and EVE running under Steam / Proton, Lutris, Bottles or Wine. No root needed and no separate .NET install.

1. Download `NagaPreview-vX.Y.Z-linux-x64.tar.gz` from the [latest release](https://github.com/bjardgjallarhorn-code/naga-preview/releases/latest) and unpack it.
2. Run `./install.sh` in the unpacked folder. It installs to `~/.local/opt/naga-preview`, adds `naga-preview` to `~/.local/bin` and a menu entry.
3. Start **Naga Preview** from your applications menu.

It finds EVE's logs inside the Wine / Proton prefix by itself. Same features and settings as on Windows; Linux specifics and known limits are in [NagaPreview.Linux/README.md](NagaPreview.Linux/README.md).

### Verifying a download

Releases from v0.14.2 on are built by GitHub Actions from the tagged source, not on a personal PC. Each release page lists the checks:

```powershell
# 1. The zip was built by this repository's release workflow (needs the GitHub CLI: winget install GitHub.cli)
gh attestation verify .\NagaPreview-vX.Y.Z-win-x64.zip --repo bjardgjallarhorn-code/naga-preview

# 2. The zip matches the checksum published in SHA256SUMS.txt on the release page
(Get-FileHash .\NagaPreview-vX.Y.Z-win-x64.zip -Algorithm SHA256).Hash
```

The Linux tarball has the same two checks: `gh attestation verify NagaPreview-vX.Y.Z-linux-x64.tar.gz --repo bjardgjallarhorn-code/naga-preview`, and `sha256sum -c SHA256SUMS-linux.txt`.

`NagaPreview.exe` is **not code-signed yet**, so Windows SmartScreen may warn the first time you run it; the two checks above are the way to confirm what you downloaded (see [SECURITY.md](SECURITY.md)). Older releases (v0.14.1 and before) were built locally and have a checksum but no attestation.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows (the app uses WPF and DWM).

```powershell
git clone https://github.com/bjardgjallarhorn-code/naga-preview.git
cd naga-preview\NagaPreview
dotnet build -c Release
dotnet run -c Release
```

Build the distributable (self-contained single-file `.exe` plus installer, zipped into `dist\`):

```powershell
.\build-release.cmd
```

No SDK yet? Install it from Microsoft: `winget install Microsoft.DotNet.SDK.10` or the [download page](https://dotnet.microsoft.com/download/dotnet/10.0). The build script never downloads or runs an installer itself.

**Linux** (any distribution with the .NET 10 SDK, e.g. `sudo apt install dotnet-sdk-10.0`):

```bash
dotnet run --project NagaPreview.Linux -c Release   # run from source
./build-linux.sh                                      # tarball with installer in dist/
```

### Repository layout

```
NagaPreview/        The Windows app (C#, WPF, .NET 10)
  Services/         Log monitors, intel engine, killboard feed, hotkeys, DWM helpers
  Models/           Settings and data types
  Windows/          Preview, overlay and dialog windows
  Data/             EVE static data used at runtime (stargate map, module and ship names)
  Sounds/           Built-in alert sounds and the script that generated them
  Assets/           Logo and icon builder
NagaPreview.Linux/  The Linux app (X11 / XComposite, Cairo, Pango, GTK 3); shares NagaPreview/Models and Services
  App/              App logic and settings window, one file per tab
  Windows/          Preview window, module-area picker, ship profiles
  Platform/         X11, window manager, capture, hotkeys, sounds, log folder detection
  packaging/        install.sh, uninstall.sh, desktop entry
LogReplayTest/      Console harness that replays real EVE logs through the parsers
installer/          Per-user installer scripts shipped inside each release zip
scripts/            Diagnostics (clients, windows, crash report)
docs/               Log formats and design notes
build-release.ps1   Builds and packages a local release zip with SHA-256 sums (official releases come from CI)
build-linux.sh      Builds and packages the Linux tarball
```

### Testing

`LogReplayTest` replays EVE game and chat logs line by line through the same parsers the app uses and checks alert accuracy. It runs on any OS:

```powershell
dotnet run --project LogReplayTest -c Release
```

## Documentation

- [Full manual and per-version notes](NagaPreview/README.md)
- [EVE game log grammar](docs/eve-gamelog-format.md): what the combat log does and does not contain
- [EVE chat log format and intel matching](docs/eve-chatlog-format.md)
- [Killboard intel design](docs/killboard-intel-design.md): request pacing, data handling, safety rules
- [Changelog](CHANGELOG.md)

## Version history

Every build is kept as a release: <https://github.com/bjardgjallarhorn-code/naga-preview/releases>

| Version | Date | Highlights |
|---|---|---|
| [0.14.3](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.14.3) | 2026-12-18 | Linux: intel/tank alert sound plays even when the desktop has no event sounds; clearer sound names |
| [0.14.2](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.14.2) | 2026-12-18 | Security hardening: verified release builds, input limits, safer custom sounds |
| [0.14.1](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.14.1) | 2026-12-13 | Stability: safety net, auto-restart, new logo, crash fix |
| [0.14.0](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.14.0) | 2026-12-05 | Killboard intel, Sounds tab |
| [0.13.1](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.13.1) | 2026-11-25 | Resize preview to the chosen area |
| [0.13.0](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.13.0) | 2026-11-25 | Abyssal / wormhole alerts |
| [0.12.5](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.12.5) | 2026-11-25 | Show only the chosen area |
| [0.12.4](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.12.4) | 2026-11-24 | Custom active-client glow colour |
| [0.12.3](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.12.3) | 2026-11-24 | Active client glow |
| [0.12.2](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.12.2) | 2026-11-24 | Mixed-DPI overlay fix |
| [0.12.1](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.12.1) | 2026-11-24 | Overlay placement fix |
| [0.12.0](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.12.0) | 2026-11-23 | Warning redesign: soft glows, labels, Intel Alert banner |
| [0.11.0](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.11.0) | 2026-11-23 | Client Order tab, zoomed module view |
| [0.10.0](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.10.0) | 2026-11-23 | Active Alerts (module icons) |
| [0.9.0](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.9.0) | 2026-11-23 | Intel Monitoring |
| [0.8.2](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.8.2) | 2026-11-23 | Active checkbox, idle auto-minimize |
| [0.8.1](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.8.1) | 2026-11-23 | Minor build (no separate release notes) |
| [0.8.0](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.8.0) | 2026-11-23 | Hotkeys tab, auto-minimize |
| [0.7.2](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.7.2) | 2026-11-22 | Layered combat alert rings |
| [0.7.1](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.7.1) | 2026-11-22 | Client list and checkbox fixes |
| [0.7.0](https://github.com/bjardgjallarhorn-code/naga-preview/releases/tag/v0.7.0) | 2026-11-22 | Performance pass, real-log parsing fixes |

The repository's source history starts at v0.14.1. Older releases are the original build archives, kept for reference.

## Policy and safety

Naga Preview is meant only for previewing clients and switching between them by hand, plus reading files EVE writes for you.

- It does **not** inject into the game, read game memory, scrape the screen, simulate gameplay, or send input to several clients at once.
- The only network access is the optional killboard feed (off by default), limited to 1 request per second, and it stores nothing on disk.
- Check CCP's current EULA and third-party policies yourself before use. You are responsible for how you use any tool with the game.

Known limits: the game log never records webs, damps, target painters or the *end* of an effect, so those alerts are best-effort. HP from logs is an estimate, never a survival indicator. DWM thumbnails can be blank for minimized clients or protected content.

## Roadmap

- Linux: testing against real EVE clients on KDE, GNOME and Wayland (see [NagaPreview.Linux/TESTING.md](NagaPreview.Linux/TESTING.md)).
- A solution file.
- Screenshots and a short demo clip for this page.

## Contributing

Bug reports and pull requests are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) first, and use the [issue templates](https://github.com/bjardgjallarhorn-code/naga-preview/issues/new/choose). Security reports: see [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE). Third-party data and trademarks are covered in [NOTICE.md](NOTICE.md).

## Disclaimer

EVE Online, the EVE logo, EVE and all associated logos and designs are the intellectual property of CCP hf. All artwork, screenshots, characters, vehicles, storylines, world facts or other recognizable features of the intellectual property relating to these trademarks are likewise the intellectual property of CCP hf. Naga Preview is not endorsed by or affiliated with CCP hf. Data taken from EVE's static data export is used under CCP's developer license terms.
