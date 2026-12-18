using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using NagaPreview.Models;
using NagaPreview.Services;
using NagaPreview.Windows;
namespace NagaPreview;

public partial class MainWindow : Window
{
    private readonly Settings _settings = SettingsStore.Load();
    private readonly Dictionary<nint, PreviewWindow> _previews = new();
    // v0.7: client discovery (slow-changing) and alert polling (latency-sensitive) run on separate timers.
    private readonly DispatcherTimer _clientTimer = new(DispatcherPriority.Background);
    private readonly DispatcherTimer _alertTimer = new(DispatcherPriority.Normal);
    private readonly CombatLogMonitor _combat = new();
    private readonly TankStatusMonitor _tank = new();
    private readonly LogTankEstimator _estimator = new();
    private readonly Dictionary<string, DateTime> _lastAudio = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<nint, TankAlert> _testAlerts = new();
    private readonly List<ActiveEffect> _effectBuffer = new();
    private readonly List<AlertLayer> _layerBuffer = new();
    private readonly List<AlertChip> _chipBuffer = new();
    private readonly List<string> _ewarBuffer = new();
    private Dictionary<string, ShipProfile> _profilesById = new();
    private List<EveClient> _clients = new();
    private string _clientSignature = "\0"; // never matches a real list, so the first refresh always rebuilds
    private nint? _selectedHandle;
    private bool _updatingList;
    private bool _showPreviews = true;

    public MainWindow()
    {
        InitializeComponent();
        ReloadProfiles();
        WidthBox.Text = _settings.PreviewWidth.ToString(); HeightBox.Text = _settings.PreviewHeight.ToString();
        TopmostBox.IsChecked = _settings.AlwaysOnTop; LabelsBox.IsChecked = _settings.ShowLabels;
        ActiveGlowBox.IsChecked = _settings.HighlightActiveClient; ActivePulseBox.IsChecked = _settings.PulseActiveClient;
        ActivePulseBox.IsEnabled = _settings.HighlightActiveClient;
        InitActiveColor();
        LockBox.IsChecked = _settings.LockPositions; HotkeysBox.IsChecked = _settings.HotkeysEnabled; CombatAlertsBox.IsChecked = _settings.CombatAlertsEnabled;
        VisualWarningsBox.IsChecked = _settings.VisualWarningsEnabled;
        EstimateBox.IsChecked = _settings.LogTankEstimationEnabled;
        HpBarsBox.IsChecked = _settings.ShowHpBars;
        HpPercentBox.IsChecked = _settings.ShowHpPercentages;
        AudioWarningsBox.IsChecked = _settings.AudioWarningsEnabled;
        ShieldBox.Text = _settings.ShieldThreshold.ToString();
        ArmorBox.Text = _settings.ArmorThreshold.ToString();
        HullBox.Text = _settings.HullThreshold.ToString();
        _combat.OnCombatEvent = (character, e) =>
        {
            if (_settings.LogTankEstimationEnabled) _estimator.Consume(character, ProfileFor(character), e);
            if (e.Kind is CombatEventKind.OutgoingModule or CombatEventKind.ModuleFailure) _moduleTracker?.Consume(character, e, DateTime.UtcNow);
        };
        _combat.DamageSeconds = _settings.DamageAlertSeconds;
        _combat.PointSeconds = _settings.PointAlertSeconds;
        _combat.WebSeconds = _settings.WebAlertSeconds;
        _combat.CapSeconds = _settings.CapAlertSeconds;
        _combat.EcmSeconds = _settings.EcmAlertSeconds;
        if (!string.IsNullOrWhiteSpace(_settings.CombatLogDirectory)) _combat.LogDirectory = _settings.CombatLogDirectory;
        _clientTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.RefreshMilliseconds, 500, 10000));
        _clientTimer.Tick += (_, _) => RefreshClients();
        _alertTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.AlertPollMilliseconds, 250, 5000));
        _alertTimer.Tick += (_, _) => PollAlerts();
        AutoMinimizeBox.IsChecked = _settings.AutoMinimizeInactive;
        IdleMinimizeBox.IsChecked = _settings.IdleMinimizeEnabled;
        IdleMinutesBox.Text = _settings.IdleMinimizeMinutes.ToString();
        RebuildHotkeyRows();
        InitIntel();
        InitSounds();
        InitStability();
        InitModules();
        InitOrder();
        InitRack();
        Loaded += (_, _) => { RefreshClients(); PollAlerts(); SetupHotkeys(); InstallForegroundHook(); _clientTimer.Start(); _alertTimer.Start(); };
        Closed += (_, _) =>
        {
            _clientTimer.Stop(); _alertTimer.Stop(); UnregisterHotkeys(); RemoveForegroundHook();
            _killFeed.Dispose();   // stops downloading; kills only ever lived in memory
            _source?.RemoveHook(Hook);
            foreach (var preview in _previews.Values.ToArray()) preview.Close();
            SettingsStore.Save(_settings);
        };
    }

    private void RefreshClients()
    {
        _clients = OrderClients(ClientDiscovery.Find());
        var signature = string.Join("\n", _clients.Select(c => $"{c.Handle}|{c.Title}"));
        if (signature != _clientSignature) { _clientSignature = signature; RebuildClientList(); RebuildNeverMinimizePanel(); RefreshModuleCharacters(); RebuildOrderRows(); RefreshHotkeyHints(); }

        var active = new HashSet<nint>(_clients.Select(c => c.Handle));
        foreach (var old in _previews.Keys.Where(h => !active.Contains(h)).ToArray()) { _previews[old].Close(); _previews.Remove(old); }
        for (int index = 0; index < _clients.Count; index++)
        {
            var client = _clients[index];
            if (_previews.TryGetValue(client.Handle, out var existing))
            {
                bool keyChanged = existing.Client.Key != client.Key;
                existing.UpdateClient(client);
                if (keyChanged) { existing.SetKeepActive(IsKeptActive(client)); ApplyRackView(existing); }
                // A character just logged in on this client: move the preview to that character's saved spot.
                if (keyChanged && client.IsLoggedIn && _settings.Positions.TryGetValue(client.Key, out var spot))
                {
                    double oldLeft = existing.Left, oldTop = existing.Top;
                    existing.Left = spot.Left; existing.Top = spot.Top;
                    if (!existing.IsOnScreen()) { existing.Left = oldLeft; existing.Top = oldTop; _settings.Positions.Remove(client.Key); }
                }
                continue;
            }
            var preview = new PreviewWindow(client, _settings);
            preview.SetKeepActive(IsKeptActive(client));
            ApplyRackView(preview);
            preview.KeepActiveToggled += OnKeepActiveToggled;
            preview.AreaAspectMeasured += OnAreaAspectMeasured;
            preview.PositionChanged += p =>
            {
                if (!p.Client.IsLoggedIn) return; // PIDs change every launch; only remember character positions
                _settings.Positions[p.Client.Key] = new WindowPlacement { Left = p.Left, Top = p.Top };
                SettingsStore.Save(_settings);
            };
            int slot = index;
            void PlaceDefault() { preview.Left = SystemParameters.WorkArea.Left + 10 + slot * (_settings.PreviewWidth + _settings.Spacing); preview.Top = SystemParameters.WorkArea.Top + 10; }
            if (_settings.Positions.TryGetValue(client.Key, out var saved)) { preview.Left = saved.Left; preview.Top = saved.Top; }
            else PlaceDefault();
            // Never leave a preview somewhere no monitor shows it.
            preview.Loaded += (_, _) =>
            {
                if (preview.IsOnScreen()) return;
                PlaceDefault();
                _settings.Positions.Remove(preview.Client.Key);
                SettingsStore.Save(_settings);
                Status.Text = $"{preview.Client.DisplayName}: saved preview position was off-screen; moved it back to the top-left of the main monitor.";
            };
            _previews[client.Handle] = preview;
            if (_showPreviews) preview.Show(); // ShowActivated=False: a new client never steals focus from EVE
            UpdatePreviewAlerts(preview);
        }
        CheckIdleClients();
        UpdateActiveHighlights();
        var logs = ReadsGameLogs ? $" • watching {_combat.TrackedFileCount} game log(s)" : "";
        Status.Text = $"{_clients.Count} EVE client(s) detected • {_previews.Count} preview(s){logs}";
    }

    private void RebuildClientList()
    {
        _updatingList = true;
        try
        {
            ClientList.ItemsSource = _clients.Select((c, i) => $"{i + 1}. {c.DisplayName}   (PID {c.ProcessId})").ToArray();
            int index = _selectedHandle is { } h ? _clients.FindIndex(c => c.Handle == h) : -1;
            ClientList.SelectedIndex = index;
            if (index < 0) _selectedHandle = null;
            NoClientsHint.Visibility = _clients.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _updatingList = false; }
    }

    private void PollAlerts()
    {
        // v0.14.1: each step is guarded; an error is logged to crash.log and skipped (see MainWindow.Stability.cs).
        if (ReadsGameLogs) Guard("reading game logs", _combat.Poll);
        Guard("intel", PollIntel);
        try { _tank.Poll(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        foreach (var preview in _previews.Values.ToList())
            Guard("drawing alerts for " + preview.Client.DisplayName, () => UpdatePreviewAlerts(preview));
        if (CrashLog.Caught != _shownCaught) UpdateStabilityInfo();
    }

    private void UpdatePreviewAlerts(PreviewWindow preview)
    {
        var name = preview.Client.DisplayName;
        bool combat = _settings.CombatAlertsEnabled;
        preview.RefreshMinimized();
        var tank = UpdateTankAlert(preview);
        // Edge glows from the outside in: intel, tank threshold, then damage, point/scram, web, neut/nos, ECM.
        // Labels (icon + text) name each EWAR effect and a low tank layer.
        _layerBuffer.Clear(); _chipBuffer.Clear();
        IntelBanner? banner = null;
        if (ActiveIntel(name) is { } intel)
        {
            banner = IntelBannerFor(intel.Hit);
            _layerBuffer.Add(new AlertLayer("intel", AlertStyle.Intel, intel.Sequence));
        }
        else if (ActiveKill(name) is { } kill) banner = KillBannerFor(kill.Hit);   // softer: banner only, no edge glow
        if (tank != TankAlert.None)
        {
            var (glyph, text, color) = tank switch
            {
                TankAlert.Shield => (AlertGlyph.Shield, "LOW SHIELD", AlertStyle.Shield),
                TankAlert.Armor => (AlertGlyph.Armor, "LOW ARMOR", AlertStyle.Armor),
                _ => (AlertGlyph.Hull, "LOW HULL", AlertStyle.Hull)
            };
            if (_settings.VisualWarningsEnabled) _layerBuffer.Add(new AlertLayer("tank:" + tank, color, 0));
            _chipBuffer.Add(new AlertChip(glyph, text, color));
        }
        if (combat)
        {
            if (_settings.VisualWarningsEnabled)
            {
                _combat.GetActiveEffects(name, _effectBuffer);
                foreach (var effect in _effectBuffer)
                    _layerBuffer.Add(new AlertLayer("fx:" + effect.Effect, ColorFor(effect.Effect), effect.Sequence));
            }
            _combat.GetEwarLabels(name, _ewarBuffer);
            foreach (var label in _ewarBuffer) _chipBuffer.Add(ChipFor(label));
        }
        preview.SetAlerts(_layerBuffer, _chipBuffer, banner);
        UpdateModuleIcons(preview);
        preview.KeepOverlayAligned();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) { RefreshClients(); PollAlerts(); }
    private void Show_Click(object sender, RoutedEventArgs e) { _showPreviews = true; foreach (var p in _previews.Values) if (!p.IsVisible) p.Show(); }
    private void Hide_Click(object sender, RoutedEventArgs e) { _showPreviews = false; foreach (var p in _previews.Values) p.Hide(); }

    // Tiles previews in client order (Client Order tab), left to right then row by row on the main screen.
    // Rows are as tall as their tallest preview (a module view makes a preview taller).
    private void Arrange_Click(object sender, RoutedEventArgs e)
    {
        var work = SystemParameters.WorkArea;
        double left = work.Left + 10, x = left, y = work.Top + 10, rowHeight = 0;
        int placed = 0, skipped = 0;
        foreach (var c in _clients)
        {
            if (!_previews.TryGetValue(c.Handle, out var p)) continue;
            double w = p.Width, h = p.Height;
            if (x > left && x + w > work.Right - 10) { x = left; y += rowHeight + _settings.Spacing; rowHeight = 0; }
            if (y + h > work.Bottom) { skipped++; continue; }
            p.Left = x; p.Top = y;
            x += w + _settings.Spacing;
            rowHeight = Math.Max(rowHeight, h);
            placed++;
            if (c.IsLoggedIn) _settings.Positions[c.Key] = new WindowPlacement { Left = p.Left, Top = p.Top };
        }
        SettingsStore.Save(_settings);
        var message = skipped > 0
            ? $"Arranged {placed} preview(s) in client order. {skipped} didn't fit on the main screen at this size and were left where they were: make previews smaller, or drag them to another monitor."
            : $"Arranged {placed} preview(s) in client order.";
        Status.Text = message;
        OrderStatus.Text = message;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(WidthBox.Text, out int width) || width < 120 || width > 1200 ||
            !int.TryParse(HeightBox.Text, out int height) || height < 80 || height > 900)
        { MessageBox.Show("Width must be 120–1200 and height must be 80–900.", "Invalid preview size"); return; }
        if (!int.TryParse(ShieldBox.Text, out int shield) || shield is < 0 or > 100 ||
            !int.TryParse(ArmorBox.Text, out int armor) || armor is < 0 or > 100 ||
            !int.TryParse(HullBox.Text, out int hull) || hull is < 0 or > 100)
        { MessageBox.Show("Thresholds must be whole percentages from 0 to 100.", "Invalid thresholds"); return; }
        _settings.ShieldThreshold = shield; _settings.ArmorThreshold = armor; _settings.HullThreshold = hull;
        _settings.VisualWarningsEnabled = VisualWarningsBox.IsChecked == true;
        _settings.LogTankEstimationEnabled = EstimateBox.IsChecked == true;
        _settings.ShowHpBars = HpBarsBox.IsChecked == true;
        _settings.ShowHpPercentages = HpPercentBox.IsChecked == true;
        _settings.HpDisplayLayout = "Strip";
        _settings.AudioWarningsEnabled = AudioWarningsBox.IsChecked == true;
        _settings.PreviewWidth = width; _settings.PreviewHeight = height;
        _settings.AlwaysOnTop = TopmostBox.IsChecked == true;
        _settings.ShowLabels = LabelsBox.IsChecked == true;
        _settings.LockPositions = LockBox.IsChecked == true;
        _settings.HotkeysEnabled = HotkeysBox.IsChecked == true;
        _settings.CombatAlertsEnabled = CombatAlertsBox.IsChecked == true;
        foreach (var p in _previews.Values) p.ApplySettings();
        SetupHotkeys(); SettingsStore.Save(_settings);
        RefreshSoundRows();   // "Audio warnings" is also on the Sounds tab
        PollAlerts();
        Status.Text = "Settings saved.";
    }

    private void ReloadProfiles()
    {
        _profilesById = _settings.ShipProfiles.Where(p => !string.IsNullOrEmpty(p.Id)).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        ShipProfileBox.ItemsSource = null;
        ShipProfileBox.ItemsSource = new ShipProfile[] { new ShipProfile { Id = "", Name = "Default thresholds" } }.Concat(_settings.ShipProfiles).ToArray();
        ShipProfileBox.SelectedIndex = 0;
    }

    private void Profiles_Click(object sender, RoutedEventArgs e)
    {
        var window = new ShipProfilesWindow(_settings) { Owner = this };
        window.ShowDialog();
        ReloadProfiles();
        SettingsStore.Save(_settings);
        PollAlerts();
    }

    private void AssignProfile_Click(object sender, RoutedEventArgs e)
    {
        int index = ClientList.SelectedIndex;
        if (index < 0 || index >= _clients.Count) { MessageBox.Show("Select an EVE client first."); return; }
        var character = _clients[index].DisplayName;
        var profile = ShipProfileBox.SelectedItem as ShipProfile;
        if (profile == null || string.IsNullOrEmpty(profile.Id)) _settings.CharacterShipProfiles.Remove(character);
        else _settings.CharacterShipProfiles[character] = profile.Id;
        SettingsStore.Save(_settings);
        PollAlerts();
        Status.Text = profile == null || string.IsNullOrEmpty(profile.Id) ? $"{character}: using default thresholds." : $"{character}: assigned {profile.Name}.";
    }

    private ShipProfile? ProfileFor(string character) =>
        _settings.CharacterShipProfiles.TryGetValue(character, out var id) && _profilesById.TryGetValue(id, out var profile) ? profile : null;

    private TankAlert UpdateTankAlert(PreviewWindow preview)
    {
        var name = preview.Client.DisplayName;
        var profile = ProfileFor(name);
        var alert = _testAlerts.TryGetValue(preview.Client.Handle, out var simulated)
            ? simulated
            : _tank.GetAlert(name, profile, _settings.ShieldThreshold, _settings.ArmorThreshold, _settings.HullThreshold);
        if (alert == TankAlert.None && _settings.LogTankEstimationEnabled) alert = _estimator.GetAlert(name, profile);
        var external = _tank.GetPercentages(name, profile);
        var estimated = external.HasValue || !_settings.LogTankEstimationEnabled ? null : _estimator.GetPercentages(name, profile);
        preview.SetHpOverlay(external ?? estimated, external.HasValue ? "FEED" : "EST");
        if (alert == TankAlert.None || !_settings.AudioWarningsEnabled) return alert;
        var key = $"{name}:{alert}";
        if (_lastAudio.TryGetValue(key, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(12)) return alert;
        _lastAudio[key] = DateTime.UtcNow;
        PlayAlertSound(SoundSlots.Tank);
        return alert;
    }

    private void Test(TankAlert alert)
    {
        var i = ClientList.SelectedIndex;
        if (i < 0 || i >= _clients.Count) { MessageBox.Show("Select a detected EVE client first."); return; }
        var handle = _clients[i].Handle;
        if (alert == TankAlert.None) _testAlerts.Remove(handle);
        else _testAlerts[handle] = alert;
        if (_previews.TryGetValue(handle, out var preview)) UpdatePreviewAlerts(preview);
    }

    // Lights every combat layer on the selected client, as if each log line had just arrived,
    // so the ring colours and stacking can be checked outside combat. They fade out on their own timers.
    private static Color ColorFor(CombatEffect effect) => effect switch
    {
        CombatEffect.Damage => AlertStyle.Damage, CombatEffect.Point => AlertStyle.Tackle, CombatEffect.Web => AlertStyle.Web,
        CombatEffect.Cap => AlertStyle.Cap, _ => AlertStyle.Ecm
    };

    private static AlertChip ChipFor(string ewar) => ewar switch
    {
        "SCRAM" => new AlertChip(AlertGlyph.Scram, "SCRAM", AlertStyle.Tackle),
        "POINT" => new AlertChip(AlertGlyph.Point, "POINT", AlertStyle.Tackle),
        "WEB" => new AlertChip(AlertGlyph.Web, "WEB", AlertStyle.Web),
        "NEUT" => new AlertChip(AlertGlyph.Neut, "NEUT", AlertStyle.Cap),
        "NOS" => new AlertChip(AlertGlyph.Nos, "NOS", AlertStyle.Cap),
        "JAM" => new AlertChip(AlertGlyph.Jam, "JAMMED", AlertStyle.Ecm),
        "BURST JAM" => new AlertChip(AlertGlyph.Jam, "LOCKS BROKEN", AlertStyle.Ecm),
        _ => new AlertChip(AlertGlyph.None, ewar, AlertStyle.Damage)
    };

    private void TestRings_Click(object sender, RoutedEventArgs e)
    {
        int i = ClientList.SelectedIndex;
        if (i < 0 || i >= _clients.Count) { MessageBox.Show("Select a detected EVE client first."); return; }
        if (!_settings.CombatAlertsEnabled || !_settings.VisualWarningsEnabled)
        { MessageBox.Show("Turn on \"Flash on combat-log alerts\" and \"Visual flashing\", then Apply and save settings."); return; }
        var name = _clients[i].DisplayName;
        foreach (var effect in new[] { CombatEffect.Damage, CombatEffect.Point, CombatEffect.Web, CombatEffect.Cap })
            _combat.Simulate(name, effect);
        if (_previews.TryGetValue(_clients[i].Handle, out var preview)) UpdatePreviewAlerts(preview);
    }

    private void ResetEstimate_Click(object sender, RoutedEventArgs e)
    {
        int index = ClientList.SelectedIndex;
        if (index < 0 || index >= _clients.Count) { MessageBox.Show("Select a character first."); return; }
        _estimator.Reset(_clients[index].DisplayName);
        EstimateStatus.Text = "Estimate reset. Next recognized damage event starts from full fitted HP.";
        PollAlerts();
    }

    private void ShowEstimate_Click(object sender, RoutedEventArgs e)
    {
        int index = ClientList.SelectedIndex;
        if (index < 0 || index >= _clients.Count) { MessageBox.Show("Select a character first."); return; }
        var character = _clients[index].DisplayName;
        EstimateStatus.Text = _estimator.Summary(character, ProfileFor(character));
    }

    private void TestShield_Click(object sender, RoutedEventArgs e) => Test(TankAlert.Shield);
    private void TestArmor_Click(object sender, RoutedEventArgs e) => Test(TankAlert.Armor);
    private void TestHull_Click(object sender, RoutedEventArgs e) => Test(TankAlert.Hull);
    private void ClearTest_Click(object sender, RoutedEventArgs e) => Test(TankAlert.None);
    private void Reset_Click(object sender, RoutedEventArgs e) { _settings.Positions.Clear(); Arrange_Click(sender, e); }

    private void ClientList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingList) return; // list rebuilt by the timer: don't clobber the ship-profile picker
        int index = ClientList.SelectedIndex;
        if (index < 0 || index >= _clients.Count) { _selectedHandle = null; return; }
        _selectedHandle = _clients[index].Handle;
        var character = _clients[index].DisplayName;
        if (_settings.CharacterShipProfiles.TryGetValue(character, out var id))
            ShipProfileBox.SelectedItem = (ShipProfileBox.ItemsSource as IEnumerable<ShipProfile>)?.FirstOrDefault(p => p.Id == id);
        else ShipProfileBox.SelectedIndex = 0;
    }

    private void ClientList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        int i = ClientList.SelectedIndex;
        if (i >= 0 && i < _clients.Count && _previews.TryGetValue(_clients[i].Handle, out var p)) p.ActivateClient();
    }
}
