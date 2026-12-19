using System.Runtime.InteropServices;

namespace NagaPreview.Linux.Native;

// Cairo (drawing) and Pango (text): only what Naga Preview uses.
internal static unsafe class Cairo
{
    private const string Lib = "libcairo.so.2";

    public const int OperatorClear = 0, OperatorSource = 1, OperatorOver = 2;
    public const int FilterFast = 0, FilterGood = 1, FilterBest = 2, FilterBilinear = 4;
    public const int ExtendNone = 0, ExtendPad = 3;
    public const int ContentColor = 0x1000, ContentColorAlpha = 0x3000;
    public const int LineCapRound = 1, LineJoinRound = 1;
    public const int FormatArgb32 = 0;

    [DllImport(Lib)] public static extern nint cairo_xlib_surface_create(nint display, nuint drawable, nint visual, int width, int height);
    [DllImport(Lib)] public static extern void cairo_xlib_surface_set_size(nint surface, int width, int height);
    [DllImport(Lib)] public static extern nint cairo_image_surface_create_from_png([MarshalAs(UnmanagedType.LPUTF8Str)] string file);
    [DllImport(Lib)] public static extern nint cairo_image_surface_create(int format, int width, int height);
    [DllImport(Lib)] public static extern byte* cairo_image_surface_get_data(nint surface);
    [DllImport(Lib)] public static extern int cairo_image_surface_get_width(nint surface);
    [DllImport(Lib)] public static extern int cairo_image_surface_get_height(nint surface);
    [DllImport(Lib)] public static extern int cairo_image_surface_get_stride(nint surface);
    [DllImport(Lib)] public static extern int cairo_surface_status(nint surface);
    [DllImport(Lib)] public static extern void cairo_surface_flush(nint surface);
    [DllImport(Lib)] public static extern void cairo_surface_mark_dirty(nint surface);
    [DllImport(Lib)] public static extern void cairo_surface_destroy(nint surface);
    [DllImport(Lib)] public static extern nint cairo_surface_create_similar(nint other, int content, int width, int height);
    [DllImport(Lib)] public static extern nint cairo_get_target(nint cr);

    [DllImport(Lib)] public static extern nint cairo_create(nint surface);
    [DllImport(Lib)] public static extern void cairo_destroy(nint cr);
    [DllImport(Lib)] public static extern void cairo_save(nint cr);
    [DllImport(Lib)] public static extern void cairo_restore(nint cr);
    [DllImport(Lib)] public static extern void cairo_push_group_with_content(nint cr, int content);
    [DllImport(Lib)] public static extern void cairo_pop_group_to_source(nint cr);
    [DllImport(Lib)] public static extern void cairo_set_operator(nint cr, int op);
    [DllImport(Lib)] public static extern void cairo_set_source_rgba(nint cr, double r, double g, double b, double a);
    [DllImport(Lib)] public static extern void cairo_set_source_rgb(nint cr, double r, double g, double b);
    [DllImport(Lib)] public static extern void cairo_set_source(nint cr, nint pattern);
    [DllImport(Lib)] public static extern void cairo_set_source_surface(nint cr, nint surface, double x, double y);
    [DllImport(Lib)] public static extern nint cairo_get_source(nint cr);
    [DllImport(Lib)] public static extern void cairo_paint(nint cr);
    [DllImport(Lib)] public static extern void cairo_paint_with_alpha(nint cr, double alpha);
    [DllImport(Lib)] public static extern void cairo_fill(nint cr);
    [DllImport(Lib)] public static extern void cairo_fill_preserve(nint cr);
    [DllImport(Lib)] public static extern void cairo_stroke(nint cr);
    [DllImport(Lib)] public static extern void cairo_clip(nint cr);
    [DllImport(Lib)] public static extern void cairo_reset_clip(nint cr);
    [DllImport(Lib)] public static extern void cairo_new_path(nint cr);
    [DllImport(Lib)] public static extern void cairo_new_sub_path(nint cr);
    [DllImport(Lib)] public static extern void cairo_close_path(nint cr);
    [DllImport(Lib)] public static extern void cairo_move_to(nint cr, double x, double y);
    [DllImport(Lib)] public static extern void cairo_line_to(nint cr, double x, double y);
    [DllImport(Lib)] public static extern void cairo_curve_to(nint cr, double x1, double y1, double x2, double y2, double x3, double y3);
    [DllImport(Lib)] public static extern void cairo_arc(nint cr, double xc, double yc, double radius, double angle1, double angle2);
    [DllImport(Lib)] public static extern void cairo_arc_negative(nint cr, double xc, double yc, double radius, double angle1, double angle2);
    [DllImport(Lib)] public static extern void cairo_rectangle(nint cr, double x, double y, double w, double h);
    [DllImport(Lib)] public static extern void cairo_translate(nint cr, double x, double y);
    [DllImport(Lib)] public static extern void cairo_scale(nint cr, double x, double y);
    [DllImport(Lib)] public static extern void cairo_rotate(nint cr, double angle);
    [DllImport(Lib)] public static extern void cairo_set_line_width(nint cr, double width);
    [DllImport(Lib)] public static extern void cairo_set_line_cap(nint cr, int cap);
    [DllImport(Lib)] public static extern void cairo_set_line_join(nint cr, int join);

    [DllImport(Lib)] public static extern nint cairo_pattern_create_linear(double x0, double y0, double x1, double y1);
    [DllImport(Lib)] public static extern nint cairo_pattern_create_for_surface(nint surface);
    [DllImport(Lib)] public static extern void cairo_pattern_add_color_stop_rgba(nint pattern, double offset, double r, double g, double b, double a);
    [DllImport(Lib)] public static extern void cairo_pattern_set_filter(nint pattern, int filter);
    [DllImport(Lib)] public static extern void cairo_pattern_set_extend(nint pattern, int extend);
    [DllImport(Lib)] public static extern void cairo_pattern_destroy(nint pattern);
}

internal static unsafe class Pango
{
    private const string Lib = "libpango-1.0.so.0";
    private const string CairoLib = "libpangocairo-1.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";

    public const int Scale = 1024;
    public const int EllipsizeNone = 0, EllipsizeEnd = 3;
    public const int WrapWord = 0, WrapWordChar = 2;
    public const int AlignLeft = 0, AlignCenter = 1;
    public const int WeightNormal = 400, WeightSemibold = 600, WeightBold = 700;

    [DllImport(CairoLib)] public static extern nint pango_cairo_create_layout(nint cr);
    [DllImport(CairoLib)] public static extern void pango_cairo_update_layout(nint cr, nint layout);
    [DllImport(CairoLib)] public static extern void pango_cairo_show_layout(nint cr, nint layout);
    [DllImport(Lib)] public static extern void pango_layout_set_text(nint layout, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, int length);
    [DllImport(Lib)] public static extern void pango_layout_set_markup(nint layout, [MarshalAs(UnmanagedType.LPUTF8Str)] string markup, int length);
    [DllImport(Lib)] public static extern void pango_layout_set_font_description(nint layout, nint desc);
    [DllImport(Lib)] public static extern void pango_layout_set_width(nint layout, int width);
    [DllImport(Lib)] public static extern void pango_layout_set_height(nint layout, int height);
    [DllImport(Lib)] public static extern void pango_layout_set_ellipsize(nint layout, int mode);
    [DllImport(Lib)] public static extern void pango_layout_set_wrap(nint layout, int mode);
    [DllImport(Lib)] public static extern void pango_layout_set_alignment(nint layout, int alignment);
    [DllImport(Lib)] public static extern void pango_layout_set_indent(nint layout, int indent);
    [DllImport(Lib)] public static extern int pango_layout_get_line_count(nint layout);
    [DllImport(Lib)] public static extern void pango_layout_get_pixel_size(nint layout, out int width, out int height);
    [DllImport(Lib)] public static extern int pango_layout_get_baseline(nint layout);
    [DllImport(Lib)] public static extern nint pango_font_description_from_string([MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Lib)] public static extern void pango_font_description_set_absolute_size(nint desc, double size);
    [DllImport(Lib)] public static extern void pango_font_description_set_weight(nint desc, int weight);
    [DllImport(Lib)] public static extern void pango_font_description_free(nint desc);
    [DllImport(GObject)] public static extern void g_object_unref(nint obj);
}
