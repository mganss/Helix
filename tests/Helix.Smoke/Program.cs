using System.Text.Json;
using Helix.Probe;
using Helix.Smoke;

// Smoke test of a published HelloWorld app (the sample or one made from the template), driven from another process
// with real keyboard and mouse input through helix-probe. Usage: Helix.Smoke <app.exe> [--resize]
if (args.Length == 0) { Console.WriteLine("Usage: Helix.Smoke <app.exe> [--resize] | Helix.Smoke --ctrl-c <console-app.exe> [args]"); return 2; }
if (args[0] == "--drag")
{
    if (Helix.WindowTests.InputDesktop.Skip("real OLE drag with the mouse")) return 0;
    try { return await RealDrag.RunAsync(args[1]); }
    catch (Exception e) { Console.WriteLine("FAIL: " + e.Message); return 1; }
}
if (args[0] == "--drag-out")
{
    if (Helix.WindowTests.InputDesktop.Skip("dragging files out with the mouse")) return 0;
    try { return await RealDragOut.RunAsync(args[1]); }
    catch (Exception e) { Console.WriteLine("FAIL: " + e.Message); return 1; }
}
if (args[0] == "--hot-reload") return await HotReloadSmoke.RunAsync(args[1]);
if (args[0] == "--ctrl-c")
{
    try { await CtrlC.RunAsync(args[1], args[2..]); Console.WriteLine("PASS: Ctrl+Break (handled like Ctrl+C) closes the window properly, with no WebView2 errors in the console"); return 0; }
    catch (Exception e) { Console.WriteLine("FAIL: " + e.Message); return 1; }
}
var resize = args.Contains("--resize");
await using var app = await HelixProbe.LaunchAsync(args[0]);
try
{
    var window = app.WindowHandle;
    if (window == 0) throw new InvalidOperationException("The app's window was not found.");
    if (resize)
    {
        await SmokeNative.CheckResizeBorder(window);
        await app.EvalAsync("window.resizeFrames=0;window.resizeLayouts=0;window.resizeFirst=0;window.resizeLast=0;new ResizeObserver(()=>{window.resizeLayouts++;window.resizeLast=performance.now();if(!window.resizeFirst)window.resizeFirst=window.resizeLast;}).observe(document.documentElement);requestAnimationFrame(function tick(){window.resizeFrames++;requestAnimationFrame(tick);});0");
        await SmokeNative.ResizeContinuously(window);
        var progress = await app.EvalAsync("[window.resizeFrames,window.resizeLayouts,window.resizeLast-window.resizeFirst]");
        using var metrics = JsonDocument.Parse(progress);
        if (metrics.RootElement[0].GetInt32() < 3 || metrics.RootElement[1].GetInt32() < 3 || metrics.RootElement[2].GetDouble() < 400)
            throw new InvalidOperationException("Rendering stalled during continuous resizing: " + progress);
    }

    // The executable's own icon (<ApplicationIcon>) on the window, and the stylesheet embedded in the executable.
    if (!SmokeNative.HasOwnIcon(window)) throw new InvalidOperationException("The window does not show the application icon.");
    await app.WaitForAsync("[...document.styleSheets].some(s => s.href === 'https://app.helix.local/app.css' && s.cssRules.length > 20) && getComputedStyle(document.querySelector('.titlebar')).height", "\"44px\"");

    // Typing into a bound field and submitting with Enter.
    await app.FillAsync("#name", "AOT");
    await app.PressAsync("Enter");
    await app.WaitForAsync("document.querySelector('h1').textContent", "\"Hello, AOT.\"");
    // Caption glyphs (minus, white square, multiplication sign) must survive encoding.
    await app.WaitForAsync("[...document.querySelectorAll('.caption-controls button')].map(b=>b.textContent.charCodeAt(0)).join()", "\"8722,9633,215\"");
    await app.ClickAsync("#shout");
    await app.WaitForAsync("document.querySelector('h1').textContent", "\"HELLO, AOT!\"");

    // Declarative events: on:click with values, on:contextmenu, on:keydown.escape on the focused field.
    await app.FillAsync("#name", "Ada");
    await app.ClickAsync("#greeting button[type=submit]");
    await app.WaitForAsync("[...document.querySelectorAll('.recent li')].map(x=>x.dataset.key).join()", "\"Ada,AOT\"");
    await app.ClickAsync(".recent [data-key=\"AOT\"] button");
    await app.WaitForAsync("document.querySelector('h1').textContent + '|' + document.getElementById('name').value", "\"HELLO, AOT!|AOT\"");
    await app.ClickAsync(".recent [data-key=\"Ada\"] button", "right");
    await app.WaitForAsync("[...document.querySelectorAll('.recent li')].map(x=>x.dataset.key).join()", "\"AOT\"");
    await app.ClickAsync("#name");
    await app.PressAsync("Escape");
    await app.WaitForAsync("document.querySelector('h1').textContent + '|' + document.getElementById('name').value + '|' + document.activeElement.id", "\"HELLO, !||name\"");
    await app.FillAsync("#name", "AOT");
    await app.WaitForAsync("document.querySelector('h1').textContent", "\"HELLO, AOT!\"");

    // IME composition, as Chromium runs it: unfinished text never reaches the binding (which would render the heading);
    // the committed text does. A cancelled composition sends nothing.
    await app.EvalAsync("(() => { window.imeEvents = []; for (const t of ['compositionstart', 'compositionend']) addEventListener(t, e => imeEvents.push(t), true);" +
        "addEventListener('input', e => { if (e.isComposing) imeEvents.push('composing'); }, true); addEventListener('helixrender', () => window.imeRenders++); const e = document.getElementById('name'); e.focus(); e.setSelectionRange(3, 3); })()");
    foreach (var text in new[] { "k", "\u304b", "\u304b\u306a" })
        await app.SendAsync("Input.imeSetComposition", w => { w.WriteString("text", text); w.WriteNumber("selectionStart", text.Length); w.WriteNumber("selectionEnd", text.Length); });
    await Task.Delay(400);
    await app.WaitForAsync("document.querySelector('h1').textContent + '|' + document.getElementById('name').value", "\"HELLO, AOT!|AOT\\u304b\\u306a\"");
    await app.SendAsync("Input.insertText", w => w.WriteString("text", "\u5bb6"));
    await app.WaitForAsync("document.querySelector('h1').textContent + '|' + document.getElementById('name').value", "\"HELLO, AOT\\u5bb6!|AOT\\u5bb6\"");
    await app.EvalAsync("window.imeRenders = 0");
    await app.SendAsync("Input.imeSetComposition", w => { w.WriteString("text", "x"); w.WriteNumber("selectionStart", 1); w.WriteNumber("selectionEnd", 1); });
    await app.SendAsync("Input.imeSetComposition", w => { w.WriteString("text", ""); w.WriteNumber("selectionStart", 0); w.WriteNumber("selectionEnd", 0); });
    await Task.Delay(400);
    await app.WaitForAsync("document.querySelector('h1').textContent + '|' + document.getElementById('name').value + '|' + imeEvents.includes('composing') + '|' + imeEvents.filter(t => t === 'compositionend').length + '|' + imeRenders",
        "\"HELLO, AOT\\u5bb6!|AOT\\u5bb6|true|2|0\"");
    await app.FillAsync("#name", "AOT");
    await app.WaitForAsync("document.querySelector('h1').textContent", "\"HELLO, AOT!\"");

    // A refresh inside a running action, then cancelling one with Stop.
    await app.ClickAsync("#increment");
    await app.WaitForAsync("!!document.getElementById('stop')", "true");
    await app.WaitForAsync("document.querySelector('#counter strong').textContent", "\"1\"");
    await app.WaitForAsync("!!document.getElementById('increment')", "true");
    await app.ClickAsync("#increment");
    await app.WaitForAsync("!!document.getElementById('stop')", "true");
    await app.ClickAsync("#stop");
    await app.WaitForAsync("!!document.getElementById('increment')", "true");
    if (await app.EvalAsync("document.querySelector('#counter strong').textContent") != "\"1\"") throw new InvalidOperationException("Stop did not cancel the running action.");

    // Caption buttons are client area (not resize or caption hits), and maximize/restore work.
    foreach (var name in new[] { "minimize", "close", "maximize" })
    {
        using var point = JsonDocument.Parse(await app.EvalAsync($"(()=>{{const r=document.querySelector('[formaction=\"window/{name}\"]').getBoundingClientRect();return [Math.round((r.left+r.right)*devicePixelRatio/2),Math.round((r.top+r.bottom)*devicePixelRatio/2)];}})()"));
        SmokeNative.CheckClientHit(window, point.RootElement[0].GetInt32(), point.RootElement[1].GetInt32());
    }
    await app.ClickAsync("[formaction=\"window/maximize\"]");
    await app.WaitForAsync("document.documentElement.dataset.windowState", "\"maximized\"");
    if (resize) SmokeNative.CheckMaximizedWorkArea(window);
    await app.ClickAsync("[formaction=\"window/maximize\"]");
    await app.WaitForAsync("document.documentElement.dataset.windowState", "\"normal\"");
    if (app.Console.FirstOrDefault(line => line.StartsWith("exception", StringComparison.Ordinal) || line.StartsWith("error", StringComparison.Ordinal)) is { } problem)
        throw new InvalidOperationException("The page reported: " + problem);
    if (await app.DiagnosticsAsync() is [_, ..] diagnostics) throw new InvalidOperationException("The app reported diagnostics: " + string.Join("; ", diagnostics));

    Console.WriteLine("PASS: application icon, embedded stylesheet, typing, Enter, checkbox binding, IME composition (DevTools Protocol), on:click/on:contextmenu/on:keydown events with real input, model update of a focused field, progress refresh inside an action, action cancellation, caption client hit tests, maximize, restore, no diagnostics"
        + (resize ? ", full-client geometry, maximized work area, edge hit tests, rendering during continuous resize" : ""));
    return 0;
}
catch (Exception e)
{
    Console.WriteLine("FAIL: " + e.Message);
    foreach (var line in app.Console) Console.WriteLine("  " + line);
    return 1;
}
