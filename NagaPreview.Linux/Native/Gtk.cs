using System.Runtime.InteropServices;

namespace NagaPreview.Linux.Native;

// GLib, GObject, GDK and GTK 3: only what the settings window uses.
internal static unsafe class Gtk
{
    private const string Lib = "libgtk-3.so.0";
    private const string Gdk = "libgdk-3.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string Pixbuf = "libgdk_pixbuf-2.0.so.0";

    public const int OrientationHorizontal = 0, OrientationVertical = 1;
    public const int AlignFill = 0, AlignStart = 1, AlignEnd = 2, AlignCenter = 3;
    public const int PolicyAutomatic = 1, PolicyNever = 2;
    public const int SelectionNone = 0, SelectionSingle = 1, SelectionMultiple = 3;
    public const int ResponseAccept = -3, ResponseOk = -5, ResponseCancel = -6, ResponseYes = -8;
    public const int MessageInfo = 0, MessageWarning = 1, MessageQuestion = 2, MessageError = 3;
    public const int ButtonsOk = 1, ButtonsOkCancel = 5;
    public const int DialogModal = 1, DialogDestroyWithParent = 2;
    public const int FileChooserOpen = 0, FileChooserSelectFolder = 2;
    public const int WinPosCenterOnParent = 4;
    public const int EllipsizeEnd = 3;
    public const int ButtonPressMask = 1 << 8, ButtonReleaseMask = 1 << 9, PointerMotionMask = 1 << 2, Button1MotionMask = 1 << 5,
        KeyPressMask = 1 << 10, FocusChangeMask = 1 << 14;
    public const uint ShiftMask = 1, ControlMask = 4, Mod1Mask = 8, Mod4Mask = 64, SuperMask = 1 << 26;

    [StructLayout(LayoutKind.Sequential)] public struct GList { public nint data, next, prev; }

    [StructLayout(LayoutKind.Explicit)]
    public struct GdkEventButton
    {
        [FieldOffset(0)] public int type;
        [FieldOffset(24)] public double x;
        [FieldOffset(32)] public double y;
        [FieldOffset(48)] public uint state;
        [FieldOffset(52)] public uint button;
        [FieldOffset(64)] public double x_root;
        [FieldOffset(72)] public double y_root;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct GdkEventKey
    {
        [FieldOffset(0)] public int type;
        [FieldOffset(24)] public uint state;
        [FieldOffset(28)] public uint keyval;
        [FieldOffset(48)] public ushort hardware_keycode;
        [FieldOffset(50)] public byte group;
    }

    // GLib main loop
    [DllImport(GLib)] public static extern uint g_timeout_add(uint interval, delegate* unmanaged<nint, int> function, nint data);
    [DllImport(GLib)] public static extern uint g_idle_add(delegate* unmanaged<nint, int> function, nint data);
    [DllImport(GLib)] public static extern int g_source_remove(uint id);
    [DllImport(GLib)] public static extern uint g_unix_fd_add(int fd, int condition, delegate* unmanaged<int, int, nint, int> function, nint data);
    [DllImport(GLib)] public static extern void g_free(nint memory);
    [DllImport(GLib)] public static extern void g_list_free(nint list);
    [DllImport(GLib)] public static extern void g_slist_free(nint list);

    // GObject
    [DllImport(GObject)] public static extern ulong g_signal_connect_data(nint instance, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal,
        nint handler, nint data, nint destroyData, int flags);
    [DllImport(GObject)] public static extern void g_object_unref(nint obj);

    // GDK
    [DllImport(Gdk)] public static extern nint gdk_screen_get_default();
    [DllImport(Gdk)] public static extern nint gdk_display_get_default();
    [DllImport(Gdk)] public static extern uint gdk_keyval_to_lower(uint keyval);
    [DllImport(Gdk)] public static extern nint gdk_keymap_get_for_display(nint display);
    [DllImport(Gdk)] public static extern int gdk_keymap_translate_keyboard_state(nint keymap, uint hardwareKeycode, uint state, int group,
        out uint keyval, out int effectiveGroup, out int level, out uint consumed);
    [DllImport(Pixbuf)] public static extern nint gdk_pixbuf_new_from_file_at_scale([MarshalAs(UnmanagedType.LPUTF8Str)] string file, int width, int height, int preserveAspect, nint error);

    // GTK basics
    [DllImport(Lib)] public static extern int gtk_init_check(nint argc, nint argv);
    [DllImport(Lib)] public static extern void gtk_main();
    [DllImport(Lib)] public static extern void gtk_main_quit();
    [DllImport(Lib)] public static extern nint gtk_css_provider_new();
    [DllImport(Lib)] public static extern int gtk_css_provider_load_from_data(nint provider, [MarshalAs(UnmanagedType.LPUTF8Str)] string data, nint length, nint error);
    [DllImport(Lib)] public static extern void gtk_style_context_add_provider_for_screen(nint screen, nint provider, uint priority);
    [DllImport(Lib)] public static extern nint gtk_widget_get_style_context(nint widget);
    [DllImport(Lib)] public static extern void gtk_style_context_add_class(nint context, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern void gtk_style_context_remove_class(nint context, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    // Windows
    [DllImport(Lib)] public static extern nint gtk_window_new(int type);
    [DllImport(Lib)] public static extern void gtk_window_set_title(nint window, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);
    [DllImport(Lib)] public static extern void gtk_window_set_default_size(nint window, int width, int height);
    [DllImport(Lib)] public static extern int gtk_window_set_default_icon_from_file([MarshalAs(UnmanagedType.LPUTF8Str)] string file, nint error);
    [DllImport(Lib)] public static extern void gtk_window_set_transient_for(nint window, nint parent);
    [DllImport(Lib)] public static extern void gtk_window_set_modal(nint window, int modal);
    [DllImport(Lib)] public static extern void gtk_window_set_position(nint window, int position);
    [DllImport(Lib)] public static extern void gtk_window_present(nint window);
    [DllImport(Lib)] public static extern void gtk_window_set_focus(nint window, nint focus);
    [DllImport(Lib)] public static extern void gtk_window_set_wmclass(nint window, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string cls);
    [DllImport(Lib)] public static extern void gtk_window_close(nint window);

    // Widgets
    [DllImport(Lib)] public static extern void gtk_widget_show_all(nint widget);
    [DllImport(Lib)] public static extern void gtk_widget_show(nint widget);
    [DllImport(Lib)] public static extern void gtk_widget_hide(nint widget);
    [DllImport(Lib)] public static extern void gtk_widget_destroy(nint widget);
    [DllImport(Lib)] public static extern void gtk_widget_set_no_show_all(nint widget, int value);
    [DllImport(Lib)] public static extern void gtk_widget_set_sensitive(nint widget, int sensitive);
    [DllImport(Lib)] public static extern void gtk_widget_set_visible(nint widget, int visible);
    [DllImport(Lib)] public static extern void gtk_widget_set_tooltip_text(nint widget, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Lib)] public static extern void gtk_widget_set_size_request(nint widget, int width, int height);
    [DllImport(Lib)] public static extern void gtk_widget_set_margin_start(nint widget, int margin);
    [DllImport(Lib)] public static extern void gtk_widget_set_margin_end(nint widget, int margin);
    [DllImport(Lib)] public static extern void gtk_widget_set_margin_top(nint widget, int margin);
    [DllImport(Lib)] public static extern void gtk_widget_set_margin_bottom(nint widget, int margin);
    [DllImport(Lib)] public static extern void gtk_widget_set_halign(nint widget, int align);
    [DllImport(Lib)] public static extern void gtk_widget_set_valign(nint widget, int align);
    [DllImport(Lib)] public static extern void gtk_widget_set_hexpand(nint widget, int expand);
    [DllImport(Lib)] public static extern void gtk_widget_set_vexpand(nint widget, int expand);
    [DllImport(Lib)] public static extern void gtk_widget_add_events(nint widget, int events);
    [DllImport(Lib)] public static extern void gtk_widget_queue_draw(nint widget);
    [DllImport(Lib)] public static extern int gtk_widget_get_allocated_width(nint widget);
    [DllImport(Lib)] public static extern int gtk_widget_get_allocated_height(nint widget);
    [DllImport(Lib)] public static extern int gtk_widget_translate_coordinates(nint src, nint dst, int x, int y, out int dx, out int dy);
    [DllImport(Lib)] public static extern void gtk_widget_set_can_focus(nint widget, int value);
    [DllImport(Lib)] public static extern void gtk_widget_grab_focus(nint widget);
    [DllImport(Lib)] public static extern nint gtk_widget_get_toplevel(nint widget);
    [DllImport(Lib)] public static extern int gtk_widget_get_visible(nint widget);

    // Containers
    [DllImport(Lib)] public static extern nint gtk_box_new(int orientation, int spacing);
    [DllImport(Lib)] public static extern void gtk_box_pack_start(nint box, nint child, int expand, int fill, uint padding);
    [DllImport(Lib)] public static extern void gtk_box_pack_end(nint box, nint child, int expand, int fill, uint padding);
    [DllImport(Lib)] public static extern void gtk_container_add(nint container, nint child);
    [DllImport(Lib)] public static extern nint gtk_container_get_children(nint container);
    [DllImport(Lib)] public static extern nint gtk_flow_box_new();
    [DllImport(Lib)] public static extern void gtk_flow_box_set_selection_mode(nint box, int mode);
    [DllImport(Lib)] public static extern void gtk_flow_box_set_homogeneous(nint box, int homogeneous);
    [DllImport(Lib)] public static extern void gtk_flow_box_set_max_children_per_line(nint box, uint count);
    [DllImport(Lib)] public static extern void gtk_flow_box_set_column_spacing(nint box, uint spacing);
    [DllImport(Lib)] public static extern void gtk_flow_box_set_row_spacing(nint box, uint spacing);
    [DllImport(Lib)] public static extern void gtk_flow_box_insert(nint box, nint child, int position);
    [DllImport(Lib)] public static extern nint gtk_scrolled_window_new(nint h, nint v);
    [DllImport(Lib)] public static extern void gtk_scrolled_window_set_policy(nint window, int h, int v);
    [DllImport(Lib)] public static extern nint gtk_notebook_new();
    [DllImport(Lib)] public static extern int gtk_notebook_append_page(nint notebook, nint child, nint label);
    [DllImport(Lib)] public static extern void gtk_notebook_set_scrollable(nint notebook, int scrollable);
    [DllImport(Lib)] public static extern nint gtk_overlay_new();
    [DllImport(Lib)] public static extern void gtk_overlay_add_overlay(nint overlay, nint widget);
    [DllImport(Lib)] public static extern void gtk_overlay_set_overlay_pass_through(nint overlay, nint widget, int pass);
    [DllImport(Lib)] public static extern nint gtk_event_box_new();
    [DllImport(Lib)] public static extern nint gtk_separator_new(int orientation);
    [DllImport(Lib)] public static extern nint gtk_drawing_area_new();

    // Labels, images
    [DllImport(Lib)] public static extern nint gtk_label_new([MarshalAs(UnmanagedType.LPUTF8Str)] string? text);
    [DllImport(Lib)] public static extern void gtk_label_set_text(nint label, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Lib)] public static extern void gtk_label_set_markup(nint label, [MarshalAs(UnmanagedType.LPUTF8Str)] string markup);
    [DllImport(Lib)] public static extern void gtk_label_set_line_wrap(nint label, int wrap);
    [DllImport(Lib)] public static extern void gtk_label_set_xalign(nint label, float x);
    [DllImport(Lib)] public static extern void gtk_label_set_ellipsize(nint label, int mode);
    [DllImport(Lib)] public static extern void gtk_label_set_max_width_chars(nint label, int chars);
    [DllImport(Lib)] public static extern void gtk_label_set_width_chars(nint label, int chars);
    [DllImport(Lib)] public static extern void gtk_label_set_selectable(nint label, int selectable);
    [DllImport(Lib)] public static extern nint gtk_image_new_from_pixbuf(nint pixbuf);

    // Buttons, checks
    [DllImport(Lib)] public static extern nint gtk_button_new_with_label([MarshalAs(UnmanagedType.LPUTF8Str)] string label);
    [DllImport(Lib)] public static extern void gtk_button_set_label(nint button, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);
    [DllImport(Lib)] public static extern nint gtk_check_button_new_with_label([MarshalAs(UnmanagedType.LPUTF8Str)] string label);
    [DllImport(Lib)] public static extern int gtk_toggle_button_get_active(nint button);
    [DllImport(Lib)] public static extern void gtk_toggle_button_set_active(nint button, int active);

    // Entries, combos, scales
    [DllImport(Lib)] public static extern nint gtk_entry_new();
    [DllImport(Lib)] public static extern nint gtk_entry_get_text(nint entry);
    [DllImport(Lib)] public static extern void gtk_entry_set_text(nint entry, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Lib)] public static extern void gtk_entry_set_width_chars(nint entry, int chars);
    [DllImport(Lib)] public static extern void gtk_entry_set_max_length(nint entry, int max);
    [DllImport(Lib)] public static extern void gtk_entry_set_placeholder_text(nint entry, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Lib)] public static extern void gtk_editable_set_editable(nint editable, int editable2);
    [DllImport(Lib)] public static extern nint gtk_combo_box_text_new();
    [DllImport(Lib)] public static extern nint gtk_combo_box_text_new_with_entry();
    [DllImport(Lib)] public static extern void gtk_combo_box_text_append_text(nint combo, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Lib)] public static extern void gtk_combo_box_text_remove_all(nint combo);
    [DllImport(Lib)] public static extern void gtk_combo_box_set_active(nint combo, int index);
    [DllImport(Lib)] public static extern int gtk_combo_box_get_active(nint combo);
    [DllImport(Lib)] public static extern nint gtk_bin_get_child(nint bin);
    [DllImport(Lib)] public static extern nint gtk_scale_new_with_range(int orientation, double min, double max, double step);
    [DllImport(Lib)] public static extern void gtk_scale_set_digits(nint scale, int digits);
    [DllImport(Lib)] public static extern void gtk_scale_set_draw_value(nint scale, int draw);
    [DllImport(Lib)] public static extern double gtk_range_get_value(nint range);
    [DllImport(Lib)] public static extern void gtk_range_set_value(nint range, double value);

    // List box
    [DllImport(Lib)] public static extern nint gtk_list_box_new();
    [DllImport(Lib)] public static extern void gtk_list_box_insert(nint box, nint child, int position);
    [DllImport(Lib)] public static extern void gtk_list_box_set_selection_mode(nint box, int mode);
    [DllImport(Lib)] public static extern void gtk_list_box_set_activate_on_single_click(nint box, int single);
    [DllImport(Lib)] public static extern void gtk_list_box_select_row(nint box, nint row);
    [DllImport(Lib)] public static extern void gtk_list_box_unselect_all(nint box);
    [DllImport(Lib)] public static extern nint gtk_list_box_get_row_at_index(nint box, int index);
    [DllImport(Lib)] public static extern nint gtk_list_box_get_selected_rows(nint box);
    [DllImport(Lib)] public static extern int gtk_list_box_row_get_index(nint row);

    // Dialogs
    [DllImport(Lib)] public static extern nint gtk_message_dialog_new(nint parent, int flags, int type, int buttons, nint format);
    [DllImport(Lib)] public static extern void gtk_message_dialog_set_markup(nint dialog, [MarshalAs(UnmanagedType.LPUTF8Str)] string markup);
    [DllImport(Lib)] public static extern int gtk_dialog_run(nint dialog);
    [DllImport(Lib)] public static extern nint gtk_file_chooser_native_new([MarshalAs(UnmanagedType.LPUTF8Str)] string title, nint parent, int action,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string accept, [MarshalAs(UnmanagedType.LPUTF8Str)] string cancel);
    [DllImport(Lib)] public static extern int gtk_native_dialog_run(nint dialog);
    [DllImport(Lib)] public static extern nint gtk_file_chooser_get_filename(nint chooser);
    [DllImport(Lib)] public static extern int gtk_file_chooser_set_current_folder(nint chooser, [MarshalAs(UnmanagedType.LPUTF8Str)] string folder);
    [DllImport(Lib)] public static extern void gtk_file_chooser_add_filter(nint chooser, nint filter);
    [DllImport(Lib)] public static extern void gtk_file_chooser_set_show_hidden(nint chooser, int show);
    [DllImport(Lib)] public static extern void gtk_file_chooser_set_select_multiple(nint chooser, int multiple);
    [DllImport(Lib)] public static extern nint gtk_file_chooser_get_filenames(nint chooser);   // GSList of char*
    [DllImport(Lib)] public static extern int gtk_file_chooser_add_shortcut_folder(nint chooser, [MarshalAs(UnmanagedType.LPUTF8Str)] string folder, nint error);
    [DllImport(Lib)] public static extern nint gtk_file_filter_new();
    [DllImport(Lib)] public static extern void gtk_file_filter_set_name(nint filter, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern void gtk_file_filter_add_pattern(nint filter, [MarshalAs(UnmanagedType.LPUTF8Str)] string pattern);

    public static string Str(nint utf8) => utf8 == 0 ? "" : Marshal.PtrToStringUTF8(utf8) ?? "";
}
