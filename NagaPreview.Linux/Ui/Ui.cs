using System.Runtime.InteropServices;
using NagaPreview.Linux.Native;

namespace NagaPreview.Linux.Ui;

// A thin layer over GTK 3 for the settings window: builders for the widgets it uses and C# callbacks for their
// signals. Callbacks don't fire while the program itself sets a value (Set* methods), like WPF's Click handlers.
internal static unsafe class G
{
    private static readonly Dictionary<nint, Delegate> Handlers = new();
    private static readonly Dictionary<nint, List<nint>> ByWidget = new();
    private static readonly HashSet<nint> Quiet = new();
    private static nint _nextId = 1;

    [DllImport("libc", EntryPoint = "setenv")] private static extern int SetEnv(string name, string value, int overwrite);

    public static bool Init()
    {
        // Naga Preview has its own dark navy / teal look on every desktop (as on Windows), so start from the dark
        // Adwaita theme unless the user asked for a theme explicitly.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GTK_THEME"))) SetEnv("GTK_THEME", "Adwaita:dark", 0);
        // The settings window runs through X11 too (XWayland on Wayland desktops), like the previews and EVE itself:
        // the switch hotkeys and the key recorder then work while it has focus.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GDK_BACKEND"))) SetEnv("GDK_BACKEND", "x11", 0);
        if (Gtk.gtk_init_check(0, 0) == 0) return false;
        var provider = Gtk.gtk_css_provider_new();
        Gtk.gtk_css_provider_load_from_data(provider, Stylesheet, -1, 0);
        Gtk.gtk_style_context_add_provider_for_screen(Gtk.gdk_screen_get_default(), provider, 800);
        return true;
    }

    private const string Stylesheet = @"
window, dialog, scrolledwindow, viewport, notebook > stack { background-color: #0E1528; color: #EAF2FA; }
notebook > header { background-color: #0E1528; border-color: #1E6F77; }
notebook > header > tabs > tab { background-color: #15213F; border: 1px solid #1E6F77; border-bottom: none; border-radius: 4px 4px 0 0; padding: 5px 12px; margin-right: 3px; color: #EAF2FA; min-height: 0; }
notebook > header > tabs > tab:checked { background-color: #0F5C63; }
button { background-image: none; background-color: #0F5C63; color: #FFFFFF; border: 1px solid #1E6F77; border-radius: 4px; padding: 4px 10px; box-shadow: none; text-shadow: none; -gtk-icon-shadow: none; min-height: 0; }
button:hover { background-color: #157781; }
button:disabled { background-color: #17283A; color: #5E7286; }
button.small { padding: 1px 7px; }
button.chip { padding: 1px 6px; background-color: #15213F; }
entry { background-color: #15213F; background-image: none; color: #EAF2FA; border: 1px solid #1E6F77; border-radius: 3px; min-height: 0; padding: 3px 5px; box-shadow: none; }
entry.capture { background-color: #0B1830; }
entry.capture:focus { background-color: #11384A; border-color: #3FE0C8; }
list, list row { background-color: #15213F; color: #FFFFFF; }
list row:selected, list row:selected label { background-color: #0F5C63; color: #FFFFFF; }
checkbutton, checkbutton label { color: #EAF2FA; }
scale trough { background-color: #15213F; min-height: 6px; }
scale highlight { background-color: #3FE0C8; }
label.hint { color: #A7B6C6; }
label.warn { color: #E5B67B; }
label.status { color: #3FE0C8; }
label.heading, checkbutton.heading label { font-weight: bold; }
label.title { color: #3FE0C8; font-size: 20pt; font-weight: bold; }
label.subtitle { color: #A7B6C6; }
label.small { font-size: 9pt; }
label.ok { color: #90EE90; }
label.bad { color: #FFA500; }
label.handle { font-size: 16pt; color: #A7B6C6; }
label.number { font-size: 13pt; font-weight: bold; }
.card { background-color: #15213F; border: 1px solid #1E6F77; border-radius: 4px; padding: 6px 8px; }
.drop-above { border-top: 3px solid #3FE0C8; }
.drop-below { border-bottom: 3px solid #3FE0C8; }
menu, .menu, popover { background-color: #15213F; color: #EAF2FA; }
menuitem:hover { background-color: #0F5C63; }
tooltip { background-color: #15213F; color: #EAF2FA; }
separator { background-color: #1E6F77; }
";

    // ---------- signals ----------

    private static void Connect(nint widget, string signal, Delegate handler, nint trampoline)
    {
        var id = _nextId++;
        Handlers[id] = handler;
        if (!ByWidget.TryGetValue(widget, out var ids))
        {
            ByWidget[widget] = ids = new List<nint>();
            // G_CONNECT_AFTER: the widget's own "destroy" handlers run first, then its callbacks are forgotten.
            Gtk.g_signal_connect_data(widget, "destroy", (nint)(delegate* unmanaged<nint, nint, void>)&OnDestroy, 0, 0, 1);
        }
        ids.Add(id);
        Gtk.g_signal_connect_data(widget, signal, trampoline, id, 0, 0);
    }

    public static void On(nint widget, string signal, Action handler) =>
        Connect(widget, signal, handler, (nint)(delegate* unmanaged<nint, nint, void>)&Void2);

    public static void On(nint widget, string signal, Action<nint> handler) =>
        Connect(widget, signal, handler, (nint)(delegate* unmanaged<nint, nint, nint, void>)&Void3);

    // Event signals (key-press-event, button-press-event, focus-out-event...): return true to stop the event.
    public static void OnEvent(nint widget, string signal, Func<nint, bool> handler) =>
        Connect(widget, signal, handler, (nint)(delegate* unmanaged<nint, nint, nint, int>)&Bool3);

    public static void OnDraw(nint widget, Action<nint, int, int> draw) =>
        OnEvent(widget, "draw", cr => { draw(cr, Gtk.gtk_widget_get_allocated_width(widget), Gtk.gtk_widget_get_allocated_height(widget)); return false; });

    [UnmanagedCallersOnly]
    private static void Void2(nint widget, nint id)
    {
        if (Quiet.Contains(widget) || Handlers.GetValueOrDefault(id) is not Action a) return;
        Run(a);
    }

    [UnmanagedCallersOnly]
    private static void Void3(nint widget, nint arg, nint id)
    {
        if (Quiet.Contains(widget) || Handlers.GetValueOrDefault(id) is not Action<nint> a) return;
        Run(() => a(arg));
    }

    [UnmanagedCallersOnly]
    private static int Bool3(nint widget, nint ev, nint id)
    {
        if (Handlers.GetValueOrDefault(id) is not Func<nint, bool> f) return 0;
        bool result = false;
        Run(() => result = f(ev));
        return result ? 1 : 0;
    }

    [UnmanagedCallersOnly]
    private static void OnDestroy(nint widget, nint _)
    {
        if (!ByWidget.Remove(widget, out var ids)) return;
        foreach (var id in ids) Handlers.Remove(id);
    }

    private static void Run(Action a)
    {
        try { a(); }
        catch (Exception e) when (!NagaPreview.Services.CrashLog.IsFatal(e)) { Platform.Loop.Report("settings window", e); }
    }

    private static void Quietly(nint widget, Action set)
    {
        Quiet.Add(widget);
        try { set(); } finally { Quiet.Remove(widget); }
    }

    // ---------- layout ----------

    public static nint VBox(int spacing = 2) => Gtk.gtk_box_new(Gtk.OrientationVertical, spacing);
    public static nint HBox(int spacing = 4) => Gtk.gtk_box_new(Gtk.OrientationHorizontal, spacing);

    // Like WPF's WrapPanel: children flow onto the next line when the window is narrow.
    public static nint Wrap(int spacing = 4)
    {
        var box = Gtk.gtk_flow_box_new();
        Gtk.gtk_flow_box_set_selection_mode(box, Gtk.SelectionNone);
        Gtk.gtk_flow_box_set_homogeneous(box, 0);
        Gtk.gtk_flow_box_set_max_children_per_line(box, 30);
        Gtk.gtk_flow_box_set_column_spacing(box, (uint)spacing);
        Gtk.gtk_flow_box_set_row_spacing(box, 2);
        Gtk.gtk_widget_set_valign(box, Gtk.AlignStart);
        return box;
    }

    public static nint Add(nint container, nint child, bool expand = false)
    {
        Gtk.gtk_box_pack_start(container, child, expand ? 1 : 0, expand ? 1 : 0, 0);
        return child;
    }

    public static nint Flow(nint flow, nint child)
    {
        Gtk.gtk_flow_box_insert(flow, child, -1);
        return child;
    }

    public static nint Put(nint container, nint child)
    {
        Gtk.gtk_container_add(container, child);
        return child;
    }

    public static void Clear(nint container)
    {
        var list = Gtk.gtk_container_get_children(container);
        for (var node = list; node != 0; node = ((Gtk.GList*)node)->next) Gtk.gtk_widget_destroy(((Gtk.GList*)node)->data);
        Gtk.g_list_free(list);
    }

    public static List<nint> Children(nint container)
    {
        var result = new List<nint>();
        var list = Gtk.gtk_container_get_children(container);
        for (var node = list; node != 0; node = ((Gtk.GList*)node)->next) result.Add(((Gtk.GList*)node)->data);
        Gtk.g_list_free(list);
        return result;
    }

    public static nint Scrolled(nint child)
    {
        var sw = Gtk.gtk_scrolled_window_new(0, 0);
        Gtk.gtk_scrolled_window_set_policy(sw, Gtk.PolicyNever, Gtk.PolicyAutomatic);
        Gtk.gtk_container_add(sw, child);
        return sw;
    }

    public static nint Card(nint child)
    {
        var box = VBox();
        Css(box, "card");
        Add(box, child, true);
        return box;
    }

    public static nint Margin(nint w, int left, int top, int right, int bottom)
    {
        Gtk.gtk_widget_set_margin_start(w, left); Gtk.gtk_widget_set_margin_top(w, top);
        Gtk.gtk_widget_set_margin_end(w, right); Gtk.gtk_widget_set_margin_bottom(w, bottom);
        return w;
    }

    public static nint Css(nint w, string cls)
    {
        Gtk.gtk_style_context_add_class(Gtk.gtk_widget_get_style_context(w), cls);
        return w;
    }

    public static void Uncss(nint w, string cls) => Gtk.gtk_style_context_remove_class(Gtk.gtk_widget_get_style_context(w), cls);

    public static nint Tip(nint w, string text) { Gtk.gtk_widget_set_tooltip_text(w, text); return w; }
    public static void Enabled(nint w, bool on) => Gtk.gtk_widget_set_sensitive(w, on ? 1 : 0);

    public static void Visible(nint w, bool on)
    {
        Gtk.gtk_widget_set_no_show_all(w, on ? 0 : 1);
        if (on) Gtk.gtk_widget_show_all(w); else Gtk.gtk_widget_hide(w);
    }

    public static nint Width(nint w, int width) { Gtk.gtk_widget_set_size_request(w, width, -1); return w; }

    // ---------- widgets ----------

    public static nint Label(string text, string? css = null, bool wrap = true)
    {
        var label = Gtk.gtk_label_new(text);
        Gtk.gtk_label_set_xalign(label, 0);
        if (wrap) { Gtk.gtk_label_set_line_wrap(label, 1); Gtk.gtk_label_set_max_width_chars(label, 90); }
        if (css != null) foreach (var c in css.Split(' ', StringSplitOptions.RemoveEmptyEntries)) Css(label, c);
        return label;
    }

    public static nint Heading(string text, int top = 10) => Margin(Label(text, "heading", wrap: false), 3, top, 3, 3);
    public static void Text(nint label, string text) => Gtk.gtk_label_set_text(label, text);
    public static void Markup(nint label, string markup) => Gtk.gtk_label_set_markup(label, markup);

    public static nint Button(string text, Action click, string? tip = null, bool small = false)
    {
        var button = Gtk.gtk_button_new_with_label(text);
        if (small) Css(button, "small");
        if (tip != null) Tip(button, tip);
        On(button, "clicked", click);
        return button;
    }

    public static nint Check(string text, bool active, Action<bool> toggled, string? tip = null)
    {
        var check = Gtk.gtk_check_button_new_with_label(text);
        Gtk.gtk_toggle_button_set_active(check, active ? 1 : 0);
        On(check, "toggled", () => toggled(Gtk.gtk_toggle_button_get_active(check) != 0));
        if (tip != null) Tip(check, tip);
        return check;
    }

    public static bool IsChecked(nint check) => Gtk.gtk_toggle_button_get_active(check) != 0;
    public static void SetChecked(nint check, bool on) => Quietly(check, () => Gtk.gtk_toggle_button_set_active(check, on ? 1 : 0));

    // A text box. commit = Enter or leaving the box; changed = every edit.
    public static nint Entry(string text, int chars, Action<string>? commit = null, Action<string>? changed = null, int maxLength = 0)
    {
        var entry = Gtk.gtk_entry_new();
        Gtk.gtk_entry_set_text(entry, text);
        Gtk.gtk_entry_set_width_chars(entry, chars);
        if (maxLength > 0) Gtk.gtk_entry_set_max_length(entry, maxLength);
        if (commit != null)
        {
            On(entry, "activate", () => commit(EntryText(entry)));
            OnEvent(entry, "focus-out-event", _ => { commit(EntryText(entry)); return false; });
        }
        if (changed != null) On(entry, "changed", () => changed(EntryText(entry)));
        return entry;
    }

    public static string EntryText(nint entry) => Gtk.Str(Gtk.gtk_entry_get_text(entry));
    public static void SetEntry(nint entry, string text) => Quietly(entry, () => Gtk.gtk_entry_set_text(entry, text));

    public static nint Combo(IEnumerable<string> items, int selected, Action<int> changed)
    {
        var combo = Gtk.gtk_combo_box_text_new();
        foreach (var item in items) Gtk.gtk_combo_box_text_append_text(combo, item);
        Gtk.gtk_combo_box_set_active(combo, selected);
        On(combo, "changed", () => changed(Gtk.gtk_combo_box_get_active(combo)));
        return combo;
    }

    public static void SetComboItems(nint combo, IEnumerable<string> items, int selected) => Quietly(combo, () =>
    {
        Gtk.gtk_combo_box_text_remove_all(combo);
        foreach (var item in items) Gtk.gtk_combo_box_text_append_text(combo, item);
        Gtk.gtk_combo_box_set_active(combo, selected);
    });

    public static void SetCombo(nint combo, int index) => Quietly(combo, () => Gtk.gtk_combo_box_set_active(combo, index));
    public static int ComboIndex(nint combo) => Gtk.gtk_combo_box_get_active(combo);

    // A combo box you can also type into; returns (combo, its text entry).
    public static (nint Combo, nint Entry) EditableCombo(IEnumerable<string> items, string text, Action<string> changed)
    {
        var combo = Gtk.gtk_combo_box_text_new_with_entry();
        foreach (var item in items) Gtk.gtk_combo_box_text_append_text(combo, item);
        var entry = Gtk.gtk_bin_get_child(combo);
        Gtk.gtk_entry_set_text(entry, text);
        On(entry, "changed", () => changed(EntryText(entry)));
        return (combo, entry);
    }

    public static nint Slider(double min, double max, double step, double value, int width, Action<double> changed)
    {
        var scale = Gtk.gtk_scale_new_with_range(Gtk.OrientationHorizontal, min, max, step);
        Gtk.gtk_scale_set_digits(scale, 0);
        Gtk.gtk_scale_set_draw_value(scale, 0);
        Gtk.gtk_range_set_value(scale, value);
        Gtk.gtk_widget_set_size_request(scale, width, -1);
        On(scale, "value-changed", () =>
        {
            double v = Math.Round(Gtk.gtk_range_get_value(scale) / step) * step;
            changed(v);
        });
        return scale;
    }

    public static double SliderValue(nint scale) => Gtk.gtk_range_get_value(scale);
    public static void SetSlider(nint scale, double value) => Quietly(scale, () => Gtk.gtk_range_set_value(scale, value));

    // A list of text rows. selected(index) on selection; activated(index) on double-click / Enter.
    public static nint List(Action<int>? selected, Action<int>? activated, bool multiple = false)
    {
        var list = Gtk.gtk_list_box_new();
        Gtk.gtk_list_box_set_selection_mode(list, multiple ? Gtk.SelectionMultiple : Gtk.SelectionSingle);
        Gtk.gtk_list_box_set_activate_on_single_click(list, 0);
        if (selected != null) On(list, "row-selected", row => selected(row == 0 ? -1 : Gtk.gtk_list_box_row_get_index(row)));
        if (activated != null) On(list, "row-activated", row => activated(row == 0 ? -1 : Gtk.gtk_list_box_row_get_index(row)));
        return list;
    }

    public static void SetListItems(nint list, IReadOnlyList<string> items, int selected) => Quietly(list, () =>
    {
        Clear(list);
        foreach (var item in items) Gtk.gtk_list_box_insert(list, Margin(Label(item, wrap: false), 6, 3, 6, 3), -1);
        Gtk.gtk_widget_show_all(list);
        if (selected >= 0 && Gtk.gtk_list_box_get_row_at_index(list, selected) is var row && row != 0) Gtk.gtk_list_box_select_row(list, row);
        else Gtk.gtk_list_box_unselect_all(list);
    });

    public static List<int> SelectedRows(nint list)
    {
        var result = new List<int>();
        var rows = Gtk.gtk_list_box_get_selected_rows(list);
        for (var node = rows; node != 0; node = ((Gtk.GList*)node)->next) result.Add(Gtk.gtk_list_box_row_get_index(((Gtk.GList*)node)->data));
        Gtk.g_list_free(rows);
        result.Sort();
        return result;
    }

    // Square drawing area (module icon swatches).
    public static nint Canvas(int width, int height, Action<nint, int, int> draw)
    {
        var area = Gtk.gtk_drawing_area_new();
        Gtk.gtk_widget_set_size_request(area, width, height);
        Gtk.gtk_widget_set_valign(area, Gtk.AlignCenter);
        OnDraw(area, draw);
        return area;
    }

    // A colour swatch made of a label with a background (Pango markup).
    public static nint Swatch(string hex)
    {
        var label = Gtk.gtk_label_new(null);
        SetSwatch(label, hex);
        return label;
    }

    public static void SetSwatch(nint label, string hex) =>
        Gtk.gtk_label_set_markup(label, $"<span background=\"{hex}\" foreground=\"{hex}\">\u2588\u2588\u2588</span>");

    // ---------- dialogs ----------

    public static void Info(nint parent, string text, string title = "Naga Preview") => Message(parent, text, Gtk.MessageInfo, Gtk.ButtonsOk);

    public static bool Confirm(nint parent, string text) => Message(parent, text, Gtk.MessageQuestion, Gtk.ButtonsOkCancel) == Gtk.ResponseOk;

    private static int Message(nint parent, string text, int type, int buttons)
    {
        var dialog = Gtk.gtk_message_dialog_new(parent, Gtk.DialogModal | Gtk.DialogDestroyWithParent, type, buttons, 0);
        Gtk.gtk_message_dialog_set_markup(dialog, Drawing.Draw.Escape(text));
        int response = Gtk.gtk_dialog_run(dialog);
        Gtk.gtk_widget_destroy(dialog);
        return response;
    }

    public static string? PickFile(nint parent, string title, string filterName, IEnumerable<string> patterns)
    {
        var dialog = Gtk.gtk_file_chooser_native_new(title, parent, Gtk.FileChooserOpen, "_Open", "_Cancel");
        var filter = Gtk.gtk_file_filter_new();
        Gtk.gtk_file_filter_set_name(filter, filterName);
        foreach (var p in patterns) { Gtk.gtk_file_filter_add_pattern(filter, p); Gtk.gtk_file_filter_add_pattern(filter, p.ToUpperInvariant()); }
        Gtk.gtk_file_chooser_add_filter(dialog, filter);
        var all = Gtk.gtk_file_filter_new();
        Gtk.gtk_file_filter_set_name(all, "All files");
        Gtk.gtk_file_filter_add_pattern(all, "*");
        Gtk.gtk_file_chooser_add_filter(dialog, all);
        return RunChooser(dialog);
    }

    public static string? PickFolder(nint parent, string title, string? start = null)
    {
        var dialog = Gtk.gtk_file_chooser_native_new(title, parent, Gtk.FileChooserSelectFolder, "_Select", "_Cancel");
        if (start != null && Directory.Exists(start)) Gtk.gtk_file_chooser_set_current_folder(dialog, start);
        return RunChooser(dialog);
    }

    // Folder picker for EVE's logs. Shows hidden folders (Wine / Proton prefixes sit under ~/.steam, ~/.local/share and
    // other dot-folders that GTK hides by default), lists the given folders as shortcuts in the sidebar, and allows
    // several folders at once. Desktop portals may ignore the shortcuts and hidden setting; typing a path still works.
    public static List<string> PickFolders(nint parent, string title, string? start, IEnumerable<string> shortcuts)
    {
        var dialog = Gtk.gtk_file_chooser_native_new(title, parent, Gtk.FileChooserSelectFolder, "_Add", "_Cancel");
        Gtk.gtk_file_chooser_set_show_hidden(dialog, 1);
        Gtk.gtk_file_chooser_set_select_multiple(dialog, 1);
        foreach (var folder in shortcuts.Where(Directory.Exists).Distinct(StringComparer.Ordinal).Take(12))
            Gtk.gtk_file_chooser_add_shortcut_folder(dialog, folder, 0);
        if (start != null && Directory.Exists(start)) Gtk.gtk_file_chooser_set_current_folder(dialog, start);
        var result = new List<string>();
        if (Gtk.gtk_native_dialog_run(dialog) == Gtk.ResponseAccept)
        {
            var list = Gtk.gtk_file_chooser_get_filenames(dialog);
            for (var node = list; node != 0; node = Marshal.ReadIntPtr(node, IntPtr.Size))
            {
                var name = Marshal.ReadIntPtr(node);
                if (Gtk.Str(name) is { Length: > 0 } path) result.Add(path);
                Gtk.g_free(name);
            }
            if (list != 0) Gtk.g_slist_free(list);
        }
        Gtk.g_object_unref(dialog);
        return result;
    }

    private static string? RunChooser(nint dialog)
    {
        string? result = null;
        if (Gtk.gtk_native_dialog_run(dialog) == Gtk.ResponseAccept)
        {
            var name = Gtk.gtk_file_chooser_get_filename(dialog);
            result = Gtk.Str(name);
            Gtk.g_free(name);
        }
        Gtk.g_object_unref(dialog);
        return string.IsNullOrEmpty(result) ? null : result;
    }
}
