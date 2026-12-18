using NagaPreview.Models;

namespace NagaPreview.Services;

public enum ModuleState
{
    Idle,      // nothing recent in the log
    Active,    // seen working within its "lit" time
    Warning,   // failure notice, or (warn-if-not-active) gone quiet after being used
    Unknown    // failure-only module with no recent failure: the game never logs it working
}

// Remembers, per character, when each catalogue entry was last seen working or failing.
public sealed class ModuleTracker
{
    // After a module was last used, how long a "not active" warning keeps flashing before it
    // assumes the fight is over and goes back to idle (stops it nagging while docked).
    public static readonly TimeSpan WarnWindow = TimeSpan.FromMinutes(5);

    private readonly Dictionary<(string Character, string Key), (DateTime Active, DateTime Failed)> _seen = new();
    public ModuleCatalog Catalog { get; }

    public ModuleTracker(ModuleCatalog catalog) => Catalog = catalog;

    public void Consume(string character, in CombatEvent e, DateTime nowUtc)
    {
        if (e.Kind == CombatEventKind.OutgoingModule)
        {
            foreach (var key in Catalog.ActivatedBy(e.Label))
            {
                _seen.TryGetValue((character, key), out var s);
                _seen[(character, key)] = (nowUtc, s.Failed);
            }
        }
        else if (e.Kind == CombatEventKind.ModuleFailure)
        {
            foreach (var key in Catalog.FailedBy(e.Label))
            {
                _seen.TryGetValue((character, key), out var s);
                _seen[(character, key)] = (s.Active, nowUtc);
            }
        }
    }

    public DateTime LastActive(string character, string key) => _seen.TryGetValue((character, key), out var s) ? s.Active : default;

    // Forget everything seen for one character (the "Clear icon states" button).
    public void Reset(string character)
    {
        foreach (var key in _seen.Keys.Where(k => k.Character.Equals(character, StringComparison.OrdinalIgnoreCase)).ToArray()) _seen.Remove(key);
    }

    // Test buttons: pretend the log just showed this entry working (or failing).
    public void Simulate(string character, string key, bool failed, DateTime nowUtc)
    {
        _seen.TryGetValue((character, key), out var s);
        _seen[(character, key)] = failed ? (s.Active, nowUtc) : (nowUtc, s.Failed);
    }

    public ModuleState GetState(string character, TrackedModule module, DateTime nowUtc)
    {
        _seen.TryGetValue((character, module.Key), out var s);
        var lit = TimeSpan.FromSeconds(Math.Clamp(module.ActiveSeconds, 1, 600));
        if (s.Failed != default && nowUtc - s.Failed < (lit < TimeSpan.FromSeconds(5) ? TimeSpan.FromSeconds(5) : lit)) return ModuleState.Warning;
        var kind = Catalog.Find(module.Key)?.Kind ?? ModuleKind.Named;
        if (kind == ModuleKind.FailureOnly) return ModuleState.Unknown;
        if (s.Active != default && nowUtc - s.Active < lit) return ModuleState.Active;
        if (module.WarnIfInactive && s.Active != default)
        {
            var quiet = nowUtc - s.Active;
            var warnAfter = TimeSpan.FromSeconds(Math.Clamp(module.WarnSeconds, 1, 600));
            if (quiet >= warnAfter && quiet <= warnAfter + WarnWindow) return ModuleState.Warning;
        }
        return ModuleState.Idle;
    }
}
