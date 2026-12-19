using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace NagaPreview.Linux.Platform;

// The log folders a player chooses. On Linux EVE's logs live inside a Wine / Proton prefix, usually under a hidden
// folder (~/.steam, ~/.local/share/...), and a player with clients in several prefixes has several of them. A chosen
// folder can be any level: the prefix itself, Documents, Documents/EVE, the "logs" folder, or Gamelogs / Chatlogs on
// their own (even in different places). Resolve works out which Gamelogs and Chatlogs folders it stands for.
internal static partial class LogFolders
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    internal sealed record Resolved(string Chosen, string? GameLogs, string? ChatLogs, string? Problem, string? Note)
    {
        public bool Usable => GameLogs != null || ChatLogs != null;
    }

    internal readonly record struct Activity(int Logs, DateTime NewestUtc, string? Problem);

    // ---------- paths typed or pasted by the user ----------

    // Turns what the user typed or pasted into an absolute Linux path: strips quotes, decodes file:// URIs, expands
    // ~ and $HOME / ${VAR}, and maps Wine paths (Z:\home\... to /home/..., C:\users\... into a known prefix's drive_c).
    // Returns null with a reason when it can't be made into a path.
    public static string? Normalize(string input, out string? problem)
    {
        problem = null;
        var text = input.Trim();
        if (text.Length >= 2 && (text[0] == '"' && text[^1] == '"' || text[0] == '\'' && text[^1] == '\'')) text = text[1..^1].Trim();
        if (text.Length == 0) { problem = "No folder given."; return null; }

        if (text.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.IsFile) { problem = "That file:// address couldn't be read."; return null; }
            text = uri.LocalPath;
        }

        // Wine / Windows paths
        var wine = WineDrive().Match(text);
        if (wine.Success)
        {
            var drive = char.ToUpperInvariant(wine.Groups[1].Value[0]);
            var rest = wine.Groups[2].Value.Replace('\\', '/').TrimStart('/');
            if (drive == 'Z') text = "/" + rest;   // Wine maps Z: to the Linux root
            else if (drive == 'C')
            {
                foreach (var prefix in LinuxPaths.WinePrefixes())
                {
                    var candidate = FindCaseInsensitive(Path.Combine(prefix, "drive_c"), rest);
                    if (candidate != null) return Clean(candidate);
                }
                problem = $"{text} is a path inside Wine. No Wine / Proton prefix on this computer has that folder; choose the folder with Browse… instead.";
                return null;
            }
            else { problem = $"Drive {drive}: is a Wine drive letter; choose the folder with Browse… instead."; return null; }
        }

        if (text == "~") text = Home;
        else if (text.StartsWith("~/")) text = Path.Combine(Home, text[2..]);
        text = EnvVar().Replace(text, m =>
        {
            var name = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            return Environment.GetEnvironmentVariable(name) ?? m.Value;
        });
        if (!text.StartsWith('/')) { problem = $"\"{input.Trim()}\" isn't a full path. Start it with / or ~/, or use Browse…"; return null; }
        return Clean(text);
    }

    private static string Clean(string path)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }

    [GeneratedRegex(@"^([A-Za-z]):[\\/]*(.*)$")] private static partial Regex WineDrive();
    [GeneratedRegex(@"\$(?:\{([A-Za-z_][A-Za-z0-9_]*)\}|([A-Za-z_][A-Za-z0-9_]*))")] private static partial Regex EnvVar();

    // Follows a relative path from root, matching each part without regard to case (Windows paths are case-insensitive,
    // Linux folders are not: "documents" vs "Documents").
    private static string? FindCaseInsensitive(string root, string relative)
    {
        var current = root;
        foreach (var part in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Child(current, part);
            if (next == null) return null;
            current = next;
        }
        return Directory.Exists(current) ? current : null;
    }

    // A subfolder by name: the exact name first, then any case ("gamelogs").
    public static string? Child(string folder, string name)
    {
        var exact = Path.Combine(folder, name);
        if (Directory.Exists(exact)) return exact;
        try
        {
            foreach (var d in Directory.EnumerateDirectories(folder))
                if (Path.GetFileName(d).Equals(name, StringComparison.OrdinalIgnoreCase)) return d;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    // ---------- what a chosen folder stands for ----------

    [GeneratedRegex(@"^\d{8}_\d{6}(_\d+)?\.txt$", RegexOptions.IgnoreCase)] private static partial Regex GameLogName();
    [GeneratedRegex(@"^.+_\d{8}_\d{6}(_\d+)?\.txt$", RegexOptions.IgnoreCase)] private static partial Regex ChatLogName();

    public static Resolved Resolve(string chosen)
    {
        if (!Directory.Exists(chosen))
            return File.Exists(chosen)
                ? new(chosen, null, null, "That's a file, not a folder. Choose the folder it is in.", null)
                : new(chosen, null, null, "This folder doesn't exist (yet). EVE creates its logs folder the first time it runs.", null);
        try { Directory.EnumerateFileSystemEntries(chosen).Any(); }
        catch (UnauthorizedAccessException) { return new(chosen, null, null, "Naga Preview isn't allowed to read this folder (check its permissions).", null); }
        catch (IOException e) { return new(chosen, null, null, "This folder can't be read right now: " + e.Message, null); }

        var name = Path.GetFileName(chosen);
        if (name.Equals("Gamelogs", StringComparison.OrdinalIgnoreCase)) return new(chosen, chosen, null, null, "Game logs only; add the Chatlogs folder too for intel.");
        if (name.Equals("Chatlogs", StringComparison.OrdinalIgnoreCase)) return new(chosen, null, chosen, null, "Chat logs only; add the Gamelogs folder too for combat, tank and module alerts.");

        // An EVE "logs" folder, or a folder above one (Documents/EVE, Documents, a user folder, drive_c, a prefix).
        if (LogsBelow(chosen) is { } logs)
        {
            var game = Child(logs, "Gamelogs");
            var chatlogs = Child(logs, "Chatlogs");
            var note = logs == chosen ? null : "EVE logs found inside: " + Shorten(logs);
            if (game == null && chatlogs == null) return new(chosen, null, null, "EVE's logs folder is here but has no Gamelogs or Chatlogs folder yet. Log in a character once.", note);
            if (game == null) note = Join(note, "No Gamelogs folder yet (EVE makes it at the first login), so combat alerts can't read anything from here yet.");
            if (chatlogs == null) note = Join(note, "No Chatlogs folder yet, so intel can't read anything from here yet.");
            return new(chosen, game ?? Path.Combine(logs, "Gamelogs"), chatlogs ?? Path.Combine(logs, "Chatlogs"), null, note);
        }

        // A folder of loose log files (copied or synced logs, or a renamed folder).
        int game2 = 0, chat2 = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(chosen, "*.txt").Take(500))
            {
                var n = Path.GetFileName(f);
                if (GameLogName().IsMatch(n)) game2++;
                else if (ChatLogName().IsMatch(n)) chat2++;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (game2 > 0 && game2 >= chat2) return new(chosen, chosen, null, null, $"Holds game logs ({game2} found).");
        if (chat2 > 0) return new(chosen, null, chosen, null, $"Holds chat logs ({chat2} found).");
        return new(chosen, null, null, "No EVE logs found here. Choose the folder that holds Gamelogs and Chatlogs (…/drive_c/users/<name>/Documents/EVE/logs), or one of those two.", null);
    }

    // The EVE "logs" folder at or below a folder, by EVE's own layout. Looks only along that layout, never through the disk.
    private static string? LogsBelow(string folder)
    {
        if (Child(folder, "Gamelogs") != null || Child(folder, "Chatlogs") != null) return folder;
        var name = Path.GetFileName(folder);
        if (name.Equals("logs", StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(Path.GetDirectoryName(folder) ?? "").Equals("EVE", StringComparison.OrdinalIgnoreCase)) return folder;   // before the first login
        if (name.Equals("EVE", StringComparison.OrdinalIgnoreCase)) return Child(folder, "logs");
        if (Child(folder, "EVE") is { } eve && Child(eve, "logs") is { } inDocs) return inDocs;            // Documents
        foreach (var docs in new[] { "Documents", "My Documents" })                                          // a Wine user folder
            if (Child(folder, docs) is { } d && Child(d, "EVE") is { } e && Child(e, "logs") is { } l2) return l2;
        var users = name.Equals("users", StringComparison.OrdinalIgnoreCase) ? folder
            : Child(folder, "drive_c") is { } c ? Child(c, "users")
            : Child(folder, "pfx") is { } p && Child(p, "drive_c") is { } c2 ? Child(c2, "users")
            : name.Equals("drive_c", StringComparison.OrdinalIgnoreCase) ? Child(folder, "users") : null;
        if (users == null) return null;
        string? best = null; var bestTime = DateTime.MinValue;
        try
        {
            foreach (var user in Directory.EnumerateDirectories(users))
                foreach (var docs in new[] { "Documents", "My Documents" })
                    if (Child(user, docs) is { } d && Child(d, "EVE") is { } e && Child(e, "logs") is { } found)
                    {
                        var t = Newest(found);
                        if (best == null || t > bestTime) { best = found; bestTime = t; }
                    }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return best;
    }

    private static DateTime Newest(string logs)
    {
        var a = Describe(Child(logs, "Gamelogs")); var b = Describe(Child(logs, "Chatlogs"));
        return a.NewestUtc > b.NewestUtc ? a.NewestUtc : b.NewestUtc;
    }

    private static string Join(string? a, string b) => string.IsNullOrEmpty(a) ? b : a + " " + b;

    // How many logs a folder holds and when the newest was written.
    public static Activity Describe(string? folder)
    {
        if (folder == null || !Directory.Exists(folder)) return new(0, DateTime.MinValue, "not there yet");
        int count = 0; var newest = DateTime.MinValue;
        try
        {
            foreach (var f in new DirectoryInfo(folder).EnumerateFiles("*.txt"))
            {
                count++;
                if (f.LastWriteTimeUtc > newest) newest = f.LastWriteTimeUtc;
            }
        }
        catch (UnauthorizedAccessException) { return new(count, newest, "not allowed to read it"); }
        catch (IOException e) { return new(count, newest, e.Message); }
        return new(count, newest, null);
    }

    public static string Age(DateTime utc)
    {
        if (utc == DateTime.MinValue) return "never";
        var span = DateTime.UtcNow - utc;
        if (span < TimeSpan.FromMinutes(1)) return "just now";
        if (span < TimeSpan.FromHours(1)) return $"{(int)span.TotalMinutes} min ago";
        if (span < TimeSpan.FromDays(1)) return $"{(int)span.TotalHours} h ago";
        return $"{(int)span.TotalDays} days ago";
    }

    // ~ instead of the home folder, for display.
    public static string Shorten(string path) =>
        path == Home ? "~" : path.StartsWith(Home + "/", StringComparison.Ordinal) ? "~" + path[Home.Length..] : path;

    // ---------- the same folder reached by different paths ----------

    // ~/.steam/steam is usually a link to ~/.local/share/Steam, so the same prefix shows up twice. The real path tells them apart.
    public static string RealPath(string path)
    {
        try
        {
            var p = realpath(path, 0);
            if (p == 0) return path;
            try { return Marshal.PtrToStringUTF8(p) ?? path; } finally { free(p); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return path; }
    }

    [DllImport("libc", SetLastError = true)] private static extern nint realpath([MarshalAs(UnmanagedType.LPUTF8Str)] string path, nint resolved);
    [DllImport("libc")] private static extern void free(nint p);
}
