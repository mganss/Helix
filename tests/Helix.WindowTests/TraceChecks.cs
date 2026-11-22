using System.Collections.Concurrent;

namespace Helix.WindowTests;

// Tracing in a real window: a slow handler, an oversized render and slow page work (a helixrender listener, counted as
// reconciliation) each show up in their own field. Effects are timed by the page. helix.startTrace() fills the page's buffer,
// and without a subscriber messages carry no trace flag and the host holds nothing.
internal static class TraceChecks
{
    private static readonly ConcurrentQueue<HelixTraceEntry> entries = new();

    internal static void Register(DesktopWindow window, ProbeState state)
    {
        window.On("tr-slow", async (_, ct) => await Task.Delay(150, ct), refresh: "tr");
        window.On("tr-big", e => state.TracePayload = new string('x', int.Parse(e["size"], System.Globalization.CultureInfo.InvariantCulture)), refresh: "tr");
        window.On("tr-fast", _ => window.AfterRender.Focus("tr-text"), refresh: "tr");
    }

    internal static async Task Run(DesktopWindow window, Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        static void Add(HelixTraceEntry entry) => entries.Enqueue(entry);
        window.Trace += Add;

        var (slow, slowRender) = await Traced(script, "helix.invoke('tr-slow')", "tr-slow");
        if (slow.HandlerTime.TotalMilliseconds < 140 || slow.Outcome != TraceOutcome.Completed || slowRender.Name != "tr" || slowRender.PageTime is not { TotalMilliseconds: < 100 })
            throw new InvalidOperationException($"A slow handler must show as handler time: {slow}; {slowRender}");

        var (big, bigRender) = await Traced(script, "helix.invoke('tr-big', {size: '2000000'})", "tr-big");
        if (bigRender.Bytes < 2_000_000 || big.HandlerTime.TotalMilliseconds > 100)
            throw new InvalidOperationException($"An oversized render must show its size: {big}; {bigRender}");
        await Traced(script, "helix.invoke('tr-big', {size: '0'})", "tr-big");

        // Slow page work after a render is page time, not handler or markup time.
        var (fast, fastRender) = await Traced(script, "addEventListener('helixrender', () => { const t = performance.now(); while (performance.now() - t < 150); }, {once: true});" +
            "helix.invoke('tr-fast')", "tr-fast");
        if (fastRender.PageTime is not { TotalMilliseconds: >= 140 } || fast.HandlerTime.TotalMilliseconds > 100 || fastRender.MarkupTime.TotalMilliseconds > 100)
            throw new InvalidOperationException($"Slow reconciliation must show as page time: {fast}; {fastRender}");
        // Its effect is timed by the page, under the invocation's ID.
        var effect = await Until(() => entries.FirstOrDefault(e => e.Kind == TraceKind.Effects && e.Id == fast.Id), "The effects entry");
        if (fast.Effects != 1 || effect is not { Effects: 1, Name: "tr-fast", PageTime: not null })
            throw new InvalidOperationException($"Effects must be traced: {fast}; {effect}");

        // Without a subscriber: no trace flag on messages, no traced invocations, nothing held.
        window.Trace -= Add;
        await Until(() => window.TraceState.Buffered ? null : "", "An empty page buffer");
        var issued = window.TraceState.Invocations;
        await script("window.trFlags = []; const listen = window.chrome?.webview ? f => chrome.webview.addEventListener('message', e => f(e.data)) : window.__helixHost.listen; listen(m => trFlags.push(m.kind + ':' + !!m.trace))");
        await script("window.trDone = false; helix.invoke('tr-fast').then(() => trDone = true)");
        await waitFor("trDone", "true");
        await expect("trFlags.filter(f => f.endsWith(':true')).length + '|' + trFlags.includes('region:false') + '|' + trFlags.includes('effects:false')", "\"0|true|true\"");
        if (window.TraceState != (issued, false)) throw new InvalidOperationException($"Tracing without a subscriber kept state: {window.TraceState}");

        // The page's own capture, as helix-probe reads it.
        await script("helix.startTrace(); helix.invoke('tr-slow')");
        await waitFor("(() => { const t = helix.trace(), a = t.find(e => e.kind === 'action' && e.name === 'tr-slow'), r = a && t.find(e => e.kind === 'render' && e.id === a.render);" +
            " return !!r && a.handler >= 140 && a.outcome === 'completed' && r.name === 'tr' && r.bytes > 0 && r.page >= 0 && r.markup >= 0; })()", "true");
    }

    // Runs the script, then waits for the action's entry and the entry of the render that covered it, with the page's time.
    private static async Task<(HelixTraceEntry Action, HelixTraceEntry Render)> Traced(Func<string, Task> script, string code, string name)
    {
        var known = entries.Where(e => e.Kind == TraceKind.Action && e.Name == name).Select(e => e.Id).ToHashSet();
        await script(code);
        var action = await Until(() => entries.FirstOrDefault(e => e.Kind == TraceKind.Action && e.Name == name && !known.Contains(e.Id)), "The " + name + " entry");
        if (action.RenderId is not { } id) throw new InvalidOperationException("No render traced for " + action);
        var render = await Until(() => entries.FirstOrDefault(e => e.Kind == TraceKind.Render && e.Id == id), "The render entry for " + action);
        return (action, render);
    }

    private static async Task<T> Until<T>(Func<T?> find, string what) where T : class
    {
        for (var i = 0; i < 100; i++) { if (find() is { } found) return found; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not arrive.");
    }
}
