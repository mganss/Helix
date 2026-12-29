using Helix;

// Drives the bridge's on: attributes and reconciler in a real WebView2 window. Exit code 0 = pass.
namespace Helix.WindowTests;

internal static class Program
{
    // A first page that throws ends Run with what it threw, also where the app cancels closing.
    private static void CheckFailingFirstPage()
    {
        const string planted = "The first page failed.";
        var failing = new DesktopWindow(new WindowOptions { Title = "Helix failing page", AppId = DesktopChecks.AppId }, () => throw new InvalidOperationException(planted));
        failing.Closing += e => e.Cancel = true;
        try { failing.Run(); }
        catch (InvalidOperationException e) when (e.Message == planted) { return; }
        throw new InvalidOperationException("Run did not throw what the first page threw.");
    }

    // A window hidden while its first page loads (as an app that hides to the tray on close does) stays hidden.
    private static void CheckHiddenWhileLoading()
    {
        DesktopWindow window = null!;
        window = new DesktopWindow(new WindowOptions { Title = "Helix hidden while loading", AppId = DesktopChecks.AppId, ShowBeforeLoad = true },
            () => { window.Hide(); return Task.FromResult("<!doctype html><title>hidden</title>"); });
        bool? visible = null;
        _ = window.Ready.WaitAsync(TimeSpan.FromSeconds(20)).ContinueWith(ready =>
        {
            if (ready.IsCompletedSuccessfully) visible = window.IsVisible;
            _ = window.CloseAsync();
        }, TaskScheduler.Default);
        window.Run();
        if (visible != false) throw new InvalidOperationException($"A window hidden while loading: visible at Ready was {visible?.ToString() ?? "never read"}.");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        // Windows (or NotificationChecks, through COM) starts the app for a notification click after it exited.
        if (args.Contains(NotificationChecks.LaunchArgument) && NotificationChecks.Expecting) return NotificationChecks.RunActivated();
        // A later launch (started by DesktopChecks) forwards its arguments to this instance and exits.
        if (args is ["--forward", .. var rest]) return SingleInstance.Claim(DesktopChecks.AppId, rest) ? 1 : 0;
        // A link with the scheme DesktopChecks registers, opened through the shell.
        if (args is [var link] && link.StartsWith(DesktopChecks.Scheme + ":", StringComparison.Ordinal)) return SingleInstance.Claim(DesktopChecks.AppId, args) ? 1 : 0;
        if (!SingleInstance.Claim(DesktopChecks.AppId)) { Console.WriteLine("FAIL: another window test run is active."); return 1; }
        var manual = args.Contains("--manual") || args.Contains(NotificationChecks.LaunchArgument); // Only the manual app shows toasts a person clicks.
        var state = new ProbeState();
        if (OperatingSystem.IsWindows() && !manual) { CheckFailingFirstPage(); CheckHiddenWhileLoading(); }
        bool? shownAtFirstRender = null;
        DesktopWindow window = null!;
        window = new DesktopWindow(new WindowOptions
            {
                ShowBeforeLoad = !manual,
                Title = manual ? "Helix manual test" : "Helix window tests", AppId = DesktopChecks.AppId, PlacementKey = manual ? "manual" : null,
                NotificationLaunchArgument = NotificationChecks.LaunchArgument,
                AssetDirectory = Path.Combine(AppContext.BaseDirectory, "assets"), EmbeddedAssets = typeof(Program).Assembly,
                Debug = !manual, // Manual testing sees the app as shipped: no dev tools, edit-only context menus.
            },
            async () =>
            {
                state.Renders++;
                shownAtFirstRender ??= window.IsVisible;
                if (state.RenderDelay > 0) await Task.Delay(state.RenderDelay); // Lets EffectChecks coalesce renders.
                return await new Helix.WindowTests.Views.Events { State = state }.RenderAsync();
            });
        foreach (var name in new[] { "outer", "inner", "self", "palette", "enter", "tap", "dbl" })
            window.On(name, _ => state.Count(name));
        window.On("aux", e => state.Count($"aux{e["rowId"]}b{e.Button}"));
        window.On("search", async (e, ct) =>
        {
            await Task.Delay(120, ct); // Leaves a render for an older value in flight while typing continues.
            state.Query = e.Value ?? "";
            state.Count("search");
        });
        window.On("status", _ => state.Status = "busy", refresh: "status");
        window.On("items", e => state.Items = [.. e["order"].Split(',', StringSplitOptions.RemoveEmptyEntries)]);
        if (manual)
        {
            ManualMode.Register(window, state);
            window.Run();
            return 0;
        }
        // On Linux and macOS the bridge, reconciler and page-side checks run as on Windows; the Win32, COM and UI Automation modules
        // give way to LinuxChecks and MacChecks.
        var linux = OperatingSystem.IsLinux();
        var windows = OperatingSystem.IsWindows(); // macOS runs the shared checks, as Linux does, without the Win32 modules.
        if (windows) DesktopChecks.Register(window);
        if (windows) NotificationChecks.Register(window);
        ScriptingChecks.Register(window, state);
        FormChecks.Register(window, state);
        DiagnosticChecks.Register(window, state);
        EffectChecks.Register(window, state);
        ConcurrencyChecks.Register(window, state);
        TraceChecks.Register(window, state);
        HookChecks.Register(window, state);
        if (windows) PowerChecks.Register(window, state);
        if (linux) LinuxChecks.Register(window, state);
        if (OperatingSystem.IsMacOS()) MacChecks.Register(window, state);
        PrintChecks.Register(window);
        if (windows) MenuBarChecks.Register(window);
        var failures = new List<string>();
        window.UnhandledException += e => { if (e.Message != ScriptingChecks.Planted && e.Message != EffectChecks.Planted && !e.Message.Contains(HookChecks.Planted)) failures.Add(e.ToString()); };

        var windowThread = Environment.CurrentManagedThreadId;
        var runReturned = false;
        var test = Task.Run(async () =>
        {
            try
            {
                await window.Ready.WaitAsync(TimeSpan.FromSeconds(20));

                // At Ready the window is shown and has given the page its focus: without a focus ring, and not taking it back from
                // an element the app focuses then.
                if (!window.IsVisible) throw new InvalidOperationException("Ready completed before the window was shown.");
                if (windows && shownAtFirstRender != true) throw new InvalidOperationException("ShowBeforeLoad: the first page was rendered before the window was on screen.");
                await Expect("document.activeElement === document.body && !document.querySelector(':focus-visible')", "true");
                await Script("document.getElementById('search').focus()");
                await Task.Delay(500);
                await Expect("document.activeElement.id", "\"search\"");
                await Script("document.getElementById('search').blur()");

                if (windows) await DesktopChecks.CheckClientSize(window);
                if (args.Contains("--client-size-only")) return;
                await DiagnosticChecks.RunAtStart(Script, Expect, WaitFor);

                // Debounce, and a model update for an older value never overwrites newer typing in the focused field.
                await Script("const s=document.getElementById('search'); s.focus(); s.value='a'; s.dispatchEvent(new Event('input',{bubbles:true}))");
                await Task.Delay(170);
                // The next two edits are 30 ms apart in the page, whatever a script call from here takes.
                await Script("const s=document.getElementById('search'); s.value='ab'; s.dispatchEvent(new Event('input',{bubbles:true})); setTimeout(() => { s.value='abc'; s.dispatchEvent(new Event('input',{bubbles:true})); }, 30)");
                await Task.Delay(60);
                for (var i = 0; i < 12; i++)
                {
                    await Task.Delay(50);
                    await Expect("document.getElementById('search').value + '|' + document.activeElement.id", "\"abc|search\"");
                }
                await WaitFor("document.getElementById('log').textContent", "\"q=abc search=2\"");

                // .stop ends bubbling; without it the outer handler runs too.
                await Script("document.getElementById('inner').click()");
                await WaitFor("document.getElementById('log').textContent", "\"q=abc inner=1 search=2\"");
                await Script("document.getElementById('bubble').click()");
                await WaitFor("document.getElementById('log').textContent", "\"q=abc inner=2 outer=1 search=2\"");

                // .self ignores events from children.
                await Script("document.getElementById('child').click(); document.getElementById('self').click()");
                await WaitFor("document.getElementById('log').textContent", "\"q=abc inner=2 outer=1 search=2 self=1\"");

                // Key filters and modifier keys.
                // On macOS .ctrl is ⌘ (metaKey), and the Control key alone does not match it.
                var ctrlKey = OperatingSystem.IsMacOS() ? "metaKey" : "ctrlKey";
                if (OperatingSystem.IsMacOS()) await Script("document.getElementById('keys').dispatchEvent(new KeyboardEvent('keydown',{key:'k',ctrlKey:true,bubbles:true}))");
                await Script($"const k=document.getElementById('keys'); k.dispatchEvent(new KeyboardEvent('keydown',{{key:'k',bubbles:true}})); k.dispatchEvent(new KeyboardEvent('keydown',{{key:'k',{ctrlKey}:true,bubbles:true}})); k.dispatchEvent(new KeyboardEvent('keydown',{{key:'Enter',bubbles:true}}))");
                await WaitFor("document.getElementById('log').textContent", "\"q=abc enter=1 inner=2 outer=1 palette=1 search=2 self=1\"");

                // Throttle: the first click fires at once, the last of a burst fires when the interval ends.
                await Script("const t=document.getElementById('throttle'); t.click(); t.click(); t.click()");
                await WaitFor("document.getElementById('log').textContent", "\"q=abc enter=1 inner=2 outer=1 palette=1 search=2 self=1 tap=2\"");

                // dblclick, auxclick, data-value-* names and the pointer button.
                await Script("const d=document.getElementById('dbl'); d.dispatchEvent(new MouseEvent('dblclick',{bubbles:true})); d.dispatchEvent(new MouseEvent('auxclick',{bubbles:true,button:1}))");
                await WaitFor("document.getElementById('log').textContent", "\"q=abc aux7b1=1 dbl=1 enter=1 inner=2 outer=1 palette=1 search=2 self=1 tap=2\"");

                // Keyed children: inserts, removals and moves keep each key's element (marked here) and the right order.
                await Script("for (const li of document.querySelectorAll('#keyed li')) li.mark = li.dataset.key");
                foreach (var order in new[] { "x,a,b,c", "a,x,c", "c,y,a", "a,b,c,d,e", "e,d,c,b,a", "" })
                {
                    await Script($"helix.invoke('items', {{order: '{order}'}})");
                    await WaitFor("[...document.querySelectorAll('#keyed li')].map(x=>x.dataset.key + '=' + x.textContent).join()",
                        "\"" + string.Join(",", order.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(k => k + "=" + k)) + "\"");
                    await Expect("[...document.querySelectorAll('#keyed li')].every(x => x.mark === undefined || x.mark === x.dataset.key)", "true");
                }

                // A region refresh replaces only the region; the rest of the page sees no mutation.
                await Script("window.outsideMutations=0; const region=document.querySelector('[data-region=status]'); new MutationObserver(list=>{for(const m of list) if(!region.contains(m.target)) window.outsideMutations++;}).observe(document.body,{subtree:true,childList:true,characterData:true,attributes:true}); document.getElementById('status-button').click()");
                await WaitFor("document.getElementById('status').textContent", "\"busy\"");
                await Expect("window.outsideMutations + '|' + document.getElementById('outside').textContent", "\"0|outside idle\"");

                // Signals: 500 values from a background thread arrive as a few frames, not 500 updates.
                await Script("window.levelMutations=0; new MutationObserver(l=>window.levelMutations+=l.length).observe(document.getElementById('level'),{childList:true,characterData:true,subtree:true})");
                for (var i = 0; i < 500; i++) window.Signal("level", i);
                window.Signal("hot", true);
                await WaitFor("(()=>{const e=document.getElementById('level');return [e.textContent,e.style.getPropertyValue('--level'),e.getAttribute('aria-valuenow'),e.classList.contains('hot')].join()})()", "\"499,499,499,true\"");
                await Expect("window.levelMutations < 60", "true");
                // A page render puts the server markup back, then reapplies the latest signal values.
                await Script("document.getElementById('inner').click()");
                await WaitFor("document.getElementById('log').textContent", "\"q=abc aux7b1=1 dbl=1 enter=1 inner=3 outer=1 palette=1 search=2 self=1 tap=2\"");
                await Expect("document.getElementById('level').textContent + '|' + document.getElementById('outside').textContent", "\"499|outside busy\"");

                // Virtual list: 10,000 rows, a few in the DOM; scrolling far renders the rows there.
                await Expect("document.querySelectorAll('[data-region=rows] tr[data-key]').length <= 60", "true");
                await Expect("document.getElementById('scroller').scrollHeight >= 200000", "true");
                await Script("document.getElementById('scroller').scrollTop = 100000");
                await WaitFor("!!document.querySelector('tr[data-key=\"row-5005\"]')", "true");
                await Expect("document.querySelectorAll('[data-region=rows] tr[data-key]').length < 200 && document.getElementById('scroller').scrollTop === 100000", "true");
                await Expect("(()=>{const s=document.getElementById('scroller'),r=document.querySelector('tr[data-key=\"row-5000\"]');return Math.round(r.getBoundingClientRect().top - s.getBoundingClientRect().top)})()", "0");

                var main = !windows ? 0 : DesktopChecks.Find(window.Title);
                await window.InvokeAsync(async () =>
                {
                    await Task.Yield();
                    if (Environment.CurrentManagedThreadId != windowThread) throw new InvalidOperationException("InvokeAsync left the window thread.");
                    state.Count("invoked");
                });
                await WaitFor("document.getElementById('log').textContent.includes('invoked=1')", "true");
                await ScriptingChecks.Run(window, state, Script, Expect, WaitFor);
                await HookChecks.Run(Script, Expect, WaitFor);
                if (windows) await FormChecks.Run(window, state, main, Script, Expect, WaitFor);
                await DiagnosticChecks.Run(Script, Expect, WaitFor);
                await EffectChecks.Run(window, state, main, Script, Expect, WaitFor);
                await ConcurrencyChecks.Run(state, Script, Expect, WaitFor);
                await TraceChecks.Run(window, Script, Expect, WaitFor);
                await HotReloadChecks.Run(window, state, Script, Expect, WaitFor);
                if (!windows)
                {
                    await FindChecks.Run(window, state, WaitFor);
                    if (linux) await LinuxChecks.Run(window, state, Script, Expect, WaitFor);
                    else await MacChecks.Run(window, state, Script, Expect, WaitFor);
                    return;
                }
                await PowerChecks.Run(window, state, main, WaitFor);
                await NotificationChecks.Run(window, state);
                await PrintChecks.Run(window, Script);
                await FindChecks.Run(window, state, WaitFor);
                await MenuBarChecks.Run(window, Script);
                await DesktopChecks.Run(window, Script, Expect);
                await DesktopChecks.RunLast(window, Script, () => Volatile.Read(ref runReturned));
            }
            catch (Exception e) { failures.Add(e.ToString()); }
            finally { if (!window.Closed.IsCancellationRequested) _ = window.CloseAsync(); DesktopChecks.CloseSecond(); }
        });
        window.Run();
        Volatile.Write(ref runReturned, true);
        if (DesktopChecks.Second is { Completion.IsCompleted: false }) failures.Add("Run returned while a top-level window was still open.");
        test.GetAwaiter().GetResult();
        if (args.Contains("--client-size-only")) { Console.WriteLine(failures.Count == 0 ? "PASS: native client CSS size and render preservation" : "FAIL: " + string.Join(Environment.NewLine, failures)); return failures.Count == 0 ? 0 : 1; }
        if (!windows)
        {
            Console.WriteLine(failures.Count == 0 ? $"PASS ({(linux ? "Linux" : "macOS")}): on: debounce, throttle, stop, self, key filters, modifiers, dblclick, auxclick, values; keyed insert, move, remove; region refresh; signals; virtual list; scripting, hooks, diagnostics, after-render effects, concurrency, tracing, hot reload, find in page" + "; " + (linux ? LinuxChecks.Summary : MacChecks.Summary) : "FAIL: " + string.Join(Environment.NewLine, failures));
            return failures.Count == 0 ? 0 : 1;
        }
        Console.WriteLine(failures.Count == 0 ? "PASS: on: debounce, throttle, stop, self, key filters, modifiers, dblclick, auxclick, values; focused field keeps newer typing; keyed insert, move, remove; region refresh; signals; virtual list; after-render effects; ignored and latest-wins actions; tracing; hot reload of assets, views and scripts; typed binds, hooks and their lifetimes, data-ignore, debug console and overlay, file drop, dragstart for dragging files out, textarea, select, multi-select, rapid input, IME composition, change bindings, file input, multi-value submit, links, browser settings, edit-only context menus, details and modal dialog state, pointer events, resources, diagnostics; accessibility (UI Automation), touch tap and pan, pen, window control, closing, theme, top-level, owned and modal windows, main window closing first, hotkeys, taskbar badges, placement, system frame, backdrop fallback, menus, menu bar (dark and light), message box, file dialogs, tray, notifications, power and session events, logoff, printing (PDF output, print dialog, window.print()), find in page, single instance, protocol links, taskbar flash, clipboard" + (ThemeCheck.Ran ? ", theme change at run time" : "") + InputDesktop.Summary : "FAIL: " + string.Join(Environment.NewLine, failures));
        return failures.Count == 0 ? 0 : 1;

        async Task Script(string code) => await window.ExecuteScriptAsync("{" + code + "}"); // A block, so const names can repeat across calls.
        async Task Expect(string expression, string expected)
        {
            var actual = await window.ExecuteScriptAsync(expression);
            if (actual != expected) throw new InvalidOperationException($"Expected {expression} to be {expected}, was {actual}.");
        }
        async Task WaitFor(string expression, string expected)
        {
            var actual = "";
            for (var i = 0; i < 400; i++)
            {
                if ((actual = await window.ExecuteScriptAsync(expression)) == expected) return;
                await Task.Delay(50);
            }
            throw new InvalidOperationException($"Expected {expression} to be {expected}, was {actual}.");
        }
    }
}

public sealed class ProbeState
{
    private readonly SortedDictionary<string, int> counts = new(StringComparer.Ordinal);
    public string Query { get; set; } = "";
    public string Status { get; set; } = "idle";
    public List<string> Items { get; set; } = ["a", "b", "c"];
    public double Volume { get; set; } = 0.5;
    public int Index { get; set; }
    public bool ShowHook { get; set; } = true;
    public int Generation { get; set; }
    public string HookProps => "{\"n\":" + Generation + "}";
    public bool LifecycleShown { get; set; }
    public List<string> LifecycleKeys { get; set; } = [];
    public string? SwapHook { get; set; }
    public bool FailingShown { get; set; }
    public bool DetailsOpen { get; set; }
    public bool InsertModal { get; set; }
    public bool ModalOpen { get; set; }
    public string Dropped { get; set; } = "";
    public string DraggedOut { get; set; } = "";
    public string Notes { get; set; } = "";
    public string Choice { get; set; } = "a";
    public string Several { get; set; } = "";
    public string Submitted { get; set; } = "";
    public string Draft { get; set; } = "";
    public bool Urgent { get; set; }
    public string Composed { get; set; } = "";
    public string Quiet { get; set; } = "keep";
    public string Silent { get; set; } = "";
    // Composition and BindingUpdate.Change: each setter call appends "value;" to its log.
    public string Ime { get; set; } = "";
    public string ImeLog { get; set; } = "";
    public string Lazy { get; set; } = "";
    public string LazyLog { get; set; } = "";
    public double LazyCount { get; set; }
    public bool LazyCheck { get; set; }
    public string LazySeen { get; set; } = "";
    public bool Manual { get; set; }
    public bool HotAssets { get; set; }
    public bool Mistakes { get; set; }
    public int Renders, RenderDelay, ExportRuns;
    public string LatestResult { get; set; } = "";
    public string TracePayload { get; set; } = "";
    public string? FindText { get; set; }
    public FindStatus Find { get; set; }
    public bool EffectsShown { get; set; }
    public bool EffectRegionShown { get; set; }
    public int EffectCount { get; set; }
    public List<string> EffectIds { get; } = [];
    public List<string> EffectLines { get; } = [];
    public List<string> ManualLog { get; } = [];
    public (int Over, int Drop)? DropEffects { get; set; }
    public List<int> Rows { get; } = [.. Enumerable.Range(0, 10_000)];
    public void Count(string name) => counts[name] = counts.GetValueOrDefault(name) + 1;
    public string Log => string.Join(" ", new[] { "q=" + Query }.Concat(counts.Select(c => $"{c.Key}={c.Value}")));
}
