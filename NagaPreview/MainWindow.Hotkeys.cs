using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using NagaPreview.Models;
using NagaPreview.Services;
using NagaPreview.Windows;
namespace NagaPreview;

// v0.8: user-bound switch hotkeys (Hotkeys tab) and minimizing inactive clients (Performance tab).
public partial class MainWindow
{
    private HwndSource? _source;
    private readonly List<int> _registeredHotkeys = new();
    private readonly Dictionary<int, HotkeyBinding> _hotkeyById = new();
    private readonly Dictionary<HotkeyBinding, TextBlock> _hotkeyRowStatus = new();
    private readonly Dictionary<HotkeyBinding, TextBlock> _hotkeyRowHint = new();
    private bool _capturingHotkey;
    private nint _lastActiveEve;
    private Native.WinEventProc? _foregroundProc; // kept in a field so the GC can't collect the callback
    private nint _foregroundHook;

    private static readonly string[] ActionNames = { "Switch to character", "Switch to list position", "Next client", "Previous client" };

    // ---------------- hotkey registration ----------------
    private void SetupHotkeys()
    {
        UnregisterHotkeys();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        if (_source == null) { _source = HwndSource.FromHwnd(hwnd); _source?.AddHook(Hook); }
        foreach (var label in _hotkeyRowStatus.Values) label.Text = "";
        if (!_settings.HotkeysEnabled)
        {
            HotkeyStatus.Text = "Switch hotkeys are turned off.";
            HotkeyTabStatus.Text = "Switch hotkeys are turned off. Turn on \"Enable switch hotkeys\" on the Clients & alerts tab and click Apply and save settings.";
            return;
        }
        if (_capturingHotkey) return; // re-registered when the key box loses focus
        var bindings = _settings.Hotkeys!;
        var seen = new HashSet<(uint, uint)>();
        var failed = new List<string>();
        int ok = 0, set = 0;
        for (int i = 0; i < bindings.Count; i++)
        {
            var b = bindings[i];
            if (b.Key == 0) { SetRowStatus(b, "no key", false); continue; }
            set++;
            var text = Describe(b.Modifiers, b.Key);
            if (!seen.Add((b.Modifiers, b.Key))) { SetRowStatus(b, "duplicate", false); failed.Add(text + " (duplicate)"); continue; }
            int id = i + 1;
            if (Native.RegisterHotKey(hwnd, id, b.Modifiers | Native.ModNoRepeat, b.Key))
            {
                _registeredHotkeys.Add(id); _hotkeyById[id] = b; ok++;
                SetRowStatus(b, b.Modifiers == 0 ? "✓ (no modifier)" : "✓", true);
            }
            else { SetRowStatus(b, "in use", false); failed.Add(text); }
        }
        HotkeyStatus.Text = $"Registered {ok}/{set} switch hotkeys." + (failed.Count > 0
            ? $" Not available: {string.Join(", ", failed)}. Another app (or a second copy of Naga Preview) is using them."
            : "");
        HotkeyTabStatus.Text = HotkeyStatus.Text;
    }

    private void UnregisterHotkeys()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        foreach (var id in _registeredHotkeys) Native.UnregisterHotKey(hwnd, id);
        _registeredHotkeys.Clear();
        _hotkeyById.Clear();
    }

    private nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Native.WmHotkey && _hotkeyById.TryGetValue((int)wParam, out var binding))
        {
            RunHotkey(binding);
            handled = true;
        }
        return 0;
    }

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
                var foreground = Native.GetForegroundWindow();
                int current = _clients.FindIndex(c => c.Handle == foreground);
                if (current < 0) current = _clients.FindIndex(c => c.Handle == _lastActiveEve);
                int step = b.Action == HotkeyAction.Next ? 1 : -1;
                int index = current < 0 ? (step > 0 ? 0 : _clients.Count - 1) : (current + step + _clients.Count) % _clients.Count;
                target = _clients[index];
                break;
        }
        if (target != null) ClientActivator.Activate(target.Handle);
    }

    // ---------------- Hotkeys tab ----------------
    private void RebuildHotkeyRows()
    {
        HotkeyRows.Children.Clear();
        _hotkeyRowStatus.Clear();
        _hotkeyRowHint.Clear();
        foreach (var b in _settings.Hotkeys!) HotkeyRows.Children.Add(BuildHotkeyRow(b));
        if (_settings.Hotkeys!.Count == 0) HotkeyTabStatus.Text = "No hotkeys yet. Add one below.";
        RefreshHotkeyHints();
    }

    // Under each position / character hotkey: who it switches to right now.
    private void RefreshHotkeyHints()
    {
        foreach (var (b, hint) in _hotkeyRowHint)
        {
            hint.Text = b.Action switch
            {
                HotkeyAction.Slot when int.TryParse(b.Target, out var n) && n >= 1 =>
                    n <= _clients.Count ? $"→ {_clients[n - 1].DisplayName}" : $"→ nobody right now ({_clients.Count} client(s) open)",
                HotkeyAction.Character when b.Target.Length > 0 =>
                    _clients.Any(c => c.IsLoggedIn && c.DisplayName.Equals(b.Target, StringComparison.OrdinalIgnoreCase)) ? "→ logged in" : "→ not logged in",
                HotkeyAction.Next or HotkeyAction.Previous => "→ follows the Client Order tab",
                _ => ""
            };
        }
    }

    // Highest list position anyone might bind: at least 9, more when more clients or characters are known.
    private int MaxSlot => Math.Max(9, Math.Max(_clients.Count, _settings.ClientOrder.Count));

    private UIElement BuildHotkeyRow(HotkeyBinding b)
    {
        var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
        foreach (var width in new[] { new GridLength(150), new GridLength(200), new GridLength(1, GridUnitType.Star), new GridLength(110), GridLength.Auto })
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var hint = new TextBlock { FontSize = 11, Foreground = Brushes.Gray, Margin = new Thickness(6, 0, 3, 2) };
        Grid.SetRow(hint, 1); Grid.SetColumn(hint, 1); Grid.SetColumnSpan(hint, 2);
        row.Children.Add(hint);
        _hotkeyRowHint[b] = hint;

        var action = new ComboBox { ItemsSource = ActionNames, SelectedIndex = (int)b.Action, Margin = new Thickness(3) };
        var target = new ComboBox { IsEditable = true, Margin = new Thickness(3) };
        var keyBox = new TextBox { Margin = new Thickness(3), Padding = new Thickness(4, 2, 4, 2) };
        AttachKeyCapture(keyBox, () => b, () => b, HotkeyTabStatus, removeWhenCleared: false, changed: RebuildOrderRows);
        var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        var remove = new Button { Content = "Remove" };
        Grid.SetColumn(action, 0); Grid.SetColumn(target, 1); Grid.SetColumn(keyBox, 2); Grid.SetColumn(status, 3); Grid.SetColumn(remove, 4);
        foreach (var child in new UIElement[] { action, target, keyBox, status, remove }) row.Children.Add(child);

        bool loading = true;
        void RefreshTarget()
        {
            target.IsEnabled = b.Action is HotkeyAction.Character or HotkeyAction.Slot;
            target.ItemsSource = b.Action == HotkeyAction.Slot ? Enumerable.Range(1, MaxSlot).Select(i => i.ToString()).ToArray() : KnownCharacters();
            target.Text = target.IsEnabled ? b.Target : "";
        }
        RefreshTarget();
        loading = false;

        action.SelectionChanged += (_, _) =>
        {
            if (action.SelectedIndex < 0) return;
            b.Action = (HotkeyAction)action.SelectedIndex;
            if (b.Action == HotkeyAction.Slot && !int.TryParse(b.Target, out _)) b.Target = "1";
            loading = true; RefreshTarget(); loading = false;
            SettingsStore.Save(_settings);
            RefreshHotkeyHints(); RebuildOrderRows();
        };
        target.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
        {
            if (!loading && target.IsEnabled) { b.Target = target.Text.Trim(); RefreshHotkeyHints(); }
        }));
        target.DropDownOpened += (_, _) =>
        {
            loading = true; var text = target.Text;
            target.ItemsSource = b.Action == HotkeyAction.Slot ? Enumerable.Range(1, MaxSlot).Select(i => i.ToString()).ToArray() : KnownCharacters();
            target.Text = text; loading = false;
        };
        target.LostKeyboardFocus += (_, _) => { SettingsStore.Save(_settings); RebuildOrderRows(); };

        remove.Click += (_, _) =>
        {
            _settings.Hotkeys!.Remove(b);
            RebuildHotkeyRows();
            SettingsStore.Save(_settings);
            SetupHotkeys();
            RebuildOrderRows();
        };
        _hotkeyRowStatus[b] = status;
        return row;
    }

    private void SetRowStatus(HotkeyBinding b, string text, bool ok)
    {
        if (!_hotkeyRowStatus.TryGetValue(b, out var label)) return;
        label.Text = text;
        label.Foreground = ok ? Brushes.LightGreen : Brushes.Orange;
    }

    private static string KeyBoxText(HotkeyBinding? b) => b == null || b.Key == 0 ? "Click to set a key" : Describe(b.Modifiers, b.Key);

    // Click-to-record key box. While it has focus every hotkey is unregistered so the keys reach the box.
    // current: the binding shown (may be null); getOrCreate: the binding a new key is written to.
    private void AttachKeyCapture(TextBox keyBox, Func<HotkeyBinding?> current, Func<HotkeyBinding> getOrCreate,
                                  TextBlock status, bool removeWhenCleared, Action? changed = null)
    {
        keyBox.IsReadOnly = true;
        keyBox.Cursor = Cursors.Hand;
        keyBox.Text = KeyBoxText(current());
        keyBox.ToolTip = "Click, then press the key or combination. Backspace clears, Esc cancels.";
        keyBox.GotKeyboardFocus += (_, _) =>
        {
            _capturingHotkey = true; UnregisterHotkeys();
            keyBox.Text = "Press keys…";
            status.Text = "Recording: press the key or combination. Backspace clears, Esc or clicking elsewhere cancels.";
        };
        keyBox.LostKeyboardFocus += (_, _) =>
        {
            _capturingHotkey = false;
            keyBox.Text = KeyBoxText(current());
            SetupHotkeys();
            if (!ReferenceEquals(status, HotkeyTabStatus)) status.Text = HotkeyStatus.Text;
        };
        keyBox.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
                or Key.LWin or Key.RWin or Key.None or Key.ImeProcessed or Key.DeadCharProcessed) return; // wait for the real key
            var mods = Keyboard.Modifiers;
            if (mods == ModifierKeys.None && key == Key.Escape) { Keyboard.ClearFocus(); return; }
            if (mods == ModifierKeys.None && key is Key.Back or Key.Delete)
            {
                if (current() is { } existing)
                {
                    if (removeWhenCleared) _settings.Hotkeys!.Remove(existing);
                    else { existing.Key = 0; existing.Modifiers = 0; }
                }
            }
            else
            {
                uint m = 0;
                if (mods.HasFlag(ModifierKeys.Alt)) m |= Native.ModAlt;
                if (mods.HasFlag(ModifierKeys.Control)) m |= Native.ModControl;
                if (mods.HasFlag(ModifierKeys.Shift)) m |= Native.ModShift;
                if (mods.HasFlag(ModifierKeys.Windows)) m |= Native.ModWin;
                var b = getOrCreate();
                b.Modifiers = m;
                b.Key = (uint)KeyInterop.VirtualKeyFromKey(key);
            }
            SettingsStore.Save(_settings);
            changed?.Invoke();
            Keyboard.ClearFocus(); // ends recording and re-registers everything
        };
    }

    public static string Describe(uint modifiers, uint virtualKey)
    {
        if (virtualKey == 0) return "";
        var parts = new List<string>();
        if ((modifiers & Native.ModControl) != 0) parts.Add("Ctrl");
        if ((modifiers & Native.ModAlt) != 0) parts.Add("Alt");
        if ((modifiers & Native.ModShift) != 0) parts.Add("Shift");
        if ((modifiers & Native.ModWin) != 0) parts.Add("Win");
        var key = KeyInterop.KeyFromVirtualKey((int)virtualKey);
        parts.Add(key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (int)(key - Key.NumPad0),
            Key.OemTilde => "`", Key.OemMinus => "-", Key.OemPlus => "=", Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]", Key.OemPipe => "\\", Key.OemSemicolon => ";", Key.OemQuotes => "'",
            Key.OemComma => ",", Key.OemPeriod => ".", Key.OemQuestion => "/",
            Key.Add => "Num +", Key.Subtract => "Num -", Key.Multiply => "Num *", Key.Divide => "Num /", Key.Decimal => "Num .",
            Key.Next => "PageDown", Key.Prior => "PageUp", Key.Capital => "CapsLock", Key.Return => "Enter",
            Key.None => $"Key 0x{virtualKey:X2}",
            _ => key.ToString()
        });
        return string.Join("+", parts);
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

    private void AddCharacterHotkey_Click(object sender, RoutedEventArgs e)
    {
        int i = ClientList.SelectedIndex;
        var name = i >= 0 && i < _clients.Count && _clients[i].IsLoggedIn ? _clients[i].DisplayName
                 : _clients.FirstOrDefault(c => c.IsLoggedIn)?.DisplayName ?? "";
        _settings.Hotkeys!.Add(new HotkeyBinding { Action = HotkeyAction.Character, Target = name });
        RebuildHotkeyRows();
        SettingsStore.Save(_settings);
        SetupHotkeys();
        RebuildOrderRows();
    }

    private void AddSlotHotkey_Click(object sender, RoutedEventArgs e)
    {
        int next = _settings.Hotkeys!.Where(h => h.Action == HotkeyAction.Slot && int.TryParse(h.Target, out _))
            .Select(h => int.Parse(h.Target)).DefaultIfEmpty(0).Max() + 1;
        _settings.Hotkeys!.Add(new HotkeyBinding { Action = HotkeyAction.Slot, Target = next.ToString() });
        RebuildHotkeyRows();
        SettingsStore.Save(_settings);
        SetupHotkeys();
        RebuildOrderRows();
        HotkeyTabStatus.Text = $"Added a hotkey for list position {next}. Click its key box to set the key.";
    }

    private void AddCycleHotkeys_Click(object sender, RoutedEventArgs e)
    {
        _settings.Hotkeys!.Add(new HotkeyBinding { Action = HotkeyAction.Next });
        _settings.Hotkeys!.Add(new HotkeyBinding { Action = HotkeyAction.Previous });
        RebuildHotkeyRows();
        SettingsStore.Save(_settings);
        SetupHotkeys();
    }

    private void DefaultHotkeys_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Replace all hotkeys with the defaults (Ctrl+Alt+1–9 switch to list positions 1–9)?", "Restore default hotkeys", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _settings.Hotkeys = HotkeyBinding.Defaults();
        RebuildHotkeyRows();
        SettingsStore.Save(_settings);
        SetupHotkeys();
        RebuildOrderRows();
    }

    // ---------------- minimize inactive clients ----------------
    private void InstallForegroundHook()
    {
        var foreground = Native.GetForegroundWindow();
        if (_clients.Any(c => c.Handle == foreground)) _lastActiveEve = foreground;
        _foregroundProc = OnForegroundChanged;
        _foregroundHook = Native.SetWinEventHook(Native.EventSystemForeground, Native.EventSystemForeground, 0, _foregroundProc,
            0, 0, Native.WinEventOutOfContext | Native.WinEventSkipOwnProcess);
        UpdateActiveHighlights();
    }

    private void RemoveForegroundHook()
    {
        if (_foregroundHook != 0) { Native.UnhookWinEvent(_foregroundHook); _foregroundHook = 0; }
    }

    // Runs on the UI thread whenever any window becomes the foreground window.
    private void OnForegroundChanged(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == 0 || !_clients.Any(c => c.Handle == hwnd)) return; // only react when an EVE client is activated
        _lastActiveEve = hwnd;
        ClearIntelFor(hwnd);
        UpdateActiveHighlights();
        if (_settings.AutoMinimizeInactive) MinimizeOthers(hwnd);
    }

    // The client you're in (or were in last, while another program has focus) gets the glow.
    private void UpdateActiveHighlights()
    {
        var color = ActiveColor();
        foreach (var preview in _previews.Values)
            preview.SetActiveHighlight(_settings.HighlightActiveClient && preview.Client.Handle == _lastActiveEve, _settings.PulseActiveClient, color);
    }

    // ---------- active-client colour (Clients & alerts tab) ----------
    // Presets avoid the warning colours (red, yellow, purple, orange, cyan, blue) so the glow is never mistaken for one.
    private static readonly (string Name, string Hex)[] ActiveColorPresets =
    {
        ("Green", "#43E08A"), ("Lime", "#A3E635"), ("Mint", "#6EE7B7"), ("Teal", "#14B8A6"),
        ("Indigo", "#818CF8"), ("Pink", "#F472B6"), ("Gold", "#FBBF24"), ("White", "#F1F5F9")
    };
    private bool _activeColorLoading;

    private Color ActiveColor()
    {
        try { return (Color)ColorConverter.ConvertFromString(_settings.ActiveClientColor); }
        catch (Exception) { return AlertStyle.Active; }
    }

    private static string? NormalizeHex(string text)
    {
        var t = text.Trim().TrimStart('#');
        return t.Length == 6 && t.All(Uri.IsHexDigit) ? "#" + t.ToUpperInvariant() : null;
    }

    private void InitActiveColor()
    {
        if (NormalizeHex(_settings.ActiveClientColor) is not { } hex) hex = "#43E08A";
        _settings.ActiveClientColor = hex;
        ShowActiveColor();
        ActiveColorHex.KeyDown += (_, e) => { if (e.Key == Key.Enter) ApplyActiveColorHex(); };
    }

    // Fills the preset list and selects the current colour (adding a "Custom" entry when it isn't a preset).
    private void ShowActiveColor()
    {
        _activeColorLoading = true;
        try
        {
            ActiveColorBox.Items.Clear();
            foreach (var (name, presetHex) in ActiveColorPresets) ActiveColorBox.Items.Add(ColorItem(name, presetHex));
            var current = ActiveColorBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => string.Equals(i.Tag as string, _settings.ActiveClientColor, StringComparison.OrdinalIgnoreCase));
            if (current == null) { current = ColorItem("Custom", _settings.ActiveClientColor); ActiveColorBox.Items.Add(current); }
            ActiveColorBox.SelectedItem = current;
            ActiveColorHex.Text = _settings.ActiveClientColor;
            ActiveColorBox.IsEnabled = ActiveColorHex.IsEnabled = _settings.HighlightActiveClient;
        }
        finally { _activeColorLoading = false; }
    }

    private void ActiveColor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_activeColorLoading || ActiveColorBox.SelectedItem is not ComboBoxItem { Tag: string hex }) return;
        SetActiveColor(hex);
    }

    private void ActiveColorHex_LostFocus(object sender, RoutedEventArgs e) => ApplyActiveColorHex();

    private void ApplyActiveColorHex()
    {
        if (NormalizeHex(ActiveColorHex.Text) is { } hex) SetActiveColor(hex);
        else ActiveColorHex.Text = _settings.ActiveClientColor;   // not a colour: put the current one back
    }

    private void SetActiveColor(string hex)
    {
        if (string.Equals(hex, _settings.ActiveClientColor, StringComparison.OrdinalIgnoreCase)) { ActiveColorHex.Text = hex; return; }
        _settings.ActiveClientColor = hex;
        SettingsStore.Save(_settings);
        ShowActiveColor();
        UpdateActiveHighlights();
    }

    private void ActiveGlow_Click(object sender, RoutedEventArgs e)
    {
        _settings.HighlightActiveClient = ActiveGlowBox.IsChecked == true;
        _settings.PulseActiveClient = ActivePulseBox.IsChecked == true;
        ActivePulseBox.IsEnabled = _settings.HighlightActiveClient;
        ActiveColorBox.IsEnabled = ActiveColorHex.IsEnabled = _settings.HighlightActiveClient;
        SettingsStore.Save(_settings);
        UpdateActiveHighlights();
    }

    private int MinimizeOthers(nint keep)
    {
        int count = 0;
        foreach (var c in _clients)
        {
            if (c.Handle == keep || !Native.IsWindow(c.Handle) || Native.IsIconic(c.Handle)) continue;
            if (_settings.NeverMinimize.Contains(c.DisplayName, StringComparer.OrdinalIgnoreCase)) continue;
            Native.ShowWindowAsync(c.Handle, Native.SwShowMinNoActive); // minimize without changing which window is active
            count++;
        }
        return count;
    }

    private void AutoMinimize_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoMinimizeInactive = AutoMinimizeBox.IsChecked == true;
        SettingsStore.Save(_settings);
        Status.Text = _settings.AutoMinimizeInactive ? "Inactive EVE clients will be minimized when you switch clients." : "Auto-minimize turned off.";
    }

    private void MinimizeNow_Click(object sender, RoutedEventArgs e)
    {
        if (_lastActiveEve == 0 || !_clients.Any(c => c.Handle == _lastActiveEve))
        { MessageBox.Show("Click into the EVE client you want to keep first, then use this button."); return; }
        int count = MinimizeOthers(_lastActiveEve);
        var kept = _clients.First(c => c.Handle == _lastActiveEve).DisplayName;
        Status.Text = $"Minimized {count} client(s); kept {kept}.";
    }

    private void RebuildNeverMinimizePanel()
    {
        NeverMinimizePanel.Children.Clear();
        var names = new SortedSet<string>(KnownCharacters(), StringComparer.OrdinalIgnoreCase);
        foreach (var n in _settings.NeverMinimize) names.Add(n);
        if (names.Count == 0)
        {
            NeverMinimizePanel.Children.Add(new TextBlock { Text = "Log in a character to list it here.", Foreground = Brushes.Gray });
            return;
        }
        foreach (var name in names)
        {
            var box = new CheckBox { Content = name, IsChecked = _settings.NeverMinimize.Contains(name, StringComparer.OrdinalIgnoreCase) };
            box.Click += (_, _) =>
            {
                _settings.NeverMinimize.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (box.IsChecked == true) _settings.NeverMinimize.Add(name);
                SettingsStore.Save(_settings);
                SyncKeepActiveBoxes();
            };
            NeverMinimizePanel.Children.Add(box);
        }
    }
}
