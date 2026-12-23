using System.Collections.Concurrent;

namespace Helix.WindowTests;

// Action concurrency in a real window: clicks on a busy IgnoreWhileRunning button are acknowledged without running, and
// OnLatest applies and renders only the newest result, even when an older load ignores cancellation and finishes last.
internal static class ConcurrencyChecks
{
    private static TaskCompletionSource exportGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static readonly ConcurrentDictionary<string, TaskCompletionSource<string>> loads = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<string> applied = new();

    internal static void Register(DesktopWindow window, ProbeState state)
    {
        window.On("cc-export", async (_, _) => { Interlocked.Increment(ref state.ExportRuns); await exportGate.Task; },
            concurrency: ActionConcurrency.IgnoreWhileRunning);
        // The load ignores its token, so only the host can reject a stale result.
        window.OnLatest("cc-search", (e, _) => loads.GetOrAdd(e["q"], _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).Task,
            result => { applied.Enqueue(result); state.LatestResult = result; }, refresh: "cc");
    }

    internal static async Task Run(ProbeState state, Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        // Three clicks in one task reach the host before any render could disable the button.
        await script("window.ccDone = []; const b = document.getElementById('cc-export'); b.click(); b.click(); b.click();" +
            "helix.invoke('cc-export').then(() => ccDone.push('ignored'))");
        await waitFor("ccDone.join()", "\"ignored\"");
        if (Volatile.Read(ref state.ExportRuns) != 1) throw new InvalidOperationException($"A busy IgnoreWhileRunning action ran {state.ExportRuns} times.");
        var renders = Volatile.Read(ref state.Renders);
        exportGate.TrySetResult();
        await waitFor("document.getElementById('cc-runs').textContent", "\"1\"");
        if (Volatile.Read(ref state.Renders) - renders != 1) throw new InvalidOperationException("Ignored invocations rendered.");
        exportGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await script("document.getElementById('cc-export').click()");
        await Until(() => Volatile.Read(ref state.ExportRuns) == 2, "The click after the export completed");
        exportGate.TrySetResult();
        await waitFor("document.getElementById('cc-runs').textContent", "\"2\"");

        // Two searches; the newer one completes first, then the older one completes with a stale result.
        await script("window.ccDone = []; for (const q of ['a', 'ab']) helix.invoke('cc-search', {q}).then(() => ccDone.push(q))");
        await Until(() => loads.ContainsKey("a") && loads.ContainsKey("ab"), "Both loads");
        loads["ab"].TrySetResult("AB");
        await waitFor("document.getElementById('cc-result').textContent + '|' + ccDone.join()", "\"AB|ab\"");
        renders = Volatile.Read(ref state.Renders);
        loads["a"].TrySetResult("A");
        await waitFor("ccDone.join()", "\"ab,a\"");
        await Task.Delay(100);
        await expect("document.getElementById('cc-result').textContent", "\"AB\"");
        if (Volatile.Read(ref state.Renders) != renders || string.Join(",", applied) != "AB")
            throw new InvalidOperationException($"A stale OnLatest result applied or rendered: applied {string.Join(",", applied)}.");

        // cancel/<name> discards a pending result.
        await script("ccDone = []; helix.invoke('cc-search', {q: 'x'}).then(() => ccDone.push('x')); helix.invoke('cancel/cc-search')");
        await Until(() => loads.ContainsKey("x"), "The cancelled load");
        loads["x"].TrySetResult("X");
        await waitFor("ccDone.join()", "\"x\"");
        await Task.Delay(100);
        await expect("document.getElementById('cc-result').textContent", "\"AB\"");
        if (string.Join(",", applied) != "AB") throw new InvalidOperationException("A cancelled OnLatest result applied.");
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 400; i++) { if (condition()) return; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not arrive.");
    }
}
