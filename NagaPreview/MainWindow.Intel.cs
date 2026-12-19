using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NagaPreview.Models;
using NagaPreview.Services;
using NagaPreview.Windows;
namespace NagaPreview;

// v0.9: Intel Monitoring tab. Reads Local chat logs for each character's system and the chosen intel
// channels for reports; a report within range shows an Intel Alert (the report itself) on that character's preview.
public partial class MainWindow
{
    private readonly ChatLogMonitor _chat = new();
    private IntelEngine? _intel;
    private readonly Dictionary<string, (DateTime Until, IntelHit Hit, int Sequence)> _intelAlerts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _intelSoundAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _intelRecent = new();
    private string _detectedChannelsKey = "";
    private bool _intelReady;
    private int _intelInfoTick;

    private void InitIntel()
    {
        try { _intel = new IntelEngine(EveMap.LoadEmbedded()); }
        catch (Exception ex) { IntelStatus.Text = "Map data failed to load: " + ex.Message; }
        _chat.IsKnownSpace = name => _intel?.Map.Find(name) != null;   // tracks each character's last known-space system
        if (!string.IsNullOrWhiteSpace(_settings.ChatLogDirectory)) _chat.Directory = _settings.ChatLogDirectory;
        _chat.OnIntelMessage = OnIntelMessage;
        ApplyIntelChannels();
        IntelEnabledBox.IsChecked = _settings.IntelEnabled;
        IntelAudioBox.IsChecked = _settings.IntelAudio;
        IntelSecondsBox.Text = _settings.IntelAlertSeconds.ToString();
        _settings.IntelMaxJumps = Math.Clamp(_settings.IntelMaxJumps, 1, 5);
        IntelJumpsSlider.Value = _settings.IntelMaxJumps;
        IntelJumpsText.Text = JumpText(_settings.IntelMaxJumps);
        IntelChannelBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddIntelChannel_Click(IntelChannelBox, new RoutedEventArgs()); };
        RebuildIntelChannelRows();
        InitDeep();
        InitKillboard();
        _intelReady = true;
    }

    private static string JumpText(int jumps) => jumps == 0 ? "same system" : jumps == 1 ? "1 jump" : $"{jumps} jumps";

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
        IntelRecentText.Text = string.Join("\n", _intelRecent);
    }

    // Banner text: the report as typed in the channel, then where it is, how far, which channel and who said it.
    private static IntelBanner IntelBannerFor(IntelHit hit)
    {
        var report = string.Join(' ', hit.Message.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var detail = (hit.Kind == SpaceKind.KnownSpace ? $"{hit.ReportedSystem} · {JumpText(hit.Jumps)}" : DeepDetail(hit)) + $" · {hit.Message.Channel}";
        if (hit.Message.Sender.Length > 0) detail += $" · {hit.Message.Sender}";
        return new IntelBanner(report.Length > 0 ? report : hit.ReportedSystem, detail);
    }

    // Active intel alert for a character, if any.
    private (IntelHit Hit, int Sequence)? ActiveIntel(string character)
    {
        if (!_intelAlerts.TryGetValue(character, out var alert)) return null;
        if (alert.Until > DateTime.UtcNow && _settings.IntelEnabled) return (alert.Hit, alert.Sequence);
        _intelAlerts.Remove(character);
        return null;
    }

    // Switching into a client counts as having checked local.
    private void ClearIntelFor(nint hwnd)
    {
        var client = _clients.FirstOrDefault(c => c.Handle == hwnd);
        if (client == null) return;
        bool cleared = _intelAlerts.Remove(client.DisplayName) | _killAlerts.Remove(client.DisplayName);
        if (!cleared) return;
        if (_previews.TryGetValue(hwnd, out var preview)) UpdatePreviewAlerts(preview);
    }

    private void UpdateIntelInfo()
    {
        var lines = new List<string>();
        foreach (var c in _clients.Where(c => c.IsLoggedIn)) lines.Add(DescribeLocation(c.DisplayName));
        IntelSystemsText.Text = lines.Count > 0 ? string.Join("\n", lines) : "No logged-in EVE clients.";
        int enabled = _settings.IntelChannels.Count(c => c.Enabled);
        IntelStatus.Text = !_settings.IntelEnabled ? "Intel monitoring is off."
            : enabled == 0 ? "Add and tick at least one intel channel."
            : $"Watching {enabled} channel(s) • reading {_chat.TrackedFileCount} chat log(s) • map {_intel?.Map.SystemCount ?? 0} systems.";

        // Suggest channels seen in the chat logs that aren't in the list yet.
        var suggestions = _chat.SeenChannels
            .Where(n => !n.Equals("Local", StringComparison.OrdinalIgnoreCase) && !_settings.IntelChannels.Any(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(n => n.Contains("intel", StringComparison.OrdinalIgnoreCase)).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var key = string.Join("|", suggestions);
        if (key == _detectedChannelsKey) return;
        _detectedChannelsKey = key;
        DetectedChannelsPanel.Children.Clear();
        foreach (var name in suggestions)
        {
            var button = new Button { Content = "+ " + name, Padding = new Thickness(6, 2, 6, 2) };
            button.Click += (_, _) => AddIntelChannel(name);
            DetectedChannelsPanel.Children.Add(button);
        }
        if (suggestions.Count == 0) DetectedChannelsPanel.Children.Add(new TextBlock { Text = "(none found yet)", Foreground = System.Windows.Media.Brushes.Gray });
    }

    private void RebuildIntelChannelRows()
    {
        IntelChannelRows.Children.Clear();
        foreach (var channel in _settings.IntelChannels)
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            var remove = new Button { Content = "Remove", Padding = new Thickness(8, 2, 8, 2) };
            DockPanel.SetDock(remove, Dock.Right);
            var box = new CheckBox { Content = channel.Name, IsChecked = channel.Enabled, VerticalAlignment = VerticalAlignment.Center };
            box.Click += (_, _) => { channel.Enabled = box.IsChecked == true; SaveIntel(); };
            remove.Click += (_, _) => { _settings.IntelChannels.Remove(channel); SaveIntel(); RebuildIntelChannelRows(); };
            row.Children.Add(remove);
            row.Children.Add(box);
            IntelChannelRows.Children.Add(row);
        }
        if (_settings.IntelChannels.Count == 0)
            IntelChannelRows.Children.Add(new TextBlock { Text = "No channels yet. Type one below or click a channel found in your chat logs.", Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap });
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

    private void AddIntelChannel_Click(object sender, RoutedEventArgs e)
    {
        AddIntelChannel(IntelChannelBox.Text);
        IntelChannelBox.Text = "";
    }

    private void IntelEnabled_Click(object sender, RoutedEventArgs e)
    {
        _settings.IntelEnabled = IntelEnabledBox.IsChecked == true;
        if (!_settings.IntelEnabled) _intelAlerts.Clear();
        SaveIntel();
        PollAlerts();
    }

    private void IntelJumps_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_intelReady) return; // fires while the window is being built
        _settings.IntelMaxJumps = Math.Clamp((int)Math.Round(IntelJumpsSlider.Value), 1, 5);
        IntelJumpsText.Text = JumpText(_settings.IntelMaxJumps);
        SettingsStore.Save(_settings);
    }

    private void IntelAudio_Click(object sender, RoutedEventArgs e)
    {
        _settings.IntelAudio = IntelAudioBox.IsChecked == true;
        SettingsStore.Save(_settings);
        RefreshSoundRows();
    }

    private void IntelSeconds_LostFocus(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(IntelSecondsBox.Text, out var seconds) && seconds is >= 5 and <= 600) _settings.IntelAlertSeconds = seconds;
        IntelSecondsBox.Text = _settings.IntelAlertSeconds.ToString();
        SettingsStore.Save(_settings);
    }

    private void TestIntel_Click(object sender, RoutedEventArgs e)
    {
        int i = ClientList.SelectedIndex;
        var client = i >= 0 && i < _clients.Count ? _clients[i] : _clients.FirstOrDefault(c => c.IsLoggedIn) ?? _clients.FirstOrDefault();
        if (client == null) { MessageBox.Show("Start an EVE client first."); return; }
        var system = _chat.CurrentSystems.GetValueOrDefault(client.DisplayName, "Test");
        var hit = new IntelHit(client.DisplayName, system, system, 0,
            new ChatMessage("Test channel", client.DisplayName, "", "Naga Preview", $"{system} +2 neutrals on gate (test alert)"));
        int sequence = _intelAlerts.TryGetValue(client.DisplayName, out var old) ? old.Sequence + 1 : 1;
        _intelAlerts[client.DisplayName] = (DateTime.UtcNow.AddSeconds(Math.Clamp(_settings.IntelAlertSeconds, 5, 600)), hit, sequence);
        _intelSoundAt.Remove(client.DisplayName);
        PlayIntelSound(client.DisplayName);
        if (_previews.TryGetValue(client.Handle, out var preview)) UpdatePreviewAlerts(preview);
        Status.Text = $"Test intel alert on {client.DisplayName} (switch to that client to clear it).";
    }
}
