# Testing Naga Preview for Linux

The Linux build has been tested on a virtual X11 desktop (Xvfb + openbox) with stand-in EVE windows and generated
game and chat logs. It still needs testing against real EVE clients. If you can help, run through this list and
note anything that doesn't match, together with your distribution, desktop (KDE / GNOME / Cinnamon...), X11 or
Wayland, and how EVE is run (Steam / Proton, Lutris, plain Wine).

Problems are written to `~/.local/share/NagaPreview/crash.log`; please attach it.

## Previews
- [ ] Every EVE client gets a live preview within a couple of seconds, including one at character select ("EVE").
- [ ] Logging a character in renames its preview and moves it to that character's saved spot.
- [ ] Clicking a preview switches to that client, also when the client is minimized.
- [ ] Dragging a preview moves it; it stays there after restarting Naga Preview. "Lock positions" stops dragging.
- [ ] Previews stay on top of the EVE windows ("Always on top"). Note your EVE window mode.
- [ ] "Arrange previews" tiles them in the Client Order on the main monitor.
- [ ] The green glow follows the client you're in; colour and pulse options work.
- [ ] A minimized client shows MINIMIZED and its last frame.

## Hotkeys and minimizing
- [ ] Ctrl+Alt+1–9 switch to list positions 1–9 while EVE has focus.
- [ ] Recording a new key on the Hotkeys tab works; a character's own hotkey on the Client Order tab works.
- [ ] Next / previous hotkeys follow the Client Order.
- [ ] "Minimize the other EVE clients" and the per-preview Active checkbox work.
- [ ] Idle clients minimize after the set time with no game-log activity.

## Alerts (need real fights or the test buttons)
- [ ] The log folder(s) on the Performance tab were found automatically (or note where your logs are, and paste the output of `naga-preview --find-logs`).
- [ ] Browse… shows hidden folders and your prefixes in the sidebar; adding the prefix, the `logs` folder, or `Gamelogs` / `Chatlogs` on their own all work.
- [ ] Typing or pasting a path (`~/...`, a `file://` address, `C:\users\...\EVE\logs`) adds the folder; a folder with no EVE logs is refused with a reason.
- [ ] With clients in two prefixes (e.g. Steam and Lutris), alerts work for both; unticking automatic finding reads only your own folders.
- [ ] Incoming damage, scram / point, neut / nos and ECM glow and show their labels.
- [ ] Test shield / armor / hull and "Test combat alerts" show on the selected client.
- [ ] Intel: add your intel channel; a report within range shows the Intel Alert banner and plays the sound.
- [ ] Abyssal / wormhole intel measures from the last known-space system.
- [ ] Killboard: turning it on shows "Live" within a few seconds; the test button shows the amber banner.
- [ ] Module icons light up from the log; the zoomed module view and "Choose area…" work.

## Sounds
- [ ] Each Test button plays a sound; volume works; a custom WAV works and the status says it was saved as a clean WAV.
- [ ] An MP3 / OGG is refused until *Also allow other formats* is ticked, then plays (MP3 needs mpv or ffmpeg).

## Display setups
- [ ] Two monitors: previews can live on either; a preview saved on a monitor that's gone comes back on screen.
- [ ] Display scaling (HiDPI): previews and the settings window are a sensible size.
