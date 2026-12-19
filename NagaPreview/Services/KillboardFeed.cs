using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
namespace NagaPreview.Services;

// One kill as Naga Preview keeps it: only what an alert needs. Deleted 15 minutes after it was downloaded.
public readonly record struct KillRecord(long KillId, int SystemId, DateTime KillTimeUtc, DateTime ReceivedUtc,
    int ShipTypeId, int Attackers, double Value, bool Npc);

public enum KillFeedState { Off, Connecting, Live, Paused, Offline }

// What one request returned. Status 0 = no answer (network error or timeout).
public readonly record struct FetchResult(int Status, string? Body, TimeSpan? RetryAfter = null, string? Error = null);

// v0.14 Killboard intel: reads zKillboard's public kill feed (R2Z2), one file per kill, and keeps a small
// summary of each kill in memory. Built to be gentle and to keep nothing:
//  - never more than 1 request per second (zKillboard allows 15), every request through one gate;
//  - waits 6 seconds after "no new kill yet" (404), as zKillboard asks;
//  - starts at the newest kill (no backlog) and, if it ever falls 5+ minutes behind, skips to the newest;
//  - if zKillboard answers 403/429 it pauses (Retry-After, else 5 minutes doubling to an hour);
//    network errors wait 30 seconds doubling to 10 minutes;
//  - every kill is deleted 15 minutes after it was downloaded, nothing is written to disk, Stop() clears all;
//  - v0.14.2: only https://r2z2.zkillboard.com/ephemeral/ is ever requested (no redirects); a response is read in
//    pieces and abandoned once it passes 2 MB after decompression (4 KB for sequence.json); a whole request,
//    headers and body, is cut off after 20 seconds; the text must be valid UTF-8 and JSON no deeper than 24 levels.
public sealed class KillboardFeed : IDisposable
{
    public const string BaseUrl = "https://r2z2.zkillboard.com/ephemeral/";
    public static readonly TimeSpan MinRequestGap = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan NotFoundWait = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan Retention = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan LimitPauseStart = TimeSpan.FromMinutes(5), LimitPauseMax = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan ErrorWaitStart = TimeSpan.FromSeconds(30), ErrorWaitMax = TimeSpan.FromMinutes(10);
    public const int MaxBacklog = 300;            // kills behind the newest before skipping ahead (~5 minutes)
    public const int BacklogCheckEvery = 60;      // downloads between "how far behind are we?" checks
    public const int GapCheckAfterMisses = 3;     // 404s in a row before checking whether that kill was skipped

    private readonly Func<string, CancellationToken, Task<FetchResult>> _fetch;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<DateTime> _now;
    private readonly object _lock = new();
    private readonly List<KillRecord> _kills = new();
    private readonly List<KillRecord> _fresh = new();     // received but not yet handed to the window
    private readonly HashSet<long> _held = new();
    private CancellationTokenSource? _cts;
    private DateTime _lastRequestUtc = DateTime.MinValue;

    private KillFeedState _state = KillFeedState.Off;
    private DateTime? _pausedUntil, _lastKillUtc;
    private long _requests, _bytes, _skipped, _sequence;
    private string? _problem;

    public KillboardFeed(Func<string, CancellationToken, Task<FetchResult>>? fetch = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null, Func<DateTime>? now = null)
    {
        _fetch = fetch ?? HttpFetch;
        _delay = delay ?? Task.Delay;
        _now = now ?? (() => DateTime.UtcNow);
    }

    public readonly record struct Stats(KillFeedState State, long Requests, long Bytes, int KillsHeld, DateTime? LastKillUtc,
        DateTime? PausedUntil, long SkippedBehind, string? Problem, long Sequence);

    public Stats Snapshot()
    {
        lock (_lock)
        {
            PurgeLocked();
            return new Stats(_state, _requests, _bytes, _kills.Count, _lastKillUtc, _pausedUntil, _skipped, _problem, _sequence);
        }
    }

    public bool Running => _cts != null;

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        SetState(KillFeedState.Connecting);
        var token = _cts.Token;
        _ = Task.Run(() => RunAsync(token));
    }

    // Stops downloading and deletes every kill held.
    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        lock (_lock)
        {
            _kills.Clear(); _fresh.Clear(); _held.Clear();
            _state = KillFeedState.Off; _pausedUntil = null; _problem = null; _lastKillUtc = null;
        }
    }

    public void Dispose() => Stop();

    // Kills received since the last call (already within the 15-minute window).
    public void DrainFresh(List<KillRecord> into)
    {
        lock (_lock)
        {
            PurgeLocked();
            into.AddRange(_fresh);
            _fresh.Clear();
        }
    }

    // Deletes everything downloaded more than 15 minutes ago (also runs on every loop and every read).
    public void Purge() { lock (_lock) PurgeLocked(); }

    private void PurgeLocked()
    {
        var cutoff = _now() - Retention;
        if (_kills.Count == 0 || _kills[0].ReceivedUtc > cutoff) return;
        foreach (var kill in _kills.Where(k => k.ReceivedUtc <= cutoff)) _held.Remove(kill.KillId);
        _kills.RemoveAll(k => k.ReceivedUtc <= cutoff);
        _fresh.RemoveAll(k => k.ReceivedUtc <= cutoff);
    }

    // ---------- the download loop ----------

    public async Task RunAsync(CancellationToken token)
    {
        long? next = null;
        int misses = 0, sinceCheck = 0;
        var limitPause = LimitPauseStart;
        var errorWait = ErrorWaitStart;
        while (!token.IsCancellationRequested)
        {
            try
            {
                Purge();
                if (next == null)
                {
                    var start = await Request(BaseUrl + "sequence.json", token);
                    if (start.Status == 200 && ParseSequence(start.Body) is { } latest)
                    {
                        next = latest; misses = 0;
                        limitPause = LimitPauseStart; errorWait = ErrorWaitStart;
                        SetState(KillFeedState.Live);
                    }
                    else (limitPause, errorWait) = await WaitAfterProblem(start, limitPause, errorWait, token);
                    continue;
                }

                lock (_lock) _sequence = next.Value;
                var result = await Request($"{BaseUrl}{next.Value}.json", token);
                if (result.Status == 200)
                {
                    limitPause = LimitPauseStart; errorWait = ErrorWaitStart;
                    misses = 0;
                    Accept(result.Body);
                    next++;
                    SetState(KillFeedState.Live);
                    if (++sinceCheck >= BacklogCheckEvery)
                    {
                        sinceCheck = 0;
                        var check = await Request(BaseUrl + "sequence.json", token);
                        if (check.Status == 200 && ParseSequence(check.Body) is { } latest && latest - next.Value > MaxBacklog)
                        {
                            lock (_lock) _skipped += latest - next.Value;
                            next = latest;
                        }
                    }
                }
                else if (result.Status == 404)
                {
                    SetState(KillFeedState.Live);       // caught up: no new kill yet
                    await _delay(NotFoundWait, token);  // zKillboard: wait at least 6 s after a 404, before any request
                    if (++misses >= GapCheckAfterMisses)
                    {
                        misses = 0;
                        var check = await Request(BaseUrl + "sequence.json", token);
                        if (check.Status == 200 && ParseSequence(check.Body) is { } latest && latest > next.Value)
                        {
                            lock (_lock) _skipped++;
                            next++;          // that kill's file is gone or never existed: move on
                        }
                        else if (check.Status != 200 && check.Status != 404)
                            (limitPause, errorWait) = await WaitAfterProblem(check, limitPause, errorWait, token);
                        else if (check.Status == 404)
                            await _delay(NotFoundWait, token);
                    }
                }
                else (limitPause, errorWait) = await WaitAfterProblem(result, limitPause, errorWait, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lock (_lock) { _problem = ex.Message; _state = KillFeedState.Offline; }
                try { await _delay(errorWait, token); } catch (OperationCanceledException) { break; }
                errorWait = Min(errorWait * 2, ErrorWaitMax);
            }
        }
    }

    // Every request goes through here: at least one second after the previous one started.
    private async Task<FetchResult> Request(string url, CancellationToken token)
    {
        var wait = _lastRequestUtc + MinRequestGap - _now();
        if (wait > TimeSpan.Zero) await _delay(wait, token);
        _lastRequestUtc = _now();
        lock (_lock) _requests++;
        var result = await _fetch(url, token);
        lock (_lock) _bytes += result.Body?.Length ?? 0;
        token.ThrowIfCancellationRequested();   // switched off while waiting: drop the answer, keep nothing
        return result;
    }

    private async Task<(TimeSpan Limit, TimeSpan Error)> WaitAfterProblem(FetchResult r, TimeSpan limitPause, TimeSpan errorWait, CancellationToken token)
    {
        TimeSpan wait;
        if (r.Status is 403 or 429)
        {
            wait = r.RetryAfter is { } asked && asked > TimeSpan.Zero ? Min(Max(asked, TimeSpan.FromMinutes(1)), TimeSpan.FromHours(2)) : limitPause;
            limitPause = Min(limitPause * 2, LimitPauseMax);
            lock (_lock)
            {
                _state = KillFeedState.Paused;
                _pausedUntil = _now() + wait;
                _problem = $"zKillboard answered {r.Status} ({(r.Status == 429 ? "too many requests" : "refused")}); pausing.";
            }
        }
        else
        {
            wait = errorWait;
            errorWait = Min(errorWait * 2, ErrorWaitMax);
            lock (_lock)
            {
                _state = KillFeedState.Offline;
                _pausedUntil = _now() + wait;
                _problem = r.Status == 0 ? $"No answer from zKillboard ({r.Error ?? "network error"})." : $"zKillboard answered {r.Status}.";
            }
        }
        await _delay(wait, token);
        lock (_lock) _pausedUntil = null;
        return (limitPause, errorWait);
    }

    private void SetState(KillFeedState state)
    {
        lock (_lock)
        {
            _state = state;
            if (state == KillFeedState.Live) _problem = null;
        }
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    // Keeps a kill if it's readable, not an NPC-only kill, not already held and happened in the last 15 minutes.
    private void Accept(string? body)
    {
        if (body == null) return;
        var now = _now();
        var kill = Parse(body, now);
        if (kill is not { } k || k.Npc || k.KillTimeUtc < now - Retention) return;
        lock (_lock)
        {
            if (!_held.Add(k.KillId)) return;
            _kills.Add(k);
            _fresh.Add(k);
            _lastKillUtc = now;
        }
    }

    // ---------- parsing (the JSON text is dropped as soon as this returns) ----------

    public static long? ParseSequence(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json, JsonLimits);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("sequence", out var s) && s.TryGetInt64(out var v) && v > 0 ? v : null;
        }
        catch (JsonException) { return null; }
    }

    // R2Z2 file: { killmail_id, hash, esi: { killmail_time, solar_system_id, victim: { ship_type_id }, attackers: [] },
    //              zkb: { totalValue, npc, attackerCount, ... }, uploaded_at, sequence_id }
    public static KillRecord? Parse(string json, DateTime receivedUtc)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, JsonLimits);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var esi = root.TryGetProperty("esi", out var e) && e.ValueKind == JsonValueKind.Object ? e : root;
            long id = Long(root, "killmail_id") ?? Long(esi, "killmail_id") ?? 0;
            int system = ToInt(Long(esi, "solar_system_id"));
            if (id <= 0 || system <= 0) return null;
            if (!esi.TryGetProperty("killmail_time", out var t) || t.ValueKind != JsonValueKind.String ||
                !DateTime.TryParse(t.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time))
                return null;
            int ship = esi.TryGetProperty("victim", out var victim) && victim.ValueKind == JsonValueKind.Object ? ToInt(Long(victim, "ship_type_id")) : 0;
            var zkb = root.TryGetProperty("zkb", out var z) && z.ValueKind == JsonValueKind.Object ? z : default;
            int attackers = zkb.ValueKind == JsonValueKind.Object && Long(zkb, "attackerCount") is { } count ? ToInt(count)
                : esi.TryGetProperty("attackers", out var a) && a.ValueKind == JsonValueKind.Array ? a.GetArrayLength() : 0;
            double value = zkb.ValueKind == JsonValueKind.Object && zkb.TryGetProperty("totalValue", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
            bool npc = zkb.ValueKind == JsonValueKind.Object && zkb.TryGetProperty("npc", out var n) && n.ValueKind == JsonValueKind.True;
            return new KillRecord(id, system, time, receivedUtc, ship, attackers, value, npc);
        }
        catch (JsonException) { return null; }
    }

    private static readonly JsonDocumentOptions JsonLimits = new() { MaxDepth = InputLimits.MaxJsonDepth };

    // A number from the feed as an int; anything negative or too big becomes 0 (and the kill is then ignored or shown as unknown)
    // instead of wrapping around.
    private static int ToInt(long? v) => v is >= 0 and <= int.MaxValue ? (int)v.Value : 0;

    private static long? Long(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var v) ? v : null;

    // ---------- HTTP ----------

    public static string UserAgent => $"NagaPreview/{AppInfo.Version} (EVE Online multiboxing preview; killboard intel; max 1 request per second)";

    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Brotli,
            AllowAutoRedirect = false,                        // v0.14.2: the feed never redirects; an answer that does is treated as an error
            MaxResponseHeadersLength = 16,                    // KB
            MaxConnectionsPerServer = 2,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectTimeout = TimeSpan.FromSeconds(10),
            UseCookies = false,
            SslOptions = new SslClientAuthenticationOptions { EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 }
        };
        var client = new HttpClient(handler) { Timeout = InputLimits.MaxRequestTime, MaxResponseContentBufferSize = InputLimits.MaxKillFileBytes };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    });

    // A second, process-wide gate on the real network: even two feeds (an off/on toggle while a request is
    // still finishing) can't make two requests within a second.
    private static readonly SemaphoreSlim NetGate = new(1, 1);
    private static DateTime _lastNetRequest = DateTime.MinValue;

    // v0.14.2: only the R2Z2 feed itself: https, that host, the default port, under /ephemeral/.
    public static bool IsAllowedUrl(string? url) =>
        url != null && url.StartsWith(BaseUrl, StringComparison.Ordinal) &&
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort &&
        u.Host == "r2z2.zkillboard.com" && string.IsNullOrEmpty(u.UserInfo) && string.IsNullOrEmpty(u.Query);

    // Reads a stream to the end but gives up (null) as soon as it passes maxBytes, so a huge or endlessly
    // compressed body costs at most maxBytes of memory and is never read further. The stream is the decompressed one.
    public static async Task<byte[]?> ReadBoundedAsync(Stream stream, int maxBytes, CancellationToken token)
    {
        var buffer = new byte[16 * 1024];
        using var collected = new MemoryStream();
        while (true)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(), token);
            if (read == 0) return collected.ToArray();
            if (collected.Length + read > maxBytes) return null;
            collected.Write(buffer, 0, read);
        }
    }

    private static async Task<FetchResult> HttpFetch(string url, CancellationToken token)
    {
        if (!IsAllowedUrl(url)) return new FetchResult(0, null, null, "address not allowed");
        await NetGate.WaitAsync(token);
        try
        {
            var wait = _lastNetRequest + MinRequestGap - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, token);
            _lastNetRequest = DateTime.UtcNow;
            // HttpClient.Timeout only covers waiting for the headers when the body is streamed, so the whole
            // request (headers and body) also runs under its own 20-second limit.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(InputLimits.MaxRequestTime);
            using var response = await Http.Value.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            TimeSpan? retry = response.Headers.RetryAfter is { } ra ? ra.Delta ?? (ra.Date - DateTimeOffset.UtcNow) : null;
            int status = (int)response.StatusCode;
            if (response.StatusCode != HttpStatusCode.OK) return new FetchResult(status, null, retry);   // body never read
            int max = url.EndsWith("/sequence.json", StringComparison.Ordinal) ? InputLimits.MaxSequenceFileBytes : InputLimits.MaxKillFileBytes;
            if (response.Content.Headers.ContentLength is { } declared && declared > max) return new FetchResult(0, null, null, "response too large");
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
            var bytes = await ReadBoundedAsync(stream, max, limit.Token);
            if (bytes == null) return new FetchResult(0, null, null, "response too large");
            return new FetchResult(status, StrictUtf8.GetString(bytes), retry);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException or DecoderFallbackException)
        {
            return new FetchResult(0, null, null, ex is OperationCanceledException ? "timed out" : ex is DecoderFallbackException ? "response was not valid text" : ex.Message);
        }
        finally { NetGate.Release(); }
    }
}
