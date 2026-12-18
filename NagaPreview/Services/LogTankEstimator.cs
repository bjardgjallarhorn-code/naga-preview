using NagaPreview.Models;

namespace NagaPreview.Services;

// An explicitly approximate, session-only ledger built from parsed combat-log events.
// EVE logs do not report the tank layer that took damage, passive shield regeneration, local
// repairs, or a reliable absolute HP baseline, so this can drift from the real values.
public sealed class LogTankEstimator
{
    private sealed class State
    {
        public string ProfileId = "";
        public double Shield, Armor, Hull;
        public int DamageEvents, RepairEvents;
    }
    private readonly Dictionary<string, State> _states = new(StringComparer.OrdinalIgnoreCase);

    public void Reset(string character) => _states.Remove(character);

    public string Summary(string character, ShipProfile? profile)
    {
        if (profile is null) return "Assign a ship profile first.";
        if (!_states.TryGetValue(character, out var s) || s.ProfileId != profile.Id) return "Not initialized (starts at full HP on first recognized log event).";
        return $"ESTIMATE only: shield {s.Shield:0}/{profile.ShieldHp:0}, armor {s.Armor:0}/{profile.ArmorHp:0}, hull {s.Hull:0}/{profile.HullHp:0} HP; damage {s.DamageEvents}, repairs {s.RepairEvents}.";
    }

    public void Consume(string character, ShipProfile? profile, in CombatEvent e)
    {
        if (e.Kind is not (CombatEventKind.IncomingDamage or CombatEventKind.IncomingRepair) || !double.IsFinite(e.Amount) || e.Amount <= 0) return;
        if (profile is null || profile.ShieldHp <= 0 || profile.ArmorHp <= 0 || profile.HullHp <= 0) return;
        if (!_states.TryGetValue(character, out var s) || s.ProfileId != profile.Id)
        {
            s = new State { ProfileId = profile.Id, Shield = profile.ShieldHp, Armor = profile.ArmorHp, Hull = profile.HullHp };
            _states[character] = s;
        }
        if (e.Kind == CombatEventKind.IncomingDamage)
        {
            s.DamageEvents++;
            // Approximation: apply logged damage shield -> armor -> hull, without regenerating.
            var remaining = e.Amount;
            var used = Math.Min(s.Shield, remaining); s.Shield -= used; remaining -= used;
            used = Math.Min(s.Armor, remaining); s.Armor -= used; remaining -= used;
            s.Hull = Math.Max(0, s.Hull - remaining);
            return;
        }
        // Incoming remote repair: the log names the layer ("remote armor repaired by ...").
        switch (e.Layer)
        {
            case TankLayer.Shield: s.Shield = Math.Min(profile.ShieldHp, s.Shield + e.Amount); break;
            case TankLayer.Armor: s.Armor = Math.Min(profile.ArmorHp, s.Armor + e.Amount); break;
            case TankLayer.Hull: s.Hull = Math.Min(profile.HullHp, s.Hull + e.Amount); break;
            default: return;
        }
        s.RepairEvents++;
    }

    public (double Shield, double Armor, double Hull)? GetPercentages(string character, ShipProfile? profile)
    {
        if (profile is null || profile.ShieldHp <= 0 || profile.ArmorHp <= 0 || profile.HullHp <= 0 ||
            !_states.TryGetValue(character, out var state) || state.ProfileId != profile.Id) return null;
        return (Math.Clamp(state.Shield / profile.ShieldHp * 100, 0, 100),
                Math.Clamp(state.Armor / profile.ArmorHp * 100, 0, 100),
                Math.Clamp(state.Hull / profile.HullHp * 100, 0, 100));
    }

    public TankAlert GetAlert(string character, ShipProfile? profile)
    {
        if (profile is null || !_states.TryGetValue(character, out var s) || s.ProfileId != profile.Id) return TankAlert.None;
        if (s.Hull / profile.HullHp * 100 <= profile.HullThreshold) return TankAlert.Hull;
        if (s.Armor / profile.ArmorHp * 100 <= profile.ArmorThreshold) return TankAlert.Armor;
        if (s.Shield / profile.ShieldHp * 100 <= profile.ShieldThreshold) return TankAlert.Shield;
        return TankAlert.None;
    }
}
