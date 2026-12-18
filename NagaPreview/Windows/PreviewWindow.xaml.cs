using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NagaPreview.Models;
using NagaPreview.Services;
namespace NagaPreview.Windows;

public partial class PreviewWindow : Window
{
    // The thumbnail fills the window except a 1px hairline; every warning is drawn in the overlay on top.
    private const double FrameInset = 1;

    private readonly Settings _settings;
    private nint _thumbnail;
    private Native.Rect _lastDestination;
    private bool _mouseDown, _minimized, _unavailable;
    private Point _downPoint;
    private bool _hpInitialized, _lastShowPercent, _lastShowBars;
    private (int, int, int)? _lastHp;
    private string _lastHpSource = "";

    public EveClient Client { get; private set; }
    public event Action<PreviewWindow>? PositionChanged;
    public event Action<PreviewWindow, bool>? KeepActiveToggled;
    private Native.Size _lastSource;
    private Rect _thumbArea;                 // where the thumbnail is drawn, in DIPs inside this window
    private AlertOverlayWindow? _overlay;
    private readonly List<AlertLayer> _layers = new();
    private readonly List<AlertChip> _chips = new();
    private IntelBanner? _intel;
    private readonly List<ModuleIcon> _icons = new();
    private double _iconSize = 22;
    // Zoomed module view: a second DWM thumbnail of part of the client, drawn in a strip above the caption.
    private const double RackGap = 3;
    private RackView? _rack;                 // null = off
    private int _rackHeight = 70;
    private nint _rackThumb;
    private Native.Size _rackClientSize;
    private Native.Rect _rackLastDestination, _rackLastSource;

    private Native.Size _fillClientSize;
    private Native.Rect _lastCrop;
    private bool Fill => _rack is { FillPreview: true };     // the chosen area IS the preview picture
    private bool Strip => _rack != null && !Fill;             // the chosen area is a strip under the picture
    private bool Fit => _rack is { FillPreview: true, ResizePreview: true };   // ...and the window takes its shape
    private const double MinFitPicture = 40;                  // narrowest/shortest a reshaped picture gets

    // The client measured a new area shape (it was resized, or the area had none saved): MainWindow stores it
    // so the preview keeps the right shape while that client is minimized.
    public event Action<PreviewWindow, double>? AreaAspectMeasured;

    private double TotalHeight => _settings.PreviewHeight + (Strip ? _rackHeight + RackGap : 0);

    // Normally the preview size (plus the strip). With "resize the preview to this area" the picture takes the
    // area's shape and the window's longest side equals the longest side of the preview size, never bigger
    // than the main screen.
    private Size WindowSize()
    {
        var normal = new Size(_settings.PreviewWidth, TotalHeight);
        if (!Fit || AreaAspect() is not { } aspect) return normal;
        var work = SystemParameters.WorkArea;
        var fit = DwmHelper.FitWindowSize(aspect, Math.Max(_settings.PreviewWidth, _settings.PreviewHeight),
            2 * FrameInset, FrameInset + BottomReserve(), work.Width - 20, work.Height - 20, MinFitPicture);
        return fit is { } f ? new Size(f.Width, f.Height) : normal;
    }

    // Height under the picture: caption row (and HP bars) plus the hairline gaps (see UpdateThumbnail).
    private double BottomReserve()
    {
        double panel = BottomPanel.ActualHeight;
        if (panel <= 0)
        {
            BottomPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            panel = BottomPanel.DesiredSize.Height;
        }
        return panel + FrameInset + 2;
    }

    // Width / height of the chosen area in client pixels: measured live when possible, else the saved shape.
    private double? AreaAspect()
    {
        if (_rack == null) return null;
        if (_rack.AspectOn(_fillClientSize.Width, _fillClientSize.Height) is { } live) return live;
        if (!Native.IsIconic(Client.Handle) && Native.GetClientRect(Client.Handle, out var r) &&
            _rack.AspectOn(r.Right - r.Left, r.Bottom - r.Top) is { } measured) return measured;
        return _rack.AreaAspect > 0 ? _rack.AreaAspect : null;
    }

    // Applies WindowSize(); true when the window actually changed size (its SizeChanged redraws the picture).
    private bool ApplyWindowSize()
    {
        var size = WindowSize();
        bool changed = false;
        if (!(Math.Abs(Width - size.Width) <= 0.5)) { Width = size.Width; changed = true; }
        if (!(Math.Abs(Height - size.Height) <= 0.5)) { Height = size.Height; changed = true; }
        return changed;
    }

    public PreviewWindow(EveClient client, Settings settings)
    {
        InitializeComponent();
        Client = client; _settings = settings;
        ApplyWindowSize();
        Topmost = settings.AlwaysOnTop;
        ApplyPanelVisibility();
        RefreshCaption();
        Loaded += (_, _) => RegisterThumbnail();
        SizeChanged += (_, _) => UpdateThumbnail();
        BottomPanel.SizeChanged += (_, _) => UpdateThumbnail();
        DpiChanged += (_, _) => { _lastDestination = default; UpdateThumbnail(); };
        Closed += (_, _) => { UnregisterThumbnail(); _overlay?.Close(); };
        LocationChanged += (_, _) => PositionOverlay();
        IsVisibleChanged += (_, _) => SyncOverlayVisibility();
        Loaded += (_, _) => SyncOverlayVisibility();
        // Click anywhere to bring the client forward; drag anywhere to move (unless locked).
        MouseLeftButtonDown += (_, e) => { _mouseDown = true; _downPoint = e.GetPosition(this); };
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += (_, _) => { if (_mouseDown) ActivateClient(); _mouseDown = false; };
        MouseRightButtonUp += (_, _) => ActivateClient();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_mouseDown || _settings.LockPositions || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _downPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _downPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _mouseDown = false;
        try { DragMove(); } catch (InvalidOperationException) { }
        PositionChanged?.Invoke(this);
    }

    public void UpdateClient(EveClient client)
    {
        bool titleChanged = client.Title != Client.Title;
        Client = client;
        bool minimized = Native.IsIconic(client.Handle);
        if (titleChanged || minimized != _minimized) { _minimized = minimized; RefreshCaption(); }
        UpdateThumbnail(); // follows EVE window resizes; no DWM call when nothing changed
    }

    public void ApplySettings()
    {
        Topmost = _settings.AlwaysOnTop;
        ApplyPanelVisibility();
        _hpInitialized = false;
        _lastDestination = default; _rackLastDestination = default;
        UpdateLayout();          // the caption/HP panel's new height feeds the reshaped size
        ApplyWindowSize();
        UpdateLayout();
        UpdateThumbnail();
    }

    private void ApplyPanelVisibility()
    {
        // The caption row always shows (it holds the Active checkbox); "Show labels" hides just the name.
        Caption.Visibility = _settings.ShowLabels ? Visibility.Visible : Visibility.Hidden;
        HpStrip.Visibility = _settings.ShowHpBars ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshCaption()
    {
        var text = Client.DisplayName;
        if (_unavailable) text += " (preview unavailable)";
        MinimizedBadge.Visibility = _minimized ? Visibility.Visible : Visibility.Collapsed;
        Caption.Text = text;
    }

    private void RegisterThumbnail()
    {
        UnregisterThumbnail();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0 || !Native.IsWindow(Client.Handle)) return;
        _unavailable = Native.DwmRegisterThumbnail(hwnd, Client.Handle, out _thumbnail) != 0;
        if (_unavailable) _thumbnail = 0;
        if (Strip) RegisterRack();
        RefreshCaption();
        UpdateThumbnail();
    }

    private void UpdateThumbnail()
    {
        if (_thumbnail == 0 || !IsLoaded) return;
        double reserved = BottomPanel.ActualHeight + FrameInset + 2 + (Strip ? _rackHeight + RackGap : 0);
        double left = FrameInset, top = FrameInset;
        double width = ActualWidth - 2 * FrameInset, height = ActualHeight - FrameInset - reserved;
        if (width < 8 || height < 8) return;
        // Keep the client's aspect ratio (letterbox) instead of stretching it.
        // A minimized client reports a tiny source size, so keep using the last real one.
        if (!Native.IsIconic(Client.Handle) && Native.DwmQueryThumbnailSourceSize(_thumbnail, out var current) == 0 && current.Width > 0 && current.Height > 0)
            _lastSource = current;
        double sw = _lastSource.Width, sh = _lastSource.Height;
        Native.Rect crop = default;   // empty = whole client
        if (Fill)
        {
            if (!Native.IsIconic(Client.Handle) && DwmHelper.ClientSourceSize(_thumbnail, Client.Handle) is { } client) _fillClientSize = client;
            if (Fit && FollowAreaShape()) return;   // resized: SizeChanged draws it again at the new size
            if (_fillClientSize.Width > 0 && _fillClientSize.Height > 0)
            {
                crop = DwmHelper.FillSourceRect(_rack!, _fillClientSize, width / height);
                sw = crop.Right - crop.Left; sh = crop.Bottom - crop.Top;
            }
        }
        if (sw > 0 && sh > 0)
        {
            double scale = Math.Min(width / sw, height / sh);
            double w = sw * scale, h = sh * scale;
            left += (width - w) / 2; top += (height - h) / 2; width = w; height = h;
        }
        _thumbArea = new Rect(left, top, width, height);
        PositionOverlay();
        var dpi = VisualTreeHelper.GetDpi(this);
        var destination = new Native.Rect(
            (int)Math.Round(left * dpi.DpiScaleX), (int)Math.Round(top * dpi.DpiScaleY),
            (int)Math.Round((left + width) * dpi.DpiScaleX), (int)Math.Round((top + height) * dpi.DpiScaleY));
        if (!SameRect(destination, _lastDestination) || !SameRect(crop, _lastCrop))
        {
            _lastDestination = destination; _lastCrop = crop;
            bool cropped = crop.Right > crop.Left && crop.Bottom > crop.Top;
            var props = new Native.DwmThumbnailProperties
            {
                Flags = Native.DwmRect | Native.DwmOpacity | Native.DwmVisible | Native.DwmSourceClientAreaOnly | (cropped ? Native.DwmRectSource : 0),
                Destination = destination, Source = crop,
                Opacity = 255, Visible = true, SourceClientAreaOnly = true
            };
            Native.DwmUpdateThumbnailProperties(_thumbnail, ref props);
        }
        UpdateRackThumbnail(dpi);
    }

    // "Resize the preview to this area": keeps the window in the area's shape when the client changes size,
    // and reports a newly measured shape so it's remembered. Converges: the size depends only on the client.
    private bool FollowAreaShape()
    {
        if (_rack!.AspectOn(_fillClientSize.Width, _fillClientSize.Height) is { } aspect &&
            (_rack.AreaAspect <= 0 || Math.Abs(aspect / _rack.AreaAspect - 1) > 0.01))
        {
            _rack.AreaAspect = aspect;
            AreaAspectMeasured?.Invoke(this, aspect);
        }
        return ApplyWindowSize();
    }

    private static bool SameRect(Native.Rect a, Native.Rect b) =>
        a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    private void UnregisterThumbnail()
    {
        if (_thumbnail != 0) { Native.DwmUnregisterThumbnail(_thumbnail); _thumbnail = 0; }
        _lastDestination = default; _lastCrop = default;
        UnregisterRack();
    }

    // ---------- zoomed module view ----------

    // view = the area of the client to show (null or disabled = off); height = strip height in DIPs.
    public void SetRackView(RackView? view, int height)
    {
        var next = view is { Enabled: true } ? view.Clone() : null;
        next?.Normalize();
        bool same = (next == null && _rack == null) ||
                    (next != null && _rack != null && height == _rackHeight && next.X == _rack.X && next.Y == _rack.Y &&
                     next.Width == _rack.Width && next.Height == _rack.Height && next.FillPreview == _rack.FillPreview &&
                     next.ResizePreview == _rack.ResizePreview && next.AreaAspect == _rack.AreaAspect);
        if (same) return;
        bool wasFill = Fill;
        _rack = next; _rackHeight = height;
        _lastDestination = default; _lastCrop = default; _rackLastDestination = default; _rackLastSource = default;
        ApplyWindowSize();      // a strip adds to the preview; "show only this area" doesn't; "resize" reshapes it
        UpdateLayout();
        if (wasFill != Fill && _thumbnail != 0)
        {
            RegisterThumbnail();   // a fresh thumbnail drops the old crop (and sets up the strip if needed)
            return;
        }
        if (!Strip) UnregisterRack();
        else if (_rackThumb == 0 && _thumbnail != 0) RegisterRack();
        UpdateThumbnail();
    }

    private void RegisterRack()
    {
        UnregisterRack();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0 || !Native.IsWindow(Client.Handle)) return;
        if (Native.DwmRegisterThumbnail(hwnd, Client.Handle, out _rackThumb) != 0) _rackThumb = 0;
    }

    private void UnregisterRack()
    {
        if (_rackThumb != 0) { Native.DwmUnregisterThumbnail(_rackThumb); _rackThumb = 0; }
        _rackLastDestination = default; _rackLastSource = default;
    }

    private void UpdateRackThumbnail(DpiScale dpi)
    {
        if (_rackThumb == 0 || !Strip) return;
        double width = ActualWidth - 2 * FrameInset, height = _rackHeight;
        double left = FrameInset, top = ActualHeight - (BottomPanel.ActualHeight + FrameInset + 2) - height;
        if (width < 8 || height < 8) return;
        // A minimized client reports a tiny size, so keep the last real one.
        if (!Native.IsIconic(Client.Handle) && DwmHelper.ClientSourceSize(_rackThumb, Client.Handle) is { } size) _rackClientSize = size;
        if (_rackClientSize.Width <= 0 || _rackClientSize.Height <= 0) return;
        var source = DwmHelper.SourceRect(_rack!, _rackClientSize);
        double sw = Math.Max(1, source.Right - source.Left), sh = Math.Max(1, source.Bottom - source.Top);
        double scale = Math.Min(width / sw, height / sh);   // keep the area's shape, centred in the strip
        double w = sw * scale, h = sh * scale;
        left += (width - w) / 2; top += (height - h) / 2;
        var destination = new Native.Rect(
            (int)Math.Round(left * dpi.DpiScaleX), (int)Math.Round(top * dpi.DpiScaleY),
            (int)Math.Round((left + w) * dpi.DpiScaleX), (int)Math.Round((top + h) * dpi.DpiScaleY));
        if (SameRect(destination, _rackLastDestination) && SameRect(source, _rackLastSource)) return;
        _rackLastDestination = destination; _rackLastSource = source;
        var props = new Native.DwmThumbnailProperties
        {
            Flags = Native.DwmRect | Native.DwmRectSource | Native.DwmOpacity | Native.DwmVisible | Native.DwmSourceClientAreaOnly,
            Destination = destination, Source = source,
            Opacity = 255, Visible = true, SourceClientAreaOnly = true
        };
        Native.DwmUpdateThumbnailProperties(_rackThumb, ref props);
    }

    // True when the middle of the preview's top edge is on some monitor. A saved position can end up
    // off-screen (monitor unplugged, rearranged, or a different display scale on another monitor).
    public bool IsOnScreen()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0 || !Native.GetWindowRect(hwnd, out var r)) return true;
        var probe = new Native.Point((r.Left + r.Right) / 2, r.Top + 10);
        return Native.MonitorFromPoint(probe, Native.MonitorDefaultToNull) != 0;
    }

    // Shows the client's minimized state right away (the 1.5 s refresh would also catch it).
    public void RefreshMinimized()
    {
        bool minimized = Native.IsIconic(Client.Handle);
        if (minimized == _minimized) return;
        _minimized = minimized;
        RefreshCaption();
    }

    // Warnings drawn over the thumbnail: edge glows, EWAR/tank labels and the intel banner.
    // Called every alert poll; only touches the overlay when something changed.
    public void SetAlerts(IReadOnlyList<AlertLayer> layers, IReadOnlyList<AlertChip> chips, IntelBanner? intel)
    {
        if (layers.SequenceEqual(_layers) && chips.SequenceEqual(_chips) && Nullable.Equals(intel, _intel)) return;
        _layers.Clear(); _layers.AddRange(layers);
        _chips.Clear(); _chips.AddRange(chips);
        _intel = intel;
        SyncOverlayVisibility();
    }

    // Module icons down the right-hand side of the thumbnail (Active Alerts tab). Empty list = none.
    public void SetModuleIcons(IReadOnlyList<ModuleIcon> icons, double size)
    {
        if (size == _iconSize && icons.SequenceEqual(_icons)) return;
        _icons.Clear(); _icons.AddRange(icons); _iconSize = size; // copy: the caller reuses its list
        SyncOverlayVisibility();
    }

    private bool WantsOverlay => _active || _layers.Count > 0 || _chips.Count > 0 || _intel.HasValue || _icons.Count > 0;

    // The client you're in: soft green glow (optionally pulsing) and a green hairline.
    private static readonly Brush HairlineBrush = FrozenBrush(Color.FromRgb(0x22, 0x38, 0x4B));
    private bool _active, _activePulse;
    private Color _activeColor = AlertStyle.Active;

    private static Brush FrozenBrush(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }

    public void SetActiveHighlight(bool on, bool pulse, Color color)
    {
        if (on == _active && pulse == _activePulse && color == _activeColor) return;
        _active = on; _activePulse = pulse; _activeColor = color;
        IdleBorder.BorderBrush = on ? AlertStyle.BrushOf(AlertStyle.WithAlpha(color, 0.85)) : HairlineBrush;
        SyncOverlayVisibility();
    }

    // The overlay only exists while there is something to show, so a quiet preview costs nothing extra.
    private void SyncOverlayVisibility()
    {
        if (!WantsOverlay || !IsVisible || !IsLoaded)
        {
            if (_overlay != null) { _overlay.SetActive(_active, _activePulse, _activeColor); _overlay.SetAlerts(_layers, _chips, _intel); _overlay.SetIcons(_icons, _iconSize); _overlay.Hide(); }
            return;
        }
        _overlay ??= new AlertOverlayWindow { Owner = this }; // owned: always stays above this preview
        _overlay.Topmost = Topmost;
        PositionOverlay();
        _overlay.SetActive(_active, _activePulse, _activeColor);
        _overlay.SetAlerts(_layers, _chips, _intel);
        _overlay.SetIcons(_icons, _iconSize);
        if (!_overlay.IsVisible) { _overlay.Show(); PositionOverlay(); }
    }

    // Called every alert poll as a safety net: puts the overlay back on the picture if anything moved it
    // (display changes, monitors added/removed). Two cheap window calls; nothing happens if it's in place.
    public void KeepOverlayAligned()
    {
        if (_overlay is { IsVisible: true }) PositionOverlay();
    }

    private void PositionOverlay()
    {
        if (_overlay == null || !IsLoaded) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        var origin = new Native.Point(0, 0);
        if (hwnd == 0 || !Native.ClientToScreen(hwnd, ref origin)) return;
        // Same pixel rectangle the client picture is drawn into (see UpdateThumbnail), in screen pixels,
        // so the overlay sits exactly on the picture whatever the display scaling of each monitor.
        var area = _thumbArea.Width > 0 ? _thumbArea : new Rect(FrameInset, FrameInset, Math.Max(10, ActualWidth - 2 * FrameInset), Math.Max(10, ActualHeight - 2 * FrameInset));
        var dpi = VisualTreeHelper.GetDpi(this);
        int left = (int)Math.Round(area.X * dpi.DpiScaleX), top = (int)Math.Round(area.Y * dpi.DpiScaleY);
        int right = (int)Math.Round((area.X + area.Width) * dpi.DpiScaleX), bottom = (int)Math.Round((area.Y + area.Height) * dpi.DpiScaleY);
        Native.PlaceWindow(new WindowInteropHelper(_overlay).EnsureHandle(), origin.X + left, origin.Y + top, right - left, bottom - top);
    }

    public void SetKeepActive(bool keep) => KeepActiveBox.IsChecked = keep; // does not raise Click

    private void KeepActive_Click(object sender, RoutedEventArgs e) => KeepActiveToggled?.Invoke(this, KeepActiveBox.IsChecked == true);

    // source: "FEED" (external JSON) or "EST" (combat-log estimate). Only touches WPF when something changed.
    public void SetHpOverlay((double Shield, double Armor, double Hull)? values, string source)
    {
        bool showBars = _settings.ShowHpBars, showPercent = _settings.ShowHpPercentages;
        (int, int, int)? rounded = values is { } v ? ((int)Math.Round(v.Shield), (int)Math.Round(v.Armor), (int)Math.Round(v.Hull)) : null;
        if (_hpInitialized && rounded == _lastHp && source == _lastHpSource && showPercent == _lastShowPercent && showBars == _lastShowBars) return;
        _hpInitialized = true; _lastHp = rounded; _lastHpSource = source; _lastShowPercent = showPercent; _lastShowBars = showBars;
        if (!showBars) return;
        var (s, a, h) = rounded ?? (0, 0, 0);
        HpSource.Text = rounded.HasValue ? source : "HP?";
        ShieldBar.Value = s; ArmorBar.Value = a; HullBar.Value = h;
        ShieldPercent.Text = rounded.HasValue && showPercent ? $"{s}%" : "";
        ArmorPercent.Text = rounded.HasValue && showPercent ? $"{a}%" : "";
        HullPercent.Text = rounded.HasValue && showPercent ? $"{h}%" : "";
    }

    public void ActivateClient() => ClientActivator.Activate(Client.Handle);
}
