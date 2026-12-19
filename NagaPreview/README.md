# Naga Preview (Windows 11)

An open-source-style starter implementation of an EVE Online multiclient preview utility, built with C# / WPF / .NET 10. This is an independent project and is **not affiliated with EVE-O Preview, CCP Games, or EVE Online**.

## Features

- Detects visible windows owned by `exefile.exe` or `eve.exe`.
- Displays live, GPU-composited thumbnails using Windows Desktop Window Manager (DWM).
- Click (or right-click) a preview, or double-click a client in the main list, to activate that EVE client.
- Drag a preview anywhere to move it; positions are saved per character name and restored when that character logs in.
- Arrange previews in a grid, show/hide previews, change thumbnail dimensions.
- Toggle always-on-top, labels, locked positions, and global hotkeys.
- Ctrl+Alt+1 through Ctrl+Alt+9 activate clients in alphabetical character-name order.
- Settings persist at `%LOCALAPPDATA%\NagaPreview\settings.json`.

## Build

1. Install **.NET 10 SDK** (Windows x64) from https://dotnet.microsoft.com/download/dotnet/10.0 .
2. On Windows 11, open PowerShell in this folder.
3. Run:

```powershell
dotnet restore
dotnet build -c Release
dotnet run -c Release
```

To publish a self-contained single-file Windows executable:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The executable will be in `bin\Release\net10.0-windows\win-x64\publish\NagaPreview.exe`.

## Usage

1. Launch one or more EVE Online clients in windowed or fixed-window mode.
2. Start Naga Preview. The client list and preview windows refresh automatically.
3. Click **Arrange previews** to tile thumbnails across the primary screen.
4. Drag a thumbnail's bottom strip to move it; use **Apply and save settings** to adjust size and behavior.
5. Use **Ctrl+Alt+1..9** to switch to the corresponding client. The first nine clients are sorted by their window titles.

## Known limitations / next steps

- **Not tested on Windows in this environment**: this source package needs to be built and validated on Windows 11.
- DWM thumbnails are not independent capture frames and depend on Windows composition. They may appear blank for minimized clients, protected content, or certain fullscreen configurations.
- Before a character is logged in (window title just "EVE") a preview's position is not saved.
- Only the primary monitor is used by **Arrange**; manual dragging can position previews on other monitors.
- No system tray, UI hotkey editor, client-specific layouts, thumbnails scaling modes, or Windows Graphics Capture backend yet.
- Window activation may be restricted by Windows foreground focus rules.
- No input broadcasting, macros, or game automation is implemented.

## EVE policies

This tool is intended only for previewing and manually switching between EVE clients. Users should independently check CCP's current EULA and policies before use. It does not inject into the game, simulate gameplay, or send inputs to multiple clients.

## Combat-log flashing (v0.2 experimental)

Enable **Flash on combat-log alerts** in the settings window. Naga Preview polls the
English EVE game logs in `%USERPROFILE%\\Documents\\EVE\\logs\\Gamelogs` every
refresh interval. A red pulsing outline indicates a detected incoming-damage log
line (4 seconds), and an orange outline indicates a possible electronic-warfare
log line (8 seconds). Alerts are mapped by the `Listener:` character name in each
log header to the EVE window title. The monitor starts at the end of existing log
files so historical entries never trigger alerts. The log path and durations can
be changed in `%LOCALAPPDATA%\\NagaPreview\\settings.json` using
`CombatLogDirectory`, `DamageAlertSeconds`, and `DebuffAlertSeconds`.

**Limitations:** EVE game logs are not a reliable real-time source for all status
effects. Some EWAR lines may not be present, may use different phrasing, or may
refer to actions performed by you rather than against you. This is a best-effort
heuristic, not an authoritative debuff-state detector. English log format assumed.
No screen scraping, client injection, input broadcasting, or automation is used.

## v0.3: Shield / armor / hull alerts

- Configure thresholds (defaults: shield 30%, armor 40%, hull 75%). Lower-or-equal triggers.
- Toggle visual flashing and audio independently. Audio uses the Windows Exclamation sound and has a 12-second cooldown per character/alert type.
- Select a client and use the **Test shield / Test armor / Test hull / Clear test** buttons to simulate warnings. Tests persist until cleared or the app exits.
- Alerts prioritize hull, then armor, then shield. Status is considered stale after 15 seconds.
- **Important:** EVE's game logs do not contain shield/armor/hull percentages. This version does **not** automatically extract those values from EVE. A separately supplied, permitted source must write status JSON to `%LOCALAPPDATA%\NagaPreview\tank-status\`.

Example JSON (file name arbitrary, e.g. `my-character.json`):

```json
{
  "character": "My Character",
  "shield": 28.5,
  "armor": 100,
  "hull": 100,
  "timestampUtc": "2026-11-22T14:15:00Z"
}
```

The timestamp must be a **current UTC timestamp**, refreshed at least every 15 seconds. The `character` value must match the EVE window's displayed character name exactly. The feed is an integration interface, not an included EVE telemetry collector. Do not use prohibited client injection or automation to supply it. Combat-log damage/debuff warnings continue separately; their visual flashing follows the visual-warning toggle.

## v0.4: Ship profiles

Select **Manage ship profiles** to add a named ship profile and optionally record its ship type. Enter the fitted ship's maximum shield, armor, and hull hit points, plus the percentage at or below which each warning should fire. Click **Save profile**. Select a detected character in the main window, select the ship profile, and click **Assign to selected character**. The assignment persists across restarts and overrides the three global threshold values. Select **Default thresholds** and assign to remove the override. Deleting a profile also removes its character assignments.

Profiles do **not** detect the ship currently flown in EVE. You must assign profiles manually when changing ships. Ship HP values are manually entered, not scraped from EVE; account for skills, modules, and fitting bonuses.

External tank-status JSON files still require a `Character` and fresh UTC `TimestampUtc`. You can supply percentages using `Shield`, `Armor`, `Hull` as before. Alternatively, when a ship profile is assigned, you can provide optional `ShieldCurrentHp`, `ArmorCurrentHp`, `HullCurrentHp` fields; the monitor divides current HP by the profile's maximum HP to calculate percentages. If current HP is absent or invalid, the corresponding percentage field is used instead. No automatic shield/armor/hull detection is claimed.

Example (replace timestamp with current UTC and character with an exact EVE client name):

```json
{
  "Character": "My Pilot",
  "Shield": 100,
  "Armor": 100,
  "Hull": 100,
  "ShieldCurrentHp": 250,
  "ArmorCurrentHp": 1800,
  "HullCurrentHp": 1200,
  "TimestampUtc": "2026-11-22T14:25:00Z"
}
```

**Note:** This is uncompiled WPF source; build and test on Windows 11 with the .NET 10 SDK. Profile assignments use client display names; duplicate character names are not separately disambiguated.

## v0.5 — Experimental combat-log HP ledger

Enable **Enable approximate log HP tracking** and assign a ship profile with fitted maximum shield/armor/hull HP. The monitor watches **new** combat-log lines (not historical lines), attributes each game-log file to its Listener header, and recognizes incoming numeric `(combat) N from ...` events. It subtracts logged amounts in shield → armor → hull order, then compares the **estimated** remaining HP with the ship profile thresholds. It recognizes repair events only when a tank layer is explicitly named in the same log line. Use **Show estimated HP** to inspect the ledger and **Reset estimate to full** to clear it when undocking, repairing, or changing ships. Estimates are in memory only and begin at full fitted HP on the first recognized event. Enable visual and/or audio warnings independently.

**Critical limitations:** EVE game logs do not provide exact shield/armor/hull HP, the damage recipient's layer, all remote/local repairs, passive shield regeneration, or guaranteed complete damage telemetry. Log numeric amounts may not correspond to final applied HP loss. This feature therefore produces **potentially inaccurate estimates**, not dependable emergency tank warnings. It does not infer repair layers. The existing fresh external JSON status feed is preferable when accurate authorized data is available. Never use this estimator as a sole survival indicator.

The parser intentionally accepts a narrow log grammar; check actual EVE log samples and revise it as needed. Do not use automated client input or memory inspection. The WPF project has not been compiled or tested on Windows in this environment.


## v0.6 overlay HP display

The preview has an overlay panel with shield, armor and hull progress bars and optional percentage labels.
Settings default to **bars on**, **percentages on**, **visual flashing on**, **audio off**, **overlay layout**.
The overlay prioritizes a fresh external tank-status snapshot over the opt-in combat-log estimate.
If neither is available, it shows **HP UNKNOWN** with empty bars, not a misleading full tank.

**Limitations:** This code is not Windows-build-tested. DWM thumbnails may composite over WPF elements
on some Windows configurations; if the overlay is hidden behind the thumbnail, a separate layered overlay
window or Windows Graphics Capture rendering pipeline will be needed. Combat-log estimation remains
approximate and cannot account for shield regeneration, resists, or missing events. Do not rely on it for survival decisions.


## v0.7 — performance pass and fixes from real-log testing

Tested against 8 real Gamelogs (~15,000 combat events, PvP and PvE) by replaying them line by line through the monitor.

| Check | v0.6 | v0.7 |
|---|---|---|
| Incoming damage hits that flash red | 0 / 7,998 | 7,998 / 7,998 |
| EWAR on you (scram, point, jam, neut, nos) that flash orange | 1,006 / 1,006 | 1,006 / 1,006 |
| False orange alerts (your own tackle/neuts, third-party scrams) | 411 | 0 |
| HP estimator: damage events counted | 0 / 7,998 | 7,998 / 7,998 |
| HP estimator: incoming remote reps counted (non-zero) | 0 / 115 | 115 / 115 |
| Log poll cost, 250-file Gamelogs folder (steady state) | 0.45 ms, 105 KB garbage | 0.02 ms, 0.2 KB |
| Log poll cost, 3,000-file Gamelogs folder | 6.0 ms, 1.3 MB garbage | 0.02 ms (+3 ms folder rescan every 5 s) |
| Tank-feed poll, 6 JSON files | 0.07 ms, 53 KB | 0.01 ms, 2.7 KB |

(Timings from a Linux test VM; absolute numbers differ on Windows/NTFS/OneDrive, the ratios are what matter.)

**Combat log parsing**
- EVE writes every value inside `<color>`, `<b>` and `<font>` markup, so v0.6's patterns never matched incoming damage or reps. Markup is now stripped before matching.
- Direction comes from the log grammar: `N from X` = incoming damage, `N to X` = outgoing (ignored), `... attempt from X to you!` = tackle on you, `You're jammed by` / `Your target locks broken by` = ECM, `-N GJ energy drained to` = enemy nos, and incoming neuts use the hostile line colour `0xffe57f7f`.
- Incoming remote reps (`N remote armor repaired by`, `N remote shield boosted by`) now feed the HP estimate on the named layer. Outgoing reps and cap transfers are ignored.
- The active EWAR type is shown in the preview caption, e.g. `Bjard Gjallarhorn ⚠ SCRAM NEUT`.
- Not detectable from logs (EVE does not write them): webs, damps, target painters, tracking/guidance disruptors.

**Efficiency**
- The Gamelogs folder is rescanned every 5 s using directory metadata only; logs older than ~26 h are never opened. Only the newest log per character is read, and pre-login logs (no `Listener:`) are dropped after their header.
- New lines are read from the open file handle's length (directory metadata lags while EVE has the file open) and parsed without per-line allocations; outgoing hits, about 50% of all combat lines, are rejected after one string compare.
- Client discovery asks Windows for the process image name once per new PID (`QueryFullProcessImageName`) instead of taking a full process snapshot for every visible window, twice, every refresh.
- Alerts are polled every 500 ms (`AlertPollMilliseconds`) and client discovery every 1.5 s (`RefreshMilliseconds`), on separate timers.
- The client list is only rebuilt when clients actually change. In v0.6 the 1.5 s rebuild also reset the ship-profile dropdown while you were using it.
- Previews only touch WPF (text, bars, DWM thumbnail rect) when a value changed; brushes and animations are frozen, and the pulse runs at 30 fps.
- Tank-feed JSON files are only re-parsed when they change; serializer options are shared.

**Preview window**
- A DWM thumbnail is always drawn on top of the window's own content, so v0.6's HP overlay, caption and most of the alert border were hidden under it. The thumbnail now sits inside a 6 px frame and above a bottom strip that holds the HP bars and caption.
- The thumbnail keeps the client's aspect ratio and shows the client area only (no Windows title bar).
- Previews are created with `ShowActivated=False`, so a client launching or logging in no longer steals focus from the EVE window you're playing in.
- Click anywhere on a preview to activate the client; drag anywhere to move it.
- Minimized clients are labelled `(minimized)` (DWM can't render them).

**Settings**
- Positions are keyed by character (`char:Name`) and restored when that character logs in. Old `PID:title` keys are removed on load (they never matched again and grew settings.json every session).
- settings.json is written via a temp file, so a crash mid-save can't wipe your ship profiles.

**Build fix**
- v0.6's MainWindow.xaml.cs was missing `using System.Windows.Controls;` (for `SelectionChangedEventArgs`) and would not compile.

**Regression test**
- `..\LogReplayTest` (next to this project folder) replays your real Gamelogs through the parser and prints per-category accuracy. Run from that folder: `dotnet run -c Release -- detect 10` (10 largest logs), `-- scenario` (startup/relog/partial-line cases), or `-- bench 3000` (poll cost with 3,000 log files). Set `LOGS` to use a different log folder.

## v0.7.1

- Fixed: the "Detected EVE clients" list could be squeezed to zero height (the settings panel below it took all the space), so clients were detected and previewed but could not be selected. The settings area now scrolls and the list always keeps its height; an empty list shows a hint.
- Fixed: checkbox labels were dark text on the dark background.

## v0.7.2 — layered combat alert rings

- Each combat effect now has its own flashing ring and colour: **red** incoming damage, **yellow** warp scramble / disruption, **purple** web, **orange** neut / nos, **cyan** ECM jam. A tank-threshold alert (shield blue, armor gold, hull white) is also a ring.
- When several apply at once the rings stack from the preview edge inward (tank, damage, point, web, cap, ECM; up to 4 rings, 3 px each). The thumbnail now sits inside a 13 px frame to make room.
- Every new log line for an effect restarts that ring's flash and keeps it lit for **15 s** (damage: 4 s), so a point or neut that is still running doesn't fade between log lines. Change per effect in `%LOCALAPPDATA%\NagaPreview\settings.json`: `PointAlertSeconds`, `WebAlertSeconds`, `CapAlertSeconds`, `EcmAlertSeconds`, `DamageAlertSeconds`.
- **Test combat rings** button (select a client first) lights damage, point, web and cap together so you can check the colours outside combat.
- Note: EVE does not write webs to the game log (none in 5 weeks of logs), so the purple ring only appears from the test button. In your logs, point/scram lines arrive every ~15–50 s, so a long tackle can still blink off between lines with the 15 s default; raise `PointAlertSeconds` if you want it held longer.

## v0.8.0 — Hotkeys tab and auto-minimize

The main window now has three tabs: **Clients & alerts** (everything from before), **Hotkeys** and **Performance**.

**Hotkeys tab**
- Each row is one global hotkey: *Switch to character* (by name, so it follows the character whatever order the clients are in), *Switch to list position* (1–9, the old behaviour), *Next client* or *Previous client* (cycles through the client list from the active one).
- Click a row's key box and press any key or combination (F-keys, number row, numpad, letters, with or without Ctrl/Alt/Shift/Win). Backspace clears, Esc cancels. Changes apply immediately and are saved.
- A status next to each row shows ✓, *in use* (another app or a second copy of Naga Preview owns that key) or *duplicate*.
- A key bound with no modifier is captured system-wide while Naga Preview runs, so it stops typing that character in EVE chat.
- Razer Naga side buttons work if Synapse maps them to keyboard keys. Mouse buttons themselves can't be bound.
- Old settings files get the previous defaults (Ctrl+Alt+1–9 → list positions 1–9); **Restore defaults** puts them back.

**Performance tab: minimize inactive clients**
- When on, switching to an EVE client (preview click, hotkey, client list or Alt+Tab) minimizes the other EVE clients, so only the active one renders. They're minimized without taking focus from the client you switched to.
- Tick characters under *Never minimize* to keep them visible (scouts, cynos, an alt you watch).
- *Minimize all inactive clients now* does it once, keeping the client you were last in.
- Previews of minimized clients show their last frame; combat-log alerts keep working.

## v0.8.2 — Active checkbox and idle auto-minimize

- Each preview has an **Active** checkbox in its bottom strip. Ticked: the client is brought up and kept up (never auto-minimized, whether by switching clients or by the idle timer). Unticked: the client is marked inactive and minimized right away. It's the same per-character setting as the *Always active* list on the Performance tab and is remembered between sessions.
- **Idle auto-minimize** (Performance tab, on by default): a client whose character's game log has had no new line for **5 minutes** is minimized. Any line counts (combat, mining, notifications, warnings). The client you're in and Active clients never idle out; a client counts as freshly active when Naga Preview starts and whenever you switch into it.
- A preview shows a **Client Minimized** badge at the bottom while its client is minimized. The thumbnail keeps the last frame and alerts keep working.
- If a preview's saved position is off every monitor (monitor unplugged or rearranged, or mixed display scaling), it is moved back to the top-left of the main monitor instead of opening invisibly.

## v0.9.0 — Intel Monitoring

A new **Intel Monitoring** tab watches your intel chat channels and puts a big red **CHECK LOCAL** over the preview of any character a report is close to, with a flashing border and a sound.

- **Where each character is** comes from its Local chat log (`Documents\EVE\logs\Chatlogs`): EVE writes "Channel changed to Local : <system>" on every jump. The tab lists each logged-in character's current system.
- **Intel channels:** type a channel name exactly as in EVE (e.g. `I. Ftn Intel`) and press Add, or click one of the channels found in your chat logs. Tick or untick channels to turn them on or off; Remove deletes them.
- **Alert range:** slider from 1 to 5 jumps; a report in the character's own system always counts. Jumps are counted over stargates using CCP's static map data (5,268 systems, 6,991 gates) built into the app.
- **What counts as a report:** any line that names a system: full names, names dragged in from the client (`ZXB-VC*`), multi-word names (`New Caldari`) and the unique first part of null-sec names (`1dq1`, `T5ZI`). Lines with `clr`/`clear` don't alert; links (dscan, zkill) are ignored. If several of your characters sit in the same intel channel, a line is handled once.
- **Alert:** CHECK LOCAL with the reported system and distance (e.g. `ZXB-VC · 2 jumps`) over the thumbnail, a magenta-red outer ring that re-flashes on each new report, and the Windows "Critical Stop" sound (at most every 8 s per character; can be turned off). It stays up for 60 s after the latest report (adjustable) or until you switch into that client.
- **Test CHECK LOCAL on selected client** shows the alert without waiting for real intel.
- Only reports are used: a neutral who enters silently and isn't reported can't be detected (EVE doesn't log Local membership or standings). Wormhole space has no gates, so it isn't tracked.
- Tested by replaying 1,378 real lines from Fountain and Delve intel channels: with a character in ZXB-VC, 8 reports were in-system, 29 within 1 jump, 74 within 2, 114 within 3 and 204 within 5.

## v0.10.0 — Active Alerts (module icons)

New **Active Alerts** tab. Pick modules for each character and their icons run down the right-hand
side of that character's preview:

- **Bright (filled)**: the game log showed the module working within its *Lit for* time (default 10 s, 15 s for launchers).
- **Dim**: idle. **Outlined**: a module EVE never logs while it runs (see below).
- **Flashing red**: the log reported the module failing (no cap, no charges, blocked, out of range), or
  *Warn if not active* is ticked and nothing has come from it for that many seconds. The quiet-time warning
  starts once the module has been used, and stops after 5 quiet minutes so it doesn't nag while you're docked.

The search box covers the full module list from the EVE static data (2,373 modules, drones and
launchers in 72 groups). A ★ entry covers every module of that type, e.g. "All heavy assault missile
launchers". Icon text (up to 4 characters), colour, lit time and warning time are set per icon; icon
size (14–48) is set for all previews. *Copy to other characters* gives every other logged-in character
the same list. The test buttons light the icons, or flash them red, without needing a fight.

What EVE writes to the game log, and so what can light up: turrets, missiles (by the missile name, so a
launcher lights when its missiles hit or miss), smartbombs, drones and fighters, remote armor / shield /
hull reps, cap transfers, neuts, nos and warp scramblers / disruptors. Local armor repairers, shield
boosters, hardeners, prop mods, webs, damage controls and similar modules are never logged while they
run; their icons can only flash red when the log reports a failure.

Checked against the bundled real logs: all 41,689 outgoing module lines map to catalogue entries, and
128 of 133 failure notices map to a module.

## v0.11.0 — Client order and zoomed module view

**Client Order tab.** Drag a character by its ≡ handle or its name, or use ▲ / ▼ / Top, to set the
order. The order drives the client list, *Arrange previews*, the Next / Previous hotkeys and the
list-position hotkeys (position 1 = the first logged-in character in the list). With *Previews swap
places when the order changes* ticked, moving a character also swaps the previews' spots, so your
layout keeps its shape. Each row has the character's **own hotkey** box: that key always switches to
that character wherever it sits in the order. Characters that aren't logged in stay in the list (marked
"not logged in") and can be removed with *Forget*. New characters join at the end.

There's no cap on clients: list-position hotkeys go past 9 (*Add position hotkey* on the Hotkeys tab),
and each hotkey row now shows who it switches to right now. *Arrange previews* wraps rows across the
main screen; previews that don't fit are left where they are and the status line says so.

**Zoomed module view** (Active Alerts tab). A strip under a character's preview shows part of that
client enlarged, normally the module rack, so you can see which modules are glowing on every client.
Windows draws it live, the same way as the preview, so it costs next to nothing. *Choose area…* opens
the client large: drag a box around your modules and the preview updates as you drag. *Use this area
for all characters* copies it (works when the clients share window size and UI scale). The strip height
(30–240) applies to all previews. It is only a picture: it does not detect anything or raise alerts,
and a minimized client shows its last frame.

## v0.12.0 — Warning redesign

- **Soft edge glows instead of hard rings.** Each alert glows inward from the edge of the picture and
  fades out, so most of the client stays visible. A new log line restarts the flash: three quick
  flashes, then a slow pulse while the effect lasts. Several alerts stack inward as softer bands
  (red damage, yellow scram/point, purple web, orange neut/nos, cyan ECM, blue/gold/white low tank).
- **Labels with icons** for each EWAR effect (SCRAM, POINT, WEB, NEUT, NOS, JAMMED, LOCKS BROKEN) and low
  tank (LOW SHIELD / ARMOR / HULL), bottom-left of the picture. The icons are simple symbols drawn for
  Naga Preview, not EVE's own artwork.
- **Intel Alert** replaces CHECK LOCAL: a banner across the top reads "Intel Alert: <the report as typed
  in the channel>", with the system, distance, channel and reporter underneath, over a red edge glow.
  The report is cut to two lines.
- **Text scales with the preview**: labels, banner and module icons size themselves from the preview,
  and the banner never takes more than 45% of the picture (module icons at most a fifth of its height).
- **Full-size picture**: the 13 px ring frame is gone, so the client fills the preview apart from a
  1 px hairline. Shield / armor / hull sit in a slim bar under the picture with the name below.
- **Fonts**: warnings, labels and the preview caption use Bahnschrift (ships with Windows 10/11),
  falling back to Segoe UI.

Performance: nothing changes while a preview is quiet (the warning layer is hidden). While an alert is
showing, its glow is redrawn about 24 times a second on that preview only; labels and text are static.

## v0.12.1

- Fixed: the warning layer (intel banner, glows, labels, module icons) could float away from its preview,
  smaller than the picture, when the preview sat on a monitor with different display scaling from the
  main one (e.g. 100% next to 150%). It is now placed in screen pixels on exactly the rectangle the client
  picture is drawn into, and follows the preview when it moves. The module-view area picker's selection
  box uses the same placement.

## v0.12.2

- Fixed: moving a preview between monitors with different display scaling could still leave the warning
  layer shrunk to 2/3 and pulled off the preview. Windows was rescaling the overlay window when it crossed
  monitors and WPF kept re-applying that size and position. The overlay (and the area picker's selection
  box) now ignore that rescale and are placed in exact screen pixels; they also re-check their position
  on every alert poll (twice a second), so they snap back if anything else moves them.

## v0.12.3 — Active client glow

The preview of the client you're in gets a soft green glow and a green hairline, slowly pulsing. While
another program has focus, it stays on the last EVE client you were in. Warnings draw on top of it, and
it's thinner and fainter than a warning glow so they still stand out. Two options on the Clients & alerts
tab: *Green glow on the client you're in* and *Pulse the green glow*. With the pulse off the glow is
steady and costs nothing; with it on, only that one preview is redrawn, 12 times a second.

## v0.12.4

- The active-client glow colour is now customizable (Clients & alerts tab → *Glow colour*): pick a preset
  (Green, Lime, Mint, Teal, Indigo, Pink, Gold, White) or type any colour as #RRGGBB and press Enter.
  The presets avoid the warning colours (red, yellow, purple, orange, cyan, blue) so the glow can't be
  mistaken for a warning. The preview's outline follows the same colour.

## v0.12.5 — Show only the chosen area

New option per character (Active Alerts tab → Zoomed module view): *Show only this area in the preview*.
The chosen area then becomes the whole preview picture instead of a strip underneath, and warnings,
glows, labels and module icons stay on top of it. If the box you drew is a different shape from the
preview, the view grows a little around it (centred, never past the edge of the client) so it fills the
preview without stretching or black bars. It's still the same live picture Windows draws for the
preview, so it costs nothing extra; turning it off returns to the full client with the strip.

## v0.13.0 — Abyssal / WH alerts

New **Abyssal / WH alerts** tab. Intel normally measures from the system a character is in; Abyssal
deadspace and wormhole space have no stargate route to measure from, so:

- Each character's **last known-space system** is read from its Local chat log (the last system on the
  stargate map it was in) and remembered between sessions.
- **Wormhole space** (J-space, Thera, anything else with no stargates): reports within 0–5 jumps of that
  system still raise an Intel Alert. Going deeper through more wormholes keeps the same reference; coming
  out into known space switches back to normal intel. Optionally also alerts when a report names the
  wormhole you're in (e.g. "J123456 hostile on scan").
- **Abyssal deadspace**: reports within 0–5 jumps of the system you entered from. Abyssal space has no Local
  channel; if EVE doesn't write the move to the Local log, the character just keeps showing its entry system
  and normal Intel Monitoring covers the same place.
- The banner says where it's measuring from, e.g. "T5ZI-S · 1 jump from your entry system 1DQ1-A · you're in J654321".
- Uses the channels ticked on the Intel Monitoring tab; a test button shows a sample wormhole alert.

## v0.13.1 — Resize the preview to the chosen area

New option per character (Active Alerts tab → Zoomed module view): *Resize the preview to this area's
shape*. The preview window takes the shape of the box you drew over the client, so a tall, narrow Local
member list gives a tall, narrow preview and a wide module rack gives a wide, short one. Its longest side
is the bigger of the preview width and height on the Settings tab (never bigger than the main screen), and
the picture is never narrower than 40 px. Turning it on also turns on *Show only this area*; turning that off
turns this off too. The area's shape is remembered, so a minimized client's preview keeps it after a restart,
and it follows the client if you change its window size. *Arrange previews* tiles mixed sizes correctly.

## v0.14.0 — Killboard intel and alert sounds

**Killboard intel** (Intel Monitoring tab, off by default): alerts when a ship dies within 0–5 jumps of a
character (default 1), using zKillboard's public kill feed (R2Z2). A softer charcoal/amber "Killboard"
banner shows the ship, system, distance, age, attackers and value; a red Intel Alert always takes
priority, and switching to the client clears it. In a wormhole it also alerts on kills in that wormhole, and
(with the Abyssal / WH alerts on) near the last known-space system.

Built to be gentle and to keep nothing:
- never more than 1 request per second (zKillboard allows 15), all requests through one gate;
- waits 6 seconds after "no new kill yet", as zKillboard asks; starts at the newest kill (no backlog);
  if it ever falls 5+ minutes behind it skips to the newest instead of catching up;
- pauses if zKillboard answers 403/429 (Retry-After, else 5 minutes doubling to an hour); network
  errors wait 30 seconds doubling to 10 minutes;
- keeps only a small summary of each kill in memory and deletes it 15 minutes after downloading it;
  NPC-only kills and kills older than 15 minutes are never kept; nothing is written to disk; turning it
  off deletes everything. The tab shows requests, MB and kills held.

**Sounds tab**: pick the sound for low shield/armor/hull, Intel and Killboard alerts, with volume and a
Test button. Five built-in sounds made for Naga Preview (Sonar ping, Bridge chime, Red alert klaxon,
Triple beep, Comms chirp; see Sounds/make_sounds.py), the Windows sounds, or **Set custom sound…** for
any WAV, MP3, WMA, M4A/AAC or FLAC file (OGG/Opus with Microsoft's Web Media Extensions). Naga Preview
checks Windows can play the file and keeps its own copy in %LOCALAPPDATA%\NagaPreview\Sounds; sounds
longer than 8 seconds are cut off. Defaults keep the sounds earlier versions played.
*(v0.14.2: custom sounds are WAV only by default, see below.)*

## v0.14.2 — Security hardening

- **Custom sounds.** A custom WAV is read by Naga Preview and saved as a plain 16-bit WAV of at most 8 seconds
  (mono or stereo, 8-96 kHz; PCM or float input). Files that aren't ordinary audio are refused with a reason.
  MP3, WMA, M4A/AAC, FLAC and OGG/Opus need **Also allow other formats** (bottom of the Sounds tab); Windows
  then decodes them directly, so only use files you trust. A custom MP3 chosen in an earlier version plays again
  once that box is ticked.
- **Log lines.** A log line longer than 8,192 characters (or a log that never ends a line) is skipped, not held in
  memory; it is reported once to `crash.log` (Performance tab > Stability).
- **Killboard feed.** Only the R2Z2 address, no redirects, responses bounded (2 MB after decompression), 20 s per request.
- **Releases.** Built by GitHub Actions, with `SHA256SUMS.txt` and a provenance attestation; `Install.cmd` shows the
  exe's SHA-256 and signature state. See the README's "Verifying a download".
- **Building yourself.** `install-dotnet-sdk.cmd` is gone; install the SDK from Microsoft (`winget install Microsoft.DotNet.SDK.10`).

## v0.14.1 — Stability

- **Safety net.** An unexpected error (an unusual game-log line, one preview failing to draw) is written to
  `%LOCALAPPDATA%\NagaPreview\crash.log` and skipped; the app keeps running. The same error is logged at most
  once a minute and the file never passes 1 MB. Performance tab → Stability shows errors caught this session
  and opens the folder.
- **Automatic restart** (on by default): if the window system itself fails, e.g. WPF's render thread dies after
  a graphics driver reset in a heavy fight, Naga Preview starts a fresh copy of itself (at most 3 times in 10 minutes).
- **Fixed:** a combat line of the form "Your misses …" with no weapon name crashed the log parser.
- **Heavy fights:** a warning glow restarts its flash at most once per 1.2 s cycle (under heavy fire a new
  damage line arrives on every poll). The log reader handles about 300,000 lines a second in tests, and the
  number of attackers never adds warnings: one glow and one label per kind of effect.
- **diagnose-crash.cmd** (next to build-release.cmd): collects Windows' crash records for NagaPreview.exe, graphics
  driver resets and crash.log into crash-report.log. Reads only.
- **New logo** on the exe, taskbar, title bar, Start menu and desktop shortcuts, the Apps list and the main
  window header. The window chrome uses the logo's navy and teal; alert colours on the previews are unchanged.
- **Crash cause found and fixed:** Windows' crash records (6 Dec 2026) show WPF's render thread failing on the
  graphics card (`UCEERR_RENDERTHREADFAILURE`), plus three freezes waiting on it. Naga Preview now draws its own
  windows (warning overlays, settings) on the CPU by default; the live previews are drawn by Windows either way.
  Performance tab → Stability can switch it back, with a "Restart Naga Preview now" button.
