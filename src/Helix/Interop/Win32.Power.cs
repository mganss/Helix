using System.Runtime.InteropServices;

namespace Helix.Interop;

// Sleep and resume, the power source, idle time, and lock, unlock, logoff and shutdown notifications.
internal static partial class Win32
{
    [StructLayout(LayoutKind.Sequential)] internal struct LastInputInfo { internal uint Size, Time; }
    [StructLayout(LayoutKind.Sequential)] internal struct PowerStatus
    {
        internal byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        internal uint BatteryLifeTime, BatteryFullLifeTime;
    }

    // REASON_CONTEXT with a simple string; the union's larger detailed-string form sets the size.
    [StructLayout(LayoutKind.Sequential)] internal unsafe struct ReasonContext { internal uint Version, Flags; internal char* Text; internal fixed byte Unused[16]; }

    [LibraryImport("kernel32.dll", SetLastError = true)] internal static partial nint PowerCreateRequest(in ReasonContext context);
    [LibraryImport("kernel32.dll", SetLastError = true)] internal static partial int PowerSetRequest(nint request, int type);
    [LibraryImport("kernel32.dll")] internal static partial int PowerClearRequest(nint request, int type);
    [LibraryImport("user32.dll")] internal static partial int GetLastInputInfo(ref LastInputInfo info);
    [LibraryImport("kernel32.dll")] internal static partial int GetSystemPowerStatus(out PowerStatus status);
    [LibraryImport("user32.dll")] internal static partial nint RegisterSuspendResumeNotification(nint recipient, uint flags);
    [LibraryImport("user32.dll")] internal static partial int UnregisterSuspendResumeNotification(nint handle);
    [LibraryImport("wtsapi32.dll")] internal static partial int WTSRegisterSessionNotification(nint window, uint flags);
    [LibraryImport("wtsapi32.dll")] internal static partial int WTSUnRegisterSessionNotification(nint window);
    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")] internal static partial int PostThreadMessage(uint thread, uint message, nuint wParam, nint lParam);
    [LibraryImport("kernel32.dll")] internal static partial uint GetCurrentThreadId();
}
