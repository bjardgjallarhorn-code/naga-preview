using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NagaPreview.Models;
using NagaPreview.Services;
using NagaPreview.Windows;
namespace NagaPreview;

// v0.11: Client Order tab. The user's order of characters drives the client list, Arrange previews,
// next/previous and list-position hotkeys. Rows can be dragged or moved with the arrows, and each row
// has the character's own hotkey.
public partial class MainWindow
{
    private static readonly Brush DropLineBrush = FrozenBrush("#3FE0C8");
    private Point _orderDragStart;
    private bool _orderDragArmed;

    private void InitOrder()
    {
        // First run with this version: start from the characters that already have a saved preview spot.
        if (_settings.ClientOrder.Count == 0)
            ClientOrdering.Learn(_settings.ClientOrder, _settings.Positions.Keys
                .Where(k => k.StartsWith("char:", StringComparison.Ordinal)).Select(k => k[5..]));
        MoveWithOrderBox.IsChecked = _settings.MovePreviewsWithOrder;
        RebuildOrderRows();
    }

    // Puts freshly discovered clients in the user's order; new characters join at the end.
    private List<EveClient> OrderClients(List<EveClient> found)
    {
        if (ClientOrdering.Learn(_settings.ClientOrder, found.Where(c => c.IsLoggedIn).Select(c => c.DisplayName)))
            SettingsStore.Save(_settings);
        return ClientOrdering.Sort(found, _settings.ClientOrder);
    }

    private PreviewWindow? PreviewFor(string character) =>
        _previews.Values.FirstOrDefault(p => p.Client.IsLoggedIn && p.Client.DisplayName.Equals(character, StringComparison.OrdinalIgnoreCase));

    // ---------- rows ----------

    private void RebuildOrderRows()
    {
        OrderRows.Children.Clear();
        var online = _clients.Where(c => c.IsLoggedIn).Select(c => c.DisplayName).ToList();   // already in order
        if (_settings.ClientOrder.Count == 0)
            OrderRows.Children.Add(new TextBlock { Text = "Log characters in and they appear here.", Foreground = HintBrush });
        for (int i = 0; i < _settings.ClientOrder.Count; i++) OrderRows.Children.Add(BuildOrderRow(i, online));
        int waiting = _clients.Count(c => !c.IsLoggedIn);
        OrderFooter.Text = waiting > 0 ? $"{waiting} client(s) at character select come after these until they log in." : "";
    }

    private UIElement BuildOrderRow(int index, List<string> online)
    {
        var name = _settings.ClientOrder[index];
        int position = online.FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));   // -1 = not logged in

        var handle = new TextBlock
        {
            Text = "≡", FontSize = 20, Foreground = HintBrush, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 8, 2), ToolTip = "Drag to move"
        };
        var number = new TextBlock
        {
            Text = position >= 0 ? $"{position + 1}." : "–", FontSize = 15, FontWeight = FontWeights.Bold, Width = 34, Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0)
        };
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        title.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.Bold, Margin = new Thickness(0), TextTrimming = TextTrimming.CharacterEllipsis });
        string slotKeys = position >= 0 ? SlotKeysFor(position + 1) : "";
        title.Children.Add(new TextBlock
        {
            Text = position < 0 ? "not logged in" : slotKeys.Length > 0 ? $"position {position + 1}: {slotKeys}" : $"position {position + 1}",
            Foreground = HintBrush, FontSize = 11, Margin = new Thickness(0)
        });

        var keyBox = new TextBox { Width = 130, Margin = new Thickness(3), Padding = new Thickness(4, 2, 4, 2), VerticalAlignment = VerticalAlignment.Center };
        AttachKeyCapture(keyBox, () => CharacterBinding(name), () => CharacterBindingOrNew(name), OrderStatus, removeWhenCleared: true,
            changed: RebuildHotkeyRows);
        var keyPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        keyPanel.Children.Add(new TextBlock { Text = "Own hotkey", Foreground = HintBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 2, 0) });
        keyPanel.Children.Add(keyBox);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(SmallButton("▲", "Move up", index > 0, () => MoveCharacter(name, index - 1)));
        buttons.Children.Add(SmallButton("▼", "Move down", index < _settings.ClientOrder.Count - 1, () => MoveCharacter(name, index + 1)));
        buttons.Children.Add(SmallButton("Top", "Move to the top", index > 0, () => MoveCharacter(name, 0)));
        if (position < 0)
            buttons.Children.Add(SmallButton("Forget", "Take this character off the list (it comes back at the end if it logs in again)", true, () =>
            {
                _settings.ClientOrder.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
                SettingsStore.Save(_settings);
                RebuildOrderRows();
                OrderStatus.Text = $"Removed {name} from the list.";
            }));

        var grid = new Grid();
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var cells = new UIElement[] { handle, number, title, keyPanel, buttons };
        for (int c = 0; c < cells.Length; c++) { Grid.SetColumn(cells[c], c); grid.Children.Add(cells[c]); }

        var row = new Border
        {
            Background = RowBrush, BorderBrush = RowBorderBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(0, 2, 4, 2), Child = grid, AllowDrop = true
        };

        // Drag from the handle or the name.
        void Arm(object _, MouseButtonEventArgs e) { _orderDragStart = e.GetPosition(OrderRows); _orderDragArmed = true; }
        void MaybeDrag(object _, MouseEventArgs e)
        {
            if (!_orderDragArmed || e.LeftButton != MouseButtonState.Pressed) { _orderDragArmed = false; return; }
            var p = e.GetPosition(OrderRows);
            if (Math.Abs(p.Y - _orderDragStart.Y) < SystemParameters.MinimumVerticalDragDistance &&
                Math.Abs(p.X - _orderDragStart.X) < SystemParameters.MinimumHorizontalDragDistance) return;
            _orderDragArmed = false;
            DragDrop.DoDragDrop(row, new DataObject(DataFormats.StringFormat, name), DragDropEffects.Move);
        }
        foreach (var grip in new UIElement[] { handle, number, title })
        {
            grip.MouseLeftButtonDown += Arm;
            grip.MouseMove += MaybeDrag;
        }

        // Drop line above or below this row, depending on which half the mouse is over.
        bool DropAbove(DragEventArgs e) => e.GetPosition(row).Y < row.ActualHeight / 2;
        void ClearLine() { row.BorderBrush = RowBorderBrush; row.BorderThickness = new Thickness(1); }
        row.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.StringFormat) ? DragDropEffects.Move : DragDropEffects.None;
            row.BorderBrush = DropLineBrush;
            row.BorderThickness = DropAbove(e) ? new Thickness(1, 3, 1, 1) : new Thickness(1, 1, 1, 3);
            e.Handled = true;
        };
        row.DragLeave += (_, _) => ClearLine();
        row.Drop += (_, e) =>
        {
            ClearLine();
            if (e.Data.GetData(DataFormats.StringFormat) is not string dragged) return;
            int from = _settings.ClientOrder.FindIndex(n => n.Equals(dragged, StringComparison.OrdinalIgnoreCase));
            if (from < 0) return;
            int to = DropAbove(e) ? index : index + 1;
            if (from < to) to--;   // removing the dragged row shifts the ones below it up
            e.Handled = true;
            // Finish the drag first; rebuilding the rows inside the drop handler would remove the drag source.
            Dispatcher.InvokeAsync(() => MoveCharacter(dragged, to));
        };
        return row;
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
        .Select(h => Describe(h.Modifiers, h.Key)));

    // ---------- moving ----------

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
        OrderStatus.Text = message;
    }

    private void SortOrder_Click(object sender, RoutedEventArgs e)
    {
        var before = _settings.ClientOrder.ToList();
        _settings.ClientOrder.Sort(StringComparer.OrdinalIgnoreCase);
        if (_settings.MovePreviewsWithOrder) SwapPreviewPlaces(before, _settings.ClientOrder);
        AfterOrderChanged("Sorted A–Z.");
    }

    private void MoveWithOrder_Click(object sender, RoutedEventArgs e)
    {
        _settings.MovePreviewsWithOrder = MoveWithOrderBox.IsChecked == true;
        SettingsStore.Save(_settings);
    }
}
