using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Helix;

/// <summary>A static Razor window. The interactive DesktopWindow API is trimmed away when unused.</summary>
public static class StaticWindow
{
    public static unsafe void Run(WindowOptions options, RazorView view)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var html = view.RenderAsync().GetAwaiter().GetResult();
        var handle = Native.Create(options.Title, html, ChromeSource.Script, options, &IgnoreMessage, &IgnoreDispatch, 0);
        if (handle == 0) throw new InvalidOperationException("Could not create the native window.");
        try
        {
            var result = Native.Run(handle);
            if (result == unchecked((int)0x80070002) && Native.Error(handle) == "Environment creation") throw new WebView2RuntimeNotFoundException();
            if (result < 0) throw new InvalidOperationException($"WebView2 failed at {Native.Error(handle)}: 0x{Native.Hex(result)}");
        }
        finally { Native.Destroy(handle); }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void IgnoreMessage(nint state, char* json) { }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void IgnoreDispatch(nint state) { }
}

