namespace Helix.WindowTests;

// Hook lifetimes in a real window: ctx.signal aborts on unmount and removes listeners added with it, a changed data-hook name
// replaces the hook, keyed moves keep it mounted, and failing lifecycle callbacks (async ones too) are reported with the hook's name.
internal static class HookChecks
{
    internal const string Planted = "Planted hook failure";
    private static readonly List<string> errors = [];

    internal static void Register(DesktopWindow window, ProbeState state)
    {
        window.UnhandledException += e => { if (e.Message.Contains(Planted)) lock (errors) errors.Add(e.Message); };
        window.On("lc", e =>
        {
            state.LifecycleShown = e["show"] == "true";
            state.LifecycleKeys = [.. e["keys"].Split(',', StringSplitOptions.RemoveEmptyEntries)];
            state.SwapHook = e["swap"] is "" ? null : e["swap"];
            state.FailingShown = e["fail"] == "true";
        });
    }

    internal static async Task Run(Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        static string Lc(string keys, string swap, bool fail = false, bool show = true) =>
            $"helix.invoke('lc', {{show: '{(show ? "true" : "false")}', keys: '{keys}', swap: '{swap}', fail: '{(fail ? "true" : "false")}'}})";
        const string Counts = "JSON.stringify([lc.mounts, lc.unmounts, lc.pings, lc.other])";
        const string Ping = "for (const id of ['lc-a', 'lc-b', 'lc-c', 'lc-swap']) lc.els[id]?.dispatchEvent(new Event('ping'))";

        await script(Lc("a,b,c", "tracker"));
        await waitFor("[...document.querySelectorAll('#lc li')].map(x => x.id).join()", "\"lc-a,lc-b,lc-c\"");
        await script(Ping);
        await expect(Counts, "\"[{\\\"lc-a\\\":1,\\\"lc-b\\\":1,\\\"lc-c\\\":1,\\\"lc-swap\\\":1},{},{\\\"lc-a\\\":1,\\\"lc-b\\\":1,\\\"lc-c\\\":1,\\\"lc-swap\\\":1},{}]\"");

        // Keyed moves keep each element and its mounted hook.
        await script(Lc("c,a,b", "tracker"));
        await waitFor("[...document.querySelectorAll('#lc li')].map(x => x.id).join()", "\"lc-c,lc-a,lc-b\"");
        await expect("['lc-a', 'lc-b', 'lc-c'].every(id => document.getElementById(id) === lc.els[id] && !lc.signals[id].aborted)", "true");
        await expect("JSON.stringify([lc.mounts, lc.unmounts])", "\"[{\\\"lc-a\\\":1,\\\"lc-b\\\":1,\\\"lc-c\\\":1,\\\"lc-swap\\\":1},{}]\"");

        // Removing an element unmounts its hook once: its signal is aborted (after unmounted returns) and its listener is gone.
        await script(Lc("c,a", "tracker"));
        await waitFor("JSON.stringify(lc.unmounts)", "\"{\\\"lc-b\\\":1}\"");
        await expect("lc.signals['lc-b'].aborted + '|' + lc.abortedInUnmounted + '|' + lc.signals['lc-a'].aborted", "\"true|false|false\"");

        // A changed data-hook name unmounts the old hook (removing its listener) and mounts the new one on the same element;
        // removing data-hook unmounts it too.
        await script("lc.swapEl = document.getElementById('lc-swap')");
        await script(Lc("c,a", "other"));
        await waitFor("JSON.stringify(lc.other)", "\"{\\\"mounted:lc-swap\\\":1}\"");
        // The new hook starts from the rendered children, not from what the old hook made of them.
        await expect("lc.unmounts['lc-swap'] + '|' + lc.signals['lc-swap'].aborted + '|' + (document.getElementById('lc-swap') === lc.swapEl) + '|' + lc.swapEl.textContent",
            "\"1|true|true|server\"");
        await script("lc.swapEl.textContent = 'other'");
        await script("lc.rendered = false; addEventListener('helixrender', () => lc.rendered = true, {once: true}); helix.invoke('bump')");
        await waitFor("lc.rendered", "true");
        await expect("lc.swapEl.textContent", "\"other\"");
        await script(Lc("c,a", ""));
        await waitFor("JSON.stringify(lc.other)", "\"{\\\"mounted:lc-swap\\\":1,\\\"unmounted:lc-swap\\\":1}\"");
        await script(Ping);
        await expect("JSON.stringify(lc.pings)", "\"{\\\"lc-a\\\":2,\\\"lc-b\\\":1,\\\"lc-c\\\":2,\\\"lc-swap\\\":1}\"");
        await expect("lc.mounts['lc-swap']", "1");

        // Lifecycle failures name the hook and the callback: an async mounted that throws, an updated whose promise rejects,
        // and an unmounted that throws, which still aborts the signal.
        await script(Lc("c,a", "", fail: true));
        await WaitForErrors(1);
        await script("helix.invoke('bump')");
        await WaitForErrors(2);
        await script(Lc("", "", show: false));
        await WaitForErrors(3);
        await expect("lc.failSignal.aborted + '|' + lc.unmounts['lc-a'] + '|' + lc.unmounts['lc-c']", "\"true|1|1\"");
        string[] expected = [$"Hook 'failing' mounted: {Planted} (async mounted)", $"Hook 'failing' updated: {Planted} (rejected updated)", $"Hook 'failing' unmounted: {Planted} (unmounted)"];
        lock (errors)
            if (!errors.SequenceEqual(expected))
                throw new InvalidOperationException("Hook lifecycle errors were: " + string.Join(" / ", errors));
    }

    private static async Task WaitForErrors(int count)
    {
        for (var i = 0; i < 400; i++) { lock (errors) if (errors.Count >= count) return; await Task.Delay(50); }
        lock (errors) throw new InvalidOperationException($"Expected {count} hook lifecycle errors, got: " + string.Join(" / ", errors));
    }
}
