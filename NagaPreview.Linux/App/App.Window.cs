using NagaPreview.Linux.Drawing;
using NagaPreview.Linux.Native;
using NagaPreview.Linux.Platform;
using NagaPreview.Linux.Ui;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// The settings window: header, toolbar, the eight tabs (same as Windows) and the status line.
internal sealed partial class App
{
    private void BuildWindow()
    {
        _window = Gtk.gtk_window_new(0);
        Gtk.gtk_window_set_title(_window, "Naga Preview");
        Gtk.gtk_window_set_wmclass(_window, "naga-preview", "NagaPreview");
        Gtk.gtk_window_set_default_size(_window, 700, 860);
        if (AppIcons.File(128) is { } icon) Gtk.gtk_window_set_default_icon_from_file(icon, 0);
        G.OnEvent(_window, "delete-event", _ => { Shutdown(); return false; });

        var root = G.Margin(G.VBox(6), 16, 14, 16, 12);
        G.Put(_window, root);

        // Header: logo, name, version.
        var header = G.HBox(12);
        if (AppIcons.File(128) is { } logo && Gtk.gdk_pixbuf_new_from_file_at_scale(logo, 54, 54, 1, 0) is var pixbuf && pixbuf != 0)
            G.Add(header, Gtk.gtk_image_new_from_pixbuf(pixbuf));
        var titles = G.VBox(0);
        Gtk.gtk_widget_set_valign(titles, Gtk.AlignCenter);
        G.Add(titles, G.Label("NAGA PREVIEW", "title", wrap: false));
        G.Add(titles, G.Label($"EVE Online window previews • Linux • v{AppInfo.Version}", "subtitle", wrap: false));
        G.Add(header, titles);
        G.Add(root, header);
        G.Add(root, G.Margin(Gtk.gtk_separator_new(Gtk.OrientationHorizontal), 0, 6, 0, 6));

        var toolbar = G.Wrap();
        G.Flow(toolbar, G.Button("Refresh clients", () => { RefreshClients(); PollAlerts(); }));
        G.Flow(toolbar, G.Button("Arrange previews", Arrange));
        G.Flow(toolbar, G.Button("Show previews", ShowAll));
        G.Flow(toolbar, G.Button("Hide previews", HideAll));
        G.Add(root, toolbar);

        var notebook = Gtk.gtk_notebook_new();
        Gtk.gtk_notebook_set_scrollable(notebook, 1);
        G.Add(root, notebook, expand: true);
        _status = G.Label("", "status");
        G.Add(root, G.Margin(_status, 3, 6, 3, 0));

        void Page(string title, nint content, bool scroll = true) =>
            Gtk.gtk_notebook_append_page(notebook, scroll ? G.Scrolled(G.Margin(content, 8, 8, 12, 8)) : G.Margin(content, 8, 8, 8, 8), Gtk.gtk_label_new(title));
        Page("Clients & alerts", BuildClientsTab(), scroll: false);
        Page("Client Order", BuildOrderTab());
        Page("Hotkeys", BuildHotkeysTab());
        Page("Performance", BuildPerformanceTab());
        Page("Intel Monitoring", BuildIntelTab());
        Page("Abyssal / WH alerts", BuildDeepTab());
        Page("Active Alerts", BuildModulesTab());
        Page("Sounds", BuildSoundsTab());

        Gtk.gtk_widget_show_all(_window);
        G.Visible(_noClientsHint, _clients.Count == 0);
        AfterShow?.Invoke();
    }

    private Action? AfterShow;

    private static nint Hint(string text) => G.Label(text, "hint");
    private static nint Warn(string text) => G.Label(text, "warn");
    private static nint Status() => G.Margin(G.Label("", "status"), 3, 6, 3, 3);

    // ---------- Clients & alerts ----------

    private nint BuildClientsTab()
    {
        var page = G.VBox(4);
        G.Add(page, G.Margin(G.Label("Detected EVE clients in your order (change it on the Client Order tab). Select one for the profile and test buttons below.", "heading"), 3, 4, 3, 5));
        _clientList = G.List(ClientSelected, ClientActivatedInList);
        var listScroll = Gtk.gtk_scrolled_window_new(0, 0);
        Gtk.gtk_scrolled_window_set_policy(listScroll, Gtk.PolicyNever, Gtk.PolicyAutomatic);
        Gtk.gtk_widget_set_size_request(listScroll, -1, 130);
        G.Put(listScroll, _clientList);
        var overlay = Gtk.gtk_overlay_new();
        G.Put(overlay, listScroll);
        _noClientsHint = G.Margin(G.Label("No EVE clients found. Start an EVE client (exefile.exe under Wine or Proton); it appears here within a couple of seconds.", "hint"), 12, 12, 12, 12);
        Gtk.gtk_widget_set_valign(_noClientsHint, Gtk.AlignStart);
        Gtk.gtk_overlay_add_overlay(overlay, _noClientsHint);
        Gtk.gtk_overlay_set_overlay_pass_through(overlay, _noClientsHint, 1);
        G.Add(page, overlay);

        var body = G.VBox(3);
        G.Add(page, G.Margin(G.Scrolled(G.Margin(body, 0, 0, 8, 0)), 0, 8, 0, 0), expand: true);

        G.Add(body, G.Heading("Preview settings", 2));
        var size = G.HBox(6);
        G.Add(size, G.Width(G.Label("Width", wrap: false), 60));
        G.Add(size, _widthBox = G.Entry(_settings.PreviewWidth.ToString(), 6));
        G.Add(size, G.Margin(G.Width(G.Label("Height", wrap: false), 60), 20, 0, 0, 0));
        G.Add(size, _heightBox = G.Entry(_settings.PreviewHeight.ToString(), 6));
        G.Add(body, G.Margin(size, 3, 4, 3, 4));

        var options = G.Wrap();
        G.Flow(options, _topmostBox = G.Check("Always on top", _settings.AlwaysOnTop, _ => { }));
        G.Flow(options, _activeGlowBox = G.Check("Glow on the client you're in", _settings.HighlightActiveClient, _ => ActiveGlowChanged()));
        G.Flow(options, _activePulseBox = G.Check("Pulse the glow", _settings.PulseActiveClient, _ => ActiveGlowChanged()));
        G.Flow(options, BuildActiveColor());
        G.Flow(options, _labelsBox = G.Check("Show labels", _settings.ShowLabels, _ => { }));
        G.Flow(options, _lockBox = G.Check("Lock positions", _settings.LockPositions, _ => { }));
        G.Flow(options, _hotkeysBox = G.Check("Enable switch hotkeys", _settings.HotkeysEnabled, _ => { }));
        G.Flow(options, _combatAlertsBox = G.Check("Flash on combat-log alerts", _settings.CombatAlertsEnabled, _ => { }));
        G.Add(body, options);
        G.Enabled(_activePulseBox, _settings.HighlightActiveClient);

        G.Add(body, G.Heading("Ship profiles"));
        var profiles = G.Wrap();
        G.Flow(profiles, G.Button("Manage ship profiles", OpenProfiles));
        G.Flow(profiles, G.Width(_shipProfileBox = G.Combo(_profileChoices.Select(p => p.Name), 0, _ => { }), 210));
        G.Flow(profiles, G.Button("Assign to selected character", AssignProfile));
        G.Add(body, profiles);
        G.Add(body, Hint("Select a client above, choose a ship profile, then assign it. Profiles override default thresholds."));

        G.Add(body, G.Heading("Tank threshold alerts (external feed or optional log estimate)"));
        var tank = G.Wrap();
        G.Flow(tank, _hpBarsBox = G.Check("Show HP bars on previews", _settings.ShowHpBars, _ => { }));
        G.Flow(tank, _hpPercentBox = G.Check("Show HP percentages", _settings.ShowHpPercentages, _ => { }));
        G.Flow(tank, _estimateBox = G.Check("Enable approximate log HP tracking", _settings.LogTankEstimationEnabled, _ => { }));
        G.Flow(tank, _visualWarningsBox = G.Check("Visual flashing", _settings.VisualWarningsEnabled, _ => { }));
        G.Flow(tank, _audioWarningsBox = G.Check("Audio warnings", _settings.AudioWarningsEnabled, _ => { }, "Pick the sound on the Sounds tab."));
        G.Add(body, tank);
        G.Add(body, Hint($"HP strip under each preview: FEED = external JSON ({_tank.DirectoryPath}), EST = log estimate, HP? = no data"));
        var thresholds = G.HBox(6);
        G.Add(thresholds, G.Label("Shield %", wrap: false)); G.Add(thresholds, _shieldBox = G.Entry(_settings.ShieldThreshold.ToString(), 4));
        G.Add(thresholds, G.Margin(G.Label("Armor %", wrap: false), 14, 0, 0, 0)); G.Add(thresholds, _armorBox = G.Entry(_settings.ArmorThreshold.ToString(), 4));
        G.Add(thresholds, G.Margin(G.Label("Hull %", wrap: false), 14, 0, 0, 0)); G.Add(thresholds, _hullBox = G.Entry(_settings.HullThreshold.ToString(), 4));
        G.Add(body, G.Margin(thresholds, 3, 4, 3, 4));
        var estimate = G.Wrap();
        G.Flow(estimate, G.Button("Show estimated HP", ShowEstimate));
        G.Flow(estimate, G.Button("Reset estimate to full", ResetEstimate));
        G.Add(body, estimate);
        G.Add(body, _estimateStatus = Warn(""));
        var tests = G.Wrap();
        G.Flow(tests, G.Button("Test shield", () => Test(TankAlert.Shield)));
        G.Flow(tests, G.Button("Test armor", () => Test(TankAlert.Armor)));
        G.Flow(tests, G.Button("Test hull", () => Test(TankAlert.Hull)));
        G.Flow(tests, G.Button("Clear test", () => Test(TankAlert.None)));
        G.Flow(tests, G.Button("Test combat alerts", TestRings));
        G.Add(body, tests);
        var apply = G.Wrap();
        G.Flow(apply, G.Button("Apply and save settings", Apply));
        G.Flow(apply, G.Button("Reset saved positions", () => { _settings.Positions.Clear(); Arrange(); }));
        G.Add(body, apply);
        G.Add(body, Warn("Log-based HP is an APPROXIMATION, not real tank telemetry. It assumes full HP at first event and applies logged incoming damage shield to armor to hull; incoming remote shield/armor/hull reps are added. Passive regen, unlogged repairs, resist effects, missing events and starting damage make estimates unreliable. External JSON status remains supported."));
        G.Add(body, Warn("Combat alerts glow softly around the inside edge of the preview: red = incoming damage, yellow = scram/point, purple = web, orange = neut/nos, cyan = ECM. Each new log line restarts the flash (three quick flashes, then a slow pulse) and keeps it lit 15 s (damage 4 s); when several apply they stack inward. A small label with an icon names each EWAR effect. EVE does not write webs, damps, paints or tracking disruption to its game logs, so the web glow only shows from the test button."));
        G.Add(body, _hotkeyStatus = G.Label("", "hint"));
        G.Add(body, Hint("Click a preview to switch to its client; drag a preview to move it. Switch hotkeys are set up on the Hotkeys tab."));
        return page;
    }
}
