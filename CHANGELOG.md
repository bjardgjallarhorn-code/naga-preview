# Changelog

All notable changes to Naga Preview. Dates are the build dates of the release archives.
The repository's source history begins at v0.14.1; earlier entries describe builds that are kept as release archives only.

## [Unreleased] - Linux version
- **Naga Preview for Linux** (`NagaPreview.Linux/`): the full v0.14.1 feature set on any Linux desktop, X11 or Wayland (through XWayland), for EVE under Steam / Proton, Lutris, Bottles or Wine. Live previews via XComposite, scaled on the X server; same warnings, intel, Killboard, module icons, zoomed module view, hotkeys, client order, auto-minimize, sounds and settings format as Windows.
- Finds EVE's log folder inside the Wine / Proton prefix automatically (or set it on the Performance tab). Preview refresh rate setting.
- `build-linux.sh` builds a tarball with `install.sh` / `uninstall.sh`; CI builds the Linux app and runs the shared-code tests on Linux; tagged releases attach the Linux tarball.
- Shared fix: a log's start time is read from EVE's file name (`LogFileTime`), because Linux often reports the last write as the creation time, which could replay old intel. No change on Windows.
- Fixed (both): channels you had just added stayed listed under "Channels found in your chat logs".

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
