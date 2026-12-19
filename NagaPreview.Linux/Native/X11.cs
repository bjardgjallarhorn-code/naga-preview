using System.Runtime.InteropServices;

namespace NagaPreview.Linux.Native;

// Xlib, XComposite and XRandR: only what Naga Preview uses. Window, Atom, Pixmap, Time etc. are C "unsigned long"
// (64-bit on x86_64 and arm64 Linux), so they are nuint here.
internal static unsafe class X
{
    private const string Lib = "libX11.so.6";
    private const string Composite = "libXcomposite.so.1";
    private const string Randr = "libXrandr.so.2";

    // Event types
    public const int KeyPress = 2, KeyRelease = 3, ButtonPress = 4, ButtonRelease = 5, MotionNotify = 6,
        EnterNotify = 7, LeaveNotify = 8, FocusIn = 9, FocusOut = 10, Expose = 12, DestroyNotify = 17, UnmapNotify = 18,
        MapNotify = 19, ReparentNotify = 21, ConfigureNotify = 22, PropertyNotify = 28, ClientMessage = 33;

    // Event masks
    public const long KeyPressMask = 1L << 0, ButtonPressMask = 1L << 2, ButtonReleaseMask = 1L << 3,
        EnterWindowMask = 1L << 4, LeaveWindowMask = 1L << 5, PointerMotionMask = 1L << 6, Button1MotionMask = 1L << 8,
        ExposureMask = 1L << 15, StructureNotifyMask = 1L << 17, SubstructureNotifyMask = 1L << 19,
        FocusChangeMask = 1L << 21, PropertyChangeMask = 1L << 22;

    // Modifier masks (event state and XGrabKey)
    public const uint ShiftMask = 1, LockMask = 2, ControlMask = 4, Mod1Mask = 8, Mod2Mask = 16, Mod4Mask = 64, Button1Mask = 256;
    public const uint AnyModifier = 1 << 15;

    public const int GrabModeAsync = 1;
    public const int PropModeReplace = 0;
    public const int CompositeRedirectAutomatic = 0;
    public const int IsViewable = 2;
    public const int Success = 0, BadAccess = 10;

    // CreateWindow value masks
    public const ulong CWBackPixel = 1 << 1, CWBorderPixel = 1 << 3, CWBitGravity = 1 << 4, CWOverrideRedirect = 1 << 9,
        CWEventMask = 1 << 11, CWColormap = 1 << 13, CWCursor = 1 << 14;

    public const nuint XA_ATOM = 4, XA_CARDINAL = 6, XA_STRING = 31, XA_WINDOW = 33, XA_WM_NAME = 39;

    [StructLayout(LayoutKind.Explicit, Size = 192)]
    public struct XEvent
    {
        [FieldOffset(0)] public int type;
        [FieldOffset(16)] public int send_event;
        [FieldOffset(32)] public nuint window;   // the window the event was reported on
        // Key / button / motion
        [FieldOffset(40)] public nuint root;
        [FieldOffset(56)] public nuint time;
        [FieldOffset(64)] public int x;
        [FieldOffset(68)] public int y;
        [FieldOffset(72)] public int x_root;
        [FieldOffset(76)] public int y_root;
        [FieldOffset(80)] public uint state;
        [FieldOffset(84)] public uint keycode;   // = button for button events
        // Structure events (configure, map, unmap, destroy): "event" is at 32, the window that changed at 40.
        [FieldOffset(40)] public nuint xwindow;
        [FieldOffset(48)] public int cfg_x;
        [FieldOffset(52)] public int cfg_y;
        [FieldOffset(56)] public int cfg_width;
        [FieldOffset(60)] public int cfg_height;
        // Property / client message
        [FieldOffset(40)] public nuint atom;      // property atom, or client message type
        [FieldOffset(48)] public int format;
        [FieldOffset(56)] public long data0;
        [FieldOffset(64)] public long data1;
        [FieldOffset(72)] public long data2;
        [FieldOffset(80)] public long data3;
        [FieldOffset(88)] public long data4;
        // Expose
        [FieldOffset(56)] public int expose_count;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XErrorEvent
    {
        public int type;
        public nint display;
        public nuint resourceid;
        public nuint serial;
        public byte error_code, request_code, minor_code;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XWindowAttributes
    {
        public int x, y, width, height, border_width, depth;
        public nint visual;
        public nuint root;
        public int c_class, bit_gravity, win_gravity, backing_store;
        public nuint backing_planes, backing_pixel;
        public int save_under;
        public nuint colormap;
        public int map_installed, map_state;
        public long all_event_masks, your_event_mask, do_not_propagate_mask;
        public int override_redirect;
        public nint screen;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XSetWindowAttributes
    {
        public nuint background_pixmap, background_pixel, border_pixmap, border_pixel;
        public int bit_gravity, win_gravity, backing_store;
        public nuint backing_planes, backing_pixel;
        public int save_under;
        public long event_mask, do_not_propagate_mask;
        public int override_redirect;
        public nuint colormap, cursor;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XSizeHints
    {
        public long flags;
        public int x, y, width, height, min_width, min_height, max_width, max_height, width_inc, height_inc;
        public int min_aspect_x, min_aspect_y, max_aspect_x, max_aspect_y, base_width, base_height, win_gravity;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XWMHints
    {
        public long flags;
        public int input, initial_state;
        public nuint icon_pixmap, icon_window;
        public int icon_x, icon_y;
        public nuint icon_mask, window_group;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XClassHint { public nint res_name, res_class; }

    [StructLayout(LayoutKind.Sequential)]
    public struct XRRMonitorInfo
    {
        public nuint name;
        public int primary, automatic, noutput, x, y, width, height, mwidth, mheight;
        public nint outputs;
    }

    public const long USPosition = 1, USSize = 2, PPosition = 4, PSize = 8, PMinSize = 16, PMaxSize = 32, PWinGravity = 512;
    public const long InputHint = 1, StateHint = 2;

    [DllImport(Lib)] public static extern nint XOpenDisplay(nint name);
    [DllImport(Lib)] public static extern int XCloseDisplay(nint display);
    [DllImport(Lib)] public static extern int XDefaultScreen(nint display);
    [DllImport(Lib)] public static extern nuint XDefaultRootWindow(nint display);
    [DllImport(Lib)] public static extern nint XDefaultVisual(nint display, int screen);
    [DllImport(Lib)] public static extern int XDefaultDepth(nint display, int screen);
    [DllImport(Lib)] public static extern nuint XDefaultColormap(nint display, int screen);
    [DllImport(Lib)] public static extern int XDisplayWidth(nint display, int screen);
    [DllImport(Lib)] public static extern int XDisplayHeight(nint display, int screen);
    [DllImport(Lib)] public static extern int XConnectionNumber(nint display);
    [DllImport(Lib)] public static extern int XPending(nint display);
    [DllImport(Lib)] public static extern int XNextEvent(nint display, XEvent* e);
    [DllImport(Lib)] public static extern int XFlush(nint display);
    [DllImport(Lib)] public static extern int XSync(nint display, int discard);
    [DllImport(Lib)] public static extern nint XSetErrorHandler(delegate* unmanaged<nint, XErrorEvent*, int> handler);
    [DllImport(Lib)] public static extern int XGetErrorText(nint display, int code, byte* buffer, int length);
    [DllImport(Lib)] public static extern nuint XInternAtom(nint display, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int onlyIfExists);
    [DllImport(Lib)] public static extern int XGetWindowProperty(nint display, nuint w, nuint property, nint offset, nint length, int delete,
        nuint reqType, out nuint actualType, out int actualFormat, out nuint items, out nuint bytesAfter, out nint data);
    [DllImport(Lib)] public static extern int XChangeProperty(nint display, nuint w, nuint property, nuint type, int format, int mode, void* data, int count);
    [DllImport(Lib)] public static extern int XDeleteProperty(nint display, nuint w, nuint property);
    [DllImport(Lib)] public static extern int XFree(nint data);
    [DllImport(Lib)] public static extern int XSelectInput(nint display, nuint w, long mask);
    [DllImport(Lib)] public static extern int XGetWindowAttributes(nint display, nuint w, out XWindowAttributes attributes);
    [DllImport(Lib)] public static extern int XTranslateCoordinates(nint display, nuint src, nuint dst, int x, int y, out int dx, out int dy, out nuint child);
    [DllImport(Lib)] public static extern int XQueryTree(nint display, nuint w, out nuint root, out nuint parent, out nint children, out uint count);
    [DllImport(Lib)] public static extern int XQueryPointer(nint display, nuint w, out nuint root, out nuint child, out int rootX, out int rootY, out int winX, out int winY, out uint mask);
    [DllImport(Lib)] public static extern nuint XCreateWindow(nint display, nuint parent, int x, int y, uint width, uint height, uint border,
        int depth, uint cls, nint visual, nuint valueMask, ref XSetWindowAttributes attributes);
    [DllImport(Lib)] public static extern int XDestroyWindow(nint display, nuint w);
    [DllImport(Lib)] public static extern int XMapWindow(nint display, nuint w);
    [DllImport(Lib)] public static extern int XMapRaised(nint display, nuint w);
    [DllImport(Lib)] public static extern int XWithdrawWindow(nint display, nuint w, int screen);
    [DllImport(Lib)] public static extern int XIconifyWindow(nint display, nuint w, int screen);
    [DllImport(Lib)] public static extern int XRaiseWindow(nint display, nuint w);
    [DllImport(Lib)] public static extern int XMoveWindow(nint display, nuint w, int x, int y);
    [DllImport(Lib)] public static extern int XResizeWindow(nint display, nuint w, uint width, uint height);
    [DllImport(Lib)] public static extern int XMoveResizeWindow(nint display, nuint w, int x, int y, uint width, uint height);
    [DllImport(Lib)] public static extern int XSetInputFocus(nint display, nuint w, int revertTo, nuint time);
    [DllImport(Lib)] public static extern int XSendEvent(nint display, nuint w, int propagate, long mask, XEvent* e);
    [DllImport(Lib)] public static extern void XSetWMNormalHints(nint display, nuint w, ref XSizeHints hints);
    [DllImport(Lib)] public static extern int XSetWMHints(nint display, nuint w, ref XWMHints hints);
    [DllImport(Lib)] public static extern int XSetClassHint(nint display, nuint w, ref XClassHint hint);
    [DllImport(Lib)] public static extern int XSetWMProtocols(nint display, nuint w, nuint* protocols, int count);
    [DllImport(Lib)] public static extern int XStoreName(nint display, nuint w, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern nuint XCreateFontCursor(nint display, uint shape);
    [DllImport(Lib)] public static extern int XDefineCursor(nint display, nuint w, nuint cursor);
    [DllImport(Lib)] public static extern int XFreePixmap(nint display, nuint pixmap);
    [DllImport(Lib)] public static extern int XGrabKey(nint display, int keycode, uint modifiers, nuint grabWindow, int ownerEvents, int pointerMode, int keyboardMode);
    [DllImport(Lib)] public static extern int XUngrabKey(nint display, int keycode, uint modifiers, nuint grabWindow);
    [DllImport(Lib)] public static extern int XUngrabPointer(nint display, nuint time);
    [DllImport(Lib)] public static extern byte XKeysymToKeycode(nint display, nuint keysym);
    [DllImport(Lib)] public static extern int XMatchVisualInfo(nint display, int screen, int depth, int cls, out XVisualInfoShort info);
    [DllImport(Lib)] public static extern nuint XCreateColormap(nint display, nuint w, nint visual, int alloc);

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    public struct XVisualInfoShort { public nint visual; public nuint visualid; public int screen, depth, c_class; }

    [DllImport(Composite)] public static extern int XCompositeQueryExtension(nint display, out int eventBase, out int errorBase);
    [DllImport(Composite)] public static extern void XCompositeRedirectWindow(nint display, nuint w, int update);
    [DllImport(Composite)] public static extern void XCompositeUnredirectWindow(nint display, nuint w, int update);
    [DllImport(Composite)] public static extern nuint XCompositeNameWindowPixmap(nint display, nuint w);

    [DllImport(Randr)] public static extern XRRMonitorInfo* XRRGetMonitors(nint display, nuint w, int active, out int count);
    [DllImport(Randr)] public static extern void XRRFreeMonitors(XRRMonitorInfo* monitors);
    [DllImport(Randr)] public static extern int XRRSelectInput(nint display, nuint w, int mask);
    [DllImport(Randr)] public static extern int XRRQueryExtension(nint display, out int eventBase, out int errorBase);
}
