using NagaPreview.Linux.Native;
using NagaPreview.Linux.Ui;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux.Windows;

// Ship profiles: fitted HP and warning thresholds per ship, assigned to characters on the Clients & alerts tab.
internal sealed class ShipProfilesWindow
{
    private readonly Settings _settings;
    private readonly Action _closed;
    private readonly nint _window, _list, _name, _type, _shieldHp, _armorHp, _hullHp, _shieldPct, _armorPct, _hullPct;
    private ShipProfile? _selected;
    private static ShipProfilesWindow? _open;

    public static void Open(nint parent, Settings settings, Action closed)
    {
        if (_open != null) { Gtk.gtk_window_present(_open._window); return; }
        _open = new ShipProfilesWindow(parent, settings, closed);
    }

    private ShipProfilesWindow(nint parent, Settings settings, Action closed)
    {
        _settings = settings; _closed = closed;
        _settings.ShipProfiles ??= new();
        _window = Gtk.gtk_window_new(0);
        Gtk.gtk_window_set_title(_window, "Ship profiles");
        Gtk.gtk_window_set_default_size(_window, 760, 520);
        Gtk.gtk_window_set_transient_for(_window, parent);
        Gtk.gtk_window_set_modal(_window, 1);
        Gtk.gtk_window_set_position(_window, Gtk.WinPosCenterOnParent);
        G.On(_window, "destroy", () => { _open = null; _closed(); });

        var root = G.Margin(G.HBox(12), 14, 14, 14, 14);
        G.Put(_window, root);
        var left = G.VBox(4);
        Gtk.gtk_widget_set_size_request(left, 220, -1);
        _list = G.List(Selected, null);
        var scroll = Gtk.gtk_scrolled_window_new(0, 0);
        Gtk.gtk_scrolled_window_set_policy(scroll, Gtk.PolicyNever, Gtk.PolicyAutomatic);
        G.Put(scroll, _list);
        G.Add(left, scroll, expand: true);
        G.Add(left, G.Button("Add profile", Add));
        G.Add(left, G.Button("Delete selected", Delete));
        G.Add(root, left);

        var form = G.VBox(4);
        G.Add(form, G.Label("Ship profile", "title", wrap: false));
        G.Add(form, G.Label("Profile name", wrap: false)); G.Add(form, _name = G.Entry("", 30));
        G.Add(form, G.Label("Ship type (optional)", wrap: false)); G.Add(form, _type = G.Entry("", 30));
        G.Add(form, G.Heading("Maximum hit points (fitted ship)", 12));
        _shieldHp = G.Entry("", 10); _armorHp = G.Entry("", 10); _hullHp = G.Entry("", 10);
        G.Add(form, Row(("Shield HP", _shieldHp), ("Armor HP", _armorHp), ("Hull HP", _hullHp)));
        G.Add(form, G.Heading("Warn at or below (%)", 12));
        _shieldPct = G.Entry("", 6); _armorPct = G.Entry("", 6); _hullPct = G.Entry("", 6);
        G.Add(form, Row(("Shield %", _shieldPct), ("Armor %", _armorPct), ("Hull %", _hullPct)));
        G.Add(form, G.Margin(G.Label("Values are saved locally. HP values are used when an external feed supplies current HP; otherwise the feed's percentages are used.", "warn"), 0, 12, 0, 12));
        var save = G.Button("Save profile", Save);
        Gtk.gtk_widget_set_halign(save, Gtk.AlignStart);
        G.Add(form, save);
        G.Add(root, G.Scrolled(form), expand: true);
        Reload();
        Gtk.gtk_widget_show_all(_window);
    }

    private static nint Row(params (string Label, nint Entry)[] fields)
    {
        var row = G.HBox(12);
        foreach (var (label, entry) in fields)
        {
            var cell = G.VBox(2);
            G.Add(cell, G.Label(label, wrap: false));
            G.Add(cell, entry);
            G.Add(row, cell, expand: true);
        }
        return row;
    }

    private void Reload(string? selectId = null)
    {
        G.SetListItems(_list, _settings.ShipProfiles.Select(p => p.Name).ToList(), -1);
        var pick = _settings.ShipProfiles.FindIndex(p => p.Id == selectId);
        if (pick < 0 && _settings.ShipProfiles.Count > 0) pick = 0;
        G.SetListItems(_list, _settings.ShipProfiles.Select(p => p.Name).ToList(), pick);
        Selected(pick);
    }

    private void Selected(int index)
    {
        _selected = index >= 0 && index < _settings.ShipProfiles.Count ? _settings.ShipProfiles[index] : null;
        if (_selected == null) return;
        G.SetEntry(_name, _selected.Name); G.SetEntry(_type, _selected.ShipType);
        G.SetEntry(_shieldHp, _selected.ShieldHp.ToString()); G.SetEntry(_armorHp, _selected.ArmorHp.ToString()); G.SetEntry(_hullHp, _selected.HullHp.ToString());
        G.SetEntry(_shieldPct, _selected.ShieldThreshold.ToString()); G.SetEntry(_armorPct, _selected.ArmorThreshold.ToString()); G.SetEntry(_hullPct, _selected.HullThreshold.ToString());
    }

    private void Add()
    {
        var profile = new ShipProfile { Name = "New ship " + (_settings.ShipProfiles.Count + 1) };
        _settings.ShipProfiles.Add(profile);
        Reload(profile.Id);
    }

    private void Delete()
    {
        if (_selected == null) return;
        var id = _selected.Id;
        _settings.ShipProfiles.Remove(_selected);
        foreach (var key in _settings.CharacterShipProfiles.Where(x => x.Value == id).Select(x => x.Key).ToArray()) _settings.CharacterShipProfiles.Remove(key);
        Reload();
    }

    private void Save()
    {
        if (_selected == null) { G.Info(_window, "Add or select a profile first."); return; }
        var name = G.EntryText(_name); var type = G.EntryText(_type);
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || type.Length > 100 ||
            !ValidHp(G.EntryText(_shieldHp), out var shield) || !ValidHp(G.EntryText(_armorHp), out var armor) || !ValidHp(G.EntryText(_hullHp), out var hull) ||
            !ValidPct(G.EntryText(_shieldPct), out var sp) || !ValidPct(G.EntryText(_armorPct), out var ap) || !ValidPct(G.EntryText(_hullPct), out var hp))
        { G.Info(_window, "Enter a profile name, positive HP values, and thresholds from 0 to 100."); return; }
        _selected.Name = name.Trim(); _selected.ShipType = type.Trim();
        _selected.ShieldHp = shield; _selected.ArmorHp = armor; _selected.HullHp = hull;
        _selected.ShieldThreshold = sp; _selected.ArmorThreshold = ap; _selected.HullThreshold = hp;
        Reload(_selected.Id);
        SettingsStore.Save(_settings);
    }

    private static bool ValidHp(string s, out double value) => double.TryParse(s, out value) && double.IsFinite(value) && value > 0 && value <= 1_000_000_000;
    private static bool ValidPct(string s, out int value) => int.TryParse(s, out value) && value is >= 0 and <= 100;
}
