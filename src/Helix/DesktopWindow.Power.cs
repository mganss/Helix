using Helix.Interop;

namespace Helix;

// Power and session events: sleep and resume, AC and battery power, lock and unlock, logoff and shutdown.
public sealed partial class DesktopWindow
{
    /// <summary>The computer is about to sleep or hibernate, has resumed, or switched between AC and battery power
    /// (<see cref="Desktop.OnBattery"/>). Raised on the UI thread; the page renders after the handler.</summary>
    public event Action<PowerChange>? PowerChanged;
    /// <summary>The user locked or unlocked this Windows session. Raised on the UI thread; the page renders after the handler.</summary>
    public event Action<SessionChange>? SessionChanged;
    /// <summary>Windows is logging off or shutting down, or an installer is closing the app. Runs on the UI thread before
    /// <see cref="Closing"/>, which then runs too and cannot keep the window open; the window closes after both. Save quickly and
    /// synchronously: Windows may end the process soon after. Nothing renders.</summary>
    public event Action<SessionEndReason>? SessionEnding;

    private bool suspended, onBattery, sessionEnding, sessionNotification;
    private nint suspendNotification;

    // Top-level windows get WM_POWERBROADCAST anyway; the registration adds sleep on modern standby systems.
    private void StartPowerEvents(nint window)
    {
        onBattery = Desktop.OnBattery;
        suspendNotification = Win32.RegisterSuspendResumeNotification(window, 0); // DEVICE_NOTIFY_WINDOW_HANDLE
        sessionNotification = Win32.WTSRegisterSessionNotification(window, 0) != 0; // NOTIFY_FOR_THIS_SESSION
    }
    private void StopPowerEvents(nint window)
    {
        if (suspendNotification != 0) Win32.UnregisterSuspendResumeNotification(suspendNotification);
        if (sessionNotification) Win32.WTSUnRegisterSessionNotification(window);
        suspendNotification = 0; sessionNotification = false;
    }

    // WM_POWERBROADCAST. Suspend and resume can arrive twice (broadcast and registration, or both resume messages); the state
    // raises each once. Power status changes also report battery levels, so only a change of source is raised.
    private void PowerMessage(nuint type)
    {
        PowerChange? change = type switch
        {
            0x4 when !suspended => PowerChange.Suspend, // PBT_APMSUSPEND
            0x7 or 0x12 when suspended => PowerChange.Resume, // PBT_APMRESUMESUSPEND, PBT_APMRESUMEAUTOMATIC
            0xA when Desktop.OnBattery != onBattery => onBattery ? PowerChange.AcPower : PowerChange.Battery, // PBT_APMPOWERSTATUSCHANGE
            _ => null
        };
        if (change is not { } raised) return;
        if (raised is PowerChange.Suspend or PowerChange.Resume) suspended = raised == PowerChange.Suspend;
        else onBattery = raised == PowerChange.Battery;
        RunEvent(() => PowerChanged?.Invoke(raised));
    }
    // WM_WTSSESSION_CHANGE
    private void SessionMessage(nuint type)
    {
        if (type is 7 or 8) RunEvent(() => SessionChanged?.Invoke(type == 7 ? SessionChange.Lock : SessionChange.Unlock)); // WTS_SESSION_LOCK, UNLOCK
    }
    // WM_ENDSESSION with the session really ending. Windows may end the process once this returns, so the window closes here:
    // Closing runs (see WM_CLOSE), the placement is saved and WebView2 shuts down.
    private void EndSession(nint flags)
    {
        var reason = ((ulong)flags & 1) != 0 ? SessionEndReason.CloseApp // ENDSESSION_CLOSEAPP
            : ((ulong)flags & 0x80000000) != 0 ? SessionEndReason.Logoff : SessionEndReason.Shutdown; // ENDSESSION_LOGOFF
        sessionEnding = true;
        try { SessionEnding?.Invoke(reason); } catch (Exception e) { Report(e); }
        Win32.SendMessage(Host.Window, 0x10, 0, 0); // WM_CLOSE
        // The message was sent, not posted, so the loop may wait in GetMessage; this lets it clean up and end after the last window.
        Win32.PostThreadMessage(Win32.GetCurrentThreadId(), 0, 0, 0);
    }

    /// <summary>For tests: whether the suspend-resume and session notifications were registered.</summary>
    internal (bool Suspend, bool Session) PowerRegistrations => (suspendNotification != 0, sessionNotification);
    internal Task ChangePowerForTest(PowerChange change) => EventForTest(() => PowerChanged?.Invoke(change));
    internal Task ChangeSessionForTest(SessionChange change) => EventForTest(() => SessionChanged?.Invoke(change));
    internal void EndSessionForTest(SessionEndReason reason)
    {
        try { SessionEnding?.Invoke(reason); } catch (Exception e) { Report(e); }
        try { Closing?.Invoke(new WindowClosingEventArgs()); } catch (Exception e) { Report(e); }
        CloseForTest();
    }
    private Task EventForTest(Action handler)
    {
        try { return RunEvent(handler); }
        catch (Exception e) { Report(e); return Task.CompletedTask; }
    }
}
