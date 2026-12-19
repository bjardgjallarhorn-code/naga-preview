using System.IO;
using System.Media;
using System.Windows.Media;
using System.Windows.Threading;
using NagaPreview.Models;
namespace NagaPreview.Services;

// v0.14: plays the sound picked for each alert. Built-in sounds are unpacked once into
// %LOCALAPPDATA%\NagaPreview\Sounds and, like custom files, play through WPF's MediaPlayer (Windows Media
// Foundation), which has a volume control and lets two alerts sound at the same time. "Windows:" choices play the
// system sound at the Windows volume. Must be used on the UI thread.
// v0.14.2: a custom WAV is first rewritten by SafeWav as a plain 16-bit WAV of at most 8 seconds. MP3, WMA, M4A/AAC,
// FLAC and OGG/Opus are only accepted (and played) when "Also allow other formats" is ticked on the Sounds tab.
public sealed class AlertSoundPlayer
{
    public static string Folder => Path.Combine(SettingsStore.DataFolder, "Sounds");

    private readonly Dictionary<string, MediaPlayer> _players = new();   // one per alert, so alerts can overlap
    private readonly Dictionary<string, string> _opened = new();         // alert -> file its player has open
    private readonly Dictionary<string, DateTime> _stopAt = new();
    private readonly HashSet<string> _unpacked = new();
    private readonly DispatcherTimer _cutoff = new() { Interval = TimeSpan.FromMilliseconds(250) };

    // Raised when a sound can't be played (the Windows Exclamation sound plays instead): alert key, message.
    public event Action<string, string>? Failed;

    // Whether custom sounds other than WAV may be used (the "Also allow other formats" setting).
    public Func<bool> AllowOtherFormats { get; set; } = () => false;

    public AlertSoundPlayer() => _cutoff.Tick += (_, _) => CutOffLongSounds();

    public void Play(string slot, AlertSoundSetting setting)
    {
        try
        {
            if (SoundCatalog.IsWindows(setting.Choice)) { PlayWindows(setting.Choice); return; }
            var file = setting.Choice == SoundCatalog.Custom ? setting.CustomFile : BuiltInFile(setting.Choice);
            if (string.IsNullOrEmpty(file) || !File.Exists(file))
            {
                Fallback(slot, setting.Choice == SoundCatalog.Custom ? "the custom sound file is missing." : "the sound file is missing.");
                return;
            }
            if (setting.Choice == SoundCatalog.Custom && !SoundCatalog.IsWav(file) && !AllowOtherFormats())
            {
                Fallback(slot, "the custom sound isn't a WAV file, and other formats are switched off on the Sounds tab.");
                return;
            }
            PlayFile(slot, file, setting.Volume / 100.0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or UriFormatException)
        {
            Fallback(slot, ex.Message);
        }
    }

    // Closes an alert's player so its file can be replaced.
    public void Release(string slot)
    {
        if (_players.TryGetValue(slot, out var player)) player.Close();
        _opened.Remove(slot);
        _stopAt.Remove(slot);
    }

    private void PlayFile(string slot, string file, double volume)
    {
        if (!_players.TryGetValue(slot, out var player))
        {
            player = new MediaPlayer();
            player.MediaFailed += (_, e) =>
            {
                _opened.Remove(slot);
                Fallback(slot, "Windows couldn't play it (" + (e.ErrorException?.Message ?? "unknown format") + ").");
            };
            _players[slot] = player;
        }
        player.Volume = Math.Clamp(volume, 0, 1);
        if (_opened.TryGetValue(slot, out var current) && current.Equals(file, StringComparison.OrdinalIgnoreCase))
        {
            player.Stop();                      // already loaded: start again from the beginning
            player.Position = TimeSpan.Zero;
        }
        else
        {
            player.Open(new Uri(Path.GetFullPath(file), UriKind.Absolute));
            _opened[slot] = file;
        }
        player.Play();
        _stopAt[slot] = DateTime.UtcNow + SoundCatalog.MaxCustomLength;
        _cutoff.Start();
    }

    // A whole song picked as an alert sound stops after 8 seconds.
    private void CutOffLongSounds()
    {
        var now = DateTime.UtcNow;
        foreach (var slot in _stopAt.Where(p => p.Value <= now).Select(p => p.Key).ToList())
        {
            if (_players.TryGetValue(slot, out var player)) player.Stop();
            _stopAt.Remove(slot);
        }
        if (_stopAt.Count == 0) _cutoff.Stop();
    }

    private void Fallback(string slot, string message)
    {
        try { SystemSounds.Exclamation.Play(); } catch { }
        Failed?.Invoke(slot, message);
    }

    private static void PlayWindows(string choice)
    {
        var sound = choice switch
        {
            "win:hand" => SystemSounds.Hand,
            "win:asterisk" => SystemSounds.Asterisk,
            "win:question" => SystemSounds.Question,
            "win:beep" => SystemSounds.Beep,
            _ => SystemSounds.Exclamation
        };
        try { sound.Play(); } catch { }
    }

    // Unpacks a built-in sound (embedded in the exe) to the Sounds folder the first time it's needed.
    private string? BuiltInFile(string choice)
    {
        var name = choice["builtin:".Length..];
        var path = Path.Combine(Folder, $"builtin-{name}.wav");
        if (_unpacked.Contains(path)) return path;
        using var stream = typeof(AlertSoundPlayer).Assembly.GetManifestResourceStream($"NagaPreview.Sounds.{name}.wav");
        if (stream == null) return null;
        if (!File.Exists(path) || new FileInfo(path).Length != stream.Length)
        {
            Directory.CreateDirectory(Folder);
            var temp = path + ".tmp";
            using (var file = File.Create(temp)) stream.CopyTo(file);
            File.Move(temp, path, overwrite: true);
        }
        _unpacked.Add(path);
        return path;
    }

    // ---------- custom sounds ----------

    // Quick checks before the file is read. Throws InvalidOperationException with a readable message.
    public static void CheckCustom(string source, bool allowOther)
    {
        var info = new FileInfo(source);
        var ext = info.Extension.ToLowerInvariant();
        if (!SoundCatalog.CustomExtensions(allowOther).Contains(ext))
        {
            var hint = !allowOther && SoundCatalog.OtherExtensions.Contains(ext)
                ? " Convert it to WAV, or tick \"Also allow other formats\" at the bottom of this tab (Windows then decodes it directly)."
                : "";
            throw new InvalidOperationException($"{info.Name} isn't a sound file Naga Preview can use. Use one of: {string.Join(", ", SoundCatalog.CustomExtensions(allowOther))}.{hint}");
        }
        if (!info.Exists) throw new InvalidOperationException($"{info.Name} no longer exists.");
        if (info.Length == 0) throw new InvalidOperationException($"{info.Name} is empty.");
        if (info.Length > SoundCatalog.MaxCustomBytes) throw new InvalidOperationException($"{info.Name} is larger than 20 MB. Pick a short sound clip.");
    }

    // Asks Windows to open the file without playing it: done(null) when it can, done(message) when it can't.
    public static void Probe(string file, Action<string?> done)
    {
        var probe = new MediaPlayer();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        bool finished = false;
        void Finish(string? error)
        {
            if (finished) return;
            finished = true;
            timer.Stop();
            probe.Close();
            done(error);
        }
        probe.MediaOpened += (_, _) => Finish(null);
        probe.MediaFailed += (_, e) => Finish("Windows couldn't play this file (" + (e.ErrorException?.Message ?? "unknown format") + ").");
        timer.Tick += (_, _) => Finish(null);   // no answer in time: let it through, playing falls back if it fails
        timer.Start();
        try { probe.Open(new Uri(Path.GetFullPath(file), UriKind.Absolute)); }
        catch (Exception ex) when (ex is UriFormatException or InvalidOperationException or IOException) { Finish(ex.Message); }
    }

    // Step 1: puts the picked sound into the Sounds folder as pending-<alert>.<ext> (a plain name, so odd characters in
    // the original name can't trip up the player). A WAV is not copied: SafeWav reads it and writes a clean 16-bit WAV of
    // at most 8 seconds, and a file it can't make sense of is refused. Other formats (only when allowed) are copied as they
    // are. The current custom sound is untouched. `note` describes what was done to the file, for the status line.
    public static string StageCustom(string source, string slot, bool allowOther, out string note)
    {
        CheckCustom(source, allowOther);
        Directory.CreateDirectory(Folder);
        var name = Path.GetFileName(source);
        var full = Path.GetFullPath(source);
        note = "";
        if (SoundCatalog.IsWav(full))
        {
            byte[] bytes;
            using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length > SoundCatalog.MaxCustomBytes) throw new InvalidOperationException($"{name} is larger than 20 MB. Pick a short sound clip.");
                bytes = new byte[(int)fs.Length];
                fs.ReadExactly(bytes);
            }
            byte[] clean;
            SafeWav.Info info;
            try { clean = SafeWav.Sanitize(bytes, SoundCatalog.MaxCustomLength, out info); }
            catch (InvalidDataException ex) { throw new InvalidOperationException($"{name} can't be used: {ex.Message}"); }
            var wav = Path.Combine(Folder, $"pending-{slot}.wav");
            File.WriteAllBytes(wav, clean);
            note = $"Saved as a clean {info.SampleRate / 1000.0:0.#} kHz {(info.Channels == 1 ? "mono" : "stereo")} 16-bit WAV" +
                   (info.Trimmed ? $", cut to the first {SoundCatalog.MaxCustomLength.TotalSeconds:0} seconds." : ".");
            return wav;
        }
        var pending = Path.Combine(Folder, $"pending-{slot}{Path.GetExtension(source).ToLowerInvariant()}");
        File.Copy(full, pending, overwrite: true);
        return pending;
    }

    // Step 2, once Windows has opened the pending copy: it becomes custom-<alert>.<ext> and older custom
    // files for that alert are removed. Call Release(slot) first.
    public static string CommitCustom(string pending, string slot)
    {
        var dest = Path.Combine(Folder, $"custom-{slot}{Path.GetExtension(pending).ToLowerInvariant()}");
        File.Move(pending, dest, overwrite: true);
        foreach (var old in Directory.GetFiles(Folder, $"custom-{slot}.*"))
            if (!old.Equals(dest, StringComparison.OrdinalIgnoreCase)) TryDelete(old);
        return dest;
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
