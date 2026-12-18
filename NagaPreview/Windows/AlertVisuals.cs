using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NagaPreview.Windows;

public enum AlertGlyph { None, Damage, Scram, Point, Web, Neut, Nos, Jam, Intel, Shield, Armor, Hull, Kill }

// A soft glow around the inside edge of the preview. Key = which alert; a new Sequence restarts its flash.
public readonly record struct AlertLayer(string Key, Color Color, int Sequence);
// A small icon + text label on the preview ("SCRAM", "NEUT", "LOW SHIELD").
public readonly record struct AlertChip(AlertGlyph Glyph, string Text, Color Color);
// The intel banner: the report text that triggered it, plus where / how far / which channel.
// Killboard = a kill from zKillboard (v0.14): same place on the preview, calmer charcoal/amber look.
public readonly record struct IntelBanner(string Report, string Detail, bool Killboard = false);

// Colours and fonts shared by every warning.
public static class AlertStyle
{
    public static readonly Color Damage = Color.FromRgb(0xFF, 0x3B, 0x30);
    public static readonly Color Tackle = Color.FromRgb(0xFF, 0xD6, 0x0A);
    public static readonly Color Web = Color.FromRgb(0xBF, 0x5A, 0xF2);
    public static readonly Color Cap = Color.FromRgb(0xFF, 0x9F, 0x0A);
    public static readonly Color Ecm = Color.FromRgb(0x32, 0xD7, 0xFF);
    public static readonly Color Intel = Color.FromRgb(0xFF, 0x2D, 0x55);
    public static readonly Color Shield = Color.FromRgb(0x40, 0xA9, 0xFF);
    public static readonly Color Armor = Color.FromRgb(0xE8, 0xA3, 0x3D);
    public static readonly Color Hull = Color.FromRgb(0xF2, 0xF2, 0xF2);
    public static readonly Color Active = Color.FromRgb(0x43, 0xE0, 0x8A);   // the client you're in
    public static readonly Color Kill = Color.FromRgb(0xFF, 0xA9, 0x4D);     // Killboard banner (v0.14)

    // Bahnschrift (a DIN-style face that ships with Windows 10/11) reads like a ship HUD; Segoe UI is the fallback.
    public static readonly FontFamily HudFont = new("Bahnschrift, Segoe UI");
    public static readonly FontFamily TextFont = new("Segoe UI");

    private static readonly Dictionary<Color, SolidColorBrush> BrushCache = new();
    public static SolidColorBrush BrushOf(Color color)
    {
        if (BrushCache.TryGetValue(color, out var brush)) return brush;
        brush = new SolidColorBrush(color);
        brush.Freeze();
        return BrushCache[color] = brush;
    }
    public static Color WithAlpha(Color c, double alpha) => Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), c.R, c.G, c.B);
}

// Simple line icons drawn for Naga Preview on a 24x24 grid (not EVE's own artwork).
public static class AlertGlyphs
{
    private static readonly Dictionary<AlertGlyph, Geometry> Cache = new();

    public static Geometry? Get(AlertGlyph glyph)
    {
        if (glyph == AlertGlyph.None) return null;
        if (Cache.TryGetValue(glyph, out var geometry)) return geometry;
        try { geometry = Geometry.Parse(Source(glyph)); }
        catch (Exception) { geometry = new EllipseGeometry(new Point(12, 12), 8, 8); }   // never let an icon break a warning
        if (!geometry.IsFrozen && geometry.CanFreeze) geometry.Freeze();
        return Cache[glyph] = geometry;
    }

    private static string Source(AlertGlyph glyph) => glyph switch
    {
            // Reticle: incoming fire.
            AlertGlyph.Damage => "M12,4 A8,8 0 1 1 11.99,4 Z M12,1 V7 M12,17 V23 M1,12 H7 M17,12 H23",
            // Warp arrow stopped by one wall (disruptor) or two walls (scrambler).
            AlertGlyph.Point => "M2,12 H15 M10,7 L15,12 L10,17 M20,4 V20",
            AlertGlyph.Scram => "M1,12 H12 M7,7 L12,12 L7,17 M16.5,4 V20 M21,4 V20",
            // Web: spokes and two rings.
            AlertGlyph.Web => "M12,2 V22 M2,12 H22 M4.9,4.9 L19.1,19.1 M19.1,4.9 L4.9,19.1 " +
                              "M12,5.5 L16.6,7.4 L18.5,12 L16.6,16.6 L12,18.5 L7.4,16.6 L5.5,12 L7.4,7.4 Z " +
                              "M12,9.2 L14,10 L14.8,12 L14,14 L12,14.8 L10,14 L9.2,12 L10,10 Z",
            // Lightning bolt: neutralizer.
            AlertGlyph.Neut => "M13.5,2 L5,13.5 H11.5 L10.5,22 L19,10.5 H12.5 Z",
            // Drop with a minus: capacitor being drained (nosferatu).
            AlertGlyph.Nos => "M12,2.5 C9,7.5 5,10.8 5,15 A7,7 0 0 0 19,15 C19,10.8 15,7.5 12,2.5 Z M8.8,15 H15.2",
            // Signal waves crossed out: jammed.
            AlertGlyph.Jam => "M3.5,15 A10,10 0 0 1 20.5,15 M7,15 A6,6 0 0 1 17,15 M11,15 A1.2,1.2 0 0 1 13,15 M4,4 L20,20",
            // Warning triangle: intel.
            AlertGlyph.Intel => "M12,3 L22,20.5 H2 Z M12,9.5 V14.5 M12,17.2 V17.6",
            AlertGlyph.Shield => "M12,2 L20,5 V11 C20,16 16.5,19.5 12,22 C7.5,19.5 4,16 4,11 V5 Z",
            AlertGlyph.Armor => "M12,2 L21,7 V17 L12,22 L3,17 V7 Z M12,7.5 L16.5,10 V14.5 L12,17 L7.5,14.5 V10 Z",
            // Burst: a ship destroyed nearby (Killboard).
            AlertGlyph.Kill => "M12,2 L13.8,8.6 L20.5,6.5 L15.9,11.6 L21,16.4 L14.2,15.6 L12,22 L9.8,15.6 L3,16.4 L8.1,11.6 L3.5,6.5 L10.2,8.6 Z",
            _ => "M4,6 H20 V18 H4 Z M4,10.5 H20 M9.5,6 V18"   // hull: a crate
    };

    public static System.Windows.Shapes.Path Icon(AlertGlyph glyph, Color color, double size) => new()
    {
        Data = Get(glyph), Stroke = AlertStyle.BrushOf(color), StrokeThickness = Math.Max(1.1, size / 11),
        StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        Stretch = Stretch.Uniform, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center
    };
}

// Opacity animation for a warning: three quick bright flashes, then a slow "breathing" glow for as long
// as the warning lasts. A new log line starts it again from the flashes. 24 fps keeps it smooth but cheap.
public sealed class AlertPulse : DoubleAnimationBase
{
    public static readonly AlertPulse Shared = Create();

    private static AlertPulse Create()
    {
        var pulse = new AlertPulse { Duration = Duration.Forever };
        Timeline.SetDesiredFrameRate(pulse, 24);
        pulse.Freeze();
        return pulse;
    }

    protected override Freezable CreateInstanceCore() => new AlertPulse();
    protected override Duration GetNaturalDurationCore(Clock clock) => Duration.Forever;

    protected override double GetCurrentValueCore(double defaultOriginValue, double defaultDestinationValue, AnimationClock animationClock)
    {
        double t = animationClock.CurrentTime?.TotalSeconds ?? 0;
        if (t < 1.2) return 0.3 + 0.7 * (0.5 + 0.5 * Math.Cos(t / 0.4 * 2 * Math.PI));        // 3 flashes
        return 0.55 + 0.45 * (0.5 + 0.5 * Math.Cos((t - 1.2) / 1.8 * 2 * Math.PI));          // breathing
    }
}
