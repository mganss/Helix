using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

/// <summary>Notifications through the desktop notification service (org.freedesktop.Notifications): buttons as actions, a
/// reply field where the server offers inline replies, progress as a value hint. Clicks reach the window that showed them
/// while the app runs; there is no activation after it exited.</summary>
internal static unsafe class LinuxNotifications
{
    private const string Service = "org.freedesktop.Notifications", Path = "/org/freedesktop/Notifications";
    private sealed record Shown(uint Id, Notification Notification, DesktopWindow Receiver);
    private static readonly Dictionary<string, Shown> byTag = [];
    private static readonly Dictionary<uint, Shown> byId = [];
    private static bool subscribed;
    private static bool? inlineReply;

    internal static void Show(DesktopWindow receiver, string appName, Notification notification) => OnGtk(() =>
    {
        Subscribe();
        var replaces = notification.Tag is { } tag && byTag.TryGetValue(tag, out var previous) ? previous.Id : 0;
        var id = Notify(appName, notification, replaces);
        if (id == 0) throw new InvalidOperationException("The desktop has no notification service.");
        var shown = new Shown(id, notification, receiver);
        lock (byId)
        {
            byId[id] = shown;
            if (notification.Tag is { } key) byTag[key] = shown;
        }
        return 0;
    });
    internal static bool Update(string tag, NotificationProgress progress) => OnGtk(() =>
    {
        Shown? shown;
        lock (byId) byTag.TryGetValue(tag, out shown);
        if (shown is null) return false;
        var updated = shown.Notification with { Progress = progress };
        var id = Notify(LinuxDesktop.AppId, updated, shown.Id);
        lock (byId) byTag[tag] = byId[id] = shown with { Id = id, Notification = updated };
        return id != 0;
    });
    internal static void Remove(string tag) => OnGtk(() =>
    {
        Shown? shown;
        lock (byId) { if (byTag.Remove(tag, out shown)) byId.Remove(shown.Id); }
        if (shown is not null) Close(shown.Id);
        return 0;
    });
    internal static void Clear() => OnGtk(() =>
    {
        uint[] ids;
        lock (byId) { ids = [.. byId.Keys]; byId.Clear(); byTag.Clear(); }
        foreach (var id in ids) Close(id);
        return 0;
    });
    private static void Close(uint id)
    {
        var reply = DBus.Call(DBus.SessionBus, Service, Path, Service, "CloseNotification", DBus.Tuple(g_variant_new_uint32(id)));
        if (reply != 0) g_variant_unref(reply);
    }

    // Notify (susssasa{sv}i) -> (u): the app, the id to replace, an icon, the title, the body, actions as key/label pairs, hints, timeout.
    private static uint Notify(string appName, Notification notification, uint replaces)
    {
        var actions = new List<string> { "default", "" };
        foreach (var button in notification.Buttons) { actions.Add(button.Id); actions.Add(button.Text); }
        var hints = new List<(string, nint)> { ("desktop-entry", g_variant_new_string(LinuxDesktop.AppId)) };
        if (notification.Silent) hints.Add(("suppress-sound", g_variant_new_boolean(1)));
        if (notification.Input is { } input && InlineReply)
        {
            actions.Add("inline-reply"); actions.Add(input.Placeholder);
            hints.Add(("x-kde-reply-placeholder-text", g_variant_new_string(input.Placeholder)));
        }
        var body = notification.Text;
        if (notification.Progress is { } progress)
        {
            var percent = progress.Value is { } value ? (int)Math.Round(Math.Clamp(value, 0, 1) * 100) : (int?)null;
            if (percent is { } hint) hints.Add(("value", g_variant_new_int32(hint)));
            // GNOME draws no bar for the value hint, so the text carries the value too, as a toast's does by default.
            var shown = progress.ValueText ?? (percent is { } p ? p.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%" : null);
            body += "\n" + progress.Status + (shown is { } text ? " · " + text : "");
        }
        var icon = notification.Image is { } image ? System.IO.Path.GetFullPath(image) : LinuxDesktop.AppId;
        var timeout = notification.ExpiresAfter is { } expires ? (int)Math.Min(expires.TotalMilliseconds, int.MaxValue) : -1;
        var reply = DBus.Call(DBus.SessionBus, Service, Path, Service, "Notify", DBus.Tuple(g_variant_new_string(appName), g_variant_new_uint32(replaces),
            g_variant_new_string(icon), g_variant_new_string(notification.Title), g_variant_new_string(body), DBus.Strings(actions), DBus.Dictionary(hints),
            g_variant_new_int32(timeout)));
        if (reply == 0) return 0;
        var id = DBus.Child(reply, 0);
        var result = g_variant_get_uint32(id);
        g_variant_unref(id); g_variant_unref(reply);
        return result;
    }
    // Whether the server shows a reply field (KDE does; GNOME does not).
    private static bool InlineReply
    {
        get
        {
            if (inlineReply is { } known) return known;
            var reply = DBus.Call(DBus.SessionBus, Service, Path, Service, "GetCapabilities", 0, 1000);
            if (reply == 0) return (inlineReply = false).Value;
            var list = DBus.Child(reply, 0);
            var found = false;
            for (nuint i = 0; i < g_variant_n_children(list); i++)
            {
                var item = g_variant_get_child_value(list, i);
                found |= DBus.GetString(item) == "inline-reply";
                g_variant_unref(item);
            }
            g_variant_unref(list); g_variant_unref(reply);
            return (inlineReply = found).Value;
        }
    }

    private static void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        DBus.Subscribe(DBus.SessionBus, Service, Service, "ActionInvoked", Path, null, &ActionInvoked, 0);
        DBus.Subscribe(DBus.SessionBus, Service, Service, "NotificationReplied", Path, null, &Replied, 0);
        DBus.Subscribe(DBus.SessionBus, Service, Service, "NotificationClosed", Path, null, &Closed, 0);
    }
    private static (uint Id, string Text) Arguments(nint parameters)
    {
        var id = g_variant_get_child_value(parameters, 0);
        var text = g_variant_get_child_value(parameters, 1);
        var result = (g_variant_get_uint32(id), DBus.Type(text) == "s" ? DBus.GetString(text) ?? "" : "");
        g_variant_unref(id); g_variant_unref(text);
        return result;
    }
    private static Shown? Find(uint id) { lock (byId) return byId.GetValueOrDefault(id); }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ActionInvoked(nint connection, nint sender, nint path, nint iface, nint member, nint parameters, nint data)
    {
        var (id, action) = Arguments(parameters);
        if (action == "inline-reply" || Find(id) is not { } shown) return;
        shown.Receiver.OnNotificationActivated(new(shown.Notification.Arguments ?? "", action == "default" ? null : action, new Dictionary<string, string>()));
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Replied(nint connection, nint sender, nint path, nint iface, nint member, nint parameters, nint data)
    {
        var (id, text) = Arguments(parameters);
        if (Find(id) is not { Notification.Input: { } input } shown) return;
        shown.Receiver.OnNotificationActivated(new(shown.Notification.Arguments ?? "", null, new Dictionary<string, string> { [input.Id] = text }));
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Closed(nint connection, nint sender, nint path, nint iface, nint member, nint parameters, nint data)
    {
        var id = g_variant_get_child_value(parameters, 0);
        var closed = g_variant_get_uint32(id);
        g_variant_unref(id);
        lock (byId)
            if (byId.Remove(closed, out var shown) && shown.Notification.Tag is { } tag && byTag.TryGetValue(tag, out var current) && current.Id == closed)
                byTag.Remove(tag);
    }
}
