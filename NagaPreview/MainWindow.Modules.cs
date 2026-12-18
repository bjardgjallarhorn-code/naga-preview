using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NagaPreview.Models;
using NagaPreview.Services;
using NagaPreview.Windows;
namespace NagaPreview;

// v0.10: Active Alerts tab. Each character gets a list of modules whose icons sit down the right-hand side
// of its preview: lit while the game log shows the module working, flashing red when it fails or
// (optionally) goes quiet.
public partial class MainWindow
{
    private ModuleCatalog? _catalog;
    private ModuleTracker? _moduleTracker;
    private readonly List<ModuleIcon> _iconBuffer = new();
    private readonly Dictionary<string, Brush> _iconBrushes = new(StringComparer.OrdinalIgnoreCase);
    private string _moduleCharacter = "";
    private string _moduleRowsFor = "\0";
    private bool _modulesReady, _updatingModuleUi;

    private static readonly Brush HintBrush = FrozenBrush("#A7B6C6");
    private static readonly Brush RowBrush = FrozenBrush("#15213F");
    private static readonly Brush RowBorderBrush = FrozenBrush("#1E6F77");

    private static readonly (string Name, string Hex)[] IconPalette =
    {
        ("Turret orange", "#FF9E3D"), ("Missile orange", "#FF7043"), ("Neut orange", "#FF8A00"), ("Yellow", "#FFE14D"),
        ("Green", "#66BB6A"), ("Teal", "#1DE9B6"), ("Blue", "#42A5F5"), ("Cyan", "#26C6DA"), ("Purple", "#B57BFF"),
        ("Pink", "#FF5CA8"), ("White", "#ECEFF1"), ("Grey", "#B0BEC5")
    };

    private bool ModuleIconsWanted => _settings.ModuleIconsEnabled && _settings.CharacterModules.Values.Any(l => l.Count > 0);

    private void InitModules()
    {
        try
        {
            _catalog = ModuleCatalog.LoadEmbedded();
            _moduleTracker = new ModuleTracker(_catalog);
        }
        catch (Exception ex) { ModuleStatus.Text = "Module data failed to load: " + ex.Message; }
        ModuleIconsBox.IsChecked = _settings.ModuleIconsEnabled;
        ModuleHideIdleBox.IsChecked = _settings.ModuleIconsHideIdle;
        ModuleIconSizeSlider.Value = _settings.ModuleIconSize;
        UpdateIconSizeSample();
        // Down arrow from the search box goes into the results; Enter in the results adds the selection.
        ModuleSearchBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Down || ModuleResults.Items.Count == 0) return;
            if (ModuleResults.SelectedIndex < 0) ModuleResults.SelectedIndex = 0;
            ModuleResults.Focus();
            e.Handled = true;
        };
        ModuleResults.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddSelectedModules(); e.Handled = true; } };
        RunModuleSearch();
        // The character list fills in on the first client scan (RefreshClients -> RefreshModuleCharacters).
        _modulesReady = true;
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
                _iconBuffer.Add(new ModuleIcon(IconText(module), IconBrush(module.Color), state));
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

    private Brush IconBrush(string hex)
    {
        if (_iconBrushes.TryGetValue(hex, out var brush)) return brush;
        Color color;
        try { color = (Color)ColorConverter.ConvertFromString(hex); }
        catch (Exception) { color = Color.FromRgb(0xFF, 0x9E, 0x3D); } // hand-edited settings.json
        brush = new SolidColorBrush(color);
        brush.Freeze();
        return _iconBrushes[hex] = brush;
    }

    private static Brush FrozenBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    // ---------- character picker ----------

    private List<TrackedModule>? ModulesFor(string character, bool create)
    {
        if (character.Length == 0) return null;
        if (_settings.CharacterModules.TryGetValue(character, out var list)) return list;
        if (!create) return null;
        return _settings.CharacterModules[character] = new List<TrackedModule>();
    }

    // Logged-in characters (client order), then characters that have modules set up but are offline.
    private void RefreshModuleCharacters()
    {
        var online = _clients.Where(c => c.IsLoggedIn).Select(c => c.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var offline = _settings.CharacterModules.Where(p => p.Value.Count > 0).Select(p => p.Key)
            .Concat(_settings.RackViews.Where(p => p.Value.Enabled).Select(p => p.Key))
            .Where(n => !online.Contains(n, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        var names = online.Concat(offline).ToList();
        if (!names.Contains(_moduleCharacter, StringComparer.OrdinalIgnoreCase))
        {
            var selected = _selectedHandle is { } h ? _clients.FirstOrDefault(c => c.Handle == h) : null;
            _moduleCharacter = selected is { IsLoggedIn: true } ? selected.DisplayName : names.FirstOrDefault() ?? "";
        }
        _updatingModuleUi = true;
        try
        {
            ModuleCharacterBox.Items.Clear();
            foreach (var name in names)
            {
                bool isOnline = online.Contains(name, StringComparer.OrdinalIgnoreCase);
                var item = new ComboBoxItem { Content = isOnline ? name : name + "   (not logged in)", Tag = name };
                ModuleCharacterBox.Items.Add(item);
                if (name.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase)) ModuleCharacterBox.SelectedItem = item;
            }
        }
        finally { _updatingModuleUi = false; }
        ModuleNoCharacters.Visibility = names.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RebuildModuleRows();
        UpdateRackUi();
    }

    private void ModuleCharacter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingModuleUi || ModuleCharacterBox.SelectedItem is not ComboBoxItem { Tag: string name }) return;
        _moduleCharacter = name;
        RebuildModuleRows();
        UpdateRackUi();
        ModuleStatus.Text = "";
        RackStatus.Text = "";
    }

    // ---------- search and add ----------

    private void ModuleSearch_Changed(object sender, TextChangedEventArgs e) => RunModuleSearch();

    private void RunModuleSearch()
    {
        var query = ModuleSearchBox.Text.Trim();
        ModuleSearchHint.Visibility = ModuleSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_catalog == null) return;
        List<ModuleEntry> results = query.Length == 0
            ? _catalog.Entries.Where(e => e.IsGroup).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : _catalog.Search(query, 300);
        ModuleResults.ItemsSource = results;
        ModuleResultsInfo.Text = query.Length == 0
            ? $"Showing the {results.Count} module groups (★ = every module in that group). Type to search all {_catalog.ItemCount:N0} modules, drones and launchers."
            : results.Count == 0 ? "No matches. Try fewer or shorter words."
            : results.Count >= 300 ? "Showing the first 300 matches; add another word to narrow it down."
            : $"{results.Count} match{(results.Count == 1 ? "" : "es")}. Double-click one to add it, or select several (Ctrl/Shift+click) and click Add selected.";
    }

    private void AddModule_Click(object sender, RoutedEventArgs e) => AddSelectedModules();

    private void ModuleResults_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double-click on an actual row adds it (not on the scrollbar).
        if (ItemsControl.ContainerFromElement(ModuleResults, e.OriginalSource as DependencyObject) is ListBoxItem { Content: ModuleEntry entry })
            AddModules(new[] { entry });
    }

    private void AddSelectedModules()
    {
        var picked = ModuleResults.SelectedItems.OfType<ModuleEntry>().ToList();
        if (picked.Count == 0) { ModuleStatus.Text = "Select something in the list first (or double-click it)."; return; }
        AddModules(picked);
    }

    private void AddModules(IEnumerable<ModuleEntry> entries)
    {
        if (_moduleCharacter.Length == 0) { ModuleStatus.Text = "No character to add to yet. Log a character in, then pick it above."; return; }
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
        RebuildModuleRows(force: true);
        ModuleStatus.Text = added == 0 ? "Already on this character's list." : $"Added {added} to {_moduleCharacter}.";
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
        if (!force && _moduleRowsFor.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase)) return;
        _moduleRowsFor = _moduleCharacter;
        ModuleRows.Children.Clear();
        ModuleListTitle.Text = _moduleCharacter.Length == 0 ? "Tracked modules" : $"Tracked on {_moduleCharacter} (top to bottom = icon order)";
        var list = ModulesFor(_moduleCharacter, create: false);
        if (list == null || list.Count == 0)
        {
            ModuleRows.Children.Add(new TextBlock
            {
                Text = _moduleCharacter.Length == 0 ? "Log a character in to set up its icons." : "Nothing yet. Search above and add modules, or a ★ group to cover every module of that type.",
                Foreground = HintBrush, TextWrapping = TextWrapping.Wrap
            });
            return;
        }
        for (int i = 0; i < list.Count; i++) ModuleRows.Children.Add(BuildModuleRow(list, i));
    }

    private UIElement BuildModuleRow(List<TrackedModule> list, int index)
    {
        var module = list[index];
        var entry = _catalog?.Find(module.Key);
        bool failureOnly = entry?.Kind == ModuleKind.FailureOnly;

        var swatch = new Border { Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        void RefreshSwatch() => swatch.Child = AlertOverlayWindow.BuildIcon(
            new ModuleIcon(IconText(module), IconBrush(module.Color), failureOnly ? ModuleState.Unknown : ModuleState.Active), 28);
        RefreshSwatch();

        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock { Text = module.Name, FontWeight = FontWeights.Bold, Margin = new Thickness(0), TextTrimming = TextTrimming.CharacterEllipsis });
        title.Children.Add(new TextBlock { Text = DescribeKind(entry), Foreground = HintBrush, FontSize = 11, Margin = new Thickness(0, 1, 0, 0), TextWrapping = TextWrapping.Wrap });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        buttons.Children.Add(SmallButton("▲", "Move up (icon higher on the preview)", index > 0, () => { (list[index - 1], list[index]) = (list[index], list[index - 1]); SaveModules(); RebuildModuleRows(true); }));
        buttons.Children.Add(SmallButton("▼", "Move down", index < list.Count - 1, () => { (list[index + 1], list[index]) = (list[index], list[index + 1]); SaveModules(); RebuildModuleRows(true); }));
        buttons.Children.Add(SmallButton("Remove", "Stop showing this icon", true, () => { list.RemoveAt(index); SaveModules(); RebuildModuleRows(true); ModuleStatus.Text = $"Removed {module.Name}."; }));

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(swatch, 0); Grid.SetColumn(title, 1); Grid.SetColumn(buttons, 2);
        header.Children.Add(swatch); header.Children.Add(title); header.Children.Add(buttons);

        // Icon text and colour.
        var labelBox = new TextBox { Text = module.Label, Width = 52, MaxLength = 4, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Up to 4 characters" };
        labelBox.TextChanged += (_, _) => { module.Label = labelBox.Text.Trim(); RefreshSwatch(); SaveModules(); };
        var colorBox = new ComboBox { Width = 160, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3) };
        foreach (var (name, hex) in IconPalette) colorBox.Items.Add(ColorItem(name, hex));
        var current = colorBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, module.Color, StringComparison.OrdinalIgnoreCase));
        if (current == null) { current = ColorItem("Custom", module.Color); colorBox.Items.Add(current); }
        colorBox.SelectedItem = current;
        colorBox.SelectionChanged += (_, _) =>
        {
            if (colorBox.SelectedItem is not ComboBoxItem { Tag: string hex }) return;
            module.Color = hex; RefreshSwatch(); SaveModules();
        };
        var look = new WrapPanel { Margin = new Thickness(40, 4, 0, 0) };
        look.Children.Add(FieldText("Icon text"));
        look.Children.Add(labelBox);
        look.Children.Add(FieldText("Colour", 10));
        look.Children.Add(colorBox);

        // Timing.
        var timing = new WrapPanel { Margin = new Thickness(40, 2, 0, 0) };
        if (failureOnly)
        {
            timing.Children.Add(FieldText("Red flash lasts"));
            timing.Children.Add(SecondsBox(() => module.ActiveSeconds, v => module.ActiveSeconds = v));
            timing.Children.Add(FieldText("s after each failure in the log"));
        }
        else
        {
            timing.Children.Add(FieldText("Lit for"));
            timing.Children.Add(SecondsBox(() => module.ActiveSeconds, v => module.ActiveSeconds = v));
            timing.Children.Add(FieldText("s after each log line", 0));
            var warnBox = SecondsBox(() => module.WarnSeconds, v => module.WarnSeconds = v);
            warnBox.IsEnabled = module.WarnIfInactive;
            var warn = new CheckBox
            {
                Content = "Warn if not active for", IsChecked = module.WarnIfInactive, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 3, 3, 3),
                ToolTip = "Flash the icon red once the log has shown nothing from this module for this many seconds. Starts after the module has been used once, and stops after 5 quiet minutes (so it doesn't nag while you're docked)."
            };
            warn.Click += (_, _) => { module.WarnIfInactive = warn.IsChecked == true; warnBox.IsEnabled = module.WarnIfInactive; SaveModules(); };
            timing.Children.Add(warn);
            timing.Children.Add(warnBox);
            timing.Children.Add(FieldText("s"));
        }

        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(look);
        body.Children.Add(timing);
        return new Border
        {
            Background = RowBrush, BorderBrush = RowBorderBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 6, 6, 6), Margin = new Thickness(0, 3, 4, 3), Child = body
        };
    }

    private static string DescribeKind(ModuleEntry? entry) => entry?.Kind switch
    {
        null => "Not in this version's module list, so it can't light up.",
        ModuleKind.Launcher => entry.IsGroup ? "Lights when any of your missiles from this launcher type hit or miss" : "Lights when its missiles hit or miss (the log names the missile, not the launcher)",
        ModuleKind.Tackle => "Lights on your warp scramble / disruption attempts",
        ModuleKind.FailureOnly => "EVE never logs this module while it runs: the icon stays outlined and flashes red when the log reports it failing (no cap, no charges, blocked, out of range)",
        _ => entry.IsGroup ? "Lights when any module of this type shows in your log" : "Lights when it shows in your log (hits, misses, reps, transfers, neuts)"
    };

    private static TextBlock FieldText(string text, double left = 3) =>
        new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 3, 4, 3) };

    private static Button SmallButton(string text, string tip, bool enabled, Action click)
    {
        var button = new Button { Content = text, ToolTip = tip, IsEnabled = enabled, Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(2, 0, 0, 0) };
        button.Click += (_, _) => click();
        return button;
    }

    private ComboBoxItem ColorItem(string name, string hex)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = IconBrush(hex), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = name, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center });
        return new ComboBoxItem { Content = panel, Tag = hex };
    }

    private TextBox SecondsBox(Func<int> get, Action<int> set)
    {
        var box = new TextBox { Text = get().ToString(), Width = 40, MaxLength = 3, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Seconds (1-600)" };
        box.TextChanged += (_, _) =>
        {
            if (!int.TryParse(box.Text, out var value)) return;
            set(Math.Clamp(value, 1, 600));
            SaveModules();
        };
        box.LostFocus += (_, _) => box.Text = get().ToString();
        return box;
    }

    // ---------- options, tests, copy ----------

    private void ModuleIcons_Click(object sender, RoutedEventArgs e)
    {
        _settings.ModuleIconsEnabled = ModuleIconsBox.IsChecked == true;
        SaveModules();
    }

    private void ModuleHideIdle_Click(object sender, RoutedEventArgs e)
    {
        _settings.ModuleIconsHideIdle = ModuleHideIdleBox.IsChecked == true;
        SaveModules();
    }

    private void ModuleIconSize_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_modulesReady) return;
        _settings.ModuleIconSize = (int)Math.Round(ModuleIconSizeSlider.Value);
        UpdateIconSizeSample();
        SaveModules();
    }

    private void UpdateIconSizeSample()
    {
        int size = _settings.ModuleIconSize;
        ModuleIconSizeText.Text = $"{size}";
        ModuleIconSample.Children.Clear();
        ModuleIconSample.Children.Add(AlertOverlayWindow.BuildIcon(new ModuleIcon("HAM", IconBrush("#FF7043"), ModuleState.Active), size));
        ModuleIconSample.Children.Add(AlertOverlayWindow.BuildIcon(new ModuleIcon("RAR", IconBrush("#66BB6A"), ModuleState.Idle), size));
        ModuleIconSample.Children.Add(AlertOverlayWindow.BuildIcon(new ModuleIcon("DRN", IconBrush("#26C6DA"), ModuleState.Warning), size));
    }

    private void TestModuleIcons_Click(object sender, RoutedEventArgs e) => SimulateModules(failed: false);
    private void TestModuleWarning_Click(object sender, RoutedEventArgs e) => SimulateModules(failed: true);

    private void SimulateModules(bool failed)
    {
        var list = ModulesFor(_moduleCharacter, create: false);
        if (_moduleTracker == null || list == null || list.Count == 0) { ModuleStatus.Text = "Add a module to this character first."; return; }
        var now = DateTime.UtcNow;
        foreach (var module in list) _moduleTracker.Simulate(_moduleCharacter, module.Key, failed, now);
        RefreshModulePreviews();
        bool online = _clients.Any(c => c.IsLoggedIn && c.DisplayName.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase));
        ModuleStatus.Text = !online ? $"{_moduleCharacter} isn't logged in, so there's no preview to show the icons on."
            : !_settings.ModuleIconsEnabled ? "Tick \"Show module icons on previews\" first."
            : failed ? $"{_moduleCharacter}'s icons now flash red as if each module had failed."
            : $"{_moduleCharacter}'s icons are lit as if each module had just shown in the log (failure-only ones stay outlined). With \"Warn if not active\" ticked they turn red after that many quiet seconds; Clear icon states stops it.";
    }

    private void ClearModuleStates_Click(object sender, RoutedEventArgs e)
    {
        if (_moduleCharacter.Length == 0) return;
        _moduleTracker?.Reset(_moduleCharacter);
        RefreshModulePreviews();
        ModuleStatus.Text = $"Cleared {_moduleCharacter}'s icon states.";
    }

    private void CopyModules_Click(object sender, RoutedEventArgs e)
    {
        var list = ModulesFor(_moduleCharacter, create: false);
        if (list == null || list.Count == 0) { ModuleStatus.Text = "This character has no modules to copy."; return; }
        var targets = _clients.Where(c => c.IsLoggedIn && !c.DisplayName.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (targets.Count == 0) { ModuleStatus.Text = "No other logged-in characters to copy to."; return; }
        var answer = MessageBox.Show(
            $"Replace the module icons on {string.Join(", ", targets)} with {_moduleCharacter}'s {list.Count} module(s)?",
            "Copy module icons", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        foreach (var target in targets)
            _settings.CharacterModules[target] = list.Select(m => new TrackedModule
            {
                Key = m.Key, Name = m.Name, Label = m.Label, Color = m.Color,
                ActiveSeconds = m.ActiveSeconds, WarnIfInactive = m.WarnIfInactive, WarnSeconds = m.WarnSeconds
            }).ToList();
        SaveModules();
        ModuleStatus.Text = $"Copied to {string.Join(", ", targets)}.";
    }
}
