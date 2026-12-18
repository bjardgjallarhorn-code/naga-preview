using System.IO;
using System.Media;
using System.Windows.Media;
using System.Windows.Threading;
using NagaPreview.Models;
namespace NagaPreview.Services;

// v0.14: plays the sound picked for each alert. Built-in sounds are unpacked once into
// %LOCALAPPDATA%\NagaPreview\Sounds and, like custom files, play through WPF's MediaPlayer (Windows Media
// Foundation: WAV, MP3, WMA, AAC/M4A, FLAC), which has a volume control and lets two alerts sound at the
// same time. "Windows:" choices play the system sound at the Windows volume. Must be used on the UI thread.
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

    // Quick checks before asking Windows to open the file. Throws InvalidOperationException with a readable message.
    public static void CheckCustom(string source)
    {
        var info = new FileInfo(source);
        var ext = info.Extension.ToLowerInvariant();
        if (!SoundCatalog.CustomExtensions.Contains(ext))
            throw new InvalidOperationException($"{info.Name} isn't a sound file Naga Preview can play. Use one of: {string.Join(", ", SoundCatalog.CustomExtensions)}.");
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

    // Step 1: copies the picked file into the Sounds folder as pending-<alert>.<ext> (a plain name, so odd
    // characters in the original name can't trip up the player). The current custom sound is untouched.
    public static string StageCustom(string source, string slot)
    {
        CheckCustom(source);
        Directory.CreateDirectory(Folder);
        var pending = Path.Combine(Folder, $"pending-{slot}{Path.GetExtension(source).ToLowerInvariant()}");
        File.Copy(Path.GetFullPath(source), pending, overwrite: true);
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
