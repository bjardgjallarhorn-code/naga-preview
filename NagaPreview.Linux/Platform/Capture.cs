using NagaPreview.Linux.Native;

namespace NagaPreview.Linux.Platform;

// Live picture of one EVE window, via XComposite: the window is redirected (automatic mode: it still shows on
// screen as normal) and its off-screen pixmap is wrapped in a Cairo surface that previews scale on the X server.
// A minimized window keeps its last frame, like a Windows thumbnail. One per EVE window, shared by its preview,
// module view and the area picker.
internal sealed class Capture
{
    private static readonly Dictionary<nuint, Capture> All = new();

    public nuint Window { get; }
    public nint Surface { get; private set; }     // 0 = nothing to show yet
    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool Available { get; private set; } = true;
    private nuint _pixmap;
    private bool _stale = true;

    private Capture(nuint window)
    {
        Window = window;
        if (!XConn.HasComposite) { Available = false; return; }
        XConn.Trap(() =>
        {
            X.XCompositeRedirectWindow(XConn.Display, window, X.CompositeRedirectAutomatic);
            X.XSelectInput(XConn.Display, window, X.StructureNotifyMask | X.PropertyChangeMask);
        });
    }

    public static Capture For(nuint window)
    {
        if (!All.TryGetValue(window, out var capture)) All[window] = capture = new Capture(window);
        return capture;
    }

    public static Capture? Find(nuint window) => All.GetValueOrDefault(window);

    // Re-wraps the pixmap if the window was resized or (re)mapped since the last frame. Cheap otherwise.
    public void Update()
    {
        if (!Available || !_stale) return;
        _stale = false;
        if (X.XGetWindowAttributes(XConn.Display, Window, out var a) == 0) return;
        if (a.map_state != X.IsViewable || a.width <= 0 || a.height <= 0) return;   // minimized: keep the last frame
        nuint pixmap = 0;
        int error = XConn.Trap(() => pixmap = X.XCompositeNameWindowPixmap(XConn.Display, Window));
        if (error != 0 || pixmap == 0) { _stale = true; return; }
        ReleaseSurface();
        _pixmap = pixmap;
        Surface = Cairo.cairo_xlib_surface_create(XConn.Display, pixmap, a.visual, a.width, a.height);
        Width = a.width; Height = a.height;
    }

    public void MarkStale() => _stale = true;

    private void ReleaseSurface()
    {
        if (Surface != 0) { Cairo.cairo_surface_destroy(Surface); Surface = 0; }
        if (_pixmap != 0) { XConn.Trap(() => X.XFreePixmap(XConn.Display, _pixmap)); _pixmap = 0; }
    }

    // ---------- X events on EVE windows ----------

    public static void OnConfigure(nuint window, int width, int height)
    {
        if (All.TryGetValue(window, out var c) && (width != c.Width || height != c.Height)) c._stale = true;
    }

    public static void OnMap(nuint window)
    {
        if (All.TryGetValue(window, out var c)) c._stale = true;
    }

    public static void Forget(nuint window)
    {
        if (!All.Remove(window, out var c)) return;
        c.ReleaseSurface();
        if (c.Available) XConn.Trap(() => X.XCompositeUnredirectWindow(XConn.Display, window, X.CompositeRedirectAutomatic));
    }

    public static bool Tracks(nuint window) => All.ContainsKey(window);
}
