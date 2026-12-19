namespace NagaPreview.Services;

// v0.14.2: hard limits for everything that comes from outside the app (log files, the killboard feed, sound files).
// Nothing here is reached by normal play; each limit is far above what EVE or zKillboard really send, and exists
// so that a corrupt, hostile or runaway input costs a skipped line or a refused file, never memory or time.
public static class InputLimits
{
    // One line of an EVE game or chat log (characters). Real lines are a few hundred characters; a line that is
    // longer than this, or never ends, is skipped up to its next newline instead of being buffered.
    public const int MaxLogLineChars = 8192;

    // Killboard feed (R2Z2): the largest body accepted after decompression, and how long a whole request may take.
    public const int MaxKillFileBytes = 2 * 1024 * 1024;     // a kill file; busy fleet fights are a few hundred KB
    public const int MaxSequenceFileBytes = 4 * 1024;        // sequence.json is about 20 bytes
    public static readonly TimeSpan MaxRequestTime = TimeSpan.FromSeconds(20);   // headers and body together
    public const int MaxJsonDepth = 24;
}
