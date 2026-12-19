using System.IO;
using System.IO.Enumeration;
using System.Text;

namespace NagaPreview.Services;

public enum CombatAlert { None, Debuff, Damage }
// OutgoingModule: one of your modules/drones/missiles showed up working (Label = module, drone or missile name).
// ModuleFailure: a (notify) line says a module failed (Label = module name): out of capacitor, out of charges, blocked, out of range.
public enum CombatEventKind { IncomingDamage, IncomingRepair, Ewar, OutgoingModule, ModuleFailure }
// Visual alert layers, drawn as soft glows from the preview edge inward in this order.
public enum CombatEffect { Damage, Point, Web, Cap, Ecm }
public readonly record struct ActiveEffect(CombatEffect Effect, int Sequence);
public enum TankLayer { Unknown, Shield, Armor, Hull }
public readonly record struct CombatEvent(CombatEventKind Kind, double Amount, TankLayer Layer, string Label)
{
    public CombatEffect? Effect => Kind switch
    {
        CombatEventKind.IncomingDamage => CombatEffect.Damage,
        CombatEventKind.Ewar => Label switch
        {
            "SCRAM" or "POINT" => CombatEffect.Point,
            "WEB" => CombatEffect.Web,
            "NEUT" or "NOS" => CombatEffect.Cap,
            _ => CombatEffect.Ecm
        },
        _ => null
    };
}

// Reads EVE Gamelogs (Documents\EVE\logs\Gamelogs) incrementally. Never touches the game client.
//
// v0.7 changes:
//  * Only logs created/written in the last ~day are tracked, and only the newest log per character
//    is read. Old history files are never opened (the folder grows by several files per session).
//  * The folder is re-scanned every few seconds; between scans only the tracked files are checked,
//    using the length from the open handle (directory metadata lags while EVE has the file open).
//  * Lines are parsed allocation-free: EVE wraps every value in <color>/<b>/<font> markup, which is
//    stripped before matching. Direction (incoming vs outgoing) is taken from the log grammar
//    ("from" vs "to", "to you!", "repaired by") and, for neuts, the hostile line colour.
public sealed class CombatLogMonitor
{
    private sealed class LogCursor
    {
        public required string Path;
        public DateTime CreatedUtc;
        public long Offset;            // -1 = not opened yet; skip history after reading the header
        public string Character = "";
        public int HeaderLines, HeaderRules;
        public bool HeaderDone, Ignored;
        public bool Overlong;          // v0.14.2: inside a line longer than InputLimits.MaxLogLineChars: dropped up to its newline
        public readonly Decoder Decoder = new UTF8Encoding(false).GetDecoder();
        public readonly StringBuilder Pending = new();
    }

    private readonly Dictionary<string, LogCursor> _cursors = new(StringComparer.OrdinalIgnoreCase);
    private sealed class EffectState
    {
        public readonly DateTime[] Until = new DateTime[EffectCount];
        public readonly int[] Sequence = new int[EffectCount];
    }
    private const int EffectCount = 5;
    private readonly Dictionary<string, EffectState> _effects = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, DateTime>> _ewar = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _lastActivity = new(StringComparer.OrdinalIgnoreCase);
    private readonly byte[] _bytes = new byte[64 * 1024];
    private readonly char[] _chars = new char[64 * 1024 + 8];
    private readonly DateTime _startedUtc = DateTime.UtcNow;
    private long _nextScanAt;
    private bool _initialScanDone;
    private string _logDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "EVE", "logs", "Gamelogs");

    // How long an effect stays lit after each log line for it (each new line restarts the timer and
    // the flash). EVE never logs when an effect ends, so these are "assume still applied" windows.
    // Real-log spacing: neut/nos lines every ~3-15 s, point/scram lines every ~15-50 s.
    public int DamageSeconds { get; set; } = 4;
    public int PointSeconds { get; set; } = 15;
    public int WebSeconds { get; set; } = 15;
    public int CapSeconds { get; set; } = 15;
    public int EcmSeconds { get; set; } = 15;
    private int HoldSeconds(CombatEffect effect) => Math.Clamp(effect switch
    {
        CombatEffect.Damage => DamageSeconds,
        CombatEffect.Point => PointSeconds,
        CombatEffect.Web => WebSeconds,
        CombatEffect.Cap => CapSeconds,
        _ => EcmSeconds
    }, 1, 120);
    public TimeSpan ActiveWindow { get; set; } = TimeSpan.FromHours(26); // EVE restarts at daily downtime
    public TimeSpan RescanInterval { get; set; } = TimeSpan.FromSeconds(5);
    public Action<string, CombatEvent>? OnCombatEvent { get; set; }
    // v0.14.1: a line that fails to parse (or whose handler fails) is skipped and reported here, never thrown.
    public Action<Exception>? OnLineError { get; set; }
    public int SkippedLines { get; private set; }
    public int TrackedFileCount => _cursors.Values.Count(c => !c.Ignored);
    public string LogDirectory
    {
        get => _logDirectory;
        set
        {
            if (string.Equals(_logDirectory, value, StringComparison.OrdinalIgnoreCase)) return;
            _logDirectory = value; _cursors.Clear(); _initialScanDone = false; _nextScanAt = 0;
        }
    }

    // Linux: more Gamelogs folders read beside LogDirectory (EVE clients in other Wine / Proton prefixes). Logs that
    // are already in a folder when it is added count as existing: their history is skipped. Empty on Windows.
    private IReadOnlyList<string> _extraDirectories = Array.Empty<string>();
    public IReadOnlyList<string> ExtraDirectories
    {
        get => _extraDirectories;
        set
        {
            var next = (value ?? Array.Empty<string>()).ToArray();
            if (next.SequenceEqual(_extraDirectories, StringComparer.Ordinal)) return;
            _extraDirectories = next; _cursors.Clear(); _initialScanDone = false; _nextScanAt = 0;
        }
    }

    public void Poll()
    {
        long now = Environment.TickCount64;
        if (now >= _nextScanAt) { Rescan(); _nextScanAt = now + (long)RescanInterval.TotalMilliseconds; }
        foreach (var cursor in _cursors.Values) ReadNew(cursor);
    }

    private void Rescan()
    {
        var folders = LogDirectories.Combine(LogDirectory, _extraDirectories).Where(Directory.Exists).ToList();
        if (folders.Count == 0) { _cursors.Clear(); return; }
        var cutoff = DateTime.UtcNow - ActiveWindow;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool anyRead = false;
        foreach (var folder in folders)
        {
            try
            {
                // Timestamps come straight from the directory enumeration; old logs are filtered out
                // without opening them or even allocating a FileInfo.
                var recent = new FileSystemEnumerable<(string Path, DateTime Created)>(folder,
                    (ref FileSystemEntry e) => (e.ToFullPath(), LogFileTime.Created(e.FileName, e.CreationTimeUtc.UtcDateTime)),
                    new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false })
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory &&
                        e.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) &&
                        (e.LastWriteTimeUtc.UtcDateTime >= cutoff || e.CreationTimeUtc.UtcDateTime >= cutoff)
                };
                foreach (var (path, created) in recent)
                {
                    seen.Add(path);
                    if (_cursors.ContainsKey(path)) continue;
                    // Logs that existed at startup: skip their history. Logs created later: read from the start.
                    bool skipHistory = !_initialScanDone || created < _startedUtc;
                    _cursors[path] = new LogCursor { Path = path, CreatedUtc = created, Offset = skipHistory ? -1 : 0 };
                }
                anyRead = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // This folder can't be listed right now: keep following the logs already open in it.
                foreach (var key in _cursors.Keys) if (LogDirectories.Holds(folder, key)) seen.Add(key);
            }
        }
        if (!anyRead) return;
        _initialScanDone = true;
        foreach (var key in _cursors.Keys.Where(k => !seen.Contains(k)).ToArray()) _cursors.Remove(key);
    }

    private void ReadNew(LogCursor c)
    {
        if (c.Ignored) return;
        try
        {
            using var fs = new FileStream(c.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            long length = fs.Length; // from the open handle: accurate while EVE is still writing
            if (c.Offset < 0) { ReadHeader(c, fs); c.Offset = length; return; }
            if (length < c.Offset) { c.Offset = 0; c.Pending.Clear(); c.Overlong = false; c.Decoder.Reset(); }
            if (length == c.Offset) return;
            fs.Seek(c.Offset, SeekOrigin.Begin);
            long before = c.Offset;
            while (c.Offset < length && !c.Ignored)
            {
                int read = fs.Read(_bytes, 0, (int)Math.Min(_bytes.Length, length - c.Offset));
                if (read <= 0) break;
                c.Offset += read;
                int count = c.Decoder.GetChars(_bytes, 0, read, _chars, 0, flush: false);
                ConsumeChars(c, count);
            }
            // Any new line in a character's game log counts as activity (used by idle auto-minimize).
            if (c.Offset > before && c.Character.Length > 0 && !c.Ignored) _lastActivity[c.Character] = DateTime.UtcNow;
        }
        catch (FileNotFoundException) { c.Ignored = true; }
        catch (DirectoryNotFoundException) { c.Ignored = true; }
        catch (IOException) { }               // e.g. OneDrive placeholder not available right now
        catch (UnauthorizedAccessException) { }
    }

    private void ReadHeader(LogCursor c, FileStream fs)
    {
        var decoder = new UTF8Encoding(false).GetDecoder();
        int read = fs.Read(_bytes, 0, 4096);
        int count = decoder.GetChars(_bytes, 0, Math.Max(read, 0), _chars, 0, flush: true);
        int start = 0;
        for (int i = 0; i <= count && !c.HeaderDone; i++)
        {
            if (i < count && _chars[i] != '\n') continue;
            HeaderLine(c, _chars.AsSpan(start, i - start));
            start = i + 1;
        }
        if (!c.HeaderDone) { c.HeaderDone = true; if (c.Character.Length == 0) c.Ignored = true; }
    }

    // v0.14.2: a line is never buffered past InputLimits.MaxLogLineChars. A longer line (or a file that never writes
    // a newline) is counted once, dropped up to its next newline, and reading carries on with the line after it.
    private void ConsumeChars(LogCursor c, int count)
    {
        int lineStart = 0;
        for (int i = 0; i < count; i++)
        {
            if (_chars[i] != '\n') continue;
            int length = i - lineStart;
            if (c.Overlong) c.Overlong = false;   // the end of a line that was already dropped
            else if (c.Pending.Length + length > InputLimits.MaxLogLineChars) { c.Pending.Clear(); SkipLongLine(); }
            else if (c.Pending.Length > 0)
            {
                c.Pending.Append(_chars, lineStart, length);
                var joined = c.Pending.ToString();
                c.Pending.Clear();
                HandleLine(c, joined.AsSpan());
            }
            else HandleLine(c, _chars.AsSpan(lineStart, length));
            lineStart = i + 1;
            if (c.Ignored) return;
        }
        if (lineStart < count && !c.Overlong)
        {
            int rest = count - lineStart;
            if (c.Pending.Length + rest > InputLimits.MaxLogLineChars) { c.Pending.Clear(); c.Overlong = true; SkipLongLine(); }
            else c.Pending.Append(_chars, lineStart, rest);
        }
    }

    private void SkipLongLine()
    {
        SkippedLines++;
        OnLineError?.Invoke(new InvalidDataException($"A game log line longer than {InputLimits.MaxLogLineChars} characters was skipped."));
    }

    private void HandleLine(LogCursor c, ReadOnlySpan<char> line)
    {
        if (line.Length > 0 && line[^1] == '\r') line = line[..^1];
        if (!c.HeaderDone) { HeaderLine(c, line); return; }
        if (c.Character.Length == 0) return;
        try
        {
            var parsed = Parse(line);
            if (parsed is not { } e) return;
            Raise(c.Character, e);
            OnCombatEvent?.Invoke(c.Character, e);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SkippedLines++;
            OnLineError?.Invoke(ex);
        }
    }

    private void HeaderLine(LogCursor c, ReadOnlySpan<char> line)
    {
        var t = line.Trim().TrimStart('﻿').Trim();
        if (t.StartsWith("-----"))
        {
            if (++c.HeaderRules >= 2) FinishHeader(c);
        }
        else if (t.StartsWith("Listener:", StringComparison.OrdinalIgnoreCase))
            c.Character = t["Listener:".Length..].Trim().ToString();
        if (!c.HeaderDone && ++c.HeaderLines > 30) FinishHeader(c);
    }

    private void FinishHeader(LogCursor c)
    {
        c.HeaderDone = true;
        if (c.Character.Length == 0) { c.Ignored = true; return; } // pre-login / character-select log
        // A character only ever writes to its newest log; stop reading older sessions.
        foreach (var other in _cursors.Values)
        {
            if (ReferenceEquals(other, c) || other.Ignored || !other.Character.Equals(c.Character, StringComparison.OrdinalIgnoreCase)) continue;
            if (other.CreatedUtc <= c.CreatedUtc) other.Ignored = true; else { c.Ignored = true; return; }
        }
    }

    // ---------- parsing (static and allocation-free so it can be unit-tested against real logs) ----------
    private const string CombatTag = "(combat) ";
    private const string OutgoingDamageColor = "<color=0xff00ffff>";
    private const string HostileColor = "<color=0xffe57f7f>";

    private const string NotifyTag = "(notify) ";

    public static CombatEvent? Parse(ReadOnlySpan<char> line)
    {
        int start = line.IndexOf(CombatTag.AsSpan(), StringComparison.Ordinal);
        if (start < 0)
        {
            int notify = line.IndexOf(NotifyTag.AsSpan(), StringComparison.Ordinal);
            return notify < 0 ? null : ParseNotify(line[(notify + NotifyTag.Length)..]);
        }
        var body = line[(start + CombatTag.Length)..];
        bool outgoingHit = body.StartsWith(OutgoingDamageColor, StringComparison.Ordinal);
        bool hostile = body.StartsWith(HostileColor, StringComparison.Ordinal);
        Span<char> buffer = body.Length <= 2048 ? stackalloc char[body.Length] : new char[body.Length];
        var text = StripMarkup(body, buffer);

        // Your hits: "463 to <target> - Focused Medium Pulse Laser II - Hits" (missiles show the missile, drones the drone).
        if (outgoingHit) return Outgoing(WeaponOf(text));
        int misses = text.IndexOf(" misses ", StringComparison.Ordinal);
        if (misses >= 0)
        {
            // "Your group of 280mm Howitzer Artillery II misses X completely - 280mm Howitzer Artillery II"
            if (!text.StartsWith("Your ", StringComparison.Ordinal)) return null; // someone missing you
            var named = LastSegment(text);
            if (named.IsEmpty)
            {
                // v0.14.1: "Your misses ..." (nothing between "Your" and "misses") used to cut past the end and crash.
                named = misses > 5 ? text[5..misses] : default;
                if (named.StartsWith("group of ", StringComparison.Ordinal)) named = named[9..];
            }
            return Outgoing(named);
        }
        if (TryLeadingNumber(text, out var amount, out var rest))
        {
            if (rest.StartsWith(" from ", StringComparison.Ordinal))
                return new CombatEvent(CombatEventKind.IncomingDamage, amount, TankLayer.Unknown, "DAMAGE");
            if (rest.StartsWith(" remote ", StringComparison.Ordinal))
            {
                var r = rest[8..];
                var layer = r.StartsWith("shield ", StringComparison.OrdinalIgnoreCase) ? TankLayer.Shield
                          : r.StartsWith("armor ", StringComparison.OrdinalIgnoreCase) || r.StartsWith("armour ", StringComparison.OrdinalIgnoreCase) ? TankLayer.Armor
                          : r.StartsWith("hull ", StringComparison.OrdinalIgnoreCase) || r.StartsWith("structure ", StringComparison.OrdinalIgnoreCase) ? TankLayer.Hull
                          : TankLayer.Unknown;
                if (layer != TankLayer.Unknown && (r.IndexOf(" repaired by ", StringComparison.Ordinal) >= 0 || r.IndexOf(" boosted by ", StringComparison.Ordinal) >= 0))
                    return new CombatEvent(CombatEventKind.IncomingRepair, amount, layer, "REP");
                // Your remote reps / boosts / cap transfers: "416 remote armor repaired to X - Medium Remote Armor Repairer II"
                if (r.IndexOf(" to ", StringComparison.Ordinal) >= 0) return Outgoing(LastSegment(text));
                return null;
            }
            if (rest.StartsWith(" GJ energy neutralized ", StringComparison.Ordinal))
                return hostile ? Ewar("NEUT") : Outgoing(LastSegment(text));
            return null;
        }
        if (text.StartsWith("Warp scramble attempt from ", StringComparison.Ordinal) && text.EndsWith(" to you!", StringComparison.Ordinal)) return Ewar("SCRAM");
        if (text.StartsWith("Warp disruption attempt from ", StringComparison.Ordinal) && text.EndsWith(" to you!", StringComparison.Ordinal)) return Ewar("POINT");
        if (text.StartsWith("Warp scramble attempt from you to ", StringComparison.Ordinal)) return Outgoing("Warp scramble");
        if (text.StartsWith("Warp disruption attempt from you to ", StringComparison.Ordinal)) return Outgoing("Warp disruption");
        if (text.StartsWith("You're jammed by ", StringComparison.Ordinal)) return Ewar("JAM");
        if (text.StartsWith("Your target locks broken by ", StringComparison.Ordinal)) return Ewar("BURST JAM");
        if (text.StartsWith("-", StringComparison.Ordinal) && text.IndexOf(" GJ energy drained to ", StringComparison.Ordinal) >= 0) return Ewar("NOS");
        // Your nosferatu: "+12 GJ energy drained from X - Small Energy Nosferatu II"
        if (text.StartsWith("+", StringComparison.Ordinal) && text.IndexOf(" GJ energy drained from ", StringComparison.Ordinal) >= 0) return Outgoing(LastSegment(text));
        return null;
    }

    // Module failure notices in the (notify) channel.
    private static CombatEvent? ParseNotify(ReadOnlySpan<char> body)
    {
        if (body.Length < 12) return null;
        Span<char> buffer = body.Length <= 2048 ? stackalloc char[body.Length] : new char[body.Length];
        var text = StripMarkup(body, buffer);
        int i;
        if ((i = text.IndexOf(" requires ", StringComparison.Ordinal)) > 0 && text.IndexOf("units of charge", StringComparison.Ordinal) > i)
            return Failure(text[..i]);                                   // out of capacitor
        if ((i = text.IndexOf(" has run out of charges", StringComparison.Ordinal)) > 0)
            return Failure(text[..i]);                                   // out of ammo / paste / cap charges
        const string blocked = "External factors are preventing your ";
        if (text.StartsWith(blocked, StringComparison.Ordinal) && (i = text.IndexOf(" from responding", StringComparison.Ordinal)) > blocked.Length)
            return Failure(text[blocked.Length..i]);
        const string range = " is too far away to use your ";
        if ((i = text.IndexOf(range, StringComparison.Ordinal)) > 0)
        {
            var after = text[(i + range.Length)..];
            int on = after.IndexOf(" on,", StringComparison.Ordinal);
            if (on > 0) return Failure(after[..on]);                     // target out of module range
        }
        return null;
    }

    private static readonly string[] HitQualities = { "Hits", "Penetrates", "Smashes", "Grazes", "Glances Off", "Wrecks", "Misses" };

    private static ReadOnlySpan<char> LastSegment(ReadOnlySpan<char> text)
    {
        int i = text.LastIndexOf(" - ".AsSpan(), StringComparison.Ordinal);
        return i < 0 ? default : text[(i + 3)..].Trim();
    }

    // "... - <weapon> - Hits": the weapon is the segment before the hit quality.
    private static ReadOnlySpan<char> WeaponOf(ReadOnlySpan<char> text)
    {
        int i = text.LastIndexOf(" - ".AsSpan(), StringComparison.Ordinal);
        if (i < 0) return default;
        var last = text[(i + 3)..].Trim();
        foreach (var quality in HitQualities)
            if (last.Equals(quality, StringComparison.Ordinal))
            {
                var head = text[..i];
                int j = head.LastIndexOf(" - ".AsSpan(), StringComparison.Ordinal);
                return j < 0 ? default : head[(j + 3)..].Trim();
            }
        return last;
    }

    private static CombatEvent? Outgoing(ReadOnlySpan<char> module) =>
        module.IsEmpty ? null : new CombatEvent(CombatEventKind.OutgoingModule, 0, TankLayer.Unknown, module.ToString());

    private static CombatEvent? Failure(ReadOnlySpan<char> module)
    {
        module = module.Trim();
        return module.IsEmpty || module.Length > 120 ? null : new CombatEvent(CombatEventKind.ModuleFailure, 0, TankLayer.Unknown, module.ToString());
    }

    private static CombatEvent Ewar(string label) => new(CombatEventKind.Ewar, 0, TankLayer.Unknown, label);

    private static ReadOnlySpan<char> StripMarkup(ReadOnlySpan<char> source, Span<char> destination)
    {
        int n = 0; bool inTag = false;
        foreach (var ch in source)
        {
            if (inTag) { if (ch == '>') inTag = false; continue; }
            if (ch == '<') { inTag = true; continue; }
            destination[n++] = ch;
        }
        return destination[..n].Trim();
    }

    private static bool TryLeadingNumber(ReadOnlySpan<char> text, out double value, out ReadOnlySpan<char> rest)
    {
        value = 0; rest = default;
        int i = 0; long whole = 0;
        while (i < text.Length && (char.IsAsciiDigit(text[i]) || (text[i] == ',' && i > 0)))
        {
            if (text[i] != ',') { whole = whole * 10 + (text[i] - '0'); if (whole > 1_000_000_000) return false; }
            i++;
        }
        if (i == 0) return false;
        value = whole; rest = text[i..];
        return true;
    }

    // ---------- alerts ----------
    private void Raise(string character, CombatEvent e)
    {
        if (e.Effect is not { } effect) return;
        var now = DateTime.UtcNow;
        var until = now.AddSeconds(HoldSeconds(effect));
        if (!_effects.TryGetValue(character, out var state)) _effects[character] = state = new EffectState();
        state.Until[(int)effect] = until;
        state.Sequence[(int)effect]++; // every new log line restarts that layer's flash
        if (e.Kind == CombatEventKind.Ewar)
        {
            if (!_ewar.TryGetValue(character, out var labels)) _ewar[character] = labels = new(StringComparer.Ordinal);
            labels[e.Label] = until;
        }
    }

    // Test hook for the "Test combat alerts" button: lights one layer as if its log line had arrived.
    public void Simulate(string character, CombatEffect effect) => Raise(character, effect switch
    {
        CombatEffect.Damage => new CombatEvent(CombatEventKind.IncomingDamage, 0, TankLayer.Unknown, "DAMAGE"),
        CombatEffect.Point => new CombatEvent(CombatEventKind.Ewar, 0, TankLayer.Unknown, "SCRAM"),
        CombatEffect.Web => new CombatEvent(CombatEventKind.Ewar, 0, TankLayer.Unknown, "WEB"),
        CombatEffect.Cap => new CombatEvent(CombatEventKind.Ewar, 0, TankLayer.Unknown, "NEUT"),
        _ => new CombatEvent(CombatEventKind.Ewar, 0, TankLayer.Unknown, "JAM")
    });

    public void ClearAlerts() { _effects.Clear(); _ewar.Clear(); }

    // When this character's game log last received a line (since Naga Preview started), or null.
    public DateTime? GetLastActivity(string character) => _lastActivity.TryGetValue(character, out var t) ? t : null;

    // Active layers for a character in ring order (outermost first); Sequence changes on every new log line.
    public void GetActiveEffects(string character, List<ActiveEffect> into)
    {
        into.Clear();
        if (!_effects.TryGetValue(character, out var state)) return;
        var now = DateTime.UtcNow;
        for (int i = 0; i < EffectCount; i++)
            if (state.Until[i] > now) into.Add(new ActiveEffect((CombatEffect)i, state.Sequence[i]));
    }

    // Summary used by the log-replay test: red if damage is lit, otherwise orange-class if any EWAR is lit.
    public CombatAlert GetAlert(string character)
    {
        if (!_effects.TryGetValue(character, out var state)) return CombatAlert.None;
        var now = DateTime.UtcNow;
        if (state.Until[(int)CombatEffect.Damage] > now) return CombatAlert.Damage;
        for (int i = 1; i < EffectCount; i++) if (state.Until[i] > now) return CombatAlert.Debuff;
        return CombatAlert.None;
    }

    private static readonly string[] EwarOrder = { "SCRAM", "POINT", "WEB", "JAM", "BURST JAM", "NEUT", "NOS" };
    // Currently active EWAR labels on this character, in display order (SCRAM, POINT, WEB, JAM, BURST JAM, NEUT, NOS).
    public void GetEwarLabels(string character, List<string> into)
    {
        into.Clear();
        if (!_ewar.TryGetValue(character, out var labels) || labels.Count == 0) return;
        var now = DateTime.UtcNow;
        foreach (var label in EwarOrder)
            if (labels.TryGetValue(label, out var until) && until > now) into.Add(label);
    }

    // Short label of currently active EWAR on this character, e.g. "SCRAM NEUT"; empty when none.
    public string GetEwarLabel(string character)
    {
        if (!_ewar.TryGetValue(character, out var labels) || labels.Count == 0) return "";
        var now = DateTime.UtcNow;
        string result = "";
        foreach (var label in EwarOrder)
            if (labels.TryGetValue(label, out var until))
            {
                if (until > now) result = result.Length == 0 ? label : result + " " + label;
                else labels.Remove(label);
            }
        return result;
    }
}
