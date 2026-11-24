// Generates src/Helix/Interop/Linux/GtkAbi.g.cs: LibraryImport declarations and constants for the GLib, GTK and WebKitGTK
// functions the Linux host uses, from the GObject Introspection files of the installed development packages.
// Run on Linux:  dotnet run scripts/generate-gtk-abi.cs            (writes the file)
//                dotnet run scripts/generate-gtk-abi.cs -- --check (fails when the file is out of date)
// Needs libgtk-4-dev, libwebkitgtk-6.0-dev and gir1.2-glib-2.0-dev. Add functions and constants to the lists below.
#:property TargetFramework=net10.0
#:property ImplicitUsings=enable
#:property Nullable=enable
#:property PublishAot=false
using System.Text;
using System.Xml.Linq;

string[] functions =
[
    // GLib
    "g_free", "g_log_default_handler", "g_error_free", "g_error_new_literal", "g_quark_from_static_string", "g_idle_add", "g_timeout_add", "g_source_remove",
    "g_main_context_iteration", "g_main_context_pending", "g_main_context_wakeup", "g_set_prgname", "g_get_prgname",
    "g_bytes_new", "g_bytes_unref", "g_bytes_get_data", "g_slist_free",
    "g_variant_new_string", "g_variant_new_boolean", "g_variant_new_double", "g_variant_new_int32", "g_variant_new_uint32", "g_variant_new_int64",
    "g_variant_new_tuple", "g_variant_new_array", "g_variant_new_dict_entry", "g_variant_new_variant", "g_variant_new_strv",
    "g_variant_get_child_value", "g_variant_get_variant", "g_variant_get_uint32", "g_variant_get_int32", "g_variant_get_uint64", "g_variant_get_boolean",
    "g_variant_get_double", "g_variant_get_string", "g_variant_n_children", "g_variant_get_type_string", "g_variant_unref", "g_variant_ref_sink",
    "g_variant_type_new", "g_variant_type_free", "g_filename_to_uri", "g_filename_from_uri",
    // GObject
    "g_signal_connect_data", "g_signal_handler_disconnect", "g_object_ref", "g_object_unref", "g_object_set_property", "g_object_new_with_properties",
    "g_value_init", "g_value_unset", "g_value_set_boolean", "g_value_set_string", "g_value_set_object", "g_value_take_boxed", "g_value_get_boxed", "g_type_check_instance_is_a",
    // GIO
    "g_bus_get_sync", "g_dbus_connection_call_sync", "g_dbus_connection_call_with_unix_fd_list_sync", "g_dbus_connection_signal_subscribe",
    "g_dbus_connection_signal_unsubscribe", "g_dbus_connection_emit_signal", "g_unix_fd_list_get",
    "g_socket_listener_new", "g_socket_listener_add_address", "g_socket_listener_accept", "g_socket_listener_close", "g_inet_socket_address_new_from_string",
    "g_unix_socket_address_new", "g_socket_client_new", "g_socket_client_connect", "g_io_stream_get_input_stream", "g_io_stream_get_output_stream",
    "g_io_stream_close", "g_input_stream_read", "g_output_stream_write_all", "g_cancellable_new", "g_cancellable_cancel",
    "g_memory_input_stream_new_from_bytes", "g_memory_output_stream_new_resizable", "g_memory_output_stream_steal_as_bytes", "g_output_stream_splice", "g_output_stream_splice_async", "g_output_stream_splice_finish",
    "g_file_new_for_path", "g_file_read", "g_file_get_path", "g_file_trash", "g_app_info_launch_default_for_uri",
    "g_app_info_set_as_default_for_type", "g_app_info_reset_type_associations", "g_desktop_app_info_new_from_filename",
    "g_list_store_new", "g_list_store_append", "g_list_model_get_n_items", "g_list_model_get_item",
    "g_simple_action_group_new", "g_simple_action_new", "g_simple_action_new_stateful", "g_simple_action_set_enabled", "g_action_map_add_action",
    "g_menu_new", "g_menu_append_section", "g_menu_append_submenu", "g_menu_append_item", "g_menu_item_new", "g_menu_item_set_attribute_value",
    // GDK
    "gdk_display_get_default", "gdk_display_get_default_seat", "gdk_display_get_clipboard", "gdk_seat_get_pointer",
    "gdk_toplevel_begin_move", "gdk_toplevel_begin_resize", "gdk_toplevel_get_state",
    "gdk_file_list_new_from_array", "gdk_file_list_get_type", "gdk_file_list_get_files", "gdk_content_provider_new_for_value",
    "gdk_content_provider_new_for_bytes", "gdk_content_provider_new_union", "gdk_drag_begin", "gdk_drag_get_selected_action",
    "gdk_clipboard_set_text", "gdk_clipboard_set_content", "gdk_clipboard_set_texture", "gdk_clipboard_read_text_async", "gdk_clipboard_read_text_finish",
    "gdk_clipboard_read_value_async", "gdk_clipboard_read_value_finish", "gdk_clipboard_read_texture_async", "gdk_clipboard_read_texture_finish",
    "gdk_x11_display_get_type", "gdk_x11_display_get_xdisplay", "gdk_x11_surface_get_xid",
    "gdk_x11_display_error_trap_push", "gdk_x11_display_error_trap_pop", "gdk_x11_monitor_get_workarea",
    "gdk_display_get_monitor_at_surface", "gdk_monitor_get_geometry", "gdk_display_get_monitors", "gdk_surface_get_scale_factor", "gdk_surface_get_mapped",
    "gdk_clipboard_read_async", "gdk_clipboard_read_finish", "gdk_texture_new_from_bytes", "gdk_texture_save_to_png_bytes",
    "gdk_texture_get_width", "gdk_texture_get_height", "gdk_texture_download",
    // GTK
    "gtk_init_check", "gtk_window_new", "gtk_window_set_title", "gtk_window_set_titlebar", "gtk_widget_add_css_class",
    "gtk_css_provider_new", "gtk_css_provider_load_from_data", "gtk_style_context_add_provider_for_display", "gtk_window_set_default_size", "gtk_window_get_default_size", "gtk_window_set_decorated",
    "gtk_window_set_resizable", "gtk_window_set_transient_for", "gtk_window_set_destroy_with_parent", "gtk_window_set_modal", "gtk_window_set_child",
    "gtk_window_get_child", "gtk_window_present", "gtk_window_close", "gtk_window_destroy", "gtk_window_minimize", "gtk_window_unminimize",
    "gtk_window_maximize", "gtk_window_unmaximize", "gtk_window_is_maximized", "gtk_window_is_active",
    "gtk_widget_set_size_request", "gtk_widget_set_hexpand", "gtk_widget_set_vexpand", "gtk_widget_set_halign", "gtk_widget_set_valign",
    "gtk_widget_set_visible", "gtk_widget_get_visible", "gtk_widget_set_sensitive", "gtk_widget_grab_focus", "gtk_widget_get_width",
    "gtk_widget_get_height", "gtk_widget_get_scale_factor", "gtk_widget_add_controller", "gtk_widget_set_cursor_from_name",
    "gtk_widget_insert_action_group", "gtk_widget_set_parent", "gtk_widget_unparent", "gtk_widget_get_parent", "gtk_widget_compute_point",
    "gtk_native_get_surface", "gtk_overlay_new", "gtk_overlay_set_child", "gtk_overlay_add_overlay",
    "gtk_box_new", "gtk_box_append", "gtk_box_prepend", "gtk_box_remove",
    "gtk_event_controller_key_new", "gtk_event_controller_motion_new", "gtk_event_controller_set_propagation_phase",
    "gtk_drop_controller_motion_new", "gtk_drop_controller_motion_get_drop", "gdk_drop_get_formats", "gdk_content_formats_contain_gtype",
    "gdk_drop_read_value_async", "gdk_drop_read_value_finish", "gtk_file_dialog_set_default_filter",
    "gtk_event_controller_get_current_event_device", "gtk_event_controller_get_current_event_time", "gtk_event_controller_get_widget",
    "gtk_gesture_click_new", "gtk_gesture_set_state", "gtk_settings_get_default",
    "gtk_popover_menu_new_from_model", "gtk_popover_menu_bar_new_from_model", "gtk_popover_set_has_arrow", "gtk_popover_set_pointing_to",
    "gtk_popover_set_position", "gtk_popover_popup",
    "gtk_alert_dialog_get_type", "gtk_alert_dialog_set_message", "gtk_alert_dialog_set_detail", "gtk_alert_dialog_set_modal", "gtk_alert_dialog_set_buttons",
    "gtk_alert_dialog_set_cancel_button", "gtk_alert_dialog_set_default_button", "gtk_alert_dialog_choose", "gtk_alert_dialog_choose_finish",
    "gtk_file_dialog_new", "gtk_file_dialog_set_title", "gtk_file_dialog_set_initial_name", "gtk_file_dialog_set_initial_folder", "gtk_file_dialog_set_filters",
    "gtk_file_dialog_open", "gtk_file_dialog_open_finish", "gtk_file_dialog_open_multiple", "gtk_file_dialog_open_multiple_finish",
    "gtk_file_dialog_save", "gtk_file_dialog_save_finish", "gtk_file_dialog_select_folder", "gtk_file_dialog_select_folder_finish",
    "gtk_file_filter_new", "gtk_file_filter_set_name", "gtk_file_filter_add_pattern", "gtk_file_filter_get_type",
    "gtk_print_settings_new", "gtk_print_settings_set", "gtk_print_settings_set_printer", "gtk_print_settings_get_printer",
    "gtk_print_settings_set_orientation", "gtk_print_settings_set_n_copies", "gtk_print_settings_set_print_pages",
    // Soup
    "soup_message_headers_new", "soup_message_headers_append",
    // JavaScriptCore
    "jsc_value_to_string", "jsc_value_to_json", "jsc_value_is_undefined",
    // WebKit
    "webkit_web_context_get_default", "webkit_web_context_register_uri_scheme", "webkit_web_context_get_security_manager",
    "webkit_security_manager_register_uri_scheme_as_secure", "webkit_security_manager_register_uri_scheme_as_cors_enabled",
    "webkit_network_session_new", "webkit_user_content_manager_new", "webkit_user_content_manager_add_script",
    "webkit_user_content_manager_register_script_message_handler", "webkit_user_script_new", "webkit_user_script_unref",
    "webkit_web_view_get_type", "webkit_web_view_load_uri", "webkit_web_view_get_settings", "webkit_web_view_set_background_color",
    "webkit_web_view_get_background_color", "webkit_web_view_set_zoom_level", "webkit_web_view_evaluate_javascript",
    "webkit_web_view_evaluate_javascript_finish", "webkit_web_view_call_async_javascript_function", "webkit_web_view_call_async_javascript_function_finish", "webkit_web_view_get_inspector", "webkit_web_inspector_show",
    "webkit_web_view_get_find_controller", "webkit_web_view_get_snapshot", "webkit_web_view_get_snapshot_finish",
    "webkit_settings_set_enable_developer_extras", "webkit_settings_get_enable_developer_extras",
    "webkit_settings_set_javascript_can_open_windows_automatically", "webkit_settings_set_enable_back_forward_navigation_gestures",
    "webkit_navigation_policy_decision_get_navigation_action", "webkit_navigation_action_get_request", "webkit_navigation_action_is_user_gesture",
    "webkit_uri_request_get_uri", "webkit_policy_decision_use", "webkit_policy_decision_ignore", "webkit_permission_request_deny",
    "webkit_hit_test_result_context_is_editable",
    "webkit_uri_scheme_request_get_uri", "webkit_uri_scheme_request_get_web_view", "webkit_uri_scheme_request_finish_with_response",
    "webkit_uri_scheme_request_finish_error", "webkit_uri_scheme_response_new", "webkit_uri_scheme_response_set_status",
    "webkit_uri_scheme_response_set_content_type", "webkit_uri_scheme_response_set_http_headers",
    "webkit_find_controller_search", "webkit_find_controller_search_next", "webkit_find_controller_search_previous",
    "webkit_find_controller_search_finish", "webkit_find_controller_count_matches",
    "webkit_print_operation_new", "webkit_print_operation_set_print_settings", "webkit_print_operation_print", "webkit_print_operation_run_dialog",
    "webkit_file_chooser_request_get_select_multiple", "webkit_file_chooser_request_get_mime_types_filter",
    "webkit_file_chooser_request_select_files", "webkit_file_chooser_request_cancel",
];
// Enumeration and bitfield members by C identifier, and constants (such as key symbols) by C name.
string[] constants =
[
    "G_LOG_LEVEL_WARNING", "GTK_STYLE_PROVIDER_PRIORITY_APPLICATION", "GDK_TOPLEVEL_STATE_MINIMIZED", "GDK_TOPLEVEL_STATE_MAXIMIZED",
    "GDK_SHIFT_MASK", "GDK_CONTROL_MASK", "GDK_ALT_MASK", "GDK_SUPER_MASK", "GDK_META_MASK",
    "GDK_KEY_Return", "GDK_KEY_KP_Enter", "GDK_KEY_Escape", "GDK_KEY_Tab", "GDK_KEY_BackSpace", "GDK_KEY_Delete", "GDK_KEY_Insert", "GDK_KEY_space",
    "GDK_KEY_Up", "GDK_KEY_Down", "GDK_KEY_Left", "GDK_KEY_Right", "GDK_KEY_Home", "GDK_KEY_End", "GDK_KEY_Page_Up", "GDK_KEY_Page_Down",
    "GDK_KEY_F1", "GDK_KEY_F12", "GDK_KEY_F24",
    "WEBKIT_JAVASCRIPT_ERROR_INVALID_RESULT", "WEBKIT_FIND_OPTIONS_CASE_INSENSITIVE", "WEBKIT_FIND_OPTIONS_AT_WORD_STARTS", "WEBKIT_FIND_OPTIONS_WRAP_AROUND",
];

var check = args.Contains("--check");
string[] directories = ["/usr/share/gir-1.0", "/usr/lib/x86_64-linux-gnu/gir-1.0", "/usr/lib/aarch64-linux-gnu/gir-1.0"];
XNamespace core = "http://www.gtk.org/introspection/core/1.0", c = "http://www.gtk.org/introspection/c/1.0";
string[] files = ["GLib-2.0", "GObject-2.0", "Gio-2.0", "GioUnix-2.0", "Gdk-4.0", "GdkX11-4.0", "Gtk-4.0", "Soup-3.0", "JavaScriptCore-6.0", "WebKit-6.0"];
var found = new Dictionary<string, (XElement Element, string Library)>();
var values = new Dictionary<string, (string Value, string Type)>();
var enums = new HashSet<string>();
var bitfields = new HashSet<string>();
var getTypes = new Dictionary<string, string>(); // GType functions, which GIR lists as attributes of their types
XNamespace glib = "http://www.gtk.org/introspection/glib/1.0";
foreach (var name in files)
{
    var path = directories.Select(d => Path.Combine(d, name + ".gir")).FirstOrDefault(File.Exists)
        ?? throw new FileNotFoundException($"{name}.gir not found; install the development packages listed at the top of this script.");
    var root = XDocument.Load(path).Root!;
    foreach (var space in root.Elements(core + "namespace"))
    {
        var library = (string?)space.Attribute("shared-library") ?? "";
        library = library.Split(',')[0];
        foreach (var e in space.Elements(core + "enumeration")) { if ((string?)e.Attribute(c + "type") is { } t) enums.Add(t); Members(e, "int"); }
        foreach (var e in space.Elements(core + "bitfield")) { if ((string?)e.Attribute(c + "type") is { } t) bitfields.Add(t); Members(e, "uint"); }
        foreach (var e in space.Elements(core + "constant"))
            if ((string?)e.Attribute(c + "type") is { } cname && e.Element(core + "type") is { } type && (string?)type.Attribute("name") is "gint" or "guint")
                values.TryAdd(cname, ((string)e.Attribute("value")!, "uint"));
        foreach (var typed in space.Elements())
            if ((string?)typed.Attribute(glib + "get-type") is { } getType && getType != "intern") getTypes.TryAdd(getType, library);
        foreach (var function in space.Descendants().Where(e => e.Name == core + "function" || e.Name == core + "method" || e.Name == core + "constructor"))
            if ((string?)function.Attribute(c + "identifier") is { } identifier) found.TryAdd(identifier, (function, library));
    }
}
void Members(XElement type, string kind)
{
    foreach (var member in type.Elements(core + "member"))
        if ((string?)member.Attribute(c + "identifier") is { } identifier) values.TryAdd(identifier, ((string)member.Attribute("value")!, kind));
}

var output = new StringBuilder();
output.Append("// Generated by scripts/generate-gtk-abi.cs from the GObject Introspection files. Add functions there.\n");
output.Append("#nullable enable\nusing System.Runtime.InteropServices;\n\nnamespace Helix.Interop.Linux;\n\n");
output.Append("#pragma warning disable IDE1006 // C names, as in the GTK documentation.\n");
output.Append("internal static unsafe partial class Gtk\n{\n");
foreach (var constant in constants)
{
    if (!values.TryGetValue(constant, out var value)) throw new InvalidOperationException($"Constant {constant} not found.");
    var number = long.Parse(value.Value);
    output.Append($"    internal const uint {constant} = {(number < 0 ? "unchecked((uint)" + number + ")" : number.ToString())};\n");
}
output.Append('\n');
var libraries = new SortedDictionary<string, string>();
foreach (var name in functions)
{
    if (!found.TryGetValue(name, out var entry))
    {
        if (!getTypes.TryGetValue(name, out var typeLibrary)) throw new InvalidOperationException($"Function {name} not found.");
        entry = (new XElement(core + "function", new XElement(core + "return-value", new XElement(core + "type", new XAttribute(c + "type", "GType")))), typeLibrary);
    }
    var (function, library) = entry;
    var field = library switch
    {
        var l when l.StartsWith("libgtk-4") => "Gtk4", var l when l.StartsWith("libwebkitgtk") => "WebKit", var l when l.StartsWith("libjavascriptcore") => "JavaScriptCore",
        var l when l.StartsWith("libsoup") => "Soup", var l when l.StartsWith("libgobject") => "GObject", var l when l.StartsWith("libgio") => "Gio",
        var l when l.StartsWith("libglib") => "GLib", _ => throw new InvalidOperationException($"Unknown library {library} for {name}.")
    };
    libraries[field] = library;
    if (function.Element(core + "parameters")?.Elements().Any(p => p.Element(core + "varargs") is not null) == true)
        throw new InvalidOperationException($"{name} is variadic.");
    var parameters = new List<string>();
    var strings = false;
    foreach (var parameter in function.Element(core + "parameters")?.Elements() ?? [])
    {
        var ctype = CType(parameter);
        var direction = (string?)parameter.Attribute("direction") ?? "in";
        var type = Map(ctype, parameter: direction == "in");
        if (type == "string") strings = true;
        if (type == "string" && (string?)parameter.Attribute("nullable") == "1") type = "string?";
        parameters.Add($"{type} {Identifier((string)parameter.Attribute("name")!)}");
    }
    if ((string?)function.Attribute("throws") == "1") parameters.Add("nint* error");
    var returns = function.Element(core + "return-value") is { } r ? Map(CType(r), parameter: false) : "void";
    output.Append($"    [LibraryImport({field}{(strings ? ", StringMarshalling = StringMarshalling.Utf8" : "")})] internal static partial {returns} {name}({string.Join(", ", parameters)});\n");
}
output.Append('\n');
foreach (var (field, library) in libraries) output.Append($"    private const string {field} = \"{library}\";\n");
output.Append("}\n");

string CType(XElement e) => (string?)(e.Element(core + "type") ?? e.Element(core + "array"))?.Attribute(c + "type")
    ?? ((e.Element(core + "type") ?? e.Element(core + "array"))?.Attribute("name") is { } n && (string)n == "none" ? "void" : "gpointer");
string Map(string ctype, bool parameter)
{
    var trimmed = ctype.Replace("const ", "").Replace("volatile ", "").Trim();
    if (parameter && (trimmed is "gchar*" or "char*") ) return "string";
    if (trimmed.Contains('*')) return "nint";
    return trimmed switch
    {
        "void" => "void", "gboolean" or "gint" or "int" or "gint32" or "pid_t" => "int", "guint" or "unsigned" or "guint32" or "GQuark" or "gunichar" => "uint",
        "gint64" or "goffset" or "gssize" or "glong" => trimmed == "gssize" ? "nint" : "long", "guint64" or "gulong" => "ulong", "gsize" or "GType" or "Window" => "nuint",
        "gdouble" or "double" => "double", "gfloat" or "float" => "float", "guint16" or "gushort" => "ushort", "gint16" => "short",
        "guint8" or "guchar" => "byte", "gchar" or "char" => "sbyte", "gpointer" or "gconstpointer" => "nint",
        _ when enums.Contains(trimmed) => "int", _ when bitfields.Contains(trimmed) => "uint",
        _ when trimmed.EndsWith("Func") || trimmed.EndsWith("Callback") || trimmed.EndsWith("Notify") => "nint",
        _ => throw new InvalidOperationException($"Unmapped C type {ctype}."),
    };
}
static string Identifier(string name) => name switch { "object" or "string" or "event" or "base" or "params" or "checked" or "ref" or "out" or "in" or "fixed" or "default" or "operator" => "@" + name, _ => name };

var target = Path.Combine(AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory(), "..", "src", "Helix", "Interop", "Linux", "GtkAbi.g.cs");
target = Path.GetFullPath(target);
var text = output.ToString();
if (check)
{
    if (!File.Exists(target) || File.ReadAllText(target).Replace("\r\n", "\n") != text) { Console.Error.WriteLine("Run scripts/generate-gtk-abi.cs after editing its lists."); return 1; }
    return 0;
}
File.WriteAllText(target, text);
Console.WriteLine($"Wrote {target}: {functions.Length} functions, {constants.Length} constants.");
return 0;
