namespace NagaPreview.Models;
public sealed class Settings
{
    public int PreviewWidth { get; set; } = 240;
    public int PreviewHeight { get; set; } = 145;
    public int Spacing { get; set; } = 8;
    public int RefreshMilliseconds { get; set; } = 1500;      // client discovery (new/closed EVE windows)
    public int AlertPollMilliseconds { get; set; } = 500;     // combat log + tank feed (alert latency)
    public bool AlwaysOnTop { get; set; } = true;
    public bool ShowLabels { get; set; } = true;
    public bool LockPositions { get; set; }
    public bool HotkeysEnabled { get; set; } = true;
    public bool CombatAlertsEnabled { get; set; } = true;
    public int DamageAlertSeconds { get; set; } = 4;
    public int DebuffAlertSeconds { get; set; } = 8;          // v0.7.1 and earlier; replaced by the per-effect values below
    // Seconds an EWAR ring stays lit after each log line for it; every new line restarts the flash and the timer.
    public int PointAlertSeconds { get; set; } = 15;          // warp scramble / disruption: yellow
    public int WebAlertSeconds { get; set; } = 15;            // stasis web: purple (EVE does not log webs; test button only)
    public int CapAlertSeconds { get; set; } = 15;            // neut / nos: orange
    public int EcmAlertSeconds { get; set; } = 15;            // ECM jam / burst jam: cyan
    public bool ShowHpBars { get; set; } = true;
    public bool ShowHpPercentages { get; set; } = true;
    public string HpDisplayLayout { get; set; } = "Strip";
    public bool LogTankEstimationEnabled { get; set; } = false;
    public bool VisualWarningsEnabled { get; set; } = true;
    public bool AudioWarningsEnabled { get; set; } = false;
    public int ShieldThreshold { get; set; } = 30;
    public int ArmorThreshold { get; set; } = 40;
    public int HullThreshold { get; set; } = 75;
    public List<ShipProfile> ShipProfiles { get; set; } = new();
    public Dictionary<string, string> CharacterShipProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string CombatLogDirectory { get; set; } = "";
    public Dictionary<string, WindowPlacement> Positions { get; set; } = new();
    // v0.8: user-defined switch hotkeys (null in older settings files = Ctrl+Alt+1..9 defaults).
    public List<HotkeyBinding>? Hotkeys { get; set; }
    // v0.8: minimize the other EVE clients whenever one becomes the active window.
    public bool AutoMinimizeInactive { get; set; }
    public List<string> NeverMinimize { get; set; } = new();   // = "Active" checkbox on each preview
    // v0.8.1: minimize a client whose game log has been silent this long (the client you're in never idles out).
    public bool IdleMinimizeEnabled { get; set; } = true;
    public int IdleMinimizeMinutes { get; set; } = 5;
    // v0.9: intel channel monitoring (Intel Alert on the preview).
    public bool IntelEnabled { get; set; } = true;
    public List<IntelChannel> IntelChannels { get; set; } = new();
    public int IntelMaxJumps { get; set; } = 2;            // 1-5 (same system always counts)
    public int IntelAlertSeconds { get; set; } = 60;
    public bool IntelAudio { get; set; } = true;
    public string ChatLogDirectory { get; set; } = "";
    // v0.10: module icons on each preview ("Active Alerts" tab), keyed by character name.
    public bool ModuleIconsEnabled { get; set; } = true;
    public int ModuleIconSize { get; set; } = 22;
    public bool ModuleIconsHideIdle { get; set; }           // only show icons that are lit or warning
    public Dictionary<string, List<TrackedModule>> CharacterModules { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    // v0.11: the user's client order (character names). Position hotkeys, next/previous and Arrange follow it.
    public List<string> ClientOrder { get; set; } = new();
    public bool MovePreviewsWithOrder { get; set; } = true;    // reordering swaps the previews' places too
    // v0.11: zoomed module view (a live crop of the client) under each preview, keyed by character name.
    public Dictionary<string, RackView> RackViews { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int RackViewHeight { get; set; } = 70;
    // v0.12.3: soft green glow on the preview of the client you're in.
    public bool HighlightActiveClient { get; set; } = true;
    public bool PulseActiveClient { get; set; } = true;
    public string ActiveClientColor { get; set; } = "#43E08A";   // v0.12.4: any colour, #RRGGBB
    // v0.13: intel while in Abyssal deadspace / wormhole space, measured from the last known-space system.
    public bool AbyssalIntelEnabled { get; set; } = true;
    public int AbyssalIntelJumps { get; set; } = 1;              // 0-5 (0 = the entry system only)
    public bool WormholeIntelEnabled { get; set; } = true;
    public int WormholeIntelJumps { get; set; } = 1;             // 0-5
    public bool WormholeNameMatch { get; set; } = true;          // also alert on reports naming the J-system you're in
    public Dictionary<string, string> LastKnownSpace { get; set; } = new(StringComparer.OrdinalIgnoreCase); // character -> system

    // v0.14 Killboard intel (zKillboard's public kill feed). Off until the user turns it on.
    public bool KillboardEnabled { get; set; } = false;
    public int KillboardJumps { get; set; } = 1;                  // 0-5 from each character's system
    public bool KillboardAudio { get; set; } = false;

    // v0.14.1: start a fresh copy after an error the app can't continue from (at most 3 times in 10 minutes).
    public bool RestartAfterError { get; set; } = true;
    // v0.14.1: draw Naga Preview's own windows (overlays, settings) on the CPU. The crashes seen on 2026-12-06 were
    // WPF's render thread failing on the GPU (UCEERR_RENDERTHREADFAILURE). Previews are drawn by Windows either way.
    public bool SoftwareRendering { get; set; } = true;

    // v0.14.2: also accept MP3, WMA, M4A/AAC, FLAC and OGG/Opus as custom sounds. Off by default: those files are decoded by
    // Windows' media codecs as they are. WAV files are always accepted, rewritten by Naga Preview first.
    public bool AllowOtherSoundFormats { get; set; } = false;

    // v0.14: which sound each alert plays (keys: SoundSlots.Tank / Intel / Killboard).
    public Dictionary<string, AlertSoundSetting> AlertSounds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
}
