using System.IO;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;

namespace NagaPreview.Services;

public readonly record struct ChatMessage(string Channel, string Listener, string Timestamp, string Sender, string Text);

// Reads EVE chat logs (Documents\EVE\logs\Chatlogs, UTF-16): the Local channel of each character to
// know which system it is in, and selected intel channels for new reports. Read-only, like the game logs.
// File names look like "I. Ftn Intel_20261123_122048_1288855542.txt" (channel_date_time_characterID).
public sealed class ChatLogMonitor
{
    private sealed class Cursor
    {
        public required string Path;
        public required string Channel;
        public required string CharacterId;
        public DateTime CreatedUtc;
        public long Offset;            // -1: read the header, then skip to the end (history is ignored)
        public string Listener = "";
        public bool HeaderDone, Ignored;
        public bool Overlong;          // v0.14.2: inside a line longer than InputLimits.MaxLogLineChars: dropped up to its newline
        public Encoding Encoding = Encoding.Unicode;
        public Decoder? Decoder;
        public readonly StringBuilder Pending = new();
    }

    private static readonly Regex FileName = new(@"^(?<channel>.+)_(?<date>\d{8})_(?<time>\d{6})(?:_(?<id>\d+))?\.txt$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Line = new(@"^\[ (?<ts>\d{4}\.\d\d\.\d\d \d\d:\d\d:\d\d) \] (?<sender>.+?) > (?<text>.*)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private const string SystemChange = "Channel changed to Local : ";

    private readonly Dictionary<string, Cursor> _cursors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _systems = new(StringComparer.OrdinalIgnoreCase); // listener -> system
    private readonly Dictionary<string, string> _lastKnown = new(StringComparer.OrdinalIgnoreCase); // listener -> last known-space system
    private readonly Dictionary<string, DateTime> _channelSince = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seenChannels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _recentKeys = new();
    private readonly HashSet<string> _recentSet = new();
    private readonly byte[] _bytes = new byte[64 * 1024];
    private readonly char[] _chars = new char[64 * 1024 + 8];
    private HashSet<string> _intelChannels = new(StringComparer.OrdinalIgnoreCase);
    private long _nextScanAt;
    private string _directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "EVE", "logs", "Chatlogs");

    public TimeSpan ActiveWindow { get; set; } = TimeSpan.FromHours(26);
    public TimeSpan RescanInterval { get; set; } = TimeSpan.FromSeconds(5);
    public Action<ChatMessage>? OnIntelMessage { get; set; }
    public Action<string, string>? OnSystemChanged { get; set; } // listener, system

    public string Directory
    {
        get => _directory;
        set { if (!string.Equals(_directory, value, StringComparison.OrdinalIgnoreCase)) { _directory = value; _cursors.Clear(); _nextScanAt = 0; } }
    }

    // Linux: more Chatlogs folders read beside Directory (EVE clients in other Wine / Proton prefixes). Empty on Windows.
    private IReadOnlyList<string> _extraDirectories = Array.Empty<string>();
    public IReadOnlyList<string> ExtraDirectories
    {
        get => _extraDirectories;
        set
        {
            var next = (value ?? Array.Empty<string>()).ToArray();
            if (next.SequenceEqual(_extraDirectories, StringComparer.Ordinal)) return;
            _extraDirectories = next; _cursors.Clear(); _nextScanAt = 0;
        }
    }

    public IReadOnlyDictionary<string, string> CurrentSystems => _systems;
    // The last system on the stargate map each character was in (it stays put while they're in a wormhole or
    // abyssal pocket). Needs IsKnownSpace; read from the whole Local log, so it survives entering J-space mid-session.
    public IReadOnlyDictionary<string, string> LastKnownSpace => _lastKnown;
    public Func<string, bool>? IsKnownSpace { get; set; }
    public Action<Exception>? OnLineError { get; set; }
    public int SkippedLines { get; private set; }
    // Channel names seen in recent chat logs (for the "add channel" suggestions).
    public IReadOnlyCollection<string> SeenChannels => _seenChannels;
    public int TrackedFileCount => _cursors.Values.Count(c => !c.Ignored);

    public void SetIntelChannels(IEnumerable<string> channels)
    {
        var next = new HashSet<string>(channels.Select(c => c.Trim()).Where(c => c.Length > 0), StringComparer.OrdinalIgnoreCase);
        // A channel added now starts from "now": its history is not replayed as fresh intel.
        foreach (var c in next) if (!_intelChannels.Contains(c)) _channelSince[c] = DateTime.UtcNow;
        foreach (var key in _cursors.Where(kv => !kv.Value.Channel.Equals("Local", StringComparison.OrdinalIgnoreCase) && !next.Contains(kv.Value.Channel)).Select(kv => kv.Key).ToArray())
            _cursors.Remove(key);
        _intelChannels = next;
        _nextScanAt = 0;
    }

    public void Poll()
    {
        long now = Environment.TickCount64;
        if (now >= _nextScanAt) { Rescan(); _nextScanAt = now + (long)RescanInterval.TotalMilliseconds; }
        foreach (var cursor in _cursors.Values) Read(cursor);
    }

    private void Rescan()
    {
        var folders = LogDirectories.Combine(_directory, _extraDirectories).Where(System.IO.Directory.Exists).ToList();
        if (folders.Count == 0) { _cursors.Clear(); return; }
        var cutoff = DateTime.UtcNow - ActiveWindow;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var newest = new Dictionary<(string, string), (string Path, DateTime Created)>();
        bool anyRead = false;
        foreach (var folder in folders)
        {
            try
            {
                var recent = new FileSystemEnumerable<(string Path, string Name, DateTime Created)>(folder,
                    (ref FileSystemEntry e) => (e.ToFullPath(), e.FileName.ToString(), LogFileTime.Created(e.FileName, e.CreationTimeUtc.UtcDateTime)),
                    new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false })
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory &&
                        e.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) &&
                        (e.LastWriteTimeUtc.UtcDateTime >= cutoff || e.CreationTimeUtc.UtcDateTime >= cutoff)
                };
                foreach (var (path, name, created) in recent)
                {
                    var m = FileName.Match(name);
                    if (!m.Success) continue;
                    var channel = m.Groups["channel"].Value;
                    _seenChannels.Add(channel);
                    bool isLocal = channel.Equals("Local", StringComparison.OrdinalIgnoreCase);
                    if (!isLocal && !_intelChannels.Contains(channel)) continue;
                    // Only the newest log per channel and character is live (across all folders).
                    var key = (channel.ToUpperInvariant(), m.Groups["id"].Value);
                    if (!newest.TryGetValue(key, out var best) || created > best.Created) newest[key] = (path, created);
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

        foreach (var ((channel, id), file) in newest)
        {
            seen.Add(file.Path);
            if (_cursors.ContainsKey(file.Path)) continue;
            bool isLocal = channel == "LOCAL";
            var since = _channelSince.GetValueOrDefault(channel, DateTime.MinValue);
            // Local: read the whole file to find the current system. Intel: only lines written from now on,
            // unless the log was created after we started watching that channel.
            bool skipHistory = !isLocal && file.Created < since;
            var original = _intelChannels.FirstOrDefault(c => c.Equals(channel, StringComparison.OrdinalIgnoreCase)) ?? "Local";
            _cursors[file.Path] = new Cursor { Path = file.Path, Channel = original, CharacterId = id, CreatedUtc = file.Created, Offset = skipHistory ? -1 : 0 };
        }
        foreach (var key in _cursors.Keys.Where(k => !seen.Contains(k)).ToArray()) _cursors.Remove(key);
    }

    private void Read(Cursor c)
    {
        if (c.Ignored) return;
        try
        {
            using var fs = new FileStream(c.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            long length = fs.Length;
            if (c.Decoder == null) DetectEncoding(c, fs);
            if (c.Offset < 0)
            {
                ReadHeader(c, fs);
                c.Offset = length - (length - Preamble(c)) % BytesPerUnit(c); // stay on a character boundary
                c.Decoder!.Reset();
                return;
            }
            if (length < c.Offset) { c.Offset = 0; c.Pending.Clear(); c.Overlong = false; c.Decoder!.Reset(); }
            if (length == c.Offset) return;
            if (c.Offset == 0) c.Offset = Preamble(c);
            fs.Seek(c.Offset, SeekOrigin.Begin);
            while (c.Offset < length)
            {
                int read = fs.Read(_bytes, 0, (int)Math.Min(_bytes.Length, length - c.Offset));
                if (read <= 0) break;
                c.Offset += read;
                int count = c.Decoder!.GetChars(_bytes, 0, read, _chars, 0, flush: false);
                Consume(c, count);
            }
        }
        catch (FileNotFoundException) { c.Ignored = true; }
        catch (DirectoryNotFoundException) { c.Ignored = true; }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static int BytesPerUnit(Cursor c) => c.Encoding is UnicodeEncoding ? 2 : 1;
    private static int Preamble(Cursor c) => c.Encoding is UnicodeEncoding ? 2 : c.Encoding is UTF8Encoding ? 3 : 0;

    private static void DetectEncoding(Cursor c, FileStream fs)
    {
        Span<byte> bom = stackalloc byte[3];
        int n = fs.Read(bom);
        fs.Seek(0, SeekOrigin.Begin);
        if (n >= 3 && bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF) c.Encoding = new UTF8Encoding(false);
        else if (n >= 2 && bom[0] == 0xFF && bom[1] == 0xFE) c.Encoding = new UnicodeEncoding(false, false);
        else c.Encoding = new UnicodeEncoding(false, false); // EVE writes UTF-16LE
        c.Decoder = c.Encoding.GetDecoder();
    }

    private void ReadHeader(Cursor c, FileStream fs)
    {
        fs.Seek(Preamble(c), SeekOrigin.Begin);
        int read = fs.Read(_bytes, 0, 4096);
        var text = c.Encoding.GetString(_bytes, 0, Math.Max(0, read - read % BytesPerUnit(c)));
        foreach (var raw in text.Split('\n'))
        {
            if (HeaderLine(c, raw)) break;
        }
        c.HeaderDone = true;
    }

    // Returns true once the header is complete.
    private static bool HeaderLine(Cursor c, string raw)
    {
        var t = raw.Replace("\uFEFF", "").Trim();
        if (t.StartsWith("Listener:", StringComparison.OrdinalIgnoreCase)) c.Listener = t["Listener:".Length..].Trim();
        return t.StartsWith("Session started:", StringComparison.OrdinalIgnoreCase);
    }

    // v0.14.2: a line is never buffered past InputLimits.MaxLogLineChars. A longer line (or a file that never writes
    // a newline) is counted once, dropped up to its next newline, and reading carries on with the line after it.
    private void Consume(Cursor c, int count)
    {
        int start = 0;
        for (int i = 0; i < count; i++)
        {
            if (_chars[i] != '\n') continue;
            int length = i - start;
            if (c.Overlong) c.Overlong = false;   // the end of a line that was already dropped
            else if (c.Pending.Length + length > InputLimits.MaxLogLineChars) { c.Pending.Clear(); SkipLongLine(); }
            else
            {
                string line;
                if (c.Pending.Length > 0) { c.Pending.Append(_chars, start, length); line = c.Pending.ToString(); c.Pending.Clear(); }
                else line = new string(_chars, start, length);
                try { HandleLine(c, line); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { SkippedLines++; OnLineError?.Invoke(ex); }   // v0.14.1: skip, never throw
            }
            start = i + 1;
        }
        if (start < count && !c.Overlong)
        {
            int rest = count - start;
            if (c.Pending.Length + rest > InputLimits.MaxLogLineChars) { c.Pending.Clear(); c.Overlong = true; SkipLongLine(); }
            else c.Pending.Append(_chars, start, rest);
        }
    }

    private void SkipLongLine()
    {
        SkippedLines++;
        OnLineError?.Invoke(new InvalidDataException($"A chat log line longer than {InputLimits.MaxLogLineChars} characters was skipped."));
    }

    private void HandleLine(Cursor c, string raw)
    {
        if (!c.HeaderDone) { if (HeaderLine(c, raw)) c.HeaderDone = true; return; }
        var text = raw.Replace("\uFEFF", "").TrimEnd('\r').Trim();
        if (text.Length == 0 || text[0] != '[') return;
        var m = Line.Match(text);
        if (!m.Success || c.Listener.Length == 0) return;
        var sender = m.Groups["sender"].Value;
        var body = m.Groups["text"].Value;
        bool isLocal = c.Channel.Equals("Local", StringComparison.OrdinalIgnoreCase);
        if (isLocal)
        {
            if (sender == "EVE System" && body.StartsWith(SystemChange, StringComparison.Ordinal))
            {
                var system = body[SystemChange.Length..].Trim();
                if (IsKnownSpace?.Invoke(system) == true) _lastKnown[c.Listener] = system;
                if (!_systems.TryGetValue(c.Listener, out var old) || old != system)
                {
                    _systems[c.Listener] = system;
                    OnSystemChanged?.Invoke(c.Listener, system);
                }
            }
            return;
        }
        if (sender == "EVE System") return; // MOTD etc.
        // Several of your characters in the same intel channel each log the same line: report it once.
        var key = $"{c.Channel}|{m.Groups["ts"].Value}|{sender}|{body}";
        if (!_recentSet.Add(key)) return;
        _recentKeys.Enqueue(key);
        if (_recentKeys.Count > 500) _recentSet.Remove(_recentKeys.Dequeue());
        OnIntelMessage?.Invoke(new ChatMessage(c.Channel, c.Listener, m.Groups["ts"].Value, sender, body));
    }
}
