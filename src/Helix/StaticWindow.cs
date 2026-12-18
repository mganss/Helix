using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Helix;

/// <summary>A static Razor window. The interactive DesktopWindow API is trimmed away when unused.</summary>
public static class StaticWindow
{
    /// <summary>Renders <paramref name="view"/> once and shows it in a window until the window closes. Call on the main thread.</summary>
    public static unsafe void Run(WindowOptions options, RazorView view)
    {
        Native.ThrowIfUnsupported();
        var html = view.RenderAsync().GetAwaiter().GetResult();
        var handle = Native.Create(options.Title, html, ChromeSource.Script, options, &IgnoreMessage, &IgnoreDispatch, 0);
        if (handle == 0) throw new InvalidOperationException("Could not create the native window.");
        try
        {
            var result = Native.Run(handle);
            if (result < 0) throw Native.Failure(handle, result);
        }
        finally { Native.Destroy(handle); }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void IgnoreMessage(nint state, char* json) { /* A static page sends nothing to handle. */ }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void IgnoreDispatch(nint state) { /* No work is queued for a static window. */ }
}

