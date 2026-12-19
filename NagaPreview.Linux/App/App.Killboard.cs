using NagaPreview.Linux.Drawing;
using NagaPreview.Linux.Ui;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// Killboard intel (bottom of the Intel Monitoring tab). Kills from zKillboard's public feed that happen within
// range of a character show a softer "Killboard" banner on its preview (a red Intel Alert always wins). The feed
// (Services/KillboardFeed, shared with Windows) makes at most one request per second and deletes every kill 15
// minutes after downloading it; this file matches kills to characters.
internal sealed partial class App
{
    private readonly KillboardFeed _killFeed = new();
    private KillboardNames? _killNames;
    private readonly Dictionary<string, (DateTime Until, KillHit Hit, int Sequence)> _killAlerts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _killSoundAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<KillRecord> _killBuffer = new();
    private readonly List<(DateTime Received, string Line)> _killRecent = new();
    private int _killInfoTick;
    private nint _kbEnabledBox, _kbAudioBox, _kbJumpsText, _kbStatus, _kbRecentText;

    private void BuildKillboardSection(nint page)
    {
        try { _killNames = KillboardNames.LoadEmbedded(); }
        catch (Exception ex) { CrashLog.Write("loading ship and system names", ex); }
        G.Add(page, G.Heading("Killboard intel (zKillboard)", 14));
        G.Add(page, Hint("Also alert when a ship dies near your characters, from zKillboard's public kill feed. Off by default. It reads every public kill in New Eden (about one every 5 seconds) but never makes more than 1 request per second, keeps only a short summary of each kill in memory and deletes it 15 minutes after downloading it. Nothing is saved to disk, and turning this off deletes everything at once. In a wormhole it also alerts on kills in that wormhole. Kills show a softer amber Killboard banner; a red Intel Alert always takes priority. Not every kill reaches zKillboard and some arrive minutes late, so treat it as extra intel."));
        G.Add(page, _kbEnabledBox = G.Check("Watch zKillboard for kills near my characters", _settings.KillboardEnabled, on =>
        {
            _settings.KillboardEnabled = on;
            if (on) _killFeed.Start();
            else { _killFeed.Stop(); _killAlerts.Clear(); _killRecent.Clear(); }   // turning it off deletes everything
            SettingsStore.Save(_settings);
            UpdateKillboardInfo();
            PollAlerts();
        }));
        var range = G.HBox(8);
        G.Add(range, G.Margin(G.Label("Range", wrap: false), 3, 0, 8, 0));
        G.Add(range, G.Slider(0, 5, 1, _settings.KillboardJumps, 220, v =>
        {
            _settings.KillboardJumps = Math.Clamp((int)v, 0, 5);
            G.Text(_kbJumpsText, KillRangeText(_settings.KillboardJumps));
            SettingsStore.Save(_settings);
        }));
        G.Add(range, _kbJumpsText = G.Label(KillRangeText(_settings.KillboardJumps), "heading", wrap: false));
        G.Add(page, range);
        G.Add(page, _kbAudioBox = G.Check("Play a sound (pick which on the Sounds tab)", _settings.KillboardAudio, on =>
        {
            _settings.KillboardAudio = on;
            SettingsStore.Save(_settings);
            RefreshSoundRows();
        }));
        var test = G.Wrap();
        G.Flow(test, G.Button("Test Killboard alert on selected client", TestKillboard));
        G.Add(page, G.Margin(test, 0, 6, 0, 0));
        G.Add(page, _kbStatus = Status());
        G.Add(page, G.Heading("Recent kills near your characters (last 15 minutes)", 10));
        G.Add(page, _kbRecentText = Warn("None yet."));
        if (_settings.KillboardEnabled) _killFeed.Start();
        AfterShow += UpdateKillboardInfo;
    }

    private static string KillRangeText(int jumps) => jumps == 0 ? "the character's own system" : $"within {JumpText(jumps)}";

    private HashSet<string> OnlineCharacters() =>
        new(_clients.Where(c => c.IsLoggedIn).Select(c => c.DisplayName), StringComparer.OrdinalIgnoreCase);

    private void PollKillboard()
    {
        if (!_settings.KillboardEnabled || _intel == null || _killNames == null) return;
        _killBuffer.Clear();
        _killFeed.DrainFresh(_killBuffer);
        if (_killBuffer.Count > 0)
        {
            var origins = KillOrigins(OnlineCharacters());
            foreach (var kill in _killBuffer)
                foreach (var hit in KillboardMatcher.Match(kill, origins, _intel.Map, _killNames))
                    RaiseKillAlert(hit, test: false);
            _killBuffer.Clear();
        }
        if (++_killInfoTick % 4 == 0) UpdateKillboardInfo();
    }

    // Where each character's kills are measured from: its own system; in a wormhole, that wormhole itself plus
    // (with wormhole alerts on) the last known-space system; in Abyssal space (with Abyssal alerts on) the entry system.
    private List<IntelOrigin> KillOrigins(ICollection<string> online)
    {
        var origins = new List<IntelOrigin>();
        if (_intel == null) return origins;
        int jumps = _settings.KillboardJumps;
        foreach (var (character, current) in _chat.CurrentSystems)
        {
            if (!online.Contains(character)) continue;
            switch (_intel.Classify(current))
            {
                case SpaceKind.KnownSpace:
                    origins.Add(new IntelOrigin(character, current, jumps));
                    break;
                case SpaceKind.Wormhole:
                    var anchor = _settings.WormholeIntelEnabled ? LastKnownFor(character) ?? "" : "";
                    origins.Add(new IntelOrigin(character, anchor, jumps, SpaceKind.Wormhole, current, MatchVia: true));
                    break;
                case SpaceKind.Abyssal:
                    if (_settings.AbyssalIntelEnabled && LastKnownFor(character) is { } entry)
                        origins.Add(new IntelOrigin(character, entry, jumps, SpaceKind.Abyssal, current));
                    break;
            }
        }
        return origins;
    }

    private void RaiseKillAlert(KillHit hit, bool test)
    {
        var now = DateTime.UtcNow;
        var until = now.AddSeconds(Math.Clamp(_settings.IntelAlertSeconds, 5, 600));
        if (_killAlerts.TryGetValue(hit.Character, out var old) && old.Until > now && hit.IsCapsule && !old.Hit.IsCapsule &&
            old.Hit.Kill.SystemId == hit.Kill.SystemId && (hit.Kill.KillTimeUtc - old.Hit.Kill.KillTimeUtc).Duration() < TimeSpan.FromMinutes(2))
            _killAlerts[hit.Character] = (until, old.Hit, old.Sequence);   // the pilot's capsule after its ship: keep showing the ship
        else
            _killAlerts[hit.Character] = (until, hit, _killAlerts.TryGetValue(hit.Character, out var prev) ? prev.Sequence + 1 : 1);
        AddKillRecent(hit, test);
        if (test) _killSoundAt.Remove(hit.Character);
        PlayKillSound(hit.Character);
    }

    private void PlayKillSound(string character)
    {
        if (!_settings.KillboardAudio) return;
        if (_killSoundAt.TryGetValue(character, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(8)) return;
        _killSoundAt[character] = DateTime.UtcNow;
        PlayAlertSound(SoundSlots.Killboard);
    }

    private static string KillWhere(KillHit hit) =>
        hit.InYourWormhole ? "the wormhole you're in"
        : hit.Kind == SpaceKind.KnownSpace ? (hit.Jumps == 0 ? "your system" : JumpText(hit.Jumps))
        : hit.Jumps == 0 ? $"your entry system {hit.Anchor}"
        : $"{JumpText(hit.Jumps)} from your entry system {hit.Anchor}";

    private static string Attackers(int count) => count <= 0 ? "attackers unknown" : count == 1 ? "1 attacker" : $"{count} attackers";

    private void AddKillRecent(KillHit hit, bool test)
    {
        var line = $"{DateTime.Now:HH:mm:ss}  {hit.Character}: {hit.ShipName} lost in {hit.SystemName} ({KillWhere(hit)}) · " +
                   $"{Attackers(hit.Kill.Attackers)} · {KillboardMatcher.Isk(hit.Kill.Value)}{(test ? "  (test)" : "")}";
        _killRecent.Insert(0, (DateTime.UtcNow, line));
        if (_killRecent.Count > 8) _killRecent.RemoveAt(_killRecent.Count - 1);
        UpdateKillboardInfo();
    }

    private static IntelBanner KillBannerFor(KillHit hit) =>
        new($"{hit.ShipName} lost in {hit.SystemName}",
            $"{KillWhere(hit)} · {KillboardMatcher.Age(hit.Kill.KillTimeUtc, DateTime.UtcNow)} · {Attackers(hit.Kill.Attackers)} · {KillboardMatcher.Isk(hit.Kill.Value)}",
            Killboard: true);

    private (KillHit Hit, int Sequence)? ActiveKill(string character)
    {
        if (!_killAlerts.TryGetValue(character, out var alert)) return null;
        // Test kills (negative ID) show even while the feed is off, so the banner can be previewed offline.
        if (alert.Until > DateTime.UtcNow && (_settings.KillboardEnabled || alert.Hit.Kill.KillId < 0)) return (alert.Hit, alert.Sequence);
        _killAlerts.Remove(character);
        return null;
    }

    private void UpdateKillboardInfo()
    {
        if (_kbStatus == 0) return;
        var cutoff = DateTime.UtcNow - KillboardFeed.Retention;
        _killRecent.RemoveAll(r => r.Received <= cutoff);
        G.Text(_kbRecentText, _killRecent.Count > 0 ? string.Join("\n", _killRecent.Select(r => r.Line)) : "None in the last 15 minutes.");
        if (!_settings.KillboardEnabled) { G.Text(_kbStatus, "Off. Nothing is downloaded while this is off."); return; }
        var s = _killFeed.Snapshot();
        string For(DateTime? until) => until is { } u && u > DateTime.UtcNow ? $" for {Math.Max(1, (int)Math.Ceiling((u - DateTime.UtcNow).TotalMinutes))} min" : "";
        var state = s.State switch
        {
            KillFeedState.Connecting => "Connecting to zKillboard…",
            KillFeedState.Live => "Live",
            KillFeedState.Paused => $"Paused{For(s.PausedUntil)}: {s.Problem}",
            KillFeedState.Offline => $"Offline, trying again{For(s.PausedUntil)}: {s.Problem}",
            _ => "Starting…"
        };
        var last = s.LastKillUtc is { } t ? $" · last kill received {Math.Max(0, (int)(DateTime.UtcNow - t).TotalSeconds)} s ago" : "";
        var skipped = s.SkippedBehind > 0 ? $" · skipped {s.SkippedBehind:N0} to stay current" : "";
        G.Text(_kbStatus, $"{state} · {s.Requests:N0} requests this session (≈{s.Bytes / 1048576.0:0.0} MB), never more than 1 a second · " +
                          $"holding {s.KillsHeld} kills from the last 15 minutes (each deleted 15 minutes after download){last}{skipped}");
    }

    private void TestKillboard()
    {
        if (SelectedClient(fallback: true) is not { } client) { G.Info(_window, "Start an EVE client first."); return; }
        var system = _chat.CurrentSystems.GetValueOrDefault(client.DisplayName, "Jita");
        var now = DateTime.UtcNow;
        var kill = new KillRecord(-1, _intel?.Map.Find(system) ?? 0, now.AddMinutes(-1), now, 22456, 7, 72_500_000, false);
        RaiseKillAlert(new KillHit(client.DisplayName, kill, system, "Sabre", 1), test: true);
        if (_previews.TryGetValue(client.Handle, out var preview)) UpdatePreviewAlerts(preview);
        SetStatus($"Test Killboard alert on {client.DisplayName} (switch to that client to clear it). Test kills are not downloaded.");
        _statusHeld = true;
    }
}
