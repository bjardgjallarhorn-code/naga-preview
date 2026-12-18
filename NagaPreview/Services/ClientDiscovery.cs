using System.Diagnostics;
using System.IO;
using NagaPreview.Models;
namespace NagaPreview.Services;

// Finds top-level windows owned by the EVE game process (exefile.exe).
// v0.7: process names come from a per-PID cache filled with QueryFullProcessImageName (one cheap
// kernel call per new PID) instead of Process.GetProcessById(...).ProcessName, which took a full
// system process snapshot for every visible window on every refresh.
public static class ClientDiscovery
{
    private static readonly Dictionary<uint, (bool IsEve, long ExpiresAt)> PidCache = new();
    private static readonly char[] TitleBuffer = new char[512];
    private static readonly char[] PathBuffer = new char[1024];
    private static readonly List<EveClient> Found = new();
    private static readonly Native.EnumWindowsProc Callback = OnWindow; // kept alive for the app lifetime
    private static long _now;

    public static List<EveClient> Find()
    {
        _now = Environment.TickCount64;
        Found.Clear();
        Native.EnumWindows(Callback, 0);
        if (PidCache.Count > 1024)
            foreach (var pid in PidCache.Where(p => p.Value.ExpiresAt <= _now).Select(p => p.Key).ToArray()) PidCache.Remove(pid);
        var result = new List<EveClient>(Found);
        result.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName));
        return result;
    }

    private static bool OnWindow(nint hwnd, nint _)
    {
        if (!Native.IsWindowVisible(hwnd)) return true;
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || !IsEveProcess(pid)) return true;
        int length = Native.GetWindowText(hwnd, TitleBuffer, TitleBuffer.Length);
        if (length <= 0) return true;
        var title = new string(TitleBuffer, 0, length);
        if (!string.IsNullOrWhiteSpace(title)) Found.Add(new EveClient(hwnd, pid, title));
        return true;
    }

    private static bool IsEveProcess(uint pid)
    {
        if (PidCache.TryGetValue(pid, out var cached) && cached.ExpiresAt > _now) return cached.IsEve;
        var name = ProcessName(pid);
        bool isEve = name.Equals("exefile", StringComparison.OrdinalIgnoreCase) || name.Equals("eve", StringComparison.OrdinalIgnoreCase);
        // Short expiry for non-EVE PIDs guards against a new EVE client reusing a PID.
        PidCache[pid] = (isEve, _now + (isEve ? 30_000 : 10_000));
        return isEve;
    }

    private static string ProcessName(uint pid)
    {
        var handle = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, pid);
        if (handle != 0)
        {
            try
            {
                int size = PathBuffer.Length;
                if (Native.QueryFullProcessImageName(handle, 0, PathBuffer, ref size))
                    return Path.GetFileNameWithoutExtension(new string(PathBuffer, 0, size));
            }
            finally { Native.CloseHandle(handle); }
        }
        // Rare fallback (e.g. access denied): the slow managed path, still cached per PID.
        try { using var process = Process.GetProcessById((int)pid); return process.ProcessName; }
        catch (ArgumentException) { } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        return "";
    }
}
