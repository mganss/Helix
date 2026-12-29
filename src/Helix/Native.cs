using System.Runtime.InteropServices;
using Helix.Interop;
using Helix.Interop.Linux;
using Helix.Interop.Mac;

namespace Helix;

internal static unsafe class Native
{
    /// <summary>Throws on a platform without a window host.</summary>
    internal static void ThrowIfUnsupported()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("Helix windows run on Windows, Linux and macOS.");
    }
    // The checks are folded per target OS when compiled ahead of time, so each executable keeps only its own host.
    internal static nint Create(string title, string html, string script, WindowOptions options,
        delegate* unmanaged[Cdecl]<nint, char*, void> message,
        delegate* unmanaged[Cdecl]<nint, void> dispatch, nint state, WindowHost? owner = null, uint? background = null)
    {
        ThrowIfUnsupported();
        var assets = options.AssetDirectory is null ? "" : Path.GetFullPath(options.AssetDirectory);
        WindowHost host;
        if (OperatingSystem.IsLinux())
        {
            LinuxDesktop.AppId = AppIdentity.Resolve(options.AppId);
            host = new GtkHost(html, script, assets, options.ResolveUserDataDirectory(), options.MinimumWidth, options.MinimumHeight,
                options.ResolveDevTools(), message, dispatch, state)
            {
                Resizable = options.Resizable,
                SystemFrame = options.SystemFrame,
                DebuggingPort = options.ResolveDebuggingPort(),
                StartHidden = !options.ShowOnStart,
                IconPath = options.IconPath,
            };
        }
        else if (OperatingSystem.IsMacOS())
            host = new CocoaHost(html, script, assets, options.ResolveUserDataDirectory(), options.MinimumWidth, options.MinimumHeight,
                options.ResolveDevTools(), message, dispatch, state)
            {
                Resizable = options.Resizable,
                SystemFrame = options.SystemFrame,
                DebuggingPort = options.ResolveDebuggingPort(),
                StartHidden = !options.ShowOnStart,
                IconPath = options.IconPath,
            };
        else
            host = new WindowsHost(html, script, assets, options.ResolveUserDataDirectory(),
                options.MinimumWidth, options.MinimumHeight, options.ResolveDevTools(), options.IconPath, message, dispatch, state)
            {
                Resizable = options.Resizable,
                SystemFrame = options.SystemFrame,
                DebuggingPort = options.ResolveDebuggingPort(),
                StartHidden = !options.ShowOnStart,
                ShowBeforeLoad = options.ShowBeforeLoad,
                Backdrop = options.Backdrop
            };
        try { host.SetBackground(background ?? options.BackgroundColor); return host.Create(title, options.Width, options.Height, owner); }
        catch { host.Dispose(); throw; }
    }
    internal static WindowHost Get(nint handle) => (WindowHost)GCHandle.FromIntPtr(handle).Target!;
    internal static int Run(nint handle) => Get(handle).Run();
    internal static Exception Failure(nint handle, int result) => Get(handle).Failure(result);
    internal static string Hex(int value)
    {
        const string digits = "0123456789ABCDEF";
        Span<char> result = stackalloc char[8];
        var number = unchecked((uint)value);
        for (var i = 7; i >= 0; i--) { result[i] = digits[(int)(number & 15)]; number >>= 4; }
        return new string(result);
    }
    internal static void Destroy(nint handle) => Get(handle).Dispose();
    internal static void Dispatch(nint handle) => Get(handle).Dispatch();
    internal static int Post(nint handle, string json) => Get(handle).Post(json);
    internal static void Command(nint handle, int command) => Get(handle).Command(command);
    internal static void Execute(nint handle, string script, delegate* unmanaged[Cdecl]<nint, int, char*, void> callback, nint state) => Get(handle).Execute(script, callback, state);
}
