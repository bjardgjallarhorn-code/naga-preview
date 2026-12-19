using NagaPreview.Linux.Native;
using NagaPreview.Services;

namespace NagaPreview.Linux.Drawing;

// Every warning drawn over a preview's picture: the active-client glow, soft edge glows, EWAR / tank labels, the
// intel (or Killboard) banner and the module icons. A port of Windows' AlertOverlayWindow, drawn with Cairo into
// the preview itself (Linux has no thumbnail layer that would cover it). Sizes scale with the preview.
internal sealed class AlertOverlay
{
    private static readonly Rgb Warning = new(0xFF, 0x30, 0x30);
    private static readonly Rgb Dark = new(0x0B, 0x11, 0x18);
    private static readonly Rgb ChipText = new(0xF2, 0xF5, 0xF8);
    private static readonly Rgb IntelText = new(0xFF, 0x6B, 0x86), IntelDetail = new(0xFF, 0xC2, 0xCD), IntelFill = new(0x3A, 0x05, 0x12);
    private static readonly Rgb KillText = new(0xFF, 0xC0, 0x78), KillDetail = new(0xF3, 0xDC, 0xC4), KillFill = new(0x14, 0x18, 0x1F);
    private static readonly Rgb White = new(0xFF, 0xFF, 0xFF);
    private const int MaxGlowLayers = 3;
    private const long MinFlashRestartMs = 1200;   // v0.14.1: a glow restarts its flash at most once per flash cycle

    private readonly List<AlertLayer> _layers = new();
    private readonly List<AlertChip> _chips = new();
    private readonly List<ModuleIcon> _icons = new();
    private readonly List<(string Key, Rgb Color, int Sequence, long RestartedAt)> _glows = new();
    private IntelBanner? _banner;
    private double _iconSetting = 22;
    private bool _active, _activePulse;
    private Rgb _activeColor = AlertStyle.Active;
    private static readonly long Epoch = Environment.TickCount64;

    // Labels, banner and (non-flashing) icons only change when an alert does, so they are drawn once into this
    // layer and pasted every frame; only the glows (and flashing icons) are drawn per frame.
    private nint _layer;
    private int _layerW, _layerH;
    private bool _layerDirty = true, _layerHasIcons;
    private double _layerBanner;

    public void Release()
    {
        if (_layer != 0) { Cairo.cairo_surface_destroy(_layer); _layer = 0; }
    }

    public bool HasContent => _active || _layers.Count > 0 || _chips.Count > 0 || _banner.HasValue || _icons.Count > 0;
    public bool Animating => (_active && _activePulse) || _glows.Count > 0 || _icons.Any(i => i.State == ModuleState.Warning);

    public bool SetActive(bool on, bool pulse, Rgb color)
    {
        if (on == _active && pulse == _activePulse && color == _activeColor) return false;
        _active = on; _activePulse = pulse; _activeColor = color;
        return true;
    }

    public bool SetAlerts(IReadOnlyList<AlertLayer> layers, IReadOnlyList<AlertChip> chips, IntelBanner? banner)
    {
        bool changed = false;
        if (!layers.SequenceEqual(_layers)) { _layers.Clear(); _layers.AddRange(layers); changed = true; }
        if (!chips.SequenceEqual(_chips)) { _chips.Clear(); _chips.AddRange(chips); changed = true; _layerDirty = true; }
        if (!Nullable.Equals(banner, _banner)) { _banner = banner; changed = true; _layerDirty = true; }
        if (changed) UpdateGlows();
        return changed;
    }

    public bool SetIcons(IReadOnlyList<ModuleIcon> icons, double size)
    {
        if (size == _iconSetting && icons.SequenceEqual(_icons)) return false;
        _icons.Clear(); _icons.AddRange(icons); _iconSetting = size;
        _layerDirty = true;
        return true;
    }

    // Only the layers whose alert or Sequence changed restart their flash.
    private void UpdateGlows()
    {
        var wanted = _layers.Take(MaxGlowLayers).ToList();
        bool sameShape = wanted.Count == _glows.Count && wanted.Select(l => (l.Key, l.Color)).SequenceEqual(_glows.Select(g => (g.Key, g.Color)));
        if (!sameShape)
        {
            _glows.Clear();
            foreach (var l in wanted) _glows.Add((l.Key, l.Color, int.MinValue, long.MinValue));
        }
        long now = Environment.TickCount64;
        for (int i = 0; i < _glows.Count; i++)
        {
            var g = _glows[i];
            if (g.Sequence == wanted[i].Sequence) continue;
            if (g.RestartedAt != long.MinValue && now - g.RestartedAt < MinFlashRestartMs) continue;   // picked up on a later poll
            _glows[i] = (g.Key, g.Color, wanted[i].Sequence, now);
        }
    }

    public void Draw(nint cr, double x, double y, double w, double h)
    {
        if (w < 8 || h < 8 || !HasContent) return;
        if (_glows.Count > 0) UpdateGlows();   // picks up a restart held back by the flash throttle
        long now = Environment.TickCount64;
        double scale = Math.Clamp(Math.Min(w / 300, h / 170), 0.6, 2.0);
        Cairo.cairo_save(cr);
        Cairo.cairo_rectangle(cr, x, y, w, h);
        Cairo.cairo_clip(cr);
        if (_active)
        {
            double thickness = Math.Clamp(Math.Min(w, h) * 0.11, 6, 40);
            double opacity = _activePulse ? AlertStyle.Breath((now - Epoch) / 1000.0) : 0.85;
            Glow(cr, x, y, w, h, _activeColor, thickness, 0, inner: false, strength: 0.6, opacity);
        }
        if (_glows.Count > 0)
        {
            double thickness = Math.Clamp(Math.Min(w, h) * 0.16, 8, 56);
            for (int i = 0; i < _glows.Count; i++)
            {
                var g = _glows[i];
                double t = g.RestartedAt == long.MinValue ? 10 : (now - g.RestartedAt) / 1000.0;
                Glow(cr, x, y, w, h, g.Color, thickness * (i == 0 ? 1 : 0.75), i * thickness * 0.42, inner: i > 0, 1, AlertStyle.Pulse(t));
            }
        }
        bool liveIcons = _icons.Any(i => i.State == ModuleState.Warning);
        int lw = (int)Math.Ceiling(w), lh = (int)Math.Ceiling(h);
        if (_layer == 0 || _layerDirty || lw != _layerW || lh != _layerH || _layerHasIcons == liveIcons)
        {
            if (_layer == 0 || lw != _layerW || lh != _layerH)
            {
                Release();
                _layer = Cairo.cairo_surface_create_similar(Cairo.cairo_get_target(cr), Cairo.ContentColorAlpha, lw, lh);
                _layerW = lw; _layerH = lh;
            }
            var lcr = Cairo.cairo_create(_layer);
            Cairo.cairo_set_operator(lcr, Cairo.OperatorClear);
            Cairo.cairo_paint(lcr);
            Cairo.cairo_set_operator(lcr, Cairo.OperatorOver);
            _layerBanner = _banner is { } banner ? DrawBanner(lcr, banner, 0, 0, w, h, scale) : 0;
            DrawChips(lcr, 0, 0, w, h, scale);
            if (!liveIcons) DrawIcons(lcr, 0, 0, w, h, _layerBanner * 0.75, now);
            Cairo.cairo_destroy(lcr);
            _layerHasIcons = !liveIcons;
            _layerDirty = false;
        }
        if (_banner.HasValue || _chips.Count > 0 || (_icons.Count > 0 && !liveIcons))
        {
            Cairo.cairo_set_source_surface(cr, _layer, x, y);
            Cairo.cairo_paint(cr);
        }
        if (liveIcons) DrawIcons(cr, x, y, w, h, _layerBanner * 0.75, now);
        Cairo.cairo_restore(cr);
    }

    // A glow fading inwards from each edge (four gradient bands, overlapping at the corners like the Windows version).
    private static void Glow(nint cr, double x, double y, double w, double h, Rgb c, double thickness, double inset, bool inner, double strength, double opacity)
    {
        x += inset; y += inset; w -= 2 * inset; h -= 2 * inset;
        if (w <= 2 || h <= 2) return;
        thickness = Math.Min(thickness, Math.Min(w, h) / 2);
        (double Offset, double Alpha)[] stops = inner
            ? new[] { (0.0, 0.0), (0.28, 0.62 * strength), (1.0, 0.0) }
            : new[] { (0.0, 0.88 * strength), (0.4, 0.38 * strength), (1.0, 0.0) };
        void Band(double rx, double ry, double rw, double rh, double x0, double y0, double x1, double y1)
        {
            var pattern = Cairo.cairo_pattern_create_linear(x0, y0, x1, y1);
            foreach (var (offset, alpha) in stops) Cairo.cairo_pattern_add_color_stop_rgba(pattern, offset, c.Rd, c.Gd, c.Bd, alpha * opacity);
            Cairo.cairo_rectangle(cr, rx, ry, rw, rh);
            Cairo.cairo_set_source(cr, pattern);
            Cairo.cairo_fill(cr);
            Cairo.cairo_pattern_destroy(pattern);
        }
        Band(x, y, w, thickness, x, y, x, y + thickness);
        Band(x, y + h - thickness, w, thickness, x, y + h, x, y + h - thickness);
        Band(x, y, thickness, h, x, y, x + thickness, y);
        Band(x + w - thickness, y, thickness, h, x + w, y, x + w - thickness, y);
    }

    // ---------- EWAR / tank labels: bottom-left, wrapping into rows ----------
    private void DrawChips(nint cr, double x, double y, double w, double h, double scale)
    {
        if (_chips.Count == 0) return;
        double ch = Math.Round(Math.Clamp(17 * scale, 13, 32));
        double left = x + ch * 0.35, maxRight = x + ch * 0.35 + w * 0.78, gapX = ch * 0.22, gapY = ch * 0.2;
        double font = ch * 0.6, icon = ch * 0.66;
        var rows = new List<List<(AlertChip Chip, double Width, nint Layout)>> { new() };
        double rowX = left;
        foreach (var chip in _chips)
        {
            var layout = Drawing.Draw.Layout(cr, chip.Text, AlertStyle.HudFont, font, Pango.WeightSemibold);
            var (tw, _) = Drawing.Draw.Size(layout);
            double width = ch * 0.25 + (chip.Glyph != AlertGlyph.None ? icon + ch * 0.22 : 0) + tw + ch * 0.38;
            if (rowX > left && rowX + width > maxRight) { rows.Add(new()); rowX = left; }
            rows[^1].Add((chip, width, layout));
            rowX += width + gapX;
        }
        double top = y + h - ch * 0.25 - rows.Count * (ch + gapY);
        foreach (var row in rows)
        {
            double cx = left, cy = top + gapY;
            foreach (var (chip, width, layout) in row)
            {
                double border = Math.Max(1, ch / 18);
                Drawing.Draw.RoundRect(cr, cx + border / 2, cy + border / 2, width - border, ch - border, ch * 0.22);
                Dark.Set(cr, 0xD0 / 255.0);
                Cairo.cairo_fill_preserve(cr);
                chip.Color.Set(cr, 0.85);
                Cairo.cairo_set_line_width(cr, border);
                Cairo.cairo_stroke(cr);
                double tx = cx + ch * 0.25;
                if (chip.Glyph != AlertGlyph.None)
                {
                    Glyphs.Draw(cr, chip.Glyph, chip.Color, tx, cy + (ch - icon) / 2, icon);
                    tx += icon + ch * 0.22;
                }
                var (_, th) = Drawing.Draw.Size(layout);
                Drawing.Draw.Show(cr, layout, tx, cy + (ch - th) / 2 - ch * 0.02, ChipText);
                Drawing.Draw.Free(layout);
                cx += width + gapX;
            }
            top += ch + gapY;
        }
    }

    // ---------- intel / Killboard banner across the top ----------
    private static double DrawBanner(nint cr, IntelBanner banner, double x, double y, double w, double h, double scale)
    {
        double f = Math.Clamp(11.5 * scale, 9, 24);
        bool kill = banner.Killboard;
        double padX = f * 0.6, padTop = f * 0.35, padBottom = f * 1.1;
        double textWidth = Math.Max(20, w - 2 * padX);
        double iconSize = f * 1.05;
        string tag = kill ? "Killboard: " : "Intel Alert: ";
        var markup = $"<span font_family=\"{Drawing.Draw.Escape(AlertStyle.HudFont)}\" weight=\"600\" foreground=\"{(kill ? KillText : IntelText).Hex}\">{tag}</span>" +
                     Drawing.Draw.Escape(banner.Report);
        var report = Drawing.Draw.Layout(cr, markup, AlertStyle.TextFont, f, Pango.WeightNormal, textWidth, 2, markup: true, indent: iconSize + f * 0.3);
        var detail = Drawing.Draw.Layout(cr, banner.Detail, AlertStyle.HudFont, f * 0.82, Pango.WeightNormal, textWidth);
        var (_, rh) = Drawing.Draw.Size(report);
        var (_, dh) = Drawing.Draw.Size(detail);
        double height = Math.Min(h * 0.45, padTop + rh + f * 0.1 + dh + padBottom);
        var fill = kill ? KillFill : IntelFill;
        var pattern = Cairo.cairo_pattern_create_linear(x, y, x, y + height);
        Cairo.cairo_pattern_add_color_stop_rgba(pattern, 0, fill.Rd, fill.Gd, fill.Bd, 0xEE / 255.0);
        Cairo.cairo_pattern_add_color_stop_rgba(pattern, 0.7, fill.Rd, fill.Gd, fill.Bd, 0xC8 / 255.0);
        Cairo.cairo_pattern_add_color_stop_rgba(pattern, 1, fill.Rd, fill.Gd, fill.Bd, 0);
        Cairo.cairo_rectangle(cr, x, y, w, height);
        Cairo.cairo_set_source(cr, pattern);
        Cairo.cairo_fill(cr);
        Cairo.cairo_pattern_destroy(pattern);
        Cairo.cairo_save(cr);
        Cairo.cairo_rectangle(cr, x, y, w, height);
        Cairo.cairo_clip(cr);
        Glyphs.Draw(cr, kill ? AlertGlyph.Kill : AlertGlyph.Intel, kill ? AlertStyle.Kill : AlertStyle.Intel, x + padX, y + padTop + (f * 1.3 - iconSize) / 2, iconSize);
        Drawing.Draw.Show(cr, report, x + padX, y + padTop, White);
        Drawing.Draw.Show(cr, detail, x + padX, y + padTop + rh + f * 0.1, kill ? KillDetail : IntelDetail);
        Cairo.cairo_restore(cr);
        Drawing.Draw.Free(report);
        Drawing.Draw.Free(detail);
        return height;
    }

    // ---------- module icons: down the right-hand side, extra columns growing leftwards ----------
    private void DrawIcons(nint cr, double x, double y, double w, double h, double top, long now)
    {
        if (_icons.Count == 0) return;
        double size = Math.Max(10, Math.Min(_iconSetting, h * 0.2));
        double pitch = size + 3;
        double startY = y + top + 2, bottom = y + h - 2;
        double cx = x + w - 2 - pitch, cy = startY;
        double flash = AlertStyle.IconFlash((now - Epoch) / 1000.0);
        foreach (var icon in _icons)
        {
            if (cy + pitch > bottom && cy > startY) { cy = startY; cx -= pitch; }
            DrawIcon(cr, icon, cx + 1.5, cy + 1.5, size, icon.State == ModuleState.Warning ? flash : 1);
            cy += pitch;
        }
    }

    // One module icon (also used for the swatches on the Active Alerts tab).
    public static void DrawIcon(nint cr, ModuleIcon icon, double x, double y, double size, double flash = 1)
    {
        bool warning = icon.State == ModuleState.Warning;
        double opacity = icon.State switch { ModuleState.Idle => 0.5, ModuleState.Unknown => 0.8, _ => 1.0 } * flash;
        double border = Math.Max(1, size / 14);
        Cairo.cairo_save(cr);
        Cairo.cairo_push_group_with_content(cr, Cairo.ContentColorAlpha);
        Drawing.Draw.RoundRect(cr, x + border / 2, y + border / 2, size - border, size - border, size * 0.22);
        if (icon.State == ModuleState.Active) icon.Color.Set(cr);
        else if (warning) Warning.Set(cr);
        else Dark.Set(cr, 0xC0 / 255.0);
        Cairo.cairo_fill_preserve(cr);
        (warning ? Warning : icon.Color).Set(cr);
        Cairo.cairo_set_line_width(cr, border);
        Cairo.cairo_stroke(cr);
        double font = Math.Max(6, size * (icon.Label.Length >= 4 ? 0.32 : icon.Label.Length == 3 ? 0.37 : 0.44));
        var layout = Drawing.Draw.Layout(cr, icon.Label, AlertStyle.HudFont, font, Pango.WeightSemibold);
        var (tw, th) = Drawing.Draw.Size(layout);
        Drawing.Draw.Show(cr, layout, x + (size - tw) / 2, y + (size - th) / 2, White);
        Drawing.Draw.Free(layout);
        Cairo.cairo_pop_group_to_source(cr);
        Cairo.cairo_paint_with_alpha(cr, opacity);
        Cairo.cairo_restore(cr);
    }
}
