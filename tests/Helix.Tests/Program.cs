using Helix;
using Helix.Tests.Views;

// The stderr check below runs this program again to write through the native path.
if (args is ["--write-stderr", var line]) { StandardError.Write(line); return; }
var checks = 0;
void Check(bool condition, string message) { checks++; if (!condition) throw new Exception(message); }
// Keep the only worker busy while the UI processes a posted close, so no pool continuation can win the race.
if (args is ["--close-race"])
{
    await Task.Yield();
    var closingWindow = new DesktopWindow(new WindowOptions(), () => Task.FromResult("<p>closing</p>"));
    var closingSession = Helix.Testing.HelixTestSession.Start(closingWindow);
    Task? dispatched = null;
    var caller = new Thread(() => dispatched = closingWindow.InvokeAsync(() => closingSession.Post(_ => closingWindow.CloseForTest(), null)));
    caller.Start();
    caller.Join();
    closingSession.WaitUntil(() => closingWindow.Closed.IsCancellationRequested);
    Check(dispatched!.IsCompletedSuccessfully, "Closing cancelled an already completed UI callback: " + dispatched.Status);
    return;
}
var dangerous = "\"><script>alert('&')</script>";
var view = new Encoding { Text = dangerous, Disabled = false };
var first = await view.RenderAsync();
Check(!first.Contains("<script>"), "Razor expressions must be HTML encoded.");
Check(first.Contains("&quot;&gt;&lt;script&gt;"), "Attribute delimiters must be encoded.");
Check(!first.Contains(" disabled="), "False boolean attributes must be omitted.");
Check(first.Contains("data-state=\"False\""), "data-* attributes must preserve false values.");
Check(first.Contains("<img alt=\"\" data-empty=\"\">"), "Attributes written as empty must stay.");
Check(first == await view.RenderAsync(), "Reusing a view must not append to previous output.");
Check((await new Encoding { Text = "ok", Disabled = true }.RenderAsync()).Contains("disabled=\"disabled\""), "True boolean attributes use the attribute name.");
var composed = await new Content().RenderAsync();
Check(composed == "<html><article><strong>safe &amp; text</strong></article></html>", "Typed layouts/components must compose without double encoding.");
var window = new DesktopWindow(new WindowOptions(), () => Task.FromResult(""));
window.Bind("name", (string value) => { });
window.MapAction("save", _ => Task.CompletedTask);
try { window.MapAction("window/close", _ => Task.CompletedTask); throw new Exception("Reserved route accepted."); }
catch (ArgumentException) { checks++; }
// Binding: unknown names are ignored, checkboxes reach string and bool setters, renders follow binds.
var renders = 0;
var reported = new List<Exception>();
var bound = new DesktopWindow(new WindowOptions(), () => { renders++; return Task.FromResult(""); });
string? text = null; bool? flag = null;
bound.Bind("text", (string value) => text = value);
bound.Bind("flag", (bool value) => flag = value);
bound.UnhandledException += reported.Add;
bound.Accept("{\"id\":1,\"kind\":\"bind\",\"name\":\"unbound\",\"value\":\"x\"}");
bound.Accept("{\"id\":2,\"kind\":\"bind\",\"name\":\"text\",\"value\":true}");
bound.Accept("{\"id\":3,\"kind\":\"bind\",\"name\":\"flag\",\"value\":true}");
bound.Accept("{\"id\":0,\"kind\":\"error\",\"name\":\"\",\"value\":{\"message\":\"boom\",\"stack\":\"at x\"}}");
await Task.Delay(100);
Check(text == "true", "A string binding must accept a checkbox's boolean value.");
Check(flag == true, "A bool binding must receive the checkbox state.");
Check(renders >= 1 && renders <= 2, "Binds render, and back-to-back renders coalesce.");
Check(reported.Count == 1 && reported[0] is HelixScriptException { ScriptStack: "at x" }, "Unbound fields are ignored; page errors are reported once.");
var profile = OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? "WebKit" : "WebView2";
Check(new WindowOptions { AppId = "a:b/c" }.ResolveUserDataDirectory().EndsWith(Path.Combine("a_b_c", profile), StringComparison.Ordinal), "AppId must be made a valid folder name.");
Check(new WindowOptions { Title = "x:y" }.ResolveUserDataDirectory() == new WindowOptions().ResolveUserDataDirectory(), "The profile folder must not depend on the title.");
Check(new WindowOptions { AppId = "p", RemoteDebuggingPort = 9333 }.ResolveUserDataDirectory().EndsWith(Path.Combine("p", profile + "-Debug"), StringComparison.Ordinal)
    && new WindowOptions { AppId = "p", RemoteDebuggingPort = 9333, UserDataDirectory = "x" }.ResolveUserDataDirectory().EndsWith('x'),
    "A debugging port uses its own profile unless one is set explicitly.");
// Declarative events: data-value-* values and event details reach typed handlers; form submits use the same handlers.
HelixEvent? clicked = null, submitted = null;
var events = new DesktopWindow(new WindowOptions(), () => Task.FromResult(""));
events.On("select", e => clicked = e);
events.On("save", async (e, ct) => { await Task.Yield(); submitted = e; });
events.UnhandledException += reported.Add;
events.Accept("""{"id":1,"kind":"invoke","name":"select","value":{"id":"42","rowId":"7"},"event":{"type":"contextmenu","key":null,"ctrl":true,"shift":false,"button":2,"clientX":10.5,"screenY":300,"value":null,"checked":null}}""");
events.Accept("""{"id":2,"kind":"invoke","name":"save","value":{"name":"Ada","count":3},"event":{"type":"submit"}}""");
events.Accept("""{"id":3,"kind":"invoke","name":"select","value":null}""");
await Task.Delay(100);
Check(clicked is { Type: "", Values.Count: 0 }, "An invoke without event details still reaches On handlers.");
events.Accept("""{"id":4,"kind":"invoke","name":"select","value":{"id":"42","rowId":"7"},"event":{"type":"contextmenu","ctrl":true,"button":2,"clientX":10.5,"screenY":300}}""");
await Task.Delay(100);
Check(clicked is { Type: "contextmenu", Ctrl: true, Shift: false, Button: 2, ClientX: 10.5, ScreenY: 300 } && clicked["id"] == "42" && clicked["rowId"] == "7" && clicked["missing"] == "",
    "Event details and data-value-* values must reach the handler.");
Check(submitted is { Type: "submit" } && submitted["name"] == "Ada" && submitted["count"] == "3", "Form fields must arrive as values.");
Check(reported.Count == 1, "Event dispatch must not report errors.");
// Regions and virtual lists: a bind or viewport change re-renders only its region.
var probe = new RegionProbe();
var pageRenders = 0;
string lastPage = "";
var paged = new DesktopWindow(new WindowOptions(), async () => { pageRenders++; return lastPage = await new RegionPage(probe).RenderAsync(); });
paged.Bind("all", (string _) => { });
paged.Bind("status", (string _) => { }, refresh: "status");
paged.UnhandledException += reported.Add;
paged.Accept("""{"id":1,"kind":"bind","name":"all","value":"x"}""");
await Task.Delay(100);
Check(pageRenders == 1 && probe.StatusRenders == 1, "A bind without a region renders the page.");
Check(lastPage.Contains("<div data-region=\"status\">") && lastPage.Contains("<tbody data-region=\"rows\" data-virtual-count=\"1000\" data-row-height=\"20\" data-first=\"0\" data-rendered=\"60\">")
    && lastPage.Contains("<tr data-spacer=\"0\" aria-hidden=\"true\"></tr>") && lastPage.Contains("<tr data-spacer=\"18800\" aria-hidden=\"true\"></tr>")
    && probe.Rows.Max() == 59, "A virtual list renders its first rows between spacers sized for the rest.");
paged.Accept("""{"id":2,"kind":"bind","name":"status","value":"x"}""");
paged.Accept("""{"id":0,"kind":"viewport","name":"rows","value":{"first":500,"count":40}}""");
await Task.Delay(100);
Check(pageRenders == 1 && probe.StatusRenders == 2, "A bind with refresh renders only its region.");
Check(probe.Rows.Contains(500) && probe.Rows.Contains(539) && !probe.Rows.Contains(540) && pageRenders == 1, "A viewport report renders only that list's requested rows.");
Check(reported.Count == 1, "Region renders must not report errors.");
// A region refresh requested while a page render is in flight, where that render removes the region, renders the page instead.
var raceProbe = new RegionProbe();
var raceRenders = 0;
TaskCompletionSource? gate = null;
var raced = new DesktopWindow(new WindowOptions(), async () =>
{
    raceRenders++;
    if (gate is { } g) await g.Task;
    return await new RegionPage(raceProbe) { WithStatus = !raceProbe.Hidden }.RenderAsync();
});
raced.Bind("hide", (string _) => raceProbe.Hidden = true);
raced.Bind("status", (string _) => { }, refresh: "status");
raced.UnhandledException += reported.Add;
raced.Accept("""{"id":1,"kind":"bind","name":"status","value":"x"}"""); // Unknown before the first render: renders the page.
await Task.Delay(100);
gate = new TaskCompletionSource();
raced.Accept("""{"id":2,"kind":"bind","name":"hide","value":"x"}""");
await Task.Delay(50);
raced.Accept("""{"id":3,"kind":"bind","name":"status","value":"x"}""");
await Task.Delay(50);
gate.SetResult();
await Task.Delay(100);
Check(reported.Count == 1, "A region removed by an in-flight page render must not fail its refresh: " + string.Join("; ", reported.Skip(1)));
Check(raceRenders == 3, $"A refresh of a removed region renders the page, rendered {raceRenders} times.");
paged.Signal("level", 0.5); paged.Signal("label", "a\"b"); paged.Signal("on", true); // Before Run: kept for the page's ready message.
checks++;
// Typed bindings skip values that are not numbers yet; hook and toggle events carry their details.
double? volume = null; int? index = null;
var typed = new DesktopWindow(new WindowOptions(), () => Task.FromResult(""));
typed.Bind("volume", (double v) => volume = v);
typed.Bind("index", (int v) => index = v);
typed.UnhandledException += reported.Add;
typed.Accept("""{"id":1,"kind":"bind","name":"volume","value":"0.25"}""");
typed.Accept("""{"id":2,"kind":"bind","name":"index","value":"3"}""");
await Task.Delay(50);
Check(volume == 0.25 && index == 3, "Number bindings must parse invariant text.");
typed.Accept("""{"id":3,"kind":"bind","name":"volume","value":"-"}""");
typed.Accept("""{"id":4,"kind":"bind","name":"index","value":"3.5"}""");
typed.Accept("""{"id":5,"kind":"bind","name":"volume","value":""}""");
await Task.Delay(50);
Check(volume == 0.25 && index == 3 && reported.Count == 1, "Partial or fractional input must be skipped, not reported.");
HelixEvent? hooked = null;
typed.On("note", e => hooked = e);
typed.Accept("""{"id":0,"kind":"event","name":"note","value":{"id":"roll","pitch":60},"event":{"type":"hook","hook":"pianoRoll"}}""");
typed.Accept("""{"id":0,"kind":"event","name":"note","value":{},"event":{"type":"toggle","open":true}}""");
await Task.Delay(50);
Check(hooked is { Type: "toggle", Open: true }, "Toggle events must carry the open state.");
typed.Accept("""{"id":0,"kind":"event","name":"note","value":{"id":"roll","pitch":60},"event":{"type":"hook","hook":"pianoRoll"}}""");
await Task.Delay(50);
Check(hooked is { Type: "hook", Hook: "pianoRoll" } && hooked["pitch"] == "60" && hooked["id"] == "roll", "Hook events must carry the hook name and their values.");
Check(ResourceResponse.ContentTypeFor("a/B.CSS") == "text/css; charset=utf-8" && ResourceResponse.ContentTypeFor("x.woff2") == "font/woff2"
    && ResourceResponse.ContentTypeFor("x.unknown") == "application/octet-stream", "Content types must follow the extension.");

Check(Helix.Interop.WindowsHost.RequestPath("sub%20dir/a%C3%A9.css?v=1#x") == "sub dir/aé.css" && Helix.Interop.WindowsHost.RequestPath("plain/x.js") == "plain/x.js",
    "Request paths must be percent-decoded as UTF-8, without query or fragment.");

// A headless test session runs bindings, async actions, renders, regions and signals without a window.
var model = (Name: "world", Count: 0, Progress: new List<int>());
var sessionProbe = new RegionProbe();
var testWindow = new DesktopWindow(new WindowOptions(), async () =>
    $"<h1>Hello, {model.Name}.</h1><p>{model.Count}</p>" + await new RegionPage(sessionProbe).RenderAsync());
testWindow.Bind("name", (string v) => model.Name = v);
var picked = "";
testWindow.Bind("tags", (string[] v) => picked = string.Join(",", v));
testWindow.On("add", async (e, token) =>
{
    await Task.Delay(30, token);              // A real timer continuation, resumed by the session.
    model.Count += int.Parse(e["by"]);
    await testWindow.RefreshAsync();          // A refresh inside the action must not deadlock.
    model.Progress.Add(model.Count);
    testWindow.Signal("count", model.Count);
});
HelixEvent? field = null;
testWindow.On("field", e => field = e);
testWindow.On("status", _ => { }, refresh: "status");
testWindow.On("fail", _ => throw new InvalidOperationException("boom"));
testWindow.UnhandledException += _ => { };
var session = Helix.Testing.HelixTestSession.Start(testWindow);
Check(session.Html.Contains("<h1>Hello, world.</h1>"), "A test session starts with the first render.");
Check(testWindow.Ready.IsCompletedSuccessfully, "A window in a test session is ready.");
session.Bind("name", "Ada");
session.Invoke("add", new Dictionary<string, string> { ["by"] = "2" });
Check(session.Html.Contains("<h1>Hello, Ada.</h1><p>2</p>") && model.Progress.SequenceEqual([2]) && session.Signals["count"].GetInt32() == 2,
    "Binds, async actions with values, refreshes and signals must complete within each call.");
session.Bind("tags", ["a", "c \"q\""]);
Check(picked == "a,c \"q\"", "A test session binds every selected value of a multi-select.");
session.Invoke("field", new Dictionary<string, string> { ["value"] = "7" }, type: "change", value: "a\"b\n", isChecked: false);
Check(field is { Type: "change", Value: "a\"b\n", Checked: false } && field["value"] == "7", "Field state is separate from data attributes.");
session.BeginInvoke("field", value: "", isChecked: true);
session.WaitUntil(() => field is { Value: "", Checked: true });
session.Invoke("field");
Check(field is { Type: "click", Value: null, Checked: null }, "Omitted field state stays null.");
var statusRenders = sessionProbe.StatusRenders;
session.Invoke("status");
Check(sessionProbe.StatusRenders == statusRenders + 1 && session.Html.Contains("data-region=\"status\""), "Region-only refreshes keep Html current.");
try { session.Invoke("fail"); throw new Exception("A failing action did not throw."); }
catch (InvalidOperationException e) when (e.Message.Contains("fail") && e.InnerException?.Message == "boom") { checks++; }
Check(session.Errors.Count == 1, "Session errors must be collected.");
Check(session.Diagnostics.Count == 0, "A correctly wired window reports no diagnostics: " + string.Join("; ", session.Diagnostics));

// Background calls run on the session's thread, in order, even when the first one yields.
var sessionThread = Environment.CurrentManagedThreadId;
var calls = new List<int>();
var releaseCall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var posted = Task.Run(() =>
{
    var first = testWindow.InvokeAsync(async () =>
    {
        calls.Add(Environment.CurrentManagedThreadId);
        await releaseCall.Task;
        calls.Add(Environment.CurrentManagedThreadId);
        model.Name = "first";
    });
    var second = testWindow.InvokeAsync(() =>
    {
        calls.Add(Environment.CurrentManagedThreadId);
        model.Name += " second";
    });
    return (first, second);
});
session.WaitUntil(() => posted.IsCompleted);
var (firstCall, secondCall) = posted.GetAwaiter().GetResult();
Check(calls.Count == 1, "The second callback must wait for the first.");
releaseCall.SetResult();
session.WaitUntil(() => firstCall.IsCompleted && secondCall.IsCompleted);
Check(firstCall.IsCompletedSuccessfully && secondCall.IsCompletedSuccessfully && calls.SequenceEqual([sessionThread, sessionThread, sessionThread])
    && session.Html.Contains("first second"), "Invocations must resume on the session thread and render in order.");
var direct = testWindow.InvokeAsync(async () =>
{
    await Task.Yield();
    if (Environment.CurrentManagedThreadId != sessionThread) throw new InvalidOperationException("Left the session context.");
    await testWindow.InvokeAsync(() => model.Name = "nested");
});
session.WaitUntil(() => direct.IsCompleted);
Check(direct.IsCompletedSuccessfully && session.Html.Contains("nested"), "Nested invocations must use the session context.");
var failedCall = Task.Run(() => testWindow.InvokeAsync(() => throw new InvalidOperationException("callback")));
session.WaitUntil(() => failedCall.IsCompleted);
Check(failedCall.Exception?.InnerException?.Message == "callback", "The caller receives callback exceptions.");

var recovered = Task.Run(() => testWindow.InvokeAsync(() => model.Name = "recovered"));
session.WaitUntil(() => recovered.IsCompleted);
Check(recovered.IsCompletedSuccessfully && session.Html.Contains("recovered"), "A failed callback must not block later calls.");
testWindow.CloseForTest();
Check(testWindow.InvokeAsync(() => model.Name = "closed").IsCanceled && model.Name == "recovered", "A closed window rejects callbacks.");

var closeRace = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, ["--close-race"]);
closeRace.Environment["DOTNET_ThreadPool_ForceMinWorkerThreads"] = "1";
closeRace.Environment["DOTNET_ThreadPool_ForceMaxWorkerThreads"] = "1";
using (var child = System.Diagnostics.Process.Start(closeRace)!)
{
    child.WaitForExit();
    Check(child.ExitCode == 0, "A posted close must preserve the result of a completed callback.");
}

// Refresh.None: bindings and actions update state without rendering; an explicit refresh shows the final state.
// The other forms of refresh: (a named null, a positional null, a string? variable) still compile and render the page.
var quietRenders = 0; var position = 0.0; var edited = ""; string? pageRegion = null;
var quiet = new DesktopWindow(new WindowOptions(), () => { quietRenders++; return Task.FromResult($"<p>{position}|{edited}</p>"); });
quiet.Bind("position", (double v) => position = v, refresh: Refresh.None);
quiet.On("edit", e => edited = e["text"], refresh: Refresh.None);
quiet.On("edit-async", async (e, _) => { await Task.Yield(); edited = e["text"]; }, Refresh.None);
quiet.MapAction("touch", _ => Task.CompletedTask, Refresh.None);
quiet.On("page", _ => { }, refresh: null);
quiet.On("positional", _ => { }, null);
quiet.Bind("variable", (string _) => { }, refresh: pageRegion);
var quietSession = Helix.Testing.HelixTestSession.Start(quiet);
var quietStart = quietRenders;
for (var i = 1; i <= 100; i++) quietSession.Bind("position", i);
quietSession.Invoke("edit", new Dictionary<string, string> { ["text"] = "sync" });
quietSession.Invoke("edit-async", new Dictionary<string, string> { ["text"] = "done" });
quietSession.Invoke("touch");
Check(quietRenders == quietStart && position == 100 && edited == "done" && quietSession.Html == "<p>0|</p>",
    $"Refresh.None must update state without rendering, rendered {quietRenders - quietStart} times.");
var refreshed = quiet.RefreshAsync();
quietSession.WaitUntil(() => refreshed.IsCompleted);
Check(quietRenders == quietStart + 1 && quietSession.Html == "<p>100|done</p>", "An explicit refresh after Refresh.None input shows the final state: " + quietSession.Html);
quietSession.Invoke("page");
quietSession.Invoke("positional");
quietSession.Bind("variable", "x");
Check(quietRenders == quietStart + 4 && quietSession.Diagnostics.Count == 0 && quietSession.Errors.Count == 0, $"A null refresh renders the page, rendered {quietRenders - quietStart} times.");
Check(Refresh.None.IsNone && !default(Refresh).IsNone && ((Refresh)"details").Region == "details" && ((Refresh)(string?)null).Region is null, "Refresh values must keep their region.");

// BindingUpdate: every typed Bind takes update:, alone or after a refresh; a headless Bind delivers the committed value.
// Number bindings still skip partial values such as a lone minus sign.
var timed = new DesktopWindow(new WindowOptions(), () => Task.FromResult(""));
var timedValues = new List<string>();
timed.Bind("t-string", (string v) => timedValues.Add(v), update: BindingUpdate.Change);
timed.Bind("t-double", (double v) => timedValues.Add("d" + v.ToString(System.Globalization.CultureInfo.InvariantCulture)), refresh: Refresh.None, update: BindingUpdate.Change);
timed.Bind("t-int", (int v) => timedValues.Add("i" + v), "status", BindingUpdate.Change);
timed.Bind("t-bool", (bool v) => timedValues.Add("b" + v), update: BindingUpdate.Change);
timed.Bind("t-many", (string[] v) => timedValues.Add(string.Join("+", v)), update: BindingUpdate.Change);
timed.Bind("t-json", (System.Text.Json.JsonElement v) => timedValues.Add("j" + v.GetRawText()), update: BindingUpdate.Input);
try { timed.Bind("t-bad", (string _) => { }, update: (BindingUpdate)7); throw new Exception("An undefined BindingUpdate was accepted."); }
catch (ArgumentOutOfRangeException) { }
var timedSession = Helix.Testing.HelixTestSession.Start(timed);
timedSession.Bind("t-string", "done");
timedSession.Bind("t-double", "-");
timedSession.Bind("t-double", "-2.5");
timedSession.Bind("t-int", 3);
timedSession.Bind("t-bool", true);
timedSession.Bind("t-many", ["x", "y"]);
timedSession.Bind("t-json", "j");
Check(string.Join(",", timedValues) == "done,d-2.5,i3,bTrue,x+y,j\"j\"" && timedSession.Errors.Count == 0, "Change bindings deliver committed values: " + string.Join(",", timedValues));

// AfterRender: effects follow the render of the handler that queued them, at once with Refresh.None; a failed or cancelled
// handler queues none; outside a handler, after it has completed, or for another window, queueing throws.
var fxText = "a";
var fx = new DesktopWindow(new WindowOptions(), () => Task.FromResult($"<p>{fxText}</p>"));
fx.On("show", _ => { fxText = "b"; fx.AfterRender.Focus("name"); fx.AfterRender.ScrollToEnd("log"); });
fx.On("quiet", _ => fx.AfterRender.ScrollIntoView("row-3"), refresh: Refresh.None);
fx.Bind("q", (string _) => fx.AfterRender.Focus("q"));
fx.On("fail", _ => { fx.AfterRender.Focus("lost"); throw new InvalidOperationException("planted"); });
fx.On("slow", async (_, ct) => { fx.AfterRender.Focus("cancelled"); await Task.Delay(Timeout.Infinite, ct); });
fx.On("async", async (_, _) => { await Task.Yield(); fx.AfterRender.Focus("after-await"); });
Task? leaked = null;
fx.On("leak", _ => leaked = Task.Run(async () => { await Task.Delay(50); fx.AfterRender.Focus("late"); }));
fx.On("other", _ => quiet.AfterRender.Focus("x"));
fx.UnhandledException += _ => { };
var fxSession = Helix.Testing.HelixTestSession.Start(fx);
fxSession.Invoke("show");
Check(fxSession.Effects.SequenceEqual([new RenderEffect(RenderEffectKind.Focus, "name"), new(RenderEffectKind.ScrollToEnd, "log")]) && fxSession.Html == "<p>b</p>",
    "Effects must be recorded in order with their render: " + string.Join(", ", fxSession.Effects));
fxSession.Invoke("quiet");
fxSession.Bind("q", "x");
fxSession.Invoke("async");
Check(fxSession.Effects.Skip(2).SequenceEqual([new RenderEffect(RenderEffectKind.ScrollIntoView, "row-3"), new(RenderEffectKind.Focus, "q"), new(RenderEffectKind.Focus, "after-await")]),
    "No-render actions, bindings and async handlers must queue effects: " + string.Join(", ", fxSession.Effects));
try { fxSession.Invoke("fail"); throw new Exception("A failing action did not throw."); }
catch (InvalidOperationException e) when (e.InnerException?.Message == "planted") { checks++; }
_ = Task.Run(async () => { await Task.Delay(100); await fx.CancelAction("slow"); });
fxSession.Invoke("slow");
fxSession.Invoke("leak");
fxSession.WaitUntil(() => leaked!.IsCompleted);
Check(fxSession.Effects.Count == 5, "Failed and cancelled handlers must discard their effects: " + string.Join(", ", fxSession.Effects));
Check(leaked!.Exception?.InnerException is InvalidOperationException, "Queueing after the handler completed must throw.");
try { fxSession.Invoke("other"); throw new Exception("Another window's effects were accepted."); }
catch (InvalidOperationException e) when (e.InnerException is InvalidOperationException { Message: var m } && m.StartsWith("AfterRender works only", StringComparison.Ordinal)) { checks++; }
try { fx.AfterRender.Focus("outside"); throw new Exception("AfterRender outside a handler was accepted."); }
catch (InvalidOperationException) { checks++; }
try { fx.AfterRender.Focus(""); throw new Exception("An empty element id was accepted."); }
catch (ArgumentException) { checks++; }
Check(fxSession.Diagnostics.Count == 0, "Effects must not report diagnostics headlessly.");

// Concurrency: queued invocations run in order; IgnoreWhileRunning acknowledges extra ones without running or rendering them.
// OnLatest: each invocation cancels the previous load, and only the newest result applies and renders, even from a loader
// that ignores its token. cancel/<name>, CancelAction and closing discard a pending result; real failures are still reported.
// Gates complete inline: the continuation is posted to the session's queue at once, and WaitUntil(() => true) drains it.
var gates = new List<TaskCompletionSource<string>>();
Task<string> Gate() { var gate = new TaskCompletionSource<string>(); gates.Add(gate); return gate.Task; }
void Open(int index, string result) { gates[index].SetResult(result); }
var flowRenders = 0;
var flowLog = new List<string>();
string Log() => string.Join(",", flowLog);
var flow = new DesktopWindow(new WindowOptions(), () => { flowRenders++; return Task.FromResult(""); });
flow.On("queued", async (e, _) => { flowLog.Add("start " + e["n"]); flowLog.Add("end " + await Gate()); });
flow.On("export", async (_, _) => { flowLog.Add("export"); await Gate(); }, concurrency: ActionConcurrency.IgnoreWhileRunning);
flow.MapAction("save", async _ => { flowLog.Add("save"); await Gate(); }, Refresh.None, ActionConcurrency.IgnoreWhileRunning);
// Ignores its token, so only the generation check can reject its result.
flow.OnLatest("search", (e, _) => { flowLog.Add("load " + e["q"]); return Gate(); }, result => { flowLog.Add("apply " + result); flow.AfterRender.Focus(result); });
flow.OnLatest("polite", async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return ""; }, _ => flowLog.Add("polite applied"), refresh: Refresh.None);
flow.OnLatest("broken", (e, _) => e["how"] == "load" ? throw new InvalidOperationException("load failed") : Task.FromResult(e["how"]),
    how => { if (how == "apply") throw new InvalidOperationException("apply failed"); });
flow.OnLatest("timeout", (_, _) => Task.FromException<string>(new OperationCanceledException("timed out")), _ => { });
try { flow.On("bad", async (_, _) => await Task.Yield(), concurrency: (ActionConcurrency)5); throw new Exception("An undefined ActionConcurrency was accepted."); }
catch (ArgumentOutOfRangeException) { checks++; }
var flowSession = Helix.Testing.HelixTestSession.Start(flow);
void Drain() => flowSession.WaitUntil(() => true);
flowRenders = 0;
flowSession.BeginInvoke("queued", new Dictionary<string, string> { ["n"] = "1" });
flowSession.BeginInvoke("queued", new Dictionary<string, string> { ["n"] = "2" });
Drain();
Check(Log() == "start 1" && gates.Count == 1, "A queued invocation must wait for the one before it: " + Log());
Open(0, "1"); Drain();
Open(1, "2"); Drain();
Check(Log() == "start 1,end 1,start 2,end 2" && flowRenders == 2, $"Queued invocations must run in order and each render: {Log()} renders {flowRenders}");
flowLog.Clear(); gates.Clear(); flowRenders = 0;
flowSession.BeginInvoke("export");
flowSession.Invoke("export");
flowSession.Invoke("export");
flowSession.BeginInvoke("save");
flowSession.Submit("save");
Check(Log() == "export,save" && flowRenders == 0, $"Invocations while one runs must be ignored, without rendering: {Log()} renders {flowRenders}");
Open(0, ""); Open(1, ""); Drain();
Check(flowRenders == 1, "The running invocation renders once when it completes (save renders nothing): " + flowRenders);
flowSession.BeginInvoke("export");
Check(Log() == "export,save,export" && gates.Count == 3, "After the running invocation completes, the next one runs: " + Log());
Open(2, ""); Drain();
flowLog.Clear(); gates.Clear(); flowRenders = 0;
var effectsBefore = flowSession.Effects.Count;
flowSession.BeginInvoke("search", new Dictionary<string, string> { ["q"] = "a" });
flowSession.BeginInvoke("search", new Dictionary<string, string> { ["q"] = "ab" });
Check(Log() == "load a,load ab" && gates[0].Task.IsCompleted == false, "OnLatest invocations must not queue behind each other: " + Log());
Open(1, "AB"); Drain();
Open(0, "A"); Drain(); // Completes last, and its loader ignored the cancellation.
Check(Log() == "load a,load ab,apply AB" && flowRenders == 1 && flowSession.Errors.Count == 0, $"Only the newest result may apply and render: {Log()} renders {flowRenders}");
Check(flowSession.Effects.Skip(effectsBefore).SequenceEqual([new RenderEffect(RenderEffectKind.Focus, "AB")]), "Only the newest invocation's effects apply: " + string.Join(", ", flowSession.Effects));
flowLog.Clear(); gates.Clear(); flowRenders = 0;
flowSession.BeginInvoke("search", new Dictionary<string, string> { ["q"] = "x" });
flowSession.Invoke("cancel/search");
Open(0, "X"); Drain();
flowSession.BeginInvoke("search", new Dictionary<string, string> { ["q"] = "y" });
var cancelled = flow.CancelAction("search");
flowSession.WaitUntil(() => cancelled.IsCompleted);
Open(1, "Y"); Drain();
flowSession.BeginInvoke("polite");
flowSession.Invoke("cancel/polite");
Drain();
Check(Log() == "load x,load y" && flowRenders == 0 && flowSession.Errors.Count == 0,
    $"cancel/<name> and CancelAction must discard a pending result, without rendering or errors: {Log()} renders {flowRenders} errors {string.Join("; ", flowSession.Errors)}");
foreach (var (how, message) in new[] { ("load", "load failed"), ("apply", "apply failed") })
{
    try { flowSession.Invoke("broken", new Dictionary<string, string> { ["how"] = how }); throw new Exception($"A failing {how} did not throw."); }
    catch (InvalidOperationException e) when (e.InnerException?.Message == message) { checks++; }
}
try { flowSession.Invoke("timeout"); throw new Exception("A loader's own cancellation was not reported."); }
catch (InvalidOperationException e) when (e.InnerException is OperationCanceledException) { checks++; }
Check(flowSession.Errors.Count == 3, "Real failures must be reported, cancellation of a stale load must not: " + string.Join("; ", flowSession.Errors));
// Closing the window discards a pending result too. Last: the session ends with it.
flowLog.Clear(); gates.Clear();
flowSession.BeginInvoke("search", new Dictionary<string, string> { ["q"] = "z" });
flow.CloseForTest();
Open(0, "Z"); Drain();
Check(Log() == "load z" && flowSession.Errors.Count == 3, "Closing the window must discard a pending result: " + Log());

// Diagnostics: misspelled actions in markup and a misspelled refresh region are reported before anything is clicked,
// once each; invoking an unknown action fails its request but is not an unhandled error.
var wiredProbe = new RegionProbe();
var wired = new DesktopWindow(new WindowOptions(), async () =>
    """<button on:click="sav">x</button><form action="add"><input name="n"><button>go</button><button formaction="cancel/nope">stop</button></form>""" +
    """<form><button formaction="window/close">close</button><button formaction="cancel/add">cancel</button></form><a action="nothing">not a form</a>""" +
    await new RegionPage(wiredProbe).RenderAsync());
wired.On("add", _ => { });
wired.On("show", _ => { }, refresh: "statsu");
wired.On("status", _ => { }, refresh: "status");
wired.On("refresh", async (_, _) => await wired.RefreshAsync("statsu2"));
wired.Bind("filter", (string _) => { }, refresh: "rowz");
var wiredErrors = new List<Exception>();
wired.UnhandledException += wiredErrors.Add;
var wiredSession = Helix.Testing.HelixTestSession.Start(wired);
string Codes() => string.Join("; ", wiredSession.Diagnostics.Select(d => $"{d.Code}/{d.Action}/{d.Region}"));
Check(Codes() == "unknown-region/show/statsu; unknown-region//rowz; unknown-action/sav/; unknown-action/cancel/nope/", "Markup and refresh mistakes must be reported at start: " + Codes());
Check(wiredSession.Diagnostics[0] is { Severity: DiagnosticSeverity.Warning, Message: "Action 'show' refreshes region 'statsu', which no render has produced, so the whole page renders instead." }
    && wiredSession.Diagnostics[2] is { Severity: DiagnosticSeverity.Error } && wiredSession.Diagnostics[2].ToString() == "error unknown-action: Unknown action 'sav'. Register it with On or MapAction.",
    "Diagnostics must carry their severity and message.");
try { wiredSession.Invoke("sav"); throw new Exception("An unknown action did not fail."); }
catch (InvalidOperationException e) when (e.Message.Contains("Unknown action 'sav'")) { checks++; }
wiredSession.Invoke("show");
wiredSession.Invoke("status");
wiredSession.Invoke("refresh");
Check(wiredErrors.Count == 0 && Codes().EndsWith("unknown-action/cancel/nope/; unknown-region//statsu2", StringComparison.Ordinal) && wiredSession.Diagnostics.Count == 5,
    "Unknown actions are diagnostics, not errors, and each mistake is reported once: " + Codes() + " " + string.Join("; ", wiredErrors));
var written = new StringWriter();
var silent = new DesktopWindow(new WindowOptions(), () => Task.FromResult(""));
StandardError.Capture = written.Write;
try { silent.Diagnose(DesktopWindow.UnknownAction("x")); silent.Diagnose(DesktopWindow.UnknownAction("x")); }
finally { StandardError.Capture = null; }
Check(written.ToString() == "Helix: error unknown-action: Unknown action 'x'. Register it with On or MapAction." + Environment.NewLine, "Without a subscriber, a diagnostic is written to stderr once: " + written);
// Not Console.Error, which would pull System.Console and its encodings into every app: the bytes reach a redirected stderr as UTF-8.
var errorText = "Helix: é ✓ 😀" + Environment.NewLine;
using (var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, ["--write-stderr", errorText])
    { RedirectStandardError = true, StandardErrorEncoding = System.Text.Encoding.UTF8 })!)
{
    var errorOutput = child.StandardError.ReadToEnd();
    child.WaitForExit();
    Check(errorOutput == errorText, "StandardError writes UTF-8 to a redirected stderr: " + errorOutput);
}
// The page's messages are read with MicroJson's pull reader and written with its writer, not System.Text.Json (see Json.cs).
var parsed = JsonValue.Parse("{\"a\":[1,2.5,\"x\\u00e9\\n\\ud83d\\ude00\",true,null],\"b\":{\"c\":-3e2},\"a\":\"last\"}");
var parsedArray = parsed.Properties[0].Value;
Check(parsed["a"]!.GetString() == "last" && parsed.Properties.Count == 3 && parsed["missing"] is null, "With duplicate names the last wins, as in the page.");
Check(parsedArray.Items.Count == 5 && parsedArray.Items[1].GetDouble() == 2.5 && parsedArray.Texts() is ["1", "2.5", "xé\n😀", "true", ""],
    "Arrays, numbers, escapes and surrogate pairs read as form text: " + string.Join("|", parsedArray.Texts()));
Check(parsed.Get("b").Get("c").GetInt32() == -300 && parsed.Get("b").Get("c").GetInt64() == -300, "Numbers with exponents.");
Check(parsed.ToJson() == "{\"a\":[1,2.5,\"xé\\n😀\",true,null],\"b\":{\"c\":-300},\"a\":\"last\"}", "Values are written back as JSON: " + parsed.ToJson());
Check(JsonValue.Quote("\"\\\u0001\t</script>") == "\"\\\"\\\\\\u0001\\t</script>\"", "Strings are quoted for JSON and JavaScript: " + JsonValue.Quote("\"\\\u0001\t</script>"));
try { parsedArray.Items[1].GetInt32(); throw new Exception("2.5 read as an int."); } catch (InvalidOperationException) { checks++; }
try { parsed.Get("missing"); throw new Exception("A missing property was found."); } catch (KeyNotFoundException) { checks++; }
foreach (var invalid in (string[])["", "{", "[1,]", "{\"a\":1}x", "'a'", "01", "NaN", "{\"a\" 1}", new string('[', 33) + new string(']', 33)])
{
    try { JsonValue.Parse(invalid, maxDepth: 32); throw new Exception("Invalid JSON was accepted: " + invalid); }
    catch (MicroJson.ParserException) { checks++; }
}
// The JsonElement overloads convert at the edge, so only apps that call them link System.Text.Json.
var element = DesktopWindow.ToElement(parsed);
Check(element.GetProperty("b").GetProperty("c").GetInt32() == -300 && DesktopWindow.FromElement(element)!.ToJson() == parsed.ToJson()
    && DesktopWindow.FromElement(default) is null && DesktopWindow.ToElement(null).ValueKind == System.Text.Json.JsonValueKind.Undefined, "JsonElement round trip.");
var echoed = new List<string>();
var elementWindow = new DesktopWindow(new WindowOptions(), () => Task.FromResult(""));
elementWindow.MapAction("echo", (value, _) => { echoed.Add(value.GetRawText()); return ValueTask.FromResult(value); });
Helix.Testing.HelixTestSession.Start(elementWindow).Invoke("echo", new Dictionary<string, string> { ["name"] = "Ada é" });
Check(echoed is ["{\"name\":\"Ada é\"}"], "A JsonElement action receives the page's values: " + string.Join("; ", echoed));

// Tracing: off without a subscriber (nothing traced or held). With one, each invocation, render and effects application is an
// entry, correlated by render ID, with queue, handler and render-wait times and each invocation's outcome. Headless, renders
// and effects have no page time.
var traceGates = new List<TaskCompletionSource>();
Task TraceGate() { var gate = new TaskCompletionSource(); traceGates.Add(gate); return gate.Task; }
var tracePayload = 0;
var traced = new DesktopWindow(new WindowOptions(), () => Task.FromResult("<p id=\"p\">" + new string('x', tracePayload) + "</p>"));
traced.On("wait", async (_, _) => await TraceGate());
traced.On("big", _ => tracePayload = 100_000);
traced.On("focus", _ => traced.AfterRender.Focus("p"));
traced.On("drop", async (_, _) => await TraceGate(), concurrency: ActionConcurrency.IgnoreWhileRunning);
traced.OnLatest("latest", async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return 0; }, _ => { });
traced.On("fail", _ => throw new InvalidOperationException("planted"));
traced.Bind("quiet", (string _) => { }, refresh: Refresh.None);
var traceSession = Helix.Testing.HelixTestSession.Start(traced);
void TraceDrain() => traceSession.WaitUntil(() => true);
traceSession.Invoke("focus");
traceSession.Bind("quiet", "x");
Check(traced.TraceState == (0, false), "Without a subscriber, nothing may be traced or held: " + traced.TraceState);
var traceLog = new List<HelixTraceEntry>();
traced.Trace += traceLog.Add;
traceSession.BeginInvoke("wait");
traceSession.BeginInvoke("wait");
Thread.Sleep(60);
traceGates[0].SetResult(); TraceDrain();
traceGates[1].SetResult(); TraceDrain();
var waits = traceLog.Where(e => e.Kind == TraceKind.Action).ToArray();
var waitRenders = traceLog.Where(e => e.Kind == TraceKind.Render).Select(e => (long?)e.Id).ToArray();
Check(waits is [{ Name: "wait", Outcome: TraceOutcome.Completed }, { Name: "wait", Outcome: TraceOutcome.Completed }] && waits[0].HandlerTime.TotalMilliseconds >= 50
    && waits[0].QueueTime.TotalMilliseconds < 50 && waits[1].QueueTime.TotalMilliseconds >= 50 && waits[1].HandlerTime.TotalMilliseconds < 50 && waits[0].Id != waits[1].Id
    && waitRenders.Length == 2 && waits.Select(e => e.RenderId).SequenceEqual(waitRenders),
    "A queued invocation's wait is queue time, a running one's is handler time, each names its render: " + string.Join("; ", traceLog));
traceLog.Clear();
traceSession.Invoke("big");
Check(traceLog is [{ Kind: TraceKind.Render, Bytes: > 100_000, PageTime: null, Name: null } render, { Kind: TraceKind.Action, Name: "big" } bigAction] && bigAction.RenderId == render.Id,
    "A render reports its size, and its invocation names it: " + string.Join("; ", traceLog));
traceLog.Clear();
traceSession.Invoke("focus");
Check(traceLog is [{ Kind: TraceKind.Render }, { Kind: TraceKind.Effects, Name: "focus", Effects: 1, PageTime: null } fxEntry, { Kind: TraceKind.Action, Name: "focus", Effects: 1 } focus] && fxEntry.Id == focus.Id,
    "Effects are traced under their invocation's ID: " + string.Join("; ", traceLog));
traceLog.Clear();
traceSession.Bind("quiet", "y");
traceSession.BeginInvoke("drop");
traceSession.Invoke("drop");
traceGates[^1].SetResult(); TraceDrain();
traceSession.BeginInvoke("latest");
traceSession.BeginInvoke("latest");
traceSession.Invoke("cancel/latest");
TraceDrain();
try { traceSession.Invoke("fail"); throw new Exception("A failing handler did not throw."); }
catch (InvalidOperationException) { checks++; }
string Outcomes() => string.Join(",", traceLog.Where(e => e.Kind is TraceKind.Action or TraceKind.Binding).Select(e => $"{e.Name}:{e.Outcome}:{e.RenderId is not null}"));
Check(Outcomes() == "quiet:Completed:False,drop:Ignored:False,drop:Completed:True,latest:Superseded:False,latest:Cancelled:False,fail:Failed:False",
    "Each invocation's outcome is traced, and only rendered ones name a render: " + Outcomes());
Check(traceLog.First(e => e.Kind == TraceKind.Render).ToString().StartsWith("render #", StringComparison.Ordinal)
    && traceLog.First(e => e.Name == "quiet").ToString().StartsWith("binding quiet #", StringComparison.Ordinal), "Entries read as one line: " + string.Join("; ", traceLog));
traced.Trace -= traceLog.Add;
var tracedCount = traceLog.Count;
var issuedTraces = traced.TraceState.Invocations;
traceSession.Invoke("focus");
Check(traceLog.Count == tracedCount && traced.TraceState == (issuedTraces, false), "After unsubscribing, nothing more is traced or held.");

// A missing WebView2 runtime is reported by name. An empty browser folder makes the loader find no runtime.
if (OperatingSystem.IsWindows())
{
    Exception? missing = null;
    var empty = Directory.CreateTempSubdirectory("helix-no-runtime").FullName;
    Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", empty);
    var sta = new Thread(() =>
    {
        try { new DesktopWindow(new WindowOptions { AppId = "Helix.Tests.NoRuntime" }, () => Task.FromResult("<p>x</p>")).Run(); }
        catch (Exception e) { missing = e; }
    });
    sta.SetApartmentState(ApartmentState.STA);
    sta.Start();
    sta.Join(TimeSpan.FromSeconds(30));
    Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", null);
    Check(missing is WebView2RuntimeNotFoundException and BrowserEngineNotFoundException, "A missing runtime must throw WebView2RuntimeNotFoundException, was: " + missing);
}

// Desktop services that need no window.
var theme = SystemTheme.Current;
Check(theme.AccentColor.Length == 7 && theme.AccentColor[0] == '#' && theme.Name is "dark" or "light", "The system theme must read as a color and a name.");
Check(new WindowOptions { AppId = "a:b" }.ResolveUserDataDirectory().Contains("a_b"), "AppId resolution must be shared and sanitized.");
var before = new DesktopWindow(new WindowOptions { Title = "start" }, () => Task.FromResult(""))
{
    Title = "changed",
    Topmost = true // Before Run: kept and applied once the window exists.
};
Check(before.Title == "changed" && before.Topmost && before.State == WindowState.Normal && !before.IsVisible, "Window properties must be usable before Run.");
try { new DesktopWindow(new WindowOptions(), () => Task.FromResult("")).Open(before); throw new Exception("Open accepted an owner that is not running."); }
catch (InvalidOperationException) { checks++; }
try { window.MapAction("cancel/scan", _ => Task.CompletedTask); throw new Exception("Reserved cancel route accepted."); }
catch (ArgumentException) { checks++; }
Check(DesktopWindow.ParseHotKey("ctrl+alt+space") == (0x4003u, 32u), "ctrl+alt+space must parse to MOD_CONTROL | MOD_ALT | MOD_NOREPEAT and VK_SPACE.");
Check(DesktopWindow.ParseHotKey("Ctrl+Shift+K") == (0x4006u, 'K') && DesktopWindow.ParseHotKey("ctrl+shift+k") == (0x4006u, 'K'), "Hotkey names must ignore case.");
Check(DesktopWindow.ParseHotKey("alt+f9") == (0x4001u, 0x78u) && DesktopWindow.ParseHotKey("meta+shift+F24") == (0x400Cu, 0x87u), "F keys and meta must map to their virtual keys and MOD_WIN.");
Check(DesktopWindow.ParseHotKey("ctrl+ArrowDown") == (0x4002u, 40u) && DesktopWindow.ParseHotKey("ctrl+7") == (0x4002u, '7'), "Named keys and digits must use helix-probe's names.");
foreach (var bad in new[] { "", "ctrl+", "hyper+k", "ctrl+F25", "ctrl+F0", "ctrl+kk" })
{
    try { DesktopWindow.ParseHotKey(bad); throw new Exception($"Hotkey '{bad}' was accepted."); }
    catch (ArgumentException) { checks++; }
}
if (OperatingSystem.IsMacOS())
    Check(Desktop.KeyLabel("ctrl+shift+p") == "⇧⌘P" && Desktop.KeyLabel("meta+alt+enter") == "⌃⌥↩" && Desktop.KeyLabel("ctrl") == "⌘"
        && Desktop.KeyLabel("F12") == "F12" && Desktop.KeyLabel("ctrl+arrowleft") == "⌘←", "On macOS keys must read as Mac menus write them, ctrl as ⌘.");
else
    Check(Desktop.KeyLabel("ctrl+shift+p") == "Ctrl+Shift+P" && Desktop.KeyLabel("Ctrl") == "Ctrl" && Desktop.KeyLabel("alt+F4") == "Alt+F4",
        "Keys must read as the menus write them, and a lone modifier by its name.");
foreach (var bad in new[] { "", "ctrl+", "hyper" })
{
    try { Desktop.KeyLabel(bad); throw new Exception($"Key label '{bad}' was accepted."); }
    catch (ArgumentException) { checks++; }
}
Check(ShellNative.BadgeText(7) == "7" && ShellNative.BadgeText(99) == "99" && ShellNative.BadgeText(100) == "99+", "Badges above 99 must read 99+.");
// Drawn with GDI, so on Windows only; Linux docks draw their own counts.
foreach (var (badgeText, size) in OperatingSystem.IsWindows() ? new[] { ("7", 16), ("42", 16), ("99+", 16), ("7", 32) } : [])
{
    // A circle in the accent colour (#0078D4 takes white text): transparent corners, an opaque middle, some white ink.
    var pixels = ShellNative.DrawBadge(badgeText, size, 0x0078D4);
    var half = size / 2;
    var white = pixels.Count(p => p >> 24 == 255 && (p >> 16 & 255) >= 0xC0); // The accent has no red, so red is the share of ink.
    var accent = pixels.Count(p => p >> 24 == 255 && (p & 0xFFFFFF) == 0x0078D4);
    Check(pixels.Length == size * size && pixels[0] == 0 && pixels[size - 1] == 0 && pixels[^1] == 0, $"Badge '{badgeText}' at {size}px must have transparent corners.");
    Check(pixels[size + half] >> 24 == 255 && pixels[half * size + 1] >> 24 == 255 && white > 0 && accent > size, $"Badge '{badgeText}' at {size}px must be an accent circle with white text.");
    var icon = ShellNative.CreateIcon(pixels, size);
    Check(icon != 0, $"Badge '{badgeText}' must become an icon.");
    Helix.Interop.Win32.DestroyIcon(icon);
}
// 99+ must stay legible at every taskbar scale: both nines keep an open loop, that is, a background area closed in by ink.
foreach (var size in OperatingSystem.IsWindows() ? new[] { 16, 20, 24, 28, 32, 40, 48 } : [])
{
    Check(ClosedAreas(ShellNative.DrawBadge("99+", size, 0x0078D4), size) >= 2, $"Badge '99+' at {size}px must show the loops of both nines.");
    foreach (var label in new[] { "7", "42", "99+" })
    {
        var (x, y) = InkOffset(ShellNative.DrawBadge(label, size, 0x0078D4), size);
        Check(Math.Abs(x) < 0.35 && Math.Abs(y) < 0.35, $"Badge '{label}' at {size}px must be centred, but is off by {x:0.00}, {y:0.00} pixels.");
    }
}
// How far the middle of the ink is from the middle of the badge. A partly inked outer row or column counts by its strongest pixel.
static (double X, double Y) InkOffset(uint[] pixels, int size)
{
    double Ink(int x, int y) => pixels[y * size + x] >> 24 == 255 ? (pixels[y * size + x] >> 16 & 255) / 255.0 : 0;
    double Gap(Func<int, double> strongest) { var i = 0; while (strongest(i) < 0.1) i++; return i + 1 - strongest(i); }
    double Column(int x) => Enumerable.Range(0, size).Max(y => Ink(x, y));
    double Row(int y) => Enumerable.Range(0, size).Max(x => Ink(x, y));
    return ((Gap(Column) - Gap(i => Column(size - 1 - i))) / 2, (Gap(Row) - Gap(i => Row(size - 1 - i))) / 2);
}
static int ClosedAreas(uint[] pixels, int size)
{
    // Ink is white and the accent has no red, so red tells them apart. The first fill starts outside the circle.
    var seen = pixels.Select(p => (p >> 16 & 255) >= 96).ToArray();
    var areas = -1;
    for (var start = 0; start < seen.Length; start++)
    {
        if (seen[start]) continue;
        areas++;
        var open = new Stack<int>([start]);
        seen[start] = true;
        while (open.TryPop(out var at))
            foreach (var (next, inside) in new[] { (at - 1, at % size > 0), (at + 1, at % size < size - 1), (at - size, at >= size), (at + size, at < size * (size - 1)) })
                if (inside && !seen[next]) { seen[next] = true; open.Push(next); }
    }
    return areas;
}
if (OperatingSystem.IsWindows()) Check(ShellNative.DrawBadge("7", 16, 0xFFD700).Any(p => p >> 24 == 255 && (p >> 16 & 255) < 0x40), "A light accent must take black text.");
// Tray icons: the smallest image at least the wanted size, else the largest, then the most colours; 0 in the directory means 256.
static byte[] IconDirectory(params (int Width, int Bits)[] images)
{
    var data = new byte[6 + 16 * images.Length + images.Length];
    data[2] = 1; data[4] = (byte)images.Length;
    for (var i = 0; i < images.Length; i++)
    {
        var entry = data.AsSpan(6 + 16 * i);
        entry[0] = (byte)(images[i].Width % 256); entry[6] = (byte)images[i].Bits; entry[8] = 1;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(entry[12..], 6 + 16 * images.Length + i);
    }
    return data;
}
var directory = IconDirectory((32, 32), (16, 8), (16, 32), (256, 32), (48, 32));
int ChosenImage(byte[] ico, int size) => ShellNative.IconImage(ico, size).Offset - (6 + 16 * 5);
Check(ChosenImage(directory, 16) == 2 && ChosenImage(directory, 20) == 0 && ChosenImage(directory, 40) == 4 && ChosenImage(directory, 64) == 3
    && ChosenImage(directory, 300) == 3, "A tray icon must use the nearest image at or above the small-icon size.");
foreach (var bad in new[] { [], [0, 0, 2, 0, 1, 0], IconDirectory((16, 32))[..10], IconDirectory((16, 32))[..^1] })
{
    try { ShellNative.IconImage(bad, 16); throw new Exception("Data that is not an .ico file was accepted."); }
    catch (ArgumentException) { checks++; }
}
InteropChecks.Run(Check);
LinuxChecks.Run(Check);
if (OperatingSystem.IsWindows()) NotificationChecks.Run(Check); // Toast XML and registration
if (OperatingSystem.IsWindows()) Check(Desktop.WindowSystem == WindowSystem.Windows, "Desktop.WindowSystem must say Windows on Windows.");
PowerChecks.Run(Check);
PrintChecks.Run(Check);
FindChecks.Run(Check);
MenuChecks.Run(Check);
if (OperatingSystem.IsWindows()) DragChecks.Run(Check); // OLE data objects
if (OperatingSystem.IsWindows()) ClipboardChecks.Run(Check); // CF_HTML
if (OperatingSystem.IsWindows()) ShellChecks.Run(Check);
// Hot reload: an edited view is a new type marked with its original; it renders in place of every earlier version, with the
// same field values, including those of an intermediate base class.
Check(HotReload.Latest(new HotV1()) is null, "A view that was never edited must render itself.");
HotReload.Replace([typeof(string), typeof(HotV2)]);
var hot = HotReload.Latest(new HotV1 { Name = "a", Shared = 3 });
Check(hot is HotV2 && await hot.RenderAsync() == "v2:a:3", "An edited view must render its latest version with the original's values.");
HotReload.Replace([typeof(HotV3)]);
Check(HotReload.Latest(new HotV1()) is HotV3 && HotReload.Latest(new HotV2()) is HotV3 && HotReload.Latest(new HotV3()) is null, "Every earlier version must map to the latest.");
Console.WriteLine($"Passed {checks} checks.");

abstract class HotBase : RazorView { public int Shared; }
class HotV1 : HotBase
{
    public string Name { get; init; } = "";
    public override Task ExecuteAsync() { WriteLiteral("v1"); return Task.CompletedTask; }
}
[System.Runtime.CompilerServices.MetadataUpdateOriginalType(typeof(HotV1))]
class HotV2 : HotBase
{
    public string Name { get; init; } = "";
    public override Task ExecuteAsync() { WriteLiteral("v2:" + Name + ":" + Shared); return Task.CompletedTask; }
}
[System.Runtime.CompilerServices.MetadataUpdateOriginalType(typeof(HotV1))]
class HotV3 : HotBase
{
    public string Name { get; init; } = "";
    public override Task ExecuteAsync() { WriteLiteral("v3"); return Task.CompletedTask; }
}
sealed class RegionProbe
{
    public int StatusRenders;
    public bool Hidden;
    public HashSet<int> Rows { get; } = [];
}
sealed class RegionPage(RegionProbe probe) : RazorView
{
    private static readonly List<int> Items = [.. Enumerable.Range(0, 1000)];
    public bool WithStatus { get; init; } = true;
    public override async Task ExecuteAsync()
    {
        WriteLiteral("<main>");
        if (WithStatus) Write(await Region("status", () => new Status(probe)));
        WriteLiteral("<table>");
        Write(await VirtualList("rows", Items, 20, i => new Row(probe, i), tag: "tbody"));
        WriteLiteral("</table></main>");
    }
}
sealed class Status(RegionProbe probe) : RazorView
{
    public override Task ExecuteAsync() { probe.StatusRenders++; WriteLiteral("<p>status</p>"); return Task.CompletedTask; }
}
sealed class Row(RegionProbe probe, int index) : RazorView
{
    public override Task ExecuteAsync() { probe.Rows.Add(index); WriteLiteral("<tr><td>"); Write(index); WriteLiteral("</td></tr>"); return Task.CompletedTask; }
}
sealed class Content : RazorView
{
    public override async Task ExecuteAsync()
    {
        Layout = new Shell();
        WriteLiteral("<article>"); Write(await RenderAsync(new Fragment())); WriteLiteral("</article>");
    }
}
sealed class Shell : RazorView
{
    public override Task ExecuteAsync() { WriteLiteral("<html>"); Write(RenderBody()); WriteLiteral("</html>"); return Task.CompletedTask; }
}
sealed class Fragment : RazorView
{
    public override Task ExecuteAsync() { WriteLiteral("<strong>"); Write("safe & text"); WriteLiteral("</strong>"); return Task.CompletedTask; }
}
