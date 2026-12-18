using System.Windows;
using System.Windows.Controls;
using NagaPreview.Models;

namespace NagaPreview.Windows;
public partial class ShipProfilesWindow : Window
{
    private readonly Settings _settings;
    private ShipProfile? _selected;
    public ShipProfilesWindow(Settings settings)
    {
        InitializeComponent();
        _settings = settings;
        _settings.ShipProfiles ??= new();
        Reload();
    }
    private void Reload(string? selectId = null)
    {
        ProfilesList.ItemsSource = null;
        ProfilesList.ItemsSource = _settings.ShipProfiles;
        ProfilesList.SelectedItem = _settings.ShipProfiles.FirstOrDefault(p => p.Id == selectId) ?? _settings.ShipProfiles.FirstOrDefault();
    }
    private void ProfilesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selected = ProfilesList.SelectedItem as ShipProfile;
        if (_selected == null) return;
        NameBox.Text = _selected.Name; TypeBox.Text = _selected.ShipType;
        ShieldHpBox.Text = _selected.ShieldHp.ToString(); ArmorHpBox.Text = _selected.ArmorHp.ToString(); HullHpBox.Text = _selected.HullHp.ToString();
        ShieldPctBox.Text = _selected.ShieldThreshold.ToString(); ArmorPctBox.Text = _selected.ArmorThreshold.ToString(); HullPctBox.Text = _selected.HullThreshold.ToString();
    }
    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var profile = new ShipProfile { Name = "New ship " + (_settings.ShipProfiles.Count + 1) };
        _settings.ShipProfiles.Add(profile);
        Reload(profile.Id);
    }
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        var id = _selected.Id;
        _settings.ShipProfiles.Remove(_selected);
        foreach (var key in _settings.CharacterShipProfiles.Where(x => x.Value == id).Select(x => x.Key).ToArray()) _settings.CharacterShipProfiles.Remove(key);
        Reload();
    }
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) { MessageBox.Show("Add or select a profile first."); return; }
        if (string.IsNullOrWhiteSpace(NameBox.Text) || NameBox.Text.Length > 100 || TypeBox.Text.Length > 100 ||
            !ValidHp(ShieldHpBox.Text, out var shield) || !ValidHp(ArmorHpBox.Text, out var armor) || !ValidHp(HullHpBox.Text, out var hull) ||
            !ValidPct(ShieldPctBox.Text, out var sp) || !ValidPct(ArmorPctBox.Text, out var ap) || !ValidPct(HullPctBox.Text, out var hp))
        { MessageBox.Show("Enter a profile name, positive HP values, and thresholds from 0 to 100."); return; }
        _selected.Name = NameBox.Text.Trim(); _selected.ShipType = TypeBox.Text.Trim();
        _selected.ShieldHp = shield; _selected.ArmorHp = armor; _selected.HullHp = hull;
        _selected.ShieldThreshold = sp; _selected.ArmorThreshold = ap; _selected.HullThreshold = hp;
        Reload(_selected.Id);
        NagaPreview.Services.SettingsStore.Save(_settings);
    }
    private static bool ValidHp(string s, out double value) => double.TryParse(s, out value) && double.IsFinite(value) && value > 0 && value <= 1_000_000_000;
    private static bool ValidPct(string s, out int value) => int.TryParse(s, out value) && value is >= 0 and <= 100;
}
