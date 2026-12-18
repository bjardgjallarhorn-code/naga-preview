using System.Text.RegularExpressions;

namespace NagaPreview.Services;

// Where a character is, as far as intel is concerned.
//  KnownSpace - a system on the stargate map: intel is measured from it.
//  Wormhole   - J-space (J123456), Thera or any other system with no stargates: measured from the last known-space system.
//  Abyssal    - an Abyssal deadspace pocket: measured from the system the character entered from.
public enum SpaceKind { KnownSpace, Wormhole, Abyssal }

// Where to measure a character's intel from. System = a known-space system on the map; Via = where the
// character actually is when that differs (a wormhole or abyssal pocket); MatchVia = also alert on reports
// that name Via itself (e.g. "J123456 hostile on scan").
public readonly record struct IntelOrigin(string Character, string System, int MaxJumps, SpaceKind Kind = SpaceKind.KnownSpace, string? Via = null, bool MatchVia = false);

public sealed record IntelHit(string Character, string CharacterSystem, string ReportedSystem, int Jumps, ChatMessage Message,
                              SpaceKind Kind = SpaceKind.KnownSpace, string? Via = null);

// Decides which of your characters an intel line is relevant to: a named system within maxJumps
// of the character's reference system (0 = same system). "clr"/"clear" reports never alert.
public sealed class IntelEngine
{
    private static readonly Regex WormholeName = new(@"^J\d{6}$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex AbyssalName = new(@"^AD\d{3,}$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public EveMap Map { get; }
    public IntelEngine(EveMap map) => Map = map;

    // Abyssal pockets show as Triglavian glyphs (or AD###) rather than letters; J-space is J + 6 digits.
    // Anything else not on the stargate map (Thera and the like) is treated as wormhole space.
    public SpaceKind Classify(string system)
    {
        var name = system.Trim();
        if (name.Length == 0 || Map.Find(name) != null) return SpaceKind.KnownSpace;
        if (WormholeName.IsMatch(name)) return SpaceKind.Wormhole;
        if (AbyssalName.IsMatch(name) || name.Contains("abyss", StringComparison.OrdinalIgnoreCase) ||
            name.Any(ch => ch > 0x7F && !char.IsLetter(ch))) return SpaceKind.Abyssal;
        return SpaceKind.Wormhole;
    }

    public List<IntelHit> Evaluate(ChatMessage message, IReadOnlyDictionary<string, string> currentSystems, int maxJumps,
                                   ICollection<string>? onlyCharacters = null) =>
        Evaluate(message, currentSystems
            .Where(p => onlyCharacters == null || onlyCharacters.Contains(p.Key))
            .Select(p => new IntelOrigin(p.Key, p.Value, maxJumps)));

    public List<IntelHit> Evaluate(ChatMessage message, IEnumerable<IntelOrigin> origins)
    {
        var hits = new List<IntelHit>();
        if (EveMap.IsClearReport(message.Text)) return hits;
        List<int>? reported = null;
        foreach (var o in origins)
        {
            // A report naming the wormhole the character is sitting in counts as "same system".
            if (o.MatchVia && o.Via is { Length: > 0 } via && MentionsName(message.Text, via))
            {
                hits.Add(new IntelHit(o.Character, o.System, via, 0, message, o.Kind, via));
                continue;
            }
            if (Map.Find(o.System) is not { } origin) continue;
            reported ??= Map.FindSystems(message.Text);
            if (reported.Count == 0) continue;
            var range = Map.WithinJumps(origin, Math.Clamp(o.MaxJumps, 0, 10));
            int best = int.MaxValue, bestId = 0;
            foreach (var id in reported)
                if (range.TryGetValue(id, out var jumps) && jumps < best) { best = jumps; bestId = id; }
            if (best != int.MaxValue) hits.Add(new IntelHit(o.Character, o.System, Map.Name(bestId) ?? "?", best, message, o.Kind, o.Via));
        }
        return hits;
    }

    // Whole-word, case-insensitive ("J123456*" and "j123456" match, "J1234567" doesn't).
    private static bool MentionsName(string text, string name)
    {
        for (int at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            bool startOk = at == 0 || !char.IsLetterOrDigit(text[at - 1]);
            int end = at + name.Length;
            bool endOk = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (startOk && endOk) return true;
        }
        return false;
    }
}
