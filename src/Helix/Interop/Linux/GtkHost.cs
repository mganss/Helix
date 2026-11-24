using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

/// <summary>A GTK 4 window with a WebKitGTK web view: the Linux host, written like <see cref="WindowsHost"/>.</summary>
internal sealed unsafe partial class GtkHost : WindowHost
{
    internal const string DocumentUrl = "helix://app/index.html";
    private const string Origin = "helix://app/";
    private const int Abort = unchecked((int)0x80004004), Failed = unchecked((int)0x80004005), NotFound = unchecked((int)0x80070002);
    // Hosts by id: native callbacks carry the id, so a callback that arrives after a window is gone finds nothing.
    private static readonly Dictionary<nint, GtkHost> live = [];
    private static nint lastId;
    // Windows without an owner. The loop runs until none is left on its thread.
    [ThreadStatic] private static int openTopLevel;
    private static bool initialized;
    private readonly string html, script, assets, userData;
    private readonly bool devTools;
    private readonly int minimumWidth, minimumHeight;
    private readonly delegate* unmanaged[Cdecl]<nint, char*, void> message;
    private readonly delegate* unmanaged[Cdecl]<nint, void> dispatch;
    private readonly nint state;
    private readonly List<ScriptCall> scripts = [];
    private GCHandle root;
    private nint id, window, view, overlay, surface;
    private bool closed, disposed, topLevel, loaded;
    private int result;
    private string stage = "Browser start";
    private GtkHost? modalOwner;
    private LinuxAutomation? automation;
    private IWindowEvents? events;
    private double zoom = 1;
    private Rgba background = new() { Red = 1, Green = 1, Blue = 1, Alpha = 1 };
    private string? lastWindowState;
    private bool lastWindowActive;
    internal bool Resizable { get; set; } = true;
    internal bool SystemFrame { get; set; }
    internal bool StartHidden { get; set; }
    internal int? DebuggingPort { get; set; }
    /// <summary>WindowOptions.IconPath: the window's icon under X11, where Wayland takes it from the .desktop file.</summary>
    internal string? IconPath { get; set; }
    internal override string Stage => stage;
    internal override nint Handle => GCHandle.ToIntPtr(root);
    internal nint Window => window;
    internal nint View => view;
    internal nint Surface => surface;
    internal double ZoomFactor => zoom;
    internal static GtkHost? ForAutomation(nint id) => Find(id);
    /// <summary>Runs a function body in the page with named arguments (an a{sv} GVariant or 0), awaiting a returned promise.</summary>
    internal void CallFunction(string body, nint arguments, nint callback, nint data) =>
        webkit_web_view_call_async_javascript_function(view, body, -1, arguments, null, null, 0, callback, data);
    /// <summary>The web view's top-left corner in window coordinates.</summary>
    internal (double X, double Y) ViewOrigin()
    {
        var origin = default(Graphene);
        var result = default(Graphene);
        return gtk_widget_compute_point(view, window, (nint)(&origin), (nint)(&result)) != 0 ? (result.X, result.Y) : (0, 0);
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Graphene { internal float X, Y; }

    internal GtkHost(string html, string script, string assets, string userData, int minimumWidth, int minimumHeight, bool devTools,
        delegate* unmanaged[Cdecl]<nint, char*, void> message, delegate* unmanaged[Cdecl]<nint, void> dispatch, nint state)
    {
        this.html = html; this.script = script; this.assets = assets; this.userData = userData; this.devTools = devTools;
        this.minimumWidth = minimumWidth; this.minimumHeight = minimumHeight;
        this.message = message; this.dispatch = dispatch; this.state = state;
        Backdrop = WindowBackdrop.None; // GTK has no system backdrops.
    }

    internal override Exception Failure(int result) => result == NotFound && stage == "Browser start"
        ? new BrowserEngineNotFoundException("GTK 4 and WebKitGTK 6.0 are not installed. On Debian and Ubuntu install libgtk-4-1 and libwebkitgtk-6.0-4.")
        : new InvalidOperationException($"WebKitGTK failed at {stage} (0x{Native.Hex(result)}).");

    /// <summary>Starts GTK on the first window's thread and registers the app scheme, once per process.</summary>
    private static void Initialize()
    {
        if (initialized) return;
        try
        {
            EnsureGtk();
            var context = webkit_web_context_get_default();
            webkit_web_context_register_uri_scheme(context, "helix", (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&SchemeRequested, 0, 0);
            // The app origin is a secure, CORS-enabled context, like https://app.helix.local/ on Windows.
            var security = webkit_web_context_get_security_manager(context);
            webkit_security_manager_register_uri_scheme_as_secure(security, "helix");
            webkit_security_manager_register_uri_scheme_as_cors_enabled(security, "helix");
            // Custom-frame windows keep GTK's shadow but not the theme's rounded corners, as on Windows: the page's own corners show.
            var css = gtk_css_provider_new();
            gtk_css_provider_load_from_data(css, "window.helix-frame { border-radius: 0; }", -1);
            gtk_style_context_add_provider_for_display(gdk_display_get_default(), css, GTK_STYLE_PROVIDER_PRIORITY_APPLICATION);
            g_object_unref(css);
            initialized = true;
        }
        catch (DllNotFoundException) { throw new BrowserEngineNotFoundException("GTK 4 and WebKitGTK 6.0 are not installed. On Debian and Ubuntu install libgtk-4-1 and libwebkitgtk-6.0-4."); }
    }

    internal override nint Create(string title, int width, int height, WindowHost? owner)
    {
        Initialize();
        root = GCHandle.Alloc(this);
        lock (live) { id = ++lastId; live[id] = this; }
        window = gtk_window_new();
        gtk_window_set_title(window, title);
        gtk_window_set_default_size(window, width, height);
        // A custom-frame window is decorated by GTK with an empty title bar of its own: GTK then draws the window's shadow where
        // the compositor allows it, as Windows draws a custom frame's shadow, and nothing else; the helix-frame style squares the
        // corners (Initialize). The title bar is hidden: GTK would otherwise style the empty box as a header bar and give it height.
        if (!SystemFrame)
        {
            var titlebar = gtk_box_new(0, 0);
            gtk_widget_set_visible(titlebar, 0);
            gtk_window_set_titlebar(window, titlebar);
            gtk_widget_add_css_class(window, "helix-frame");
        }
        gtk_window_set_resizable(window, Resizable ? 1 : 0);
        if (owner is GtkHost ownerHost)
        {
            gtk_window_set_transient_for(window, ownerHost.window);
            gtk_window_set_destroy_with_parent(window, 1);
        }
        else { topLevel = true; openTopLevel++; }

        // A profile per app, as WebView2's user data folder.
        var session = Session(userData);
        var manager = webkit_user_content_manager_new();
        view = New(webkit_web_view_get_type(), [("network-session", session), ("user-content-manager", manager)]);
        gtk_widget_set_size_request(view, minimumWidth, minimumHeight);
        gtk_widget_set_hexpand(view, 1); gtk_widget_set_vexpand(view, 1);
        overlay = gtk_overlay_new();
        gtk_overlay_set_child(overlay, view);
        gtk_window_set_child(window, overlay);
        if (!SystemFrame && Resizable) AddResizeEdges();
        TrackPrimaryButton();

        var settings = webkit_web_view_get_settings(view);
        webkit_settings_set_enable_developer_extras(settings, devTools ? 1 : 0);
        webkit_settings_set_javascript_can_open_windows_automatically(settings, 0);
        webkit_settings_set_enable_back_forward_navigation_gestures(settings, 0);
        fixed (Rgba* color = &background) webkit_web_view_set_background_color(view, (nint)color);
        if (zoom != 1) webkit_web_view_set_zoom_level(view, zoom);

        var automationScript = DebuggingPort is not null && AutomationSupported ? LinuxAutomation.PageScript + "\n" : "";
        var user = webkit_user_script_new(Prologue + "\n" + automationScript + script, 1, 0, 0, 0); // WEBKIT_USER_CONTENT_INJECT_TOP_FRAME, WEBKIT_USER_SCRIPT_INJECT_AT_DOCUMENT_START
        webkit_user_content_manager_add_script(manager, user);
        webkit_user_script_unref(user);
        webkit_user_content_manager_register_script_message_handler(manager, "helix", null);
        Connect(manager, "script-message-received::helix", (delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&MessageReceived, id);
        g_object_unref(manager);

        Connect(view, "decide-policy", (delegate* unmanaged[Cdecl]<nint, nint, int, nint, int>)&DecidePolicy, id);
        Connect(view, "permission-request", (delegate* unmanaged[Cdecl]<nint, nint, nint, int>)&PermissionRequested, id);
        Connect(view, "context-menu", (delegate* unmanaged[Cdecl]<nint, nint, nint, nint, int>)&ContextMenu, id);
        Connect(view, "close", (delegate* unmanaged[Cdecl]<nint, nint, void>)&ViewClose, id);
        Connect(view, "load-changed", (delegate* unmanaged[Cdecl]<nint, int, nint, void>)&LoadChanged, id);
        Connect(view, "load-failed", (delegate* unmanaged[Cdecl]<nint, int, nint, nint, nint, int>)&LoadFailed, id);
        Connect(view, "web-process-terminated", (delegate* unmanaged[Cdecl]<nint, int, nint, void>)&ProcessTerminated, id);
        Connect(window, "close-request", (delegate* unmanaged[Cdecl]<nint, nint, int>)&CloseRequested, id);
        Connect(window, "destroy", (delegate* unmanaged[Cdecl]<nint, nint, void>)&WindowDestroyed, id);
        Connect(window, "realize", (delegate* unmanaged[Cdecl]<nint, nint, void>)&Realized, id);
        Connect(window, "notify::is-active", (delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&StateNotified, id);
        Connect(window, "notify::maximized", (delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&StateNotified, id);

        var keys = gtk_event_controller_key_new();
        gtk_event_controller_set_propagation_phase(keys, 1); // GTK_PHASE_CAPTURE: before the web view
        Connect(keys, "key-pressed", (delegate* unmanaged[Cdecl]<nint, uint, uint, uint, nint, int>)&KeyPressed, id);
        gtk_widget_add_controller(window, keys);
        if (DebuggingPort is { } port && AutomationSupported) automation = LinuxAutomation.Start(port, id);
        stage = "Browser start";
        return Handle;
    }
    /// <summary>False with &lt;HelixAutomation&gt;false&lt;/HelixAutomation&gt;: the DevTools server is trimmed away.</summary>
    [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Helix.Automation.IsSupported")]
    private static bool AutomationSupported => !AppContext.TryGetSwitch("Helix.Automation.IsSupported", out var supported) || supported;

    // The page side of the message channel, before the bridge, which uses it as WebView2's. Drag areas (app-region) of a page
    // without the system frame move the window: the compositor moves it, the only way on Wayland.
    private const string Prologue = """
(() => {
  if (window !== window.top) return;
  const listeners = [], channel = window.webkit.messageHandlers.helix;
  const post = m => channel.postMessage(typeof m === 'string' ? m : JSON.stringify(m));
  // Attached files travel as their names, which the host matches to the paths it read from the drop or the file dialog.
  const postFiles = (m, files) => post('files:' + (m.event && m.event.type === 'drop' ? 'drop' : 'pick') + ':'
    + Array.from(files, f => encodeURIComponent(f.name)).join('/') + '\n' + JSON.stringify(m));
  Object.defineProperty(window, '__helixHost', {value: Object.freeze({document: 'helix://app/index.html', post,
    postFiles, listen: f => { listeners.push(f); }})});
  Object.defineProperty(window, '__helixReceive', {value: m => { for (const f of listeners) f(m); }});
  // WebKit drops app-region when it parses CSS, so the declarations are read from the style sheets' text: the host reports
  // those of the sheets it serves, and <style> elements and style attributes are read here. The nearest element with a
  // declaration decides, a later rule over an earlier.
  let served = [], rules = [];
  const scan = () => {
    const found = [];
    for (const sheet of document.querySelectorAll('style'))
      for (const m of sheet.textContent.replace(/\/\*[\s\S]*?\*\//g, '').matchAll(/([^{}@;]+)\{[^{}]*?(?:-webkit-)?app-region\s*:\s*(no-drag|drag)/g)) found.push([m[1].trim(), m[2]]);
    rules = served.concat(found);
  };
  Object.defineProperty(window, '__helixRegions', {value: r => { served = served.concat(r); scan(); }});
  document.addEventListener('DOMContentLoaded', scan);
  window.addEventListener('helixrender', scan);
  const region = el => {
    for (; el && el.nodeType === 1; el = el.parentElement) {
      const inline = /(?:^|;)\s*(?:-webkit-)?app-region\s*:\s*(no-drag|drag)/.exec(el.getAttribute('style') || '');
      if (inline) return inline[1];
      const attribute = el.getAttribute('data-window-drag');
      if (attribute === 'drag' || attribute === 'no-drag') return attribute;
      for (let i = rules.length - 1; i >= 0; i--) { try { if (el.matches(rules[i][0])) return rules[i][1]; } catch { } }
    }
    return null;
  };
  window.addEventListener('mousedown', e => {
    if (e.button !== 0 || e.defaultPrevented || region(e.target) !== 'drag') return;
    e.preventDefault();
    post('window:' + (e.detail === 2 ? 'maximize' : 'drag:' + Math.round(e.clientX) + ':' + Math.round(e.clientY)));
  }, true);
  window.addEventListener('contextmenu', e => { if (region(e.target) === 'drag') { e.preventDefault(); post('window:menu'); } }, true);
})();
""";

    // One network session per profile folder, shared by the windows that use it, as WebView2 shares its environment: WebKit
    // allows one session per data folder.
    private static readonly Dictionary<string, nint> sessions = new(StringComparer.Ordinal);
    private static nint Session(string userData)
    {
        if (!sessions.TryGetValue(userData, out var session))
            sessions[userData] = session = webkit_network_session_new(Path.Combine(userData, "data"), Path.Combine(userData, "cache"));
        return session;
    }

    private static GtkHost? Find(nint id)
    {
        lock (live) return live.TryGetValue(id, out var host) && !host.disposed ? host : null;
    }

    internal override int Run()
    {
        try { Start(); } catch (Exception exception) { OnError(exception); }
        while (openTopLevel > 0)
        {
            g_main_context_iteration(0, 1);
            RunDeferred();
        }
        RunDeferred();
        return result;
    }
    internal override void Open()
    {
        try { Start(); } catch (Exception exception) { OnError(exception); }
    }
    private void Start()
    {
        stage = "Document navigation";
        webkit_web_view_load_uri(view, DocumentUrl);
    }
    internal override void Attach(IWindowEvents events)
    {
        this.events = events;
        AttachDesktop();
        TrackFiles(); // Here, not in Create: StaticWindow's pages have no handlers for files, so its executables leave this out.
    }

    internal override void SetBackground(uint argb)
    {
        background = new Rgba { Red = ((argb >> 16) & 255) / 255f, Green = ((argb >> 8) & 255) / 255f, Blue = (argb & 255) / 255f, Alpha = 1 };
        if (view != 0) fixed (Rgba* color = &background) webkit_web_view_set_background_color(view, (nint)color);
    }
    internal override int Post(string json)
    {
        if (closed || disposed) return 0;
        if (view == 0 || !loaded) return unchecked((int)0x8000000A); // E_PENDING, as WebView2 before the page loads
        webkit_web_view_evaluate_javascript(view, "__helixReceive(" + json + ")", -1, null, null, 0, 0, 0);
        return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CloseIdle(nint id)
    {
        if (Find(id) is { closed: false } host) gtk_window_close(host.window);
        return 0; // G_SOURCE_REMOVE
    }
    internal override void Dispatch() => g_idle_add((nint)(delegate* unmanaged[Cdecl]<nint, int>)&Idle, id);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Idle(nint id)
    {
        try { if (Find(id) is { closed: false } host) host.dispatch(host.state); }
        catch { /* Never unwind into GLib. */ }
        return 0; // G_SOURCE_REMOVE
    }
    internal override void Command(int command)
    {
        if (closed || disposed) return;
        switch (command)
        {
            case 1: gtk_window_minimize(window); break;
            case 2 when Resizable: if (gtk_window_is_maximized(window) != 0) gtk_window_unmaximize(window); else gtk_window_maximize(window); break;
            case 3: g_idle_add((nint)(delegate* unmanaged[Cdecl]<nint, int>)&CloseIdle, id); break; // Posted, as WM_CLOSE: callers finish first.
            case 4: WindowMenu(); break;
        }
    }
    // The window menu the compositor would show, as a popup menu of the same entries.
    private void WindowMenu()
    {
        var maximized = gtk_window_is_maximized(window) != 0;
        var chosen = TrackMenu([
            new MenuItem("restore", "Restore") { Enabled = maximized },
            new MenuItem("minimize", "Minimize"),
            new MenuItem("maximize", "Maximize") { Enabled = Resizable && !maximized },
            MenuItem.Separator,
            new MenuItem("close", "Close") { Shortcut = "alt+f4" }], tray: false);
        switch (chosen)
        {
            case "restore": gtk_window_unmaximize(window); break;
            case "minimize": gtk_window_minimize(window); break;
            case "maximize": gtk_window_maximize(window); break;
            case "close": gtk_window_close(window); break;
        }
    }

    internal override void Execute(string code, delegate* unmanaged[Cdecl]<nint, int, char*, void> callback, nint callbackState)
    {
        var call = new ScriptCall(callback, callbackState);
        if (closed || disposed || view == 0) { call.Complete(Abort, ""); return; }
        scripts.RemoveAll(static item => item.Completed); scripts.Add(call);
        var handle = GCHandle.Alloc(call);
        webkit_web_view_evaluate_javascript(view, code, -1, null, null, 0, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&Evaluated, GCHandle.ToIntPtr(handle));
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Evaluated(nint source, nint asyncResult, nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var call = (ScriptCall)handle.Target!;
        handle.Free();
        try
        {
            nint error = 0;
            var value = webkit_web_view_evaluate_javascript_finish(source, asyncResult, &error);
            // A result WebKit cannot pass back (a promise, a node) still ran; WebView2 returns {} for those.
            if (value == 0 && error != 0 && ((Error*)error)->Code == WEBKIT_JAVASCRIPT_ERROR_INVALID_RESULT) { TakeError(error); call.Complete(0, "{}"); return; }
            if (value == 0) { call.Complete(Failed, TakeError(error)); return; } // The message, where WebView2 has none.
            var json = jsc_value_is_undefined(value) != 0 ? "null" : Take(jsc_value_to_json(value, 0));
            g_object_unref(value);
            call.Complete(0, json.Length == 0 ? "null" : json);
        }
        catch { call.Complete(Failed, ""); }
    }
    private sealed class ScriptCall(delegate* unmanaged[Cdecl]<nint, int, char*, void> callback, nint state)
    {
        internal bool Completed { get; private set; }
        internal void Complete(int hr, string value)
        {
            if (Completed) return;
            Completed = true;
            fixed (char* text = value) callback(state, hr, text);
        }
    }

    // Page messages: window commands as plain strings, everything else as JSON for DesktopWindow.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MessageReceived(nint manager, nint value, nint id)
    {
        if (Find(id) is not { } host || host.closed) return;
        try { host.Receive(Take(jsc_value_to_string(value))); }
        catch (Exception exception) { host.OnError(exception); }
    }
    private void Receive(string text)
    {
        if (text.StartsWith("automation:", StringComparison.Ordinal)) { automation?.PageMessage(text[11..]); return; }
        if (text.StartsWith("window:", StringComparison.Ordinal))
        {
            var command = text.AsSpan(7);
            if (command.SequenceEqual("minimize")) Command(1);
            else if (command.SequenceEqual("maximize")) Command(2);
            else if (command.SequenceEqual("close")) Command(3);
            else if (command.SequenceEqual("menu")) Command(4);
            else if (command.StartsWith("drag:") && !SystemFrame) BeginMove(command[5..]);
            return;
        }
        if (text.StartsWith("files:", StringComparison.Ordinal))
        {
            if (WithFiles(text) is not { } message) return; // Waits for the drop's files.
            text = message;
        }
        if (text.Length > 1024 * 1024 || !text.StartsWith('{')) return;
        fixed (char* json = text) message(state, json);
    }
    private void BeginMove(ReadOnlySpan<char> position)
    {
        var colon = position.IndexOf(':');
        if (colon < 0 || surface == 0 || !int.TryParse(position[..colon], out var x) || !int.TryParse(position[(colon + 1)..], out var y)) return;
        var pointer = gdk_seat_get_pointer(gdk_display_get_default_seat(gdk_display_get_default()));
        if (pointer != 0) gdk_toplevel_begin_move(surface, pointer, 1, x * zoom, y * zoom, 0);
    }

    // Only the document navigates the page; user-initiated web and mail links open in the default application.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int DecidePolicy(nint view, nint decision, int type, nint id)
    {
        if (Find(id) is not { } host) return 0;
        try
        {
            if (type is not (0 or 1)) return 0; // WEBKIT_POLICY_DECISION_TYPE_NAVIGATION_ACTION, NEW_WINDOW_ACTION; responses stay default
            var action = webkit_navigation_policy_decision_get_navigation_action(decision);
            var uri = Utf8(webkit_uri_request_get_uri(webkit_navigation_action_get_request(action))) ?? "";
            if (type == 0 && uri == DocumentUrl) { webkit_policy_decision_use(decision); return 1; }
            var user = webkit_navigation_action_is_user_gesture(action) != 0;
            webkit_policy_decision_ignore(decision);
            if (user) host.OpenExternal(uri);
            return 1;
        }
        catch (Exception exception) { host.OnError(exception); return 0; }
    }
    private void OpenExternal(string uri)
    {
        var isWeb = uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        if (!isWeb && !uri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return;
        if (uri.AsSpan().IndexOfAny('"', '\r', '\n') >= 0) return;
        if (LinkOpening?.Invoke(uri) == false) return;
        // As on Windows, a link nothing can open is not the page's failure: it must not close the window.
        try { LinuxShell.OpenUri(uri); }
        catch (InvalidOperationException exception) { g_log_default_handler("Helix", G_LOG_LEVEL_WARNING, exception.Message, 0); } // GLib's stderr line; Console would add 130 KB.
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int PermissionRequested(nint view, nint request, nint id)
    {
        webkit_permission_request_deny(request);
        return 1;
    }
    // Edit menus (cut, copy, paste, spelling) stay on editable targets; other targets show none unless dev tools are on.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ContextMenu(nint view, nint menu, nint hitTest, nint id)
    {
        if (Find(id) is not { } host) return 1;
        return host.devTools || webkit_hit_test_result_context_is_editable(hitTest) != 0 ? 0 : 1;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ViewClose(nint view, nint id) { if (Find(id) is { } host) host.Command(3); }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void LoadChanged(nint view, int loadEvent, nint id)
    {
        if (Find(id) is not { } host || host.closed) return;
        // The page can take messages once its document is committed: its bridge says ready before the load finishes.
        if (loadEvent == 2) host.loaded = true; // WEBKIT_LOAD_COMMITTED
        if (loadEvent != 3) return; // WEBKIT_LOAD_FINISHED
        try
        {
            host.stage = "Running";
            if (!host.StartHidden) gtk_window_present(host.window);
            gtk_widget_grab_focus(host.view);
            host.WindowState(); host.ClientSize();
        }
        catch (Exception exception) { host.OnError(exception); }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int LoadFailed(nint view, int loadEvent, nint uri, nint error, nint id)
    {
        if (Find(id) is not { } host) return 0;
        // A cancelled load (error code 302, WEBKIT_NETWORK_ERROR_CANCELLED) is a navigation the policy refused.
        if (error != 0 && ((Error*)error)->Code == 302) return 1;
        host.stage = "Document navigation, " + (error == 0 ? "unknown error" : Utf8(((Error*)error)->Message));
        host.Fail(Failed);
        return 1;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ProcessTerminated(nint view, int reason, nint id)
    {
        if (Find(id) is not { } host) return;
        host.stage = "Web process, which ended (reason " + reason + ")";
        host.Fail(Failed);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int CloseRequested(nint window, nint id)
    {
        if (Find(id) is not { } host) return 0;
        try { if (host.events?.Closing() == false) return 1; }
        catch (Exception exception) { host.OnError(exception); }
        // A modal window re-enables its owner first, so the owner gets the focus back.
        if (host.modalOwner is { closed: false } owner) gtk_widget_set_sensitive(owner.window, 1);
        return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WindowDestroyed(nint window, nint id)
    {
        if (Find(id) is not { } host) return;
        host.closed = true;
        host.mapped = false; // Its X window is gone: bounds read from another thread must not ask the server for it.
        try { host.DetachDesktop(); } catch { }
        if (host.topLevel) { host.topLevel = false; openTopLevel--; }
        if (host.Destroyed is { } destroyed) Defer(destroyed);
        g_main_context_wakeup(0);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Realized(nint window, nint id)
    {
        if (Find(id) is not { } host) return;
        host.surface = gtk_native_get_surface(window);
        Connect(host.surface, "notify::state", (delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&StateNotified, id);
        Connect(host.surface, "layout", (delegate* unmanaged[Cdecl]<nint, int, int, nint, void>)&Layout, id);
        Connect(host.surface, "notify::mapped", (delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&MappedNotified, id);
        try { host.RealizeX11(); } catch (Exception exception) { host.OnError(exception); }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MappedNotified(nint surface, nint property, nint id)
    {
        if (Find(id) is not { } host) return;
        try { host.Mapped(gdk_surface_get_mapped(surface) != 0); } catch (Exception exception) { host.OnError(exception); }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void StateNotified(nint instance, nint property, nint id)
    {
        try { Find(id)?.WindowState(); } catch { }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Layout(nint surface, int width, int height, nint id)
    {
        if (Find(id) is not { } host) return;
        try { host.ClientSize(); } catch { }
    }
    // F12 opens the inspector in dev tools mode; menu bar shortcuts are matched first.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int KeyPressed(nint controller, uint keyval, uint keycode, uint modifiers, nint id)
    {
        if (Find(id) is not { } host) return 0;
        try
        {
            if (host.MenuKeys?.Invoke(keyval, modifiers) == true) return 1;
            if (keyval == 0xffc9 && host.devTools) { webkit_web_inspector_show(webkit_web_view_get_inspector(host.view)); return 1; } // GDK_KEY_F12
        }
        catch (Exception exception) { host.OnError(exception); }
        return 0;
    }
    /// <summary>Sees key presses before the page (GDK keyval, modifier mask); true handles them.</summary>
    private Func<uint, uint, bool>? MenuKeys { get; set; }

    private void ClientSize()
    {
        if (view == 0 || !loaded) return;
        var scale = gtk_widget_get_scale_factor(view);
        Post($"{{\"kind\":\"client\",\"width\":{gtk_widget_get_width(view) * scale},\"height\":{gtk_widget_get_height(view) * scale}}}");
    }
    private void WindowState()
    {
        if (view == 0 || !loaded) return;
        var name = State switch { Helix.WindowState.Minimized => "minimized", Helix.WindowState.Maximized => "maximized", _ => "normal" };
        var active = gtk_window_is_active(window) != 0;
        if (name == lastWindowState && active == lastWindowActive) return;
        lastWindowState = name; lastWindowActive = active;
        Post("{\"kind\":\"window\",\"state\":\"" + name + "\",\"active\":" + (active ? "true" : "false") + "}");
    }

    // App requests: the document, then application handlers and embedded assets, then the asset folder.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SchemeRequested(nint request, nint data)
    {
        var view = webkit_uri_scheme_request_get_web_view(request);
        GtkHost? host = null;
        lock (live) foreach (var candidate in live.Values) if (candidate.view == view && !candidate.disposed) { host = candidate; break; }
        try
        {
            if (host is null || host.closed) { FinishError(request, "The window is closed."); return; }
            var uri = Utf8(webkit_uri_scheme_request_get_uri(request)) ?? "";
            if (uri == DocumentUrl) { Respond(request, System.Text.Encoding.UTF8.GetBytes(host.html), 200, "text/html; charset=utf-8", "no-store"); return; }
            if (!uri.StartsWith(Origin, StringComparison.Ordinal)) { host.Respond(request, ResourceResponse.NotFound); return; }
            var path = RequestPath(uri.AsSpan(Origin.Length));
            if (host.Resources?.Invoke(request, path) == true) return;
            if (host.assets.Length != 0) host.ServeFile(request, path);
            else host.Respond(request, ResourceResponse.NotFound);
        }
        catch (Exception exception) { FinishError(request, exception.Message); host?.OnError(exception); }
    }
    private static void FinishError(nint request, string text)
    {
        var error = g_error_new_literal(g_quark_from_static_string("helix"), 1, text);
        webkit_uri_scheme_request_finish_error(request, error);
        g_error_free(error);
    }
    internal override void Respond(nint request, ResourceResponse response)
    {
        if (disposed || closed) return;
        if (!SystemFrame && response.ContentType.StartsWith("text/css", StringComparison.Ordinal)) ReportRegions(System.Text.Encoding.UTF8.GetString(response.Content.Span));
        Respond(request, response.Content.Span, response.StatusCode, response.ContentType, response.CacheControl);
    }
    /// <summary>Tells the page the app-region rules of a style sheet it loads, which WebKit's CSS parser would drop.</summary>
    private void ReportRegions(string css)
    {
        var rules = AppRegions(css);
        if (rules.Count == 0 || view == 0) return;
        var json = new System.Text.StringBuilder("[");
        foreach (var (selector, value) in rules)
            json.Append(json.Length > 1 ? "," : "").Append('[').Append(Quote(selector)).Append(",\"").Append(value).Append("\"]");
        webkit_web_view_evaluate_javascript(view, "window.__helixRegions?.(" + json.Append(']') + ")", -1, null, null, 0, 0, 0);
    }
    /// <summary>The selectors of the rules that declare app-region (or -webkit-app-region) drag or no-drag, in order.</summary>
    internal static List<(string Selector, string Value)> AppRegions(string css)
    {
        var rules = new List<(string, string)>();
        for (var at = css.IndexOf("app-region", StringComparison.Ordinal); at >= 0; at = css.IndexOf("app-region", at + 10, StringComparison.Ordinal))
        {
            var colon = at + 10;
            while (colon < css.Length && char.IsWhiteSpace(css[colon])) colon++;
            if (colon >= css.Length || css[colon] != ':') continue;
            var value = css.AsSpan(colon + 1).TrimStart();
            var kind = value.StartsWith("no-drag") ? "no-drag" : value.StartsWith("drag") ? "drag" : null;
            var open = css.LastIndexOf('{', at);
            if (kind is null || open < 0 || css.LastIndexOf('}', at) > open) continue;
            var start = Math.Max(css.LastIndexOf('}', open), css.LastIndexOf(';', open)) + 1;
            var selector = css[start..open];
            var comment = selector.LastIndexOf("*/", StringComparison.Ordinal);
            if (comment >= 0) selector = selector[(comment + 2)..];
            selector = selector.Trim();
            if (selector.Length > 0 && selector[0] != '@') rules.Add((selector, kind));
        }
        return rules;
    }
    private static void Respond(nint request, ReadOnlySpan<byte> bytes, int status, string contentType, string cacheControl) =>
        Respond(request, Stream(bytes), bytes.Length, status, contentType, cacheControl);
    private static void Respond(nint request, nint stream, long length, int status, string contentType, string cacheControl)
    {
        var response = webkit_uri_scheme_response_new(stream, length);
        webkit_uri_scheme_response_set_status(response, (uint)status, status == 200 ? "OK" : status == 404 ? "Not Found" : "Error");
        webkit_uri_scheme_response_set_content_type(response, contentType);
        var headers = soup_message_headers_new(1); // SOUP_MESSAGE_HEADERS_RESPONSE
        soup_message_headers_append(headers, "Content-Type", contentType); // Pages read it from fetch responses.
        soup_message_headers_append(headers, "Cache-Control", cacheControl);
        webkit_uri_scheme_response_set_http_headers(response, headers); // Takes the headers.
        webkit_uri_scheme_request_finish_with_response(request, response);
        g_object_unref(response);
        g_object_unref(stream);
    }
    /// <summary>A file below the asset folder, streamed from disk; anything else, including paths that leave the folder, is a 404.</summary>
    private void ServeFile(nint request, string path)
    {
        var root = Path.TrimEndingDirectorySeparator(assets) + Path.DirectorySeparatorChar;
        var file = Path.GetFullPath(Path.Combine(root, path.Replace('\\', '/')));
        if (path.Length == 0 || !file.StartsWith(root, StringComparison.Ordinal) || !File.Exists(file)) { Respond(request, ResourceResponse.NotFound); return; }
        var gfile = g_file_new_for_path(file);
        nint error = 0;
        var stream = g_file_read(gfile, 0, &error);
        g_object_unref(gfile);
        if (stream == 0) { TakeError(error); Respond(request, ResourceResponse.NotFound); return; }
        var contentType = ResourceResponse.ContentTypeFor(file);
        if (!SystemFrame && contentType.StartsWith("text/css", StringComparison.Ordinal)) ReportRegions(File.ReadAllText(file));
        Respond(request, stream, new FileInfo(file).Length, 200, contentType, "no-cache");
    }
    internal override nint DeferRequest(nint request) => g_object_ref(request);
    internal override void CompleteRequest(nint request, nint deferral) => g_object_unref(deferral);

    private void OnError(Exception exception) => Fail(exception.HResult < 0 ? exception.HResult : Failed);
    private void Fail(int hr)
    {
        if (hr >= 0 || closed || disposed) return;
        result = hr;
        if (window != 0) gtk_window_destroy(window);
    }

    public override void Dispose()
    {
        if (disposed) return;
        foreach (var call in scripts) call.Complete(Abort, "");
        disposed = true;
        automation?.Dispose(); automation = null;
        if (topLevel) { topLevel = false; openTopLevel--; }
        if (!closed && window != 0) gtk_window_destroy(window);
        lock (live) live.Remove(id);
        window = view = overlay = surface = 0;
        if (root.IsAllocated) root.Free();
    }
}
