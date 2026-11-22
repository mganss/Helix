using System.Runtime.InteropServices;

namespace Helix.Interop.Linux;

// Helpers over the generated GLib, GTK and WebKitGTK imports (GtkAbi.g.cs).
internal static unsafe partial class Gtk
{
    // Fundamental types, from gobject/gtype.h: G_TYPE_MAKE_FUNDAMENTAL (n) is n << G_TYPE_FUNDAMENTAL_SHIFT (2).
    internal const nuint TypeBoolean = 5 << 2, TypeInt = 6 << 2, TypeUInt = 7 << 2, TypeDouble = 15 << 2, TypeString = 16 << 2;

    /// <summary>A GValue (gobject/gvalue.h): the type and two 8-byte data words.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Value { internal nuint Type; internal long Data0, Data1; }
    /// <summary>A GError (glib/gerror.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Error { internal uint Domain; internal int Code; internal nint Message; }
    /// <summary>A GdkRGBA (gdk/gdkrgba.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rgba { internal float Red, Green, Blue, Alpha; }

    /// <summary>The thread GTK was started on, which every GTK call must use; 0 before.</summary>
    internal static int GtkThread { get; private set; }
    /// <summary>Starts GTK on this thread, once. The program name becomes the app id, which desktops match to its .desktop file.</summary>
    internal static void EnsureGtk()
    {
        if (GtkThread != 0) return;
        g_set_prgname(LinuxDesktop.AppId);
        if (gtk_init_check() == 0) throw new InvalidOperationException("GTK could not open a display. Set DISPLAY or WAYLAND_DISPLAY.");
        GtkThread = Environment.CurrentManagedThreadId;
    }
    /// <summary>Runs <paramref name="work"/> on the GTK thread and waits for it: here when called there (or before GTK runs, which
    /// starts it here), else through the thread's main loop.</summary>
    internal static T OnGtk<T>(Func<T> work)
    {
        if (GtkThread == 0) EnsureGtk();
        if (GtkThread == Environment.CurrentManagedThreadId) return work();
        var call = new GtkCall(() => work());
        var handle = GCHandle.Alloc(call);
        g_idle_add((nint)(delegate* unmanaged[Cdecl]<nint, int>)&RunCall, GCHandle.ToIntPtr(handle));
        if (!call.Done.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("The UI thread did not respond; it may be blocked.");
        if (call.Failure is { } failure) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        return (T)call.Result!;
    }
    private sealed class GtkCall(Func<object?> work)
    {
        internal readonly Func<object?> Work = work;
        internal readonly ManualResetEventSlim Done = new();
        internal object? Result;
        internal Exception? Failure;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int RunCall(nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var call = (GtkCall)handle.Target!;
        handle.Free();
        try { call.Result = call.Work(); } catch (Exception e) { call.Failure = e; }
        call.Done.Set();
        return 0;
    }
    /// <summary>Iterates the GTK thread's main loop until <paramref name="done"/>, for an asynchronous GDK call made to look synchronous.</summary>
    internal static void RunUntil(Func<bool> done)
    {
        while (!done()) g_main_context_iteration(0, 1);
    }

    internal static string? Utf8(nint text) => text == 0 ? null : Marshal.PtrToStringUTF8(text);
    /// <summary>A string the caller owns, freed with g_free.</summary>
    internal static string Take(nint text)
    {
        var value = Utf8(text) ?? "";
        if (text != 0) g_free(text);
        return value;
    }
    /// <summary>The message of a GError, which is freed.</summary>
    internal static string TakeError(nint error)
    {
        if (error == 0) return "Unknown error";
        var message = Utf8(((Error*)error)->Message) ?? "Unknown error";
        g_error_free(error);
        return message;
    }
    internal static ulong Connect(nint instance, string signal, void* callback, nint data) =>
        g_signal_connect_data(instance, signal, (nint)callback, data, 0, 0);

    internal static void SetProperty(nint instance, string name, bool value)
    {
        var gvalue = default(Value);
        g_value_init((nint)(&gvalue), TypeBoolean);
        g_value_set_boolean((nint)(&gvalue), value ? 1 : 0);
        g_object_set_property(instance, name, (nint)(&gvalue));
        g_value_unset((nint)(&gvalue));
    }
    internal static void SetProperty(nint instance, string name, string? value)
    {
        var gvalue = default(Value);
        g_value_init((nint)(&gvalue), TypeString);
        g_value_set_string((nint)(&gvalue), value);
        g_object_set_property(instance, name, (nint)(&gvalue));
        g_value_unset((nint)(&gvalue));
    }
    /// <summary>A new object of <paramref name="type"/> with object-valued construct properties, without the variadic g_object_new.</summary>
    internal static nint New(nuint type, ReadOnlySpan<(string Name, nint Value)> properties)
    {
        var names = stackalloc nint[properties.Length];
        var values = stackalloc Value[properties.Length];
        try
        {
            for (var i = 0; i < properties.Length; i++)
            {
                names[i] = Marshal.StringToCoTaskMemUTF8(properties[i].Name);
                values[i] = default;
                g_value_init((nint)(&values[i]), G_TYPE_OBJECT);
                g_value_set_object((nint)(&values[i]), properties[i].Value);
            }
            return g_object_new_with_properties(type, (uint)properties.Length, (nint)names, (nint)values);
        }
        finally
        {
            for (var i = 0; i < properties.Length; i++) { Marshal.FreeCoTaskMem(names[i]); g_value_unset((nint)(&values[i])); }
        }
    }
    // G_TYPE_OBJECT, from gobject/gtype.h.
    private const nuint G_TYPE_OBJECT = 20 << 2;

    /// <summary>Copies <paramref name="bytes"/> into a GInputStream the caller owns.</summary>
    internal static nint Stream(ReadOnlySpan<byte> bytes)
    {
        nint gbytes;
        fixed (byte* data = bytes) gbytes = g_bytes_new((nint)data, (nuint)bytes.Length);
        var stream = g_memory_input_stream_new_from_bytes(gbytes);
        g_bytes_unref(gbytes);
        return stream;
    }
}
