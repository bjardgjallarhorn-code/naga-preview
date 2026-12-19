using NagaPreview.Linux.Drawing;
using NagaPreview.Linux.Native;
using NagaPreview.Linux.Platform;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux.Windows;

// One live preview: a borderless, always-on-top X11 window showing an EVE client scaled down (XComposite +
// Cairo, drawn on the X server), with the warning overlay on the picture, an optional zoomed module view, and the
// caption row (name, MINIMIZED badge, Active checkbox) and HP strip underneath. Click = switch to the client,
// drag = move (unless positions are locked). Same layout and behaviour as the Windows PreviewWindow.
internal sealed unsafe class PreviewWindow
{
    private const double FrameInset = 1, RackGap = 3, CaptionHeight = 19, HpStripHeight = 13, MinFitPicture = 40;
    private static readonly Rgb Background = new(0x0B, 0x11, 0x18), Hairline = new(0x22, 0x38, 0x4B), CaptionText = new(0xE6, 0xEE, 0xF5),
        HpBack = new(0x17, 0x22, 0x2D), HpLabel = new(0x7F, 0x93, 0xA6), ShieldBar = new(0x2E, 0x8F, 0xE6), ArmorBar = new(0xC9, 0x85, 0x2C),
        HullBar = new(0xC4, 0x46, 0x4F), BadgeFill = new(0xE0, 0xA0, 0x30), BadgeBorder = new(0xCC, 0x9A, 0x3C), BadgeText = new(0xF2, 0xC4, 0x6B),
        CheckText = new(0xAF, 0xC0, 0xCF), CheckBox = new(0x7F, 0x93, 0xA6), CheckMark = new(0x3F, 0xE0, 0xC8), White = new(0xFF, 0xFF, 0xFF);

    private readonly Settings _settings;
    private readonly AlertOverlay _overlay = new();
    private nuint _window;
    private nint _surface;
    private int _width, _height, _x, _y;
    private bool _visible, _dirty = true, _minimized, _unavailable;
    private long _lastDraw;
    private nint _back, _panel;                     // back buffer, and the caption / HP strip drawn once until it changes
    private int _backW, _backH;
    private bool _panelDirty = true;

    // mouse
    private bool _down, _dragging, _wmMove;
    private int _downRootX, _downRootY, _downX, _downY;
    private nint _moveSave;
    private (double X, double Y, double W, double H) _checkRect;

    // module view
    private RackView? _rack;
    private int _rackHeight = 70;
    private (int Width, int Height) _clientSize;   // last real client size (kept while minimized)

    // HP strip
    private (int S, int A, int H)? _hp;
    private string _hpSource = "";
    private bool _keepActive, _active;
    private Rgb _activeColor = AlertStyle.Active;

    public EveClient Client { get; private set; }
    public event Action<PreviewWindow>? PositionChanged;
    public event Action<PreviewWindow, bool>? KeepActiveToggled;
    public event Action<PreviewWindow, double>? AreaAspectMeasured;
    public event Action<PreviewWindow>? Activated;

    public nuint XWindow => _window;
    public bool IsVisible => _visible;
    public double Width => _width;
    public double Height => _height;

    public double Left
    {
        get => _x;
        set { _x = (int)Math.Round(value); if (_window != 0) X.XMoveWindow(XConn.Display, _window, _x, _y); }
    }

    public double Top
    {
        get => _y;
        set { _y = (int)Math.Round(value); if (_window != 0) X.XMoveWindow(XConn.Display, _window, _x, _y); }
    }

    private bool Fill => _rack is { FillPreview: true };
    private bool Strip => _rack != null && !Fill;
    private bool Fit => _rack is { FillPreview: true, ResizePreview: true };
    private Capture Capture => Capture.For((nuint)Client.Handle);
    private double PanelHeight => CaptionHeight + (_settings.ShowHpBars ? HpStripHeight : 0);
    private double BottomReserve => PanelHeight + FrameInset + 2;

    public PreviewWindow(EveClient client, Settings settings)
    {
        Client = client; _settings = settings;
        _minimized = Wm.IsMinimized((nuint)client.Handle);
        _unavailable = !Capture.Available;
        var size = WindowSize();
        _width = (int)size.W; _height = (int)size.H;
        Create();
    }

    private void Create()
    {
        var attributes = new X.XSetWindowAttributes
        {
            background_pixel = 0x0B1117, border_pixel = 0, bit_gravity = 1,
            event_mask = X.ExposureMask | X.ButtonPressMask | X.ButtonReleaseMask | X.PointerMotionMask | X.StructureNotifyMask
        };
        _window = X.XCreateWindow(XConn.Display, XConn.Root, _x, _y, (uint)_width, (uint)_height, 0, 0, 1, 0,
            (nuint)(X.CWBackPixel | X.CWBorderPixel | X.CWBitGravity | X.CWEventMask), ref attributes);
        var nameBytes = System.Text.Encoding.ASCII.GetBytes("naga-preview\0NagaPreview\0");
        fixed (byte* name = nameBytes)
        {
            var hint = new X.XClassHint { res_name = (nint)name, res_class = (nint)(name + 13) };
            X.XSetClassHint(XConn.Display, _window, ref hint);
        }
        SetTitle();
        XConn.SetLongs(_window, "_NET_WM_WINDOW_TYPE", X.XA_ATOM, new[] { XConn.Atom("_NET_WM_WINDOW_TYPE_UTILITY") });
        // No title bar or border (Motif hints: flags = decorations, decorations = none).
        XConn.SetLongs(_window, "_MOTIF_WM_HINTS", XConn.Atom("_MOTIF_WM_HINTS"), new nuint[] { 2, 0, 0, 0, 0 });
        XConn.SetLongs(_window, "_NET_WM_USER_TIME", X.XA_CARDINAL, new nuint[] { 0 });   // never takes focus when shown
        var hints = new X.XWMHints { flags = X.InputHint | X.StateHint, input = 0, initial_state = 1 };
        X.XSetWMHints(XConn.Display, _window, ref hints);
        var icon = AppIcons.WmIconData();
        if (icon.Length > 0) XConn.SetLongs(_window, "_NET_WM_ICON", X.XA_CARDINAL, icon);
        SetStateProperty();
        SetSizeHints();
        var deleteAtom = XConn.Atom("WM_DELETE_WINDOW");
        X.XSetWMProtocols(XConn.Display, _window, &deleteAtom, 1);
        X.XDefineCursor(XConn.Display, _window, X.XCreateFontCursor(XConn.Display, 68 /* XC_left_ptr */));
        _surface = Cairo.cairo_xlib_surface_create(XConn.Display, _window, XConn.Visual, _width, _height);
    }

    private void SetTitle() => XConn.SetUtf8(_window, "_NET_WM_NAME", "Naga Preview: " + Client.DisplayName);

    private void SetStateProperty()
    {
        var states = new List<nuint> { XConn.Atom("_NET_WM_STATE_SKIP_TASKBAR"), XConn.Atom("_NET_WM_STATE_SKIP_PAGER") };
        if (_settings.AlwaysOnTop) states.Add(XConn.Atom("_NET_WM_STATE_ABOVE"));
        XConn.SetLongs(_window, "_NET_WM_STATE", X.XA_ATOM, states.ToArray());
    }

    private void SetSizeHints()
    {
        var hints = new X.XSizeHints
        {
            flags = X.USPosition | X.PPosition | X.USSize | X.PSize | X.PMinSize | X.PMaxSize | X.PWinGravity,
            x = _x, y = _y, width = _width, height = _height,
            min_width = _width, min_height = _height, max_width = _width, max_height = _height, win_gravity = 1
        };
        X.XSetWMNormalHints(XConn.Display, _window, ref hints);
    }

    // ---------- showing and placing ----------

    public void Show()
    {
        if (_visible) return;
        _visible = true;
        SetSizeHints();
        SetStateProperty();
        X.XMapWindow(XConn.Display, _window);
        X.XMoveWindow(XConn.Display, _window, _x, _y);   // some window managers place a window themselves on first map
        _dirty = true;
        XConn.Flush();
    }

    public void Hide()
    {
        if (!_visible) return;
        _visible = false;
        X.XWithdrawWindow(XConn.Display, _window, XConn.Screen);
        XConn.Flush();
    }

    public void Close()
    {
        Hide();
        if (_moveSave != 0) { Loop.Cancel(_moveSave); _moveSave = 0; }
        ReleaseBuffers();
        _overlay.Release();
        if (_surface != 0) { Cairo.cairo_surface_destroy(_surface); _surface = 0; }
        if (_window != 0) { X.XDestroyWindow(XConn.Display, _window); _window = 0; }
        XConn.Flush();
    }

    // True when the middle of the preview's top edge is on some monitor.
    public bool IsOnScreen() => Screens.IsOnScreen(_x + _width / 2.0, _y + 10);

    public void ApplySettings()
    {
        SetStateProperty();
        if (_visible)
            XConn.SendRootMessage(_window, "_NET_WM_STATE", _settings.AlwaysOnTop ? 1 : 0, (long)XConn.Atom("_NET_WM_STATE_ABOVE"));
        ApplyWindowSize();
        _dirty = _panelDirty = true;
    }

    // Normally the preview size (plus the module strip). With "resize the preview to this area" the picture takes
    // the area's shape and the window's longest side equals the longest side of the preview size.
    private (double W, double H) WindowSize()
    {
        var normal = (W: (double)_settings.PreviewWidth, H: _settings.PreviewHeight + (Strip ? _rackHeight + RackGap : 0));
        if (!Fit || AreaAspect() is not { } aspect) return normal;
        var work = Screens.WorkArea();
        var fit = DwmHelper.FitWindowSize(aspect, Math.Max(_settings.PreviewWidth, _settings.PreviewHeight),
            2 * FrameInset, FrameInset + BottomReserve, work.W - 20, work.H - 20, MinFitPicture);
        return fit is { } f ? (f.Width, f.Height) : normal;
    }

    private double? AreaAspect()
    {
        if (_rack == null) return null;
        if (_rack.AspectOn(_clientSize.Width, _clientSize.Height) is { } live) return live;
        return _rack.AreaAspect > 0 ? _rack.AreaAspect : null;
    }

    private bool ApplyWindowSize()
    {
        var (w, h) = WindowSize();
        int nw = Math.Max(40, (int)Math.Round(w)), nh = Math.Max(40, (int)Math.Round(h));
        if (nw == _width && nh == _height) return false;
        _width = nw; _height = nh;
        SetSizeHints();
        X.XResizeWindow(XConn.Display, _window, (uint)_width, (uint)_height);
        Cairo.cairo_xlib_surface_set_size(_surface, _width, _height);
        _dirty = true;
        return true;
    }

    public void UpdateClient(EveClient client)
    {
        bool titleChanged = client.Title != Client.Title;
        Client = client;
        if (titleChanged) { SetTitle(); _dirty = _panelDirty = true; }
        RefreshMinimized();
    }

    public void RefreshMinimized()
    {
        bool minimized = Wm.IsMinimized((nuint)Client.Handle);
        if (minimized == _minimized) return;
        _minimized = minimized;
        _dirty = _panelDirty = true;
    }

    // ---------- module view ----------

    public void SetRackView(RackView? view, int height)
    {
        var next = view is { Enabled: true } ? view.Clone() : null;
        next?.Normalize();
        bool same = (next == null && _rack == null) ||
                    (next != null && _rack != null && height == _rackHeight && next.X == _rack.X && next.Y == _rack.Y &&
                     next.Width == _rack.Width && next.Height == _rack.Height && next.FillPreview == _rack.FillPreview &&
                     next.ResizePreview == _rack.ResizePreview && next.AreaAspect == _rack.AreaAspect);
        if (same) return;
        _rack = next; _rackHeight = height;
        ApplyWindowSize();
        _dirty = true;
    }

    // ---------- state from MainWindow ----------

    public void SetAlerts(IReadOnlyList<AlertLayer> layers, IReadOnlyList<AlertChip> chips, IntelBanner? banner)
    {
        if (_overlay.SetAlerts(layers, chips, banner)) _dirty = true;
    }

    public void SetModuleIcons(IReadOnlyList<ModuleIcon> icons, double size)
    {
        if (_overlay.SetIcons(icons, size)) _dirty = true;
    }

    public void SetActiveHighlight(bool on, bool pulse, Rgb color)
    {
        if (_overlay.SetActive(on, pulse, color)) _dirty = true;
        if (on != _active || color != _activeColor) { _active = on; _activeColor = color; _dirty = true; }
    }

    public void SetKeepActive(bool keep)
    {
        if (keep == _keepActive) return;
        _keepActive = keep;
        _dirty = _panelDirty = true;
    }

    public void SetHpOverlay((double Shield, double Armor, double Hull)? values, string source)
    {
        (int, int, int)? rounded = values is { } v ? ((int)Math.Round(v.Shield), (int)Math.Round(v.Armor), (int)Math.Round(v.Hull)) : null;
        if (rounded == _hp && source == _hpSource) return;
        _hp = rounded; _hpSource = source;
        if (_settings.ShowHpBars) _dirty = _panelDirty = true;
    }

    public void ActivateClient()
    {
        Wm.Activate((nuint)Client.Handle);
        Activated?.Invoke(this);
    }

    public void Invalidate() => _dirty = true;

    // ---------- drawing ----------

    // Called by the app's frame timer (every 40 ms). Redraws when something changed, an animation runs, or the
    // client picture is due (frameMs, the preview frame rate). Minimized clients only redraw on changes.
    public void Tick(long now, int frameMs)
    {
        if (!_visible || _window == 0) return;
        bool due = _dirty || (_overlay.Animating && now - _lastDraw >= 40) ||
                   (!_minimized && !_unavailable && now - _lastDraw >= frameMs);
        if (!due) return;
        _dirty = false;
        _lastDraw = now;
        Render();
    }

    private void Render()
    {
        var capture = Capture;
        if (!_minimized) capture.Update();
        if (capture.Surface != 0 && !_minimized) _clientSize = (capture.Width, capture.Height);
        if (Fit && FollowAreaShape()) { }   // resized: drawn at the new size below
        if (_back == 0 || _backW != _width || _backH != _height)
        {
            ReleaseBuffers();
            _back = Cairo.cairo_surface_create_similar(_surface, Cairo.ContentColor, _width, _height);
            _backW = _width; _backH = _height;
        }
        var cr = Cairo.cairo_create(_back);
        Background.Set(cr);
        Cairo.cairo_paint(cr);

        double reserved = BottomReserve + (Strip ? _rackHeight + RackGap : 0);
        double left = FrameInset, top = FrameInset, width = _width - 2 * FrameInset, height = _height - FrameInset - reserved;
        var picture = (X: left, Y: top, W: width, H: height);
        if (width >= 8 && height >= 8)
        {
            double sx = 0, sy = 0, sw = _clientSize.Width, sh = _clientSize.Height;
            if (Fill && sw > 0 && sh > 0)
            {
                var crop = DwmHelper.FillSourceRect(_rack!, new NagaPreview.Services.Native.Size { Width = (int)sw, Height = (int)sh }, width / height);
                sx = crop.Left; sy = crop.Top; sw = crop.Right - crop.Left; sh = crop.Bottom - crop.Top;
            }
            if (sw > 0 && sh > 0)
            {
                double scale = Math.Min(width / sw, height / sh);
                double w = sw * scale, h = sh * scale;
                picture = (left + (width - w) / 2, top + (height - h) / 2, w, h);
                if (capture.Surface != 0) Paint(cr, capture.Surface, sx, sy, sw, sh, picture.X, picture.Y, w, h, 0);
            }
            else if (_unavailable || capture.Surface == 0)
            {
                Drawing.Draw.Text(cr, _unavailable ? "Preview unavailable (no XComposite)" : _minimized ? "Minimized: picture shows once restored" : "Waiting for the client picture…",
                    AlertStyle.HudFont, 11, Pango.WeightNormal, HpLabel, left + 6, top + height / 2 - 8, width - 12);
            }
        }

        if (Strip) DrawRack(cr, capture);
        double panelTop = _height - FrameInset - PanelHeight;
        if (_panel == 0 || _panelDirty)
        {
            if (_panel != 0) Cairo.cairo_surface_destroy(_panel);
            _panel = Cairo.cairo_surface_create_similar(_surface, Cairo.ContentColor, _width, (int)Math.Ceiling(PanelHeight + FrameInset));
            var pcr = Cairo.cairo_create(_panel);
            Cairo.cairo_translate(pcr, 0, -panelTop);
            DrawPanel(pcr);
            Cairo.cairo_destroy(pcr);
            _panelDirty = false;
        }
        Cairo.cairo_set_source_surface(cr, _panel, 0, panelTop);
        Cairo.cairo_paint(cr);
        _overlay.Draw(cr, picture.X, picture.Y, picture.W, picture.H);
        // Hairline round the whole preview: green (or the chosen colour) on the client you're in.
        Drawing.Draw.Frame(cr, 0, 0, _width, _height, _active ? _activeColor : Hairline, _active ? 0.85 : 1);

        Cairo.cairo_destroy(cr);
        var wcr = Cairo.cairo_create(_surface);
        Cairo.cairo_set_source_surface(wcr, _back, 0, 0);
        Cairo.cairo_set_operator(wcr, Cairo.OperatorSource);
        Cairo.cairo_paint(wcr);
        Cairo.cairo_destroy(wcr);
        Cairo.cairo_surface_flush(_surface);
    }

    private void ReleaseBuffers()
    {
        if (_back != 0) { Cairo.cairo_surface_destroy(_back); _back = 0; }
        if (_panel != 0) { Cairo.cairo_surface_destroy(_panel); _panel = 0; }
        foreach (var m in _mips.Values) Cairo.cairo_surface_destroy(m.Surface);
        _mips.Clear();
        _panelDirty = true;
    }

    // Scales part of the client picture into a rectangle of this window, all on the X server. A big shrink is done
    // in halving steps first (bilinear at exactly half size averages each 2x2 block), then one last bilinear step:
    // sharp like a proper downscale, without Cairo pulling the picture back into this process.
    private readonly Dictionary<(int Slot, int Level), (nint Surface, int W, int H)> _mips = new();

    private void Paint(nint cr, nint source, double sx, double sy, double sw, double sh, double dx, double dy, double dw, double dh, int slot)
    {
        nint src = source;
        int level = 0;
        while (sw / 2 >= dw * 1.25 && sh / 2 >= dh * 1.25 && level < 5)
        {
            int nw = (int)Math.Ceiling(sw / 2), nh = (int)Math.Ceiling(sh / 2);
            var mip = Mip(slot, level, nw, nh);
            var mcr = Cairo.cairo_create(mip);
            Cairo.cairo_scale(mcr, nw / sw, nh / sh);
            Cairo.cairo_set_source_surface(mcr, src, -sx, -sy);
            Cairo.cairo_pattern_set_filter(Cairo.cairo_get_source(mcr), Cairo.FilterBilinear);
            Cairo.cairo_pattern_set_extend(Cairo.cairo_get_source(mcr), Cairo.ExtendPad);
            Cairo.cairo_set_operator(mcr, Cairo.OperatorSource);
            Cairo.cairo_paint(mcr);
            Cairo.cairo_destroy(mcr);
            src = mip; sx = 0; sy = 0; sw = nw; sh = nh;
            level++;
        }
        Cairo.cairo_save(cr);
        Cairo.cairo_rectangle(cr, dx, dy, dw, dh);
        Cairo.cairo_clip(cr);
        Cairo.cairo_translate(cr, dx, dy);
        Cairo.cairo_scale(cr, dw / sw, dh / sh);
        Cairo.cairo_set_source_surface(cr, src, -sx, -sy);
        var pattern = Cairo.cairo_get_source(cr);
        Cairo.cairo_pattern_set_filter(pattern, Cairo.FilterBilinear);
        Cairo.cairo_pattern_set_extend(pattern, Cairo.ExtendPad);
        Cairo.cairo_set_operator(cr, Cairo.OperatorSource);
        Cairo.cairo_paint(cr);
        Cairo.cairo_restore(cr);
    }

    private nint Mip(int slot, int level, int w, int h)
    {
        if (_mips.TryGetValue((slot, level), out var m) && m.W == w && m.H == h) return m.Surface;
        if (m.Surface != 0) Cairo.cairo_surface_destroy(m.Surface);
        var surface = Cairo.cairo_surface_create_similar(_surface, Cairo.ContentColor, w, h);
        _mips[(slot, level)] = (surface, w, h);
        return surface;
    }

    // "Resize the preview to this area": keeps the window in the area's shape and remembers a newly measured shape.
    private bool FollowAreaShape()
    {
        if (_rack!.AspectOn(_clientSize.Width, _clientSize.Height) is { } aspect &&
            (_rack.AreaAspect <= 0 || Math.Abs(aspect / _rack.AreaAspect - 1) > 0.01))
        {
            _rack.AreaAspect = aspect;
            AreaAspectMeasured?.Invoke(this, aspect);
        }
        return ApplyWindowSize();
    }

    private void DrawRack(nint cr, Capture capture)
    {
        double width = _width - 2 * FrameInset, height = _rackHeight;
        double left = FrameInset, top = _height - BottomReserve - height;
        if (width < 8 || height < 8 || _clientSize.Width <= 0 || capture.Surface == 0) return;
        var source = DwmHelper.SourceRect(_rack!, new NagaPreview.Services.Native.Size { Width = _clientSize.Width, Height = _clientSize.Height });
        double sw = Math.Max(1, source.Right - source.Left), sh = Math.Max(1, source.Bottom - source.Top);
        double scale = Math.Min(width / sw, height / sh);
        double w = sw * scale, h = sh * scale;
        Paint(cr, capture.Surface, source.Left, source.Top, sw, sh, left + (width - w) / 2, top + (height - h) / 2, w, h, 1);
    }

    private void DrawPanel(nint cr)
    {
        double panelTop = _height - FrameInset - PanelHeight;
        Drawing.Draw.Fill(cr, FrameInset, panelTop, _width - 2 * FrameInset, PanelHeight, Background);
        double y = panelTop;
        if (_settings.ShowHpBars)
        {
            DrawHp(cr, 3, y + 2, _width - 6, 11);
            y += HpStripHeight;
        }
        // Caption row, right to left: Active checkbox, MINIMIZED badge, then the name in what's left.
        double right = _width - FrameInset - 5;
        var (aw, ah) = Drawing.Draw.Measure(cr, "Active", AlertStyle.TextFont, 10, Pango.WeightNormal);
        double box = 11, rowMid = y + CaptionHeight / 2;
        double checkLeft = right - aw - box - 4;
        _checkRect = (checkLeft - 3, y, right - checkLeft + 6, CaptionHeight);
        Drawing.Draw.RoundRect(cr, checkLeft + 0.5, rowMid - box / 2 + 0.5, box - 1, box - 1, 2);
        new Rgb(0x15, 0x21, 0x3F).Set(cr);
        Cairo.cairo_fill_preserve(cr);
        CheckBox.Set(cr);
        Cairo.cairo_set_line_width(cr, 1);
        Cairo.cairo_stroke(cr);
        if (_keepActive)
        {
            Cairo.cairo_move_to(cr, checkLeft + 2.5, rowMid);
            Cairo.cairo_line_to(cr, checkLeft + 4.8, rowMid + 2.6);
            Cairo.cairo_line_to(cr, checkLeft + 8.8, rowMid - 2.8);
            CheckMark.Set(cr);
            Cairo.cairo_set_line_width(cr, 1.8);
            Cairo.cairo_set_line_cap(cr, Cairo.LineCapRound);
            Cairo.cairo_stroke(cr);
        }
        Drawing.Draw.Text(cr, "Active", AlertStyle.TextFont, 10, Pango.WeightNormal, CheckText, checkLeft + box + 4, rowMid - ah / 2.0);
        right = checkLeft - 6;
        if (_minimized)
        {
            var (bw, bh) = Drawing.Draw.Measure(cr, "MINIMIZED", AlertStyle.HudFont, 9, Pango.WeightNormal);
            double badgeW = bw + 8, badgeH = Math.Max(12, bh + 1), badgeLeft = right - badgeW;
            Drawing.Draw.RoundRect(cr, badgeLeft + 0.5, rowMid - badgeH / 2 + 0.5, badgeW - 1, badgeH - 1, 3);
            BadgeFill.Set(cr, 0x33 / 255.0);
            Cairo.cairo_fill_preserve(cr);
            BadgeBorder.Set(cr);
            Cairo.cairo_set_line_width(cr, 1);
            Cairo.cairo_stroke(cr);
            Drawing.Draw.Text(cr, "MINIMIZED", AlertStyle.HudFont, 9, Pango.WeightNormal, BadgeText, badgeLeft + 4, rowMid - bh / 2.0);
            right = badgeLeft - 5;
        }
        if (_settings.ShowLabels)
        {
            var text = Client.DisplayName + (_unavailable ? " (preview unavailable)" : "");
            var layout = Drawing.Draw.Layout(cr, text, AlertStyle.HudFont, 12, Pango.WeightNormal, Math.Max(10, right - 5 - FrameInset));
            var (_, th) = Drawing.Draw.Size(layout);
            Drawing.Draw.Show(cr, layout, FrameInset + 5, rowMid - th / 2.0, CaptionText);
            Drawing.Draw.Free(layout);
        }
    }

    // Shield / armor / hull: three slim bars with the percentages inside; FEED / EST / HP? on the left.
    private void DrawHp(nint cr, double x, double y, double w, double h)
    {
        string label = _hp.HasValue ? _hpSource : "HP?";
        var (lw, lh) = Drawing.Draw.Text(cr, label, AlertStyle.HudFont, 8.5, Pango.WeightNormal, HpLabel, x, y + (h - 11) / 2 - 0.5);
        double barsLeft = x + lw + 4, barsWidth = w - lw - 4, each = (barsWidth - 6) / 3;
        var (s, a, hull) = _hp ?? (0, 0, 0);
        (int Value, Rgb Color)[] bars = { (s, ShieldBar), (a, ArmorBar), (hull, HullBar) };
        for (int i = 0; i < 3; i++)
        {
            double bx = barsLeft + i * (each + 3);
            Drawing.Draw.Fill(cr, bx, y, each, h, HpBack);
            if (_hp.HasValue) Drawing.Draw.Fill(cr, bx, y, each * Math.Clamp(bars[i].Value, 0, 100) / 100.0, h, bars[i].Color);
            if (_hp.HasValue && _settings.ShowHpPercentages)
            {
                var layout = Drawing.Draw.Layout(cr, $"{bars[i].Value}%", AlertStyle.HudFont, 8.5, Pango.WeightNormal);
                var (tw, th) = Drawing.Draw.Size(layout);
                Drawing.Draw.Show(cr, layout, bx + (each - tw) / 2, y + (h - th) / 2, White);
                Drawing.Draw.Free(layout);
            }
        }
    }

    // ---------- X events for this window ----------

    public void HandleEvent(in X.XEvent e)
    {
        switch (e.type)
        {
            case X.Expose:
                if (e.expose_count == 0) _dirty = true;
                break;
            case X.ConfigureNotify:
                OnConfigure(e);
                break;
            case X.ButtonPress when e.keycode == 1:
                _down = true; _dragging = false;
                _downRootX = e.x_root; _downRootY = e.y_root; _downX = _x; _downY = _y;
                break;
            case X.MotionNotify when _down && (e.state & X.Button1Mask) != 0:
                OnDrag(e);
                break;
            case X.ButtonRelease when e.keycode == 1:
                if (_down && !_dragging) Click(e.x, e.y);
                else if (_dragging && !_wmMove) PositionChanged?.Invoke(this);
                _down = false; _dragging = false;
                break;
            case X.ButtonRelease when e.keycode == 3:
                ActivateClient();
                break;
        }
    }

    private void Click(int x, int y)
    {
        var r = _checkRect;
        if (x >= r.X && x <= r.X + r.W && y >= r.Y && y <= r.Y + r.H)
        {
            _keepActive = !_keepActive;
            _dirty = _panelDirty = true;
            KeepActiveToggled?.Invoke(this, _keepActive);
            return;
        }
        ActivateClient();
    }

    private void OnDrag(in X.XEvent e)
    {
        int dx = e.x_root - _downRootX, dy = e.y_root - _downRootY;
        if (!_dragging)
        {
            if (Math.Abs(dx) < 4 && Math.Abs(dy) < 4) return;
            if (_settings.LockPositions) { _down = false; return; }
            _dragging = true;
            if (Wm.Supports("_NET_WM_MOVERESIZE"))
            {
                // Let the window manager move it: snaps, edges and Wayland desktops all behave as for any window.
                _wmMove = true; _down = false;
                X.XUngrabPointer(XConn.Display, e.time);
                XConn.SendRootMessage(_window, "_NET_WM_MOVERESIZE", e.x_root, e.y_root, 8 /* move */, 1, 1);
                XConn.Flush();
                return;
            }
        }
        if (!_wmMove) { _x = _downX + dx; _y = _downY + dy; X.XMoveWindow(XConn.Display, _window, _x, _y); }
    }

    private void OnConfigure(in X.XEvent e)
    {
        int x, y;
        if (e.send_event != 0) { x = e.cfg_x; y = e.cfg_y; }
        else if (X.XTranslateCoordinates(XConn.Display, _window, XConn.Root, 0, 0, out x, out y, out _) == 0) return;
        if (e.cfg_width > 0 && e.cfg_height > 0 && (e.cfg_width != _width || e.cfg_height != _height))
        {
            // The window manager has the final say on size; keep drawing at the size we asked for.
            _dirty = true;
        }
        if (x == _x && y == _y) return;
        _x = x; _y = y;
        if (!_wmMove) return;
        // A window-manager move sends many of these; save once it settles.
        if (_moveSave != 0) Loop.Cancel(_moveSave);
        _moveSave = Loop.Once(400, () => { _moveSave = 0; _wmMove = false; _dragging = false; PositionChanged?.Invoke(this); });
    }
}
