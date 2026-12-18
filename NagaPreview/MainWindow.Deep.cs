using System.Windows;
using NagaPreview.Models;
using NagaPreview.Services;
namespace NagaPreview;

// v0.13: "Abyssal / WH alerts" tab. Intel normally measures from the system a character is in. In Abyssal
// deadspace and wormhole space there is no stargate route to measure from, so these alerts measure from the
// last known-space system the character was in (from its Local chat log, remembered between sessions) and
// keep using the intel channels ticked on the Intel Monitoring tab.
public partial class MainWindow
{
    private bool _deepReady, _lastKnownDirty;
    private DateTime _lastKnownSaveAt;

    private void InitDeep()
    {
        AbyssAlertsBox.IsChecked = _settings.AbyssalIntelEnabled;
        WhAlertsBox.IsChecked = _settings.WormholeIntelEnabled;
        WhNameBox.IsChecked = _settings.WormholeNameMatch;
        AbyssJumpsSlider.Value = _settings.AbyssalIntelJumps;
        WhJumpsSlider.Value = _settings.WormholeIntelJumps;
        AbyssJumpsText.Text = EntryRangeText(_settings.AbyssalIntelJumps);
        WhJumpsText.Text = EntryRangeText(_settings.WormholeIntelJumps);
        _deepReady = true;
    }

    private static string EntryRangeText(int jumps) => jumps == 0 ? "that system only" : $"within {JumpText(jumps)} of it";

    // Last known-space system: this session's Local log first, then what was remembered before.
    private string? LastKnownFor(string character) =>
        _chat.LastKnownSpace.TryGetValue(character, out var system) ? system : _settings.LastKnownSpace.GetValueOrDefault(character);

    // Where each logged-in character's intel is measured from (called for every intel line).
    private List<IntelOrigin> IntelOrigins(ICollection<string> online)
    {
        var origins = new List<IntelOrigin>();
        if (_intel == null) return origins;
        foreach (var (character, current) in _chat.CurrentSystems)
        {
            if (!online.Contains(character)) continue;
            var kind = _intel.Classify(current);
            if (kind == SpaceKind.KnownSpace) { origins.Add(new IntelOrigin(character, current, _settings.IntelMaxJumps)); continue; }
            bool abyssal = kind == SpaceKind.Abyssal;
            if (!(abyssal ? _settings.AbyssalIntelEnabled : _settings.WormholeIntelEnabled)) continue;
            var anchor = LastKnownFor(character) ?? "";
            bool matchVia = !abyssal && _settings.WormholeNameMatch;
            if (anchor.Length == 0 && !matchVia) continue;
            origins.Add(new IntelOrigin(character, anchor, abyssal ? _settings.AbyssalIntelJumps : _settings.WormholeIntelJumps, kind, current, matchVia));
        }
        return origins;
    }

    // Remember last known-space systems between sessions (saved at most every 30 s; also on exit).
    private void SyncLastKnownSpace()
    {
        foreach (var (character, system) in _chat.LastKnownSpace)
        {
            if (_settings.LastKnownSpace.TryGetValue(character, out var old) && old.Equals(system, StringComparison.OrdinalIgnoreCase)) continue;
            _settings.LastKnownSpace[character] = system;
            _lastKnownDirty = true;
        }
        if (!_lastKnownDirty || DateTime.UtcNow < _lastKnownSaveAt) return;
        _lastKnownDirty = false;
        _lastKnownSaveAt = DateTime.UtcNow.AddSeconds(30);
        SettingsStore.Save(_settings);
    }

    // One line per character for both intel tabs.
    private string DescribeLocation(string character)
    {
        if (!_chat.CurrentSystems.TryGetValue(character, out var system))
            return $"{character}: unknown (no Local chat log yet; it appears once the client writes one)";
        var kind = _intel?.Classify(system) ?? SpaceKind.KnownSpace;
        if (kind == SpaceKind.KnownSpace) return $"{character}: {system}";
        var where = kind == SpaceKind.Abyssal ? "Abyssal deadspace" : $"{system} (wormhole space)";
        bool on = kind == SpaceKind.Abyssal ? _settings.AbyssalIntelEnabled : _settings.WormholeIntelEnabled;
        int jumps = kind == SpaceKind.Abyssal ? _settings.AbyssalIntelJumps : _settings.WormholeIntelJumps;
        var anchor = LastKnownFor(character);
        if (!on) return $"{character}: {where}. Alerts off (Abyssal / WH alerts tab).";
        if (anchor == null) return $"{character}: {where}. No known-space system on record yet" +
                                   (kind == SpaceKind.Wormhole && _settings.WormholeNameMatch ? $"; alerting only on reports naming {system}." : ".");
        return $"{character}: {where}. Watching around {anchor}, {EntryRangeText(jumps)}.";
    }

    private void UpdateDeepInfo()
    {
        var lines = _clients.Where(c => c.IsLoggedIn).Select(c => DescribeLocation(c.DisplayName)).ToList();
        AnchorText.Text = lines.Count > 0 ? string.Join("\n", lines) : "No logged-in EVE clients.";
        var remembered = _settings.LastKnownSpace.Where(p => !_clients.Any(c => c.IsLoggedIn && c.DisplayName.Equals(p.Key, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => $"{p.Key}: {p.Value}").ToList();
        AnchorRemembered.Text = remembered.Count > 0 ? "Remembered for characters not logged in: " + string.Join(" · ", remembered) : "";
    }

    // Banner detail for an alert raised from Abyssal / wormhole space.
    private static string DeepDetail(IntelHit hit)
    {
        var where = hit.Kind == SpaceKind.Abyssal ? "Abyssal space" : hit.Via ?? "wormhole space";
        if (hit.Via != null && hit.ReportedSystem.Equals(hit.Via, StringComparison.OrdinalIgnoreCase)) return $"{hit.Via} · the wormhole you're in";
        return hit.Jumps == 0
            ? $"{hit.ReportedSystem} · your entry system · you're in {where}"
            : $"{hit.ReportedSystem} · {JumpText(hit.Jumps)} from your entry system {hit.CharacterSystem} · you're in {where}";
    }

    // ---------- tab handlers ----------

    private void AbyssWh_Click(object sender, RoutedEventArgs e)
    {
        _settings.AbyssalIntelEnabled = AbyssAlertsBox.IsChecked == true;
        _settings.WormholeIntelEnabled = WhAlertsBox.IsChecked == true;
        _settings.WormholeNameMatch = WhNameBox.IsChecked == true;
        SettingsStore.Save(_settings);
        UpdateDeepInfo();
    }

    private void AbyssWhJumps_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_deepReady) return;
        _settings.AbyssalIntelJumps = Math.Clamp((int)Math.Round(AbyssJumpsSlider.Value), 0, 5);
        _settings.WormholeIntelJumps = Math.Clamp((int)Math.Round(WhJumpsSlider.Value), 0, 5);
        AbyssJumpsText.Text = EntryRangeText(_settings.AbyssalIntelJumps);
        WhJumpsText.Text = EntryRangeText(_settings.WormholeIntelJumps);
        SettingsStore.Save(_settings);
        UpdateDeepInfo();
    }

    private void TestDeepAlert_Click(object sender, RoutedEventArgs e)
    {
        int i = ClientList.SelectedIndex;
        var client = i >= 0 && i < _clients.Count ? _clients[i] : _clients.FirstOrDefault(c => c.IsLoggedIn) ?? _clients.FirstOrDefault();
        if (client == null) { MessageBox.Show("Start an EVE client first."); return; }
        var anchor = LastKnownFor(client.DisplayName) ?? _chat.CurrentSystems.GetValueOrDefault(client.DisplayName, "Jita");
        var hit = new IntelHit(client.DisplayName, anchor, anchor, 0,
            new ChatMessage("Test channel", client.DisplayName, "", "Naga Preview", $"{anchor} +3 neutrals on the gate (test alert)"),
            SpaceKind.Wormhole, "J123456");
        int sequence = _intelAlerts.TryGetValue(client.DisplayName, out var old) ? old.Sequence + 1 : 1;
        _intelAlerts[client.DisplayName] = (DateTime.UtcNow.AddSeconds(Math.Clamp(_settings.IntelAlertSeconds, 5, 600)), hit, sequence);
        _intelSoundAt.Remove(client.DisplayName);
        PlayIntelSound(client.DisplayName);
        if (_previews.TryGetValue(client.Handle, out var preview)) UpdatePreviewAlerts(preview);
        DeepStatus.Text = $"Test alert on {client.DisplayName}, as if it were in J123456 with {anchor} as its entry system (switch to that client to clear it).";
    }
}
