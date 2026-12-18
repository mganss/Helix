using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

// Window control, dialogs, menus, find, printing and desktop events. All members run on the window's UI thread.
internal sealed unsafe partial class GtkHost
{
    private double pointerX = 24, pointerY = 24;
    // Whether the primary button is down over the page, as GetKeyState(VK_LBUTTON) on Windows: a drag out starts only then.
    private bool primaryDown;
    private void TrackPrimaryButton()
    {
        var press = gtk_gesture_click_new();
        gtk_event_controller_set_propagation_phase(press, 1); // GTK_PHASE_CAPTURE, without claiming: the page still gets the events
        Connect(press, "pressed", (delegate* unmanaged[Cdecl]<nint, int, double, double, nint, void>)&PrimaryPressed, id);
        Connect(press, "released", (delegate* unmanaged[Cdecl]<nint, int, double, double, nint, void>)&PrimaryReleased, id);
        Connect(press, "stopped", (delegate* unmanaged[Cdecl]<nint, nint, void>)&PrimaryStopped, id);
        gtk_widget_add_controller(overlay, press);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PrimaryPressed(nint gesture, int presses, double x, double y, nint id) { if (Find(id) is { } host) { host.primaryDown = true; host.pointerX = x; host.pointerY = y; } }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PrimaryReleased(nint gesture, int presses, double x, double y, nint id) { if (Find(id) is { } host) host.primaryDown = false; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PrimaryStopped(nint gesture, nint id) { }
    private readonly List<uint> subscriptions = [];
    private bool sleepSubscribed, sessionSubscribed;
    private SingleInstanceListener? instance;

    // Edges and corners a custom-frame window resizes from: thin strips over the page, in GdkSurfaceEdge order.
    private void AddResizeEdges()
    {
        const int size = 6;
        ReadOnlySpan<(int Edge, int HAlign, int VAlign, int Width, int Height, string Cursor)> edges =
        [
            (0, 1, 1, size * 2, size * 2, "nw-resize"), (1, 0, 1, -1, size, "n-resize"), (2, 2, 1, size * 2, size * 2, "ne-resize"),
            (3, 1, 0, size, -1, "w-resize"), (4, 2, 0, size, -1, "e-resize"),
            (5, 1, 2, size * 2, size * 2, "sw-resize"), (6, 0, 2, -1, size, "s-resize"), (7, 2, 2, size * 2, size * 2, "se-resize"),
        ];
        foreach (var (edge, horizontal, vertical, width, height, cursor) in edges)
        {
            var strip = gtk_box_new(0, 0);
            gtk_widget_set_halign(strip, horizontal); gtk_widget_set_valign(strip, vertical); // GTK_ALIGN_FILL 0, START 1, END 2
            gtk_widget_set_size_request(strip, width, height);
            gtk_widget_set_cursor_from_name(strip, cursor);
            var press = gtk_gesture_click_new();
            Connect(press, "pressed", (delegate* unmanaged[Cdecl]<nint, int, double, double, nint, void>)&EdgePressed, id << 4 | edge);
            gtk_widget_add_controller(strip, press);
            gtk_overlay_add_overlay(overlay, strip);
        }
        var motion = gtk_event_controller_motion_new();
        gtk_event_controller_set_propagation_phase(motion, 1); // GTK_PHASE_CAPTURE
        Connect(motion, "motion", (delegate* unmanaged[Cdecl]<nint, double, double, nint, void>)&PointerMoved, id);
        gtk_widget_add_controller(overlay, motion);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void EdgePressed(nint gesture, int presses, double x, double y, nint data)
    {
        if (Find(data >> 4) is not { surface: not 0 } host || gtk_window_is_maximized(host.window) != 0) return;
        var device = gtk_event_controller_get_current_event_device(gesture);
        var strip = gtk_event_controller_get_widget(gesture);
        var point = new GraphenePoint { X = (float)x, Y = (float)y };
        GraphenePoint window;
        if (gtk_widget_compute_point(strip, host.window, (nint)(&point), (nint)(&window)) == 0) window = point;
        gtk_gesture_set_state(gesture, 1); // GTK_EVENT_SEQUENCE_CLAIMED: the page does not see the press
        gdk_toplevel_begin_resize(host.surface, (int)(data & 15), device, 1, window.X, window.Y, gtk_event_controller_get_current_event_time(gesture));
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct GraphenePoint { internal float X, Y; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerMoved(nint controller, double x, double y, nint id)
    {
        if (Find(id) is { } host) { host.pointerX = x; host.pointerY = y; }
    }

    private void AttachDesktop()
    {
        if (events is null) return;
        // Pages also track the pointer for popup menus when the window has the system frame.
        if (SystemFrame || !Resizable)
        {
            var motion = gtk_event_controller_motion_new();
            gtk_event_controller_set_propagation_phase(motion, 1);
            Connect(motion, "motion", (delegate* unmanaged[Cdecl]<nint, double, double, nint, void>)&PointerMoved, id);
            gtk_widget_add_controller(overlay, motion);
        }
        subscriptions.AddRange(LinuxDesktop.SubscribeTheme(id));
        if (LinuxDesktop.SubscribeSleep(id) is { } sleep) { subscriptions.Add(sleep); sleepSubscribed = true; }
        if (LinuxDesktop.SubscribeSession(id) is { Count: > 0 } session) { subscriptions.AddRange(session); sessionSubscribed = true; }
    }
    private void DetachDesktop()
    {
        foreach (var subscription in subscriptions) LinuxDesktop.Unsubscribe(subscription);
        subscriptions.Clear();
        sleepSubscribed = sessionSubscribed = false;
        instance?.Dispose(); instance = null;
        TrayRemove();
        releaseHotKeys?.Invoke();
    }
    internal override (bool Suspend, bool Session) PowerRegistrations => (sleepSubscribed, sessionSubscribed);
    /// <summary>A desktop event for the window with this id, from a D-Bus signal on the UI thread.</summary>
    internal static void Raise(nint id, Action<IWindowEvents> raise)
    {
        if (Find(id) is { closed: false, events: { } events } host)
            try { raise(events); } catch (Exception exception) { host.OnError(exception); }
    }
    internal static void RaiseAll(Action<IWindowEvents> raise)
    {
        GtkHost[] hosts;
        lock (live) hosts = [.. live.Values];
        foreach (var host in hosts) Raise(host.id, raise);
    }
    internal static GtkHost? FirstTopLevel()
    {
        lock (live) foreach (var host in live.Values) if (host.topLevel && !host.closed && !host.disposed) return host;
        return null;
    }
    /// <summary>The session is ending: the window closes after the event, as Windows closes it after WM_ENDSESSION.</summary>
    internal void EndSession(SessionEndReason reason)
    {
        if (events is null || closed) return;
        events.SessionEnding(reason);
        gtk_window_close(window);
    }

    internal static void Ending(nint id, SessionEndReason reason) => Find(id)?.EndSession(reason);
    internal override void MarkInstance(string id) => instance ??= SingleInstanceListener.Start(id, this.id);
    /// <summary>A later launch reached the window with this id, or the oldest open top-level window once it has closed.</summary>
    internal static void Forwarded(nint id, string[] args) => (Find(id) is { closed: false } host ? host : FirstTopLevel())?.ForwardedLaunch(args);
    internal void ForwardedLaunch(string[] args)
    {
        Activate();
        events?.SecondInstance(args);
    }

    internal override void SetTitle(string title) => gtk_window_set_title(window, title);
    // GTK 4 has no keep-above; under X11 the window manager takes the EWMH request, under Wayland the compositor decides.
    internal override void SetTopmost(bool topmost)
    {
        above = topmost;
        onMap ??= ApplyOnMap;
        if (mapped && X11.For(surface) is { } x) X11.SetState(x, "_NET_WM_STATE_ABOVE", topmost);
    }
    internal override void Show(int command)
    {
        switch (command)
        {
            case ShowHide:
                // Window managers place a window again when it comes back; X11 lets it return where it was.
                if (mapped && X11.Active) { var bounds = GetBounds(); pendingPosition = (bounds.X, bounds.Y); onMap ??= ApplyOnMap; }
                gtk_widget_set_visible(window, 0);
                mapped = false;
                break;
            case ShowMinimized: gtk_window_minimize(window); break;
            case ShowMaximized: gtk_window_present(window); gtk_window_maximize(window); break;
            case ShowRestore: gtk_window_unminimize(window); gtk_window_unmaximize(window); gtk_window_present(window); break;
            default: gtk_window_present(window); break;
        }
    }
    internal override void Activate()
    {
        gtk_window_unminimize(window);
        gtk_window_present(window);
    }
    internal override void Enable(bool enabled) => gtk_widget_set_sensitive(window, enabled ? 1 : 0);
    internal override void BeginModal(WindowHost owner)
    {
        modalOwner = (GtkHost)owner;
        gtk_window_set_modal(window, 1);
        modalOwner.Enable(false);
    }
    internal override WindowState State
    {
        get
        {
            if (surface == 0) return Helix.WindowState.Normal;
            var flags = gdk_toplevel_get_state(surface);
            return (flags & GDK_TOPLEVEL_STATE_MINIMIZED) != 0 ? Helix.WindowState.Minimized
                : (flags & GDK_TOPLEVEL_STATE_MAXIMIZED) != 0 ? Helix.WindowState.Maximized : Helix.WindowState.Normal;
        }
    }
    internal override bool IsVisible => window != 0 && gtk_widget_get_visible(window) != 0;
    // GTK 4 has no urgency hint. Under X11 the window manager marks the window until it is activated, as FlashWindowEx does;
    // under Wayland the compositor shows activation requests its own way.
    internal override void Flash()
    {
        if (mapped && X11.For(surface) is { } x) X11.SetState(x, "_NET_WM_STATE_DEMANDS_ATTENTION", true);
        else if (X11.Active) { pendingFlash = true; onMap ??= ApplyOnMap; }
    }

    // Wayland does not let windows know or choose their position, so there bounds and placement carry the size only. X11 does,
    // through Xlib (X11.cs). Window managers place a new window and set its state when it is mapped, so requests made before
    // that wait for it.
    private bool mapped, above, pendingCenter, pendingFlash;
    private (int X, int Y)? pendingPosition, normalPosition;
    private nint[]? icon;
    private void RealizeX11()
    {
        if (IconPath is not { } path || X11.For(surface) is not { } x) return;
        try { icon = X11.IconData(Path.GetFullPath(path)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* The icon is a convenience. */ }
        if (icon is not null) X11.SetIcon(x, icon);
    }
    // Shown once, the window keeps its X geometry: a window manager framing it unmaps and maps it again, and minimizing unmaps
    // it too, so only Hide counts as not mapped here.
    private void Mapped(bool now)
    {
        if (!now || X11.For(surface) is not { } x) return;
        mapped = true;
        if (icon is not null) X11.SetIcon(x, icon); // Again: GTK clears the icon of a window without a theme icon as it shows it.
        onMap?.Invoke(x);
    }
    // Set by the first request that may have to wait for the map, so executables that make none (StaticWindow's) leave
    // window placement out.
    private Action<X11.Connection>? onMap;
    private void ApplyOnMap(X11.Connection x)
    {
        if (pendingCenter) { pendingCenter = false; pendingPosition = null; CenterNow(); }
        else if (pendingPosition is { } position) { pendingPosition = null; MoveTo(x, position.X, position.Y); }
        if (above) X11.SetState(x, "_NET_WM_STATE_ABOVE", true);
        if (pendingFlash) { pendingFlash = false; X11.SetState(x, "_NET_WM_STATE_DEMANDS_ATTENTION", true); }
    }
    private int Scale => surface == 0 ? 1 : Math.Max(1, gdk_surface_get_scale_factor(surface));
    // X11 positions are screen pixels; GTK's sizes, and Helix's bounds, are logical pixels. A width of 0 moves only.
    private void MoveTo(X11.Connection x, int left, int top, int width = 0, int height = 0)
    {
        X11.Move(x, left * Scale, top * Scale);
        var running = boundsTarget is not null;
        boundsTarget = (left, top, width, height);
        boundsTries = 10;
        if (!running) g_timeout_add(50, (nint)(delegate* unmanaged[Cdecl]<nint, int>)&KeepBounds, id);
    }
    // A window manager may still be placing a window just mapped, and its placement wins over a move made then; it publishes
    // its frame only once it has framed the window, so a size asked for before that misses the frame. For half a second the
    // window is brought back to the bounds asked for; after that, moves and sizes are the user's.
    private (int X, int Y, int Width, int Height)? boundsTarget;
    private int boundsTries;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int KeepBounds(nint id)
    {
        if (Find(id) is not { boundsTarget: { } target } host) return 0;
        if (!host.mapped || X11.For(host.surface) is not { } x || --host.boundsTries < 0) { host.boundsTarget = null; return 0; } // G_SOURCE_REMOVE
        var bounds = host.ReadBounds();
        // Within a pixel: at a scale above 1, frames and logical sizes round.
        if (Math.Abs(bounds.X - target.X) > 1 || Math.Abs(bounds.Y - target.Y) > 1) X11.Move(x, target.X * host.Scale, target.Y * host.Scale);
        if (target.Width > 0 && (Math.Abs(bounds.Width - target.Width) > 1 || Math.Abs(bounds.Height - target.Height) > 1))
        {
            int width = 0, height = 0;
            gtk_window_get_default_size(host.window, (nint)(&width), (nint)(&height));
            gtk_window_set_default_size(host.window, width + target.Width - bounds.Width, height + target.Height - bounds.Height);
        }
        return 1; // G_SOURCE_CONTINUE
    }
    // DesktopWindow.Bounds reads it from any thread; Xlib calls on GDK's connection belong on the UI thread.
    internal override WindowBounds GetBounds() => OnGtk(ReadBounds);
    private WindowBounds ReadBounds()
    {
        if (closed || window == 0) return default; // Destroyed: there is nothing left to measure.
        if (mapped && X11.For(surface) is { } x)
        {
            var (left, top, outerWidth, outerHeight) = X11.Bounds(x);
            var scale = Scale;
            return new(left / scale, top / scale, outerWidth / scale, outerHeight / scale);
        }
        int width = 0, height = 0;
        if (window != 0) gtk_window_get_default_size(window, (nint)(&width), (nint)(&height));
        var current = window != 0 && gtk_widget_get_width(window) > 0 ? (gtk_widget_get_width(window), gtk_widget_get_height(window)) : (width, height);
        var (pendingX, pendingY) = pendingPosition ?? (0, 0);
        return new(pendingX, pendingY, current.Item1, current.Item2);
    }
    internal override void SetBounds(WindowBounds bounds)
    {
        if (gtk_window_is_maximized(window) != 0) gtk_window_unmaximize(window);
        // Bounds include the window manager's frame, GTK's size does not.
        var frame = mapped && X11.For(surface) is { } framed ? X11.Extents(framed).Frame : default;
        var scale = Scale;
        gtk_window_set_default_size(window, bounds.Width - (frame.Left + frame.Right) / scale, bounds.Height - (frame.Top + frame.Bottom) / scale);
        if (!X11.Active) return;
        pendingCenter = false;
        if (mapped && X11.For(surface) is { } x) MoveTo(x, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        else { pendingPosition = (bounds.X, bounds.Y); onMap ??= ApplyOnMap; }
    }
    internal override void Center()
    {
        if (!X11.Active) return;
        if (mapped) CenterNow(); else { pendingCenter = true; onMap ??= ApplyOnMap; }
    }
    private void CenterNow()
    {
        if (X11.For(surface) is not { } x || WorkArea() is not { } area) return;
        var bounds = GetBounds();
        MoveTo(x, area.X + (area.Width - bounds.Width) / 2, area.Y + (area.Height - bounds.Height) / 2);
    }
    /// <summary>The work area (without panels) of the window's monitor, in logical pixels, under X11.</summary>
    internal (int X, int Y, int Width, int Height)? WorkArea()
    {
        if (!X11.Active || surface == 0) return null;
        var monitor = gdk_display_get_monitor_at_surface(gdk_display_get_default(), surface);
        if (monitor == 0) return null;
        GdkRectangle area;
        gdk_x11_monitor_get_workarea(monitor, (nint)(&area));
        return (area.X, area.Y, area.Width, area.Height);
    }
    internal override (Win32.Rect Normal, bool Maximized) GetPlacement()
    {
        int width = 0, height = 0;
        gtk_window_get_default_size(window, (nint)(&width), (nint)(&height));
        var maximized = gtk_window_is_maximized(window) != 0;
        // Under X11 the position too; while maximized, the last normal one seen.
        if (!maximized && mapped && X11.Active) { var bounds = GetBounds(); normalPosition = (bounds.X, bounds.Y); }
        var (left, top) = normalPosition ?? (0, 0);
        return (new Win32.Rect { Left = left, Top = top, Right = left + width, Bottom = top + height }, maximized);
    }
    internal override void RestorePlacement(Win32.Rect normal, bool maximized)
    {
        if (normal.Right - normal.Left < 50 || normal.Bottom - normal.Top < 50) return;
        gtk_window_set_default_size(window, normal.Right - normal.Left, normal.Bottom - normal.Top);
        // Placements saved under Wayland have no position (0, 0); one off every monitor is left to the window manager.
        if (X11.Active && (normal.Left != 0 || normal.Top != 0) && OnMonitor(normal.Left, normal.Top, normal.Right - normal.Left))
        {
            pendingPosition = normalPosition = (normal.Left, normal.Top);
            onMap ??= ApplyOnMap;
        }
        if (maximized) gtk_window_maximize(window);
    }
    // Whether the strip along the window's top edge, where it is dragged from, lies on a monitor.
    private static bool OnMonitor(int left, int top, int width)
    {
        var monitors = gdk_display_get_monitors(gdk_display_get_default());
        for (uint i = 0, count = g_list_model_get_n_items(monitors); i < count; i++)
        {
            var monitor = g_list_model_get_item(monitors, i);
            GdkRectangle area;
            gdk_monitor_get_geometry(monitor, (nint)(&area));
            g_object_unref(monitor);
            if (left + width > area.X + 50 && left < area.X + area.Width - 50 && top >= area.Y && top < area.Y + area.Height - 50) return true;
        }
        return false;
    }
    /// <summary>For tests: what the X11 window manager reports for the window, or null under Wayland.</summary>
    internal (bool WindowManager, string[] States, int[] IconWidths, (int X, int Y, int Width, int Height)? WorkArea)? X11Report() =>
        mapped && X11.For(surface) is { } x ? WithWorkArea(X11.Report(x)) : null;
    private (bool WindowManager, string[] States, int[] IconWidths, (int X, int Y, int Width, int Height)? WorkArea) WithWorkArea(
        (bool WindowManager, string[] States, int[] IconWidths) report) => (report.WindowManager, report.States, report.IconWidths, WorkArea());
    internal override void ApplyTheme(bool dark, uint? background)
    {
        // Dark title bars, dialogs and menus, and the page's prefers-color-scheme.
        SetProperty(gtk_settings_get_default(), "gtk-application-prefer-dark-theme", dark);
        if (background is { } argb) SetBackground(argb);
    }
    internal override void SetZoom(double factor)
    {
        zoom = factor;
        if (view != 0) webkit_web_view_set_zoom_level(view, factor);
    }

    internal override uint ReadWebBackground()
    {
        Rgba color;
        webkit_web_view_get_background_color(view, (nint)(&color));
        return 0xFF000000 | (uint)Math.Round(color.Red * 255) << 16 | (uint)Math.Round(color.Green * 255) << 8 | (uint)Math.Round(color.Blue * 255);
    }
    internal override (bool Autofill, bool PasswordSaving, bool ContextMenus, bool DevTools) ReadSettings() =>
        (false, false, true, webkit_settings_get_enable_developer_extras(webkit_web_view_get_settings(view)) != 0);

    // Taskbar progress and badges through the launcher API of the Ubuntu dock, Dash to Dock and KDE, keyed by the app's .desktop file.
    internal override void SetProgress(ProgressState state, double? value) => LinuxDesktop.LauncherProgress(value, state);
    internal override bool SetBadge(int count, string? file, string description) => LinuxDesktop.LauncherCount(file is null ? count : 0);
    // Key grabs under X11; Wayland's global shortcuts need the desktop portal's session protocol, so there it reports ERROR_NOT_SUPPORTED.
    internal override int RegisterHotKey(int id, uint modifiers, uint key)
    {
        releaseHotKeys ??= () => X11.UnregisterHotKeys(this.id);
        return X11.RegisterHotKey(this.id, id, modifiers, key);
    }
    private Action? releaseHotKeys; // Set by the first registration, so executables without hotkeys leave the grab code out.
    internal override void UnregisterHotKey(int id) => X11.UnregisterHotKey(this.id, id);

    // Popup menus: a GtkPopoverMenu at the pointer, run until it closes, as TrackPopupMenu does.
    [ThreadStatic] private static int menuChoice;
    internal override string? TrackMenu(IReadOnlyList<MenuItem> items, bool tray)
    {
        var commands = new List<MenuItem>();
        var group = g_simple_action_group_new();
        var model = BuildMenu(items, commands, group, "menu");
        var popover = gtk_popover_menu_new_from_model(model);
        g_object_unref(model);
        gtk_widget_insert_action_group(view, "menu", group);
        g_object_unref(group);
        gtk_widget_set_parent(popover, view);
        gtk_popover_set_has_arrow(popover, 0);
        var x = tray ? gtk_widget_get_width(view) / 2 : (int)pointerX;
        var y = tray ? gtk_widget_get_height(view) / 2 : (int)pointerY;
        var target = new GdkRectangle { X = x, Y = y, Width = 1, Height = 1 };
        gtk_popover_set_pointing_to(popover, (nint)(&target));
        gtk_popover_set_position(popover, 3); // GTK_POS_BOTTOM
        var open = true;
        var handle = GCHandle.Alloc(new StrongBox<bool>(true));
        Connect(popover, "closed", (delegate* unmanaged[Cdecl]<nint, nint, void>)&MenuClosed, GCHandle.ToIntPtr(handle));
        menuChoice = 0;
        gtk_popover_popup(popover);
        while (open && !closed) { g_main_context_iteration(0, 1); open = ((StrongBox<bool>)handle.Target!).Value; }
        // The chosen entry's action may run just after the popover closes.
        while (g_main_context_pending(0) != 0 && Volatile.Read(ref menuChoice) == 0) g_main_context_iteration(0, 0);
        handle.Free();
        if (!closed) { gtk_widget_insert_action_group(view, "menu", 0); gtk_widget_unparent(popover); }
        // MenuActivated sets the choice from inside the main loop iterations above.
        var choice = Volatile.Read(ref menuChoice);
        return choice > 0 && choice <= commands.Count ? commands[choice - 1].Id : null;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct GdkRectangle { internal int X, Y, Width, Height; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MenuClosed(nint popover, nint data) => ((StrongBox<bool>)GCHandle.FromIntPtr(data).Target!).Value = false;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MenuActivated(nint action, nint parameter, nint index) => menuChoice = (int)index;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void BarActivated(nint action, nint parameter, nint data)
    {
        if (Find(data >> 16) is { } host && host.barCommands.Count >= (int)(data & 0xFFFF))
            host.events?.MenuCommand(host.barCommands[(int)(data & 0xFFFF) - 1].Id);
    }
    /// <summary>A GMenu of the entries, with one action per entry in <paramref name="group"/> under the prefix.
    /// Separators start a new section; access keys (&amp;) become GTK mnemonics (_).</summary>
    private nint BuildMenu(IReadOnlyList<MenuItem> items, List<MenuItem> commands, nint group, string prefix, bool bar = false)
    {
        var menu = g_menu_new();
        var section = g_menu_new();
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                g_menu_append_section(menu, null, section); g_object_unref(section);
                section = g_menu_new();
                continue;
            }
            var label = Mnemonic(item.Text);
            if (item.Items is { } children)
            {
                var submenu = BuildMenu(children, commands, group, prefix, bar);
                g_menu_append_submenu(section, label, submenu);
                g_object_unref(submenu);
                continue;
            }
            commands.Add(item);
            var name = "item" + commands.Count;
            var action = item.Checked ? g_simple_action_new_stateful(name, 0, g_variant_new_boolean(1)) : g_simple_action_new(name, 0);
            g_simple_action_set_enabled(action, item.Enabled ? 1 : 0);
            if (bar) Connect(action, "activate", (delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&BarActivated, id << 16 | commands.Count);
            else Connect(action, "activate", (delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&MenuActivated, commands.Count);
            g_action_map_add_action(group, action);
            g_object_unref(action);
            var entry = g_menu_item_new(label, prefix + "." + name);
            if (item.Shortcut is { } keys) g_menu_item_set_attribute_value(entry, "accel", g_variant_new_string(Accelerator(keys)));
            g_menu_append_item(section, entry);
            g_object_unref(entry);
        }
        g_menu_append_section(menu, null, section); g_object_unref(section);
        return menu;
    }
    // "&File" is "_File"; "&&" a literal ampersand; underscores are doubled.
    private static string Mnemonic(string text) => text.Replace("_", "__").Replace("&&", "\u0001").Replace('&', '_').Replace('\u0001', '&');
    // "ctrl+shift+s" as a GTK accelerator: "<Control><Shift>s".
    internal static string Accelerator(string keys)
    {
        var (modifiers, key) = DesktopWindow.ParseHotKey(keys);
        var text = ((modifiers & 2) != 0 ? "<Control>" : "") + ((modifiers & 4) != 0 ? "<Shift>" : "") + ((modifiers & 1) != 0 ? "<Alt>" : "") + ((modifiers & 8) != 0 ? "<Super>" : "");
        return text + key switch
        {
            13 => "Return", 27 => "Escape", 9 => "Tab", 8 => "BackSpace", 46 => "Delete", 45 => "Insert", 32 => "space",
            38 => "Up", 40 => "Down", 37 => "Left", 39 => "Right", 36 => "Home", 35 => "End", 33 => "Page_Up", 34 => "Page_Down",
            >= 112 and <= 135 => "F" + (key - 111),
            >= 'A' and <= 'Z' => ((char)(key + 32)).ToString(),
            _ => ((char)key).ToString(),
        };
    }
    /// <summary>The virtual key (as <see cref="DesktopWindow.ParseHotKey"/> returns) of a GDK keyval, or 0.</summary>
    internal static uint VirtualKey(uint keyval) => keyval switch
    {
        >= 'a' and <= 'z' => keyval - 32,
        >= 'A' and <= 'Z' or >= '0' and <= '9' => keyval,
        GDK_KEY_Return or GDK_KEY_KP_Enter => 13, GDK_KEY_Escape => 27, GDK_KEY_Tab => 9, GDK_KEY_BackSpace => 8, GDK_KEY_Delete => 46,
        GDK_KEY_Insert => 45, GDK_KEY_space => 32, GDK_KEY_Up => 38, GDK_KEY_Down => 40, GDK_KEY_Left => 37, GDK_KEY_Right => 39,
        GDK_KEY_Home => 36, GDK_KEY_End => 35, GDK_KEY_Page_Up => 33, GDK_KEY_Page_Down => 34,
        >= GDK_KEY_F1 and <= GDK_KEY_F24 => 112 + keyval - GDK_KEY_F1,
        _ => 0,
    };
    /// <summary>The GDK keyval (an X keysym) of a virtual key, the reverse of <see cref="VirtualKey"/>, or 0.</summary>
    internal static uint Keyval(uint key) => key switch
    {
        >= 'A' and <= 'Z' => key + 32,
        >= '0' and <= '9' => key,
        13 => GDK_KEY_Return, 27 => GDK_KEY_Escape, 9 => GDK_KEY_Tab, 8 => GDK_KEY_BackSpace, 46 => GDK_KEY_Delete,
        45 => GDK_KEY_Insert, 32 => GDK_KEY_space, 38 => GDK_KEY_Up, 40 => GDK_KEY_Down, 37 => GDK_KEY_Left, 39 => GDK_KEY_Right,
        36 => GDK_KEY_Home, 35 => GDK_KEY_End, 33 => GDK_KEY_Page_Up, 34 => GDK_KEY_Page_Down,
        >= 112 and <= 135 => GDK_KEY_F1 + key - 112,
        _ => 0,
    };
    /// <summary>MOD_ALT 1, MOD_CONTROL 2, MOD_SHIFT 4, MOD_WIN 8 of a GDK modifier mask.</summary>
    internal static uint Modifiers(uint state) => ((state & GDK_ALT_MASK) != 0 ? 1u : 0) | ((state & GDK_CONTROL_MASK) != 0 ? 2u : 0)
        | ((state & GDK_SHIFT_MASK) != 0 ? 4u : 0) | ((state & (GDK_SUPER_MASK | GDK_META_MASK)) != 0 ? 8u : 0);

    // The menu bar of a system-frame window: a GtkPopoverMenuBar above the page.
    private nint menuBar, barGroup;
    private readonly List<MenuItem> barCommands = [];
    internal override void SetMenuBar(IReadOnlyList<MenuItem>? items)
    {
        if (menuBar != 0) { gtk_box_remove(gtk_widget_get_parent(menuBar), menuBar); menuBar = 0; }
        barCommands.Clear();
        MenuKeys = null;
        if (items is not { Count: > 0 }) return;
        barGroup = g_simple_action_group_new();
        var model = BuildMenu(items, barCommands, barGroup, "bar", bar: true);
        gtk_widget_insert_action_group(window, "bar", barGroup);
        g_object_unref(barGroup);
        menuBar = gtk_popover_menu_bar_new_from_model(model);
        g_object_unref(model);
        // The page and the bar share a vertical box; the bar is added the first time.
        var child = gtk_window_get_child(window);
        if (child == overlay)
        {
            g_object_ref(overlay);
            gtk_window_set_child(window, 0);
            var box = gtk_box_new(1, 0); // GTK_ORIENTATION_VERTICAL
            gtk_box_append(box, overlay);
            g_object_unref(overlay);
            gtk_window_set_child(window, box);
            child = box;
        }
        gtk_box_prepend(child, menuBar);
        var shortcuts = new List<(uint Modifiers, uint Key, string Id)>();
        foreach (var item in barCommands)
            if (item.Enabled && item.Shortcut is { } keys) { var (modifiers, key) = DesktopWindow.ParseHotKey(keys); shortcuts.Add((modifiers & 0xF, key, item.Id)); }
        MenuKeys = (keyval, state) =>
        {
            var key = VirtualKey(keyval);
            var modifiers = Modifiers(state);
            foreach (var (shortcutModifiers, shortcutKey, command) in shortcuts)
                if (shortcutKey == key && shortcutModifiers == modifiers) { events?.MenuCommand(command); return true; }
            return false;
        };
    }

    // Message boxes and file dialogs: GTK's dialogs, which use the desktop portal where there is one. They run until answered.
    private sealed class Pending
    {
        internal bool Done;
        internal nint Result;
        internal int Index = -1;
    }
    private static GCHandle Wait(out Pending pending) { pending = new Pending(); return GCHandle.Alloc(pending); }
    private static void RunUntil(Pending pending)
    {
        while (!pending.Done) g_main_context_iteration(0, 1);
    }
    internal override MessageResult ShowMessage(string text, string title, MessageButtons buttons, MessageIcon icon)
    {
        string[] labels = buttons switch
        {
            MessageButtons.OkCancel => ["_Cancel", "_OK"],
            MessageButtons.YesNo => ["_No", "_Yes"],
            MessageButtons.YesNoCancel => ["_Cancel", "_No", "_Yes"],
            _ => ["_OK"],
        };
        var dialog = New(gtk_alert_dialog_get_type(), []);
        gtk_alert_dialog_set_message(dialog, title);
        gtk_alert_dialog_set_detail(dialog, text);
        gtk_alert_dialog_set_modal(dialog, 1);
        var native = new nint[labels.Length + 1];
        try
        {
            for (var i = 0; i < labels.Length; i++) native[i] = Marshal.StringToCoTaskMemUTF8(labels[i]);
            fixed (nint* array = native) gtk_alert_dialog_set_buttons(dialog, (nint)array);
        }
        finally { foreach (var label in native) if (label != 0) Marshal.FreeCoTaskMem(label); }
        gtk_alert_dialog_set_cancel_button(dialog, 0); // Cancel, No, or the only button
        gtk_alert_dialog_set_default_button(dialog, labels.Length - 1);
        var handle = Wait(out var pending);
        gtk_alert_dialog_choose(dialog, window, 0, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&AlertChosen, GCHandle.ToIntPtr(handle));
        RunUntil(pending);
        handle.Free();
        g_object_unref(dialog);
        var chosen = pending.Index;
        return buttons switch
        {
            MessageButtons.OkCancel => chosen == 1 ? MessageResult.Ok : MessageResult.Cancel,
            MessageButtons.YesNo => chosen == 1 ? MessageResult.Yes : MessageResult.No,
            MessageButtons.YesNoCancel => chosen == 2 ? MessageResult.Yes : chosen == 1 ? MessageResult.No : MessageResult.Cancel,
            _ => MessageResult.Ok,
        };
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void AlertChosen(nint dialog, nint asyncResult, nint data)
    {
        var pending = (Pending)GCHandle.FromIntPtr(data).Target!;
        nint error = 0;
        pending.Index = gtk_alert_dialog_choose_finish(dialog, asyncResult, &error);
        if (error != 0) { TakeError(error); pending.Index = -1; }
        pending.Done = true;
    }

    internal override string[]? FileDialog(bool save, bool folder, bool multiple, FileDialogOptions options)
    {
        var dialog = gtk_file_dialog_new();
        if (options.Title is { } title) gtk_file_dialog_set_title(dialog, title);
        if (options.FileName is { } name) gtk_file_dialog_set_initial_name(dialog, Path.GetFileName(name));
        if (options.Folder is { } start && Directory.Exists(start))
        {
            var file = g_file_new_for_path(Path.GetFullPath(start));
            gtk_file_dialog_set_initial_folder(dialog, file);
            g_object_unref(file);
        }
        if (!folder && options.Filters.Count > 0)
        {
            var store = g_list_store_new(gtk_file_filter_get_type());
            foreach (var filter in options.Filters)
            {
                var native = gtk_file_filter_new();
                gtk_file_filter_set_name(native, filter.Name);
                foreach (var pattern in filter.Pattern.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    gtk_file_filter_add_pattern(native, pattern == "*.*" ? "*" : pattern);
                g_list_store_append(store, native);
                g_object_unref(native);
            }
            gtk_file_dialog_set_filters(dialog, store);
            g_object_unref(store);
        }
        var handle = Wait(out var pending);
        var data = GCHandle.ToIntPtr(handle);
        var callback = (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&FileChosen;
        if (folder) gtk_file_dialog_select_folder(dialog, window, 0, callback, data);
        else if (save) gtk_file_dialog_save(dialog, window, 0, callback, data);
        else if (multiple) gtk_file_dialog_open_multiple(dialog, window, 0, callback, data);
        else gtk_file_dialog_open(dialog, window, 0, callback, data);
        pending.Index = folder ? 3 : save ? 2 : multiple ? 1 : 0;
        RunUntil(pending);
        handle.Free();
        g_object_unref(dialog);
        if (pending.Result == 0) return null;
        string[] paths;
        if (multiple && !folder && !save)
        {
            var count = g_list_model_get_n_items(pending.Result);
            paths = new string[count];
            for (uint i = 0; i < count; i++)
            {
                var file = g_list_model_get_item(pending.Result, i);
                paths[i] = Take(g_file_get_path(file));
                g_object_unref(file);
            }
        }
        else paths = [Take(g_file_get_path(pending.Result))];
        g_object_unref(pending.Result);
        if (save && options.DefaultExtension is { Length: > 0 } extension && Path.GetExtension(paths[0]).Length == 0) paths[0] += "." + extension;
        return paths;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void FileChosen(nint dialog, nint asyncResult, nint data)
    {
        var pending = (Pending)GCHandle.FromIntPtr(data).Target!;
        nint error = 0;
        pending.Result = pending.Index switch
        {
            3 => gtk_file_dialog_select_folder_finish(dialog, asyncResult, &error),
            2 => gtk_file_dialog_save_finish(dialog, asyncResult, &error),
            1 => gtk_file_dialog_open_multiple_finish(dialog, asyncResult, &error),
            _ => gtk_file_dialog_open_finish(dialog, asyncResult, &error),
        };
        if (error != 0) TakeError(error); // Dismissed, or no dialog available.
        pending.Done = true;
    }

    // Dragging files out: a GDK drag of a file list from the window's surface, while the page's mouse button is still down.
    internal override Task<uint> StartDrag(IReadOnlyList<string> paths, uint allowed)
    {
        var completion = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
        Defer(() =>
        {
            try
            {
                if (closed || disposed || surface == 0 || !primaryDown) { completion.TrySetResult(0); return; }
                var files = new nint[paths.Count];
                for (var i = 0; i < files.Length; i++) files[i] = g_file_new_for_path(paths[i]);
                nint list;
                fixed (nint* array = files) list = gdk_file_list_new_from_array((nint)array, (nuint)files.Length);
                foreach (var file in files) g_object_unref(file);
                var value = default(Value);
                g_value_init((nint)(&value), gdk_file_list_get_type());
                g_value_take_boxed((nint)(&value), list);
                var content = gdk_content_provider_new_for_value((nint)(&value));
                g_value_unset((nint)(&value));
                var pointer = gdk_seat_get_pointer(gdk_display_get_default_seat(gdk_display_get_default()));
                var drag = gdk_drag_begin(surface, pointer, content, allowed, pointerX, pointerY);
                g_object_unref(content);
                if (drag == 0) { completion.TrySetResult(0); return; }
                var handle = GCHandle.Alloc(completion);
                var data = GCHandle.ToIntPtr(handle);
                Connect(drag, "dnd-finished", (delegate* unmanaged[Cdecl]<nint, nint, void>)&DragFinished, data);
                Connect(drag, "cancel", (delegate* unmanaged[Cdecl]<nint, int, nint, void>)&DragCancelled, data);
            }
            catch (Exception e) { completion.TrySetException(e); }
        });
        return completion.Task;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DragFinished(nint drag, nint data) => EndDrag(drag, data, gdk_drag_get_selected_action(drag));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DragCancelled(nint drag, int reason, nint data) => EndDrag(drag, data, 0);
    private static void EndDrag(nint drag, nint data, uint action)
    {
        var handle = GCHandle.FromIntPtr(data);
        if (!handle.IsAllocated || handle.Target is not TaskCompletionSource<uint> completion) return;
        if (completion.TrySetResult(action)) { handle.Free(); g_object_unref(drag); }
    }

    // Tray icons need a StatusNotifierItem host, which GNOME has only with an extension; the icon is not shown.
    internal override void TrayAdd(string tooltip) { }
    internal override void TrayUpdate(string tooltip) { }
    internal override void TrayNotify(string title, string text) => throw new InvalidOperationException("The tray icon is not shown; notifications come from it.");
    internal override void TrayNotify(string title, string text, uint infoFlags, bool legacy) => TrayNotify(title, text);
    internal override void TraySetIcon(byte[]? ico) { }
    internal override void TrayRemove() { }
    internal override (nint Icon, int Applied, bool Shown) TrayState => default;

    // Find in page through WebKit's find controller. It reports counts, not the current match, which is counted here.
    private int findMatch, findCount;
    private bool findActive;
    private Action<int, int>? findCompleted;
    private uint findOptions;
    private bool findSignals;
    internal override void StartFind(string text, FindOptions options, Action<int, int> completed)
    {
        var controller = webkit_web_view_get_find_controller(view);
        if (!findSignals)
        {
            Connect(controller, "counted-matches", (delegate* unmanaged[Cdecl]<nint, uint, nint, void>)&MatchesCounted, id);
            Connect(controller, "failed-to-find-text", (delegate* unmanaged[Cdecl]<nint, nint, void>)&FindFailed, id);
            findSignals = true;
        }
        findOptions = WEBKIT_FIND_OPTIONS_WRAP_AROUND | (options.CaseSensitive ? 0 : WEBKIT_FIND_OPTIONS_CASE_INSENSITIVE) | (options.WholeWord ? WEBKIT_FIND_OPTIONS_AT_WORD_STARTS : 0);
        if (text.Length == 0) { StopFind(); completed(0, 0); return; }
        findActive = true; findMatch = 0; findCount = 0; findCompleted = completed;
        webkit_find_controller_count_matches(controller, text, findOptions, 10000);
        webkit_find_controller_search(controller, text, findOptions, 10000);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MatchesCounted(nint controller, uint count, nint id)
    {
        if (Find(id) is not { findActive: true } host) return;
        host.findCount = (int)count;
        host.findMatch = count > 0 ? 1 : 0;
        if (Interlocked.Exchange(ref host.findCompleted, null) is { } completed) completed(0, host.findCount);
        host.FindChanged?.Invoke(host.findMatch, host.findCount);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void FindFailed(nint controller, nint id)
    {
        if (Find(id) is not { findActive: true } host) return;
        host.findCount = host.findMatch = 0;
        if (Interlocked.Exchange(ref host.findCompleted, null) is { } completed) completed(0, 0);
        host.FindChanged?.Invoke(0, 0);
    }
    internal override void FindNext()
    {
        if (!findActive || findCount == 0) return;
        webkit_find_controller_search_next(webkit_web_view_get_find_controller(view));
        findMatch = findMatch % findCount + 1;
        FindChanged?.Invoke(findMatch, findCount);
    }
    internal override void FindPrevious()
    {
        if (!findActive || findCount == 0) return;
        webkit_find_controller_search_previous(webkit_web_view_get_find_controller(view));
        findMatch = findMatch <= 1 ? findCount : findMatch - 1;
        FindChanged?.Invoke(findMatch, findCount);
    }
    internal override void StopFind()
    {
        if (!findActive) return;
        findActive = false; findMatch = findCount = 0;
        webkit_find_controller_search_finish(webkit_web_view_get_find_controller(view));
        FindChanged?.Invoke(0, 0);
    }
    internal override (int Match, int Count) Status() => findActive ? (findMatch, findCount) : (0, 0);

    // Printing through WebKit's print operation: GTK's print dialog, a printer without one, and PDF through "Print to File".
    internal override void ShowPrintDialog(bool system)
    {
        var operation = webkit_print_operation_new(view);
        webkit_print_operation_run_dialog(operation, window);
        g_object_unref(operation);
    }
    internal override void Print(PrintOptions? options, Action<int, int> completed)
    {
        var settings = PrintSettings(options);
        if (options?.Printer is { } printer) gtk_print_settings_set_printer(settings, printer);
        else if (gtk_print_settings_get_printer(settings) == 0) { g_object_unref(settings); completed(0, 1); return; }
        StartPrint(settings, completed, file: null);
    }
    internal override void PrintToPdf(string path, PrintOptions? options, Action<int, int> completed)
    {
        var settings = PrintSettings(options);
        gtk_print_settings_set_printer(settings, "Print to File");
        gtk_print_settings_set(settings, "output-file-format", "pdf"); // GTK_PRINT_SETTINGS_OUTPUT_FILE_FORMAT
        gtk_print_settings_set(settings, "output-uri", new Uri(path).AbsoluteUri); // GTK_PRINT_SETTINGS_OUTPUT_URI
        if (File.Exists(path)) File.Delete(path);
        StartPrint(settings, completed, path);
    }
    private static nint PrintSettings(PrintOptions? options)
    {
        var settings = gtk_print_settings_new();
        if (options is null) return settings;
        gtk_print_settings_set_orientation(settings, options.Landscape ? 1 : 0); // GTK_PAGE_ORIENTATION_LANDSCAPE, PORTRAIT
        gtk_print_settings_set_n_copies(settings, options.Copies);
        if (options.Pages is { Length: > 0 } pages)
        {
            gtk_print_settings_set_print_pages(settings, 2); // GTK_PRINT_PAGES_RANGES
            gtk_print_settings_set(settings, "page-ranges", pages); // GTK_PRINT_SETTINGS_PAGE_RANGES
        }
        return settings;
    }
    private sealed class PrintJob(Action<int, int> completed, string? file)
    {
        internal readonly Action<int, int> Completed = completed;
        internal readonly string? File = file;
        internal bool Failed;
    }
    private void StartPrint(nint settings, Action<int, int> completed, string? file)
    {
        var operation = webkit_print_operation_new(view);
        webkit_print_operation_set_print_settings(operation, settings);
        g_object_unref(settings);
        var data = GCHandle.ToIntPtr(GCHandle.Alloc(new PrintJob(completed, file)));
        Connect(operation, "failed", (delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&PrintFailed, data);
        Connect(operation, "finished", (delegate* unmanaged[Cdecl]<nint, nint, void>)&PrintFinished, data);
        webkit_print_operation_print(operation);
    }
    // "failed" comes before "finished", which ends every operation.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PrintFailed(nint operation, nint error, nint data) => ((PrintJob)GCHandle.FromIntPtr(data).Target!).Failed = true;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PrintFinished(nint operation, nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var job = (PrintJob)handle.Target!;
        handle.Free();
        // Status as WebView2 reports it: 0 succeeded, 2 failed; for PDF, whether the file was written.
        try
        {
            if (job.File is not null) job.Completed(0, !job.Failed && File.Exists(job.File) ? 1 : 0);
            else job.Completed(0, job.Failed ? 2 : 0);
        }
        finally { g_object_unref(operation); }
    }
}
