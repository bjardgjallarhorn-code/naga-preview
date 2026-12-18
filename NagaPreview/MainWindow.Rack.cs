using System.Windows;
using NagaPreview.Models;
using NagaPreview.Services;
using NagaPreview.Windows;
namespace NagaPreview;

// v0.11: zoomed module view. A strip under each preview shows a chosen part of that client (normally the
// module rack), drawn live by Windows like the preview itself, so it costs next to nothing.
// Set up per character on the Active Alerts tab, using that tab's character picker.
public partial class MainWindow
{
    private RackAreaWindow? _rackPicker;
    private bool _rackReady;

    private void InitRack()
    {
        RackHeightSlider.Value = _settings.RackViewHeight;
        RackHeightText.Text = _settings.RackViewHeight.ToString();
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

    // Reflects the Active Alerts tab's selected character.
    private void UpdateRackUi()
    {
        if (!_rackReady) return;
        bool any = _moduleCharacter.Length > 0;
        var view = any ? RackFor(_moduleCharacter) : null;
        RackEnabledBox.IsEnabled = any;
        RackEnabledBox.IsChecked = view != null;
        RackFillBox.IsEnabled = view != null;
        RackFillBox.IsChecked = view is { FillPreview: true };
        RackResizeBox.IsEnabled = view != null;
        RackResizeBox.IsChecked = view is { FillPreview: true, ResizePreview: true };
        RackEnabledBox.Content = any ? $"Show a zoomed module view under {_moduleCharacter}'s preview" : "Show a zoomed module view under this character's preview";
    }

    private void RackEnabled_Click(object sender, RoutedEventArgs e)
    {
        if (_moduleCharacter.Length == 0) return;
        bool on = RackEnabledBox.IsChecked == true;
        bool isNew = !_settings.RackViews.TryGetValue(_moduleCharacter, out var view);
        if (view == null) _settings.RackViews[_moduleCharacter] = view = new RackView();
        view.Enabled = on;
        SettingsStore.Save(_settings);
        ApplyRackViews();
        RackStatus.Text = !on ? $"Module view off for {_moduleCharacter}."
            : isNew ? "Showing the default area (bottom centre of the screen). Click Choose area… to box exactly your modules."
            : $"Module view on for {_moduleCharacter}.";
    }

    // "Show only this area": the zoomed area becomes the whole preview picture (warnings stay on top).
    private void RackFill_Click(object sender, RoutedEventArgs e)
    {
        if (RackFor(_moduleCharacter) is not { } view) { UpdateRackUi(); return; }
        view.FillPreview = RackFillBox.IsChecked == true;
        if (!view.FillPreview) view.ResizePreview = false;   // the reshape only exists while the area is the whole picture
        SettingsStore.Save(_settings);
        ApplyRackViews();
        UpdateRackUi();
        RackStatus.Text = view.FillPreview
            ? $"{_moduleCharacter}'s preview now shows only the chosen area, filling the whole preview. Warnings, glows and module icons stay on top."
            : $"{_moduleCharacter}'s preview shows the whole client again, with the zoomed strip underneath.";
    }

    // "Resize the preview to this area": the preview window takes the chosen area's shape (a tall Local list makes a
    // tall, narrow preview), with its longest side equal to the longest side of the preview size. Implies
    // "Show only this area".
    private void RackResize_Click(object sender, RoutedEventArgs e)
    {
        if (RackFor(_moduleCharacter) is not { } view) { UpdateRackUi(); return; }
        bool on = RackResizeBox.IsChecked == true;
        view.ResizePreview = on;
        if (on) view.FillPreview = true;
        if (on && LiveAreaAspect(_moduleCharacter, view) is { } aspect) view.AreaAspect = aspect;
        SettingsStore.Save(_settings);
        ApplyRackViews();
        UpdateRackUi();
        int longest = Math.Max(_settings.PreviewWidth, _settings.PreviewHeight);
        RackStatus.Text = !on ? $"{_moduleCharacter}'s preview is back to the normal preview size ({_settings.PreviewWidth} × {_settings.PreviewHeight})."
            : view.AreaAspect > 0 || IsLoggedIn(_moduleCharacter)
                ? $"{_moduleCharacter}'s preview now has the chosen area's shape, {longest} px on its longest side (the bigger of your preview width and height on the Settings tab). Use Arrange previews to tidy the layout."
                : $"Turned on. {_moduleCharacter}'s preview takes the area's shape once that client is open and not minimized.";
    }

    private bool IsLoggedIn(string character) =>
        _clients.Any(c => c.IsLoggedIn && c.DisplayName.Equals(character, StringComparison.OrdinalIgnoreCase));

    // The area's width / height on the character's open, non-minimized client, in client pixels.
    private double? LiveAreaAspect(string character, RackView view)
    {
        var client = _clients.FirstOrDefault(c => c.IsLoggedIn && c.DisplayName.Equals(character, StringComparison.OrdinalIgnoreCase));
        if (client == null || Native.IsIconic(client.Handle) || !Native.GetClientRect(client.Handle, out var r)) return null;
        return view.AspectOn(r.Right - r.Left, r.Bottom - r.Top);
    }

    // A preview measured a new shape for its area (client resized, or none saved yet): remember it so the
    // preview keeps that shape while the client is minimized, e.g. right after the app starts.
    private void OnAreaAspectMeasured(PreviewWindow preview, double aspect)
    {
        if (_rackPicker != null || !preview.Client.IsLoggedIn) return;   // while picking, the preview shows the unsaved area
        if (!_settings.RackViews.TryGetValue(preview.Client.DisplayName, out var view) || !view.Enabled) return;
        view.AreaAspect = aspect;
        view.Normalize();
        SettingsStore.Save(_settings);
    }

    private void SetRackArea_Click(object sender, RoutedEventArgs e)
    {
        var name = _moduleCharacter;
        var client = _clients.FirstOrDefault(c => c.IsLoggedIn && c.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (client == null) { RackStatus.Text = name.Length == 0 ? "Pick a character first." : $"Log {name} in first: the area is picked on the live client."; return; }
        if (_rackPicker != null) { _rackPicker.Activate(); return; }
        var start = _settings.RackViews.TryGetValue(name, out var existing) ? existing : new RackView();
        var preview = _previews.TryGetValue(client.Handle, out var p) ? p : null;
        _rackPicker = new RackAreaWindow(client, start) { Owner = this };
        _rackPicker.Changed += view => preview?.SetRackView(view, _settings.RackViewHeight);   // live while dragging
        _rackPicker.Saved += view =>
        {
            _settings.RackViews[name] = view;
            SettingsStore.Save(_settings);
            RackStatus.Text = $"Saved {name}'s module view area.";
        };
        _rackPicker.Closed += (_, _) =>
        {
            _rackPicker = null;
            ApplyRackViews();    // also undoes the live view after Cancel
            UpdateRackUi();
        };
        _rackPicker.Show();
    }

    private void CopyRackArea_Click(object sender, RoutedEventArgs e)
    {
        if (RackFor(_moduleCharacter) is not { } source) { RackStatus.Text = "Turn the module view on for this character (and choose its area) first."; return; }
        var targets = _settings.ClientOrder
            .Concat(_clients.Where(c => c.IsLoggedIn).Select(c => c.DisplayName))
            .Concat(_settings.RackViews.Keys)
            .Where(n => !n.Equals(_moduleCharacter, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (targets.Count == 0) { RackStatus.Text = "No other characters yet."; return; }
        if (MessageBox.Show($"Show the same module view area on {targets.Count} other character(s)?\n\n{string.Join(", ", targets)}",
                "Use this area for all characters", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        foreach (var target in targets) _settings.RackViews[target] = source.Clone();
        SettingsStore.Save(_settings);
        ApplyRackViews();
        RackStatus.Text = $"Module view turned on for {targets.Count} other character(s) with {_moduleCharacter}'s area. This works when all clients use the same window size and UI scale.";
    }

    private void RackHeight_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_rackReady) return;
        _settings.RackViewHeight = (int)Math.Round(RackHeightSlider.Value);
        RackHeightText.Text = _settings.RackViewHeight.ToString();
        SettingsStore.Save(_settings);
        ApplyRackViews();
    }
}
