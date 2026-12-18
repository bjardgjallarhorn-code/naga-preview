using System.IO;
namespace NagaPreview.Services;

// Ship names and names of systems that aren't on the stargate map (wormholes, Thera, Abyssal pockets),
// embedded from CCP's static data: killmails only carry ID numbers.
public sealed class KillboardNames
{
    private readonly Dictionary<int, string> _ships = new();
    private readonly Dictionary<int, string> _systems = new();
    private readonly Dictionary<string, int> _systemIds = new(StringComparer.OrdinalIgnoreCase);

    public int ShipCount => _ships.Count;
    public int SystemCount => _systems.Count;

    public static KillboardNames LoadEmbedded()
    {
        using var stream = typeof(KillboardNames).Assembly.GetManifestResourceStream("NagaPreview.killboard-names.txt")
            ?? throw new InvalidOperationException("Embedded killboard name data is missing.");
        using var reader = new StreamReader(stream);
        return Load(reader);
    }

    public static KillboardNames Load(TextReader reader)
    {
        var names = new KillboardNames();
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length < 4 || line[0] == '#') continue;
            var p = line.Split('\t');
            if (p.Length != 3 || !int.TryParse(p[1], out var id)) continue;
            if (p[0] == "T") names._ships[id] = p[2];
            else if (p[0] == "X") { names._systems[id] = p[2]; names._systemIds[p[2]] = id; }
        }
        return names;
    }

    public string? Ship(int typeId) => _ships.GetValueOrDefault(typeId);
    public string? System(int id) => _systems.GetValueOrDefault(id);
    public int? SystemId(string name) => _systemIds.TryGetValue(name.Trim(), out var id) ? id : null;
}

// A kill near one of the user's characters. Jumps: from the character's system (or, in wormhole / Abyssal
// space, from its last known-space system); 0 with Via set = the kill was in the wormhole the character is in.
public sealed record KillHit(string Character, KillRecord Kill, string SystemName, string ShipName, int Jumps,
    SpaceKind Kind = SpaceKind.KnownSpace, string? Via = null, string? Anchor = null)
{
    public bool InYourWormhole => Kind == SpaceKind.Wormhole && Via != null && SystemName.Equals(Via, StringComparison.OrdinalIgnoreCase);
    public bool IsCapsule => Kill.ShipTypeId == 670 || ShipName.StartsWith("Capsule", StringComparison.OrdinalIgnoreCase);
}

public static class KillboardMatcher
{
    // Which characters a kill is near. Origins come from the same place as intel (each character's system;
    // in wormhole / Abyssal space the last known-space system), with the Killboard jump range.
    public static List<KillHit> Match(KillRecord kill, IEnumerable<IntelOrigin> origins, EveMap map, KillboardNames names)
    {
        var hits = new List<KillHit>();
        var systemName = map.Name(kill.SystemId) ?? names.System(kill.SystemId) ?? $"system {kill.SystemId}";
        var shipName = names.Ship(kill.ShipTypeId) ?? (kill.ShipTypeId > 0 ? "Ship" : "Something");
        foreach (var o in origins)
        {
            if (o.Kind == SpaceKind.Wormhole && o.MatchVia && o.Via != null && names.SystemId(o.Via) == kill.SystemId)
            {
                hits.Add(new KillHit(o.Character, kill, systemName, shipName, 0, o.Kind, o.Via, o.System.Length > 0 ? o.System : null));
                continue;
            }
            if (o.System.Length == 0 || map.Find(o.System) is not { } origin) continue;
            if (map.WithinJumps(origin, Math.Clamp(o.MaxJumps, 0, 5)).TryGetValue(kill.SystemId, out var jumps))
                hits.Add(new KillHit(o.Character, kill, systemName, shipName, jumps, o.Kind, o.Kind == SpaceKind.KnownSpace ? null : o.Via,
                    o.Kind == SpaceKind.KnownSpace ? null : o.System));
        }
        return hits;
    }

    public static string Isk(double value) => value switch
    {
        >= 1e12 => $"{value / 1e12:0.##}T ISK",
        >= 1e9 => $"{value / 1e9:0.##}B ISK",
        >= 1e6 => $"{value / 1e6:0.#}M ISK",
        >= 1e3 => $"{value / 1e3:0}K ISK",
        _ => $"{value:0} ISK"
    };

    // Whole minutes, so the banner text changes at most once a minute.
    public static string Age(DateTime killTimeUtc, DateTime nowUtc)
    {
        var minutes = (int)Math.Floor((nowUtc - killTimeUtc).TotalMinutes);
        return minutes <= 0 ? "just now" : minutes == 1 ? "1 min ago" : $"{minutes} min ago";
    }
}
