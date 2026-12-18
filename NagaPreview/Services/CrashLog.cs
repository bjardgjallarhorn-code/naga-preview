using System.Diagnostics;
using System.IO;
using System.Text;
namespace NagaPreview.Services;

// v0.14.1: Naga Preview's safety net. Errors that would have closed the app are written to
// %LOCALAPPDATA%\NagaPreview\crash.log (the same error at most once a minute, the file never above 1 MB),
// and the app keeps running where it safely can. Also decides when an automatic restart is allowed
// (at most 3 in 10 minutes, so a fault at startup can't loop).
public static class CrashLog
{
    public const long MaxBytes = 1024 * 1024;
    public static readonly TimeSpan RepeatQuiet = TimeSpan.FromMinutes(1);
    public const int MaxRestarts = 3;
    public static readonly TimeSpan RestartWindow = TimeSpan.FromMinutes(10);

    private static readonly object Lock = new();
    private static readonly Dictionary<string, (DateTime Last, int Suppressed)> Seen = new();

    // Overridable for tests.
    public static string Folder { get; set; } = SettingsStoreFolder();
    public static Func<DateTime> Now { get; set; } = () => DateTime.Now;
    public static string PathName => Path.Combine(Folder, "crash.log");
    private static string RestartsPath => Path.Combine(Folder, "restarts.txt");

    // Settings: start a fresh copy after an error the app can't continue from (Settings tab).
    public static bool AutoRestart { get; set; } = true;

    // How many errors were caught (and the app kept going) this session.
    public static int Caught { get; private set; }
    public static string? LastSummary { get; private set; }

    private static string SettingsStoreFolder()
    {
        try { return SettingsStore.DataFolder; }
        catch (Exception) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NagaPreview"); }
    }

    // Errors the app can't continue after: out of memory, stack overflow-like conditions, and WPF's
    // render thread dying (UCEERR_RENDERTHREADFAILURE, often a GPU driver reset under heavy load).
    public static bool IsFatal(Exception ex)
    {
        if (ex is OutOfMemoryException or InsufficientExecutionStackException or AccessViolationException) return true;
        for (var e = ex; e != null; e = e.InnerException)
            if (e.Message.Contains("UCEERR", StringComparison.OrdinalIgnoreCase) || e.HResult == unchecked((int)0x88980406) ||
                e.HResult == unchecked((int)0x88980403) || e.HResult == unchecked((int)0x8876086C))
                return true;
        return false;
    }

    // The signature used to recognise "the same error again": type, message and the top of the stack.
    public static string Signature(Exception ex)
    {
        var top = ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim() ?? "";
        return $"{ex.GetType().FullName}|{ex.Message}|{top}";
    }

    // Records an error. where = what the app was doing ("reading game logs", "drawing alerts for X").
    // Returns true when this call wrote to the file (false while the same error is being repeated).
    public static bool Write(string where, Exception? ex, bool caught = true)
    {
        if (ex == null) return false;
        lock (Lock)
        {
            if (caught) Caught++;
            LastSummary = $"{where}: {ex.GetType().Name}: {ex.Message}";
            var now = Now();
            var key = where + "|" + Signature(ex);
            int suppressed = 0;
            if (Seen.TryGetValue(key, out var seen))
            {
                if (now - seen.Last < RepeatQuiet) { Seen[key] = (seen.Last, seen.Suppressed + 1); return false; }
                suppressed = seen.Suppressed;
            }
            Seen[key] = (now, 0);
            try
            {
                Directory.CreateDirectory(Folder);
                if (File.Exists(PathName) && new FileInfo(PathName).Length > MaxBytes)
                    File.Move(PathName, Path.Combine(Folder, "crash.old.log"), overwrite: true);
                var text = new StringBuilder()
                    .Append('[').Append(now.ToString("yyyy-MM-dd HH:mm:ss")).Append("] Naga Preview ").Append(AppInfo.Version)
                    .Append(caught ? " caught an error and kept running" : " hit an error it could not recover from")
                    .Append(" (").Append(where).AppendLine(")")
                    .Append(suppressed > 0 ? $"  (the same error happened {suppressed} more time(s) in the last minute)\n" : "")
                    .AppendLine(ex.ToString())
                    .AppendLine();
                File.AppendAllText(PathName, text.ToString());
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    // ---------- automatic restart after a fatal error ----------

    // True if another automatic restart is allowed now (records it). At most MaxRestarts per RestartWindow.
    public static bool TryClaimRestart()
    {
        lock (Lock)
        {
            var now = Now();
            var recent = new List<DateTime>();
            try
            {
                if (File.Exists(RestartsPath))
                    foreach (var line in File.ReadAllLines(RestartsPath))
                        if (DateTime.TryParse(line, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) && now - t < RestartWindow && t <= now)
                            recent.Add(t);
                if (recent.Count >= MaxRestarts) return false;
                recent.Add(now);
                Directory.CreateDirectory(Folder);
                File.WriteAllLines(RestartsPath, recent.Select(t => t.ToString("o")));
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    // Starts a fresh copy of Naga Preview (used when this one can't continue).
    public static bool StartNewInstance()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe) || !TryClaimRestart()) return false;
            Process.Start(new ProcessStartInfo(exe, "--restarted-after-error") { UseShellExecute = false });
            return true;
        }
        catch (Exception) { return false; }
    }
}
