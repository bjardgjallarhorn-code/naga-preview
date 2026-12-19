using NagaPreview.Linux.Native;
using NagaPreview.Linux.Platform;
using NagaPreview.Linux.Ui;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// Client Order tab. The user's order of characters drives the client list, Arrange previews, next/previous and
// list-position hotkeys. Rows can be dragged by their handle or name, or moved with the arrows, and each row has
// the character's own hotkey.
internal sealed partial class App
{
    private nint _orderRows, _orderFooter, _orderStatus, _moveWithOrderBox;
    private readonly List<nint> _orderRowWidgets = new();
    private int _dragFrom = -1, _dropTarget = -1;
    private bool _dropAbove, _dragging;
    private double _dragStartY;

    private nint BuildOrderTab()
    {
        // First run with this version: start from the characters that already have a saved preview spot.
        if (_settings.ClientOrder.Count == 0)
            ClientOrdering.Learn(_settings.ClientOrder, _settings.Positions.Keys
                .Where(k => k.StartsWith("char:", StringComparison.Ordinal)).Select(k => k[5..]));
        var page = G.VBox(3);
        G.Add(page, G.Heading("Client order", 0));
        G.Add(page, Hint("Drag a character by its ≡ handle or its name, or use the arrows. The order sets the client list, Arrange previews, the Next / Previous hotkeys and the list-position hotkeys (position 1 = the first logged-in character here, and so on; there's no limit on how many). A character's own hotkey always switches to that character, wherever it sits in the order."));
        var top = G.Wrap();
        G.Flow(top, _moveWithOrderBox = G.Check("Previews swap places when the order changes", _settings.MovePreviewsWithOrder, on =>
        {
            _settings.MovePreviewsWithOrder = on;
            SettingsStore.Save(_settings);
        }));
        G.Flow(top, G.Button("Arrange previews in this order", Arrange));
        G.Flow(top, G.Button("Sort A–Z", SortOrder));
        G.Add(page, G.Margin(top, 0, 6, 0, 4));
        _orderRows = G.VBox(4);
        G.Add(page, _orderRows);
        G.Add(page, _orderFooter = Hint(""));
        G.Add(page, _orderStatus = Status());
        AfterShow += RebuildOrderRows;
        return page;
    }

    // Puts freshly discovered clients in the user's order; new characters join at the end.
    private List<EveClient> OrderClients(List<EveClient> found)
    {
        if (ClientOrdering.Learn(_settings.ClientOrder, found.Where(c => c.IsLoggedIn).Select(c => c.DisplayName)))
            SettingsStore.Save(_settings);
        return ClientOrdering.Sort(found, _settings.ClientOrder);
    }

    private Windows.PreviewWindow? PreviewFor(string character) =>
        _previews.Values.FirstOrDefault(p => p.Client.IsLoggedIn && p.Client.DisplayName.Equals(character, StringComparison.OrdinalIgnoreCase));

    private void RebuildOrderRows()
    {
        if (_orderRows == 0) return;
        G.Clear(_orderRows);
        _orderRowWidgets.Clear();
        var online = _clients.Where(c => c.IsLoggedIn).Select(c => c.DisplayName).ToList();   // already in order
        if (_settings.ClientOrder.Count == 0) G.Add(_orderRows, Hint("Log characters in and they appear here."));
        for (int i = 0; i < _settings.ClientOrder.Count; i++)
        {
            var row = BuildOrderRow(i, online);
            _orderRowWidgets.Add(row);
            G.Add(_orderRows, row);
        }
        Gtk.gtk_widget_show_all(_orderRows);
        int waiting = _clients.Count(c => !c.IsLoggedIn);
        G.Text(_orderFooter, waiting > 0 ? $"{waiting} client(s) at character select come after these until they log in." : "");
    }

    private unsafe nint BuildOrderRow(int index, List<string> online)
    {
        var name = _settings.ClientOrder[index];
        int position = online.FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));   // -1 = not logged in

        var grip = Gtk.gtk_event_box_new();
        Gtk.gtk_widget_add_events(grip, Gtk.ButtonPressMask | Gtk.ButtonReleaseMask | Gtk.PointerMotionMask | Gtk.Button1MotionMask);
        G.Tip(grip, "Drag to move");
        var gripRow = G.HBox(6);
        G.Add(gripRow, G.Margin(G.Label("≡", "handle", wrap: false), 4, 0, 6, 2));
        G.Add(gripRow, G.Width(G.Label(position >= 0 ? $"{position + 1}." : "–", "number", wrap: false), 34));
        var title = G.VBox(0);
        Gtk.gtk_widget_set_valign(title, Gtk.AlignCenter);
        G.Add(title, G.Label(name, "heading", wrap: false));
        string slotKeys = position >= 0 ? SlotKeysFor(position + 1) : "";
        G.Add(title, G.Label(position < 0 ? "not logged in" : slotKeys.Length > 0 ? $"position {position + 1}: {slotKeys}" : $"position {position + 1}", "hint small", wrap: false));
        G.Add(gripRow, title, expand: true);
        G.Put(grip, gripRow);

        G.OnEvent(grip, "button-press-event", ev =>
        {
            var b = (Gtk.GdkEventButton*)ev;
            if (b->button != 1) return false;
            _dragFrom = index; _dragging = false; _dragStartY = b->y_root;
            return true;
        });
        G.OnEvent(grip, "motion-notify-event", ev =>
        {
            if (_dragFrom != index) return false;
            var m = (Gtk.GdkEventButton*)ev;   // x, y, state and roots sit at the same offsets in a motion event
            if (!_dragging && Math.Abs(m->y_root - _dragStartY) < 5) return true;
            _dragging = true;
            Gtk.gtk_widget_translate_coordinates(grip, _orderRows, (int)m->x, (int)m->y, out _, out int y);
            ShowDropLine(y);
            return true;
        });
        G.OnEvent(grip, "button-release-event", _ =>
        {
            if (_dragFrom != index) return false;
            bool dragged = _dragging;
            int from = _dragFrom, target = _dropTarget;
            bool above = _dropAbove;
            ClearDropLine();
            _dragFrom = -1; _dragging = false;
            if (!dragged || target < 0) return true;
            int to = above ? target : target + 1;
            if (from < to) to--;   // removing the dragged row shifts the ones below it up
            var dragged0 = _settings.ClientOrder[from];
            Loop.Post(() => MoveCharacter(dragged0, to));   // finish the drag before the rows are rebuilt
            return true;
        });

        var keyPanel = G.HBox(2);
        G.Add(keyPanel, G.Margin(G.Label("Own hotkey", "hint", wrap: false), 6, 0, 2, 0));
        G.Add(keyPanel, G.Width(KeyCaptureBox(() => CharacterBinding(name), () => CharacterBindingOrNew(name), () => _orderStatus,
            removeWhenCleared: true, changed: RebuildHotkeyRows), 130));

        var buttons = G.HBox(2);
        void Small(string text, string tip, bool enabled, Action click)
        {
            var b = G.Button(text, click, tip, small: true);
            G.Enabled(b, enabled);
            G.Add(buttons, b);
        }
        Small("▲", "Move up", index > 0, () => Loop.Post(() => MoveCharacter(name, index - 1)));
        Small("▼", "Move down", index < _settings.ClientOrder.Count - 1, () => Loop.Post(() => MoveCharacter(name, index + 1)));
        Small("Top", "Move to the top", index > 0, () => Loop.Post(() => MoveCharacter(name, 0)));
        if (position < 0)
            Small("Forget", "Take this character off the list (it comes back at the end if it logs in again)", true, () =>
            {
                _settings.ClientOrder.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
                SettingsStore.Save(_settings);
                Loop.Post(RebuildOrderRows);
                G.Text(_orderStatus, $"Removed {name} from the list.");
            });

        var line = G.HBox(4);
        G.Add(line, grip, expand: true);
        Gtk.gtk_widget_set_valign(keyPanel, Gtk.AlignCenter);
        Gtk.gtk_widget_set_valign(buttons, Gtk.AlignCenter);
        G.Add(line, keyPanel);
        G.Add(line, buttons);
        return G.Card(line);
    }

    private void ShowDropLine(int y)
    {
        ClearDropLine();
        for (int i = 0; i < _orderRowWidgets.Count; i++)
        {
            var row = _orderRowWidgets[i];
            Gtk.gtk_widget_translate_coordinates(row, _orderRows, 0, 0, out _, out int top);
            int height = Gtk.gtk_widget_get_allocated_height(row);
            bool last = i == _orderRowWidgets.Count - 1;
            if (y < top + height + 2 || last)
            {
                _dropTarget = i;
                _dropAbove = y < top + height / 2;
                G.Css(row, _dropAbove ? "drop-above" : "drop-below");
                return;
            }
        }
    }

    private void ClearDropLine()
    {
        foreach (var row in _orderRowWidgets) { G.Uncss(row, "drop-above"); G.Uncss(row, "drop-below"); }
        _dropTarget = -1;
    }

    private HotkeyBinding? CharacterBinding(string name) => _settings.Hotkeys!.FirstOrDefault(h =>
        h.Action == HotkeyAction.Character && h.Target.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));

    private HotkeyBinding CharacterBindingOrNew(string name)
    {
        var binding = CharacterBinding(name);
        if (binding != null) return binding;
        binding = new HotkeyBinding { Action = HotkeyAction.Character, Target = name };
        _settings.Hotkeys!.Add(binding);
        return binding;
    }

    private string SlotKeysFor(int position) => string.Join(", ", _settings.Hotkeys!
        .Where(h => h.Action == HotkeyAction.Slot && h.Key != 0 && int.TryParse(h.Target, out var n) && n == position)
        .Select(h => Keys.Describe(h.Modifiers, h.Key)));

    private void MoveCharacter(string name, int newIndex)
    {
        var before = _settings.ClientOrder.ToList();
        if (!ClientOrdering.Move(_settings.ClientOrder, name, newIndex)) return;
        if (_settings.MovePreviewsWithOrder) SwapPreviewPlaces(before, _settings.ClientOrder);
        int at = _settings.ClientOrder.FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        AfterOrderChanged($"Moved {name} to place {at + 1}.");
    }

    // Previews trade places so the layout keeps its shape: the k-th character now sits where the k-th sat before.
    private void SwapPreviewPlaces(List<string> oldOrder, List<string> newOrder)
    {
        var places = new Dictionary<string, WindowPlacement>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in oldOrder)
        {
            if (PreviewFor(name) is { } preview) places[name] = new WindowPlacement { Left = preview.Left, Top = preview.Top };
            else if (_settings.Positions.TryGetValue("char:" + name, out var saved)) places[name] = saved;
        }
        foreach (var (name, place) in ClientOrdering.Reassign(oldOrder, newOrder, places))
        {
            _settings.Positions["char:" + name] = new WindowPlacement { Left = place.Left, Top = place.Top };
            if (PreviewFor(name) is { } preview) { preview.Left = place.Left; preview.Top = place.Top; }
        }
    }

    private void AfterOrderChanged(string message)
    {
        SettingsStore.Save(_settings);
        _clients = ClientOrdering.Sort(_clients, _settings.ClientOrder);
        RebuildClientList();
        RebuildOrderRows();
        RefreshHotkeyHints();
        G.Text(_orderStatus, message);
    }

    private void SortOrder()
    {
        var before = _settings.ClientOrder.ToList();
        _settings.ClientOrder.Sort(StringComparer.OrdinalIgnoreCase);
        if (_settings.MovePreviewsWithOrder) SwapPreviewPlaces(before, _settings.ClientOrder);
        AfterOrderChanged("Sorted A–Z.");
    }
}
