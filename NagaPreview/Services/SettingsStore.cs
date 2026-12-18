using System.IO;
using System.Text.Json;
using NagaPreview.Models;
namespace NagaPreview.Services;
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly string PathName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NagaPreview", "settings.json");

    // %LOCALAPPDATA%\NagaPreview (settings.json, and v0.14's Sounds folder).
    public static string DataFolder => Path.GetDirectoryName(PathName)!;

    public static Settings Load()
    {
        Settings settings;
        try { settings = File.Exists(PathName) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathName), Options) ?? new Settings() : new Settings(); }
        catch { settings = new Settings(); }
        settings.ShipProfiles ??= new();
        settings.CharacterShipProfiles = new(settings.CharacterShipProfiles ?? new(), StringComparer.OrdinalIgnoreCase);
        // v0.6 keyed positions by "PID:title", which never matched again after a client restart and
        // grew settings.json every session. Keep only character-name keys.
        settings.Positions = (settings.Positions ?? new())
            .Where(p => p.Key.StartsWith("char:", StringComparison.Ordinal))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        settings.Hotkeys ??= HotkeyBinding.Defaults();
        settings.NeverMinimize ??= new();
        settings.IntelChannels ??= new();
        settings.IntelChannels.RemoveAll(c => string.IsNullOrWhiteSpace(c.Name));
        settings.CharacterModules = new((settings.CharacterModules ?? new())
            .Where(p => p.Value != null)
            .ToDictionary(p => p.Key, p => p.Value.Where(m => m != null && !string.IsNullOrEmpty(m.Key)).ToList()), StringComparer.OrdinalIgnoreCase);
        settings.ModuleIconSize = Math.Clamp(settings.ModuleIconSize, 14, 48);
        settings.ClientOrder = (settings.ClientOrder ?? new())
            .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        settings.RackViews = new((settings.RackViews ?? new())
            .Where(p => p.Value != null)
            .ToDictionary(p => p.Key, p => p.Value), StringComparer.OrdinalIgnoreCase);
        foreach (var view in settings.RackViews.Values) view.Normalize();
        settings.RackViewHeight = Math.Clamp(settings.RackViewHeight, 30, 240);
        settings.LastKnownSpace = new((settings.LastKnownSpace ?? new())
            .Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value))
            .ToDictionary(p => p.Key, p => p.Value), StringComparer.OrdinalIgnoreCase);
        settings.AbyssalIntelJumps = Math.Clamp(settings.AbyssalIntelJumps, 0, 5);
        settings.WormholeIntelJumps = Math.Clamp(settings.WormholeIntelJumps, 0, 5);
        settings.KillboardJumps = Math.Clamp(settings.KillboardJumps, 0, 5);
        settings.AlertSounds = new((settings.AlertSounds ?? new())
            .Where(p => p.Value != null)
            .ToDictionary(p => p.Key, p => p.Value), StringComparer.OrdinalIgnoreCase);
        SoundCatalog.Normalize(settings.AlertSounds);
        return settings;
    }

    public static void Save(Settings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            // Write to a temp file and swap it in, so a crash mid-write cannot wipe profiles.
            var temp = PathName + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
            File.Move(temp, PathName, overwrite: true);
        }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
