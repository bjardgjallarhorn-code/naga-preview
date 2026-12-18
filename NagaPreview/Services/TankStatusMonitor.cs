using System.IO;
using System.Text.Json;
using NagaPreview.Models;

namespace NagaPreview.Services;

public enum TankAlert { None, Shield, Armor, Hull }
public sealed class TankSnapshot
{
    public string Character { get; set; } = "";
    public double Shield { get; set; } = 100;
    public double Armor { get; set; } = 100;
    public double Hull { get; set; } = 100;
    public double? ShieldCurrentHp { get; set; }
    public double? ArmorCurrentHp { get; set; }
    public double? HullCurrentHp { get; set; }
    public DateTime TimestampUtc { get; set; }
}

// External, opt-in data input. EVE logs do NOT provide tank percentages.
// v0.7: files are only re-parsed when their size or write time changes, and the serializer
// options are shared (creating JsonSerializerOptions per file rebuilt its metadata cache each time).
public sealed class TankStatusMonitor
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(15);
    public string DirectoryPath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NagaPreview", "tank-status");
    private readonly Dictionary<string, TankSnapshot> _snapshots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime WriteUtc, long Length)> _fileStamps = new(StringComparer.OrdinalIgnoreCase);

    public TankStatusMonitor()
    {
        try { Directory.CreateDirectory(DirectoryPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public bool HasData => _snapshots.Count > 0;

    public void Poll()
    {
        var now = DateTime.UtcNow;
        var dir = new DirectoryInfo(DirectoryPath);
        if (dir.Exists)
        {
            foreach (var file in dir.EnumerateFiles("*.json"))
            {
                var stamp = (file.LastWriteTimeUtc, file.Length);
                if (_fileStamps.TryGetValue(file.FullName, out var old) && old == stamp) continue;
                _fileStamps[file.FullName] = stamp;
                if (file.Length > 8192) continue;
                try
                {
                    var snapshot = JsonSerializer.Deserialize<TankSnapshot>(File.ReadAllBytes(file.FullName), JsonOptions);
                    if (snapshot == null || string.IsNullOrWhiteSpace(snapshot.Character) || snapshot.Character.Length > 128) continue;
                    if (!double.IsFinite(snapshot.Shield) || !double.IsFinite(snapshot.Armor) || !double.IsFinite(snapshot.Hull)) continue;
                    if (snapshot.Shield is < 0 or > 100 || snapshot.Armor is < 0 or > 100 || snapshot.Hull is < 0 or > 100) continue;
                    if (snapshot.TimestampUtc.Kind != DateTimeKind.Utc || snapshot.TimestampUtc > now.AddSeconds(10) || now - snapshot.TimestampUtc > MaxAge) continue;
                    _snapshots[snapshot.Character] = snapshot;
                }
                catch (IOException) { _fileStamps.Remove(file.FullName); } // writer still busy: retry next poll
                catch (UnauthorizedAccessException) { }
                catch (JsonException) { _fileStamps.Remove(file.FullName); } // possibly a partial write
            }
        }
        if (_snapshots.Count == 0) return;
        List<string>? stale = null;
        foreach (var (key, snapshot) in _snapshots) if (now - snapshot.TimestampUtc > MaxAge) (stale ??= new()).Add(key);
        if (stale != null) foreach (var key in stale) _snapshots.Remove(key);
    }

    private static double Percent(double? currentHp, double maxHp, double fallback) =>
        currentHp.HasValue && double.IsFinite(currentHp.Value) && maxHp > 0 && currentHp.Value >= 0 && currentHp.Value <= maxHp
            ? currentHp.Value / maxHp * 100 : fallback;

    public (double Shield, double Armor, double Hull)? GetPercentages(string character, ShipProfile? profile)
    {
        if (!_snapshots.TryGetValue(character, out var s)) return null;
        return (Percent(s.ShieldCurrentHp, profile?.ShieldHp ?? 0, s.Shield),
                Percent(s.ArmorCurrentHp, profile?.ArmorHp ?? 0, s.Armor),
                Percent(s.HullCurrentHp, profile?.HullHp ?? 0, s.Hull));
    }

    public TankAlert GetAlert(string character, ShipProfile? profile, int shieldThreshold, int armorThreshold, int hullThreshold)
    {
        if (GetPercentages(character, profile) is not { } p) return TankAlert.None;
        if (p.Hull <= (profile?.HullThreshold ?? hullThreshold)) return TankAlert.Hull;
        if (p.Armor <= (profile?.ArmorThreshold ?? armorThreshold)) return TankAlert.Armor;
        if (p.Shield <= (profile?.ShieldThreshold ?? shieldThreshold)) return TankAlert.Shield;
        return TankAlert.None;
    }
}
