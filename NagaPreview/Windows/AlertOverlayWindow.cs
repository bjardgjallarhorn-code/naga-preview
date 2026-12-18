using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using NagaPreview.Services;

namespace NagaPreview.Windows;

// One module icon on a preview. Color is the icon's own colour; State decides how it is drawn.
public readonly record struct ModuleIcon(string Label, Brush Color, ModuleState State);

// Transparent, click-through window laid exactly over a preview's thumbnail. It draws every warning:
// soft edge glows, EWAR labels, the intel banner and the module icons. It has to be a separate window
// because Windows draws the thumbnail above anything inside the preview window itself.
// Everything is sized from the preview, so text never takes over a small preview.
public sealed class AlertOverlayWindow : Window
{
    private static readonly Brush WarningBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x30, 0x30)));
    private static readonly Brush IdleFill = Frozen(new SolidColorBrush(Color.FromArgb(0xC0, 0x0B, 0x11, 0x18)));
    private static readonly Brush ChipFill = Frozen(new SolidColorBrush(Color.FromArgb(0xD0, 0x0B, 0x11, 0x18)));
    private static readonly Brush ChipText = Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xF5, 0xF8)));
    private static readonly Brush IntelText = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x86)));
    private static readonly Brush IntelDetail = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xC2, 0xCD)));
    private static readonly Brush BannerFill = Frozen(new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromArgb(0xEE, 0x3A, 0x05, 0x12), 0), new(Color.FromArgb(0xC8, 0x3A, 0x05, 0x12), 0.7), new(Color.FromArgb(0x00, 0x3A, 0x05, 0x12), 1)
    }, new Point(0, 0), new Point(0, 1)));
    private static readonly Brush KillText = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xC0, 0x78)));
    private static readonly Brush KillDetail = Frozen(new SolidColorBrush(Color.FromRgb(0xF3, 0xDC, 0xC4)));
    private static readonly Brush KillBannerFill = Frozen(new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromArgb(0xEE, 0x14, 0x18, 0x1F), 0), new(Color.FromArgb(0xC8, 0x14, 0x18, 0x1F), 0.7), new(Color.FromArgb(0x00, 0x14, 0x18, 0x1F), 1)
    }, new Point(0, 0), new Point(0, 1)));
    private static readonly DoubleAnimation IconWarningPulse = IconPulse();
    private static readonly DoubleAnimation ActiveBreath = Breath();
    private const int MaxGlowLayers = 3;

    private readonly Grid _activeHost = new() { IsHitTestVisible = false };   // soft green: the client you're in
    private readonly Grid _glowHost = new() { IsHitTestVisible = false };     // warnings, drawn on top of it
    private readonly Border _banner = new() { VerticalAlignment = VerticalAlignment.Top, Background = BannerFill, Visibility = Visibility.Collapsed };
    private readonly WrapPanel _chips = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly WrapPanel _icons = new()
    {
        Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        FlowDirection = FlowDirection.RightToLeft   // extra columns grow leftwards
    };

    private readonly List<AlertLayer> _layers = new();
    private readonly List<AlertChip> _chipState = new();
    private IntelBanner? _intel;
    private readonly List<ModuleIcon> _iconState = new();
    private double _iconSetting = 22;
    private readonly List<(string Key, Color Color, int Sequence, FrameworkElement Visual, long RestartedAt)> _glows = new();
    // v0.14.1: under heavy fire a new damage line arrives on every poll. A glow's flash restarts at most once per
    // its 1.2 s flash cycle, so it reads as a steady warning and the renderer isn't restarted twice a second per preview.
    private const long MinFlashRestartMs = 1200;
    private double _w, _h, _scale = 1, _glowW, _glowH;
    private bool _glowsDirty, _chipsDirty, _bannerDirty, _iconsDirty, _activeDirty;
    private bool _active, _activePulse;
    private Color _activeColor = AlertStyle.Active;

    public AlertOverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;

        var root = new Grid { ClipToBounds = true };
        root.Children.Add(_activeHost);
        root.Children.Add(_glowHost);
        root.Children.Add(_banner);
        root.Children.Add(_chips);
        root.Children.Add(_icons);
        Content = root;
        _banner.SizeChanged += (_, _) => PlaceIcons();
        SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - _w) < 1 && Math.Abs(e.NewSize.Height - _h) < 1) return;
            _w = e.NewSize.Width; _h = e.NewSize.Height;
            _scale = Math.Clamp(Math.Min(_w / 300, _h / 170), 0.6, 2.0);
            _glowsDirty = _chipsDirty = _bannerDirty = _iconsDirty = _activeDirty = true;
            Render();
        };

        // Clicks go straight through to the preview underneath; never takes focus.
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int style = Native.GetWindowLong(hwnd, Native.GwlExStyle);
            Native.SetWindowLong(hwnd, Native.GwlExStyle, style | Native.WsExTransparent | Native.WsExToolWindow | Native.WsExNoActivate);
            HwndSource.FromHwnd(hwnd)?.AddHook(Native.IgnoreDpiChange);   // the preview places it in exact pixels
        };
    }

    private static T Frozen<T>(T freezable) where T : Freezable { freezable.Freeze(); return freezable; }
    // Slow, soft breathing for the active-client glow. 12 fps is plenty for a fade this slow.
    private static DoubleAnimation Breath()
    {
        var animation = new DoubleAnimation(1, 0.4, TimeSpan.FromMilliseconds(1700))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Timeline.SetDesiredFrameRate(animation, 12);
        animation.Freeze();
        return animation;
    }

    private static DoubleAnimation IconPulse()
    {
        var animation = new DoubleAnimation(1, 0.3, TimeSpan.FromMilliseconds(380)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(animation, 20);
        animation.Freeze();
        return animation;
    }

    // The preview calls these only when something changed.
    public void SetAlerts(IReadOnlyList<AlertLayer> layers, IReadOnlyList<AlertChip> chips, IntelBanner? intel)
    {
        if (!layers.SequenceEqual(_layers)) { _layers.Clear(); _layers.AddRange(layers); _glowsDirty = true; }
        if (!chips.SequenceEqual(_chipState)) { _chipState.Clear(); _chipState.AddRange(chips); _chipsDirty = true; }
        if (!Nullable.Equals(intel, _intel)) { _intel = intel; _bannerDirty = true; }
        Render();
    }

    // Green glow for the client you're in. pulse = slow breathing; otherwise a steady glow (no redraws).
    public void SetActive(bool on, bool pulse, Color color)
    {
        if (on == _active && pulse == _activePulse && color == _activeColor) return;
        _active = on; _activePulse = pulse; _activeColor = color;
        _activeDirty = true;
        Render();
    }

    public void SetIcons(IReadOnlyList<ModuleIcon> icons, double size)
    {
        if (size == _iconSetting && icons.SequenceEqual(_iconState)) return;
        _iconState.Clear(); _iconState.AddRange(icons); _iconSetting = size;
        _iconsDirty = true;
        Render();
    }

    private void Render()
    {
        if (_w < 8 || _h < 8) return;
        if (_activeDirty) { _activeDirty = false; RenderActive(); }
        if (_glowsDirty) { _glowsDirty = false; RenderGlows(); }
        if (_chipsDirty) { _chipsDirty = false; RenderChips(); }
        if (_bannerDirty) { _bannerDirty = false; RenderBanner(); }
        if (_iconsDirty) { _iconsDirty = false; RenderIcons(); }
    }

    // ---------- soft edge glows ----------
    // Each alert is a glow fading inwards from the edge; extra alerts sit as softer bands further in.
    // Only the layers whose alert or Sequence changed restart their flash.
    private void RenderGlows()
    {
        var wanted = _layers.Take(MaxGlowLayers).ToList();
        bool sameShape = wanted.Count == _glows.Count && _glowW == _w && _glowH == _h &&
                         wanted.Select(l => (l.Key, l.Color)).SequenceEqual(_glows.Select(g => (g.Key, g.Color)));
        if (!sameShape)
        {
            _glowHost.Children.Clear();
            _glows.Clear();
            _glowW = _w; _glowH = _h;
            double thickness = Math.Clamp(Math.Min(_w, _h) * 0.16, 8, 56);
            for (int i = 0; i < wanted.Count; i++)
            {
                var visual = Glow(wanted[i].Color, thickness * (i == 0 ? 1 : 0.75), inset: i * thickness * 0.42, inner: i > 0);
                _glowHost.Children.Add(visual);
                _glows.Add((wanted[i].Key, wanted[i].Color, int.MinValue, visual, long.MinValue));
            }
        }
        long now = Environment.TickCount64;
        for (int i = 0; i < _glows.Count; i++)
        {
            var glow = _glows[i];
            if (glow.Sequence == wanted[i].Sequence) continue;
            if (glow.RestartedAt != long.MinValue && now - glow.RestartedAt < MinFlashRestartMs) continue;   // mid-flash: picked up on a later poll
            glow.Visual.BeginAnimation(OpacityProperty, AlertPulse.Shared);   // a new clock restarts the flashes
            _glows[i] = (glow.Key, glow.Color, wanted[i].Sequence, glow.Visual, now);
        }
    }

    // Thinner and fainter than a warning, so a warning on the active client still stands out.
    private void RenderActive()
    {
        _activeHost.BeginAnimation(OpacityProperty, null);
        _activeHost.Children.Clear();
        if (!_active) return;
        double thickness = Math.Clamp(Math.Min(_w, _h) * 0.11, 6, 40);
        _activeHost.Children.Add(Glow(_activeColor, thickness, 0, inner: false, strength: 0.6));
        if (_activePulse) _activeHost.BeginAnimation(OpacityProperty, ActiveBreath);
        else _activeHost.Opacity = 0.85;
    }

    private static FrameworkElement Glow(Color color, double thickness, double inset, bool inner, double strength = 1)
    {
        var grid = new Grid { Margin = new Thickness(inset), IsHitTestVisible = false };
        // Outer layer: strongest at the edge. Inner layers: a soft band so they read as a second ring.
        var stops = inner
            ? new GradientStopCollection { new(AlertStyle.WithAlpha(color, 0), 0), new(AlertStyle.WithAlpha(color, 0.62 * strength), 0.28), new(AlertStyle.WithAlpha(color, 0), 1) }
            : new GradientStopCollection { new(AlertStyle.WithAlpha(color, 0.88 * strength), 0), new(AlertStyle.WithAlpha(color, 0.38 * strength), 0.4), new(AlertStyle.WithAlpha(color, 0), 1) };
        stops.Freeze();
        grid.Children.Add(Edge(stops, new Point(0, 0), new Point(0, 1), VerticalAlignment.Top, HorizontalAlignment.Stretch, double.NaN, thickness));
        grid.Children.Add(Edge(stops, new Point(0, 1), new Point(0, 0), VerticalAlignment.Bottom, HorizontalAlignment.Stretch, double.NaN, thickness));
        grid.Children.Add(Edge(stops, new Point(0, 0), new Point(1, 0), VerticalAlignment.Stretch, HorizontalAlignment.Left, thickness, double.NaN));
        grid.Children.Add(Edge(stops, new Point(1, 0), new Point(0, 0), VerticalAlignment.Stretch, HorizontalAlignment.Right, thickness, double.NaN));
        return grid;
    }

    private static Rectangle Edge(GradientStopCollection stops, Point start, Point end, VerticalAlignment v, HorizontalAlignment h, double width, double height)
    {
        var brush = new LinearGradientBrush(stops, start, end);
        brush.Freeze();
        return new Rectangle { Fill = brush, VerticalAlignment = v, HorizontalAlignment = h, Width = width, Height = height, IsHitTestVisible = false };
    }

    // ---------- EWAR / tank labels ----------
    private void RenderChips()
    {
        _chips.Children.Clear();
        double h = Math.Round(Math.Clamp(17 * _scale, 13, 32));
        _chips.Margin = new Thickness(h * 0.35, 0, 0, h * 0.25);
        _chips.MaxWidth = _w * 0.78;
        foreach (var chip in _chipState)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (chip.Glyph != AlertGlyph.None) row.Children.Add(AlertGlyphs.Icon(chip.Glyph, chip.Color, h * 0.66));
            row.Children.Add(new TextBlock
            {
                Text = chip.Text, FontFamily = AlertStyle.HudFont, FontSize = h * 0.6, FontWeight = FontWeights.SemiBold, Foreground = ChipText,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(chip.Glyph != AlertGlyph.None ? h * 0.22 : 0, 0, 0, h * 0.04)
            });
            _chips.Children.Add(new Border
            {
                Child = row, Height = h, Background = ChipFill, CornerRadius = new CornerRadius(h * 0.22),
                BorderBrush = AlertStyle.BrushOf(AlertStyle.WithAlpha(chip.Color, 0.85)), BorderThickness = new Thickness(Math.Max(1, h / 18)),
                Padding = new Thickness(h * 0.25, 0, h * 0.38, 0), Margin = new Thickness(0, h * 0.2, h * 0.22, 0)
            });
        }
    }

    // ---------- intel banner ----------
    private void RenderBanner()
    {
        if (_intel is not { } intel) { _banner.Visibility = Visibility.Collapsed; _banner.Child = null; PlaceIcons(); return; }
        double f = Math.Clamp(11.5 * _scale, 9, 24);
        var report = new TextBlock
        {
            FontFamily = AlertStyle.TextFont, FontSize = f, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = Math.Ceiling(f * 1.34 * 2)   // two lines at most
        };
        bool kill = intel.Killboard;
        _banner.Background = kill ? KillBannerFill : BannerFill;
        report.Inlines.Add(new InlineUIContainer(AlertGlyphs.Icon(kill ? AlertGlyph.Kill : AlertGlyph.Intel, kill ? AlertStyle.Kill : AlertStyle.Intel, f * 1.05)) { BaselineAlignment = BaselineAlignment.Center });
        report.Inlines.Add(new Run(kill ? " Killboard: " : " Intel Alert: ") { FontFamily = AlertStyle.HudFont, FontWeight = FontWeights.SemiBold, Foreground = kill ? KillText : IntelText });
        report.Inlines.Add(new Run(intel.Report));
        var detail = new TextBlock
        {
            Text = intel.Detail, FontFamily = AlertStyle.HudFont, FontSize = f * 0.82, Foreground = kill ? KillDetail : IntelDetail,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, f * 0.1, 0, 0)
        };
        var stack = new StackPanel();
        stack.Children.Add(report);
        stack.Children.Add(detail);
        _banner.Child = stack;
        _banner.Padding = new Thickness(f * 0.6, f * 0.35, f * 0.6, f * 1.1);   // the bottom of the band fades out
        _banner.MaxHeight = _h * 0.45;
        _banner.Visibility = Visibility.Visible;
    }

    // ---------- module icons (Active Alerts tab) ----------
    private void RenderIcons()
    {
        _icons.Children.Clear();
        double size = Math.Max(10, Math.Min(_iconSetting, _h * 0.2));   // never more than a fifth of the preview tall
        foreach (var icon in _iconState) _icons.Children.Add(BuildIcon(icon, size));
        PlaceIcons();
    }

    private void PlaceIcons()
    {
        double top = _banner.Visibility == Visibility.Visible ? _banner.ActualHeight * 0.75 : 0;
        _icons.Margin = new Thickness(2, top + 2, 2, 2);
    }

    // Shared with the Active Alerts tab so its preview swatches look exactly like the real icons.
    public static Border BuildIcon(ModuleIcon icon, double size)
    {
        bool warning = icon.State == ModuleState.Warning;
        var text = new TextBlock
        {
            Text = icon.Label, FontFamily = AlertStyle.HudFont, FontWeight = FontWeights.SemiBold,
            FontSize = Math.Max(6, size * (icon.Label.Length >= 4 ? 0.32 : icon.Label.Length == 3 ? 0.37 : 0.44)),
            Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            FlowDirection = FlowDirection.LeftToRight
        };
        var border = new Border
        {
            Width = size, Height = size, Margin = new Thickness(1.5), CornerRadius = new CornerRadius(size * 0.22),
            BorderThickness = new Thickness(Math.Max(1, size / 14)), Child = text,
            BorderBrush = warning ? WarningBrush : icon.Color,
            Background = icon.State switch { ModuleState.Active => icon.Color, ModuleState.Warning => WarningBrush, _ => IdleFill },
            Opacity = icon.State switch { ModuleState.Idle => 0.5, ModuleState.Unknown => 0.8, _ => 1.0 }
        };
        if (warning) border.BeginAnimation(OpacityProperty, IconWarningPulse);
        return border;
    }
}
