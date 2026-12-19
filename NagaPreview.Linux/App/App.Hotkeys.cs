using NagaPreview.Linux.Drawing;
using NagaPreview.Linux.Native;
using NagaPreview.Linux.Platform;
using NagaPreview.Linux.Ui;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// User-bound switch hotkeys (Hotkeys tab), the active-client glow, and minimizing inactive clients.
internal sealed partial class App
{
    private readonly Dictionary<HotkeyBinding, nint> _hotkeyRowStatus = new();
    private readonly Dictionary<HotkeyBinding, nint> _hotkeyRowHint = new();
    private nint _hotkeyRows, _hotkeyTabStatus, _activeGlowBox, _activePulseBox, _activeColorBox, _activeColorSwatch, _activeColorHex;
    private bool _capturingHotkey;
    private nuint _lastActiveEve;
    private string _hotkeySummary = "";

    private static readonly string[] ActionNames = { "Switch to character", "Switch to list position", "Next client", "Previous client" };

    // ---------------- registration ----------------
    private void SetupHotkeys()
    {
        Hotkeys.UngrabAll();
        foreach (var label in _hotkeyRowStatus.Values) G.Text(label, "");
        if (!_settings.HotkeysEnabled)
        {
            _hotkeySummary = "Switch hotkeys are turned off.";
            G.Text(_hotkeyStatus, _hotkeySummary);
            G.Text(_hotkeyTabStatus, "Switch hotkeys are turned off. Turn on \"Enable switch hotkeys\" on the Clients & alerts tab and click Apply and save settings.");
            return;
        }
        if (_capturingHotkey) return;   // re-registered when the key box loses focus
        var failed = new List<string>();
        int ok = 0, set = 0;
        foreach (var b in _settings.Hotkeys!)
        {
            if (b.Key == 0) { SetRowStatus(b, "no key", false); continue; }
            set++;
            var text = Keys.Describe(b.Modifiers, b.Key);
            switch (Hotkeys.Grab(b))
            {
                case Hotkeys.Result.Ok: ok++; SetRowStatus(b, b.Modifiers == 0 ? "✓ (no modifier)" : "✓", true); break;
                case Hotkeys.Result.Duplicate: SetRowStatus(b, "duplicate", false); failed.Add(text + " (duplicate)"); break;
                case Hotkeys.Result.Unsupported: SetRowStatus(b, "not on this keyboard", false); failed.Add(text + " (no such key here)"); break;
                default: SetRowStatus(b, "in use", false); failed.Add(text); break;
            }
        }
        _hotkeySummary = $"Registered {ok}/{set} switch hotkeys." + (failed.Count > 0
            ? $" Not available: {string.Join(", ", failed)}. Another app (or a second copy of Naga Preview) is using them."
            : "") + (IsWayland ? " On Wayland they work while an EVE (or other X11) window has focus." : "");
        G.Text(_hotkeyStatus, _hotkeySummary);
        G.Text(_hotkeyTabStatus, _hotkeySummary);
    }

    private static bool IsWayland => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));

    private void RunHotkey(HotkeyBinding b)
    {
        EveClient? target = null;
        switch (b.Action)
        {
            case HotkeyAction.Character:
                target = _clients.FirstOrDefault(c => c.DisplayName.Equals(b.Target.Trim(), StringComparison.OrdinalIgnoreCase));
                break;
            case HotkeyAction.Slot:
                if (int.TryParse(b.Target, out var n) && n >= 1 && n <= _clients.Count) target = _clients[n - 1];
                break;
            default:
                if (_clients.Count == 0) break;
                var foreground = (nint)Wm.ActiveWindow();
                int current = _clients.FindIndex(c => c.Handle == foreground);
                if (current < 0) current = _clients.FindIndex(c => c.Handle == (nint)_lastActiveEve);
                int step = b.Action == HotkeyAction.Next ? 1 : -1;
                int index = current < 0 ? (step > 0 ? 0 : _clients.Count - 1) : (current + step + _clients.Count) % _clients.Count;
                target = _clients[index];
                break;
        }
        if (target != null) Wm.Activate((nuint)target.Handle);
    }

    // ---------------- Hotkeys tab ----------------
    private nint BuildHotkeysTab()
    {
        var page = G.VBox(3);
        G.Add(page, G.Heading("Client switch hotkeys", 0));
        G.Add(page, Hint("Pick what each hotkey does, then click its key box and press the key or combination you want (Backspace clears it). List positions follow the Client Order tab; the grey line under each hotkey shows who it switches to right now. " +
                         "Hotkeys work everywhere on an X11 desktop; on a Wayland desktop they work while EVE (or another X11 window) has focus. Razer Naga side buttons work if they are mapped to keys. " +
                         "A key bound without Ctrl, Alt or Shift is taken over system-wide while Naga Preview runs, so it stops typing that character in chat."));
        _hotkeyRows = G.VBox(2);
        G.Add(page, G.Margin(_hotkeyRows, 0, 8, 0, 2));
        var buttons = G.Wrap();
        G.Flow(buttons, G.Button("Add character hotkey", AddCharacterHotkey));
        G.Flow(buttons, G.Button("Add position hotkey", AddSlotHotkey));
        G.Flow(buttons, G.Button("Add next / previous", AddCycleHotkeys));
        G.Flow(buttons, G.Button("Restore defaults", DefaultHotkeys));
        G.Add(page, buttons);
        G.Add(page, _hotkeyTabStatus = Status());
        AfterShow += RebuildHotkeyRows;
        return page;
    }

    private void RebuildHotkeyRows()
    {
        if (_hotkeyRows == 0) return;
        G.Clear(_hotkeyRows);
        _hotkeyRowStatus.Clear();
        _hotkeyRowHint.Clear();
        foreach (var b in _settings.Hotkeys!) G.Add(_hotkeyRows, BuildHotkeyRow(b));
        if (_settings.Hotkeys!.Count == 0) G.Text(_hotkeyTabStatus, "No hotkeys yet. Add one below.");
        Gtk.gtk_widget_show_all(_hotkeyRows);
        RefreshHotkeyHints();
        if (!_capturingHotkey && _settings.HotkeysEnabled) SetupHotkeys();
    }

    private void RefreshHotkeyHints()
    {
        foreach (var (b, hint) in _hotkeyRowHint)
        {
            G.Text(hint, b.Action switch
            {
                HotkeyAction.Slot when int.TryParse(b.Target, out var n) && n >= 1 =>
                    n <= _clients.Count ? $"→ {_clients[n - 1].DisplayName}" : $"→ nobody right now ({_clients.Count} client(s) open)",
                HotkeyAction.Character when b.Target.Length > 0 =>
                    _clients.Any(c => c.IsLoggedIn && c.DisplayName.Equals(b.Target, StringComparison.OrdinalIgnoreCase)) ? "→ logged in" : "→ not logged in",
                HotkeyAction.Next or HotkeyAction.Previous => "→ follows the Client Order tab",
                _ => ""
            });
        }
    }

    private int MaxSlot => Math.Max(9, Math.Max(_clients.Count, _settings.ClientOrder.Count));

    private nint BuildHotkeyRow(HotkeyBinding b)
    {
        var box = G.VBox(0);
        var row = G.HBox(4);
        G.Add(box, row);
        var hint = G.Margin(G.Label("", "hint small", wrap: false), 6, 0, 3, 2);
        G.Add(box, hint);
        _hotkeyRowHint[b] = hint;

        bool loading = true;
        string[] Targets() => b.Action == HotkeyAction.Slot ? Enumerable.Range(1, MaxSlot).Select(i => i.ToString()).ToArray() : KnownCharacters();
        var (target, targetEntry) = G.EditableCombo(Targets(), b.Action is HotkeyAction.Character or HotkeyAction.Slot ? b.Target : "", text =>
        {
            if (loading || b.Action is not (HotkeyAction.Character or HotkeyAction.Slot)) return;
            b.Target = text.Trim();
            RefreshHotkeyHints();
        });
        void RefreshTarget()
        {
            loading = true;
            bool enabled = b.Action is HotkeyAction.Character or HotkeyAction.Slot;
            G.Enabled(target, enabled);
            G.SetComboItems(target, Targets(), -1);
            G.SetEntry(targetEntry, enabled ? b.Target : "");
            loading = false;
        }
        var action = G.Combo(ActionNames, (int)b.Action, index =>
        {
            if (index < 0) return;
            b.Action = (HotkeyAction)index;
            if (b.Action == HotkeyAction.Slot && !int.TryParse(b.Target, out _)) b.Target = "1";
            RefreshTarget();
            SettingsStore.Save(_settings);
            RefreshHotkeyHints(); RebuildOrderRows();
        });
        G.OnEvent(targetEntry, "focus-out-event", _ => { SettingsStore.Save(_settings); RebuildOrderRows(); return false; });
        G.Enabled(target, b.Action is HotkeyAction.Character or HotkeyAction.Slot);
        loading = false;

        var keyBox = KeyCaptureBox(() => b, () => b, () => _hotkeyTabStatus, removeWhenCleared: false, changed: RebuildOrderRows);
        var status = G.Width(G.Label("", "small", wrap: false), 110);
        var remove = G.Button("Remove", () =>
        {
            _settings.Hotkeys!.Remove(b);
            SettingsStore.Save(_settings);
            Loop.Post(() => { RebuildHotkeyRows(); RebuildOrderRows(); });
        }, small: true);
        G.Add(row, G.Width(action, 170));
        G.Add(row, G.Width(target, 190));
        G.Add(row, keyBox, expand: true);
        G.Add(row, status);
        G.Add(row, remove);
        _hotkeyRowStatus[b] = status;
        return box;
    }

    private void SetRowStatus(HotkeyBinding b, string text, bool ok)
    {
        if (!_hotkeyRowStatus.TryGetValue(b, out var label)) return;
        G.Text(label, text);
        G.Uncss(label, ok ? "bad" : "ok");
        G.Css(label, ok ? "ok" : "bad");
    }

    private static string KeyBoxText(HotkeyBinding? b) => b == null || b.Key == 0 ? "Click to set a key" : Keys.Describe(b.Modifiers, b.Key);

    // Click-to-record key box. While it has focus every hotkey is released so the keys reach the box.
    private unsafe nint KeyCaptureBox(Func<HotkeyBinding?> current, Func<HotkeyBinding> getOrCreate, Func<nint> status,
                                      bool removeWhenCleared, Action? changed = null)
    {
        var box = G.Entry(KeyBoxText(current()), 14);
        Gtk.gtk_editable_set_editable(box, 0);
        G.Css(box, "capture");
        G.Tip(box, "Click, then press the key or combination. Backspace clears, Esc cancels.");
        G.OnEvent(box, "button-press-event", _ => { Gtk.gtk_widget_grab_focus(box); return true; });
        G.OnEvent(box, "focus-in-event", _ =>
        {
            _capturingHotkey = true; Hotkeys.UngrabAll();
            G.SetEntry(box, "Press keys…");
            G.Text(status(), "Recording: press the key or combination. Backspace clears, Esc or clicking elsewhere cancels.");
            return false;
        });
        G.OnEvent(box, "focus-out-event", _ =>
        {
            _capturingHotkey = false;
            G.SetEntry(box, KeyBoxText(current()));
            SetupHotkeys();
            if (status() != _hotkeyTabStatus) G.Text(status(), _hotkeySummary);
            return false;
        });
        G.OnEvent(box, "key-press-event", ev =>
        {
            var key = (Gtk.GdkEventKey*)ev;
            if (Keys.IsModifierKeysym(key->keyval)) return true;   // wait for the real key
            uint mods = Keys.ModifiersFromState(key->state);
            uint baseKey = key->keyval;
            var keymap = Gtk.gdk_keymap_get_for_display(Gtk.gdk_display_get_default());
            if (Gtk.gdk_keymap_translate_keyboard_state(keymap, key->hardware_keycode, 0, key->group, out var unshifted, out _, out _, out _) != 0)
                baseKey = unshifted;
            void Finish() { Gtk.gtk_window_set_focus(Gtk.gtk_widget_get_toplevel(box), 0); }
            if (mods == 0 && baseKey == 0xFF1B) { Finish(); return true; }
            if (mods == 0 && baseKey is 0xFF08 or 0xFFFF)
            {
                if (current() is { } existing)
                {
                    if (removeWhenCleared) _settings.Hotkeys!.Remove(existing);
                    else { existing.Key = 0; existing.Modifiers = 0; }
                }
            }
            else
            {
                uint vk = Keys.VirtualKeyFor(Gtk.gdk_keyval_to_lower(baseKey));
                if (vk == 0) { G.Text(status(), "That key can't be used as a switch hotkey. Pick another key."); return true; }
                var b = getOrCreate();
                b.Modifiers = mods;
                b.Key = vk;
            }
            SettingsStore.Save(_settings);
            Finish();   // ends recording and re-registers everything
            if (changed != null) Loop.Post(changed);
            return true;
        });
        return box;
    }

    private string[] KnownCharacters()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in _clients) if (c.IsLoggedIn) names.Add(c.DisplayName);
        foreach (var name in _settings.ClientOrder) names.Add(name);
        foreach (var key in _settings.Positions.Keys) if (key.StartsWith("char:", StringComparison.Ordinal)) names.Add(key[5..]);
        foreach (var name in _settings.CharacterShipProfiles.Keys) names.Add(name);
        foreach (var h in _settings.Hotkeys!) if (h.Action == HotkeyAction.Character && h.Target.Length > 0) names.Add(h.Target);
        return names.ToArray();
    }

    private void AddCharacterHotkey()
    {
        var selected = SelectedClient();
        var name = selected is { IsLoggedIn: true } ? selected.DisplayName : _clients.FirstOrDefault(c => c.IsLoggedIn)?.DisplayName ?? "";
        _settings.Hotkeys!.Add(new HotkeyBinding { Action = HotkeyAction.Character, Target = name });
        SettingsStore.Save(_settings);
        RebuildHotkeyRows();
        RebuildOrderRows();
    }

    private void AddSlotHotkey()
    {
        int next = _settings.Hotkeys!.Where(h => h.Action == HotkeyAction.Slot && int.TryParse(h.Target, out _))
            .Select(h => int.Parse(h.Target)).DefaultIfEmpty(0).Max() + 1;
        _settings.Hotkeys!.Add(new HotkeyBinding { Action = HotkeyAction.Slot, Target = next.ToString() });
        SettingsStore.Save(_settings);
        RebuildHotkeyRows();
        RebuildOrderRows();
        G.Text(_hotkeyTabStatus, $"Added a hotkey for list position {next}. Click its key box to set the key.");
    }

    private void AddCycleHotkeys()
    {
        _settings.Hotkeys!.Add(new HotkeyBinding { Action = HotkeyAction.Next });
        _settings.Hotkeys!.Add(new HotkeyBinding { Action = HotkeyAction.Previous });
        SettingsStore.Save(_settings);
        RebuildHotkeyRows();
    }

    private void DefaultHotkeys()
    {
        if (!G.Confirm(_window, "Replace all hotkeys with the defaults (Ctrl+Alt+1–9 switch to list positions 1–9)?")) return;
        _settings.Hotkeys = HotkeyBinding.Defaults();
        SettingsStore.Save(_settings);
        RebuildHotkeyRows();
        RebuildOrderRows();
    }

    // ---------------- the client you're in ----------------
    private void InstallForegroundHook()
    {
        var foreground = (nint)Wm.RefreshActive();
        if (_clients.Any(c => c.Handle == foreground)) _lastActiveEve = (nuint)foreground;
        UpdateActiveHighlights();
    }

    // _NET_ACTIVE_WINDOW changed: only reacts when an EVE client became the active window.
    private void OnActiveWindowChanged()
    {
        var w = Wm.RefreshActive();
        if (w == 0 || !_clients.Any(c => c.Handle == (nint)w)) return;
        _lastActiveEve = w;
        ClearIntelFor((nint)w);
        UpdateActiveHighlights();
        if (_settings.AutoMinimizeInactive) MinimizeOthers((nint)w);
    }

    private void OnClientActivatedByUs(nuint window) { }   // the active-window event that follows does the work

    private void UpdateActiveHighlights()
    {
        var color = ActiveColor();
        foreach (var preview in _previews.Values)
            preview.SetActiveHighlight(_settings.HighlightActiveClient && preview.Client.Handle == (nint)_lastActiveEve, _settings.PulseActiveClient, color);
    }

    // ---------- active-client colour ----------
    // Presets avoid the warning colours (red, yellow, purple, orange, cyan, blue) so the glow is never mistaken for one.
    private static readonly (string Name, string Hex)[] ActiveColorPresets =
    {
        ("Green", "#43E08A"), ("Lime", "#A3E635"), ("Mint", "#6EE7B7"), ("Teal", "#14B8A6"),
        ("Indigo", "#818CF8"), ("Pink", "#F472B6"), ("Gold", "#FBBF24"), ("White", "#F1F5F9")
    };
    private List<(string Name, string Hex)> _activeColorItems = new();

    private Rgb ActiveColor() => Rgb.Parse(_settings.ActiveClientColor, AlertStyle.Active);

    private static string? NormalizeHex(string text)
    {
        var t = text.Trim().TrimStart('#');
        return t.Length == 6 && t.All(Uri.IsHexDigit) ? "#" + t.ToUpperInvariant() : null;
    }

    private nint BuildActiveColor()
    {
        if (NormalizeHex(_settings.ActiveClientColor) is not { } hex) hex = "#43E08A";
        _settings.ActiveClientColor = hex;
        var row = G.HBox(4);
        G.Tip(row, "Pick a preset or type any colour as #RRGGBB. Red, yellow, purple, orange, cyan and blue are used by warnings.");
        G.Add(row, G.Label("Glow colour", wrap: false));
        _activeColorBox = G.Combo(Array.Empty<string>(), -1, index =>
        {
            if (index >= 0 && index < _activeColorItems.Count) SetActiveColor(_activeColorItems[index].Hex);
        });
        G.Add(row, G.Width(_activeColorBox, 110));
        G.Add(row, _activeColorSwatch = G.Swatch(hex));
        G.Add(row, _activeColorHex = G.Entry(hex, 8, ApplyActiveColorHex));
        ShowActiveColor();
        return row;
    }

    private void ShowActiveColor()
    {
        _activeColorItems = ActiveColorPresets.ToList();
        int index = _activeColorItems.FindIndex(i => string.Equals(i.Hex, _settings.ActiveClientColor, StringComparison.OrdinalIgnoreCase));
        if (index < 0) { _activeColorItems.Add(("Custom", _settings.ActiveClientColor)); index = _activeColorItems.Count - 1; }
        G.SetComboItems(_activeColorBox, _activeColorItems.Select(i => i.Name), index);
        G.SetEntry(_activeColorHex, _settings.ActiveClientColor);
        G.SetSwatch(_activeColorSwatch, _settings.ActiveClientColor);
        G.Enabled(_activeColorBox, _settings.HighlightActiveClient);
        G.Enabled(_activeColorHex, _settings.HighlightActiveClient);
    }

    private void ApplyActiveColorHex(string text)
    {
        if (NormalizeHex(text) is { } hex) SetActiveColor(hex);
        else G.SetEntry(_activeColorHex, _settings.ActiveClientColor);   // not a colour: put the current one back
    }

    private void SetActiveColor(string hex)
    {
        if (string.Equals(hex, _settings.ActiveClientColor, StringComparison.OrdinalIgnoreCase)) { G.SetEntry(_activeColorHex, hex); return; }
        _settings.ActiveClientColor = hex;
        SettingsStore.Save(_settings);
        Loop.Post(ShowActiveColor);   // not from inside the combo's own signal
        UpdateActiveHighlights();
    }

    private void ActiveGlowChanged()
    {
        _settings.HighlightActiveClient = G.IsChecked(_activeGlowBox);
        _settings.PulseActiveClient = G.IsChecked(_activePulseBox);
        G.Enabled(_activePulseBox, _settings.HighlightActiveClient);
        G.Enabled(_activeColorBox, _settings.HighlightActiveClient);
        G.Enabled(_activeColorHex, _settings.HighlightActiveClient);
        SettingsStore.Save(_settings);
        UpdateActiveHighlights();
    }

    // ---------------- minimize inactive clients ----------------
    private int MinimizeOthers(nint keep)
    {
        int count = 0;
        foreach (var c in _clients)
        {
            if (c.Handle == keep || Wm.IsMinimized((nuint)c.Handle)) continue;
            if (_settings.NeverMinimize.Contains(c.DisplayName, StringComparer.OrdinalIgnoreCase)) continue;
            Wm.Minimize((nuint)c.Handle);
            count++;
        }
        return count;
    }
}
