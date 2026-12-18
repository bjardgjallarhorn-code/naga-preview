using System.IO;
using System.Reflection;

namespace NagaPreview.Services;

// Stargate map of New Eden (systems reachable by gates), embedded from CCP's static data export.
// Used to resolve system names in intel messages and to count jumps between systems.
public sealed class EveMap
{
    private readonly Dictionary<string, int> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _byShortName = new(StringComparer.OrdinalIgnoreCase); // "1DQ1" -> 1DQ1-A
    private readonly Dictionary<int, string> _names = new();
    private readonly Dictionary<int, List<int>> _gates = new();
    private readonly Dictionary<(int, int), Dictionary<int, int>> _rangeCache = new();
    private int _longestNameWords = 1;

    public int SystemCount => _names.Count;

    public static EveMap LoadEmbedded()
    {
        using var stream = typeof(EveMap).Assembly.GetManifestResourceStream("NagaPreview.eve-map.txt")
            ?? throw new InvalidOperationException("Embedded map data (eve-map.txt) is missing.");
        using var reader = new StreamReader(stream);
        return Load(reader);
    }

    public static EveMap Load(TextReader reader)
    {
        var map = new EveMap();
        var shortCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length < 3 || line[0] == '#') continue;
            var parts = line.Split('\t');
            if (parts[0] == "S" && parts.Length == 3 && int.TryParse(parts[1], out var id))
            {
                var name = parts[2];
                map._names[id] = name;
                map._byName[name] = id;
                map._longestNameWords = Math.Max(map._longestNameWords, name.Split(' ').Length);
                int dash = name.IndexOf('-');
                if (dash >= 3)
                {
                    var prefix = name[..dash];
                    shortCounts[prefix] = shortCounts.GetValueOrDefault(prefix) + 1;
                    map._byShortName[prefix] = id;
                }
            }
            else if (parts[0] == "J" && parts.Length == 3 && int.TryParse(parts[1], out var a) && int.TryParse(parts[2], out var b))
            {
                map.Link(a, b); map.Link(b, a);
            }
        }
        // Only keep a short form ("ZXB" for ZXB-VC) when exactly one system starts that way
        // and it isn't itself a full system name.
        foreach (var (prefix, count) in shortCounts)
            if (count != 1 || map._byName.ContainsKey(prefix)) map._byShortName.Remove(prefix);
        return map;
    }

    private void Link(int from, int to)
    {
        if (!_gates.TryGetValue(from, out var list)) _gates[from] = list = new List<int>();
        list.Add(to);
    }

    public string? Name(int id) => _names.GetValueOrDefault(id);
    public int? Find(string name) => _byName.TryGetValue(name.Trim(), out var id) ? id : null;

    // Systems within maxJumps of origin (origin itself at 0). Cached per (origin, maxJumps).
    public IReadOnlyDictionary<int, int> WithinJumps(int origin, int maxJumps)
    {
        var key = (origin, maxJumps);
        if (_rangeCache.TryGetValue(key, out var cached)) return cached;
        var result = new Dictionary<int, int> { [origin] = 0 };
        var frontier = new List<int> { origin };
        for (int depth = 1; depth <= maxJumps && frontier.Count > 0; depth++)
        {
            var next = new List<int>();
            foreach (var system in frontier)
                if (_gates.TryGetValue(system, out var neighbours))
                    foreach (var n in neighbours)
                        if (result.TryAdd(n, depth)) next.Add(n);
            frontier = next;
        }
        if (_rangeCache.Count > 256) _rangeCache.Clear();
        _rangeCache[key] = result;
        return result;
    }

    private static readonly char[] Separators = { ' ', '\t', ',', ';', ':', '!', '?', '(', ')', '[', ']', '{', '}', '<', '>', '"', '\'', '/', '|', '\\' };
    private static readonly HashSet<string> ClearWords = new(StringComparer.OrdinalIgnoreCase) { "clr", "clear", "cleared" };

    // True when an intel line is a "system is clear" report ("ZXB-VC clr", "despike....clear").
    public static bool IsClearReport(string message)
    {
        foreach (var raw in message.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            foreach (var part in raw.Split('.', StringSplitOptions.RemoveEmptyEntries))
                if (ClearWords.Contains(part.Trim('*'))) return true;
        return false;
    }

    // System IDs named in a chat message. Matches full names (including multi-word names like
    // "New Caldari"), names dragged in from the client ("ZXB-VC*"), and the unique first part of
    // a null-sec name ("1DQ1" for 1DQ1-A). URLs are ignored.
    public List<int> FindSystems(string message)
    {
        var found = new List<int>();
        var tokens = new List<string>();
        foreach (var raw in message.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (raw.Contains("://", StringComparison.Ordinal) || raw.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) continue;
            var t = raw.Trim('*', '.', '-');
            if (t.Length > 0) tokens.Add(t);
        }
        for (int i = 0; i < tokens.Count; i++)
        {
            bool matched = false;
            for (int words = Math.Min(_longestNameWords, tokens.Count - i); words >= 1 && !matched; words--)
            {
                var candidate = words == 1 ? tokens[i] : string.Join(' ', tokens.GetRange(i, words));
                if (_byName.TryGetValue(candidate, out var id))
                {
                    if (!found.Contains(id)) found.Add(id);
                    i += words - 1;
                    matched = true;
                }
            }
            if (!matched && tokens[i].Length >= 3 && _byShortName.TryGetValue(tokens[i], out var shortId) && !found.Contains(shortId))
                found.Add(shortId);
        }
        return found;
    }
}
