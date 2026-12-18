namespace NagaPreview.Models;

// Zoomed view of part of a client (normally its module rack) drawn under that character's preview.
// The area is stored as fractions of the client area so it follows window resizes.
public sealed class RackView
{
    public bool Enabled { get; set; } = true;
    // Default guess: bottom centre of the screen, where EVE's HUD (capacitor + module rack) sits.
    public double X { get; set; } = 0.35;
    public double Y { get; set; } = 0.78;
    public double Width { get; set; } = 0.45;
    public double Height { get; set; } = 0.22;
    // v0.12.5: show only this area in the preview (it fills the whole preview instead of a strip underneath).
    public bool FillPreview { get; set; }
    // v0.13.1: with FillPreview, also reshape the preview window to the area (longest side = the preview size's longest side).
    public bool ResizePreview { get; set; }
    // Width / height of the area in client pixels, remembered so a minimized client's preview still gets the right
    // shape (fractions alone don't give it). 0 = not measured yet.
    public double AreaAspect { get; set; }

    public RackView Clone() => new()
    {
        Enabled = Enabled, X = X, Y = Y, Width = Width, Height = Height,
        FillPreview = FillPreview, ResizePreview = ResizePreview, AreaAspect = AreaAspect
    };

    // Shape of the area on a client of this size (width / height), or null when the size is unknown.
    public double? AspectOn(double clientWidth, double clientHeight) =>
        clientWidth > 0 && clientHeight > 0 && Width > 0 && Height > 0 ? Width * clientWidth / (Height * clientHeight) : null;

    public void Normalize()
    {
        static double Safe(double v, double fallback) => double.IsFinite(v) ? v : fallback;
        Width = Math.Clamp(Safe(Width, 0.45), 0.01, 1);
        Height = Math.Clamp(Safe(Height, 0.22), 0.01, 1);
        X = Math.Clamp(Safe(X, 0.35), 0, 1 - Width);
        Y = Math.Clamp(Safe(Y, 0.78), 0, 1 - Height);
        if (!double.IsFinite(AreaAspect) || AreaAspect < 0.01 || AreaAspect > 100) AreaAspect = 0;
    }
}
