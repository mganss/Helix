using Helix;

// Power and session events in the headless session, and the desktop's idle time and power source.
internal static class PowerChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var seen = new List<string>();
        var window = new DesktopWindow(new WindowOptions(), () => Task.FromResult($"<p>{string.Join(",", seen)}</p>"));
        window.PowerChanged += change => seen.Add(change.ToString());
        window.SessionChanged += change => seen.Add(change.ToString());
        window.SessionEnding += reason => seen.Add("ending " + reason);
        window.Closing += e => { seen.Add("closing"); e.Cancel = true; };
        var session = Helix.Testing.HelixTestSession.Start(window);
        session.ChangePower(PowerChange.Suspend);
        session.ChangePower(PowerChange.Resume);
        session.ChangeSession(SessionChange.Lock);
        check(session.Html == "<p>Suspend,Resume,Lock</p>", "Power and session changes reach their events, and the page renders after them.");
        session.EndSession(SessionEndReason.Logoff);
        check(string.Join(",", seen) == "Suspend,Resume,Lock,ending Logoff,closing" && window.Closed.IsCancellationRequested && session.Errors.Count == 0,
            "Ending the session raises SessionEnding, then Closing, and closes the window although Closing cancelled.");

        var idle = Desktop.IdleTime;
        check(idle >= TimeSpan.Zero && idle < TimeSpan.FromDays(50), "The idle time must be a plausible duration.");
        _ = Desktop.OnBattery;
    }
}
