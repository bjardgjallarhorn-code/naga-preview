using NagaPreview.Linux.Drawing;
using NagaPreview.Linux.Native;
using NagaPreview.Linux.Platform;
using NagaPreview.Linux.Ui;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// Intel Monitoring tab (with Killboard intel at the bottom). Reads Local chat logs for each character's system and
// the chosen intel channels for reports; a report within range shows an Intel Alert on that character's preview.
internal sealed partial class App
{
    private readonly ChatLogMonitor _chat = new();
    private IntelEngine? _intel;
    private readonly Dictionary<string, (DateTime Until, IntelHit Hit, int Sequence)> _intelAlerts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _intelSoundAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _intelRecent = new();
    private string _detectedChannelsKey = "\0";
    private int _intelInfoTick;
    private nint _intelEnabledBox, _intelAudioBox, _intelSecondsBox, _intelJumpsText, _intelChannelRows, _intelChannelBox, _detectedChannels;
    private nint _intelSystemsText, _intelRecentText, _intelStatus;

    private nint BuildIntelTab()
    {
        try { _intel = new IntelEngine(EveMap.LoadEmbedded()); }
        catch (Exception ex) { CrashLog.Write("loading the map", ex); }
        _chat.IsKnownSpace = name => _intel?.Map.Find(name) != null;
        _chat.OnIntelMessage = OnIntelMessage;
        ApplyIntelChannels();
        _settings.IntelMaxJumps = Math.Clamp(_settings.IntelMaxJumps, 1, 5);

        var page = G.VBox(3);
        G.Add(page, _intelEnabledBox = G.Check("Watch intel channels and show an Intel Alert when hostiles are reported near my characters", _settings.IntelEnabled, on =>
        {
            _settings.IntelEnabled = on;
            if (!on) _intelAlerts.Clear();
            SaveIntel();
            PollAlerts();
        }));
        G.Add(page, Hint("Each character's current system comes from its Local chat log. When a ticked intel channel names a system within the alert range, that character's preview shows \"Intel Alert:\" with the report text, glows red and plays a sound. Lines saying clr or clear are ignored. Switching into that client clears the alert."));

        G.Add(page, G.Heading("Alert range", 12));
        var range = G.HBox(10);
        G.Add(range, G.Slider(1, 5, 1, _settings.IntelMaxJumps, 220, v =>
        {
            _settings.IntelMaxJumps = Math.Clamp((int)v, 1, 5);
            G.Text(_intelJumpsText, JumpText(_settings.IntelMaxJumps));
            SettingsStore.Save(_settings);
        }));
        G.Add(range, _intelJumpsText = G.Label(JumpText(_settings.IntelMaxJumps), "heading", wrap: false));
        G.Add(page, range);
        G.Add(page, Hint("Reports in the character's own system always count."));

        G.Add(page, G.Heading("Intel channels (tick the ones to watch)", 12));
        G.Add(page, _intelChannelRows = G.VBox(1));
        var add = G.HBox(4);
        G.Add(add, _intelChannelBox = G.Entry("", 30));
        Gtk.gtk_entry_set_placeholder_text(_intelChannelBox, "Channel name exactly as shown in EVE, e.g. I. Ftn Intel");
        G.On(_intelChannelBox, "activate", () => { AddIntelChannel(G.EntryText(_intelChannelBox)); G.SetEntry(_intelChannelBox, ""); });
        G.Add(add, G.Button("Add channel", () => { AddIntelChannel(G.EntryText(_intelChannelBox)); G.SetEntry(_intelChannelBox, ""); }));
        G.Add(page, G.Margin(add, 0, 4, 0, 0));
        G.Add(page, G.Margin(Hint("Channels found in your chat logs (click to add):"), 3, 8, 3, 2));
        G.Add(page, _detectedChannels = G.Wrap());

        G.Add(page, G.Heading("Alert", 12));
        G.Add(page, _intelAudioBox = G.Check("Play a sound (pick which on the Sounds tab)", _settings.IntelAudio, on =>
        {
            _settings.IntelAudio = on;
            SettingsStore.Save(_settings);
            RefreshSoundRows();
        }));
        var seconds = G.HBox(4);
        G.Add(seconds, G.Label("Keep the Intel Alert up for", wrap: false));
        G.Add(seconds, _intelSecondsBox = G.Entry(_settings.IntelAlertSeconds.ToString(), 4, text =>
        {
            if (int.TryParse(text, out var s) && s is >= 5 and <= 600) _settings.IntelAlertSeconds = s;
            G.SetEntry(_intelSecondsBox, _settings.IntelAlertSeconds.ToString());
            SettingsStore.Save(_settings);
        }));
        G.Add(seconds, G.Label("seconds after the latest report", wrap: false));
        G.Add(page, seconds);
        var test = G.Wrap();
        G.Flow(test, G.Button("Test Intel Alert on selected client", TestIntel));
        G.Add(page, G.Margin(test, 0, 6, 0, 0));

        BuildKillboardSection(page);

        G.Add(page, G.Heading("Where your characters are", 12));
        G.Add(page, _intelSystemsText = G.Label(""));
        G.Add(page, G.Heading("Recent reports in range", 12));
        G.Add(page, _intelRecentText = Warn("None yet."));
        G.Add(page, _intelStatus = Status());
        AfterShow += () => { RebuildIntelChannelRows(); UpdateIntelInfo(); };
        return page;
    }

    private void ApplyIntelChannels() =>
        _chat.SetIntelChannels(_settings.IntelChannels.Where(c => c.Enabled).Select(c => c.Name));

    // Called from the alert timer (every 0.5 s).
    private void PollIntel()
    {
        if (_intel == null || (!_settings.IntelEnabled && !_settings.KillboardEnabled)) return;
        _chat.Poll();          // Local chat logs also tell Killboard intel where each character is
        SyncLastKnownSpace();
        PollKillboard();
        if (++_intelInfoTick % 4 == 0) { UpdateIntelInfo(); UpdateDeepInfo(); }
    }

    private void OnIntelMessage(ChatMessage message)
    {
        if (_intel == null || !_settings.IntelEnabled) return;   // chat logs may be read for Killboard intel alone
        var online = new HashSet<string>(_clients.Where(c => c.IsLoggedIn).Select(c => c.DisplayName), StringComparer.OrdinalIgnoreCase);
        foreach (var hit in _intel.Evaluate(message, IntelOrigins(online)))
        {
            int sequence = _intelAlerts.TryGetValue(hit.Character, out var old) ? old.Sequence + 1 : 1;
            _intelAlerts[hit.Character] = (DateTime.UtcNow.AddSeconds(Math.Clamp(_settings.IntelAlertSeconds, 5, 600)), hit, sequence);
            var place = hit.Kind == SpaceKind.KnownSpace ? $"in {hit.CharacterSystem}"
                : $"in {(hit.Kind == SpaceKind.Abyssal ? "Abyssal space" : hit.Via)}, entry system {hit.CharacterSystem}";
            AddIntelRecent($"{DateTime.Now:HH:mm:ss}  {hit.Character} {place}: {hit.ReportedSystem} ({JumpText(hit.Jumps)})  [{message.Channel}] {message.Sender}: {message.Text}");
            PlayIntelSound(hit.Character);
        }
    }

    private void PlayIntelSound(string character)
    {
        if (!_settings.IntelAudio) return;
        if (_intelSoundAt.TryGetValue(character, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(8)) return;
        _intelSoundAt[character] = DateTime.UtcNow;
        PlayAlertSound(SoundSlots.Intel);
    }

    private void AddIntelRecent(string line)
    {
        _intelRecent.Insert(0, line);
        if (_intelRecent.Count > 8) _intelRecent.RemoveAt(_intelRecent.Count - 1);
        G.Text(_intelRecentText, string.Join("\n", _intelRecent));
    }

    private static IntelBanner IntelBannerFor(IntelHit hit)
    {
        var report = string.Join(' ', hit.Message.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var detail = (hit.Kind == SpaceKind.KnownSpace ? $"{hit.ReportedSystem} · {JumpText(hit.Jumps)}" : DeepDetail(hit)) + $" · {hit.Message.Channel}";
        if (hit.Message.Sender.Length > 0) detail += $" · {hit.Message.Sender}";
        return new IntelBanner(report.Length > 0 ? report : hit.ReportedSystem, detail);
    }

    private (IntelHit Hit, int Sequence)? ActiveIntel(string character)
    {
        if (!_intelAlerts.TryGetValue(character, out var alert)) return null;
        if (alert.Until > DateTime.UtcNow && _settings.IntelEnabled) return (alert.Hit, alert.Sequence);
        _intelAlerts.Remove(character);
        return null;
    }

    // Switching into a client counts as having checked local.
    private void ClearIntelFor(nint window)
    {
        var client = _clients.FirstOrDefault(c => c.Handle == window);
        if (client == null) return;
        bool cleared = _intelAlerts.Remove(client.DisplayName) | _killAlerts.Remove(client.DisplayName);
        if (!cleared) return;
        if (_previews.TryGetValue(window, out var preview)) UpdatePreviewAlerts(preview);
    }

    private void UpdateIntelInfo()
    {
        if (_intelSystemsText == 0) return;
        var lines = _clients.Where(c => c.IsLoggedIn).Select(c => DescribeLocation(c.DisplayName)).ToList();
        G.Text(_intelSystemsText, lines.Count > 0 ? string.Join("\n", lines) : "No logged-in EVE clients.");
        int enabled = _settings.IntelChannels.Count(c => c.Enabled);
        G.Text(_intelStatus, !_settings.IntelEnabled ? "Intel monitoring is off."
            : enabled == 0 ? "Add and tick at least one intel channel."
            : $"Watching {enabled} channel(s) • reading {_chat.TrackedFileCount} chat log(s) in {ChatFolderText()} • map {_intel?.Map.SystemCount ?? 0} systems.");

        // Suggest channels seen in the chat logs that aren't in the list yet.
        var suggestions = _chat.SeenChannels
            .Where(n => !n.Equals("Local", StringComparison.OrdinalIgnoreCase) && !_settings.IntelChannels.Any(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(n => n.Contains("intel", StringComparison.OrdinalIgnoreCase)).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var key = string.Join("|", suggestions);
        if (key == _detectedChannelsKey) return;
        _detectedChannelsKey = key;
        G.Clear(_detectedChannels);
        foreach (var name in suggestions)
        {
            var button = G.Css(G.Button("+ " + name, () => Loop.Post(() => AddIntelChannel(name))), "chip");
            G.Flow(_detectedChannels, button);
        }
        if (suggestions.Count == 0) G.Flow(_detectedChannels, Hint("(none found yet)"));
        Gtk.gtk_widget_show_all(_detectedChannels);
    }

    private void RebuildIntelChannelRows()
    {
        G.Clear(_intelChannelRows);
        foreach (var channel in _settings.IntelChannels)
        {
            var row = G.HBox(4);
            G.Add(row, G.Check(channel.Name, channel.Enabled, on => { channel.Enabled = on; SaveIntel(); }), expand: true);
            G.Add(row, G.Button("Remove", () => { _settings.IntelChannels.Remove(channel); SaveIntel(); Loop.Post(RebuildIntelChannelRows); }, small: true));
            G.Add(_intelChannelRows, row);
        }
        if (_settings.IntelChannels.Count == 0)
            G.Add(_intelChannelRows, Hint("No channels yet. Type one below or click a channel found in your chat logs."));
        Gtk.gtk_widget_show_all(_intelChannelRows);
    }

    private void AddIntelChannel(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        var existing = _settings.IntelChannels.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing != null) existing.Enabled = true;
        else _settings.IntelChannels.Add(new IntelChannel { Name = name, Enabled = true });
        SaveIntel();
        RebuildIntelChannelRows();
    }

    private void SaveIntel()
    {
        ApplyIntelChannels();
        SettingsStore.Save(_settings);
        _detectedChannelsKey = "\0";   // never matches, so the suggestions are rebuilt even when none are left
        UpdateIntelInfo();
    }

    private void TestIntel()
    {
        if (SelectedClient(fallback: true) is not { } client) { G.Info(_window, "Start an EVE client first."); return; }
        var system = _chat.CurrentSystems.GetValueOrDefault(client.DisplayName, "Test");
        var hit = new IntelHit(client.DisplayName, system, system, 0,
            new ChatMessage("Test channel", client.DisplayName, "", "Naga Preview", $"{system} +2 neutrals on gate (test alert)"));
        int sequence = _intelAlerts.TryGetValue(client.DisplayName, out var old) ? old.Sequence + 1 : 1;
        _intelAlerts[client.DisplayName] = (DateTime.UtcNow.AddSeconds(Math.Clamp(_settings.IntelAlertSeconds, 5, 600)), hit, sequence);
        _intelSoundAt.Remove(client.DisplayName);
        PlayIntelSound(client.DisplayName);
        if (_previews.TryGetValue(client.Handle, out var preview)) UpdatePreviewAlerts(preview);
        SetStatus($"Test intel alert on {client.DisplayName} (switch to that client to clear it).");
        _statusHeld = true;
    }

    private string ChatFolderText()
    {
        var folders = LogDirectories.Combine(_chat.Directory, _chat.ExtraDirectories);
        return folders.Count switch { 0 => "no Chatlogs folder (Performance tab)", 1 => LogFolders.Shorten(folders[0]), _ => $"{folders.Count} Chatlogs folders" };
    }
}
