using NagaPreview.Linux.Drawing;
using NagaPreview.Linux.Native;
using NagaPreview.Linux.Platform;
using NagaPreview.Models;

namespace NagaPreview.Linux.Windows;

// Shows one EVE client large and lets the user drag a box around the part to zoom in on (the module rack).
// The preview's module view follows the box live. A plain X11 window drawn with Cairo, so the live client picture
// is scaled on the X server like the previews.
internal sealed unsafe class RackAreaWindow
{
    private static readonly Rgb Back = new(0x0E, 0x15, 0x28), Host = new(0x06, 0x0B, 0x10), Hint = new(0xA7, 0xB6, 0xC6),
        Box = new(0xFF, 0xD8, 0x00), Button = new(0x0F, 0x5C, 0x63), ButtonBorder = new(0x1E, 0x6F, 0x77), White = new(0xFF, 0xFF, 0xFF);
    private const string InfoText = "Drag a box around your modules (the module rack next to the capacitor). The preview's module view updates as you drag. " +
                                    "Pick the same area on each character, or set it once and use \"Use this area for all characters\" on the Active Alerts tab. Esc cancels.";

    private readonly nuint _client;
    private readonly RackView _view;
    private readonly string _name;
    private nuint _window;
    private nint _surface, _timer;
    private int _width = 1040, _height = 720;
    private (double X, double Y, double W, double H) _area;   // where the client is drawn
    private readonly List<(string Text, Action Click, double X, double Y, double W, double H)> _buttons = new();
    private (double X, double Y)? _dragStart;
    private (int Width, int Height) _clientSize;
    private bool _closed;

    public event Action<RackView>? Changed;
    public event Action<RackView>? Saved;
    public event Action? Closed;
    public nuint XWindow => _window;

    public RackAreaWindow(EveClient client, RackView start)
    {
        _client = (nuint)client.Handle;
        _name = client.DisplayName;
        _view = start.Clone();
        _view.Enabled = true;
        _view.Normalize();
    }

    public void Show()
    {
        var work = Screens.WorkArea();
        _width = (int)Math.Min(_width, work.W - 40); _height = (int)Math.Min(_height, work.H - 40);
        int x = (int)(work.X + (work.W - _width) / 2), y = (int)(work.Y + (work.H - _height) / 2);
        var attributes = new X.XSetWindowAttributes
        {
            background_pixel = 0x0E1528,
            event_mask = X.ExposureMask | X.ButtonPressMask | X.ButtonReleaseMask | X.PointerMotionMask | X.StructureNotifyMask | X.KeyPressMask
        };
        _window = X.XCreateWindow(XConn.Display, XConn.Root, x, y, (uint)_width, (uint)_height, 0, 0, 1, 0,
            (nuint)(X.CWBackPixel | X.CWEventMask), ref attributes);
        XConn.SetUtf8(_window, "_NET_WM_NAME", $"Module view area: {_name}");
        X.XStoreName(XConn.Display, _window, $"Module view area: {_name}");
        XConn.SetLongs(_window, "_NET_WM_WINDOW_TYPE", X.XA_ATOM, new[] { XConn.Atom("_NET_WM_WINDOW_TYPE_DIALOG") });
        var hints = new X.XWMHints { flags = X.InputHint | X.StateHint, input = 1, initial_state = 1 };
        X.XSetWMHints(XConn.Display, _window, ref hints);
        var size = new X.XSizeHints { flags = X.PPosition | X.PSize | X.PMinSize, x = x, y = y, width = _width, height = _height, min_width = 560, min_height = 400 };
        X.XSetWMNormalHints(XConn.Display, _window, ref size);
        var icon = AppIcons.WmIconData();
        if (icon.Length > 0) XConn.SetLongs(_window, "_NET_WM_ICON", X.XA_CARDINAL, icon);
        var deleteAtom = XConn.Atom("WM_DELETE_WINDOW");
        X.XSetWMProtocols(XConn.Display, _window, &deleteAtom, 1);
        X.XDefineCursor(XConn.Display, _window, X.XCreateFontCursor(XConn.Display, 34 /* XC_crosshair */));
        _surface = Cairo.cairo_xlib_surface_create(XConn.Display, _window, XConn.Visual, _width, _height);
        X.XMapRaised(XConn.Display, _window);
        _timer = Loop.Every(66, Render);   // the client picture is live
        XConn.Flush();
    }

    public void Activate() { if (_window != 0) Wm.Activate(_window); }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        Loop.Cancel(_timer);
        if (_surface != 0) { Cairo.cairo_surface_destroy(_surface); _surface = 0; }
        if (_window != 0) { X.XDestroyWindow(XConn.Display, _window); _window = 0; }
        XConn.Flush();
        Closed?.Invoke();
    }

    private void SetArea(double x, double y, double w, double h)
    {
        _view.X = x; _view.Y = y; _view.Width = w; _view.Height = h;
        _view.Normalize();
        RememberAspect();
        Changed?.Invoke(_view.Clone());
        Render();
    }

    private void RememberAspect()
    {
        if (_view.AspectOn(_clientSize.Width, _clientSize.Height) is { } aspect) _view.AreaAspect = aspect;
        _view.Normalize();
    }

    private void Render()
    {
        if (_window == 0) return;
        var capture = Capture.For(_client);
        capture.Update();
        if (capture.Surface != 0) _clientSize = (capture.Width, capture.Height);
        var cr = Cairo.cairo_create(_surface);
        Cairo.cairo_push_group_with_content(cr, Cairo.ContentColor);
        Back.Set(cr);
        Cairo.cairo_paint(cr);

        // Bottom: buttons, then the info text above them.
        _buttons.Clear();
        double bh = 30, by = _height - 12 - bh, bx = _width - 12;
        var specs = new (string, Action)[]
        {
            ("Save", () => { RememberAspect(); Saved?.Invoke(_view.Clone()); Close(); }),
            ("Cancel", Close),
            ("Default area", () => { var d = new RackView(); SetArea(d.X, d.Y, d.Width, d.Height); })
        };
        foreach (var (text, click) in specs)
        {
            var (tw, th) = Drawing.Draw.Measure(cr, text, AlertStyle.TextFont, 13, Pango.WeightNormal);
            double bw = tw + 28;
            bx -= bw;
            Drawing.Draw.RoundRect(cr, bx + 0.5, by + 0.5, bw - 1, bh - 1, 4);
            Button.Set(cr);
            Cairo.cairo_fill_preserve(cr);
            ButtonBorder.Set(cr);
            Cairo.cairo_set_line_width(cr, 1);
            Cairo.cairo_stroke(cr);
            Drawing.Draw.Text(cr, text, AlertStyle.TextFont, 13, Pango.WeightNormal, White, bx + 14, by + (bh - th) / 2);
            _buttons.Add((text, click, bx, by, bw, bh));
            bx -= 6;
        }
        var info = Drawing.Draw.Layout(cr, InfoText, AlertStyle.TextFont, 12, Pango.WeightNormal, _width - 24, 4);
        var (_, ih) = Drawing.Draw.Size(info);
        double infoY = by - 6 - ih;
        Drawing.Draw.Show(cr, info, 12, infoY, Hint);
        Drawing.Draw.Free(info);

        // The client, fitted into the space above.
        double hx = 12, hy = 12, hw = _width - 24, hh = infoY - 6 - hy;
        Drawing.Draw.Fill(cr, hx, hy, hw, hh, Host);
        double sw = _clientSize.Width > 0 ? _clientSize.Width : 16, sh = _clientSize.Height > 0 ? _clientSize.Height : 9;
        if (hw > 20 && hh > 20)
        {
            double scale = Math.Min(hw / sw, hh / sh);
            double w = sw * scale, h = sh * scale;
            _area = (hx + (hw - w) / 2, hy + (hh - h) / 2, w, h);
            if (capture.Surface != 0)
            {
                Cairo.cairo_save(cr);
                Cairo.cairo_rectangle(cr, _area.X, _area.Y, w, h);
                Cairo.cairo_clip(cr);
                Cairo.cairo_translate(cr, _area.X, _area.Y);
                Cairo.cairo_scale(cr, scale, scale);
                Cairo.cairo_set_source_surface(cr, capture.Surface, 0, 0);
                Cairo.cairo_pattern_set_filter(Cairo.cairo_get_source(cr), Cairo.FilterBilinear);
                Cairo.cairo_set_operator(cr, Cairo.OperatorSource);
                Cairo.cairo_paint(cr);
                Cairo.cairo_restore(cr);
            }
            else
            {
                Drawing.Draw.Text(cr, "If the client is minimized, restore it to see it here.", AlertStyle.TextFont, 13, Pango.WeightNormal, Hint,
                    hx + 20, hy + hh / 2 - 10, hw - 40);
            }
            double bx0 = _area.X + _view.X * _area.W, by0 = _area.Y + _view.Y * _area.H;
            double bw0 = Math.Max(2, _view.Width * _area.W), bh0 = Math.Max(2, _view.Height * _area.H);
            Cairo.cairo_rectangle(cr, bx0, by0, bw0, bh0);
            Box.Set(cr, 0x30 / 255.0);
            Cairo.cairo_fill_preserve(cr);
            Box.Set(cr);
            Cairo.cairo_set_line_width(cr, 2);
            Cairo.cairo_stroke(cr);
        }

        Cairo.cairo_pop_group_to_source(cr);
        Cairo.cairo_paint(cr);
        Cairo.cairo_destroy(cr);
        Cairo.cairo_surface_flush(_surface);
    }

    public void HandleEvent(in X.XEvent e)
    {
        switch (e.type)
        {
            case X.Expose when e.expose_count == 0:
                Render();
                break;
            case X.ConfigureNotify:
                if (e.cfg_width > 0 && e.cfg_height > 0 && (e.cfg_width != _width || e.cfg_height != _height))
                {
                    _width = e.cfg_width; _height = e.cfg_height;
                    Cairo.cairo_xlib_surface_set_size(_surface, _width, _height);
                    Render();
                }
                break;
            case X.ClientMessage when (nuint)e.data0 == XConn.Atom("WM_DELETE_WINDOW"):
                Close();
                break;
            case X.KeyPress when e.keycode == X.XKeysymToKeycode(XConn.Display, 0xFF1B):
                Close();
                break;
            case X.ButtonPress when e.keycode == 1:
                foreach (var b in _buttons)
                    if (e.x >= b.X && e.x <= b.X + b.W && e.y >= b.Y && e.y <= b.Y + b.H) { b.Click(); return; }
                if (_area.W > 0 && e.x >= _area.X && e.x <= _area.X + _area.W && e.y >= _area.Y && e.y <= _area.Y + _area.H)
                    _dragStart = (e.x, e.y);
                break;
            case X.MotionNotify when _dragStart.HasValue && (e.state & X.Button1Mask) != 0:
                Report(_dragStart.Value, (e.x, e.y));
                break;
            case X.ButtonRelease when e.keycode == 1 && _dragStart.HasValue:
                Report(_dragStart.Value, (e.x, e.y));
                _dragStart = null;
                break;
        }
    }

    private void Report((double X, double Y) a, (double X, double Y) b)
    {
        double w = _area.W, h = _area.H;
        if (w < 1 || h < 1) return;
        double x0 = Math.Clamp(Math.Min(a.X, b.X) - _area.X, 0, w), x1 = Math.Clamp(Math.Max(a.X, b.X) - _area.X, 0, w);
        double y0 = Math.Clamp(Math.Min(a.Y, b.Y) - _area.Y, 0, h), y1 = Math.Clamp(Math.Max(a.Y, b.Y) - _area.Y, 0, h);
        if (x1 - x0 < 6 || y1 - y0 < 6) return;   // a click, not a drag
        SetArea(x0 / w, y0 / h, (x1 - x0) / w, (y1 - y0) / h);
    }
}
