using NagaPreview.Linux.Platform;
using NagaPreview.Linux.Ui;
using NagaPreview.Linux.Windows;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// Zoomed module view: a strip under a preview shows a chosen part of that client (normally the module rack),
// scaled live like the preview itself. Set up per character on the Active Alerts tab, using its character picker.
internal sealed partial class App
{
    private RackAreaWindow? _rackPicker;
    private bool _rackReady;
    private nint _rackEnabledBox, _rackFillBox, _rackResizeBox, _rackHeightSlider, _rackHeightText, _rackStatus;

    private nint BuildRackCard()
    {
        var card = G.VBox(3);
        G.Add(card, G.Label("Zoomed module view", "heading", wrap: false));
        G.Add(card, Hint("A strip under the preview shows part of this client enlarged, normally your module rack, so you can see which modules are glowing (running) on every client at a glance. It's only a picture: it can't warn you. A minimized client shows its last frame."));
        G.Add(card, _rackEnabledBox = G.Check("Show a zoomed module view under this character's preview", false, RackEnabledChanged));
        G.Add(card, G.Margin(_rackFillBox = G.Check("Show only this area in the preview (the zoomed area fills the whole preview; warnings stay on top)", false, RackFillChanged), 18, 0, 0, 0));
        G.Add(card, G.Margin(_rackResizeBox = G.Check("Resize the preview to this area's shape (longest side = your preview size; good for a Local member list)", false, RackResizeChanged,
            "The preview window takes the shape of the box you drew: a tall, narrow area gives a tall, narrow preview. Its longest side is the bigger of the preview width and height on the Clients & alerts tab. Turns on 'Show only this area'."), 36, 0, 0, 0));
        var buttons = G.Wrap();
        G.Flow(buttons, G.Button("Choose area…", SetRackArea));
        G.Flow(buttons, G.Button("Use this area for all characters", CopyRackArea));
        G.Add(card, buttons);
        var height = G.HBox(8);
        G.Add(height, G.Label("Strip height (all previews)", wrap: false));
        G.Add(height, _rackHeightSlider = G.Slider(30, 240, 5, _settings.RackViewHeight, 200, v =>
        {
            if (!_rackReady) return;
            _settings.RackViewHeight = (int)v;
            G.Text(_rackHeightText, _settings.RackViewHeight.ToString());
            SettingsStore.Save(_settings);
            ApplyRackViews();
        }));
        G.Add(height, _rackHeightText = G.Label(_settings.RackViewHeight.ToString(), "heading", wrap: false));
        G.Add(card, G.Margin(height, 0, 4, 0, 0));
        G.Add(card, _rackStatus = G.Label("", "status"));
        return G.Card(card);
    }

    private void InitRack()
    {
        _rackReady = true;
        UpdateRackUi();
    }

    private RackView? RackFor(string character) =>
        _settings.RackViews.TryGetValue(character, out var view) && view.Enabled ? view : null;

    private void ApplyRackView(PreviewWindow preview) =>
        preview.SetRackView(preview.Client.IsLoggedIn ? RackFor(preview.Client.DisplayName) : null, _settings.RackViewHeight);

    private void ApplyRackViews()
    {
        foreach (var preview in _previews.Values) ApplyRackView(preview);
    }

    private void UpdateRackUi()
    {
        if (!_rackReady) return;
        bool any = _moduleCharacter.Length > 0;
        var view = any ? RackFor(_moduleCharacter) : null;
        G.Enabled(_rackEnabledBox, any);
        G.SetChecked(_rackEnabledBox, view != null);
        G.Enabled(_rackFillBox, view != null);
        G.SetChecked(_rackFillBox, view is { FillPreview: true });
        G.Enabled(_rackResizeBox, view != null);
        G.SetChecked(_rackResizeBox, view is { FillPreview: true, ResizePreview: true });
        Native.Gtk.gtk_button_set_label(_rackEnabledBox, any ? $"Show a zoomed module view under {_moduleCharacter}'s preview" : "Show a zoomed module view under this character's preview");
    }

    private void RackEnabledChanged(bool on)
    {
        if (_moduleCharacter.Length == 0) return;
        bool isNew = !_settings.RackViews.TryGetValue(_moduleCharacter, out var view);
        if (view == null) _settings.RackViews[_moduleCharacter] = view = new RackView();
        view.Enabled = on;
        SettingsStore.Save(_settings);
        ApplyRackViews();
        UpdateRackUi();
        G.Text(_rackStatus, !on ? $"Module view off for {_moduleCharacter}."
            : isNew ? "Showing the default area (bottom centre of the screen). Click Choose area… to box exactly your modules."
            : $"Module view on for {_moduleCharacter}.");
    }

    private void RackFillChanged(bool on)
    {
        if (RackFor(_moduleCharacter) is not { } view) { UpdateRackUi(); return; }
        view.FillPreview = on;
        if (!view.FillPreview) view.ResizePreview = false;
        SettingsStore.Save(_settings);
        ApplyRackViews();
        UpdateRackUi();
        G.Text(_rackStatus, view.FillPreview
            ? $"{_moduleCharacter}'s preview now shows only the chosen area, filling the whole preview. Warnings, glows and module icons stay on top."
            : $"{_moduleCharacter}'s preview shows the whole client again, with the zoomed strip underneath.");
    }

    private void RackResizeChanged(bool on)
    {
        if (RackFor(_moduleCharacter) is not { } view) { UpdateRackUi(); return; }
        view.ResizePreview = on;
        if (on) view.FillPreview = true;
        if (on && LiveAreaAspect(_moduleCharacter, view) is { } aspect) view.AreaAspect = aspect;
        SettingsStore.Save(_settings);
        ApplyRackViews();
        UpdateRackUi();
        int longest = Math.Max(_settings.PreviewWidth, _settings.PreviewHeight);
        G.Text(_rackStatus, !on ? $"{_moduleCharacter}'s preview is back to the normal preview size ({_settings.PreviewWidth} × {_settings.PreviewHeight})."
            : view.AreaAspect > 0 || IsLoggedIn(_moduleCharacter)
                ? $"{_moduleCharacter}'s preview now has the chosen area's shape, {longest} px on its longest side (the bigger of your preview width and height). Use Arrange previews to tidy the layout."
                : $"Turned on. {_moduleCharacter}'s preview takes the area's shape once that client is open and not minimized.");
    }

    private bool IsLoggedIn(string character) =>
        _clients.Any(c => c.IsLoggedIn && c.DisplayName.Equals(character, StringComparison.OrdinalIgnoreCase));

    private double? LiveAreaAspect(string character, RackView view)
    {
        var client = _clients.FirstOrDefault(c => c.IsLoggedIn && c.DisplayName.Equals(character, StringComparison.OrdinalIgnoreCase));
        if (client == null || Wm.IsMinimized((nuint)client.Handle) || Wm.ClientSize((nuint)client.Handle) is not { } size) return null;
        return view.AspectOn(size.Width, size.Height);
    }

    private void OnAreaAspectMeasured(PreviewWindow preview, double aspect)
    {
        if (_rackPicker != null || !preview.Client.IsLoggedIn) return;   // while picking, the preview shows the unsaved area
        if (!_settings.RackViews.TryGetValue(preview.Client.DisplayName, out var view) || !view.Enabled) return;
        view.AreaAspect = aspect;
        view.Normalize();
        SettingsStore.Save(_settings);
    }

    private void SetRackArea()
    {
        var name = _moduleCharacter;
        var client = _clients.FirstOrDefault(c => c.IsLoggedIn && c.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (client == null) { G.Text(_rackStatus, name.Length == 0 ? "Pick a character first." : $"Log {name} in first: the area is picked on the live client."); return; }
        if (_rackPicker != null) { _rackPicker.Activate(); return; }
        var start = _settings.RackViews.TryGetValue(name, out var existing) ? existing : new RackView();
        var preview = _previews.TryGetValue(client.Handle, out var p) ? p : null;
        _rackPicker = new RackAreaWindow(client, start);
        _rackPicker.Changed += view => preview?.SetRackView(view, _settings.RackViewHeight);   // live while dragging
        _rackPicker.Saved += view =>
        {
            _settings.RackViews[name] = view;
            SettingsStore.Save(_settings);
            G.Text(_rackStatus, $"Saved {name}'s module view area.");
        };
        _rackPicker.Closed += () =>
        {
            _rackPicker = null;
            ApplyRackViews();    // also undoes the live view after Cancel
            UpdateRackUi();
        };
        _rackPicker.Show();
    }

    private void CopyRackArea()
    {
        if (RackFor(_moduleCharacter) is not { } source) { G.Text(_rackStatus, "Turn the module view on for this character (and choose its area) first."); return; }
        var targets = _settings.ClientOrder
            .Concat(_clients.Where(c => c.IsLoggedIn).Select(c => c.DisplayName))
            .Concat(_settings.RackViews.Keys)
            .Where(n => !n.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (targets.Count == 0) { G.Text(_rackStatus, "No other characters yet."); return; }
        if (!G.Confirm(_window, $"Show the same module view area on {targets.Count} other character(s)?\n\n{string.Join(", ", targets)}")) return;
        foreach (var target in targets) _settings.RackViews[target] = source.Clone();
        SettingsStore.Save(_settings);
        ApplyRackViews();
        G.Text(_rackStatus, $"Module view turned on for {targets.Count} other character(s) with {_moduleCharacter}'s area. This works when all clients use the same window size and UI scale.");
    }
}
