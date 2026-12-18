using NagaPreview.Models;

namespace NagaPreview.Services;

internal static class DwmHelper
{
    // Size of the client area in the pixel units DWM uses for a thumbnail's source rectangle.
    // DwmQueryThumbnailSourceSize reports the window size for some windows and the client size for others,
    // so pick whichever shape it matches (identical for borderless EVE windows).
    public static Native.Size? ClientSourceSize(nint thumbnail, nint hwnd)
    {
        if (Native.DwmQueryThumbnailSourceSize(thumbnail, out var size) != 0 || size.Width <= 0 || size.Height <= 0) return null;
        if (!Native.GetWindowRect(hwnd, out var w) || !Native.GetClientRect(hwnd, out var c)) return size;
        double ww = w.Right - w.Left, wh = w.Bottom - w.Top, cw = c.Right - c.Left, ch = c.Bottom - c.Top;
        if (ww <= 0 || wh <= 0 || cw <= 0 || ch <= 0 || (ww == cw && wh == ch)) return size;
        double aspect = size.Width / (double)size.Height;
        if (Math.Abs(aspect - cw / ch) <= Math.Abs(aspect - ww / wh)) return size;   // already the client area
        double scale = size.Width / ww;
        return new Native.Size { Width = (int)Math.Round(cw * scale), Height = (int)Math.Round(ch * scale) };
    }

    // For "show only this area": the chosen area grown (never shrunk) to the preview's shape, centred on it
    // and kept inside the client, so it fills the preview without stretching or black bars. If the client
    // itself is too small in one direction the rest is letterboxed.
    public static Native.Rect FillSourceRect(RackView view, Native.Size client, double targetAspect)
    {
        double cw = client.Width, ch = client.Height;
        double x = view.X * cw, y = view.Y * ch, w = view.Width * cw, h = view.Height * ch;
        if (targetAspect > 0 && double.IsFinite(targetAspect) && w > 0 && h > 0)
        {
            if (w / h > targetAspect) { double grown = Math.Min(ch, w / targetAspect); y -= (grown - h) / 2; h = grown; }
            else { double grown = Math.Min(cw, h * targetAspect); x -= (grown - w) / 2; w = grown; }
            x = Math.Clamp(x, 0, Math.Max(0, cw - w));
            y = Math.Clamp(y, 0, Math.Max(0, ch - h));
        }
        return new((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(x + w), (int)Math.Round(y + h));
    }

    // "Resize the preview to this area": window size whose picture (window minus chrome) has the area's shape
    // (aspect = width / height) and whose longest side is `longest`, kept within maxWidth × maxHeight.
    // Neither side of the picture goes below minPicture. Null when the inputs make no sense.
    public static (double Width, double Height)? FitWindowSize(double aspect, double longest, double chromeW, double chromeH,
        double maxWidth, double maxHeight, double minPicture)
    {
        if (!double.IsFinite(aspect) || aspect <= 0 || !double.IsFinite(longest) || longest <= chromeW + minPicture) return null;
        double pw = longest - chromeW, ph = pw / aspect;                              // wide area: full width
        if (ph + chromeH > longest) { ph = longest - chromeH; pw = ph * aspect; }     // tall area: full height
        double shrink = Math.Min(1, Math.Min((Math.Max(200, maxWidth) - chromeW) / pw, (Math.Max(200, maxHeight) - chromeH) / ph));
        if (double.IsFinite(shrink) && shrink > 0) { pw *= shrink; ph *= shrink; }
        pw = Math.Max(minPicture, pw); ph = Math.Max(minPicture, ph);
        if (!double.IsFinite(pw) || !double.IsFinite(ph)) return null;
        return (Math.Round(pw + chromeW), Math.Round(ph + chromeH));
    }

    // The part of the client a module view shows, in client pixels.
    public static Native.Rect SourceRect(RackView view, Native.Size client) => new(
        (int)Math.Round(view.X * client.Width), (int)Math.Round(view.Y * client.Height),
        (int)Math.Round((view.X + view.Width) * client.Width), (int)Math.Round((view.Y + view.Height) * client.Height));
}
