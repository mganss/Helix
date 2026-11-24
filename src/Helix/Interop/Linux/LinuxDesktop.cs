using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

/// <summary>The desktop's state and events on Linux: the appearance portal, logind, UPower and the launcher API.</summary>
internal static unsafe partial class LinuxDesktop
{
    private const string Portal = "org.freedesktop.portal.Desktop", PortalPath = "/org/freedesktop/portal/desktop", Settings = "org.freedesktop.portal.Settings";
    private const string Login = "org.freedesktop.login1", LoginPath = "/org/freedesktop/login1";
    private static readonly List<(uint Id, nint Connection)> subscriptions = [];

    /// <summary>The appearance portal's colour scheme, accent and contrast; light with the GNOME blue where there is no portal.</summary>
    internal static SystemTheme ReadTheme()
    {
        var dark = ReadSetting("color-scheme") is var scheme && scheme != 0 && g_variant_get_uint32(scheme) == 1; // 1: prefer dark
        if (scheme != 0) g_variant_unref(scheme);
        var accent = "#3584E4";
        var color = ReadSetting("accent-color");
        if (color != 0)
        {
            if (DBus.Type(color) == "(ddd)")
            {
                Span<double> rgb = stackalloc double[3];
                for (var i = 0; i < 3; i++) { var part = g_variant_get_child_value(color, (nuint)i); rgb[i] = g_variant_get_double(part); g_variant_unref(part); }
                // Values outside 0 to 1 mean the user chose no accent.
                if (rgb[0] is >= 0 and <= 1 && rgb[1] is >= 0 and <= 1 && rgb[2] is >= 0 and <= 1)
                    accent = $"#{(int)Math.Round(rgb[0] * 255):X2}{(int)Math.Round(rgb[1] * 255):X2}{(int)Math.Round(rgb[2] * 255):X2}";
            }
            g_variant_unref(color);
        }
        var contrast = ReadSetting("contrast");
        var high = contrast != 0 && DBus.Type(contrast) == "u" && g_variant_get_uint32(contrast) == 1;
        if (contrast != 0) g_variant_unref(contrast);
        return new SystemTheme(dark, accent, high);
    }
    private static nint ReadSetting(string key)
    {
        var reply = DBus.Call(DBus.SessionBus, Portal, PortalPath, Settings, "ReadOne", DBus.Tuple(DBus.String("org.freedesktop.appearance"), DBus.String(key)), 500);
        if (reply == 0) return 0;
        var value = DBus.Child(reply, 0);
        g_variant_unref(reply);
        return value;
    }

    internal static IEnumerable<uint> SubscribeTheme(nint window)
    {
        var id = DBus.Subscribe(DBus.SessionBus, Portal, Settings, "SettingChanged", PortalPath, "org.freedesktop.appearance",
            &ThemeChanged, window);
        return id == 0 ? [] : [Track(id, DBus.SessionBus)];
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ThemeChanged(nint connection, nint sender, nint path, nint iface, nint member, nint parameters, nint window) =>
        GtkHost.Raise(window, events => events.SettingsChanged());

    // Sleep and resume, shutdown, and battery changes: logind's PrepareForSleep and PrepareForShutdown, UPower's OnBattery.
    internal static uint? SubscribeSleep(nint window)
    {
        var sleep = DBus.Subscribe(DBus.SystemBus, Login, "org.freedesktop.login1.Manager", "PrepareForSleep", LoginPath, null, &PrepareForSleep, window);
        if (sleep == 0) return null;
        Track(DBus.Subscribe(DBus.SystemBus, Login, "org.freedesktop.login1.Manager", "PrepareForShutdown", LoginPath, null, &PrepareForShutdown, window), DBus.SystemBus);
        Track(DBus.Subscribe(DBus.SystemBus, "org.freedesktop.UPower", "org.freedesktop.DBus.Properties", "PropertiesChanged", "/org/freedesktop/UPower",
            "org.freedesktop.UPower", &PowerSourceChanged, window), DBus.SystemBus);
        return Track(sleep, DBus.SystemBus);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PrepareForSleep(nint connection, nint sender, nint path, nint iface, nint member, nint parameters, nint window)
    {
        var start = Boolean(parameters);
        GtkHost.Raise(window, events => events.Power(start ? PowerSignal.Suspend : PowerSignal.Resume));
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PrepareForShutdown(nint connection, nint sender, nint path, nint iface, nint member, nint parameters, nint window)
    {
        if (Boolean(parameters)) GtkHost.Ending(window, SessionEndReason.Shutdown);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PowerSourceChanged(nint connection, nint sender, nint path, nint iface, nint member, nint parameters, nint window) =>
        GtkHost.Raise(window, events => events.Power(PowerSignal.StatusChanged));
    private static bool Boolean(nint tuple)
    {
        var value = DBus.Child(tuple, 0);
        var result = value != 0 && g_variant_get_boolean(value) != 0;
        if (value != 0) g_variant_unref(value);
        return result;
    }

    // Lock and unlock of this login session.
    internal static List<uint> SubscribeSession(nint window)
    {
        var reply = DBus.Call(DBus.SystemBus, Login, LoginPath, "org.freedesktop.login1.Manager", "GetSession", DBus.Tuple(DBus.String("auto")), 500);
        if (reply == 0) return [];
        var pathValue = DBus.Child(reply, 0);
        var sessionPath = DBus.GetString(pathValue);
        g_variant_unref(pathValue); g_variant_unref(reply);
        if (sessionPath is null) return [];
        var ids = new List<uint>();
        foreach (var (member, callback) in new[] { ("Lock", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, nint, nint, void>)&Locked),
            ("Unlock", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, nint, nint, void>)&Unlocked) })
        {
            var id = DBus.Subscribe(DBus.SystemBus, Login, "org.freedesktop.login1.Session", member, sessionPath, null,
                (delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, nint, nint, void>)callback, window);
            if (id != 0) ids.Add(Track(id, DBus.SystemBus));
        }
        return ids;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Locked(nint connection, nint sender, nint path, nint iface, nint member, nint parameters, nint window) =>
        GtkHost.Raise(window, events => events.Session(SessionChange.Lock));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Unlocked(nint connection, nint sender, nint path, nint iface, nint member, nint parameters, nint window) =>
        GtkHost.Raise(window, events => events.Session(SessionChange.Unlock));

    private static uint Track(uint id, nint connection)
    {
        if (id != 0) lock (subscriptions) subscriptions.Add((id, connection));
        return id;
    }
    internal static void Unsubscribe(uint id)
    {
        lock (subscriptions)
            for (var i = 0; i < subscriptions.Count; i++)
                if (subscriptions[i].Id == id) { DBus.Unsubscribe(subscriptions[i].Connection, id); subscriptions.RemoveAt(i); return; }
    }

    /// <summary>The window system GDK uses, or before GTK starts the one it will choose: the first entry of GDK_BACKEND, else
    /// Wayland where its socket (WAYLAND_DISPLAY, or wayland-0, in XDG_RUNTIME_DIR) exists, else X11. Asking GDK would start
    /// GTK, and GTK must start with the first window, which gives it the app id.</summary>
    internal static WindowSystem WindowSystem()
    {
        if (GtkThread != 0) return OnGtk(() => X11.Active ? Helix.WindowSystem.X11 : Helix.WindowSystem.Wayland);
        if (Environment.GetEnvironmentVariable("GDK_BACKEND") is { Length: > 0 } backends)
        {
            var first = backends.Split(',')[0].Trim();
            if (first == "x11") return Helix.WindowSystem.X11;
            if (first == "wayland") return Helix.WindowSystem.Wayland;
        }
        var socket = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is { Length: > 0 } name ? name : "wayland-0";
        var path = Path.IsPathRooted(socket) ? socket : Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "", socket);
        return File.Exists(path) ? Helix.WindowSystem.Wayland : Helix.WindowSystem.X11;
    }

    internal static bool OnBattery
    {
        get
        {
            var reply = DBus.Call(DBus.SystemBus, "org.freedesktop.UPower", "/org/freedesktop/UPower", "org.freedesktop.DBus.Properties", "Get",
                DBus.Tuple(DBus.String("org.freedesktop.UPower"), DBus.String("OnBattery")), 500);
            if (reply == 0) return false;
            var value = DBus.Child(reply, 0);
            var result = value != 0 && DBus.Type(value) == "b" && g_variant_get_boolean(value) != 0;
            if (value != 0) g_variant_unref(value);
            g_variant_unref(reply);
            return result;
        }
    }
    /// <summary>GNOME's idle monitor; zero on desktops without it.</summary>
    internal static TimeSpan IdleTime
    {
        get
        {
            var reply = DBus.Call(DBus.SessionBus, "org.gnome.Mutter.IdleMonitor", "/org/gnome/Mutter/IdleMonitor/Core", "org.gnome.Mutter.IdleMonitor", "GetIdletime", 0, 500);
            if (reply == 0) return TimeSpan.Zero;
            var value = DBus.Child(reply, 0);
            var milliseconds = value != 0 ? g_variant_get_uint64(value) : 0;
            if (value != 0) g_variant_unref(value);
            g_variant_unref(reply);
            return TimeSpan.FromMilliseconds(milliseconds);
        }
    }

    /// <summary>Keeps the computer awake until disposed: a logind inhibitor lock (the file descriptor logind returns), or where
    /// logind wants interactive authentication, as in a session that is not the active one, the desktop portal's inhibitor.</summary>
    internal sealed class SleepInhibitor : IDisposable
    {
        private int descriptor = -1;
        private string? request;
        internal SleepInhibitor(string reason, bool keepDisplayOn)
        {
            var who = AppIdentity.Resolve(null);
            var parameters = DBus.Tuple(DBus.String(keepDisplayOn ? "sleep:idle" : "sleep"), DBus.String(who), DBus.String(reason), DBus.String("block"));
            nint error = 0, fds = 0;
            var reply = DBus.SystemBus == 0 ? 0 : g_dbus_connection_call_with_unix_fd_list_sync(DBus.SystemBus, Login, LoginPath, "org.freedesktop.login1.Manager",
                "Inhibit", parameters, 0, 0, 2000, 0, (nint)(&fds), 0, &error);
            if (reply != 0)
            {
                var index = DBus.Child(reply, 0);
                descriptor = g_unix_fd_list_get(fds, g_variant_get_int32(index), &error);
                g_variant_unref(index); g_variant_unref(reply); g_object_unref(fds);
                if (descriptor >= 0) return;
            }
            var logind = error != 0 ? TakeError(error) : "There is no system bus.";
            // Inhibit (sua{sv}) -> (o): no parent window, suspend (4) and idle (8) flags, the reason.
            var options = DBus.Dictionary([("reason", g_variant_new_string(reason))]);
            var portal = DBus.Call(DBus.SessionBus, Portal, PortalPath, "org.freedesktop.portal.Inhibit", "Inhibit",
                DBus.Tuple(DBus.String(""), g_variant_new_uint32(keepDisplayOn ? 12u : 4u), options));
            if (portal == 0) throw new InvalidOperationException("Could not keep the computer awake: " + logind);
            var handle = DBus.Child(portal, 0);
            request = DBus.GetString(handle);
            g_variant_unref(handle); g_variant_unref(portal);
        }
        public void Dispose()
        {
            if (descriptor >= 0) Close(descriptor);
            descriptor = -1;
            if (request is not null)
            {
                var reply = DBus.Call(DBus.SessionBus, Portal, request, "org.freedesktop.portal.Request", "Close", 0);
                if (reply != 0) g_variant_unref(reply);
                request = null;
            }
        }
    }
    [LibraryImport("libc", EntryPoint = "close")] private static partial int Close(int fd);

    // Launcher entries (com.canonical.Unity.LauncherEntry): progress and a count on the app's dock icon, found by its .desktop file.
    internal static string AppId { get; set; } = "Helix";
    private static bool LauncherUpdate(params ReadOnlySpan<(string Key, nint Value)> properties)
    {
        var uri = "application://" + AppId + ".desktop";
        var path = "/com/canonical/unity/launcherentry/" + (uint)uri.GetHashCode(StringComparison.Ordinal);
        return DBus.Emit(DBus.SessionBus, path, "com.canonical.Unity.LauncherEntry", "Update", DBus.Tuple(DBus.String(uri), DBus.Dictionary(properties.ToArray())));
    }
    internal static void LauncherProgress(double? value, ProgressState state) =>
        LauncherUpdate(("progress", g_variant_new_double(Math.Clamp(value ?? 0, 0, 1))),
            ("progress-visible", g_variant_new_boolean(value is not null && state != ProgressState.Indeterminate ? 1 : 0)),
            ("urgent", g_variant_new_boolean(state == ProgressState.Error ? 1 : 0)));
    internal static bool LauncherCount(int count) =>
        LauncherUpdate(("count", g_variant_new_int64(count)), ("count-visible", g_variant_new_boolean(count > 0 ? 1 : 0)));
}
