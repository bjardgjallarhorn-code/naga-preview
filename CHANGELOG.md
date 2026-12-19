# Changelog

All notable changes to Naga Preview. Dates are the build dates of the release archives.
The repository's source history begins at v0.14.1; earlier entries describe builds that are kept as release archives only.

## [0.14.3] - 2026-12-18 - Linux: alert sound fix
Linux only; the Windows app is unchanged apart from the version number.
- **Fixed: the Intel alert (and Low shield / armor / hull) sound could be silent.** These play the desktop's own event sounds through `canberra-gtk-play`. When the desktop can't play one (no sound theme installed, or event sounds switched off, common on KDE and minimal installs), that program exits with an error, and Naga Preview took no notice. It now plays the matching built-in sound instead (Intel alert: Red alert klaxon; low tank: Triple beep) and the Sounds tab says why.
- The desktop sound choices are named *Desktop sound: Warning / Critical alert / Information / Question / Bell*. The Intel alert default used to be shown as "Desktop: Error", so the Test button's line "Played the Intel alert sound: Desktop: Error" looked like a fault report.
- The Test button now writes "Testing the ... sound" before playing, so a problem found while playing replaces that line instead of being hidden by it. Same when you pick a new sound.

## Linux version (first released with 0.14.2)
- **Naga Preview for Linux** (`NagaPreview.Linux/`): the full feature set of v0.14.2 on any Linux desktop, X11 or Wayland (through XWayland), for EVE under Steam / Proton, Lutris, Bottles or Wine. Live previews via XComposite, scaled on the X server; same warnings, intel, Killboard, module icons, zoomed module view, hotkeys, client order, auto-minimize, sounds and settings format as Windows.
- Includes the v0.14.2 hardening: capped log lines and bounded killboard reads (shared code), and custom sounds that are WAV only by default, rewritten by SafeWav, with *Also allow other formats* on the Sounds tab.
- Finds EVE's log folder inside the Wine / Proton prefix automatically (or set it on the Performance tab). Preview refresh rate setting. Creates `~/.local/share` when a fresh account has none, so settings never land in the folder the app was started from.
- `build-linux.sh` builds a tarball with `install.sh` / `uninstall.sh`; CI builds the Linux app and runs the shared-code tests (including `hardening`) on Linux; tagged releases attach the Linux tarball with its own checksum file and build provenance attestation.
- Shared fix: a log's start time is read from EVE's file name (`LogFileTime`, taken as the end of the named second), because Linux often reports the last write as the creation time, which could replay old intel. No change on Windows. The `hardening` test logs are now named for the current time, as EVE names them.
- Fixed (both): channels you had just added stayed listed under "Channels found in your chat logs".

## [0.14.2] - 2026-12-18 - Security hardening
Fixes the findings of a source review of v0.14.1.
- **Release builds are verifiable (high).** Releases are built by GitHub Actions on a tag from `main` only, with pinned actions, a deterministic build, `SHA256SUMS.txt` and a signed build provenance attestation (`gh attestation verify`). Local `build-release.ps1` zips are labelled as local builds and get their own checksum file. `publish-releases.ps1` marks the archived v0.7.0-v0.14.1 zips as locally built and adds their SHA-256.
- **No more download-and-execute installer (high).** `install-dotnet-sdk.cmd/.ps1` (it downloaded and ran Microsoft's `dotnet-install.ps1`) are removed. `build-release.ps1` now only uses an SDK you installed yourself (winget or the Microsoft download page) and prefers the one on PATH or in Program Files over a per-user folder.
- **Log lines are capped (medium).** A game or chat log line longer than 8,192 characters, or a file that never writes a newline, is skipped up to its next newline instead of being held in memory. It is counted in `SkippedLines` and reported once to `crash.log`; the next normal line reads as usual.
- **Killboard responses are bounded (medium).** Only `https://r2z2.zkillboard.com/ephemeral/` is requested; redirects are refused; a body is read in pieces and dropped once it passes 2 MB after decompression (4 KB for `sequence.json`), so a decompression bomb costs about 2 MB at most; headers and body together get 20 seconds; text must be valid UTF-8; JSON deeper than 24 levels is refused; out-of-range numbers no longer wrap around into real system ids.
- **Distribution authenticity (medium).** The release workflow signs `NagaPreview.exe` with Authenticode when a certificate is configured (secrets `WINDOWS_SIGNING_CERT_PFX_BASE64` and `WINDOWS_SIGNING_CERT_PASSWORD`) and always attests the zip. `Install.cmd` prints the exe's SHA-256 and signature state and stops if a signature is present but invalid. Until a certificate is configured the exe is still unsigned; see `SECURITY.md`.
- **Custom sounds are rewritten (low).** A custom WAV is read by Naga Preview (strict header checks, PCM or float, 8-96 kHz, mono or stereo) and saved as a plain 16-bit WAV of at most 8 seconds, so Windows' decoders only see a file Naga Preview made. MP3, WMA, M4A/AAC, FLAC and OGG/Opus are now off by default; tick *Also allow other formats* on the Sounds tab to use them (Windows decodes those directly). An MP3 chosen in an earlier version plays again once that box is ticked.
- Tests: `LogReplayTest -- hardening` (oversized lines, bounded reads, gzip bomb, address allow-list, number ranges, WAV refusals and a 20,000-file fuzz run) runs in CI with the stability and killboard tests.

## [0.14.1] - 2026-12-13 - Stability
- Safety net: unexpected errors (an odd game-log line, one preview failing to draw) go to `%LOCALAPPDATA%\NagaPreview\crash.log` and are skipped. Same error logged at most once a minute; file capped at 1 MB. Performance tab > Stability shows the count and opens the folder.
- Automatic restart (on by default) if the window system itself fails, at most 3 times in 10 minutes.
- Fixed: a combat line like "Your misses ..." with no weapon name crashed the log parser.
- Heavy fights: a warning glow restarts its flash at most once per 1.2 s cycle; attacker count never adds warnings.
- `diagnose-crash.cmd` collects Windows crash records, graphics driver resets and `crash.log` into `crash-report.log` (read-only).
- New logo on the exe, taskbar, title bar, Start menu, shortcuts, Apps list and window header; window chrome uses the logo's navy and teal.
- Crash cause fixed: WPF's render thread failed on the GPU (`UCEERR_RENDERTHREADFAILURE`). The app's own windows now draw on the CPU by default (switchable); live previews are drawn by Windows either way.

## [0.14.0] - 2026-12-05 - Killboard intel and alert sounds
- Killboard intel (off by default): alerts for ship losses within 0-5 jumps of a character, from zKillboard's public R2Z2 feed. At most 1 request per second, backs off on 403/429 and errors, keeps only a small in-memory summary of each kill, deletes it after 15 minutes, never writes to disk.
- New Sounds tab: per-alert sound and volume, five built-in sounds made for the project, Windows sounds, or a custom WAV/MP3/WMA/M4A/AAC/FLAC file (cut off after 8 s).

## [0.13.1] - 2026-11-25
- Option to resize a preview to the shape of the chosen area (for example a tall, narrow Local list). Implies "Show only this area".

## [0.13.0] - 2026-11-25 - Abyssal / WH alerts
- New tab. Intel is measured from each character's last known-space system while it is in a wormhole or Abyssal deadspace. Optional alerts when a report names the wormhole you are in.

## [0.12.5] - 2026-11-25
- Option to show only the chosen area as the whole preview picture, with warnings and icons on top.

## [0.12.4] - 2026-11-24
- Customizable active-client glow colour (presets or any `#RRGGBB`).

## [0.12.3] - 2026-11-24
- Active client glow: soft pulsing green glow on the client you are in; options to disable it or the pulse.

## [0.12.2] - 2026-11-24
- Fixed: warning layer shrinking or drifting when a preview moved between monitors with different display scaling. Overlays are now placed in exact screen pixels and re-checked twice a second.

## [0.12.1] - 2026-11-24
- Fixed: warning layer floating away from its preview on monitors with different scaling from the main one.

## [0.12.0] - 2026-11-23 - Warning redesign
- Soft edge glows replace hard rings; labels with icons for SCRAM, POINT, WEB, NEUT, NOS, JAMMED, LOCKS BROKEN and low tank.
- Intel Alert banner replaces CHECK LOCAL and shows the report, system, distance, channel and reporter.
- Text scales with the preview; the picture fills the preview; Bahnschrift with Segoe UI fallback.

## [0.11.0] - 2026-11-23 - Client order and zoomed module view
- Client Order tab: drag to order clients, per-character hotkeys, previews can swap places with the order. No cap on client count.
- Zoomed module view: a live enlarged strip of part of each client, usually the module rack.

## [0.10.0] - 2026-11-23 - Active Alerts
- Module icons beside each preview, lit from game-log activity and flashing red on logged failures or quiet-time warnings. Full module catalogue (2,373 modules in 72 groups) from EVE static data.

## [0.9.0] - 2026-11-23 - Intel Monitoring
- Watches intel chat channels and alerts when a report is within 0-5 jumps of a character, using each character's Local log for its position and a built-in stargate map (5,268 systems, 6,991 gates).

## [0.8.2] - 2026-11-23
- Per-preview Active checkbox; idle auto-minimize after 5 minutes without a game-log line; "Client Minimized" badge; off-screen preview positions are pulled back on-screen.

## [0.8.1] - 2026-11-23
- Minor build (no separate release notes).

## [0.8.0] - 2026-11-23 - Hotkeys tab and auto-minimize
- Hotkeys tab with global bindings: switch by character, by list position, next/previous client. Performance tab with minimize-inactive-clients and a never-minimize list.

## [0.7.2] - 2026-11-22 - Layered combat alert rings
- One ring colour per effect: red damage, yellow scram/point, purple web, orange neut/nos, cyan ECM. Hold time per effect; test button.

## [0.7.1] - 2026-11-22
- Fixed: client list squeezed to zero height; dark-on-dark checkbox labels.

## [0.7.0] - 2026-11-22 - Performance pass
- Log parser fixed against real logs (markup stripped, direction taken from the grammar): 7,998 of 7,998 incoming hits now alert, with no false EWAR alerts.
- Much cheaper polling, positions keyed by character, safer settings writes, previews no longer steal focus.

## Earlier prototypes (not released as archives)
- 0.6: overlay HP display. 0.5: experimental combat-log HP ledger. 0.4: ship profiles. 0.3: shield/armor/hull alerts and test buttons. 0.2: combat-log flashing. 0.1: DWM previews, hotkeys, arrange.
