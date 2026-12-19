using System.Globalization;
using NagaPreview.Linux.Native;
using NagaPreview.Services;

namespace NagaPreview.Linux.Drawing;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public double Rd => R / 255.0;
    public double Gd => G / 255.0;
    public double Bd => B / 255.0;

    public static Rgb? TryParse(string? hex)
    {
        var t = (hex ?? "").Trim().TrimStart('#');
        if (t.Length == 8) t = t[2..];   // #AARRGGBB from WPF-style values
        return t.Length == 6 && uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)
            ? new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v) : null;
    }

    public static Rgb Parse(string hex, Rgb fallback) => TryParse(hex) ?? fallback;
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    public void Set(nint cr, double alpha = 1) => Cairo.cairo_set_source_rgba(cr, Rd, Gd, Bd, alpha);
}

public enum AlertGlyph { None, Damage, Scram, Point, Web, Neut, Nos, Jam, Intel, Shield, Armor, Hull, Kill }

// Same shapes as the Windows version (Windows/AlertVisuals.cs).
public readonly record struct AlertLayer(string Key, Rgb Color, int Sequence);
public readonly record struct AlertChip(AlertGlyph Glyph, string Text, Rgb Color);
public readonly record struct IntelBanner(string Report, string Detail, bool Killboard = false);
public readonly record struct ModuleIcon(string Label, Rgb Color, ModuleState State);

public static class AlertStyle
{
    public static readonly Rgb Damage = new(0xFF, 0x3B, 0x30);
    public static readonly Rgb Tackle = new(0xFF, 0xD6, 0x0A);
    public static readonly Rgb Web = new(0xBF, 0x5A, 0xF2);
    public static readonly Rgb Cap = new(0xFF, 0x9F, 0x0A);
    public static readonly Rgb Ecm = new(0x32, 0xD7, 0xFF);
    public static readonly Rgb Intel = new(0xFF, 0x2D, 0x55);
    public static readonly Rgb Shield = new(0x40, 0xA9, 0xFF);
    public static readonly Rgb Armor = new(0xE8, 0xA3, 0x3D);
    public static readonly Rgb Hull = new(0xF2, 0xF2, 0xF2);
    public static readonly Rgb Active = new(0x43, 0xE0, 0x8A);
    public static readonly Rgb Kill = new(0xFF, 0xA9, 0x4D);

    // Bahnschrift reads like a ship HUD on Windows; on Linux the nearest common condensed faces stand in.
    public const string HudFont = "Bahnschrift,Barlow Semi Condensed,Roboto Condensed,Ubuntu Condensed,Noto Sans,DejaVu Sans Condensed,Sans";
    public const string TextFont = "Segoe UI,Noto Sans,Cantarell,Ubuntu,DejaVu Sans,Sans";

    // Three quick bright flashes, then a slow breathing glow (same curve as Windows' AlertPulse).
    public static double Pulse(double seconds) => seconds < 1.2
        ? 0.3 + 0.7 * (0.5 + 0.5 * Math.Cos(seconds / 0.4 * 2 * Math.PI))
        : 0.55 + 0.45 * (0.5 + 0.5 * Math.Cos((seconds - 1.2) / 1.8 * 2 * Math.PI));

    // Active-client glow: 1 -> 0.4 -> 1 over 3.4 s, eased.
    public static double Breath(double seconds) => 0.4 + 0.6 * (0.5 + 0.5 * Math.Cos(seconds / 1.7 * Math.PI));

    // Module icon warning: 1 -> 0.3 -> 1 every 0.76 s.
    public static double IconFlash(double seconds)
    {
        double phase = seconds / 0.38 % 2;
        return phase < 1 ? 1 - 0.7 * phase : 0.3 + 0.7 * (phase - 1);
    }
}

// Line icons on a 24x24 grid, drawn for Naga Preview (same path data as Windows). Paths are flattened once.
public static class Glyphs
{
    private sealed record Flat(List<(List<(double X, double Y)> Points, bool Closed)> Parts, double MinX, double MinY, double MaxX, double MaxY);
    private static readonly Dictionary<AlertGlyph, Flat> Cache = new();

    private static string Source(AlertGlyph glyph) => glyph switch
    {
        AlertGlyph.Damage => "M12,4 A8,8 0 1 1 11.99,4 Z M12,1 V7 M12,17 V23 M1,12 H7 M17,12 H23",
        AlertGlyph.Point => "M2,12 H15 M10,7 L15,12 L10,17 M20,4 V20",
        AlertGlyph.Scram => "M1,12 H12 M7,7 L12,12 L7,17 M16.5,4 V20 M21,4 V20",
        AlertGlyph.Web => "M12,2 V22 M2,12 H22 M4.9,4.9 L19.1,19.1 M19.1,4.9 L4.9,19.1 " +
                          "M12,5.5 L16.6,7.4 L18.5,12 L16.6,16.6 L12,18.5 L7.4,16.6 L5.5,12 L7.4,7.4 Z " +
                          "M12,9.2 L14,10 L14.8,12 L14,14 L12,14.8 L10,14 L9.2,12 L10,10 Z",
        AlertGlyph.Neut => "M13.5,2 L5,13.5 H11.5 L10.5,22 L19,10.5 H12.5 Z",
        AlertGlyph.Nos => "M12,2.5 C9,7.5 5,10.8 5,15 A7,7 0 0 0 19,15 C19,10.8 15,7.5 12,2.5 Z M8.8,15 H15.2",
        AlertGlyph.Jam => "M3.5,15 A10,10 0 0 1 20.5,15 M7,15 A6,6 0 0 1 17,15 M11,15 A1.2,1.2 0 0 1 13,15 M4,4 L20,20",
        AlertGlyph.Intel => "M12,3 L22,20.5 H2 Z M12,9.5 V14.5 M12,17.2 V17.6",
        AlertGlyph.Shield => "M12,2 L20,5 V11 C20,16 16.5,19.5 12,22 C7.5,19.5 4,16 4,11 V5 Z",
        AlertGlyph.Armor => "M12,2 L21,7 V17 L12,22 L3,17 V7 Z M12,7.5 L16.5,10 V14.5 L12,17 L7.5,14.5 V10 Z",
        AlertGlyph.Kill => "M12,2 L13.8,8.6 L20.5,6.5 L15.9,11.6 L21,16.4 L14.2,15.6 L12,22 L9.8,15.6 L3,16.4 L8.1,11.6 L3.5,6.5 L10.2,8.6 Z",
        _ => "M4,6 H20 V18 H4 Z M4,10.5 H20 M9.5,6 V18"
    };

    // Strokes the glyph centred in a size x size box at (x, y), like a WPF Path with Stretch=Uniform.
    public static void Draw(nint cr, AlertGlyph glyph, Rgb color, double x, double y, double size, double alpha = 1)
    {
        if (glyph == AlertGlyph.None || size <= 1) return;
        var flat = Get(glyph);
        double stroke = Math.Max(1.1, size / 11);
        double bw = Math.Max(0.01, flat.MaxX - flat.MinX), bh = Math.Max(0.01, flat.MaxY - flat.MinY);
        double scale = Math.Max(0.01, size - stroke) / Math.Max(bw, bh);
        double ox = x + (size - bw * scale) / 2 - flat.MinX * scale, oy = y + (size - bh * scale) / 2 - flat.MinY * scale;
        Cairo.cairo_save(cr);
        Cairo.cairo_new_path(cr);
        foreach (var (points, closed) in flat.Parts)
        {
            if (points.Count == 0) continue;
            Cairo.cairo_move_to(cr, ox + points[0].X * scale, oy + points[0].Y * scale);
            for (int i = 1; i < points.Count; i++) Cairo.cairo_line_to(cr, ox + points[i].X * scale, oy + points[i].Y * scale);
            if (closed) Cairo.cairo_close_path(cr);
        }
        color.Set(cr, alpha);
        Cairo.cairo_set_line_width(cr, stroke);
        Cairo.cairo_set_line_cap(cr, Cairo.LineCapRound);
        Cairo.cairo_set_line_join(cr, Cairo.LineJoinRound);
        Cairo.cairo_stroke(cr);
        Cairo.cairo_restore(cr);
    }

    private static Flat Get(AlertGlyph glyph)
    {
        if (Cache.TryGetValue(glyph, out var flat)) return flat;
        try { flat = Parse(Source(glyph)); }
        catch (Exception) { flat = Parse("M12,4 A8,8 0 1 1 11.99,4 Z"); }   // never let an icon break a warning
        return Cache[glyph] = flat;
    }

    private static Flat Parse(string data)
    {
        var parts = new List<(List<(double, double)>, bool)>();
        List<(double X, double Y)>? current = null;
        double cx = 0, cy = 0, sx = 0, sy = 0;
        var tokens = Tokenize(data);
        int i = 0;
        char cmd = 'M';
        double Next() => double.Parse(tokens[i++], CultureInfo.InvariantCulture);
        while (i < tokens.Count)
        {
            if (char.IsLetter(tokens[i][0])) cmd = tokens[i++][0];
            switch (cmd)
            {
                case 'M':
                    cx = Next(); cy = Next(); sx = cx; sy = cy;
                    current = new List<(double, double)> { (cx, cy) };
                    parts.Add((current, false));
                    cmd = 'L';
                    break;
                case 'L': cx = Next(); cy = Next(); current!.Add((cx, cy)); break;
                case 'H': cx = Next(); current!.Add((cx, cy)); break;
                case 'V': cy = Next(); current!.Add((cx, cy)); break;
                case 'C':
                {
                    double x1 = Next(), y1 = Next(), x2 = Next(), y2 = Next(), x3 = Next(), y3 = Next();
                    for (int s = 1; s <= 16; s++)
                    {
                        double t = s / 16.0, u = 1 - t;
                        current!.Add((u * u * u * cx + 3 * u * u * t * x1 + 3 * u * t * t * x2 + t * t * t * x3,
                                      u * u * u * cy + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t * t * t * y3));
                    }
                    cx = x3; cy = y3;
                    break;
                }
                case 'A':
                {
                    double rx = Next(), ry = Next(), phi = Next(), large = Next(), sweep = Next(), x = Next(), y = Next();
                    Arc(current!, cx, cy, rx, ry, phi, large != 0, sweep != 0, x, y);
                    cx = x; cy = y;
                    break;
                }
                case 'Z':
                    if (current != null) { parts[^1] = (current, true); cx = sx; cy = sy; }
                    break;
                default: throw new FormatException("path command " + cmd);
            }
        }
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var (pts, _) in parts)
            foreach (var (x, y) in pts) { minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); }
        return new Flat(parts, minX, minY, maxX, maxY);
    }

    private static List<string> Tokenize(string data)
    {
        var list = new List<string>();
        int i = 0;
        while (i < data.Length)
        {
            char c = data[i];
            if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
            if (char.IsLetter(c)) { list.Add(c.ToString()); i++; continue; }
            int start = i++;
            while (i < data.Length && (char.IsDigit(data[i]) || data[i] == '.')) i++;
            list.Add(data[start..i]);
        }
        return list;
    }

    // SVG elliptical arc (endpoint form) flattened into points.
    private static void Arc(List<(double X, double Y)> into, double x1, double y1, double rx, double ry, double phiDeg, bool large, bool sweep, double x2, double y2)
    {
        if (rx == 0 || ry == 0) { into.Add((x2, y2)); return; }
        double phi = phiDeg * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
        double dx = (x1 - x2) / 2, dy = (y1 - y2) / 2;
        double xp = cos * dx + sin * dy, yp = -sin * dx + cos * dy;
        rx = Math.Abs(rx); ry = Math.Abs(ry);
        double lambda = xp * xp / (rx * rx) + yp * yp / (ry * ry);
        if (lambda > 1) { rx *= Math.Sqrt(lambda); ry *= Math.Sqrt(lambda); }
        double num = rx * rx * ry * ry - rx * rx * yp * yp - ry * ry * xp * xp;
        double den = rx * rx * yp * yp + ry * ry * xp * xp;
        double coef = den == 0 ? 0 : Math.Sqrt(Math.Max(0, num / den));
        if (large == sweep) coef = -coef;
        double cxp = coef * rx * yp / ry, cyp = -coef * ry * xp / rx;
        double cx = cos * cxp - sin * cyp + (x1 + x2) / 2, cy = sin * cxp + cos * cyp + (y1 + y2) / 2;
        double theta1 = Math.Atan2((yp - cyp) / ry, (xp - cxp) / rx);
        double theta2 = Math.Atan2((-yp - cyp) / ry, (-xp - cxp) / rx);
        double delta = theta2 - theta1;
        if (sweep && delta < 0) delta += 2 * Math.PI;
        if (!sweep && delta > 0) delta -= 2 * Math.PI;
        int steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 24)));
        for (int s = 1; s <= steps; s++)
        {
            double t = theta1 + delta * s / steps;
            into.Add((cx + rx * cos * Math.Cos(t) - ry * sin * Math.Sin(t), cy + rx * sin * Math.Cos(t) + ry * cos * Math.Sin(t)));
        }
    }
}
