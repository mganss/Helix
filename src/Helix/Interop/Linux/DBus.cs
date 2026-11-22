using System.Runtime.InteropServices;
using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

/// <summary>D-Bus calls and signals through GIO's GDBus, with GVariant values built without the variadic constructors.</summary>
internal static unsafe class DBus
{
    private static nint session, system;
    // G_BUS_TYPE_SYSTEM 1, G_BUS_TYPE_SESSION 2.
    internal static nint SessionBus => session != 0 ? session : session = Connect(2);
    internal static nint SystemBus => system != 0 ? system : system = Connect(1);
    private static nint Connect(int bus)
    {
        nint error = 0;
        var connection = g_bus_get_sync(bus, 0, &error);
        if (connection == 0) TakeError(error);
        return connection;
    }

    /// <summary>Calls a method; returns its reply tuple, which the caller unrefs, or 0 when the call failed.</summary>
    internal static nint Call(nint connection, string destination, string path, string iface, string method, nint parameters, int timeout = 2000)
    {
        if (connection == 0) { if (parameters != 0) g_variant_unref(g_variant_ref_sink(parameters)); return 0; }
        nint error = 0;
        var reply = g_dbus_connection_call_sync(connection, destination, path, iface, method, parameters, 0, 0, timeout, 0, &error);
        if (reply == 0) TakeError(error);
        return reply;
    }
    /// <summary>Subscribes to a signal on the calling thread's main context; 0 when there is no bus.</summary>
    internal static uint Subscribe(nint connection, string? sender, string iface, string member, string? path, string? arg0,
        delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, nint, nint, void> callback, nint data) =>
        connection == 0 ? 0 : g_dbus_connection_signal_subscribe(connection, sender, iface, member, path, arg0, 0, (nint)callback, data, 0);
    internal static void Unsubscribe(nint connection, uint id) { if (connection != 0 && id != 0) g_dbus_connection_signal_unsubscribe(connection, id); }
    internal static bool Emit(nint connection, string path, string iface, string member, nint parameters)
    {
        if (connection == 0) return false;
        nint error = 0;
        if (g_dbus_connection_emit_signal(connection, null, path, iface, member, parameters, &error) != 0) return true;
        TakeError(error);
        return false;
    }

    internal static nint Tuple(params ReadOnlySpan<nint> children)
    {
        fixed (nint* items = children) return g_variant_new_tuple((nint)items, (nuint)children.Length);
    }
    internal static nint String(string value) => g_variant_new_string(value);
    internal static nint Strings(IReadOnlyList<string> values)
    {
        var native = new nint[values.Count + 1];
        try
        {
            for (var i = 0; i < values.Count; i++) native[i] = Marshal.StringToCoTaskMemUTF8(values[i]);
            fixed (nint* array = native) return g_variant_new_strv((nint)array, values.Count);
        }
        finally { foreach (var item in native) if (item != 0) Marshal.FreeCoTaskMem(item); }
    }
    /// <summary>An a{sv} dictionary of variants.</summary>
    internal static nint Dictionary(IReadOnlyList<(string Key, nint Value)> entries)
    {
        var type = g_variant_type_new("{sv}");
        try
        {
            var items = new nint[entries.Count];
            for (var i = 0; i < items.Length; i++) items[i] = g_variant_new_dict_entry(g_variant_new_string(entries[i].Key), g_variant_new_variant(entries[i].Value));
            fixed (nint* array = items) return g_variant_new_array(type, (nint)array, (nuint)items.Length);
        }
        finally { g_variant_type_free(type); }
    }
    /// <summary>Child <paramref name="index"/> of a tuple, unwrapped from a variant when it is one; the caller unrefs it.</summary>
    internal static nint Child(nint tuple, int index)
    {
        var child = g_variant_get_child_value(tuple, (nuint)index);
        while (child != 0 && Utf8(g_variant_get_type_string(child)) == "v")
        {
            var inner = g_variant_get_variant(child);
            g_variant_unref(child);
            child = inner;
        }
        return child;
    }
    internal static string? GetString(nint value) => value == 0 ? null : Utf8(g_variant_get_string(value, 0));
    internal static string Type(nint value) => value == 0 ? "" : Utf8(g_variant_get_type_string(value)) ?? "";
}
