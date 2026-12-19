using System.Runtime.InteropServices;
using System.Text;
using NagaPreview.Linux.Native;

namespace NagaPreview.Linux.Platform;

// Naga Preview's own connection to the X server (GTK keeps its own for the settings window). Previews, the
// module-view picker, EVE window capture, hotkeys and window management all go through this one.
internal static unsafe class XConn
{
    public static nint Display { get; private set; }
    public static int Screen { get; private set; }
    public static nuint Root { get; private set; }
    public static nint Visual { get; private set; }
    public static int Depth { get; private set; }
    public static bool HasComposite { get; private set; }
    public static bool HasRandr { get; private set; }
    public static int RandrEventBase { get; private set; }

    private static readonly Dictionary<string, nuint> Atoms = new();
    private static int _trapError;

    public static bool Open()
    {
        Display = X.XOpenDisplay(0);
        if (Display == 0) return false;
        Screen = X.XDefaultScreen(Display);
        Root = X.XDefaultRootWindow(Display);
        Visual = X.XDefaultVisual(Display, Screen);
        Depth = X.XDefaultDepth(Display, Screen);
        // Process-wide: X errors on this connection (a window that just closed, a hotkey another app owns) are
        // expected and must never end the process, which is what Xlib's default handler does.
        X.XSetErrorHandler(&OnError);
        try { HasComposite = X.XCompositeQueryExtension(Display, out _, out _) != 0; } catch (DllNotFoundException) { HasComposite = false; }
        try
        {
            HasRandr = X.XRRQueryExtension(Display, out int evBase, out _) != 0;
            RandrEventBase = evBase;
        }
        catch (DllNotFoundException) { HasRandr = false; }
        return true;
    }

    [UnmanagedCallersOnly]
    private static int OnError(nint display, X.XErrorEvent* e)
    {
        if (display == Display) _trapError = e->error_code;
        return 0;   // never exit; GTK traps its own errors around the calls that can fail
    }

    // Runs X calls and reports the first error they caused (0 = none). Forces a round trip.
    public static int Trap(Action calls)
    {
        X.XSync(Display, 0);
        _trapError = 0;
        calls();
        X.XSync(Display, 0);
        int error = _trapError;
        _trapError = 0;
        return error;
    }

    public static nuint Atom(string name)
    {
        if (Atoms.TryGetValue(name, out var atom)) return atom;
        atom = X.XInternAtom(Display, name, 0);
        Atoms[name] = atom;
        return atom;
    }

    public static void Flush() => X.XFlush(Display);

    // ---------- properties ----------

    // Format-32 properties come back as C longs (8 bytes each here).
    public static nuint[]? GetLongs(nuint window, string property, nuint type = 0, int max = 4096)
    {
        if (X.XGetWindowProperty(Display, window, Atom(property), 0, max, 0, type, out _, out int format,
                out nuint items, out _, out nint data) != X.Success || data == 0)
            return null;
        try
        {
            if (format != 32 || items == 0) return null;
            var result = new nuint[(int)items];
            var p = (nuint*)data;
            for (int i = 0; i < result.Length; i++) result[i] = p[i];
            return result;
        }
        finally { X.XFree(data); }
    }

    public static nuint? GetLong(nuint window, string property, nuint type = 0) =>
        GetLongs(window, property, type, 1) is { Length: > 0 } values ? values[0] : null;

    public static byte[]? GetBytes(nuint window, string property, nuint type = 0)
    {
        if (X.XGetWindowProperty(Display, window, Atom(property), 0, 1 << 16, 0, type, out _, out int format,
                out nuint items, out _, out nint data) != X.Success || data == 0)
            return null;
        try
        {
            if (format != 8 || items == 0) return null;
            var result = new byte[(int)items];
            Marshal.Copy(data, result, 0, result.Length);
            return result;
        }
        finally { X.XFree(data); }
    }

    public static string? GetString(nuint window, string property, nuint type = 0)
    {
        var bytes = GetBytes(window, property, type);
        if (bytes == null) return null;
        int end = Array.IndexOf(bytes, (byte)0);
        return Encoding.UTF8.GetString(bytes, 0, end < 0 ? bytes.Length : end);
    }

    // WM_CLASS: two NUL-terminated strings, instance then class.
    public static (string Instance, string Class) GetClass(nuint window)
    {
        var bytes = GetBytes(window, "WM_CLASS", X.XA_STRING);
        if (bytes == null) return ("", "");
        var parts = Encoding.Latin1.GetString(bytes).Split('\0');
        return (parts.Length > 0 ? parts[0] : "", parts.Length > 1 ? parts[1] : "");
    }

    public static void SetLongs(nuint window, string property, nuint type, ReadOnlySpan<nuint> values)
    {
        fixed (nuint* p = values)
            X.XChangeProperty(Display, window, Atom(property), type, 32, X.PropModeReplace, p, values.Length);
    }

    public static void SetUtf8(nuint window, string property, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        fixed (byte* p = bytes)
            X.XChangeProperty(Display, window, Atom(property), Atom("UTF8_STRING"), 8, X.PropModeReplace, p, bytes.Length);
    }

    // Sends an EWMH client message to the root window (how a program asks the window manager for something).
    public static void SendRootMessage(nuint window, string type, long d0, long d1 = 0, long d2 = 0, long d3 = 0, long d4 = 0)
    {
        var e = new X.XEvent
        {
            type = X.ClientMessage, send_event = 1, window = window, atom = Atom(type), format = 32,
            data0 = d0, data1 = d1, data2 = d2, data3 = d3, data4 = d4
        };
        const long SubstructureRedirectMask = 1L << 20;
        X.XSendEvent(Display, Root, 0, SubstructureRedirectMask | X.SubstructureNotifyMask, &e);
    }
}
