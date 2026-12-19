using NagaPreview.Linux.Native;
using NagaPreview.Services;

namespace NagaPreview.Linux.Platform;

// The Naga Preview logo at several sizes (embedded PNGs), unpacked to ~/.local/share/NagaPreview/icons for GTK,
// and as _NET_WM_ICON data for the X11 windows.
internal static unsafe class AppIcons
{
    public static readonly int[] Sizes = { 16, 22, 24, 32, 48, 64, 128, 256 };
    public static string Folder => Path.Combine(SettingsStore.DataFolder, "icons");
    private static nuint[]? _wmIcon;

    public static string? File(int size)
    {
        var path = Path.Combine(Folder, $"naga-preview-{size}.png");
        if (System.IO.File.Exists(path)) return path;
        using var stream = typeof(AppIcons).Assembly.GetManifestResourceStream($"NagaPreview.Icons.naga-preview-{size}.png");
        if (stream == null) return null;
        try
        {
            Directory.CreateDirectory(Folder);
            var temp = path + ".tmp";
            using (var f = System.IO.File.Create(temp)) stream.CopyTo(f);
            System.IO.File.Move(temp, path, overwrite: true);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // width, height, then ARGB pixels, for each size: what _NET_WM_ICON wants.
    public static nuint[] WmIconData()
    {
        if (_wmIcon != null) return _wmIcon;
        var data = new List<nuint>();
        foreach (var size in new[] { 16, 32, 48, 64 })
        {
            if (File(size) is not { } file) continue;
            var surface = Cairo.cairo_image_surface_create_from_png(file);
            if (Cairo.cairo_surface_status(surface) == 0)
            {
                int w = Cairo.cairo_image_surface_get_width(surface), h = Cairo.cairo_image_surface_get_height(surface);
                int stride = Cairo.cairo_image_surface_get_stride(surface);
                byte* p = Cairo.cairo_image_surface_get_data(surface);
                data.Add((nuint)w); data.Add((nuint)h);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        data.Add(*(uint*)(p + y * stride + x * 4));   // cairo ARGB32 = premultiplied, close enough for icons
            }
            Cairo.cairo_surface_destroy(surface);
        }
        return _wmIcon = data.ToArray();
    }
}
