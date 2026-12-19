using NagaPreview.Linux.Drawing;
using NagaPreview.Linux.Native;
using NagaPreview.Linux.Platform;
using NagaPreview.Linux.Ui;
using NagaPreview.Linux.Windows;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// Active Alerts tab. Each character gets a list of modules whose icons sit down the right-hand side of its preview:
// lit while the game log shows the module working, flashing red when it fails or (optionally) goes quiet.
internal sealed partial class App
{
    private ModuleCatalog? _catalog;
    private ModuleTracker? _moduleTracker;
    private readonly List<ModuleIcon> _iconBuffer = new();
    private string _moduleCharacter = "";
    private string _moduleRowsFor = "\0";
    private List<string> _moduleCharacterNames = new();
    private List<ModuleEntry> _moduleResults = new();
    private nint _moduleIconsBox, _moduleHideIdleBox, _moduleIconSizeText, _moduleIconSample, _moduleCharacterBox, _moduleNoCharacters;
    private nint _moduleSearchBox, _moduleResultsList, _moduleResultsInfo, _moduleListTitle, _moduleRows, _moduleStatus;

    private static readonly (string Name, string Hex)[] IconPalette =
    {
        ("Turret orange", "#FF9E3D"), ("Missile orange", "#FF7043"), ("Neut orange", "#FF8A00"), ("Yellow", "#FFE14D"),
        ("Green", "#66BB6A"), ("Teal", "#1DE9B6"), ("Blue", "#42A5F5"), ("Cyan", "#26C6DA"), ("Purple", "#B57BFF"),
        ("Pink", "#FF5CA8"), ("White", "#ECEFF1"), ("Grey", "#B0BEC5")
    };

    private bool ModuleIconsWanted => _settings.ModuleIconsEnabled && _settings.CharacterModules.Values.Any(l => l.Count > 0);

    private nint BuildModulesTab()
    {
        try
        {
            _catalog = ModuleCatalog.LoadEmbedded();
            _moduleTracker = new ModuleTracker(_catalog);
        }
        catch (Exception ex) { CrashLog.Write("loading module data", ex); }

        var page = G.VBox(3);
        G.Add(page, _moduleIconsBox = G.Css(G.Check("Show module icons on previews", _settings.ModuleIconsEnabled, on => { _settings.ModuleIconsEnabled = on; SaveModules(); }), "heading"));
        G.Add(page, Hint("Choose modules for each character. Their icons run down the right-hand side of that character's preview: bright while the game log shows the module working, dim when it's idle, and flashing red when it fails or (if you tick Warn if not active) goes quiet."));
        G.Add(page, G.Margin(Warn("What EVE writes to the game log: turrets, missiles (by the missile, so pick the launcher and its missiles light it), smartbombs, drones and fighters, remote armor/shield/hull reps, cap transfers, neuts, nos and warp scramblers/disruptors. Local armor repairers, shield boosters, hardeners, prop mods, webs and similar never appear in the log while they run, so their icons can't show running or not running. They stay outlined and flash red only when the log reports a problem: out of cap, out of charges, blocked or out of range."), 3, 6, 3, 3));

        G.Add(page, G.Heading("Icon size", 12));
        var size = G.HBox(10);
        G.Add(size, G.Slider(14, 48, 2, _settings.ModuleIconSize, 220, v =>
        {
            _settings.ModuleIconSize = (int)v;
            UpdateIconSizeSample();
            SaveModules();
        }));
        G.Add(size, _moduleIconSizeText = G.Label("", "heading", wrap: false));
        G.Add(size, _moduleIconSample = G.Canvas(160, 50, (cr, w, h) =>
        {
            int s = _settings.ModuleIconSize;
            double y = (h - s) / 2.0;
            AlertOverlay.DrawIcon(cr, new ModuleIcon("HAM", Rgb.Parse("#FF7043", AlertStyle.Cap), ModuleState.Active), 2, y, s);
            AlertOverlay.DrawIcon(cr, new ModuleIcon("RAR", Rgb.Parse("#66BB6A", AlertStyle.Active), ModuleState.Idle), 2 + s + 3, y, s);
            AlertOverlay.DrawIcon(cr, new ModuleIcon("DRN", Rgb.Parse("#26C6DA", AlertStyle.Ecm), ModuleState.Warning), 2 + 2 * (s + 3), y, s);
        }));
        G.Add(page, size);
        G.Add(page, _moduleHideIdleBox = G.Check("Only show icons while they are lit or warning (hide idle ones)", _settings.ModuleIconsHideIdle, on => { _settings.ModuleIconsHideIdle = on; SaveModules(); }));

        G.Add(page, G.Heading("Character", 12));
        var character = G.Wrap();
        G.Flow(character, G.Width(_moduleCharacterBox = G.Combo(Array.Empty<string>(), -1, ModuleCharacterChanged), 280));
        G.Flow(character, G.Button("Copy to other characters", CopyModules, "Give every other logged-in character the same icons"));
        G.Add(page, character);
        G.Add(page, _moduleNoCharacters = Hint("No characters yet. Log an EVE client in and it appears here."));

        G.Add(page, G.Margin(BuildRackCard(), 3, 10, 3, 4));

        G.Add(page, G.Heading("Add modules", 12));
        _moduleSearchBox = G.Entry("", 40, changed: _ => RunModuleSearch());
        Gtk.gtk_entry_set_placeholder_text(_moduleSearchBox, "Search, e.g. heavy assault, hobgoblin, dark blood armor, scoped remote");
        G.Add(page, G.Margin(_moduleSearchBox, 3, 0, 3, 0));
        _moduleResultsList = G.List(null, index => { if (index >= 0 && index < _moduleResults.Count) AddModules(new[] { _moduleResults[index] }); }, multiple: true);
        var scroll = Gtk.gtk_scrolled_window_new(0, 0);
        Gtk.gtk_scrolled_window_set_policy(scroll, Gtk.PolicyNever, Gtk.PolicyAutomatic);
        Gtk.gtk_widget_set_size_request(scroll, -1, 190);
        G.Put(scroll, _moduleResultsList);
        G.Add(page, G.Margin(scroll, 3, 3, 3, 3));
        G.Add(page, _moduleResultsInfo = Hint(""));
        var add = G.Wrap();
        G.Flow(add, G.Button("Add selected", AddSelectedModules));
        G.Add(page, add);

        G.Add(page, _moduleListTitle = G.Heading("Tracked modules", 12));
        G.Add(page, _moduleRows = G.VBox(3));
        var tests = G.Wrap();
        G.Flow(tests, G.Button("Test: light icons", () => SimulateModules(failed: false)));
        G.Flow(tests, G.Button("Test: red warning", () => SimulateModules(failed: true)));
        G.Flow(tests, G.Button("Clear icon states", ClearModuleStates));
        G.Add(page, G.Margin(tests, 0, 6, 0, 0));
        G.Add(page, _moduleStatus = Status());
        AfterShow += () => { UpdateIconSizeSample(); RunModuleSearch(); RefreshModuleCharacters(); InitRack(); };
        return page;
    }

    // ---------- preview icons (alert timer, every 0.5 s) ----------

    private void UpdateModuleIcons(PreviewWindow preview)
    {
        _iconBuffer.Clear();
        var name = preview.Client.DisplayName;
        if (_moduleTracker != null && _settings.ModuleIconsEnabled && preview.Client.IsLoggedIn &&
            _settings.CharacterModules.TryGetValue(name, out var modules))
        {
            var now = DateTime.UtcNow;
            foreach (var module in modules)
            {
                var state = _moduleTracker.GetState(name, module, now);
                if (_settings.ModuleIconsHideIdle && state is (ModuleState.Idle or ModuleState.Unknown)) continue;
                _iconBuffer.Add(new ModuleIcon(IconText(module), IconColor(module.Color), state));
            }
        }
        preview.SetModuleIcons(_iconBuffer, _settings.ModuleIconSize);
    }

    private void RefreshModulePreviews()
    {
        foreach (var preview in _previews.Values) UpdateModuleIcons(preview);
    }

    private string IconText(TrackedModule module)
    {
        var label = module.Label.Trim();
        if (label.Length > 0) return label.Length > 4 ? label[..4] : label;
        var fallback = _catalog?.Find(module.Key)?.Label ?? module.Name;
        return fallback.Length > 3 ? fallback[..3] : fallback;
    }

    private static Rgb IconColor(string hex) => Rgb.Parse(hex, new Rgb(0xFF, 0x9E, 0x3D));

    // ---------- character picker ----------

    private List<TrackedModule>? ModulesFor(string character, bool create)
    {
        if (character.Length == 0) return null;
        if (_settings.CharacterModules.TryGetValue(character, out var list)) return list;
        if (!create) return null;
        return _settings.CharacterModules[character] = new List<TrackedModule>();
    }

    private void RefreshModuleCharacters()
    {
        if (_moduleCharacterBox == 0) return;
        var online = _clients.Where(c => c.IsLoggedIn).Select(c => c.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var offline = _settings.CharacterModules.Where(p => p.Value.Count > 0).Select(p => p.Key)
            .Concat(_settings.RackViews.Where(p => p.Value.Enabled).Select(p => p.Key))
            .Where(n => !online.Contains(n, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        var names = online.Concat(offline).ToList();
        if (!names.Contains(_moduleCharacter, StringComparer.OrdinalIgnoreCase))
        {
            var selected = SelectedClient();
            _moduleCharacter = selected is { IsLoggedIn: true } ? selected.DisplayName : names.FirstOrDefault() ?? "";
        }
        _moduleCharacterNames = names;
        G.SetComboItems(_moduleCharacterBox, names.Select(n => online.Contains(n, StringComparer.OrdinalIgnoreCase) ? n : n + "   (not logged in)"),
            names.FindIndex(n => n.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase)));
        G.Visible(_moduleNoCharacters, names.Count == 0);
        RebuildModuleRows();
        UpdateRackUi();
    }

    private void ModuleCharacterChanged(int index)
    {
        if (index < 0 || index >= _moduleCharacterNames.Count) return;
        _moduleCharacter = _moduleCharacterNames[index];
        RebuildModuleRows();
        UpdateRackUi();
        G.Text(_moduleStatus, "");
        G.Text(_rackStatus, "");
    }

    // ---------- search and add ----------

    private void RunModuleSearch()
    {
        if (_catalog == null) { G.Text(_moduleResultsInfo, "Module data failed to load."); return; }
        var query = G.EntryText(_moduleSearchBox).Trim();
        _moduleResults = query.Length == 0
            ? _catalog.Entries.Where(e => e.IsGroup).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : _catalog.Search(query, 300);
        G.SetListItems(_moduleResultsList, _moduleResults.Select(e => e.ToString()).ToList(), -1);
        G.Text(_moduleResultsInfo, query.Length == 0
            ? $"Showing the {_moduleResults.Count} module groups (★ = every module in that group). Type to search all {_catalog.ItemCount:N0} modules, drones and launchers."
            : _moduleResults.Count == 0 ? "No matches. Try fewer or shorter words."
            : _moduleResults.Count >= 300 ? "Showing the first 300 matches; add another word to narrow it down."
            : $"{_moduleResults.Count} match{(_moduleResults.Count == 1 ? "" : "es")}. Double-click one to add it, or select several (Ctrl/Shift+click) and click Add selected.");
    }

    private void AddSelectedModules()
    {
        var picked = G.SelectedRows(_moduleResultsList).Where(i => i >= 0 && i < _moduleResults.Count).Select(i => _moduleResults[i]).ToList();
        if (picked.Count == 0) { G.Text(_moduleStatus, "Select something in the list first (or double-click it)."); return; }
        AddModules(picked);
    }

    private void AddModules(IEnumerable<ModuleEntry> entries)
    {
        if (_moduleCharacter.Length == 0) { G.Text(_moduleStatus, "No character to add to yet. Log a character in, then pick it above."); return; }
        var list = ModulesFor(_moduleCharacter, create: true)!;
        int added = 0;
        foreach (var entry in entries)
        {
            if (list.Any(m => m.Key == entry.Key)) continue;
            list.Add(new TrackedModule
            {
                Key = entry.Key, Name = entry.Name, Label = entry.Label, Color = entry.Color,
                ActiveSeconds = entry.Kind == ModuleKind.Launcher ? 15 : 10, WarnSeconds = 15
            });
            added++;
        }
        SaveModules();
        Loop.Post(() => RebuildModuleRows(force: true));
        G.Text(_moduleStatus, added == 0 ? "Already on this character's list." : $"Added {added} to {_moduleCharacter}.");
    }

    private void SaveModules()
    {
        foreach (var key in _settings.CharacterModules.Where(p => p.Value.Count == 0).Select(p => p.Key).ToArray())
            if (!key.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase)) _settings.CharacterModules.Remove(key);
        SettingsStore.Save(_settings);
        RefreshModulePreviews();
    }

    // ---------- tracked module rows ----------

    private void RebuildModuleRows(bool force = false)
    {
        if (_moduleRows == 0) return;
        if (!force && _moduleRowsFor.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase)) return;
        _moduleRowsFor = _moduleCharacter;
        G.Clear(_moduleRows);
        G.Text(_moduleListTitle, _moduleCharacter.Length == 0 ? "Tracked modules" : $"Tracked on {_moduleCharacter} (top to bottom = icon order)");
        var list = ModulesFor(_moduleCharacter, create: false);
        if (list == null || list.Count == 0)
            G.Add(_moduleRows, Hint(_moduleCharacter.Length == 0 ? "Log a character in to set up its icons." : "Nothing yet. Search above and add modules, or a ★ group to cover every module of that type."));
        else
            for (int i = 0; i < list.Count; i++) G.Add(_moduleRows, BuildModuleRow(list, i));
        Gtk.gtk_widget_show_all(_moduleRows);
    }

    private nint BuildModuleRow(List<TrackedModule> list, int index)
    {
        var module = list[index];
        var entry = _catalog?.Find(module.Key);
        bool failureOnly = entry?.Kind == ModuleKind.FailureOnly;

        nint swatch = 0;
        swatch = G.Canvas(32, 32, (cr, w, h) => AlertOverlay.DrawIcon(cr,
            new ModuleIcon(IconText(module), IconColor(module.Color), failureOnly ? ModuleState.Unknown : ModuleState.Active), 2, 2, 28));
        void RefreshSwatch() => Gtk.gtk_widget_queue_draw(swatch);

        var title = G.VBox(1);
        Gtk.gtk_widget_set_valign(title, Gtk.AlignCenter);
        G.Add(title, G.Label(module.Name, "heading", wrap: false));
        G.Add(title, G.Label(DescribeKind(entry), "hint small"));

        var buttons = G.HBox(2);
        Gtk.gtk_widget_set_valign(buttons, Gtk.AlignStart);
        void Small(string text, string tip, bool enabled, Action click)
        {
            var b = G.Button(text, click, tip, small: true);
            G.Enabled(b, enabled);
            G.Add(buttons, b);
        }
        Small("▲", "Move up (icon higher on the preview)", index > 0, () => { (list[index - 1], list[index]) = (list[index], list[index - 1]); SaveModules(); Loop.Post(() => RebuildModuleRows(true)); });
        Small("▼", "Move down", index < list.Count - 1, () => { (list[index + 1], list[index]) = (list[index], list[index + 1]); SaveModules(); Loop.Post(() => RebuildModuleRows(true)); });
        Small("Remove", "Stop showing this icon", true, () => { list.RemoveAt(index); SaveModules(); Loop.Post(() => RebuildModuleRows(true)); G.Text(_moduleStatus, $"Removed {module.Name}."); });

        var header = G.HBox(8);
        G.Add(header, swatch);
        G.Add(header, title, expand: true);
        G.Add(header, buttons);

        // Icon text and colour.
        var look = G.HBox(4);
        G.Add(look, G.Label("Icon text", wrap: false));
        G.Add(look, G.Tip(G.Entry(module.Label, 5, changed: text => { module.Label = text.Trim(); RefreshSwatch(); SaveModules(); }, maxLength: 4), "Up to 4 characters"));
        G.Add(look, G.Margin(G.Label("Colour", wrap: false), 10, 0, 0, 0));
        var colors = IconPalette.ToList();
        int current = colors.FindIndex(c => string.Equals(c.Hex, module.Color, StringComparison.OrdinalIgnoreCase));
        if (current < 0) { colors.Add(("Custom", module.Color)); current = colors.Count - 1; }
        var colorSwatch = G.Swatch(colors[current].Hex);
        G.Add(look, G.Width(G.Combo(colors.Select(c => c.Name), current, i =>
        {
            if (i < 0 || i >= colors.Count) return;
            module.Color = colors[i].Hex;
            G.SetSwatch(colorSwatch, module.Color);
            RefreshSwatch(); SaveModules();
        }), 150));
        G.Add(look, colorSwatch);

        // Timing.
        var timing = G.HBox(4);
        if (failureOnly)
        {
            G.Add(timing, G.Label("Red flash lasts", wrap: false));
            G.Add(timing, SecondsBox(() => module.ActiveSeconds, v => module.ActiveSeconds = v));
            G.Add(timing, G.Label("s after each failure in the log", wrap: false));
        }
        else
        {
            G.Add(timing, G.Label("Lit for", wrap: false));
            G.Add(timing, SecondsBox(() => module.ActiveSeconds, v => module.ActiveSeconds = v));
            G.Add(timing, G.Label("s after each log line", wrap: false));
            var warnBox = SecondsBox(() => module.WarnSeconds, v => module.WarnSeconds = v);
            G.Enabled(warnBox, module.WarnIfInactive);
            G.Add(timing, G.Margin(G.Check("Warn if not active for", module.WarnIfInactive, on =>
            {
                module.WarnIfInactive = on;
                G.Enabled(warnBox, on);
                SaveModules();
            }, "Flash the icon red once the log has shown nothing from this module for this many seconds. Starts after the module has been used once, and stops after 5 quiet minutes (so it doesn't nag while you're docked)."), 14, 0, 0, 0));
            G.Add(timing, warnBox);
            G.Add(timing, G.Label("s", wrap: false));
        }

        var body = G.VBox(3);
        G.Add(body, header);
        G.Add(body, G.Margin(look, 40, 4, 0, 0));
        G.Add(body, G.Margin(timing, 40, 2, 0, 0));
        return G.Card(body);
    }

    private static string DescribeKind(ModuleEntry? entry) => entry?.Kind switch
    {
        null => "Not in this version's module list, so it can't light up.",
        ModuleKind.Launcher => entry.IsGroup ? "Lights when any of your missiles from this launcher type hit or miss" : "Lights when its missiles hit or miss (the log names the missile, not the launcher)",
        ModuleKind.Tackle => "Lights on your warp scramble / disruption attempts",
        ModuleKind.FailureOnly => "EVE never logs this module while it runs: the icon stays outlined and flashes red when the log reports it failing (no cap, no charges, blocked, out of range)",
        _ => entry.IsGroup ? "Lights when any module of this type shows in your log" : "Lights when it shows in your log (hits, misses, reps, transfers, neuts)"
    };

    private nint SecondsBox(Func<int> get, Action<int> set)
    {
        nint box = 0;
        box = G.Entry(get().ToString(), 4, commit: _ => G.SetEntry(box, get().ToString()), changed: text =>
        {
            if (!int.TryParse(text, out var value)) return;
            set(Math.Clamp(value, 1, 600));
            SaveModules();
        }, maxLength: 3);
        G.Tip(box, "Seconds (1-600)");
        return box;
    }

    // ---------- options, tests, copy ----------

    private void UpdateIconSizeSample()
    {
        G.Text(_moduleIconSizeText, _settings.ModuleIconSize.ToString());
        Gtk.gtk_widget_queue_draw(_moduleIconSample);
    }

    private void SimulateModules(bool failed)
    {
        var list = ModulesFor(_moduleCharacter, create: false);
        if (_moduleTracker == null || list == null || list.Count == 0) { G.Text(_moduleStatus, "Add a module to this character first."); return; }
        var now = DateTime.UtcNow;
        foreach (var module in list) _moduleTracker.Simulate(_moduleCharacter, module.Key, failed, now);
        RefreshModulePreviews();
        bool online = _clients.Any(c => c.IsLoggedIn && c.DisplayName.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase));
        G.Text(_moduleStatus, !online ? $"{_moduleCharacter} isn't logged in, so there's no preview to show the icons on."
            : !_settings.ModuleIconsEnabled ? "Tick \"Show module icons on previews\" first."
            : failed ? $"{_moduleCharacter}'s icons now flash red as if each module had failed."
            : $"{_moduleCharacter}'s icons are lit as if each module had just shown in the log (failure-only ones stay outlined). With \"Warn if not active\" ticked they turn red after that many quiet seconds; Clear icon states stops it.");
    }

    private void ClearModuleStates()
    {
        if (_moduleCharacter.Length == 0) return;
        _moduleTracker?.Reset(_moduleCharacter);
        RefreshModulePreviews();
        G.Text(_moduleStatus, $"Cleared {_moduleCharacter}'s icon states.");
    }

    private void CopyModules()
    {
        var list = ModulesFor(_moduleCharacter, create: false);
        if (list == null || list.Count == 0) { G.Text(_moduleStatus, "This character has no modules to copy."); return; }
        var targets = _clients.Where(c => c.IsLoggedIn && !c.DisplayName.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (targets.Count == 0) { G.Text(_moduleStatus, "No other logged-in characters to copy to."); return; }
        if (!G.Confirm(_window, $"Replace the module icons on {string.Join(", ", targets)} with {_moduleCharacter}'s {list.Count} module(s)?")) return;
        foreach (var target in targets)
            _settings.CharacterModules[target] = list.Select(m => new TrackedModule
            {
                Key = m.Key, Name = m.Name, Label = m.Label, Color = m.Color,
                ActiveSeconds = m.ActiveSeconds, WarnIfInactive = m.WarnIfInactive, WarnSeconds = m.WarnSeconds
            }).ToList();
        SaveModules();
        G.Text(_moduleStatus, $"Copied to {string.Join(", ", targets)}.");
    }
}
