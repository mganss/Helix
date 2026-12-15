namespace Helix.WindowTests;

// Hooks, data-ignore, typed bindings, details/dialog state, extra events, and resources in a real WebView2 window.
internal static class ScriptingChecks
{
    internal const string Planted = "planted failure for the debug overlay";
    private static readonly List<string> consoleLines = [];
    private static readonly string[] DropFiles = CreateDropFiles();
    private static string[] CreateDropFiles()
    {
        // Not under %TEMP%: in some sandboxed shells the shell namespace cannot resolve it, and the data object would be empty.
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "drop-files")).FullName;
        string[] files = [Path.Combine(folder, "first.txt"), Path.Combine(folder, "second file.txt")];
        foreach (var file in files) File.WriteAllText(file, "x");
        return files;
    }

    internal static void Register(DesktopWindow window, ProbeState state)
    {
        window.ConsoleMessage += (level, text) => { lock (consoleLines) consoleLines.Add(level + ": " + text); };
        window.On("explode", _ => throw new InvalidOperationException(Planted));
        window.On("dropped", e => state.Dropped = string.Join("|", e.Files.Select(Path.GetFileName)) + "@" + e["zone"]);
        // Runs on the UI thread, where the window's OLE drop target lives.
        window.On("simulate-drop", async (e, token) => state.DropEffects = await DropSimulation.DropAsync(
            System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle, DropFiles, int.Parse(e["x"]), int.Parse(e["y"]), uint.Parse(e["allowed"])));
        window.On("drag-out", async (_, _) => state.DraggedOut = (await window.StartDragAsync(DropFiles)).ToString());
        window.Bind("volume", (double v) => state.Volume = v);
        window.Bind("index", (int v) => state.Index = v);
        window.On("down", _ => state.Count("down"));
        window.On("up", _ => state.Count("up"));
        window.On("hooked", e => state.Count($"hook-{e.Hook}-{e["id"]}-{e["note"]}"));
        window.On("bump", _ => { state.Generation++; });
        window.On("hide-hook", _ => state.ShowHook = false);
        window.On("details", e => state.DetailsOpen = e["open"] == "true");
        window.On("toggled", e => state.Count($"toggled-{e.Open}"));
        window.On("insert", _ => state.InsertModal = true);
        window.On("dismiss", _ => { state.InsertModal = false; state.Count("dismiss"); });
        window.On("modal", e => state.ModalOpen = e["open"] == "true");
        window.On("modal-closed", _ => { state.ModalOpen = false; state.Count("modalclosed"); });
        window.MapResources("dyn/", path => ResourceResponse.Text("hello " + path));
        window.MapResources("dyn/deep/", path => ResourceResponse.Text("deep " + path));
        window.MapResources("slow/", async (path, token) => { await Task.Delay(200, token); return ResourceResponse.Text("slow " + path); });
        window.MapResources("missing/", _ => null);
    }

    internal static async Task Run(DesktopWindow window, ProbeState state, Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        // Typed bindings.
        await script("const v=document.getElementById('volume'); v.value='0.25'; v.dispatchEvent(new Event('input',{bubbles:true})); const i=document.getElementById('index'); i.value='7'; i.dispatchEvent(new Event('input',{bubbles:true}))");
        await Until(() => state.Volume == 0.25 && state.Index == 7, $"typed bindings, were {state.Volume} and {state.Index}");

        // A hook mounts with its props, owns its children, hears signals, updates with new props, and unmounts.
        await waitFor("document.getElementById('hooked').textContent + '|' + document.getElementById('hooked').mounts", "\"hook 0|1\"");
        await script("document.getElementById('ignored').textContent = 'mine'");
        await script("helix.invoke('bump')");
        await waitFor("document.getElementById('hooked').textContent + '|' + document.getElementById('hooked').mounts", "\"hook 1|1\"");
        await expect("document.getElementById('ignored').textContent", "\"mine\"");
        window.Signal("level", 7);
        await waitFor("document.getElementById('hooked').dataset.lastSignal", "\"level=7\"");

        // <details> keeps the user's open state across renders, and follows the model when it changes.
        await script("document.getElementById('details').open = true");
        await waitFor("document.getElementById('log').textContent.includes('toggled-True=1')", "true");
        await script("helix.invoke('bump')");
        await waitFor("document.getElementById('hooked').textContent", "\"hook 2\"");
        await expect("document.getElementById('details').open", "true");
        await expect("document.getElementById('log').textContent.includes('hook-counter-h1-60=1')", "true"); // Sent by the hook's first update.
        await script("helix.invoke('details', {open: 'true'})");
        await script("helix.invoke('details', {open: 'false'})");
        await waitFor("document.getElementById('details').open", "false");

        // A data-modal dialog opens modally; closing it in the page reports back so the model can follow.
        await script("helix.invoke('modal', {open: 'true'})");
        await waitFor("document.getElementById('modal').matches(':modal')", "true");
        await script("document.getElementById('modal').close()");
        await waitFor("document.getElementById('log').textContent.includes('modalclosed=1')", "true");
        await expect("document.getElementById('modal').open", "false");

        // A newly inserted dialog already has open. Promoting it to modal must not queue a close event.
        await script("helix.invoke('insert')");
        await waitFor("!!document.querySelector('#inserted:modal')", "true");
        await script("requestAnimationFrame(() => requestAnimationFrame(() => window.modalReady = true))");
        await waitFor("window.modalReady", "true");
        await expect("!!document.querySelector('#inserted:modal')", "true");
        await script("document.getElementById('inserted').close()");
        await waitFor("document.getElementById('log').textContent.includes('dismiss=1')", "true");

        // pointerdown and pointerup reach on: handlers.
        await script("const p=document.getElementById('press'); p.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true})); p.dispatchEvent(new PointerEvent('pointerup',{bubbles:true}))");
        await script("helix.invoke('bump')");
        await waitFor("document.getElementById('log').textContent.includes('down=1') && document.getElementById('log').textContent.includes('up=1')", "true");

        await script("helix.invoke('hide-hook')");
        await waitFor("String(window.unmountedHooks)", "\"1\"");

        // Drag and drop: files dropped on an on:drop element reach C# with their full paths, through the window's drop target.
        // Sources permit different effects: Explorer offers copy, move and link; some (the desktop, other apps) offer only move or link.
        // The zone takes copy when it may, otherwise what the source permits, so the cursor shows the drop is possible.
        // The simulation drives the window's OLE drop target, so it runs on Windows; Linux gets drops through GTK.
        foreach (var (allowed, expected) in OperatingSystem.IsWindows() ? new[] { (1u, 1), (7u, 1), (2u, 2), (4u, 4) } : [])
        {
            state.Dropped = ""; state.DropEffects = null;
            await script($"const r = document.getElementById('dropzone').getBoundingClientRect(); helix.invoke('simulate-drop', {{x: String(Math.round((r.left + r.width / 2) * devicePixelRatio)), y: String(Math.round((r.top + r.height / 2) * devicePixelRatio)), allowed: '{allowed}'}})");
            for (var wait = 0; wait < 100 && state.Dropped != "first.txt|second file.txt@z1"; wait++) await Task.Delay(50);
            if (state.Dropped != "first.txt|second file.txt@z1")
                throw new InvalidOperationException($"Dropped files (source permits {allowed}) were '{state.Dropped}' with effects {state.DropEffects}..");
            if (state.DropEffects is not { } effects || effects.Over != expected) throw new InvalidOperationException($"Source permitting {allowed}: the drop target reported {state.DropEffects}, expected {expected} while dragging.");
        }
        // Outside a drop zone the cursor shows that nothing can be dropped there.
        state.DropEffects = null;
        if (OperatingSystem.IsWindows()) await script("const r = document.getElementById('press').getBoundingClientRect(); helix.invoke('simulate-drop', {x: String(Math.round((r.left + r.width / 2) * devicePixelRatio)), y: String(Math.round((r.top + r.height / 2) * devicePixelRatio)), allowed: '7'})");
        if (OperatingSystem.IsWindows()) await Until(() => state.DropEffects is not null, "Drop outside a zone");
        if (OperatingSystem.IsWindows() && state.DropEffects is not { Over: 0 }) throw new InvalidOperationException($"Outside a drop zone the target reported {state.DropEffects}, expected no effect.");

        // Dragging files out: on:dragstart replaces the page's own drag (prevented) with the native one the handler starts. A
        // drag the page starts from script has no mouse button held, so none starts and the handler gets DragEffect.None at once.
        // Helix.Smoke --drag-out drags with the real mouse.
        state.DraggedOut = "";
        await expect("(() => { const e = new DragEvent('dragstart', {bubbles: true, cancelable: true}); document.getElementById('dragsource').firstChild.dispatchEvent(e); return e.defaultPrevented; })()", "true");
        await Until(() => state.DraggedOut == "None", "a dragstart without a mouse button held");
        await expect("(() => { const e = new DragEvent('dragstart', {bubbles: true, cancelable: true}); document.getElementById('press').dispatchEvent(e); return e.defaultPrevented; })()", "false");

        // Debug mode: page console output reaches C#, and a C# exception is shown over the page until clicked.
        await script("console.warn('probe', {n: 1}, 2)");
        await Until(() => { lock (consoleLines) return consoleLines.Contains("warn: probe {\"n\":1} 2"); }, "Console forwarding");
        await script("helix.invoke('explode').catch(() => {})");
        await waitFor("(document.getElementById('helix-error-overlay')?.textContent ?? '').includes('" + Planted + "')", "true");
        await script("document.getElementById('helix-error-overlay').click()");
        await waitFor("!!document.getElementById('helix-error-overlay')", "false");

        // Resources: handlers by longest prefix, async handlers, a 404, embedded assets, then the asset folder.
        await script("""
            window.fetched = null;
            (async () => {
                const text = async url => { const r = await fetch(url); return r.status + ' ' + (r.headers.get('content-type') || '').split(';')[0] + ' ' + (await r.text()).trim(); };
                window.fetched = [await text('/dyn/a%20b?x=1'), await text('/dyn/deep/c'), await text('/slow/z'), await text('/missing/q'),
                    await text('/sub%20dir/probe.css'), await text('/file.txt'), await text('/%2e%2e%2fHelix.WindowTests.dll'), await text('/nothing.txt')].join('|');
            })();
            """);
        await waitFor("window.fetched", "\"200 text/plain hello a b|200 text/plain deep c|200 text/plain slow z|404 text/plain Not found|200 text/css .probe { color: red; }|200 text/plain from the asset folder|404 text/plain Not found|404 text/plain Not found\"");
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 100; i++) { if (condition()) return; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not happen.");
    }
}
