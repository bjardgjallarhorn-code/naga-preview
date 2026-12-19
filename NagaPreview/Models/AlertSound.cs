using NagaPreview.Services;
namespace NagaPreview.Models;

// v0.14: the sound one kind of alert plays. Choice is a SoundCatalog id ("builtin:ping", "win:hand", "custom").
public sealed class AlertSoundSetting
{
    public string Choice { get; set; } = "";
    public string? CustomFile { get; set; }   // the app's own copy, in %LOCALAPPDATA%\NagaPreview\Sounds
    public string? CustomName { get; set; }   // the file name the user picked, for display
    public int Volume { get; set; } = 80;     // 0-100: built-in and custom sounds (Windows sounds follow the Windows volume)
}

// The alerts that can make a sound.
public static class SoundSlots
{
    public const string Tank = "tank", Intel = "intel", Killboard = "killboard";

    public static readonly (string Key, string Label, string Default)[] All =
    {
        (Tank, "Low shield / armor / hull", "win:exclamation"),   // the sounds v0.13 played, so nothing changes by itself
        (Intel, "Intel alert", "win:hand"),
        (Killboard, "Killboard: kill nearby", "builtin:ping")
    };

    public static string DefaultFor(string slot) => All.FirstOrDefault(s => s.Key == slot).Default ?? "builtin:ping";
}

public static class SoundCatalog
{
    public const string Custom = "custom";

    public static readonly (string Id, string Label)[] Choices =
    {
        ("builtin:ping", "Sonar ping"),
        ("builtin:chime", "Bridge chime"),
        ("builtin:klaxon", "Red alert klaxon"),
        ("builtin:beeps", "Triple beep"),
        ("builtin:chirp", "Comms chirp"),
        ("win:exclamation", "Windows: Exclamation"),
        ("win:hand", "Windows: Critical Stop"),
        ("win:asterisk", "Windows: Asterisk"),
        ("win:question", "Windows: Question"),
        ("win:beep", "Windows: Default Beep"),
        (Custom, "Custom sound")
    };

    // v0.14.2: a custom sound is a WAV by default. Naga Preview reads it itself and saves a clean 16-bit copy (SafeWav), so
    // Windows only ever decodes a file Naga Preview wrote. The other formats go straight to Windows' own decoders
    // (Media Foundation), which is a larger attack surface, so they are off until "Also allow other formats" is ticked.
    // .ogg/.opus need the free "Web Media Extensions" from the Microsoft Store, which most Windows 10/11 PCs already have.
    public const string WavExtension = ".wav";
    public static readonly string[] OtherExtensions = { ".mp3", ".wma", ".m4a", ".aac", ".flac", ".ogg", ".opus" };
    public static string[] CustomExtensions(bool allowOther) => allowOther ? new[] { WavExtension }.Concat(OtherExtensions).ToArray() : new[] { WavExtension };
    public static bool IsWav(string? path) => string.Equals(System.IO.Path.GetExtension(path), WavExtension, StringComparison.OrdinalIgnoreCase);
    public const long MaxCustomBytes = SafeWav.MaxInputBytes;   // 20 MB
    public static readonly TimeSpan MaxCustomLength = TimeSpan.FromSeconds(8);   // a whole song is cut off here

    public static bool IsKnown(string? id) => id != null && Choices.Any(c => c.Id == id);
    public static bool IsBuiltIn(string id) => id.StartsWith("builtin:", StringComparison.Ordinal);
    public static bool IsWindows(string id) => id.StartsWith("win:", StringComparison.Ordinal);
    public static string Label(string id) => Choices.FirstOrDefault(c => c.Id == id).Label ?? id;

    public static void Normalize(Dictionary<string, AlertSoundSetting> sounds)
    {
        foreach (var (key, _, fallback) in SoundSlots.All)
        {
            if (!sounds.TryGetValue(key, out var s) || s == null) sounds[key] = s = new AlertSoundSetting();
            if (!IsKnown(s.Choice)) s.Choice = fallback;
            if (s.Choice == Custom && string.IsNullOrWhiteSpace(s.CustomFile)) s.Choice = fallback;
            s.Volume = Math.Clamp(s.Volume, 0, 100);
        }
    }
}
