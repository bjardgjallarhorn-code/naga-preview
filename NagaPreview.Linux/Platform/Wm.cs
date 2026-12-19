using System.Text;
using NagaPreview.Linux.Native;
using NagaPreview.Models;

namespace NagaPreview.Linux.Platform;

// Finding EVE clients and asking the window manager to activate or minimize them (EWMH, which every common
// Linux desktop supports: KDE Plasma, GNOME, Cinnamon, Xfce, MATE, openbox, i3...).
internal static class Wm
{
    private static readonly Dictionary<nuint, (bool IsEve, long ExpiresAt)> WindowCache = new();
    private static readonly Dictionary<uint, (bool IsEve, long ExpiresAt)> PidCache = new();
    private static HashSet<nuint>? _supported;
    private static nuint _active;
    private static bool _activeKnown;

    // EVE clients: windows the window manager lists whose program is EVE's exefile.exe (Wine / Proton).
    public static List<EveClient> FindClients()
    {
        long now = Environment.TickCount64;
        var result = new List<EveClient>();
        var windows = XConn.GetLongs(XConn.Root, "_NET_CLIENT_LIST", X.XA_WINDOW) ?? TopLevelWindows();
        var alive = new HashSet<nuint>(windows);
        foreach (var w in windows)
        {
            var title = Title(w);
            if (string.IsNullOrWhiteSpace(title)) continue;
            uint pid = Pid(w);
            if (!IsEve(w, pid, title, now)) continue;
            result.Add(new EveClient((nint)w, pid, title));
        }
        if (WindowCache.Count > 512)
            foreach (var key in WindowCache.Keys.Where(k => !alive.Contains(k)).ToArray()) WindowCache.Remove(key);
        if (PidCache.Count > 1024)
            foreach (var key in PidCache.Where(p => p.Value.ExpiresAt <= now).Select(p => p.Key).ToArray()) PidCache.Remove(key);
        result.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName));
        return result;
    }

    private static bool IsEve(nuint w, uint pid, string title, long now)
    {
        if (WindowCache.TryGetValue(w, out var cached) && cached.ExpiresAt > now) return cached.IsEve;
        bool isEve = ClassSaysEve(w, title) || (pid != 0 && ProcessIsEve(pid, now));
        WindowCache[w] = (isEve, now + (isEve ? 60_000 : 15_000));
        return isEve;
    }

    // Wine names a window's class after its program ("exefile.exe"). Under Proton the class can be
    // "steam_app_8500" instead, which the EVE launcher shares, so that one also needs the client's title.
    private static bool ClassSaysEve(nuint w, string title)
    {
        var (instance, cls) = XConn.GetClass(w);
        if (IsExefile(instance) || IsExefile(cls)) return true;
        if (instance.Contains("launcher", StringComparison.OrdinalIgnoreCase)) return false;
        bool steamEve = cls.Equals("steam_app_8500", StringComparison.OrdinalIgnoreCase) || instance.Equals("steam_app_8500", StringComparison.OrdinalIgnoreCase);
        return steamEve && (title == "EVE" || title.StartsWith("EVE - ", StringComparison.Ordinal));
    }

    private static bool IsExefile(string name) =>
        name.Equals("exefile.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("exefile", StringComparison.OrdinalIgnoreCase);

    private static bool ProcessIsEve(uint pid, long now)
    {
        if (PidCache.TryGetValue(pid, out var cached) && cached.ExpiresAt > now) return cached.IsEve;
        bool isEve = false;
        try
        {
            var comm = File.ReadAllText($"/proc/{pid}/comm").Trim();
            isEve = IsExefile(comm);
            if (!isEve)
            {
                var cmd = File.ReadAllBytes($"/proc/{pid}/cmdline");
                int end = Array.IndexOf(cmd, (byte)0);
                var first = Encoding.UTF8.GetString(cmd, 0, end < 0 ? cmd.Length : end).Replace('\\', '/');
                isEve = first.EndsWith("/exefile.exe", StringComparison.OrdinalIgnoreCase) || IsExefile(first);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        PidCache[pid] = (isEve, now + (isEve ? 30_000 : 10_000));
        return isEve;
    }

    // Without an EWMH window manager: the root window's children that have a title.
    private static nuint[] TopLevelWindows()
    {
        if (X.XQueryTree(XConn.Display, XConn.Root, out _, out _, out nint children, out uint count) == 0 || children == 0) return Array.Empty<nuint>();
        var list = new nuint[count];
        unsafe { for (int i = 0; i < count; i++) list[i] = ((nuint*)children)[i]; }
        X.XFree(children);
        return list;
    }

    // _NET_WM_NAME (normally UTF-8; some tools store it as STRING), else the old WM_NAME.
    public static string Title(nuint w)
    {
        var name = XConn.GetString(w, "_NET_WM_NAME");
        if (string.IsNullOrEmpty(name)) name = XConn.GetString(w, "WM_NAME");
        return name ?? "";
    }

    public static uint Pid(nuint w) => XConn.GetLong(w, "_NET_WM_PID", X.XA_CARDINAL) is { } pid ? (uint)pid : 0;

    public static bool Supports(string atom)
    {
        _supported ??= new HashSet<nuint>(XConn.GetLongs(XConn.Root, "_NET_SUPPORTED", X.XA_ATOM) ?? Array.Empty<nuint>());
        return _supported.Contains(XConn.Atom(atom));
    }

    public static bool Exists(nuint w) => X.XGetWindowAttributes(XConn.Display, w, out _) != 0;

    // Minimized (iconic): the window manager says hidden, or the ICCCM state is Iconic.
    public static bool IsMinimized(nuint w)
    {
        var states = XConn.GetLongs(w, "_NET_WM_STATE", X.XA_ATOM, 32);
        if (states != null && Array.IndexOf(states, XConn.Atom("_NET_WM_STATE_HIDDEN")) >= 0) return true;
        var wmState = XConn.GetLong(w, "WM_STATE", XConn.Atom("WM_STATE"));
        return wmState == 3;
    }

    // Size of the client window (EVE draws its whole window, so this is the picture size).
    public static (int Width, int Height)? ClientSize(nuint w) =>
        X.XGetWindowAttributes(XConn.Display, w, out var a) != 0 && a.width > 0 && a.height > 0 ? (a.width, a.height) : null;

    // Brings a client to the front, restoring it first if it is minimized.
    public static void Activate(nuint w)
    {
        if (w == 0) return;
        if (Supports("_NET_ACTIVE_WINDOW"))
        {
            // Source 2 = a pager / taskbar: window managers honour it without focus-stealing prevention.
            XConn.SendRootMessage(w, "_NET_ACTIVE_WINDOW", 2, 0, (long)ActiveWindow());
        }
        else
        {
            X.XMapRaised(XConn.Display, w);
            XConn.Trap(() => X.XSetInputFocus(XConn.Display, w, 2, 0));
        }
        XConn.Flush();
    }

    // Minimizes without activating anything.
    public static void Minimize(nuint w)
    {
        if (w == 0) return;
        X.XIconifyWindow(XConn.Display, w, XConn.Screen);
        XConn.Flush();
    }

    // The window you're in (_NET_ACTIVE_WINDOW), kept current by root property events.
    public static nuint ActiveWindow()
    {
        if (!_activeKnown) RefreshActive();
        return _active;
    }

    public static nuint RefreshActive()
    {
        _active = XConn.GetLong(XConn.Root, "_NET_ACTIVE_WINDOW", X.XA_WINDOW) ?? 0;
        _activeKnown = true;
        return _active;
    }

    public static void ForgetWindow(nuint w) => WindowCache.Remove(w);
}
