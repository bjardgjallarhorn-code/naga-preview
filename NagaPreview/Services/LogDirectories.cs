using System.IO;

namespace NagaPreview.Services;

// The folders a log monitor reads: its main folder plus any extra ones. Windows uses one folder; on Linux each Wine or
// Proton prefix that runs EVE has its own logs folder, so a player with clients in several prefixes needs them all.
public static class LogDirectories
{
    // The main folder and the extras, made absolute, without trailing separators or duplicates. Blank entries are dropped.
    public static List<string> Combine(string main, IReadOnlyList<string> extra)
    {
        var list = new List<string>();
        foreach (var d in extra.Prepend(main))
        {
            if (string.IsNullOrWhiteSpace(d)) continue;
            string full;
            try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(d)); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (!list.Contains(full, StringComparer.Ordinal)) list.Add(full);
        }
        return list;
    }

    public static bool SameList(IReadOnlyList<string> a, IReadOnlyList<string> b) => a.SequenceEqual(b, StringComparer.Ordinal);

    // Whether a log file lies directly in the folder.
    public static bool Holds(string folder, string file) =>
        string.Equals(Path.GetDirectoryName(file), folder, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
