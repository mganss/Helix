using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// Textarea, select, multi-value fields, file inputs, rapid input during a running action, links, and browser settings.
internal static class FormChecks
{
    internal static readonly List<string> Links = [];
    private static int choiceBinds;
    private static readonly string DocFile = CreateDoc();
    private static string CreateDoc()
    {
        // Not under %TEMP%, which the shell cannot resolve in some sandboxed shells.
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "chosen-files")).FullName, "chosen doc.txt");
        File.WriteAllText(path, "x");
        return path;
    }

    internal static void Register(DesktopWindow window, ProbeState state)
    {
        window.Bind("notes", (string v) => state.Notes = v);
        window.Bind("choice", (string v) => { state.Choice = v; Interlocked.Increment(ref choiceBinds); });
        window.Bind("several", (string[] v) => state.Several = string.Join(",", v));
        window.On("set-form", e => { state.Notes = e["notes"]; state.Choice = e["choice"]; });
        window.On("multi", e => state.Submitted = string.Join(",", e.GetAll("tags")) + "|" + string.Join(",", e.Files.Select(Path.GetFileName)));
        window.On("slow", async (e, token) => { await Task.Delay(400, token); state.Count("slow"); });
        // The view always renders an empty draft and an unchecked box: a submit clears them, as a form post would.
        window.On("compose", e => state.Composed = e["draft"] + "|" + e["urgent"]);
        // Renders only a region, so the page's last rendered value for the field stays "keep" while the model follows the input.
        window.Bind("quiet", (string v) => state.Quiet = v, refresh: "status");
        window.On("quiet-reset", _ => state.Quiet = "keep");
        // No automatic render: input and actions only update state until something refreshes.
        window.Bind("silent", (string v) => state.Silent = v, refresh: Refresh.None);
        window.On("silent-edit", e => state.Silent = e["text"], refresh: Refresh.None);
        // Composition: the setter sees committed text only. BindingUpdate.Change: values arrive when the field commits.
        window.Bind("ime", (string v) => { state.Ime = v; state.ImeLog += v + ";"; });
        window.On("ime-model", e => state.Ime = e["text"]);
        window.Bind("lazy", (string v) => { state.Lazy = v; state.LazyLog += v + ";"; }, update: BindingUpdate.Change);
        window.Bind("lazyCount", (double v) => { state.LazyCount = v; state.LazyLog += "#" + v.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";"; }, update: BindingUpdate.Change);
        window.Bind("lazyCheck", (bool v) => { state.LazyCheck = v; state.LazyLog += "check " + v + ";"; }, update: BindingUpdate.Change);
        window.Bind("lazyPick", (string v) => state.LazyLog += "pick " + v + ";", update: BindingUpdate.Change);
        window.On("lazy-submit", e => state.LazySeen = "submit " + state.Lazy + "|" + e["imeForm"]);
        window.On("lazy-enter", _ => state.LazySeen = "enter " + state.Lazy);
        window.LinkOpening += args => { lock (Links) Links.Add(args.Uri); args.Cancel = true; }; // Keeps the test from opening a browser.
    }

    internal static async Task Run(DesktopWindow window, ProbeState state, nint main, Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        // Textarea: typing binds; a model change reaches it even while focused.
        await script("const t=document.getElementById('notes'); t.focus(); t.value='line 1\\nline 2'; t.dispatchEvent(new Event('input',{bubbles:true}))");
        await Until(() => state.Notes == "line 1\nline 2", "textarea binding");
        await script("helix.invoke('set-form', {notes: '', choice: 'c'})");
        await waitFor("document.getElementById('notes').value + '|' + (document.activeElement.id) + '|' + document.getElementById('choice').value", "\"|notes|c\"");
        // Select: a user's choice binds. The browser fires input, then change.
        await script("const s=document.getElementById('choice'); s.value='b'; s.dispatchEvent(new Event('input',{bubbles:true})); s.dispatchEvent(new Event('change',{bubbles:true}))");
        await Until(() => state.Choice == "b", $"select binding, was {state.Choice}");
        // Multi-select binds every selected value.
        await script("const m=document.getElementById('several'); for (const o of m.options) o.selected = o.value !== 'y'; m.dispatchEvent(new Event('input',{bubbles:true}))");
        await Until(() => state.Several == "x,z", $"multi-select binding, was {state.Several}");

        // Rapid typing while a slow action runs: every keystroke applies in order, the last one wins, nothing fails.
        // Renders for earlier keystrokes arrive after the last one was typed; none of them may show an older value.
        await script("window.notesSeen=[]; window.watchNotes=e=>window.notesSeen.push(document.getElementById('notes').value); addEventListener('helixrender', window.watchNotes);" +
            "helix.invoke('slow'); const t=document.getElementById('notes'); t.focus(); for (let i=0;i<200;i++){ t.value='n'+i; t.dispatchEvent(new Event('input',{bubbles:true})); }");
        await Until(() => state.Notes == "n199", $"rapid input, was {state.Notes}");
        await waitFor("document.getElementById('log').textContent.includes('slow=1') && document.getElementById('notes').value", "\"n199\"");
        await expect("removeEventListener('helixrender', window.watchNotes), window.notesSeen.length > 0 && window.notesSeen.every(v => v === 'n199') || window.notesSeen.join()", "true");

        // Unbound fields keep what the user entered when another field's binding renders the page, even unfocused.
        await script("const l=document.getElementById('loose'); l.focus(); l.value='mine'; l.dispatchEvent(new Event('input',{bubbles:true}));" +
            "const c=document.getElementById('loose-check'); c.checked=true; c.dispatchEvent(new Event('input',{bubbles:true}));" +
            "const p=document.getElementById('loose-pick'); p.value='q'; p.dispatchEvent(new Event('input',{bubbles:true})); p.dispatchEvent(new Event('change',{bubbles:true}));" +
            "const r=document.getElementById('loose-r2'); r.checked=true; r.dispatchEvent(new Event('input',{bubbles:true}));" +
            "window.fieldRenders=0; addEventListener('helixrender', () => window.fieldRenders++);" +
            "const t=document.getElementById('notes'); t.focus(); t.value='other'; t.dispatchEvent(new Event('input',{bubbles:true}))");
        await waitFor("(window.fieldRenders > 0) + '|' + ['loose','loose-check','loose-pick','loose-r1','loose-r2'].map(id => { const f=document.getElementById(id); return f.type === 'checkbox' || f.type === 'radio' ? f.checked : f.value; }).join()",
            "\"true|mine,true,q,false,true\"");

        // A submit tells the host every field's value, so a focused unbound field clears when the view renders it empty.
        await script("const d=document.getElementById('draft'); d.focus(); d.value='hello'; d.dispatchEvent(new Event('input',{bubbles:true})); document.getElementById('urgent').checked=true; document.getElementById('compose').requestSubmit()");
        await Until(() => state.Composed == "hello|on", $"compose submit, was {state.Composed}");
        await waitFor("document.getElementById('draft').value + '|' + document.getElementById('urgent').checked + '|' + document.activeElement.id", "\"|false|draft\"");

        // A binding that does not render the page leaves the last rendered value stale; a reset to it still reaches the field.
        await script("const q=document.getElementById('quiet'); q.focus(); q.value='typed'; q.dispatchEvent(new Event('input',{bubbles:true}))");
        await Until(() => state.Quiet == "typed", $"quiet binding, was {state.Quiet}");
        await script("helix.invoke('quiet-reset')");
        await waitFor("document.getElementById('quiet').value + '|' + document.activeElement.id", "\"keep|quiet\"");

        // Refresh.None: a burst of binds and an action render nothing. A render would arrive before the action's reply.
        // A later refresh shows the final state, also in the focused field whose last sent value was older.
        await script("window.silentRenders=0; window.countSilent=()=>window.silentRenders++; addEventListener('helixrender', window.countSilent);" +
            "const s=document.getElementById('silent'); s.focus(); for (let i=0;i<50;i++){ s.value='s'+i; s.dispatchEvent(new Event('input',{bubbles:true})); }" +
            "helix.invoke('silent-edit', {text: 'edited'}).then(() => window.silentEdited = true)");
        await waitFor("window.silentEdited === true && window.silentRenders", "0");
        if (state.Silent != "edited") throw new InvalidOperationException($"Refresh.None action did not update state, was {state.Silent}");
        await window.RefreshAsync();
        await waitFor("window.silentRenders + '|' + document.getElementById('silent-shown').textContent + '|' + document.getElementById('silent').value + '|' + document.activeElement.id",
            "\"1|edited|edited|silent\"");
        await script("removeEventListener('helixrender', window.countSilent)");

        await Composition(window, state, script, waitFor);
        await ChangeBindings(state, script, expect, waitFor);

        // Page-script navigation without a user gesture never leaves the app. ExecuteScript itself grants a user gesture, so the
        // page navigates from a timer after that activation has expired (about 5 s), with no ExecuteScript call in between.
        await script("setTimeout(() => { window.activeWhenNavigating = navigator.userActivation.isActive; location.href = 'https://example.com/from-script'; }, 8000)");
        await Task.Delay(9000);
        var activeWhenNavigating = await window.ExecuteScriptAsync("window.activeWhenNavigating");
        lock (Links) if (Links.Count != 0) throw new InvalidOperationException("Script navigation was offered for opening: " + string.Join(" ", Links) + "; page activation then: " + activeWhenNavigating);

        // Real mouse clicks (SendInput) go to whatever window is on top at the point, so keep this one there.
        if (!InputDesktop.Skip("keyboard select, file input, multi-value submit, link clicks"))
        {
        NativeInput.TakeForeground(main);
        window.Topmost = true;
        window.Activate();
        await Task.Delay(300);
        try
        {
        // A real keyboard change of a select binds once: Chromium fires input itself, so the bridge must not add another.
        await script("document.getElementById('choice').focus()");
        var choiceBindsBefore = Volatile.Read(ref choiceBinds);
        NativeInput.SystemKey(0x28); // Down: b to c
        await Until(() => state.Choice == "c", $"keyboard select binding, was {state.Choice}");
        await Task.Delay(300);
        if (Volatile.Read(ref choiceBinds) - choiceBindsBefore != 1)
            throw new InvalidOperationException($"A keyboard select change bound {Volatile.Read(ref choiceBinds) - choiceBindsBefore} times.");

        // A file input, chosen in the real file dialog, and a checkbox group submit their paths and every checked value.
        var before = Dialogs(main);
        await NativeInput.SystemClickAsync(window, main, "doc");
        var dialog = await UntilValue(() => Dialogs(main).Except(before).FirstOrDefault(), "file chooser");
        await Task.Delay(300);
        SetDlgItemText(dialog, 1148, DocFile); // the file name box
        for (var i = 0; i < 20 && IsWindow(dialog) != 0; i++) { NativeInput.PostMessage(dialog, 0x111, 1, 0); await Task.Delay(150); }
        if (IsWindow(dialog) != 0) { NativeInput.PostMessage(dialog, 0x111, 2, 0); throw new InvalidOperationException("The file dialog did not accept the file name."); } // Cancel, so the run can end.
        await waitFor("document.getElementById('doc').files.length", "1");
        await script("document.getElementById('multi').requestSubmit()");
        await Until(() => state.Submitted == "a,c|chosen doc.txt", $"multi-value submit, was {state.Submitted}");

        // Links: a real click opens outside the app (asked through LinkOpening), target=_blank too; script navigation never does.
        await NativeInput.SystemClickAsync(window, main, "ext");
        await NativeInput.SystemClickAsync(window, main, "blank");
        await Task.Delay(500);
        lock (Links)
            if (string.Join(" ", Links) != "https://example.com/helix-link https://example.com/blank-link")
                throw new InvalidOperationException("Links offered for opening: " + string.Join(" ", Links));
        await expect("location.href", "\"https://app.helix.local/index.html\"");
        }
        finally { window.Topmost = false; }
        }

        // Browser settings in effect: autofill and password saving off; context menus and dev tools on in debug mode.
        var settings = await window.ReadSettingsAsync();
        if (settings != (false, false, true, true)) throw new InvalidOperationException("Browser settings: " + settings);
    }

    // IME composition with the events Chromium fires: compositionstart, input events marked isComposing, compositionend.
    // A real IME is in the manual checklist; the smoke test drives Chromium's own composition through the DevTools Protocol.
    private static async Task Composition(DesktopWindow window, ProbeState state, Func<string, Task> script, Func<string, string, Task> waitFor)
    {
        await script("window.compose=(id,...steps)=>{const f=document.getElementById(id); f.focus(); f.dispatchEvent(new CompositionEvent('compositionstart',{bubbles:true}));" +
            "for (const v of steps){ f.value=v; f.dispatchEvent(new InputEvent('input',{bubbles:true,isComposing:true,inputType:'insertCompositionText',data:v})); } return f; };" +
            "window.endCompose=(id,v)=>{const f=document.getElementById(id); f.value=v; f.dispatchEvent(new InputEvent('input',{bubbles:true,isComposing:true,inputType:'insertCompositionText',data:v}));" +
            "f.dispatchEvent(new CompositionEvent('compositionend',{bubbles:true,data:v})); };");
        // Intermediate strings never reach the setter; the committed one does, once.
        await script("compose('ime', 'k', '\\u304b')");
        // A render while composing leaves the field alone, even when the model changes it: setting the value would end composition.
        await script("helix.invoke('ime-model', {text: 'model'}).then(() => window.imeRendered = true)");
        await waitFor("window.imeRendered === true && document.getElementById('ime').value", "\"\u304b\"");
        if (state.ImeLog != "") throw new InvalidOperationException($"Composition reached the binding: {state.ImeLog}");
        await script("endCompose('ime', '\\u5bb6')");
        await waitFor("document.getElementById('ime').value", "\"\u5bb6\"");
        await Until(() => state.ImeLog == "\u5bb6;" && state.Ime == "\u5bb6", $"committed composition, log {state.ImeLog}, model {state.Ime}");
        // A cancelled composition restores the text the host knows and sends nothing new. Ordinary typing afterwards binds as
        // usual, so the setter log shows whether the cancel sent anything.
        await script("compose('ime', '\\u5bb6x', '\\u5bb6xy'); endCompose('ime', '\\u5bb6');" +
            "const f=document.getElementById('ime'); f.value='\\u5bb6!'; f.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:'!'}))");
        await Until(() => state.ImeLog == "\u5bb6;\u5bb6!;", $"cancelled composition, log {state.ImeLog}");
        // After composition, a model change reaches the field again.
        await script("helix.invoke('ime-model', {text: 'reset'})");
        await waitFor("document.getElementById('ime').value", "\"reset\"");
    }

    // BindingUpdate.Change: typing sends nothing; change, submit and the field's own on: events send the value once.
    private static async Task ChangeBindings(ProbeState state, Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        await script("window.typeInto=(id,...steps)=>{const f=document.getElementById(id); f.focus(); for (const v of steps){ f.value=v; f.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText'})); } return f; }");
        await script("window.lazyRenders=0; window.countLazy=()=>window.lazyRenders++; addEventListener('helixrender', window.countLazy); typeInto('lazy', 'a', 'ab', 'abc')");
        await Task.Delay(300);
        await expect("window.lazyRenders + '|' + document.getElementById('lazy').value", "\"0|abc\"");
        if (state.LazyLog != "") throw new InvalidOperationException($"A Change binding sent while typing: {state.LazyLog}");
        await script("const f=document.getElementById('lazy'); f.dispatchEvent(new Event('change',{bubbles:true})); f.dispatchEvent(new Event('change',{bubbles:true}))");
        await Until(() => state.LazyLog == "abc;", $"change binding, log {state.LazyLog}");
        await waitFor("window.lazyRenders > 0 && document.getElementById('lazy').value", "\"abc\"");
        await script("removeEventListener('helixrender', window.countLazy)");

        // Submitting at once sends the unsent value first, so the action sees it; the blur's change afterwards sends nothing again.
        await script("typeInto('lazy', 'abcd', 'abcde'); document.getElementById('lazy-form').requestSubmit(); document.getElementById('lazy').dispatchEvent(new Event('change',{bubbles:true}))");
        await Until(() => state.LazySeen == "submit abcde|", $"submit with a Change binding, saw {state.LazySeen}");
        await Task.Delay(200);
        if (state.LazyLog != "abc;abcde;") throw new InvalidOperationException($"Submit flush, log {state.LazyLog}");
        // An on: event from the field sends its value before the action runs.
        await script("typeInto('lazy', 'enter'); document.getElementById('lazy').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
        await Until(() => state.LazySeen == "enter enter", $"on: event from a Change field, saw {state.LazySeen}");

        // A number field: a partial value ("-" reads as empty) is skipped, a whole one arrives.
        state.LazyLog = "";
        await script("const n=typeInto('lazy-count', '-'); n.dispatchEvent(new Event('change',{bubbles:true}))");
        await Task.Delay(200);
        await script("const n=typeInto('lazy-count', '-3'); n.dispatchEvent(new Event('change',{bubbles:true}))");
        await Until(() => state.LazyLog == "#-3;" && state.LazyCount == -3, $"number Change binding, log {state.LazyLog}");
        // A checkbox and a select fire input and change together; each change binds once.
        await script("document.getElementById('lazy-check').click(); const p=document.getElementById('lazy-pick'); p.value='n'; p.dispatchEvent(new Event('input',{bubbles:true})); p.dispatchEvent(new Event('change',{bubbles:true}))");
        await Until(() => state.LazyLog == "#-3;check True;pick n;", $"checkbox and select Change bindings, log {state.LazyLog}");
        await Task.Delay(200);
        if (state.LazyLog != "#-3;check True;pick n;") throw new InvalidOperationException($"Checkbox and select bound more than once: {state.LazyLog}");

        // A submit while a field composes waits for the commit, and then carries the committed text.
        state.LazySeen = "";
        await script("compose('ime-in-form', '\\u306b'); document.getElementById('lazy-form').requestSubmit()");
        await Task.Delay(300);
        if (state.LazySeen != "") throw new InvalidOperationException($"A submit went ahead during composition: {state.LazySeen}");
        await script("endCompose('ime-in-form', '\\u65e5')");
        await Until(() => state.LazySeen == "submit enter|\u65e5", $"deferred submit, saw {state.LazySeen}");
    }

    private static HashSet<nint> Dialogs(nint owner)
    {
        var found = new HashSet<nint>();
        nint child = 0;
        while ((child = FindWindowEx(0, child, "#32770", null)) != 0)
            if (GetWindow(child, 4) == owner && IsWindowVisible(child) != 0) found.Add(child);
        return found;
    }
    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 100; i++) { if (condition()) return; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not happen.");
    }
    private static async Task<nint> UntilValue(Func<nint> value, string what)
    {
        for (var i = 0; i < 100; i++) { if (value() is var found && found != 0) return found; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not appear.");
    }
    [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string? className, string? title);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] private static extern int IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern int IsWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "SetDlgItemTextW", CharSet = CharSet.Unicode)] private static extern int SetDlgItemText(nint dialog, int id, string text);
}
