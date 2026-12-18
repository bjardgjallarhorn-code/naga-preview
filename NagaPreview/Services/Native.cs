using System.Runtime.InteropServices;
namespace NagaPreview.Services;
internal static class Native
{
    public delegate bool EnumWindowsProc(nint hwnd, nint lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(nint hwnd, [Out] char[] text, int maxCount);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] public static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] public static extern int SetWindowLong(nint hwnd, int index, int value);
    public const int GwlExStyle = -20, WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] public static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(nint hwnd, ref Point point);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern nint MonitorFromPoint(Point point, uint flags);
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; public Point(int x, int y) { X = x; Y = y; } }
    public const uint MonitorDefaultToNull = 0;
    public const uint SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010, SwpNoOwnerZOrder = 0x0200;

    // Puts a window exactly on a rectangle in screen pixels (no-op if it is already there). Used for the
    // overlay windows: placing them by WPF units goes wrong when monitors use different display scaling.
    // Window hook for overlay windows: ignore "display scaling changed". Otherwise, when the overlay is moved onto
    // a monitor with different scaling, WPF rescales it (e.g. to 2/3 going from 150% to 100%) and keeps re-applying
    // that size and position, pulling it off the preview it belongs to. Its contents are sized from the window
    // itself, so they still scale correctly.
    public static nint IgnoreDpiChange(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmDpiChanged) handled = true;
        return 0;
    }

    public static void PlaceWindow(nint hwnd, int x, int y, int width, int height)
    {
        if (hwnd == 0 || width <= 0 || height <= 0) return;
        if (GetWindowRect(hwnd, out var r) && r.Left == x && r.Top == y && r.Right - r.Left == width && r.Bottom - r.Top == height) return;
        SetWindowPos(hwnd, 0, x, y, width, height, SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder);
    }
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(nint hwnd, int command);
    public delegate void WinEventProc(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] public static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint module, WinEventProc callback, uint processId, uint threadId, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern nint OpenProcess(uint access, bool inherit, uint processId);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "QueryFullProcessImageNameW")]
    public static extern bool QueryFullProcessImageName(nint process, uint flags, [Out] char[] path, ref int size);
    [DllImport("dwmapi.dll")] public static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumbnail);
    [DllImport("dwmapi.dll")] public static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] public static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref DwmThumbnailProperties properties);
    [DllImport("dwmapi.dll")] public static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out Size size);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; public Rect(int l, int t, int r, int b) { Left=l;Top=t;Right=r;Bottom=b; } }
    [StructLayout(LayoutKind.Sequential)] public struct Size { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] public struct DwmThumbnailProperties
    {
        public uint Flags;
        public Rect Destination;
        public Rect Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool SourceClientAreaOnly;
    }
    public const uint DwmRect = 0x1, DwmRectSource = 0x2, DwmOpacity = 0x4, DwmVisible = 0x8, DwmSourceClientAreaOnly = 0x10;
    public const uint ProcessQueryLimitedInformation = 0x1000;
    public const int WmHotkey = 0x0312, WmDpiChanged = 0x02E0, SwMinimize = 6, SwRestore = 9, SwShowMinNoActive = 7;
    public const uint EventSystemForeground = 0x0003, WinEventOutOfContext = 0x0000, WinEventSkipOwnProcess = 0x0002;
    public const uint ModAlt = 0x0001, ModControl = 0x0002, ModShift = 0x0004, ModWin = 0x0008, ModNoRepeat = 0x4000;
}
