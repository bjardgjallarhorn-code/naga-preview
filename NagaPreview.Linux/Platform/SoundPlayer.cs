using System.Diagnostics;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux.Platform;

// Plays alert sounds through whatever player the desktop has: pw-play (PipeWire), paplay (PulseAudio), mpv,
// ffplay, gst-play-1.0 or aplay. Built-in sounds are unpacked once into ~/.local/share/NagaPreview/Sounds.
// The "Windows" sound choices (shared settings) play the desktop's own event sounds through canberra-gtk-play
// when it is installed, otherwise a built-in sound. Anything longer than 8 seconds is cut off.
// v0.14.3: canberra-gtk-play often can't play the sound (no sound theme installed, event sounds switched off, as on many
// KDE and minimal installs). It then exits with an error; the built-in sound plays instead and the Sounds tab says why.
// v0.14.2 (as on Windows): a custom WAV is rewritten by SafeWav as a plain 16-bit WAV of at most 8 seconds before it is
// used. MP3, WMA, M4A/AAC, FLAC and OGG/Opus are only accepted (and played) while "Also allow other formats" is ticked,
// because those go straight to the desktop's decoders (mpv, ffmpeg, GStreamer).
internal sealed class SoundPlayer
{
    public static string Folder => Path.Combine(SettingsStore.DataFolder, "Sounds");

    private static readonly string[] SndfileFormats = { ".wav", ".flac", ".ogg", ".opus" };
    private readonly Dictionary<string, Process> _playing = new();
    private readonly HashSet<string> _unpacked = new();

    public event Action<string, string>? Failed;

    // Whether custom sounds other than WAV may be used (the "Also allow other formats" setting).
    public Func<bool> AllowOtherFormats { get; set; } = () => false;

    // What the Windows sound choices are called here, and what plays them.
    public static string Label(string id) => id switch
    {
        "win:exclamation" => "Desktop sound: Warning",
        "win:hand" => "Desktop sound: Critical alert",   // was "Desktop: Error", which read like a fault
        "win:asterisk" => "Desktop sound: Information",
        "win:question" => "Desktop sound: Question",
        "win:beep" => "Desktop sound: Bell",
        _ => SoundCatalog.Label(id)
    };

    private static (string EventId, string Fallback) DesktopSound(string id) => id switch
    {
        "win:hand" => ("dialog-error", "klaxon"),
        "win:asterisk" => ("dialog-information", "chime"),
        "win:question" => ("dialog-question", "chirp"),
        "win:beep" => ("bell", "ping"),
        _ => ("dialog-warning", "beeps")
    };

    public void Play(string slot, AlertSoundSetting setting)
    {
        try
        {
            if (SoundCatalog.IsWindows(setting.Choice))
            {
                var (eventId, fallback) = DesktopSound(setting.Choice);
                if (Which("canberra-gtk-play") is { } canberra &&
                    Start(slot, canberra, new[] { "-i", eventId }, onError: why => PlayBuiltInInstead(slot, fallback,
                        $"the desktop couldn't play its \"{eventId}\" sound ({why}), so the {SoundCatalog.Label("builtin:" + fallback)} played instead."))) return;
                PlayBuiltInInstead(slot, fallback, null);
                return;
            }
            var path = setting.Choice == SoundCatalog.Custom ? setting.CustomFile : BuiltInFile(setting.Choice["builtin:".Length..]);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                Fallback(slot, setting.Choice == SoundCatalog.Custom ? "the custom sound file is missing." : "the sound file is missing.");
                return;
            }
            if (setting.Choice == SoundCatalog.Custom && !SoundCatalog.IsWav(path) && !AllowOtherFormats())
            {
                Fallback(slot, "the custom sound isn't a WAV file, and other formats are switched off on the Sounds tab.");
                return;
            }
            PlayFile(slot, path, setting.Volume / 100.0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Fallback(slot, e.Message);
        }
    }

    public void Release(string slot) => Stop(slot);

    private void PlayBuiltInInstead(string slot, string name, string? note)
    {
        var file = BuiltInFile(name);
        if (file == null) { Fallback(slot, "the built-in sound is missing."); return; }
        PlayFile(slot, file, 0.8);
        if (note != null) Fallback(slot, note);
    }

    private void PlayFile(string slot, string file, double volume)
    {
        volume = Math.Clamp(volume, 0, 1);
        var ext = Path.GetExtension(file).ToLowerInvariant();
        bool sndfile = SndfileFormats.Contains(ext);
        if (sndfile && Which("pw-play") is { } pw && Start(slot, pw, new[] { $"--volume={volume:0.###}", file })) return;
        if (sndfile && Which("paplay") is { } pa && Start(slot, pa, new[] { $"--volume={(int)Math.Round(volume * 65536)}", file })) return;
        if (Which("mpv") is { } mpv && Start(slot, mpv, new[] { "--no-video", "--really-quiet", $"--volume={(int)Math.Round(volume * 100)}", file })) return;
        if (Which("ffplay") is { } ffplay && Start(slot, ffplay, new[] { "-nodisp", "-autoexit", "-loglevel", "quiet", "-volume", ((int)Math.Round(volume * 100)).ToString(), file })) return;
        if (Which("gst-play-1.0") is { } gst && Start(slot, gst, new[] { "--quiet", $"--volume={volume:0.###}", file })) return;
        if (ext == ".wav" && Which("aplay") is { } aplay && Start(slot, aplay, new[] { "-q", ScaledWav(file, volume) })) return;
        Fallback(slot, PlayerHint(ext));
    }

    private static string PlayerHint(string ext) => SndfileFormats.Contains(ext)
        ? "no sound player was found. Install pipewire-utils / pulseaudio-utils (pw-play or paplay)."
        : $"no player for {ext} files was found. Install mpv or ffmpeg, or use a WAV, FLAC or OGG file.";

    // onError: called (on the main loop) when the program exits with an error by itself, with its last error line.
    private bool Start(string slot, string program, string[] args, Action<string>? onError = null)
    {
        Stop(slot);
        var info = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        Process? process;
        try { process = Process.Start(info); }
        catch (System.ComponentModel.Win32Exception) { return false; }
        if (process == null) return false;
        process.OutputDataReceived += (_, _) => { };
        string lastError = "";
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data) && !e.Data.StartsWith("ALSA lib", StringComparison.Ordinal)) lastError = e.Data.Trim(); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => Loop.Post(() =>
        {
            // Still listed means it ended by itself (Stop removes it before killing it).
            bool ownExit = _playing.TryGetValue(slot, out var p) && p == process;
            if (ownExit) _playing.Remove(slot);
            int code = -1;
            try { process.WaitForExit(); code = process.ExitCode; } catch (InvalidOperationException) { }
            process.Dispose();
            if (ownExit && code != 0 && onError != null)
            {
                var why = lastError.StartsWith("Failed to play sound: ", StringComparison.Ordinal) ? lastError["Failed to play sound: ".Length..] : lastError;
                onError(why.Length > 0 ? why.TrimEnd('.').ToLowerInvariant() : $"exit code {code}");
            }
        });
        _playing[slot] = process;
        Loop.Once((int)SoundCatalog.MaxCustomLength.TotalMilliseconds, () => { if (_playing.TryGetValue(slot, out var p) && p == process) Stop(slot); });
        return true;
    }

    private void Stop(string slot)
    {
        if (!_playing.Remove(slot, out var process)) return;
        try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
    }

    private void Fallback(string slot, string message) => Failed?.Invoke(slot, message);

    private static readonly Dictionary<string, string?> WhichCache = new();
    public static string? Which(string program)
    {
        if (WhichCache.TryGetValue(program, out var cached)) return cached;
        string? found = null;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin").Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, program);
            if (File.Exists(candidate)) { found = candidate; break; }
        }
        return WhichCache[program] = found;
    }

    private string? BuiltInFile(string name)
    {
        var path = Path.Combine(Folder, $"builtin-{name}.wav");
        if (_unpacked.Contains(path)) return path;
        using var stream = typeof(SoundPlayer).Assembly.GetManifestResourceStream($"NagaPreview.Sounds.{name}.wav");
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

    // For aplay, which has no volume control: a copy of a 16-bit PCM WAV with the samples scaled.
    private static string ScaledWav(string file, double volume)
    {
        if (volume >= 0.995) return file;
        try
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length < 44 || BitConverter.ToInt16(bytes, 34) != 16) return file;
            int pos = 12;
            while (pos + 8 <= bytes.Length)
            {
                int size = BitConverter.ToInt32(bytes, pos + 4);
                if (bytes[pos] == 'd' && bytes[pos + 1] == 'a' && bytes[pos + 2] == 't' && bytes[pos + 3] == 'a')
                {
                    int end = Math.Min(bytes.Length, pos + 8 + size);
                    for (int i = pos + 8; i + 1 < end; i += 2)
                    {
                        short s = BitConverter.ToInt16(bytes, i);
                        short scaled = (short)Math.Clamp(Math.Round(s * volume), short.MinValue, short.MaxValue);
                        bytes[i] = (byte)scaled; bytes[i + 1] = (byte)(scaled >> 8);
                    }
                    break;
                }
                pos += 8 + size + (size & 1);
            }
            var output = Path.Combine(Path.GetTempPath(), $"naga-preview-{Path.GetFileNameWithoutExtension(file)}-{(int)(volume * 100)}.wav");
            File.WriteAllBytes(output, bytes);
            return output;
        }
        catch (IOException) { return file; }
    }

    // ---------- custom sounds (same steps as Windows: check, stage a copy, probe, commit) ----------

    public static void CheckCustom(string source, bool allowOther)
    {
        var info = new FileInfo(source);
        var ext = info.Extension.ToLowerInvariant();
        if (!SoundCatalog.CustomExtensions(allowOther).Contains(ext))
        {
            var hint = !allowOther && SoundCatalog.OtherExtensions.Contains(ext)
                ? " Convert it to WAV, or tick \"Also allow other formats\" at the bottom of this tab (the desktop's decoders then read it directly)."
                : "";
            throw new InvalidOperationException($"{info.Name} isn't a sound file Naga Preview can use. Use one of: {string.Join(", ", SoundCatalog.CustomExtensions(allowOther))}.{hint}");
        }
        if (!info.Exists) throw new InvalidOperationException($"{info.Name} no longer exists.");
        if (info.Length == 0) throw new InvalidOperationException($"{info.Name} is empty.");
        if (info.Length > SoundCatalog.MaxCustomBytes) throw new InvalidOperationException($"{info.Name} is larger than 20 MB. Pick a short sound clip.");
    }

    // null when a player on this system should handle the file, otherwise why not.
    public static string? Probe(string file)
    {
        var ext = Path.GetExtension(file).ToLowerInvariant();
        bool sndfile = SndfileFormats.Contains(ext);
        bool any = (sndfile && (Which("pw-play") != null || Which("paplay") != null)) || Which("mpv") != null ||
                   Which("ffplay") != null || Which("gst-play-1.0") != null || (ext == ".wav" && Which("aplay") != null);
        if (!any) return "N" + PlayerHint(ext)[1..];
        if (Which("ffprobe") is { } ffprobe)
        {
            try
            {
                var info = new ProcessStartInfo(ffprobe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var a in new[] { "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", file }) info.ArgumentList.Add(a);
                using var p = Process.Start(info);
                if (p != null && p.WaitForExit(5000) && p.ExitCode != 0) return "this file couldn't be decoded (it may be damaged or not really a sound file).";
            }
            catch (System.ComponentModel.Win32Exception) { }
        }
        return null;
    }

    // A WAV is not copied: SafeWav reads it and writes a clean 16-bit WAV of at most 8 seconds, and a file it can't make
    // sense of is refused. Other formats (only when allowed) are copied as they are. `note` describes what was done.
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

    public static string CommitCustom(string pending, string slot)
    {
        var dest = Path.Combine(Folder, $"custom-{slot}{Path.GetExtension(pending).ToLowerInvariant()}");
        File.Move(pending, dest, overwrite: true);
        foreach (var old in Directory.GetFiles(Folder, $"custom-{slot}.*"))
            if (!old.Equals(dest, StringComparison.Ordinal)) TryDelete(old);
        return dest;
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
