using NagaPreview.Linux.Drawing;
using NagaPreview.Linux.Native;
using NagaPreview.Linux.Platform;
using NagaPreview.Linux.Ui;
using NagaPreview.Linux.Windows;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// The Linux counterpart of Windows' MainWindow: owns the settings, the previews, the timers and the settings
// window. Split into partial files by tab, like the Windows version (App.Hotkeys.cs, App.Intel.cs, ...).
internal sealed partial class App
{
    private readonly Settings _settings = SettingsStore.Load();
    private readonly LinuxSettings _linux = LinuxSettings.Load();
    private readonly Dictionary<nint, PreviewWindow> _previews = new();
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
    private List<ShipProfile> _profileChoices = new();
    private List<EveClient> _clients = new();
    private string _clientSignature = "\0";
    private nint? _selectedHandle;
    private bool _showPreviews = true, _closing;
    private nint _clientTimer, _alertTimer, _frameTimer, _refreshSoon;

    // settings window
    private nint _window, _status;
    private nint _clientList, _noClientsHint, _widthBox, _heightBox, _topmostBox, _labelsBox, _lockBox, _hotkeysBox, _combatAlertsBox;
    private nint _shipProfileBox, _hpBarsBox, _hpPercentBox, _estimateBox, _visualWarningsBox, _audioWarningsBox;
    private nint _shieldBox, _armorBox, _hullBox, _estimateStatus, _hotkeyStatus;

    public void Run()
    {
        ReloadProfiles();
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
        BuildWindow();
        ApplyLogFolders();
        Loop.WatchX(OnXEvent);
        X.XSelectInput(XConn.Display, XConn.Root, X.PropertyChangeMask);
        if (XConn.HasRandr) X.XRRSelectInput(XConn.Display, XConn.Root, 1 /* RRScreenChangeNotifyMask */);
        RefreshClients();
        PollAlerts();
        SetupHotkeys();
        InstallForegroundHook();
        _clientTimer = Loop.Every(Math.Clamp(_settings.RefreshMilliseconds, 500, 10000), RefreshClients);
        _alertTimer = Loop.Every(Math.Clamp(_settings.AlertPollMilliseconds, 250, 5000), PollAlerts);
        _frameTimer = Loop.Every(40, DrawPreviews);
        Gtk.gtk_main();
    }

    // Closing the settings window ends Naga Preview, as on Windows.
    private void Shutdown()
    {
        if (_closing) return;
        _closing = true;
        Loop.Cancel(_clientTimer); Loop.Cancel(_alertTimer); Loop.Cancel(_frameTimer);
        Hotkeys.UngrabAll();
        _killFeed.Dispose();   // stops downloading; kills only ever lived in memory
        _rackPicker?.Close();
        foreach (var preview in _previews.Values.ToArray()) preview.Close();
        foreach (var c in _clients) Capture.Forget((nuint)c.Handle);
        SettingsStore.Save(_settings);
        _linux.Save();
        XConn.Flush();
        Gtk.gtk_main_quit();
    }

    private void SetStatus(string text) => G.Text(_status, text);

    // ---------- clients and previews ----------

    private void RefreshSoon()
    {
        if (_refreshSoon != 0) return;
        _refreshSoon = Loop.Once(150, () => { _refreshSoon = 0; RefreshClients(); });
    }

    private void RefreshClients()
    {
        if (_closing) return;
        _clients = OrderClients(Wm.FindClients());
        var signature = string.Join("\n", _clients.Select(c => $"{c.Handle}|{c.Title}"));
        if (signature != _clientSignature)
        {
            _clientSignature = signature;
            RebuildClientList(); RebuildNeverMinimizePanel(); RefreshModuleCharacters(); RebuildOrderRows(); RefreshHotkeyHints();
        }

        var active = new HashSet<nint>(_clients.Select(c => c.Handle));
        foreach (var old in _previews.Keys.Where(h => !active.Contains(h)).ToArray())
        {
            _previews[old].Close();
            _previews.Remove(old);
            Capture.Forget((nuint)old);
        }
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
            preview.Activated += p => OnClientActivatedByUs((nuint)p.Client.Handle);
            preview.PositionChanged += p =>
            {
                if (!p.Client.IsLoggedIn) return;   // PIDs change every launch; only remember character positions
                _settings.Positions[p.Client.Key] = new WindowPlacement { Left = p.Left, Top = p.Top };
                SettingsStore.Save(_settings);
            };
            int slot = index;
            void PlaceDefault()
            {
                var work = Screens.WorkArea();
                preview.Left = work.X + 10 + slot * (_settings.PreviewWidth + _settings.Spacing);
                preview.Top = work.Y + 10;
            }
            if (_settings.Positions.TryGetValue(client.Key, out var saved)) { preview.Left = saved.Left; preview.Top = saved.Top; }
            else PlaceDefault();
            // Never leave a preview somewhere no monitor shows it.
            if (!preview.IsOnScreen())
            {
                PlaceDefault();
                _settings.Positions.Remove(client.Key);
                SettingsStore.Save(_settings);
                SetStatus($"{client.DisplayName}: saved preview position was off-screen; moved it back to the top-left of the main monitor.");
            }
            _previews[client.Handle] = preview;
            if (_showPreviews) preview.Show();
            UpdatePreviewAlerts(preview);
        }
        CheckIdleClients();
        UpdateActiveHighlights();
        var logs = ReadsGameLogs ? $" • watching {_combat.TrackedFileCount} game log(s)" : "";
        if (!_statusHeld) SetStatus($"{_clients.Count} EVE client(s) detected • {_previews.Count} preview(s){logs}");
        _statusHeld = false;
    }

    private bool _statusHeld;   // a message from an action stays up until the next refresh

    private void RebuildClientList()
    {
        var items = _clients.Select((c, i) => $"{i + 1}. {c.DisplayName}   (PID {c.ProcessId})").ToArray();
        int index = _selectedHandle is { } h ? _clients.FindIndex(c => c.Handle == h) : -1;
        if (index < 0) _selectedHandle = null;
        G.SetListItems(_clientList, items, index);
        G.Visible(_noClientsHint, _clients.Count == 0);
    }

    private int SelectedIndex => _selectedHandle is { } h ? _clients.FindIndex(c => c.Handle == h) : -1;

    private void DrawPreviews()
    {
        long now = Environment.TickCount64;
        int frameMs = 1000 / Math.Clamp(_linux.PreviewFps, 1, 60);
        foreach (var preview in _previews.Values)
            Guard("drawing the preview of " + preview.Client.DisplayName, () => preview.Tick(now, frameMs));
        XConn.Flush();
    }

    private void PollAlerts()
    {
        if (_closing) return;
        // v0.14.1: each step is guarded; an error is logged to crash.log and skipped.
        if (ReadsGameLogs) Guard("reading game logs", _combat.Poll);
        Guard("intel", PollIntel);
        try { _tank.Poll(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        foreach (var preview in _previews.Values.ToList())
            Guard("drawing alerts for " + preview.Client.DisplayName, () => UpdatePreviewAlerts(preview));
        if (CrashLog.Caught != _shownCaught) UpdateStabilityInfo();
        CheckLogFolder();
    }

    private void UpdatePreviewAlerts(PreviewWindow preview)
    {
        var name = preview.Client.DisplayName;
        bool combat = _settings.CombatAlertsEnabled;
        preview.RefreshMinimized();
        var tank = UpdateTankAlert(preview);
        // Edge glows from the outside in: intel, tank threshold, then damage, point/scram, web, neut/nos, ECM.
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
    }

    private static Rgb ColorFor(CombatEffect effect) => effect switch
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

    private void ShowAll() { _showPreviews = true; foreach (var p in _previews.Values) p.Show(); }
    private void HideAll() { _showPreviews = false; foreach (var p in _previews.Values) p.Hide(); }

    // Tiles previews in client order, left to right then row by row on the main screen.
    private void Arrange()
    {
        var work = Screens.WorkArea();
        double left = work.X + 10, x = left, y = work.Y + 10, rowHeight = 0;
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
        SetStatus(message); _statusHeld = true;
        if (_orderStatus != 0) G.Text(_orderStatus, message);
    }

    private void Apply()
    {
        if (!int.TryParse(G.EntryText(_widthBox), out int width) || width < 120 || width > 1200 ||
            !int.TryParse(G.EntryText(_heightBox), out int height) || height < 80 || height > 900)
        { G.Info(_window, "Width must be 120–1200 and height must be 80–900."); return; }
        if (!int.TryParse(G.EntryText(_shieldBox), out int shield) || shield is < 0 or > 100 ||
            !int.TryParse(G.EntryText(_armorBox), out int armor) || armor is < 0 or > 100 ||
            !int.TryParse(G.EntryText(_hullBox), out int hull) || hull is < 0 or > 100)
        { G.Info(_window, "Thresholds must be whole percentages from 0 to 100."); return; }
        _settings.ShieldThreshold = shield; _settings.ArmorThreshold = armor; _settings.HullThreshold = hull;
        _settings.VisualWarningsEnabled = G.IsChecked(_visualWarningsBox);
        _settings.LogTankEstimationEnabled = G.IsChecked(_estimateBox);
        _settings.ShowHpBars = G.IsChecked(_hpBarsBox);
        _settings.ShowHpPercentages = G.IsChecked(_hpPercentBox);
        _settings.HpDisplayLayout = "Strip";
        _settings.AudioWarningsEnabled = G.IsChecked(_audioWarningsBox);
        _settings.PreviewWidth = width; _settings.PreviewHeight = height;
        _settings.AlwaysOnTop = G.IsChecked(_topmostBox);
        _settings.ShowLabels = G.IsChecked(_labelsBox);
        _settings.LockPositions = G.IsChecked(_lockBox);
        _settings.HotkeysEnabled = G.IsChecked(_hotkeysBox);
        _settings.CombatAlertsEnabled = G.IsChecked(_combatAlertsBox);
        foreach (var p in _previews.Values) p.ApplySettings();
        SetupHotkeys(); SettingsStore.Save(_settings);
        RefreshSoundRows();   // "Audio warnings" is also on the Sounds tab
        PollAlerts();
        SetStatus("Settings saved."); _statusHeld = true;
    }

    private void ReloadProfiles()
    {
        _profilesById = _settings.ShipProfiles.Where(p => !string.IsNullOrEmpty(p.Id)).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        _profileChoices = new[] { new ShipProfile { Id = "", Name = "Default thresholds" } }.Concat(_settings.ShipProfiles).ToList();
        if (_shipProfileBox != 0) G.SetComboItems(_shipProfileBox, _profileChoices.Select(p => p.Name), 0);
    }

    private void OpenProfiles()
    {
        ShipProfilesWindow.Open(_window, _settings, () =>
        {
            ReloadProfiles();
            SettingsStore.Save(_settings);
            PollAlerts();
        });
    }

    private void AssignProfile()
    {
        int index = SelectedIndex;
        if (index < 0 || index >= _clients.Count) { G.Info(_window, "Select an EVE client first."); return; }
        var character = _clients[index].DisplayName;
        int choice = G.ComboIndex(_shipProfileBox);
        var profile = choice >= 0 && choice < _profileChoices.Count ? _profileChoices[choice] : null;
        if (profile == null || string.IsNullOrEmpty(profile.Id)) _settings.CharacterShipProfiles.Remove(character);
        else _settings.CharacterShipProfiles[character] = profile.Id;
        SettingsStore.Save(_settings);
        PollAlerts();
        SetStatus(profile == null || string.IsNullOrEmpty(profile.Id) ? $"{character}: using default thresholds." : $"{character}: assigned {profile.Name}.");
        _statusHeld = true;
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

    private EveClient? SelectedClient(bool fallback = false)
    {
        int i = SelectedIndex;
        if (i >= 0 && i < _clients.Count) return _clients[i];
        return fallback ? _clients.FirstOrDefault(c => c.IsLoggedIn) ?? _clients.FirstOrDefault() : null;
    }

    private void Test(TankAlert alert)
    {
        if (SelectedClient() is not { } client) { G.Info(_window, "Select a detected EVE client first."); return; }
        if (alert == TankAlert.None) _testAlerts.Remove(client.Handle);
        else _testAlerts[client.Handle] = alert;
        if (_previews.TryGetValue(client.Handle, out var preview)) UpdatePreviewAlerts(preview);
    }

    // Lights every combat layer on the selected client, as if each log line had just arrived.
    private void TestRings()
    {
        if (SelectedClient() is not { } client) { G.Info(_window, "Select a detected EVE client first."); return; }
        if (!_settings.CombatAlertsEnabled || !_settings.VisualWarningsEnabled)
        { G.Info(_window, "Turn on \"Flash on combat-log alerts\" and \"Visual flashing\", then Apply and save settings."); return; }
        foreach (var effect in new[] { CombatEffect.Damage, CombatEffect.Point, CombatEffect.Web, CombatEffect.Cap })
            _combat.Simulate(client.DisplayName, effect);
        if (_previews.TryGetValue(client.Handle, out var preview)) UpdatePreviewAlerts(preview);
    }

    private void ResetEstimate()
    {
        if (SelectedClient() is not { } client) { G.Info(_window, "Select a character first."); return; }
        _estimator.Reset(client.DisplayName);
        G.Text(_estimateStatus, "Estimate reset. Next recognized damage event starts from full fitted HP.");
        PollAlerts();
    }

    private void ShowEstimate()
    {
        if (SelectedClient() is not { } client) { G.Info(_window, "Select a character first."); return; }
        G.Text(_estimateStatus, _estimator.Summary(client.DisplayName, ProfileFor(client.DisplayName)));
    }

    private void ClientSelected(int index)
    {
        if (index < 0 || index >= _clients.Count) { _selectedHandle = null; return; }
        _selectedHandle = _clients[index].Handle;
        var character = _clients[index].DisplayName;
        int choice = _settings.CharacterShipProfiles.TryGetValue(character, out var id) ? _profileChoices.FindIndex(p => p.Id == id) : 0;
        G.SetCombo(_shipProfileBox, Math.Max(0, choice));
    }

    private void ClientActivatedInList(int index)
    {
        if (index >= 0 && index < _clients.Count && _previews.TryGetValue(_clients[index].Handle, out var p)) p.ActivateClient();
    }

    // ---------- X events ----------

    private void OnXEvent(X.XEvent e)
    {
        var w = e.window;
        if (_rackPicker != null && w == _rackPicker.XWindow) { _rackPicker.HandleEvent(e); return; }
        foreach (var preview in _previews.Values)
            if (preview.XWindow == w) { preview.HandleEvent(e); return; }

        if (w == XConn.Root)
        {
            if (e.type == X.PropertyNotify)
            {
                if (e.atom == XConn.Atom("_NET_ACTIVE_WINDOW")) OnActiveWindowChanged();
                else if (e.atom == XConn.Atom("_NET_CLIENT_LIST")) RefreshSoon();
                else if (e.atom == XConn.Atom("_NET_WORKAREA")) Screens.Invalidate();
            }
            else if (e.type == X.KeyPress && Hotkeys.Match(e.keycode, e.state) is { } binding) RunHotkey(binding);
            else if (XConn.HasRandr && e.type == XConn.RandrEventBase) Screens.Invalidate();
            return;
        }

        // An EVE window: resized, minimized / restored, closed, renamed (character logged in).
        if (!_previews.TryGetValue((nint)w, out var eve)) return;
        switch (e.type)
        {
            case X.ConfigureNotify: Capture.OnConfigure(w, e.cfg_width, e.cfg_height); break;
            case X.MapNotify: Capture.OnMap(w); eve.RefreshMinimized(); eve.Invalidate(); break;
            case X.UnmapNotify: eve.RefreshMinimized(); break;
            case X.DestroyNotify: Capture.Forget(w); Wm.ForgetWindow(w); RefreshSoon(); break;
            case X.PropertyNotify:
                if (e.atom == XConn.Atom("_NET_WM_NAME") || e.atom == X.XA_WM_NAME) RefreshSoon();
                else if (e.atom == XConn.Atom("_NET_WM_STATE") || e.atom == XConn.Atom("WM_STATE")) eve.RefreshMinimized();
                break;
        }
    }

    // ---------- shared helpers ----------

    // Runs one step; an error is logged to crash.log and skipped (v0.14.1 stability).
    private void Guard(string where, Action step)
    {
        try { step(); }
        catch (Exception ex) when (!CrashLog.IsFatal(ex)) { CrashLog.Write(where, ex); }
    }

    private static string JumpText(int jumps) => jumps == 0 ? "same system" : jumps == 1 ? "1 jump" : $"{jumps} jumps";
}
