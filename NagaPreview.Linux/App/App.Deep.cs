using NagaPreview.Linux.Ui;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// "Abyssal / WH alerts" tab. In Abyssal deadspace and wormhole space there is no stargate route to measure from, so
// these alerts measure from the last known-space system the character was in (from its Local chat log, remembered
// between sessions) and keep using the intel channels ticked on the Intel Monitoring tab.
internal sealed partial class App
{
    private bool _lastKnownDirty;
    private DateTime _lastKnownSaveAt;
    private nint _abyssBox, _whBox, _whNameBox, _abyssJumpsText, _whJumpsText, _anchorText, _anchorRemembered, _deepStatus;

    private nint BuildDeepTab()
    {
        var page = G.VBox(3);
        G.Add(page, Hint("Intel alerts normally measure from the system each character is in. Abyssal deadspace and wormhole space have no stargate route to measure from, so these alerts measure from the last known-space system the character was in, read from its Local chat log and remembered between sessions. They keep watching the intel channels ticked on the Intel Monitoring tab and show the same Intel Alert on the preview."));

        G.Add(page, G.Heading("Abyssal deadspace", 12));
        G.Add(page, _abyssBox = G.Check("While in an Abyssal pocket, alert on reports near the system I entered from", _settings.AbyssalIntelEnabled, _ => SaveDeepChecks()));
        var abyss = G.HBox(10);
        G.Add(abyss, G.Slider(0, 5, 1, _settings.AbyssalIntelJumps, 220, v =>
        {
            _settings.AbyssalIntelJumps = Math.Clamp((int)v, 0, 5);
            G.Text(_abyssJumpsText, EntryRangeText(_settings.AbyssalIntelJumps));
            SettingsStore.Save(_settings);
            UpdateDeepInfo();
        }));
        G.Add(abyss, _abyssJumpsText = G.Label(EntryRangeText(_settings.AbyssalIntelJumps), "heading", wrap: false));
        G.Add(page, abyss);
        G.Add(page, Warn("Abyssal deadspace has no Local channel. If EVE doesn't write the move to the Local log, the character simply keeps showing its entry system, and the normal Intel Monitoring range watches that same place, so you're covered either way."));

        G.Add(page, G.Heading("Wormhole space (J-space, Thera)", 12));
        G.Add(page, _whBox = G.Check("While in wormhole space, alert on reports near my last known-space system", _settings.WormholeIntelEnabled, _ => SaveDeepChecks()));
        var wh = G.HBox(10);
        G.Add(wh, G.Slider(0, 5, 1, _settings.WormholeIntelJumps, 220, v =>
        {
            _settings.WormholeIntelJumps = Math.Clamp((int)v, 0, 5);
            G.Text(_whJumpsText, EntryRangeText(_settings.WormholeIntelJumps));
            SettingsStore.Save(_settings);
            UpdateDeepInfo();
        }));
        G.Add(wh, _whJumpsText = G.Label(EntryRangeText(_settings.WormholeIntelJumps), "heading", wrap: false));
        G.Add(page, wh);
        G.Add(page, _whNameBox = G.Check("Also alert when a report names the wormhole I'm in (e.g. J123456)", _settings.WormholeNameMatch, _ => SaveDeepChecks()));
        G.Add(page, Hint("Going deeper through more wormholes keeps the same reference: the last known-space system before you went in. Coming out into known space switches back to normal intel from wherever you exit."));

        G.Add(page, G.Heading("Where your characters are", 12));
        G.Add(page, _anchorText = G.Label(""));
        G.Add(page, _anchorRemembered = Hint(""));
        var test = G.Wrap();
        G.Flow(test, G.Button("Test wormhole alert on selected client", TestDeepAlert));
        G.Add(page, G.Margin(test, 0, 6, 0, 0));
        G.Add(page, _deepStatus = Status());
        AfterShow += UpdateDeepInfo;
        return page;
    }

    private static string EntryRangeText(int jumps) => jumps == 0 ? "that system only" : $"within {JumpText(jumps)} of it";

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
        if (_anchorText == 0) return;
        var lines = _clients.Where(c => c.IsLoggedIn).Select(c => DescribeLocation(c.DisplayName)).ToList();
        G.Text(_anchorText, lines.Count > 0 ? string.Join("\n", lines) : "No logged-in EVE clients.");
        var remembered = _settings.LastKnownSpace.Where(p => !_clients.Any(c => c.IsLoggedIn && c.DisplayName.Equals(p.Key, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => $"{p.Key}: {p.Value}").ToList();
        G.Text(_anchorRemembered, remembered.Count > 0 ? "Remembered for characters not logged in: " + string.Join(" · ", remembered) : "");
    }

    private static string DeepDetail(IntelHit hit)
    {
        var where = hit.Kind == SpaceKind.Abyssal ? "Abyssal space" : hit.Via ?? "wormhole space";
        if (hit.Via != null && hit.ReportedSystem.Equals(hit.Via, StringComparison.OrdinalIgnoreCase)) return $"{hit.Via} · the wormhole you're in";
        return hit.Jumps == 0
            ? $"{hit.ReportedSystem} · your entry system · you're in {where}"
            : $"{hit.ReportedSystem} · {JumpText(hit.Jumps)} from your entry system {hit.CharacterSystem} · you're in {where}";
    }

    private void SaveDeepChecks()
    {
        _settings.AbyssalIntelEnabled = G.IsChecked(_abyssBox);
        _settings.WormholeIntelEnabled = G.IsChecked(_whBox);
        _settings.WormholeNameMatch = G.IsChecked(_whNameBox);
        SettingsStore.Save(_settings);
        UpdateDeepInfo();
    }

    private void TestDeepAlert()
    {
        if (SelectedClient(fallback: true) is not { } client) { G.Info(_window, "Start an EVE client first."); return; }
        var anchor = LastKnownFor(client.DisplayName) ?? _chat.CurrentSystems.GetValueOrDefault(client.DisplayName, "Jita");
        var hit = new IntelHit(client.DisplayName, anchor, anchor, 0,
            new ChatMessage("Test channel", client.DisplayName, "", "Naga Preview", $"{anchor} +3 neutrals on the gate (test alert)"),
            SpaceKind.Wormhole, "J123456");
        int sequence = _intelAlerts.TryGetValue(client.DisplayName, out var old) ? old.Sequence + 1 : 1;
        _intelAlerts[client.DisplayName] = (DateTime.UtcNow.AddSeconds(Math.Clamp(_settings.IntelAlertSeconds, 5, 600)), hit, sequence);
        _intelSoundAt.Remove(client.DisplayName);
        PlayIntelSound(client.DisplayName);
        if (_previews.TryGetValue(client.Handle, out var preview)) UpdatePreviewAlerts(preview);
        G.Text(_deepStatus, $"Test alert on {client.DisplayName}, as if it were in J123456 with {anchor} as its entry system (switch to that client to clear it).");
    }
}
