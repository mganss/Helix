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

    private bool suspended, onBattery, sessionEnding;

    // Suspend and resume can arrive twice (broadcast and registration, or both resume messages); the state raises each once.
    // Power status changes also report battery levels, so only a change of source is raised.
    private void PowerMessage(PowerSignal signal)
    {
        PowerChange? change = signal switch
        {
            PowerSignal.Suspend when !suspended => PowerChange.Suspend,
            PowerSignal.Resume when suspended => PowerChange.Resume,
            PowerSignal.StatusChanged when Desktop.OnBattery != onBattery => onBattery ? PowerChange.AcPower : PowerChange.Battery,
            _ => null
        };
        if (change is not { } raised) return;
        if (raised is PowerChange.Suspend or PowerChange.Resume) suspended = raised == PowerChange.Suspend;
        else onBattery = raised == PowerChange.Battery;
        RunEvent(() => PowerChanged?.Invoke(raised));
    }
    /// <summary>For tests: whether the suspend-resume and session notifications were registered.</summary>
    internal (bool Suspend, bool Session) PowerRegistrations => handle == 0 ? default : Host.PowerRegistrations;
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
