using NagaPreview.Linux.Native;

namespace NagaPreview.Linux.Platform;

internal readonly record struct Box(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}

// Monitors (XRandR) and the usable area of the main one (minus panels, from _NET_WORKAREA).
internal static unsafe class Screens
{
    private static List<Box>? _monitors;
    private static int _primary;
    private static long _readAt;

    public static void Invalidate() => _monitors = null;

    public static List<Box> Monitors()
    {
        long now = Environment.TickCount64;
        if (_monitors != null && now - _readAt < 5000) return _monitors;
        _readAt = now;
        var list = new List<Box>();
        _primary = 0;
        if (XConn.HasRandr)
        {
            try
            {
                var info = X.XRRGetMonitors(XConn.Display, XConn.Root, 1, out int count);
                if (info != null)
                {
                    for (int i = 0; i < count; i++)
                    {
                        list.Add(new Box(info[i].x, info[i].y, info[i].width, info[i].height));
                        if (info[i].primary != 0) _primary = i;
                    }
                    X.XRRFreeMonitors(info);
                }
            }
            catch (EntryPointNotFoundException) { }
        }
        if (list.Count == 0)
            list.Add(new Box(0, 0, X.XDisplayWidth(XConn.Display, XConn.Screen), X.XDisplayHeight(XConn.Display, XConn.Screen)));
        return _monitors = list;
    }

    public static Box Primary()
    {
        var list = Monitors();
        return list[Math.Clamp(_primary, 0, list.Count - 1)];
    }

    // The main monitor minus panels and docks.
    public static Box WorkArea()
    {
        var primary = Primary();
        var area = XConn.GetLongs(XConn.Root, "_NET_WORKAREA", X.XA_CARDINAL, 4);
        if (area is not { Length: 4 }) return primary;
        double x0 = Math.Max(primary.X, (long)area[0]), y0 = Math.Max(primary.Y, (long)area[1]);
        double x1 = Math.Min(primary.Right, (long)area[0] + (long)area[2]), y1 = Math.Min(primary.Bottom, (long)area[1] + (long)area[3]);
        return x1 - x0 >= 200 && y1 - y0 >= 200 ? new Box(x0, y0, x1 - x0, y1 - y0) : primary;
    }

    public static bool IsOnScreen(double x, double y) => Monitors().Any(m => m.Contains(x, y));
}
