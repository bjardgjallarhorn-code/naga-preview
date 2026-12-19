using System.Security;
using NagaPreview.Linux.Native;

namespace NagaPreview.Linux.Drawing;

// Small Cairo / Pango helpers shared by the previews, the overlay drawing and the module-view picker.
public static class Draw
{
    private static readonly Dictionary<(string, double, int), nint> Fonts = new();

    public static void RoundRect(nint cr, double x, double y, double w, double h, double r)
    {
        r = Math.Max(0, Math.Min(r, Math.Min(w, h) / 2));
        Cairo.cairo_new_sub_path(cr);
        Cairo.cairo_arc(cr, x + w - r, y + r, r, -Math.PI / 2, 0);
        Cairo.cairo_arc(cr, x + w - r, y + h - r, r, 0, Math.PI / 2);
        Cairo.cairo_arc(cr, x + r, y + h - r, r, Math.PI / 2, Math.PI);
        Cairo.cairo_arc(cr, x + r, y + r, r, Math.PI, 1.5 * Math.PI);
        Cairo.cairo_close_path(cr);
    }

    public static void Fill(nint cr, double x, double y, double w, double h, Rgb color, double alpha = 1)
    {
        Cairo.cairo_rectangle(cr, x, y, w, h);
        color.Set(cr, alpha);
        Cairo.cairo_fill(cr);
    }

    // A rectangle outline whose edges sit on whole pixels.
    public static void Frame(nint cr, double x, double y, double w, double h, Rgb color, double alpha = 1, double width = 1)
    {
        Cairo.cairo_rectangle(cr, x + width / 2, y + width / 2, w - width, h - width);
        color.Set(cr, alpha);
        Cairo.cairo_set_line_width(cr, width);
        Cairo.cairo_stroke(cr);
    }

    private static nint Font(string family, double px, int weight)
    {
        px = Math.Round(px * 4) / 4;
        var key = (family, px, weight);
        if (Fonts.TryGetValue(key, out var font)) return font;
        font = Pango.pango_font_description_from_string(family);
        Pango.pango_font_description_set_absolute_size(font, Math.Max(1, px) * Pango.Scale);
        Pango.pango_font_description_set_weight(font, weight);
        return Fonts[key] = font;
    }

    public static string Escape(string text) => SecurityElement.Escape(text) ?? "";

    // Lays out text (plain, or Pango markup when markup = true). maxWidth < 0 = no limit; maxLines > 1 wraps.
    public static nint Layout(nint cr, string text, string family, double px, int weight, double maxWidth = -1, int maxLines = 1,
        bool markup = false, bool center = false, double indent = 0)
    {
        var layout = Pango.pango_cairo_create_layout(cr);
        Pango.pango_layout_set_font_description(layout, Font(family, px, weight));
        if (maxWidth > 0)
        {
            Pango.pango_layout_set_width(layout, (int)(maxWidth * Pango.Scale));
            Pango.pango_layout_set_ellipsize(layout, Pango.EllipsizeEnd);
            if (maxLines > 1) { Pango.pango_layout_set_wrap(layout, Pango.WrapWordChar); Pango.pango_layout_set_height(layout, -maxLines); }
        }
        if (center) Pango.pango_layout_set_alignment(layout, Pango.AlignCenter);
        if (indent > 0) Pango.pango_layout_set_indent(layout, (int)(indent * Pango.Scale));
        if (markup) Pango.pango_layout_set_markup(layout, text, -1);
        else Pango.pango_layout_set_text(layout, text, -1);
        return layout;
    }

    public static (int Width, int Height) Size(nint layout)
    {
        Pango.pango_layout_get_pixel_size(layout, out int w, out int h);
        return (w, h);
    }

    public static void Show(nint cr, nint layout, double x, double y, Rgb color, double alpha = 1)
    {
        Cairo.cairo_move_to(cr, x, y);
        color.Set(cr, alpha);
        Pango.pango_cairo_show_layout(cr, layout);
    }

    public static void Free(nint layout) => Pango.g_object_unref(layout);

    // One line of text; returns its size.
    public static (int Width, int Height) Text(nint cr, string text, string family, double px, int weight, Rgb color,
        double x, double y, double maxWidth = -1, double alpha = 1)
    {
        var layout = Layout(cr, text, family, px, weight, maxWidth);
        var size = Size(layout);
        Show(cr, layout, x, y, color, alpha);
        Free(layout);
        return size;
    }

    public static (int Width, int Height) Measure(nint cr, string text, string family, double px, int weight)
    {
        var layout = Layout(cr, text, family, px, weight);
        var size = Size(layout);
        Free(layout);
        return size;
    }
}
