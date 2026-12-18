using System.IO;

namespace NagaPreview.Services;

// How the game log shows a module working:
//  Named        - its own name appears on your hit / miss / rep / neut / nos lines (turrets, drones, remote reps, ...)
//  Launcher     - its missiles appear on your hit lines (the log names the missile, not the launcher)
//  Tackle       - "Warp scramble/disruption attempt from you to ..."
//  FailureOnly  - never logged while working (local reps, boosters, hardeners, MWD, ...); only failure notices
public enum ModuleKind { Named, Launcher, Tackle, FailureOnly }

public sealed class ModuleEntry
{
    public required string Key { get; init; }        // "t:<typeID>" for an item, "g:<group>" for a whole group
    public required string Name { get; init; }
    public required string GroupKey { get; init; }
    public required string GroupName { get; init; }
    public required ModuleKind Kind { get; init; }
    public required string Label { get; init; }      // default icon text
    public required string Color { get; init; }      // default icon colour (#RRGGBB)
    public bool IsGroup => Key.StartsWith("g:", StringComparison.Ordinal);
    public string KindHint => Kind == ModuleKind.FailureOnly ? "   (failure alerts only)" : "";
    public override string ToString() => IsGroup ? $"★ {Name}{KindHint}" : $"{Name}   ·  {GroupName}{KindHint}";
}

// Searchable list of trackable modules, drones and launchers (CCP static data, embedded),
// plus which log names light up which entries.
public sealed class ModuleCatalog
{
    private readonly List<ModuleEntry> _entries = new();
    private readonly Dictionary<string, ModuleEntry> _byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _activatedBy = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _failedBy = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ModuleEntry> Entries => _entries;
    public int ItemCount => _entries.Count(e => !e.IsGroup);
    public ModuleEntry? Find(string key) => _byKey.GetValueOrDefault(key);

    public static ModuleCatalog LoadEmbedded()
    {
        using var stream = typeof(ModuleCatalog).Assembly.GetManifestResourceStream("NagaPreview.modules.txt")
            ?? throw new InvalidOperationException("Embedded module data (modules.txt) is missing.");
        using var reader = new StreamReader(stream);
        return Load(reader);
    }

    public static ModuleCatalog Load(TextReader reader)
    {
        var catalog = new ModuleCatalog();
        var groups = new Dictionary<string, ModuleEntry>(StringComparer.Ordinal);
        var groupItems = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length < 3 || line[0] == '#') continue;
            var p = line.Split('\t');
            switch (p[0])
            {
                case "G" when p.Length >= 6:
                {
                    var kind = p[2] switch { "L" => ModuleKind.Launcher, "W" => ModuleKind.Tackle, "F" => ModuleKind.FailureOnly, _ => ModuleKind.Named };
                    var group = new ModuleEntry { Key = "g:" + p[1], Name = "All " + LowerFirst(p[3]), GroupKey = p[1], GroupName = p[3], Kind = kind, Label = p[4], Color = p[5] };
                    groups[p[1]] = group;
                    groupItems[p[1]] = new List<string>();
                    catalog.Add(group);
                    break;
                }
                case "I" when p.Length >= 4 && groups.TryGetValue(p[2], out var g):
                {
                    var name = p[3];
                    var extra = p.Length > 4 ? p[4] : "";
                    var label = g.GroupKey switch
                    {
                        "Warp Scrambler" => name.Contains("Scrambler", StringComparison.OrdinalIgnoreCase) ? "SCR" : "PNT",
                        "Propulsion Module" => name.Contains("Microwarp", StringComparison.OrdinalIgnoreCase) ? "MWD" : name.Contains("Afterburner", StringComparison.OrdinalIgnoreCase) ? "AB" : "PRP",
                        _ => g.Label
                    };
                    var item = new ModuleEntry { Key = "t:" + p[1], Name = name, GroupKey = g.GroupKey, GroupName = g.GroupName, Kind = g.Kind, Label = label, Color = g.Color };
                    catalog.Add(item);
                    groupItems[g.GroupKey].Add(item.Key);
                    // Failure notices name the module itself, whatever its kind.
                    catalog.Map(catalog._failedBy, name, item.Key, g.Key);
                    if (g.Kind == ModuleKind.Named) catalog.Map(catalog._activatedBy, name, item.Key, g.Key);
                    foreach (var alias in extra.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        catalog.Map(catalog._activatedBy, alias, item.Key, g.Key);
                    break;
                }
                case "C" when p.Length >= 3 && groupItems.TryGetValue(p[1], out var launchers):
                    // A missile lights every launcher in the group that fires it, and the group entry.
                    foreach (var key in launchers) catalog.Map(catalog._activatedBy, p[2], key);
                    catalog.Map(catalog._activatedBy, p[2], "g:" + p[1]);
                    break;
            }
        }
        return catalog;
    }

    private static string LowerFirst(string s) => s.Length > 0 && char.IsUpper(s[0]) && !(s.Length > 1 && char.IsUpper(s[1])) ? char.ToLowerInvariant(s[0]) + s[1..] : s;

    private void Add(ModuleEntry entry) { _entries.Add(entry); _byKey[entry.Key] = entry; }

    private void Map(Dictionary<string, List<string>> map, string name, params string[] keys)
    {
        if (!map.TryGetValue(name, out var list)) map[name] = list = new List<string>();
        foreach (var key in keys) if (!list.Contains(key)) list.Add(key);
    }

    private static readonly IReadOnlyList<string> None = Array.Empty<string>();
    public IReadOnlyList<string> ActivatedBy(string logName) => _activatedBy.TryGetValue(logName, out var keys) ? keys : None;
    public IReadOnlyList<string> FailedBy(string moduleName) => _failedBy.TryGetValue(moduleName, out var keys) ? keys : None;

    // Every word must appear in the name or group ("dark blood armor", "heavy assault", "hobgoblin").
    public List<ModuleEntry> Search(string query, int max = 300)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var groupsFirst = new List<ModuleEntry>();
        var items = new List<ModuleEntry>();
        foreach (var e in _entries)
        {
            bool all = true;
            foreach (var w in words)
                if (e.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0 && e.GroupName.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) { all = false; break; }
            if (!all) continue;
            (e.IsGroup ? groupsFirst : items).Add(e);
        }
        items.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        groupsFirst.AddRange(items);
        if (groupsFirst.Count > max) groupsFirst.RemoveRange(max, groupsFirst.Count - max);
        return groupsFirst;
    }
}
