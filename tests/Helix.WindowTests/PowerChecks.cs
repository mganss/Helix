using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// Power and session messages, posted to the real window as Windows sends them: each change is raised once and renders.
internal static class PowerChecks
{
    private static readonly List<string> seen = [];

    internal static void Register(DesktopWindow window, ProbeState state)
    {
        window.PowerChanged += change => { lock (seen) seen.Add(change.ToString()); state.Status = "power " + change; };
        window.SessionChanged += change => { lock (seen) seen.Add(change.ToString()); state.Status = "session " + change; };
    }

    internal static async Task Run(DesktopWindow window, ProbeState state, nint main, Func<string, string, Task> waitFor)
    {
        const string status = "document.getElementById('status').textContent";
        var before = state.Status;
        if (window.PowerRegistrations is not (true, true)) throw new InvalidOperationException($"Power or session notifications were not registered: {window.PowerRegistrations}.");
        PostMessage(main, 0x218, 0x4, 0); // WM_POWERBROADCAST, PBT_APMSUSPEND
        await waitFor(status, "\"power Suspend\"");
        PostMessage(main, 0x218, 0x4, 0); // Again, as from the suspend-resume registration: not raised twice.
        PostMessage(main, 0x218, 0x12, 0); // PBT_APMRESUMEAUTOMATIC
        PostMessage(main, 0x218, 0x7, 0); // PBT_APMRESUMESUSPEND: the same resume.
        PostMessage(main, 0x218, 0xA, 0); // PBT_APMPOWERSTATUSCHANGE without a change of power source.
        var session = (nint)System.Diagnostics.Process.GetCurrentProcess().SessionId;
        PostMessage(main, 0x2B1, 0x7, session); // WM_WTSSESSION_CHANGE, WTS_SESSION_LOCK
        await waitFor(status, "\"session Lock\"");
        PostMessage(main, 0x2B1, 0x1, session); // WTS_CONSOLE_CONNECT: not reported.
        PostMessage(main, 0x2B1, 0x8, session); // WTS_SESSION_UNLOCK
        await waitFor(status, "\"session Unlock\"");
        lock (seen)
            if (string.Join(",", seen) != "Suspend,Resume,Lock,Unlock") throw new InvalidOperationException("Expected Suspend,Resume,Lock,Unlock, got " + string.Join(",", seen) + ".");
        state.Status = before;
        await window.RefreshAsync();
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern int PostMessage(nint window, uint message, nuint wParam, nint lParam);
}
