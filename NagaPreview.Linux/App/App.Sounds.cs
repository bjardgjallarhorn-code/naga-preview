using NagaPreview.Linux.Platform;
using NagaPreview.Linux.Ui;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// Sounds tab. Each alert that can make a sound gets a row: on/off, which sound (five built-in sounds, the
// desktop's own event sounds, or the user's own file via "Set custom sound…"), volume and a Test button.
internal sealed partial class App
{
    private readonly SoundPlayer _sounds = new();
    private readonly Dictionary<string, SoundRow> _soundRows = new();
    private nint _soundStatus, _soundSave, _allowOtherFormatsBox;

    private sealed class SoundRow
    {
        public nint On, Choice, Volume, VolumeText, Note;
    }

    private nint BuildSoundsTab()
    {
        SoundCatalog.Normalize(_settings.AlertSounds);
        _sounds.AllowOtherFormats = () => _settings.AllowOtherSoundFormats;
        _sounds.Failed += (slot, message) => G.Text(_soundStatus, $"{SoundLabel(slot)}: {message}");
        var page = G.VBox(3);
        G.Add(page, Hint("Pick the sound each alert plays. The five built-in sounds (Sonar ping, Bridge chime, Red alert klaxon, Triple beep, Comms chirp) were made for Naga Preview. " +
                         "The Desktop sounds are your desktop's own event sounds (through canberra-gtk-play when installed). Set custom sound… lets you use your own WAV file: Naga Preview reads it and keeps its own clean copy, " +
                         "cut off after 8 seconds. Other formats (MP3, FLAC, OGG, M4A/AAC, WMA, Opus) are off unless you tick the box below; those are decoded by your desktop's players as they are."));
        foreach (var (slot, label, _) in SoundSlots.All) G.Add(page, BuildSoundRow(slot, label));
        G.Add(page, G.Margin(_allowOtherFormatsBox = G.Check("Also allow other formats (MP3, FLAC, OGG, M4A/AAC, WMA, Opus) for custom sounds", _settings.AllowOtherSoundFormats, AllowOtherFormatsChanged), 0, 8, 0, 0));
        G.Add(page, _soundStatus = Status());
        AfterShow += RefreshSoundRows;
        return page;
    }

    private static string SoundLabel(string slot) => SoundSlots.All.FirstOrDefault(s => s.Key == slot).Label ?? slot;

    private AlertSoundSetting SoundFor(string slot)
    {
        if (!_settings.AlertSounds.TryGetValue(slot, out var setting)) { SoundCatalog.Normalize(_settings.AlertSounds); setting = _settings.AlertSounds[slot]; }
        return setting;
    }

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
        G.SetChecked(_audioWarningsBox, _settings.AudioWarningsEnabled);
        G.SetChecked(_intelAudioBox, _settings.IntelAudio);
        G.SetChecked(_kbAudioBox, _settings.KillboardAudio);
        RefreshSoundRows();
    }

    private nint BuildSoundRow(string slot, string label)
    {
        var row = new SoundRow();
        var panel = G.Margin(G.VBox(2), 0, 8, 0, 4);
        G.Add(panel, G.Label(label, "heading", wrap: false));
        var line = G.Wrap();
        G.Flow(line, row.On = G.Check("Play a sound", false, on => SetSoundEnabled(slot, on)));
        G.Flow(line, G.Width(row.Choice = G.Combo(SoundCatalog.Choices.Select(c => SoundPlayer.Label(c.Id)), -1, index => SoundChoiceChanged(slot, index)), 230));
        var volume = G.HBox(4);
        G.Add(volume, G.Label("Volume", wrap: false));
        G.Add(volume, row.Volume = G.Slider(0, 100, 5, SoundFor(slot).Volume, 130, v =>
        {
            SoundFor(slot).Volume = (int)v;
            G.Text(row.VolumeText, $"{SoundFor(slot).Volume}%");
            if (_soundSave != 0) Loop.Cancel(_soundSave);
            _soundSave = Loop.Once(600, () => { _soundSave = 0; SettingsStore.Save(_settings); });   // saved once the slider settles
        }));
        G.Add(volume, row.VolumeText = G.Width(G.Label("", wrap: false), 42));
        G.Flow(line, volume);
        G.Flow(line, G.Button("▶ Test", () => { G.Text(_soundStatus, $"Testing the {SoundLabel(slot)} sound: {DescribeSound(SoundFor(slot))}."); PlayAlertSound(slot); }, small: true));
        G.Flow(line, G.Button("Set custom sound…", () => PickCustomSound(slot), small: true));
        G.Add(panel, line);
        G.Add(panel, row.Note = Hint(""));
        _soundRows[slot] = row;
        return panel;
    }

    private static string DescribeSound(AlertSoundSetting s) =>
        s.Choice == SoundCatalog.Custom ? $"your file {s.CustomName ?? Path.GetFileName(s.CustomFile ?? "")} at {s.Volume}%"
        : SoundCatalog.IsWindows(s.Choice) ? SoundPlayer.Label(s.Choice)
        : $"{SoundCatalog.Label(s.Choice)} at {s.Volume}%";

    private static bool CustomFileOk(AlertSoundSetting s) => !string.IsNullOrEmpty(s.CustomFile) && File.Exists(s.CustomFile);

    // v0.14.2: a custom MP3/FLAC/OGG/... from an earlier version only plays while other formats are allowed.
    private bool CustomFormatBlocked(AlertSoundSetting s) => s.Choice == SoundCatalog.Custom && CustomFileOk(s) && !SoundCatalog.IsWav(s.CustomFile) && !_settings.AllowOtherSoundFormats;

    private void AllowOtherFormatsChanged(bool on)
    {
        _settings.AllowOtherSoundFormats = on;
        SettingsStore.Save(_settings);
        RefreshSoundRows();
        G.Text(_soundStatus, on
            ? "Other sound formats are allowed. Your desktop's players decode those files directly, so only pick files you trust."
            : "Only WAV files are accepted as custom sounds. Naga Preview rewrites each one as a plain WAV before using it.");
    }

    private void RefreshSoundRows()
    {
        foreach (var (slot, row) in _soundRows)
        {
            var s = SoundFor(slot);
            G.SetChecked(row.On, SoundEnabled(slot));
            var labels = SoundCatalog.Choices.Select(c => c.Id == SoundCatalog.Custom
                ? (s.CustomName != null && CustomFileOk(s) ? $"Custom: {s.CustomName}" : "Custom sound…")
                : SoundPlayer.Label(c.Id)).ToList();
            G.SetComboItems(row.Choice, labels, Array.FindIndex(SoundCatalog.Choices, c => c.Id == s.Choice));
            G.SetSlider(row.Volume, s.Volume);
            G.Text(row.VolumeText, $"{s.Volume}%");
            bool desktop = SoundCatalog.IsWindows(s.Choice);
            G.Enabled(row.Volume, !desktop);
            var note = desktop ? (SoundPlayer.Which("canberra-gtk-play") != null ? "Desktop sounds play at the desktop's event-sound volume. If the desktop has no such sound, or event sounds are off, a built-in sound plays instead." : "canberra-gtk-play isn't installed, so a built-in sound plays instead.")
                : s.Choice == SoundCatalog.Custom && !CustomFileOk(s) ? "The custom sound file is missing, so nothing plays. Use Set custom sound… again."
                : CustomFormatBlocked(s) ? "This custom sound isn't a WAV and other formats are switched off, so nothing plays. Tick \"Also allow other formats\" below, or pick a WAV."
                : "";
            G.Text(row.Note, note);
            G.Visible(row.Note, note.Length > 0);
        }
        if (_allowOtherFormatsBox != 0) G.SetChecked(_allowOtherFormatsBox, _settings.AllowOtherSoundFormats);
    }

    private void SoundChoiceChanged(string slot, int index)
    {
        if (index < 0 || index >= SoundCatalog.Choices.Length) return;
        var id = SoundCatalog.Choices[index].Id;
        var s = SoundFor(slot);
        if (id == SoundCatalog.Custom && !CustomFileOk(s)) { Loop.Post(() => PickCustomSound(slot)); return; }
        s.Choice = id;
        SettingsStore.Save(_settings);
        Loop.Post(RefreshSoundRows);
        G.Text(_soundStatus, $"{SoundLabel(slot)}: {DescribeSound(s)}.");
        PlayAlertSound(slot);   // let the user hear what they picked (a problem playing it replaces the line above)
    }

    // "Set custom sound…": pick a WAV (or, when allowed, another format); a WAV is rewritten as a clean copy, then
    // Naga Preview checks it can be played and keeps its own copy.
    private void PickCustomSound(string slot)
    {
        var source = G.PickFile(_window, $"Choose a sound for: {SoundLabel(slot)}", "Sound files", SoundCatalog.CustomExtensions(_settings.AllowOtherSoundFormats).Select(e => "*" + e));
        if (source == null) { RefreshSoundRows(); return; }
        string pending, stagedNote;
        try { pending = SoundPlayer.StageCustom(source, slot, _settings.AllowOtherSoundFormats, out stagedNote); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        { G.Text(_soundStatus, ex is InvalidOperationException ? ex.Message : "Couldn't copy the sound: " + ex.Message); RefreshSoundRows(); return; }
        if (SoundPlayer.Probe(pending) is { } error)
        {
            SoundPlayer.TryDelete(pending);   // the sound you had before stays as it was
            G.Text(_soundStatus, $"{Path.GetFileName(source)}: {error}");
            RefreshSoundRows();
            return;
        }
        try
        {
            _sounds.Release(slot);
            var copy = SoundPlayer.CommitCustom(pending, slot);
            var s = SoundFor(slot);
            s.Choice = SoundCatalog.Custom;
            s.CustomFile = copy;
            s.CustomName = Path.GetFileName(source);
            SettingsStore.Save(_settings);
            RefreshSoundRows();
            PlayAlertSound(slot);
            G.Text(_soundStatus, $"{SoundLabel(slot)} now plays {s.CustomName}. Naga Preview keeps its own copy, so moving or deleting the original is fine. {(stagedNote.Length > 0 ? stagedNote : $"Sounds longer than {SoundCatalog.MaxCustomLength.TotalSeconds:0} seconds are cut off.")}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            G.Text(_soundStatus, "Couldn't copy the sound: " + ex.Message);
            RefreshSoundRows();
        }
    }
}
