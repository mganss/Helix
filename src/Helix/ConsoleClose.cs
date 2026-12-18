using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Win32;

namespace Helix;

/// <summary>Ctrl+C, Ctrl+Break or closing the console of a console-subsystem app (such as one started with <c>dotnet run</c>)
/// closes the app's top-level windows properly: <see cref="DesktopWindow.Closing"/> runs and they shut down cleanly. A second
/// Ctrl+C ends the process as usual. On Linux and macOS the same holds for SIGINT, SIGTERM and SIGHUP.</summary>
internal static unsafe class ConsoleClose
{
    private static DesktopWindow? window;
    private static int requests;
    private static PosixSignalRegistration[]? signals;

    internal static void Register(DesktopWindow main)
    {
        if (Interlocked.CompareExchange(ref window, main, null) is not null) return;
        requests = 0;
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            signals = [PosixSignalRegistration.Create(PosixSignal.SIGINT, Signal), PosixSignalRegistration.Create(PosixSignal.SIGTERM, Signal),
                PosixSignalRegistration.Create(PosixSignal.SIGHUP, Signal)];
        else SetConsoleCtrlHandler(&Handle, 1);
    }
    internal static void Unregister(DesktopWindow main)
    {
        if (Interlocked.CompareExchange(ref window, null, main) != main) return;
        if (signals is not null) { foreach (var signal in signals) signal.Dispose(); signals = null; }
        else SetConsoleCtrlHandler(&Handle, 0);
    }

    private static void Signal(PosixSignalContext context)
    {
        if (window is not { } main || Interlocked.Increment(ref requests) > 1) return;
        context.Cancel = true;
        try { main.CloseTopLevel(); } catch { context.Cancel = false; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Handle(uint signal)
    {
        // CTRL_C_EVENT, CTRL_BREAK_EVENT, CTRL_CLOSE_EVENT. Logoff and shutdown reach the window as WM_QUERYENDSESSION.
        if (signal > 2 || window is not { } main || Interlocked.Increment(ref requests) > 1) return 0;
        try { main.CloseTopLevel(); } catch { return 0; }
        return 1;
    }
}
