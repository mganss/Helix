namespace Helix.WindowTests;

// Structured diagnostics in a real window: the page's markup audit, the reconciler's key check, unknown hooks, and the host's
// unknown regions and actions, each reported once and without anyone clicking.
internal static class DiagnosticChecks
{
    private static readonly List<HelixDiagnostic> reported = [];
    private static string Reported() { lock (reported) return string.Join(" ", reported.Select(d => $"{d.Code}:{d.ElementId}:{d.Action}:{d.Region}").Order(StringComparer.Ordinal)); }

    internal static void Register(DesktopWindow window, ProbeState state)
    {
        window.Diagnostic += d => { lock (reported) reported.Add(d); };
        window.On("mistakes", e => state.Mistakes = e["show"] == "true");
        window.On("misrefresh", _ => { }, refresh: "statsu");
    }

    // The misspelled refresh region is reported when the page is ready, and the page lists it too.
    internal static async Task RunAtStart(Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        await Until(() => Reported() == "unknown-region::misrefresh:statsu", "the misspelled region at start, had " + Reported());
        await waitFor("helix.diagnostics().map(d => d.code + ':' + d.action + ':' + d.region + ':' + d.severity).join()", "\"unknown-region:misrefresh:statsu:warning\"");
        await script("document.getElementById('helix-error-overlay')?.remove()");
    }

    internal static async Task Run(Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        // Everything the other checks rendered is wired correctly: valid key, debounce and throttle modifiers, forms, hooks.
        if (Reported() != "unknown-region::misrefresh:statsu") throw new InvalidOperationException("The test page reported diagnostics: " + Reported());

        await script("helix.invoke('mistakes', {show: 'true'})");
        const string inserted = "duplicate-id:dup:: duplicate-key:dup-keys:: not-draggable:no-drag:: unknown-action:bad-cancel:cancel/nothing: unknown-action:misspelled:inenr: " +
            "unknown-event:bad-event:: unknown-hook:no-hook:: unknown-modifier:bad-key:: unknown-modifier:bad-modifier:: unknown-region::misrefresh:statsu";
        await Until(() => Reported() == inserted, "the markup mistakes, had " + Reported());
        await waitFor("(document.getElementById('helix-error-overlay')?.textContent ?? '').includes(\"unknown-hook: No hook named 'countr' is registered\")", "true");
        await expect("helix.diagnostics().length", "10");

        // The next render reconciles the section, whose two id="dup" siblings share a key.
        await script("helix.invoke('bump')");
        await Until(() => Reported().Contains("duplicate-key:mistakes::"), "the reconciler's duplicate key, had " + Reported());

        // Clicking the misspelled action fails its request without an unhandled error (Program fails on those) or a second report.
        await script("window.misspelled = 'pending'; helix.invoke('inenr').then(() => window.misspelled = 'resolved', e => window.misspelled = e.message)");
        await waitFor("window.misspelled", "\"Unknown action 'inenr'.\"");
        await script("document.getElementById('misspelled').click()");
        await Task.Delay(200);
        lock (reported) if (reported.Count != 11) throw new InvalidOperationException("A mistake was reported twice: " + Reported());
        await expect("helix.diagnostics().length", "11");

        await script("helix.invoke('mistakes', {show: 'false'})");
        await waitFor("!!document.getElementById('mistakes')", "false");
        await script("document.getElementById('helix-error-overlay')?.remove()");
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 400; i++) { if (condition()) return; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not arrive.");
    }
}
