# Naga Preview for Linux

Live previews of all your EVE Online clients on one screen, with the same combat, tank, intel, Killboard and
module alerts as the Windows version. It reads EVE's own log files and never touches the game client.

It runs on any Linux desktop: KDE Plasma, GNOME, Cinnamon (Mint), Xfce, MATE and others, on X11 or on Wayland
through XWayland. EVE itself runs under Wine or Steam's Proton, which is an X11 window either way.

## Install

1. Download `NagaPreview-vX.Y.Z-linux-x64.tar.gz` from the Releases page and unpack it. Releases are built by
   GitHub Actions; check the download with `sha256sum -c SHA256SUMS-linux.txt` or
   `gh attestation verify NagaPreview-vX.Y.Z-linux-x64.tar.gz --repo bjardgjallarhorn-code/naga-preview`.
2. In the unpacked folder run `./install.sh`. Nothing needs root.
3. Start **Naga Preview** from your applications menu, or run `naga-preview`.

`./uninstall.sh` removes it again; your settings stay in `~/.local/share/NagaPreview` unless you add `--purge`.

**What the system needs.** GTK 3, X11 with the Composite and RandR extensions (every desktop has them), and a
sound player for audio alerts: `pw-play` (PipeWire) or `paplay` (PulseAudio) are already on most desktops. Custom
sounds are WAV files, rewritten by Naga Preview as a clean copy; MP3, FLAC, OGG and the rest only work after ticking
*Also allow other formats* on the Sounds tab (MP3 and M4A also need `mpv` or `ffmpeg`). The release build includes .NET; a build made with
`build-linux.sh --framework-dependent` needs the .NET 10 runtime instead.

## Using it

Everything works as on Windows (see the main README), with these Linux specifics:

- **Finding your clients.** An EVE client is any window whose program is `exefile.exe` (Wine and Proton both
  name it that way). Clients at character select show as "EVE" until you log in.
- **Finding the logs.** EVE writes its logs inside the Wine prefix it runs in. Naga Preview looks in the Steam /
  Proton prefix (`steamapps/compatdata/8500/pfx`, including other Steam libraries and Flatpak / Snap Steam), Lutris,
  Bottles, Heroic and `~/.wine`, and reads every EVE log folder it finds, so clients in different prefixes all work.
- **Choosing your own log folders** (Performance tab > EVE log folders). Add as many as you need:
  - **Browse…** shows hidden folders (`~/.steam`, `~/.local/share`, ...), lists your Wine / Proton prefixes in the
    sidebar, and lets you pick several folders at once.
  - Or type / paste a path: `~/...`, `$HOME/...`, a `file://` address from your file manager, or a Wine path
    (`Z:\home\you\...`, or `C:\users\you\Documents\EVE\logs`, which is looked up in your prefixes).
  - Any level works: the prefix itself, `drive_c`, `Documents`, `EVE`, the `logs` folder, or `Gamelogs` and
    `Chatlogs` on their own, even from different places. Each folder shows what was found in it and how recent the
    newest log is; a folder with no EVE logs in it is refused with the reason.
  - Untick *Also find EVE's log folders automatically* to read only your own folders (if it finds a stale one).
- **Checking from a terminal.** `naga-preview --find-logs` lists the prefixes and EVE log folders found, and
  `naga-preview --check-log-folder PATH` shows what would be read from a folder. Useful when asking for help.
- **Preview refresh rate** (Performance tab, default 20 frames per second). The X server scales the pictures;
  lower it on an older machine. Warnings always animate smoothly.
- **Hotkeys.** On an X11 desktop they work everywhere. On a Wayland desktop they work while an X11 window has
  focus, which includes EVE (and Naga Preview's own windows), so switching between clients works as normal.
- **Desktop sounds.** The Windows sound choices play your desktop's event sounds through `canberra-gtk-play`
  when it is installed, otherwise a built-in sound.

## Known limits

- **Fullscreen EVE.** Some window managers (KDE in particular) put a fullscreen window above "always on top"
  windows while it is active, which hides the previews. Use EVE's **Window mode: Fixed window** or windowed
  fullscreen, as most multiboxers already do.
- **Native Wayland Wine.** EVE running through Wine's experimental native Wayland driver can't be previewed by
  any X11 tool. The default (X11 / XWayland) works.
- **Minimized at start.** A client that is already minimized when Naga Preview starts shows its picture once it
  has been restored once; after that a minimized client keeps showing its last frame.

## Building from source

```bash
./build-linux.sh                       # self-contained release build (needs internet for the .NET runtime pack)
./build-linux.sh --framework-dependent # smaller; needs the .NET 10 runtime on the machine that runs it
dotnet run --project NagaPreview.Linux # straight from source
```

The program is `NagaPreview.Linux/`. It talks to X11 (XComposite, XRandR), Cairo, Pango and GTK 3 directly, so it
has no NuGet dependencies. The log, intel, map, Killboard, module and settings code is compiled from the Windows
project's `NagaPreview/Models` and `NagaPreview/Services`, so both versions behave the same and share one
`settings.json` format.

| Folder | What's in it |
| --- | --- |
| `App/` | The app logic and settings window, one file per tab (a port of the Windows `MainWindow.*.cs`) |
| `Windows/` | The preview window, the module-area picker and the ship profiles window |
| `Drawing/` | Warning visuals: glows, labels, intel banner, module icons, line icons |
| `Platform/` | X11 connection, window manager (EWMH), XComposite capture, hotkeys, sounds, log folder detection |
| `Native/` | P/Invoke bindings for Xlib, XComposite, XRandR, Cairo, Pango and GTK |
| `Ui/` | A thin GTK wrapper and the dark navy / teal theme |
| `packaging/` | `install.sh`, `uninstall.sh`, the desktop entry |

See `TESTING.md` for the checklist used to test a build against real EVE clients.
