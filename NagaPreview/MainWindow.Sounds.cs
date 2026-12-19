using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NagaPreview.Models;
using NagaPreview.Services;
namespace NagaPreview;

// v0.14: Sounds tab. Each alert that can make a sound gets a row: on/off, which sound (five built-in sounds,
// the Windows sounds, or the user's own file via "Set custom sound…"), volume and a Test button.
public partial class MainWindow
{
    private readonly AlertSoundPlayer _sounds = new();
    private readonly Dictionary<string, SoundRow> _soundRows = new();
    private readonly DispatcherTimer _soundSave = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private bool _soundUiBusy;

    private sealed class SoundRow
    {
        public CheckBox On = null!;
        public ComboBox Choice = null!;
        public Slider Volume = null!;
        public TextBlock VolumeText = null!;
        public TextBlock Note = null!;
    }

    private void InitSounds()
    {
        SoundCatalog.Normalize(_settings.AlertSounds);
        _sounds.AllowOtherFormats = () => _settings.AllowOtherSoundFormats;
        AllowOtherFormatsBox.IsChecked = _settings.AllowOtherSoundFormats;
        _sounds.Failed += (slot, message) => SoundStatus.Text = $"{SoundLabel(slot)}: {message} The Windows Exclamation sound played instead.";
        _soundSave.Tick += (_, _) => { _soundSave.Stop(); SettingsStore.Save(_settings); };
        SoundRows.Children.Clear();
        _soundRows.Clear();
        foreach (var (slot, label, _) in SoundSlots.All) SoundRows.Children.Add(BuildSoundRow(slot, label));
        RefreshSoundRows();
    }

    private static string SoundLabel(string slot) => SoundSlots.All.FirstOrDefault(s => s.Key == slot).Label ?? slot;

    private AlertSoundSetting SoundFor(string slot)
    {
        if (!_settings.AlertSounds.TryGetValue(slot, out var setting)) { SoundCatalog.Normalize(_settings.AlertSounds); setting = _settings.AlertSounds[slot]; }
        return setting;
    }

    // Every alert sound goes through here (callers check the alert's own on/off setting and repeat limit).
    private void PlayAlertSound(string slot) => _sounds.Play(slot, SoundFor(slot));

    private bool SoundEnabled(string slot) => slot switch
    {
        SoundSlots.Tank => _settings.AudioWarningsEnabled,
        SoundSlots.Intel => _settings.IntelAudio,
        SoundSlots.Killboard => _settings.KillboardAudio,
        _ => false
    };

    private void SetSoundEnabled(string slot, bool on)
    {
        switch (slot)
        {
            case SoundSlots.Tank: _settings.AudioWarningsEnabled = on; break;
            case SoundSlots.Intel: _settings.IntelAudio = on; break;
            case SoundSlots.Killboard: _settings.KillboardAudio = on; break;
        }
        SettingsStore.Save(_settings);
        SyncSoundToggles();
    }

    // The same on/off settings also have checkboxes on the Clients, Intel and Killboard sections.
    private void SyncSoundToggles()
    {
        AudioWarningsBox.IsChecked = _settings.AudioWarningsEnabled;
        IntelAudioBox.IsChecked = _settings.IntelAudio;
        KbAudioBox.IsChecked = _settings.KillboardAudio;
        RefreshSoundRows();
    }

    private UIElement BuildSoundRow(string slot, string label)
    {
        var row = new SoundRow();
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.Bold, Margin = new Thickness(3, 0, 3, 2) });
        var line = new WrapPanel();
        row.On = new CheckBox { Content = "Play a sound", VerticalAlignment = VerticalAlignment.Center, MinWidth = 108 };
        row.On.Click += (_, _) => SetSoundEnabled(slot, row.On.IsChecked == true);
        row.Choice = new ComboBox { Width = 230, Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
        foreach (var (id, text) in SoundCatalog.Choices) row.Choice.Items.Add(new ComboBoxItem { Content = text, Tag = id });
        row.Choice.SelectionChanged += (_, _) => SoundChoice_Changed(slot);
        line.Children.Add(row.On);
        line.Children.Add(row.Choice);
        line.Children.Add(new TextBlock { Text = "Volume", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) });
        row.Volume = new Slider { Width = 130, Minimum = 0, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        row.VolumeText = new TextBlock { Width = 42, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
        row.Volume.ValueChanged += (_, _) =>
        {
            if (_soundUiBusy) return;
            SoundFor(slot).Volume = (int)Math.Round(row.Volume.Value);
            row.VolumeText.Text = $"{SoundFor(slot).Volume}%";
            _soundSave.Stop(); _soundSave.Start();   // saved once the slider settles
        };
        line.Children.Add(row.Volume);
        line.Children.Add(row.VolumeText);
        var test = new Button { Content = "▶ Test", Padding = new Thickness(8, 2, 8, 2) };
        test.Click += (_, _) => { PlayAlertSound(slot); SoundStatus.Text = $"Played the {SoundLabel(slot)} sound: {DescribeSound(SoundFor(slot))}."; };
        var custom = new Button { Content = "Set custom sound…", Padding = new Thickness(8, 2, 8, 2) };
        custom.Click += (_, _) => PickCustomSound(slot);
        line.Children.Add(test);
        line.Children.Add(custom);
        panel.Children.Add(line);
        row.Note = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xA7, 0xB6, 0xC6)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 0, 3, 0) };
        panel.Children.Add(row.Note);
        _soundRows[slot] = row;
        return panel;
    }

    private static string DescribeSound(AlertSoundSetting s) =>
        s.Choice == SoundCatalog.Custom ? $"your file {s.CustomName ?? Path.GetFileName(s.CustomFile ?? "")} at {s.Volume}%"
        : SoundCatalog.IsWindows(s.Choice) ? SoundCatalog.Label(s.Choice)
        : $"{SoundCatalog.Label(s.Choice)} at {s.Volume}%";

    private bool CustomFileOk(AlertSoundSetting s) => !string.IsNullOrEmpty(s.CustomFile) && File.Exists(s.CustomFile);

    // v0.14.2: a custom MP3/WMA/M4A/FLAC/OGG from an earlier version only plays while other formats are allowed.
    private bool CustomFormatBlocked(AlertSoundSetting s) => s.Choice == SoundCatalog.Custom && CustomFileOk(s) && !SoundCatalog.IsWav(s.CustomFile) && !_settings.AllowOtherSoundFormats;

    private void AllowOtherFormats_Click(object sender, RoutedEventArgs e)
    {
        _settings.AllowOtherSoundFormats = AllowOtherFormatsBox.IsChecked == true;
        SettingsStore.Save(_settings);
        RefreshSoundRows();
        SoundStatus.Text = _settings.AllowOtherSoundFormats
            ? "Other sound formats are allowed. Windows decodes those files directly, so only pick files you trust."
            : "Only WAV files are accepted as custom sounds. Naga Preview rewrites each one as a plain WAV before using it.";
    }

    private void RefreshSoundRows()
    {
        _soundUiBusy = true;
        try
        {
            foreach (var (slot, row) in _soundRows)
            {
                var s = SoundFor(slot);
                row.On.IsChecked = SoundEnabled(slot);
                foreach (ComboBoxItem item in row.Choice.Items)
                {
                    var tag = item.Tag as string;
                    if (tag == SoundCatalog.Custom)
                        item.Content = s.CustomName != null && CustomFileOk(s) ? $"Custom: {s.CustomName}" : "Custom sound…";
                    if (tag == s.Choice) row.Choice.SelectedItem = item;
                }
                row.Volume.Value = s.Volume;
                row.VolumeText.Text = $"{s.Volume}%";
                bool windows = SoundCatalog.IsWindows(s.Choice);
                row.Volume.IsEnabled = !windows;
                row.VolumeText.Opacity = windows ? 0.5 : 1;
                row.Note.Text = windows ? "Windows sounds play at the Windows volume."
                    : s.Choice == SoundCatalog.Custom && !CustomFileOk(s) ? "The custom sound file is missing, so the Windows Exclamation sound plays instead. Use Set custom sound… again."
                    : CustomFormatBlocked(s) ? "This custom sound isn't a WAV and other formats are switched off, so the Windows Exclamation sound plays instead. Tick \"Also allow other formats\" below, or pick a WAV."
                    : "";
                row.Note.Visibility = row.Note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        finally { _soundUiBusy = false; }
    }

    private void SoundChoice_Changed(string slot)
    {
        if (_soundUiBusy || !_soundRows.TryGetValue(slot, out var row)) return;
        if ((row.Choice.SelectedItem as ComboBoxItem)?.Tag is not string id) return;
        var s = SoundFor(slot);
        if (id == SoundCatalog.Custom && !CustomFileOk(s)) { PickCustomSound(slot); return; }
        s.Choice = id;
        SettingsStore.Save(_settings);
        RefreshSoundRows();
        PlayAlertSound(slot);   // let the user hear what they picked
        SoundStatus.Text = $"{SoundLabel(slot)}: {DescribeSound(s)}.";
    }

    // "Set custom sound…": pick a WAV (or, when allowed, another format); Naga Preview rewrites a WAV as a clean copy,
    // checks that Windows can play it and keeps its own copy.
    private void PickCustomSound(string slot)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Choose a sound for: {SoundLabel(slot)}",
            Filter = "Sound files|" + string.Join(";", SoundCatalog.CustomExtensions(_settings.AllowOtherSoundFormats).Select(e => "*" + e)) + "|All files|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) { RefreshSoundRows(); return; }
        var source = dialog.FileName;
        string pending, stagedNote;
        try { pending = AlertSoundPlayer.StageCustom(source, slot, _settings.AllowOtherSoundFormats, out stagedNote); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        { SoundStatus.Text = ex is InvalidOperationException ? ex.Message : "Couldn't copy the sound: " + ex.Message; RefreshSoundRows(); return; }
        SoundStatus.Text = $"Checking that Windows can play {Path.GetFileName(source)}…";
        AlertSoundPlayer.Probe(pending, error =>
        {
            if (error != null)
            {
                AlertSoundPlayer.TryDelete(pending);   // the sound you had before stays as it was
                SoundStatus.Text = $"{Path.GetFileName(source)}: {error}";
                RefreshSoundRows();
                return;
            }
            try
            {
                _sounds.Release(slot);
                var copy = AlertSoundPlayer.CommitCustom(pending, slot);
                var s = SoundFor(slot);
                s.Choice = SoundCatalog.Custom;
                s.CustomFile = copy;
                s.CustomName = Path.GetFileName(source);
                SettingsStore.Save(_settings);
                RefreshSoundRows();
                PlayAlertSound(slot);
                SoundStatus.Text = $"{SoundLabel(slot)} now plays {s.CustomName}. Naga Preview keeps its own copy, so moving or deleting the original is fine. {(stagedNote.Length > 0 ? stagedNote : $"Sounds longer than {SoundCatalog.MaxCustomLength.TotalSeconds:0} seconds are cut off.")}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                SoundStatus.Text = "Couldn't copy the sound: " + ex.Message;
                RefreshSoundRows();
            }
        });
    }
}
