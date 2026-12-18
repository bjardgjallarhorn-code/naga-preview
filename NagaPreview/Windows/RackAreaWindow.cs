using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Windows;

// Shows one EVE client large and lets the user drag a box around the part to zoom in on (the module rack).
// The client is a live DWM thumbnail, which Windows draws above this window's own content, so the box is
// drawn in a small transparent window laid over the thumbnail.
public sealed class RackAreaWindow : Window
{
    private readonly nint _client;
    private readonly RackView _view;
    private readonly Border _host;
    private readonly TextBlock _info;
    private readonly SelectionWindow _selector;
    private nint _thumbnail;
    private Native.Size _clientSize;
    private Rect _area;          // where the client is drawn, in DIPs inside this window
    private bool _saved;

    public event Action<RackView>? Changed;   // live, while dragging
    public event Action<RackView>? Saved;
    public bool WasSaved => _saved;

    public RackAreaWindow(EveClient client, RackView start)
    {
        _client = client.Handle;
        _view = start.Clone();
        _view.Enabled = true;
        _view.Normalize();
        Title = $"Module view area: {client.DisplayName}";
        Width = 1040; Height = 720; MinWidth = 560; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x15, 0x28));

        _host = new Border { Margin = new Thickness(12, 12, 12, 6), Background = new SolidColorBrush(Color.FromRgb(0x06, 0x0B, 0x10)) };
        _host.Child = new TextBlock
        {
            Text = "If the client is minimized, restore it to see it here.", Foreground = Brushes.Gray,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        _info = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(0xA7, 0xB6, 0xC6)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 0, 12, 6),
            Text = "Drag a box around your modules (the module rack next to the capacitor). The preview's module view updates as you drag. " +
                   "Pick the same area on each character, or set it once and use \"Use this area for all characters\" on the Active Alerts tab."
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 0, 12, 12) };
        buttons.Children.Add(MakeButton("Default area", () => { var d = new RackView(); SetArea(d.X, d.Y, d.Width, d.Height); }));
        buttons.Children.Add(MakeButton("Cancel", Close));
        buttons.Children.Add(MakeButton("Save", () => { _saved = true; RememberAspect(); Saved?.Invoke(_view.Clone()); Close(); }));

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(_info, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(_info);
        root.Children.Add(_host);
        Content = root;

        _selector = new SelectionWindow();
        _selector.Dragged += (x, y, w, h) => SetArea(x, y, w, h);

        Loaded += (_, _) =>
        {
            _selector.Owner = this;   // stays above this window, moves with it in z-order
            var hwnd = new WindowInteropHelper(this).Handle;
            if (Native.DwmRegisterThumbnail(hwnd, _client, out _thumbnail) != 0) _thumbnail = 0;
            LayoutThumbnail();
        };
        _host.SizeChanged += (_, _) => LayoutThumbnail();
        LocationChanged += (_, _) => PlaceSelector();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) _selector.Hide(); else LayoutThumbnail(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) =>
        {
            if (_thumbnail != 0) { Native.DwmUnregisterThumbnail(_thumbnail); _thumbnail = 0; }
            _selector.Close();
        };
    }

    private static Button MakeButton(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(6, 0, 0, 0) };
        button.Click += (_, _) => click();
        return button;
    }

    private void SetArea(double x, double y, double w, double h)
    {
        _view.X = x; _view.Y = y; _view.Width = w; _view.Height = h;
        _view.Normalize();
        RememberAspect();
        _selector.ShowArea(_view);
        Changed?.Invoke(_view.Clone());
    }

    // The area's shape in client pixels, for "resize the preview to this area" while the client is minimized.
    private void RememberAspect()
    {
        if (_view.AspectOn(_clientSize.Width, _clientSize.Height) is { } aspect) _view.AreaAspect = aspect;
        _view.Normalize();
    }

    private void LayoutThumbnail()
    {
        if (_thumbnail == 0 || !IsLoaded) return;
        if (!Native.IsIconic(_client) && DwmHelper.ClientSourceSize(_thumbnail, _client) is { } size) _clientSize = size;
        double sw = _clientSize.Width > 0 ? _clientSize.Width : 16, sh = _clientSize.Height > 0 ? _clientSize.Height : 9;
        var origin = _host.TranslatePoint(new Point(0, 0), this);
        double hw = _host.ActualWidth, hh = _host.ActualHeight;
        if (hw < 20 || hh < 20) return;
        double scale = Math.Min(hw / sw, hh / sh);
        double w = sw * scale, h = sh * scale;
        _area = new Rect(origin.X + (hw - w) / 2, origin.Y + (hh - h) / 2, w, h);
        var dpi = VisualTreeHelper.GetDpi(this);
        var props = new Native.DwmThumbnailProperties
        {
            Flags = Native.DwmRect | Native.DwmOpacity | Native.DwmVisible | Native.DwmSourceClientAreaOnly,
            Destination = new Native.Rect(
                (int)Math.Round(_area.X * dpi.DpiScaleX), (int)Math.Round(_area.Y * dpi.DpiScaleY),
                (int)Math.Round((_area.X + _area.Width) * dpi.DpiScaleX), (int)Math.Round((_area.Y + _area.Height) * dpi.DpiScaleY)),
            Opacity = 255, Visible = true, SourceClientAreaOnly = true
        };
        Native.DwmUpdateThumbnailProperties(_thumbnail, ref props);
        PlaceSelector();
    }

    // Lays the selection window exactly over the drawn client.
    private void PlaceSelector()
    {
        if (!IsLoaded || _area.Width <= 0 || WindowState == WindowState.Minimized) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        var origin = new Native.Point(0, 0);
        if (hwnd == 0 || !Native.ClientToScreen(hwnd, ref origin)) return;
        // Placed in screen pixels on the same rectangle the client is drawn into (works across display scaling).
        var dpi = VisualTreeHelper.GetDpi(this);
        int left = (int)Math.Round(_area.X * dpi.DpiScaleX), top = (int)Math.Round(_area.Y * dpi.DpiScaleY);
        int right = (int)Math.Round((_area.X + _area.Width) * dpi.DpiScaleX), bottom = (int)Math.Round((_area.Y + _area.Height) * dpi.DpiScaleY);
        var selector = new WindowInteropHelper(_selector).EnsureHandle();
        Native.PlaceWindow(selector, origin.X + left, origin.Y + top, right - left, bottom - top);
        if (!_selector.IsVisible) { _selector.Show(); Native.PlaceWindow(selector, origin.X + left, origin.Y + top, right - left, bottom - top); }
        _selector.ShowArea(_view);
    }

    // Transparent window that takes the mouse drags and draws the box.
    private sealed class SelectionWindow : Window
    {
        private readonly Canvas _canvas = new();
        private readonly Rectangle _box = new()
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0xD8, 0x00)), StrokeThickness = 2,
            Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xD8, 0x00)), IsHitTestVisible = false
        };
        private Point? _start;
        private RackView? _shown;
        public event Action<double, double, double, double>? Dragged;   // fractions: x, y, width, height

        public SelectionWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // alpha 1: invisible but still takes the mouse
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            Cursor = Cursors.Cross;
            _canvas.Background = Brushes.Transparent;
            _canvas.Children.Add(_box);
            Content = _canvas;
            SizeChanged += (_, _) => { if (_shown != null) ShowArea(_shown); };   // it is sized in pixels from outside
            SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(Native.IgnoreDpiChange);
            MouseLeftButtonDown += (_, e) => { _start = e.GetPosition(_canvas); CaptureMouse(); };
            MouseMove += (_, e) => { if (_start is { } s && e.LeftButton == MouseButtonState.Pressed) Report(s, e.GetPosition(_canvas)); };
            MouseLeftButtonUp += (_, e) =>
            {
                if (_start is not { } s) return;
                _start = null;
                ReleaseMouseCapture();
                Report(s, e.GetPosition(_canvas));
            };
        }

        private void Report(Point a, Point b)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 1 || h < 1) return;
            double x0 = Math.Clamp(Math.Min(a.X, b.X), 0, w), x1 = Math.Clamp(Math.Max(a.X, b.X), 0, w);
            double y0 = Math.Clamp(Math.Min(a.Y, b.Y), 0, h), y1 = Math.Clamp(Math.Max(a.Y, b.Y), 0, h);
            if (x1 - x0 < 6 || y1 - y0 < 6) return;   // a click, not a drag
            Dragged?.Invoke(x0 / w, y0 / h, (x1 - x0) / w, (y1 - y0) / h);
        }

        public void ShowArea(RackView view)
        {
            _shown = view;
            double w = ActualWidth > 0 ? ActualWidth : Width, h = ActualHeight > 0 ? ActualHeight : Height;
            if (!(w > 0) || !(h > 0)) return;
            Canvas.SetLeft(_box, view.X * w);
            Canvas.SetTop(_box, view.Y * h);
            _box.Width = Math.Max(2, view.Width * w);
            _box.Height = Math.Max(2, view.Height * h);
        }
    }
}
