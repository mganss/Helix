using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// AfterRender in a real window: focus and scrolling reach elements that the render just created, each callback applies only
// its own effects, failed and cancelled ones apply none, and a missing element is a diagnostic.
internal static class EffectChecks
{
    internal const string Planted = "Planted effect failure.";
    private static readonly List<HelixDiagnostic> reported = [];
    private static TaskCompletionSource gate = new();
    private static HotKey? hotKey;
    private static string? earlyFocus;

    internal static void Register(DesktopWindow window, ProbeState state)
    {
        var fx = window.AfterRender;
        window.Diagnostic += d => { if (d.Code == "missing-element") lock (reported) reported.Add(d); };
        window.On("fx-show", _ => { state.EffectsShown = true; fx.Focus("fx-new"); });
        window.On("fx-hide", _ => { state.EffectsShown = state.EffectRegionShown = false; state.EffectIds.Clear(); });
        window.On("fx-region", _ => { state.EffectRegionShown = true; fx.Focus("fx-region-input"); }, refresh: "fx");
        window.On("fx-lines", _ => { for (var i = 0; i < 30; i++) state.EffectLines.Add("line " + state.EffectLines.Count); fx.ScrollToEnd("fx-log"); });
        window.On("fx-far", _ => fx.ScrollIntoView("fx-far"));
        window.On("fx-missing", _ => fx.Focus("fx-missing"));
        window.On("fx-fail", _ => { fx.Focus("fx-new"); throw new InvalidOperationException(Planted); });
        window.On("fx-slow", async (_, ct) => { fx.Focus("fx-new"); await Task.Delay(Timeout.Infinite, ct); });
        window.On("fx-a", async (_, _) => { fx.Focus("fx-a"); await gate.Task; fx.Focus("fx-new"); });
        window.On("fx-b", _ => fx.Focus("fx-b"));
        window.On("fx-none", _ => { state.EffectCount++; fx.Focus("fx-new"); }, refresh: Refresh.None);
        window.On("fx-add", e => { state.EffectIds.Add(e["id"]); fx.Focus(e["id"]); });
        window.On("fx-delay", e => state.RenderDelay = int.Parse(e["ms"]));
        window.On("fx-early", async (_, _) =>
        {
            state.EffectIds.Add("fx-late");
            fx.Focus("fx-late");
            await window.RefreshAsync(); // Renders, but must not apply the effects yet.
            earlyFocus = await window.ExecuteScriptAsync("document.activeElement.id");
        });
        if (!OperatingSystem.IsLinux()) window.On("fx-hotkey", _ => hotKey = window.AddHotKey(HotKeys, () => { state.EffectIds.Add("fx-hot"); fx.Focus("fx-hot"); }));
    }

    internal static async Task Run(DesktopWindow window, ProbeState state, nint main, Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        const string blur = "document.activeElement?.blur()";
        // A page render creates the element that is then focused.
        // Logs focus calls rather than focus events, which a window without system focus (a hidden desktop) may not get.
        await script("window.fxFocus = []; const focus = HTMLElement.prototype.focus; HTMLElement.prototype.focus = function (...a) { if (this.id.startsWith('fx-')) fxFocus.push(this.id); return focus.apply(this, a); }; " + blur);
        await script("helix.invoke('fx-show')");
        await waitFor("document.activeElement.id", "\"fx-new\"");
        // So does a region render.
        await script(blur + "; helix.invoke('fx-region')");
        await waitFor("document.activeElement.id", "\"fx-region-input\"");
        // Scrolling to the end of new content, and into view.
        await script("helix.invoke('fx-lines')");
        await waitFor("(()=>{const l=document.getElementById('fx-log');return l.scrollTop > 0 && l.scrollTop + l.clientHeight >= l.scrollHeight - 1})()", "true");
        await script("helix.invoke('fx-far')");
        await waitFor("document.getElementById('fx-far-box').scrollTop > 300", "true");

        // A missing element is a diagnostic, in the page and in C#.
        await script("helix.invoke('fx-missing')");
        await waitFor("helix.diagnostics().filter(d => d.code === 'missing-element').map(d => d.element + ':' + d.severity).join()", "\"fx-missing:warning\"");
        await Until(() => { lock (reported) return reported is [{ ElementId: "fx-missing", Severity: DiagnosticSeverity.Warning }]; }, "The missing-element diagnostic");
        await script("document.getElementById('helix-error-overlay')?.remove()");

        // A failed or cancelled handler applies nothing. Effects come before the reply, so the reply is a safe point to look.
        await script(blur + "; window.fxDone = ''; helix.invoke('fx-fail').then(() => fxDone = 'ok', () => fxDone = 'failed')");
        await waitFor("fxDone", "\"failed\"");
        await expect("document.activeElement.id", "\"\"");
        await script("helix.invoke('fx-slow').then(() => fxDone = 'slow')");
        await Task.Delay(150);
        await script("helix.invoke('cancel/fx-slow')");
        await waitFor("fxDone", "\"slow\"");
        await expect("document.activeElement.id", "\"\"");

        // Overlapping handlers keep their own effects: B finishes while A waits, A queues more after B, and each handler's
        // effects apply when it ends.
        gate = new();
        await script("fxFocus = []; helix.invoke('fx-a').then(() => fxDone = 'a')");
        await Task.Delay(150);
        await script("helix.invoke('fx-b')");
        await waitFor("fxFocus.join()", "\"fx-b\"");
        gate.TrySetResult();
        await waitFor("fxDone + '|' + fxFocus.join()", "\"a|fx-b,fx-a,fx-new\"");

        // Refresh.None applies effects at once, without a render.
        await script(blur);
        await script("helix.invoke('fx-none')");
        await waitFor("document.activeElement.id", "\"fx-new\"");
        await expect("document.getElementById('fx-count').textContent", "\"0\"");
        if (state.EffectCount != 1) throw new InvalidOperationException("The no-render action did not run.");

        // Coalesced renders: three handlers queued behind a slow render share one render, and each effect follows it.
        var renders = Volatile.Read(ref state.Renders);
        await script("fxFocus = []; helix.invoke('fx-delay', {ms: '300'}); for (const id of ['fx-c1', 'fx-c2', 'fx-c3']) helix.invoke('fx-add', {id})");
        await waitFor("fxFocus.join()", "\"fx-c1,fx-c2,fx-c3\"");
        if (Volatile.Read(ref state.Renders) - renders != 2) throw new InvalidOperationException($"Expected the three renders to coalesce into one after the slow one, rendered {state.Renders - renders} times.");
        await script("helix.invoke('fx-delay', {ms: '0'})");

        // A RefreshAsync inside the handler does not apply its effects early.
        await script(blur + "; helix.invoke('fx-early').then(() => fxDone = 'early')");
        await waitFor("fxDone + '|' + document.activeElement.id", "\"early|fx-late\"");
        if (earlyFocus != "\"\"") throw new InvalidOperationException("Effects were applied by a RefreshAsync inside the handler; focus was " + earlyFocus);

        // A hotkey handler (WM_HOTKEY posted directly, so it needs no real input) renders and then focuses.
        if (OperatingSystem.IsWindows()) await HotKeyEffects(window, script, waitFor, blur, main);

        // Outside a handler there is nothing to attach effects to.
        try { window.AfterRender.Focus("fx-new"); throw new InvalidOperationException("AfterRender outside a handler was accepted."); }
        catch (InvalidOperationException e) when (e.Message.StartsWith("AfterRender works only", StringComparison.Ordinal)) { }
        lock (reported) if (reported.Count != 1) throw new InvalidOperationException("Unexpected missing elements: " + string.Join("; ", reported));

        await script("helix.invoke('fx-hide')");
        await waitFor("!!document.getElementById('effects')", "false");
    }
    private static async Task HotKeyEffects(DesktopWindow window, Func<string, Task> script, Func<string, string, Task> waitFor, string blur, nint main)
    {
        if (RegisterHotKey(0, 0x7A12, 0x7, 0x84) == 0) throw new InvalidOperationException(HotKeys + " is already taken on this machine.");
        UnregisterHotKey(0, 0x7A12);
        await script(blur + "; helix.invoke('fx-hotkey')");
        for (var i = 0; i < 100 && Volatile.Read(ref hotKey) is null; i++) await Task.Delay(50);
        PostMessage(main, 0x312, (nuint)hotKey!.Id, 0);
        await waitFor("document.activeElement.id", "\"fx-hot\"");
        hotKey.Dispose();
    }

    private const string HotKeys = "ctrl+alt+shift+F21";
    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 100; i++) { if (condition()) return; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not arrive.");
    }
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern int PostMessage(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern int RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern int UnregisterHotKey(nint window, int id);
}
