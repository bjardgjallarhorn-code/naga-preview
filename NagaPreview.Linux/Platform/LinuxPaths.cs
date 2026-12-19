using System.Text.Json;
using System.Text.RegularExpressions;
using NagaPreview.Services;

namespace NagaPreview.Linux.Platform;

// Where EVE writes its logs on Linux: inside the Wine prefix it runs in. Steam (Proton), Lutris, Bottles and
// plain Wine all keep "drive_c/users/<user>/Documents/EVE/logs" somewhere under the home folder.
internal static class LinuxPaths
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // The EVE "logs" folder (holding Gamelogs and Chatlogs) written to most recently, or null.
    public static string? DetectEveLogs()
    {
        string? best = null;
        DateTime bestTime = DateTime.MinValue;
        foreach (var logs in CandidateLogFolders().Distinct(StringComparer.Ordinal))
        {
            var time = Newest(logs);
            if (time > bestTime || best == null) { best = logs; bestTime = time; }
        }
        return best;
    }

    private static DateTime Newest(string logs)
    {
        var newest = DateTime.MinValue;
        foreach (var sub in new[] { "Gamelogs", "Chatlogs" })
        {
            var dir = Path.Combine(logs, sub);
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.txt"))
                    if (f.LastWriteTimeUtc > newest) newest = f.LastWriteTimeUtc;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return newest;
    }

    public static IEnumerable<string> CandidateLogFolders()
    {
        foreach (var prefix in WinePrefixes())
        {
            var users = Path.Combine(prefix, "drive_c", "users");
            if (!Directory.Exists(users)) continue;
            string[] userDirs;
            try { userDirs = Directory.GetDirectories(users); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var user in userDirs)
                foreach (var docs in new[] { "Documents", "My Documents" })
                {
                    var logs = Path.Combine(user, docs, "EVE", "logs");
                    if (Directory.Exists(logs)) yield return logs;
                }
        }
        // A copy of the logs folder somewhere obvious (some people symlink it).
        var plain = Path.Combine(Home, "Documents", "EVE", "logs");
        if (Directory.Exists(plain)) yield return plain;
    }

    private static IEnumerable<string> WinePrefixes()
    {
        var steamRoots = new[]
        {
            Path.Combine(Home, ".steam", "steam"), Path.Combine(Home, ".local", "share", "Steam"), Path.Combine(Home, ".steam", "root"),
            Path.Combine(Home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
            Path.Combine(Home, "snap", "steam", "common", ".local", "share", "Steam")
        };
        var libraries = new List<string>();
        foreach (var root in steamRoots)
        {
            if (!Directory.Exists(root)) continue;
            libraries.Add(root);
            libraries.AddRange(SteamLibraries(Path.Combine(root, "steamapps", "libraryfolders.vdf")));
        }
        foreach (var library in libraries.Distinct(StringComparer.Ordinal))
            yield return Path.Combine(library, "steamapps", "compatdata", "8500", "pfx");   // 8500 = EVE Online on Steam

        yield return Environment.GetEnvironmentVariable("WINEPREFIX") ?? Path.Combine(Home, ".wine");
        foreach (var parent in new[]
                 {
                     Path.Combine(Home, "Games"), Path.Combine(Home, ".local", "share", "lutris", "prefixes"),
                     Path.Combine(Home, ".local", "share", "bottles", "bottles"),
                     Path.Combine(Home, ".var", "app", "com.usebottles.bottles", "data", "bottles", "bottles"),
                     Path.Combine(Home, ".local", "share", "wineprefixes"), Path.Combine(Home, "Games", "Heroic", "Prefixes")
                 })
        {
            if (!Directory.Exists(parent)) continue;
            string[] dirs;
            try { dirs = Directory.GetDirectories(parent); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var dir in dirs) { yield return dir; yield return Path.Combine(dir, "pfx"); }
        }
    }

    private static IEnumerable<string> SteamLibraries(string vdf)
    {
        if (!File.Exists(vdf)) yield break;
        string text;
        try { text = File.ReadAllText(vdf); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
            yield return m.Groups[1].Value.Replace("\\\\", "\\");
    }
}

// Options that only exist on Linux, kept beside settings.json in linux.json so the shared file stays the same.
internal sealed class LinuxSettings
{
    public int PreviewFps { get; set; } = 20;          // how often previews redraw the client picture
    public bool AutoDetectLogs { get; set; } = true;    // find EVE's logs folder inside the Wine / Proton prefix

    private static string PathName => Path.Combine(SettingsStore.DataFolder, "linux.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static LinuxSettings Load()
    {
        try
        {
            var s = File.Exists(PathName) ? JsonSerializer.Deserialize<LinuxSettings>(File.ReadAllText(PathName)) ?? new() : new();
            s.PreviewFps = Math.Clamp(s.PreviewFps, 1, 60);
            return s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new LinuxSettings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DataFolder);
            var temp = PathName + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
            File.Move(temp, PathName, overwrite: true);
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
