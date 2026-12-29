# Using Helix

This guide covers everything an app built with Helix uses: views, bindings, events, rendering, the native window, desktop integration, assets, and testing. The [README](../README.md) has the feature list and a quick start. An app created with `dotnet new helix` also contains an `AGENTS.md`, a condensed version of this guide for coding agents.

- [Getting started](#getting-started)
- [Razor and composition](#razor-and-composition)
- [Binding without application JavaScript](#binding-without-application-javascript)
- [Events without application JavaScript](#events-without-application-javascript)
- [Rendering](#rendering)
- [Native chrome](#native-chrome)
- [Page scripts](#page-scripts)
- [Desktop integration](#desktop-integration)
- [Assets and trust](#assets-and-trust)
- [Debugging and testing apps](#debugging-and-testing-apps)
- [Limitations](#limitations)

## Getting started

### Requirements

Windows:

- Windows 10 or 11, x64 or arm64
- The latest [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Apps from the template treat warnings as errors, so an SDK with a known vulnerability fails the build with NU1903; update the SDK rather than turn the warning off
- The [Evergreen WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), which Windows 11 and current Windows 10 already include. Users of your app need it too.
- For Native AOT publishing: Visual Studio or the Build Tools with the **Desktop development with C++** workload, which provides the native linker and Windows SDK that .NET Native AOT uses. Helix itself has no C++ code.

Linux (see [Linux](#linux)):

- x64 or arm64, with GTK 4.10 or later and the WebKitGTK 6.0 API (WebKitGTK 2.40 or later): Ubuntu 24.04 and later, Debian 13, Fedora 39 and later. These are the newest versions any function Helix calls needs, by the GObject Introspection data. Users of your app need the runtime packages, `libgtk-4-1` and `libwebkitgtk-6.0-4` on Debian and Ubuntu.
- The .NET 10 SDK, and for Native AOT publishing `clang` and `zlib1g-dev`.

macOS (see [macOS](#macos)):

- macOS 14 or later. AppKit and WebKit come with the system, so users of your app need nothing else. On Intel (x64) or Apple silicon (arm64).
- The .NET 10 SDK, and for Native AOT publishing the Xcode Command Line Tools (`xcode-select --install`); the full Xcode app is not needed.

### Create an app

The library's package is `Helix.UI`, the templates are in `Helix.UI.Templates` and the `helix-probe` tool is `Helix.Probe`. Install the templates from nuget.org and create an app:

```powershell
dotnet new install Helix.UI.Templates
dotnet new helix -n MyApp
dotnet run --project MyApp
```

To try a build of your own clone instead, pack it, install its templates and point the app at the local packages:

```powershell
git clone https://github.com/mganss/Helix.git
cd Helix
dotnet pack src/Helix -c Release -o artifacts/packages
dotnet pack tools/Helix.Probe -c Release -o artifacts/packages
dotnet pack templates/Helix.UI.Templates.csproj -c Release -o artifacts/packages
dotnet new install ./artifacts/packages/Helix.UI.Templates.0.4.0.nupkg --force
cd ..
dotnet new helix -n MyApp
dotnet new nugetconfig -o MyApp
dotnet nuget add source ../Helix/artifacts/packages --name helix --configfile MyApp/nuget.config
dotnet run --project MyApp
```

There are two templates:

| Template | Creates |
| --- | --- |
| `helix` | An interactive app: a layout with the page's own title bar (`--system-frame` lets Windows draw it), bound fields, click and key handlers, an async counter with a Stop button, embedded assets, the `helix-probe` tool manifest and an `AGENTS.md` |
| `helix-minimal` | A static Hello World window using `StaticWindow.Run` with one complete Razor document, for the smallest executable |

Adding layouts, dynamic expressions and interactive features brings their managed runtime code into the executable.

### Project layout

A `helix` app looks like this:

| File | Purpose |
| --- | --- |
| `Program.cs` | `AppState` (plain C# state) and `App.CreateWindow(state)`, which builds the window and registers every binding and handler. `Main` only calls `Run()`, so tests can build the same window. |
| `Main.cshtml`, `Counter.cshtml` | Views. They inherit `Helix.RazorView` and read the state. |
| `Shell.cshtml` | The layout: the HTML document, the title bar and the stylesheet link |
| `assets/app.css` | Embedded into the executable through `<HelixEmbeddedAssets>` and served at `https://app.helix.local/` |
| `.config/dotnet-tools.json` | `helix-probe`, for driving the running app (`dotnet tool restore`) |
| `AGENTS.md` | Instructions for coding agents working on the app |

### Publish

```powershell
dotnet publish MyApp -c Release -r win-x64      # or win-arm64
```

This produces a Native AOT executable of about 1.5 MB. Ship `WebView2Loader.dll` beside it. If the WebView2 Runtime is missing on the user's computer, `Run` throws `WebView2RuntimeNotFoundException` with the download link. PDBs are for debugging and are not needed at run time.

On Linux, publish on Linux (Native AOT does not cross-compile between operating systems):

```bash
dotnet publish MyApp -c Release -r linux-x64    # or linux-arm64
```

The executable (about 1.9 MB for the template app) is all you ship; GTK and WebKitGTK come from the distribution. A missing GTK or WebKitGTK throws `BrowserEngineNotFoundException`, the base class of `WebView2RuntimeNotFoundException`, so one `catch` covers both. The binary needs the glibc of the machine that built it or a newer one, so publish on the oldest distribution you support.

On macOS, publish on a Mac, for its architecture or the other one:

```bash
dotnet publish MyApp -c Release -r osx-x64      # or osx-arm64
```

The executable (about 1.8 MB for the template app) is all you ship; it runs from a terminal or from a folder as it is. Wrap it in an `.app` bundle with an `Info.plist` (a `CFBundleIdentifier` above all) to give it a Dock name and icon of its own and full notifications, and sign and notarize it for distribution, as any Mac app.

## Razor and composition

Use real `.cshtml` files compiled by `Microsoft.NET.Sdk.Razor`. Standard Razor syntax, C# completion, and generated-code diagnostics are available through Visual Studio's Razor support and VS Code's C#/Razor extensions. IDE behavior itself has not been exhaustively tested.

The template references `Microsoft.AspNetCore.App` to satisfy the SDK's generated Razor types. It does **not** start ASP.NET Core, MVC, Blazor Server, WebAssembly, or an HTTP listener. Native AOT removes unused framework code. Views are constructed directly, so no view discovery, dynamic activation, runtime compilation, or reflection-based property binding is needed.

```cshtml
@inherits Helix.RazorView
@functions {
    public MyState State { get; init; } = new();
}
@{ Layout = new Shell(); }
<h1>Hello, @State.Name</h1>
@await RenderAsync(new Counter { Count = State.Count })
```

Layouts are other `RazorView` instances and insert `@RenderBody()`. Reusable views take strongly typed properties or constructor arguments. Razor expressions are HTML encoded; `Raw(...)` explicitly marks trusted markup. Avoid sharing a view instance between concurrent renders.

This is the Razor templating language, not the Blazor component model: `.razor`, `@bind`, `@onclick`, MVC tag helpers, MVC `@inject`, string-based view lookup, and Razor sections are not implemented. Use standard forms, explicit C# delegates, and typed view composition instead.

## Binding without application JavaScript

```html
<form action="save">
    <input name="name" value="@State.Name" />
    <button type="submit">Save</button>
</form>
```

```csharp
var window = new DesktopWindow(new WindowOptions { Title = "My app" },
    () => new Views.Main { State = state }.RenderAsync());
window.Bind("name", (string value) => state.Name = value);
window.MapAction("save", async cancellationToken =>
{
    await SaveAsync(state, cancellationToken);
});
window.Run(); // Call on the main thread, marked [STAThread].
```

Named fields with a registered binding send `input` events; the binding updates the model and renders. Fields without a binding are ignored, so ordinary submit-only fields need no `Bind`. `Bind(name, (bool v) => ...)` binds checkboxes; the string overload receives `"true"`/`"false"`. `(string[] v)` binds a `<select multiple>`. `(double v)` and `(int v)` bind number fields, sliders and index selects; text that is not a number yet (an empty field, a lone minus sign) is skipped. Write the parameter type, because an untyped lambda can match several overloads. A slider sends `input` while dragging, then `change` and `pointerup` when released, so `on:pointerdown` and `on:change` mark the start and end of a gesture (for example, to group undo).

While an input method (IME) composes text, a text binding waits: its setter gets the committed text once, and nothing when the composition is cancelled. Renders leave a composing field alone, and a form submitted during composition is sent when it ends. To send a field's value when it commits instead of on every edit, pass `update: BindingUpdate.Change`. The value is then sent on blur or Enter, when a checkbox or select changes, before the field's form submits, and before an `on:` event from the field itself. Until then the host does not know the edit, so a render that changes the field's model value replaces it.

```csharp
window.Bind("email", (string v) => state.Email = v, update: BindingUpdate.Change); // validates once, not per keystroke
```

Form `action` and button `formaction` select registered C# delegates. Actions run on the window's synchronization context. Repeated invocations of one action run in order; different actions run concurrently, so a Stop button works while a long task runs. A binding's value is applied before any later submit starts. There is no request timeout.

Each action's `CancellationToken` is cancelled by `CancelAction(name)`, by a button with `formaction="cancel/<name>"`, or by closing the window. Call `RefreshAsync()` inside an action to show progress; renders requested while one is in flight are coalesced. `formaction` values `window/minimize`, `window/maximize`, `window/close`, and `window/menu` invoke native window operations. Use explicit `type="submit"` and accessible button labels.

```csharp
window.MapAction("scan", async token =>
{
    state.Busy = true;
    try { await window.RefreshAsync(); await ScanAsync(token); }
    finally { state.Busy = false; }
});
// <button type="submit" formaction="cancel/scan">Stop</button>
```

A second click on a busy button often arrives before the render that disables it. Pass `concurrency: ActionConcurrency.IgnoreWhileRunning` to the asynchronous `On` or `MapAction`, and invocations that arrive while one runs are acknowledged without running or rendering:

```csharp
window.On("export", ExportAsync, concurrency: ActionConcurrency.IgnoreWhileRunning);
```

For searches and previews, where only the newest request matters, `OnLatest` splits the handler in two. `load` returns a result and leaves state alone. Each invocation cancels the previous load and does not wait for it. Only the newest result reaches `apply`, which runs on the UI thread, and only it renders and applies its `AfterRender` effects. This holds even when the service ignores its token. `cancel/<name>`, `CancelAction` and closing the window also discard a pending result. `load` runs on the UI thread until its first `await`, so wrap heavy computation in `Task.Run`.

```csharp
window.OnLatest("search",
    async (e, token) => await service.SearchAsync(e["query"], token),
    results => state.Results = results,
    refresh: "results");
```

| Invocation | Handler | Render and effects | Reply | Reported |
| --- | --- | --- | --- | --- |
| Queued (default) | Runs after the earlier ones | Yes | Its result | — |
| Ignored while running | Not run | No | `null` | — |
| `OnLatest`, superseded or cancelled | `apply` not run | No | `null` | — |
| Cancelled queued action | Stops at its token | Renders; effects discarded | `null` | — |
| Failed (any other exception, including a loader's own `OperationCanceledException`) | — | No | Error | `UnhandledException` |
| Successful | Completed | Yes | Its result | — |

`MapAction` also has an overload receiving `JsonElement` form data and a cancellation token, returning a `ValueTask<JsonElement>`. No JSON serializer reflection is used. Complex DTOs can use `System.Text.Json` source-generated serialization metadata. Helix reads and writes the page's messages with MicroJson, so only the `JsonElement` overloads (this one, `Bind` with an `Action<JsonElement>`, and `SendAsync`) add System.Text.Json to the executable, about 100 KB; prefer the typed `On`, `Bind` and `MapAction` overloads.

## Events without application JavaScript

Any element can call an action with an `on:<event>` attribute. Handlers registered with `On` receive a typed `HelixEvent`; the view renders after the handler completes.

```html
<li data-key="@p.Id">
    <button type="button" on:click="select" on:dblclick="open" on:contextmenu="rowMenu" data-value-id="@p.Id">@p.Name</button>
</li>
<input name="filter" on:input.debounce.200="filter" on:keydown.escape="clearFilter" />
```

```csharp
window.On("select", e => state.Selected = e["id"]);          // data-value-id
window.On("filter", e => state.Filter = e.Value ?? "");      // the field's current value
window.On("open", async (e, token) => await OpenAsync(e["id"], token));
```

| Part | Meaning |
| --- | --- |
| Events | `click`, `dblclick`, `auxclick`, `contextmenu`, `keydown`, `keyup`, `input`, `change`, `focus`, `blur`, `pointerdown`, `pointerup`, `drop`, `dragstart`, and `toggle`, `close`, `cancel` (which do not bubble but are still delivered) |
| Values | `data-value-*` attributes, by camelCase name: `data-value-row-id` → `e["rowId"]`. Missing names read as `""`. |
| `HelixEvent` | `Type`, `Values`, `GetAll(name)` (checkbox groups, multi-selects), `Value` and `Checked` (of the field), `Open` (toggle, close), `Files` (drop, file inputs), `Hook`, `Key`, `Code`, `Ctrl`, `Shift`, `Alt`, `Meta`, `Button`, `ClientX/Y`, `ScreenX/Y` |
| `.stop` | Outer elements' `on:` handlers for this event don't run |
| `.prevent` | Calls `preventDefault()`. `on:contextmenu` always does |
| `.self` | Only when the event starts on this element, not a child |
| `.debounce[.ms]` | Waits until events stop for ms (default 250) |
| `.throttle[.ms]` | At most once per ms; the last event of a burst still runs |
| `.ctrl` `.shift` `.alt` `.meta` | Requires that modifier key; on macOS `.ctrl` is ⌘ and `.meta` is ⌃ |
| Key names | Keyboard events only: `.enter`, `.escape`/`.esc`, `.space`, `.tab`, `.up`, `.down`, `.left`, `.right`, `.delete`, or a character such as `.k` |

**Dropping files.** An element with `on:drop` accepts files dragged from the file manager or other apps. `e.Files` holds their full paths. While something is dragged over the element it has a `data-dragover` attribute, for styling. The zone takes copy when the source allows it, otherwise move or link. Elsewhere on the page the cursor shows that nothing can be dropped, and a drop there does nothing.

```html
<div class="dropzone" on:drop="import" data-value-folder="@State.Folder">Drop files here</div>
```
```csharp
window.On("import", async (e, token) => { foreach (var path in e.Files) await state.ImportAsync(path, token); });
```

**Dragging files out.** An element with `draggable="true"` and `on:dragstart` starts a native drag instead of the page's own: its handler calls `StartDragAsync(paths)` while the mouse button is still held, and the files can be dropped on Explorer, the desktop, a mail or other app, or a drop zone of the page itself. The paths must exist, and may be files or folders in different folders. The task completes after the drop with the `DragEffect` the target took, or `None` when the drag was cancelled with Escape, dropped where nothing accepts it, or the button was released before the drag started. Only copies are allowed unless you pass `allowed: DragEffect.Copy | DragEffect.Move`; the target then moves the files itself. A diagnostic (`not-draggable`) reports `on:dragstart` on an element that cannot be dragged. `HelixTestSession.Drags` records drags, and `DragResult` sets what they return.

```html
<li draggable="true" on:dragstart="export" data-value-id="@report.Id">@report.Name</li>
```
```csharp
window.On("export", async (e, token) => await window.StartDragAsync([state.WriteReport(e["id"])]));
```

**File inputs.** A submitted form's `<input type="file">` fields, or the file input that raised an `on:change`, give C# the chosen files' full paths in `e.Files`.

**Touch and pen.** These reach the page as real touch and pen input: `pointerType` `touch` and `pen`, pressure, touch scrolling and pinch. Windows ignores touch for a moment after pen input (palm rejection). **Screen readers** and other UI Automation clients see the page's controls by their accessible names.

`On` handlers are actions: the same name works as a form `action`, and form submits reach them with the fields in `Values` and `Type == "submit"`. Ordering and cancellation follow the action rules above. `on:` values can name `window/...` and `cancel/...` commands too.

## Rendering

Every change renders the whole page by default. These tools keep large or fast-changing pages cheap.

**Regions** re-render one part of the page. `Region` wraps a view in `<tag data-region="name">`; `RefreshAsync(name)`, or a `refresh:` argument on `On`, `MapAction` and `Bind`, re-renders only that element. The factory runs again on its own, so it must read from state, not from values computed earlier in the page. An unknown region name renders the whole page and is reported as an `unknown-region` diagnostic.

```cshtml
@await Region("details", () => new Details { Item = State.Selected })
```
```csharp
window.On("select", e => state.Select(e["id"]), refresh: "details");
await window.RefreshAsync("details");
```

**No render**: `refresh: Refresh.None` only updates state, for input that arrives often (a slider, an editor). Show it with a signal, or call `RefreshAsync` when the rest of the page should follow. Fields still take a model change on the next render.

```csharp
window.Bind("position", (double v) => { state.Position = v; window.Signal("position", v); }, refresh: Refresh.None);
```

**After the render**, a handler can move focus or scroll to an element by its `id`. `AfterRender` queues the effect, and the page applies it once the handler's render has reached it, so the element may be one the render just created:

```csharp
window.On("openSearch", _ => { state.SearchVisible = true; window.AfterRender.Focus("search-query"); });
window.On("append", e => { state.Messages.Add(e["text"]); window.AfterRender.ScrollToEnd("messages"); });
```

`Focus`, `ScrollIntoView` (as little as needed) and `ScrollToEnd` (of a scrolling element) work inside `On`, `MapAction` and `Bind` handlers and window events (hotkeys, tray clicks and menus, `LinkOpening`, `SecondInstance`, `ThemeChanged`); elsewhere, or after the handler has completed, they throw. Each handler applies only its own effects, after its own render (with `Refresh.None`, at once). A `RefreshAsync` inside the handler does not apply them early. A handler that fails or is cancelled applies none. An element that is missing after the render is a `missing-element` diagnostic.

**Virtual lists** render only the rows near the visible part of their scroll container. The page reports scrolling, and the host renders the rows there. Rows must all be `rowHeight` CSS pixels tall. Inside a table, use `tag: "tbody"` with rows that render `<tr>`. The list is a region, so `RefreshAsync("programs")` re-renders just the list.

```cshtml
<div class="list" style="overflow: auto">
    <table>@await VirtualList("programs", State.Filtered, 28, (Program p) => new ProgramRow { Item = p }, tag: "tbody")</table>
</div>
```

**Signals** push values without rendering: a playhead, a meter, progress, a clock. `Signal(name, value)` accepts strings, numbers and booleans, from any thread and at any rate. The latest value wins, and the page applies it at most once per frame. Values persist across renders and reloads.

```html
<span data-signal-text="step">0</span>
<div class="meter" data-signal-style="--level:level" data-signal-attr="aria-valuenow:level"></div>
<button data-signal-class="playing:isPlaying">Play</button>
```
```csharp
window.Signal("step", 7);
window.Signal("level", 0.82);
window.Signal("isPlaying", true);
```

`data-signal-attr` removes the attribute for `null` and `false`. `data-signal-class` toggles by truthiness. Several pairs are separated by commas. Page scripts can listen for the `helixsignal` event.

The bridge reconciles the rendered DOM, reusing elements with stable `id` or `data-key` values to preserve focus. Fields (text, textareas, checkboxes, radios and selects, focused or not) keep what the user entered. A field takes a new rendered value only when it differs from the value the host knows, which is the last rendered, bound or submitted one (or the field value an `on:` event sent), and none of the field's own input is still waiting for the host. So after a submit, fields show what the view renders: an unbound field whose handler does not keep its text is cleared, as an ordinary form post would be. A bound field must render its bound value. An empty number field (partial input such as `-`) is not taken as known. It is a small reconciler, not a full virtual DOM or a Blazor renderer. Stable IDs are recommended for interactive controls. File uploads, multi-value field collections, custom elements with internal state, and advanced IME behavior need further work.

From a timer, file watcher or other background task, use `await window.InvokeAsync(() => page.Reload())`. Both `Action` and `Func<Task>` run on the UI thread. Background calls run in order, each completing after its callback succeeds and the page renders. Calls on the UI thread start immediately. Exceptions propagate to the caller. In a headless test, use `session.WaitUntil(() => task.IsCompleted)` to run queued work. Use `RefreshAsync()` when the state has already changed.

`SendAsync(name, JsonElement)` dispatches a browser `CustomEvent`. Optional JS callers can use `await window.helix.invoke(name, value)` for request/reply and `window.helix.send` for events. `ExecuteScriptAsync` exposes WebView2's optional script API and returns JSON. Normal binding needs none of these JS APIs. `Ready` completes once, when the first page has loaded, its bridge is connected and the window is shown (unless `ShowOnStart` is false) with keyboard focus given to the page. Use it for startup work: putting focus on a field, closing a splash screen, restoring a scroll position, checks that update the page. It does not wait for the page to paint. `Focus` works only inside handlers, so set startup focus with `await window.Ready; await window.ExecuteScriptAsync("document.getElementById('name').focus()");`, and change state with `InvokeAsync`. Await it before making calls from a background task; `Closed` is the window-lifetime cancellation token. Subscribe to `UnhandledException` for application error reporting. Uncaught page errors and unhandled promise rejections arrive there as `HelixScriptException`. Without a subscriber, all errors are written to stderr and an attached debugger's output.

**Diagnostics** report wiring mistakes as soon as the page shows them, before anyone clicks: an `on:` attribute, form `action` or `formaction` naming an unregistered action (or `cancel/` of one), an event or modifier the bridge does not handle (`on:mouseover`, `on:click.stpo`), a `refresh:` or `RefreshAsync` region that no render has produced, a `data-hook` with no registered hook after the page's `load` event, siblings with the same `data-key`, an `AfterRender` element that does not exist, and, in debug mode, duplicate IDs. An invoked unknown action is a diagnostic too, not an `UnhandledException`; its request is rejected. Each mistake is reported once. Unbound fields are valid and not reported.

```csharp
window.Diagnostic += d => Console.Error.WriteLine($"{d.Code}: {d.Message}");   // d.Severity, d.Action, d.Region, d.ElementId
```

Without a subscriber they go to stderr and an attached debugger's output. In debug mode the page checks its markup after every render and shows diagnostics in the overlay; otherwise it checks the first page only. `helix.diagnostics()` in the page lists them.

## Native chrome

The C# host uses source-generated `LibraryImport` calls into Win32, DWM, and Microsoft's WebView2 loader. It uses the WebView2 composition controller and a DirectComposition visual so the full window can be client area while the host handles native resize hit tests. The parent uses a popup style with native resize/system-menu/minimize/maximize support and no stock caption.

Set `WindowOptions.BackgroundColor` (opaque ARGB) to match your page's background. The host paints this color behind the composition surface while the browser renders an enlarged viewport. Both demos use `0xFF11151C`. During interactive sizing, viewport updates are coalesced to a 16 ms timer, with the final exact bounds applied on exit. Redundant bounds and unchanged window-state messages are skipped. Browser rendering remains asynchronous; these measures prevent newly exposed client space from showing through to windows behind the app.

WebView2 methods are COM vtable calls, not DLL exports. Their wrappers use typed unmanaged function pointers and explicit reference counting. Callback objects implement `IUnknown` with `UnmanagedCallersOnly` entry points, native reference counts, and `GCHandle` roots; they do not use `ComImport`, RCWs, reflection, or runtime-generated marshalling. Events are unsubscribed and pending script completions are cancelled before releasing controller resources. The [LibraryImport mechanism](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/pinvoke-source-generation) generates platform-call marshalling at compile time.

```css
.titlebar { app-region: drag; -webkit-app-region: drag; window-drag: drag; }
.titlebar button { app-region: no-drag; -webkit-app-region: no-drag; window-drag: no-drag; }
```

`IsNonClientRegionSupportEnabled` enables the SDK's native draggable regions in the WebView. HTML form actions invoke native minimize/maximize/close operations. The OS owns drag loops, sizing, Aero snap, title-bar double-click, keyboard system commands, and the system menu. DWM owns the platform border/shadow/glow; it is not a simulated CSS effect. The demo adds its own CSS border.

Keep caption controls in normal layout, visible, and fixed in the title bar. Their rectangles are updated on render, resize, and scroll; arbitrary animated transforms and occluding overlays need additional hit-testing work. Explicitly exclude interactive descendants from drag regions. `window-drag` is emitted as a forward-compatible CSS declaration; actual support depends on the installed WebView2 engine. `app-region` is the verified API path.

`WindowOptions.SystemFrame = true` lets Windows draw the title bar, caption buttons and borders instead; the page then has no title bar of its own. The caption shows `Title` and the window icon, and follows the system's dark mode. `Width`, `Height` and the minimum size remain the page's size, with the frame added around it; `Bounds` is the outer window. `app-region` areas are ignored, and `window/...` actions still work.

A system-frame window can have a native menu bar under its caption. Windows then provides Alt, F10, `&` access keys, arrow keys and screen reader support, and the bar works while the page renders or reloads:

```csharp
window.Menu = [new MenuItem("file", "&File") { Items = [new("open", "&Open…") { Shortcut = "ctrl+o" }, MenuItem.Separator, new("exit", "E&xit")] }];
window.MenuItemClicked += id => { if (id == "exit") _ = window.CloseAsync(); };   // UI thread; the page renders after it
```

`Shortcut` is written as for `AddHotKey`, shown right-aligned (`Ctrl+O`), and chooses the entry while the window has focus; the page does not get those keys. Assign `Menu` again to change entries (`Checked`, `Enabled`), or `null` to remove the bar. The bar is added to the frame, so the page keeps its size. Assigning `Menu` without `SystemFrame` throws: a custom-frame window draws its menu bar in the page and opens its menus with `ShowMenuAsync`. In dark mode the bar and all native popup menus (`ShowMenuAsync`, tray, system menu) are drawn dark on Windows 10 1903 and later.

`WindowOptions.Backdrop = WindowBackdrop.Mica` (or `Acrylic`) has Windows 11 22H2 and later draw that material behind the page, in either frame. The WebView's background becomes transparent, so the material shows wherever the page is transparent: give `html` and `body` `background: transparent` and use translucent colors for surfaces. On older Windows the window keeps `BackgroundColor`, which a transparent page then shows. `window.Backdrop` says which applies, for example to render opaque surfaces instead.

**Native open state.** `<details>` and `<dialog>` keep the open state the user gave them across renders. They follow the model only when it renders a different value than before. `<dialog data-modal open>` opens with `showModal()`, which gives a backdrop, focus trapping and Escape. Use `on:close` to update the model when the user dismisses it. Popovers (`popover`, `popovertarget`) work without any script, and their state survives renders.

## Page scripts

Most apps need no JavaScript. When a part of the page really does (a canvas piano roll, a knob dragged at 60 frames per second, a column resizer), give its script an element of its own:

```cshtml
<canvas data-hook="pianoRoll" data-props="@JsonSerializer.Serialize(State.Notes, AppJson.Default.NoteArray)" data-value-track="@State.Track"></canvas>
<div id="splitter" data-ignore></div>
```

```js
helix.hook('pianoRoll', {
    signals: ['playStep'],
    mounted(el, ctx) {
        draw(el, ctx.props);
        el.addEventListener('click', e => ctx.send('noteClicked', { pitch: pitchAt(e) }), { signal: ctx.signal });
    },
    updated(el, ctx) { draw(el, ctx.props); },        // data-props changed in a render
    signal(el, name, value) { drawPlayhead(el, value); },  // window.Signal("playStep", 7), once per frame
    unmounted(el) { }
});
```

```csharp
window.On("noteClicked", e => state.Toggle(e["track"], int.Parse(e["pitch"])));   // e.Type == "hook", e.Hook == "pianoRoll"
```

- Renders update a hook element's attributes, including `data-props`, but never its children. `data-props` is the whole update contract: `updated` runs when it changes, with `ctx.props` parsed from JSON.
- `ctx.signal` is aborted after `unmounted` runs, which removes listeners added with `{ signal: ctx.signal }`. Async hook code checks `ctx.signal.aborted` before applying a late result.
- Changing `data-hook` to another name unmounts the old hook and mounts the new one on the rendered children; `data-hook=""` means no hook. Keyed moves keep a hook mounted.
- An error thrown by a hook callback, or a rejected promise from an async one, reaches `UnhandledException` as `Hook 'name' mounted: message`.
- `ctx.send(action, value)` runs an action without rendering, and `ctx.invoke` renders afterwards. An object value merges into the element's `data-value-*` values; anything else arrives as `value`.
- `data-ignore` leaves an element, its attributes and its children to page scripts entirely after its first render.
- `helix.hook` can be called from an inline script at the end of `<body>`, before the bridge starts. Serialize props with source-generated `System.Text.Json` metadata, so no reflection is needed.

## Desktop integration

The window and shell APIs need no JavaScript. Properties and methods can be called from any thread. Dialogs and menus return a `Task` and run on the window's UI thread.

```csharp
var window = new DesktopWindow(new WindowOptions
{
    Title = "Notes",
    PlacementKey = "main",               // saves and restores position, size and maximized state
    BackgroundColor = 0xFFFFFFFF,
    DarkBackgroundColor = 0xFF1E1E1E,    // used while Windows is in dark mode
}, render);

window.Title = "Notes - draft.md";
window.SetBounds(new WindowBounds(100, 100, 1200, 800));   // device-independent pixels
window.Closing += e => { if (state.Dirty) e.Cancel = true; };

window.On("open", async (e, token) =>
{
    if (await window.OpenFileAsync(new FileDialogOptions { Filters = [new("Markdown", "*.md")] }) is { } path)
        state.Load(path);
});
window.On("rowMenu", async (e, token) =>
{
    switch (await window.ShowMenuAsync([new MenuItem("rename", "&Rename"), MenuItem.Separator, new MenuItem("delete", "&Delete")]))
    {
        case "rename": state.StartRename(e["id"]); break;
        case "delete": state.Delete(e["id"]); break;
    }
});
```

| Area | API |
| --- | --- |
| Window | `Title`, `Bounds`, `SetBounds`, `Center`, `State`, `Minimize`, `Maximize`, `Restore`, `Show`, `Hide`, `Activate`, `IsVisible`, `Topmost`, `Zoom` (scales the page like browser zoom: `1.25` is 125%, from 0.25 to 5; users cannot change it), `Backdrop` (in effect). `Closing` can cancel. `WindowOptions.Resizable`, `SystemFrame`, `Backdrop` (Mica or Acrylic on Windows 11), `ShowOnStart`, `ShowBeforeLoad` (the window is on screen at once in the background color instead of when the page has loaded; Windows only), `PlacementKey`. |
| More windows | `other.Open()` opens another top-level window with its own taskbar button. It stays open when the window that opened it closes, and `Run` returns after the last top-level window has closed. `child.Open(owner)` opens an owned window: it stays above the owner, has no taskbar button and closes with it. `await child.ShowDialogAsync(owner)` also disables the owner until it closes. Call these on a running window's UI thread, for example inside an action. `Completion` completes when a window has closed. |
| Dialogs | `OpenFileAsync`, `OpenFilesAsync`, `SaveFileAsync` (confirms overwriting), `PickFolderAsync`, `ShowMessageAsync`. Cancelling returns `null` (or no files). |
| Menus | `ShowMenuAsync(items)` at the mouse pointer: `MenuItem(id, text)` with `Enabled`, `Checked`, `Items` (submenu), `Shortcut` (shown right-aligned), `MenuItem.Separator`. Returns the chosen id or `null`. `Menu` sets the menu bar of a `SystemFrame` window; `MenuItemClicked` reports its choices, including shortcuts. Tests: `session.ChooseMenuItem(id)`. |
| Notifications | `ShowNotification(new Notification(title, text) { ... })`, `UpdateNotification(tag, progress)`, `RemoveNotification(tag)`, `ClearNotifications()`, `NotificationActivated`; `Notifications.Unregister(appId)` in an uninstaller. See below. |
| Tray | `AddTrayIcon(tooltip)`: `Icon` (the bytes of an .ico file, such as a status or an animation frame; `null` shows the window's icon; the image nearest the small-icon size is used), `Menu`, `Click`, `MenuItemClicked`, `ShowNotification(title, text)` (a simple balloon, shown as a toast on Windows 10 and 11; returns false when nothing could be shown), `NotificationClicked`, `IsShown` and `IsShownChanged`, `Dispose()`. The icon is not shown without a taskbar (early at sign-in, while Explorer restarts, on Linux) and appears when one is created, so check `IsShown` before hiding the window to the tray. |
| Hotkeys | `using var key = window.AddHotKey("ctrl+alt+space", () => window.Activate());` registers a system-wide key combination, written as in helix-probe's `press`: `ctrl`, `alt`, `shift` or `meta`, then a letter, digit, `F1`–`F24`, `Space`, `Enter`, `Escape`, `Tab`, `Backspace`, `Delete`, `Insert`, `Home`, `End`, `PageUp`, `PageDown` or an arrow key (`ArrowUp`...). Case does not matter. The handler runs on the UI thread even while another app has focus. Holding the keys runs it once. If another app or window already holds the combination, `AddHotKey` throws `InvalidOperationException`; called before `Run` or from another thread, it reports that through `UnhandledException` instead. `Dispose()` unregisters it, and closing the window does too. On Linux hotkeys need X11; under Wayland `AddHotKey` throws. On macOS `ctrl` is ⌘ Command and `meta` is ⌃ Control. |
| Taskbar | `SetProgress(0.4)`, `SetProgress(null)`, `ProgressState.Paused`/`Error`/`Indeterminate`. `SetBadge(3)` shows a number as a round badge in the accent colour (above 99 it shows `99+`); `SetBadge(0)` or `SetBadge(null)` clears it. `SetBadge("warn.ico", "Sync failed")` shows your own icon; the text is what screen readers announce. Owned windows have no taskbar button, so `SetBadge` throws there. Windows 10 hides badges while "Use small taskbar buttons" is on. `Flash()` flashes the taskbar button and title bar until the user switches to the window. |
| One instance | `if (!SingleInstance.Claim(args: args)) return;` at startup. Later launches pass their arguments to the first instance's `SecondInstance` event, after its window is brought forward. |
| Links into the app | `Shell.RegisterProtocol("myapp")` makes `myapp:...` links (from a browser, an email or `Shell.Open`) start the executable with the link as its only argument; with `SingleInstance.Claim(args: args)`, a link opened while the app runs arrives in `SecondInstance` instead. Per user, no administrator rights; registering again updates the path. `Shell.UnregisterProtocol("myapp")` in an uninstaller. Validate the link like any other input. |
| Start at sign-in | `Startup.Enabled` (get and set, for a settings checkbox) adds or removes the executable in the current user's `Run` key; it reads false after the user disabled the app in Task Manager or the executable moved, and setting it true undoes that. `Startup.Enable("--minimized")` adds arguments; setting `Enabled = true` later keeps them. |
| Theme | `SystemTheme.Current` (`IsDark`, `Name`, `AccentColor`, `HighContrast`), readable in views. `<html>` gets `data-system-theme`, `data-high-contrast` and `--system-accent`, and `data-platform` (`windows`, `linux` or `macos`) for platform-specific CSS. Changes re-render the page and raise `ThemeChanged`. CSS `prefers-color-scheme` also follows Windows. |
| Printing | `ShowPrintDialogAsync()` opens the print preview, as Ctrl+P does in a browser (`system: true`: the Windows dialog, no preview); it completes once the dialog is open. `PrintAsync(options)` prints without a dialog, to `PrintOptions.Printer` or the default printer, and throws when the printer is not available. `PrintToPdfAsync(path, options)` writes a PDF. `PrintOptions`: `Landscape`, `Backgrounds`, `HeaderAndFooter` (title, date and page numbers), `Pages` (`"1-3, 5"`), `Printer`, `Copies`. The page's own `window.print()` opens the same preview and blocks its script until it closes. Style printed output with `@media print`. |
| Find in page | `await FindAsync("text")` highlights the matches, selects the first and returns their number, as Ctrl+F does in a browser (Helix leaves Ctrl+F to the app); each call starts again from the top. `FindNext()`, `FindPrevious()` (both wrap around) and `StopFind()`. `FindOptions`: `CaseSensitive`, `WholeWord`, `ShowFindBar` (default true: the browser's find bar with its counter and buttons; false for your own search box). `FindChanged` reports `FindStatus(Match, Count)` (Match is 1-based, 0 for none) and renders after the handler. The count does not follow later renders: search again after the page changes. Needs a recent WebView2 Runtime (`NotSupportedException` otherwise). |
| Power and session | `PowerChanged` (`PowerChange.Suspend`, `Resume`, `AcPower`, `Battery`; each raised once), `SessionChanged` (`SessionChange.Lock`, `Unlock`), `SessionEnding` (`SessionEndReason.Logoff`, `Shutdown`, `CloseApp`: see below). `Desktop.IdleTime` (since the last keyboard, mouse or touch input), `Desktop.OnBattery`, `Desktop.WindowSystem` (`Windows`, `MacOS`, or on Linux `X11` or `Wayland`). Sync after `Resume`; network connections may still be coming back. `using var awake = Desktop.PreventSleep("Downloading updates")` keeps the computer from sleeping while idle until disposed (`keepDisplayOn: true` keeps the screen on too); closing the lid or Start > Sleep still sleeps. |
| Shell | `Shell.Open(urlOrPath)`, `Shell.ShowInFolder(path)`, `Shell.MoveToTrash(path)` (a file or folder, without asking; throws `IOException` and leaves it in place when the system would delete it permanently, as on a drive without a Recycle Bin). |
| Clipboard | `Clipboard.GetText()`/`SetText(text)`, `GetFiles()`/`SetFiles(paths)` (as file managers copy and paste them), `GetImage()`/`SetImage(pngBytes)` (PNG; bitmaps that other apps copy are converted, and `SetImage` also puts a bitmap for apps that do not read PNG), `GetHtml()`/`SetHtml(html, text)` (an HTML fragment, with plain text for apps that paste only text). Each `Set` method replaces the clipboard's contents; `Get` methods return null when that kind of content is not there. Callable from any thread. |

Notifications are Windows toasts. Helix writes and escapes their XML:

```csharp
window.ShowNotification(new Notification("Updates available", "3 programs can be updated")
{
    Tag = "updates",                                     // the same tag replaces the earlier one
    Arguments = "show-updates",                          // returned when it is clicked
    Buttons = [new("update-all", "Update all"), new("later", "Later")],   // up to five
    Input = new("reply", "Type a reply"),                // optional text box
    Progress = new(0.4, "Downloading"),                  // null value: activity without an amount
    Silent = true, ExpiresAfter = TimeSpan.FromHours(4), Image = "logo.png",
});
window.UpdateNotification("updates", new(0.8, "Downloading"));   // false once it is gone
window.NotificationActivated += e =>                     // e.Arguments, e.ButtonId (null: the toast itself), e.Input["reply"]
{
    if (e.ButtonId is null or "update-all") window.Activate();
};
```

The first notification registers the app with Windows under `WindowOptions.AppId` (spaces removed): `Title` as its name, the window's icon, and an activator in `HKCU\Software\Classes`. No Start menu shortcut is needed. A click while the app runs raises `NotificationActivated` on the window that later launches reach (see `SingleInstance`). A click after the app exited starts it with a `-ToastActivated` argument, and the event is raised once its window runs; an app that starts hidden in the tray can check for that argument. `WindowOptions.NotificationLaunchArgument = "--toast-activated"` replaces it, to match the app's other options. `Notifications.Unregister(appId)` removes the registration and the app's toasts. MSIX packaging is not tested. `HelixTestSession` records shown notifications in `Notifications` and clicks them with `ActivateNotification(notification, buttonId, input)`.

Window events (`LinkOpening`, `SecondInstance`, `ThemeChanged`, `NotificationActivated`, `PowerChanged`, `SessionChanged`, tray icon clicks, menu choices and notification clicks, and hotkey presses) re-render the page after their handlers, like `On` handlers. `Closing` and `SessionEnding` do not.

At logoff and shutdown, and when an installer closes the app through the Restart Manager, each window raises `SessionEnding`, then `Closing`, whose `Cancel` is then ignored, and closes: its placement is saved and WebView2 shuts down. Windows may end the process soon after, so save synchronously in either handler. Helix never blocks logoff. `HelixTestSession` raises these with `ChangePower`, `ChangeSession` and `EndSession(reason)`.

In a console app (for example one started with `dotnet run`), Ctrl+C or Ctrl+Break closes the app's top-level windows properly: `Closing` runs and WebView2 shuts down cleanly. A second Ctrl+C ends the process.

Keyboard shortcuts need no API: put `on:keydown.ctrl.k="palette"` on `<body>`. On macOS `.ctrl` is ⌘, as in menus. To show a shortcut, write it with `Desktop.KeyLabel("ctrl+k")`: Ctrl+K on Windows and Linux, ⌘K on macOS. A lone modifier works too, as in `@Desktop.KeyLabel("ctrl")-click`.

`--window-client-width` and `--window-client-height` on `<html>` give the native client size in CSS pixels, including fractional pixels at high DPI. Use `body { width: var(--window-client-width, 100%); height: var(--window-client-height, 100vh); }` for a window frame: Chromium can round its viewport beyond the native clipping edge. These variables update during resize and survive page renders; they are also available in `StaticWindow`.

## Assets and trust

Everything the page loads comes from `https://app.helix.local/`. Reference assets with absolute URLs. A request is answered by the first of these that applies:

1. The app document, `index.html`, served from memory.
2. `window.MapResources(prefix, handler)`. The handler gets the decoded path after the prefix. It may be async, the longest prefix wins, and `null` is a 404. `ResourceResponse.Text`, `Bytes` and `File` build responses. Use this for generated content, such as program icons or user themes.
3. Embedded assets, for single-executable apps. Set `<HelixEmbeddedAssets>wwwroot</HelixEmbeddedAssets>` in the project and `WindowOptions.EmbeddedAssets = typeof(Program).Assembly`.
4. `WindowOptions.AssetDirectory`, streamed from disk. Paths that leave the folder are a 404.

The content type follows the file extension. Supply a restrictive CSP appropriate for your assets; the demo allows only its own inline styles and no page scripts. The library adds no HTML boilerplate or styles to your view.

The app document is served in memory at `https://app.helix.local/index.html` through `WebResourceRequested` and an SDK resource response. No HTTP server or HTML file is written. Only this document URL is allowed for top-level navigation. User-initiated `http`, `https`, and `mailto` links, including `target="_blank"`, open in the default browser or mail client; navigation and new windows from scripts are blocked, unless they run during a user gesture such as a click, the same rule browsers use for popups. `LinkOpening` can inspect or cancel each link (`e.Cancel = true`). The native bridge checks the message source, limits message size, disables host objects, and denies permission prompts. Browser autofill and password saving are off. Text fields keep the edit context menu (cut, copy, paste, spelling); other elements show none.

`WindowOptions.AppId` names the per-user folder (`%LOCALAPPDATA%\<AppId>\WebView2`); it defaults to the executable name and does not depend on `Title`. `IconPath` sets the window icon; by default the executable's own icon (`<ApplicationIcon>`) is used. `DevTools = true` (or debug mode) enables F12 and the Inspect menu. Only explicitly registered actions and bindings are callable. This is an application-content trust boundary: do not load untrusted scripts into your privileged app document. Form handlers should validate their input.

## Debugging and testing apps

Agents and people check an app the same way. `dotnet new helix` also writes an `AGENTS.md` with these steps.

**Debug mode.** `WindowOptions.Debug = true`, or the environment variable `HELIX_DEBUG=1` (no rebuild needed), turns on:
- dev tools (F12);
- page `console` output on stderr, or the `ConsoleMessage` event;
- an overlay that shows C# exceptions from handlers and renders, and diagnostics, over the page;
- a markup check after every render (diagnostics).

**Hot reload.** `dotnet watch` applies edits to the running app, which keeps its state, typed text and focus:
- `.cshtml` views (including layouts and child views) and C# code: the open windows render again after each edit. Edits that hot reload cannot apply, such as a view's `@inherits`, restart the app; `dotnet watch` asks first, or restarts at once with `--non-interactive`.
- Files under `<HelixEmbeddedAssets>`: Debug builds serve them from the project folder instead of the executable, without rebuilding. A changed stylesheet is swapped in once it has loaded. Other changed `href` and `src` files load again, and so do the stylesheets, because they may use those files. A changed `.js` file reloads the page, which then renders again from the model. Page scripts can listen for `helixassets` (`e.detail` lists the changed paths).

Helix's build targets enable this in Debug builds only: they turn on the startup hooks that `PublishAot` turns off and `dotnet watch` needs. Published apps contain none of it. `<HelixHotReload>false</HelixHotReload>` turns it off.

`RemoteDebuggingPort`, or `HELIX_DEBUG_PORT`, opens the Chrome DevTools Protocol for external tools (on Linux and macOS, the subset `helix-probe` uses). The app then uses a separate `WebView2-Debug` (`WebKit-Debug`) profile, so it can run beside a normal instance and probe runs don't touch the user's data. Never ship it enabled, because any local process could then control the page.

**Tracing.** To find out what is slow, subscribe to `Trace`. Each action and binding invocation, render and effects application is one `HelixTraceEntry`, raised on the UI thread:

```csharp
window.Trace += entry => Console.Error.WriteLine(entry);
// action search #12: completed, queue 0.0 ms, handler 212.4 ms, render wait 3.1 ms (render #40)
// render results #40: markup 2.6 ms, 1204311 bytes, page 48.0 ms
```

An action's `QueueTime` is spent behind earlier invocations of the same action, `HandlerTime` in the handler (awaits included), and `RenderWait` until its render was posted; `RenderId` names that render and `Outcome` says how it ended (`Completed`, `Ignored`, `Superseded`, `Cancelled`, `Failed`). A render's `MarkupTime` is the C# view, `Bytes` the message size, and `PageTime` the page's parsing, reconciling and after-render work (hooks, `helixrender` listeners), not layout or paint. An `Effects` entry has the invocation's ID and the page's time for its effects. Each duration is measured in one process, so host and page clocks are never compared. Render and effects entries arrive after the page reports its time; headless, `PageTime` is null. The first page, which arrives with the document, is not traced, and window events (hotkeys, tray clicks) show only as their renders. Without a subscriber nothing is measured or kept, and the page sends nothing.

**Headless tests.** `HelixTestSession` runs a window's bindings, handlers, renders, regions and signals without a native window. Build the window in a method that tests can call:

```csharp
var session = Helix.Testing.HelixTestSession.Start(App.CreateWindow(new AppState()));
session.Bind("name", "Ada");
session.Invoke("select", new Dictionary<string, string> { ["id"] = "42" });
Assert(session.Html.Contains("Hello, Ada."));
```

Both `Invoke` and `BeginInvoke` accept field state separately from `data-value-*` attributes, as in `session.Invoke("check", type: "change", value: "7", isChecked: false)`. `Invoke` waits for the handler and its render, including async work and refreshes inside the handler. `BeginInvoke` triggers an action and returns at once, so a test can overlap invocations, such as two searches answered in reverse order; later calls and `WaitUntil` run it on. `Bind` delivers a committed value, whatever the binding's `update:`. `Errors` lists reported exceptions, `Diagnostics` lists unknown actions in the rendered markup or invoked and unknown regions, `Effects` lists what `AfterRender` queued (recorded, not applied), and `Signals` holds the latest signal values. `window.Trace` works in a session too. Dialogs, menus and other native features are not available in a session.

**helix-probe.** `helix-probe` starts an app with a DevTools port and drives it with real keyboard and mouse input. `dotnet new helix` adds it to the tool manifest:

```bash
dotnet tool restore
dotnet helix-probe out/MyApp.exe fill "#name" Ada press Enter wait "document.querySelector('h1').textContent" '"Hello, Ada."' screenshot shot.png console
```

The steps are `eval`, `wait EXPR JSON`, `click`, `rightclick`, `dblclick`, `type`, `fill`, `press` (`Enter`, `Escape`, `ctrl+k`), `screenshot`, `sleep`, `console`, `diagnostics` (wiring mistakes the page and app found), `tracestart` and `trace` (the timings since `tracestart`, one JSON object per line, the latest 500; durations in milliseconds; the page's `helix.startTrace()` and `helix.trace()`). Any failure prints `FAIL` with the page's console output and exits with 1. The same `HelixProbe` class can be used from C# tests.

If the WebView2 Runtime is missing, `Run` throws `WebView2RuntimeNotFoundException` with the download link; on Linux, a missing GTK 4 or WebKitGTK 6.0 throws its base class, `BrowserEngineNotFoundException`. On Linux and macOS the executable is `out/MyApp`.

## Linux

The Linux host is a GTK 4 window with a WebKitGTK 6.0 web view, written like the Windows one: C# with `LibraryImport` into the system's GTK, GLib and WebKitGTK libraries, whose signatures `scripts/generate-gtk-abi.cs` generates from their GObject Introspection files. Views, bindings, events, actions, regions, virtual lists, signals, hooks, effects, tracing, diagnostics, debug mode and hot reload work unchanged. The differences:

- **Page origin.** The page is served from `helix://app/` instead of `https://app.helix.local/`, because WebKitGTK cannot serve `https:` itself. It is a secure context with the same rules. Use relative URLs (`/app.css`, `dyn/x`) and the page works on both; `DesktopWindow.Origin` gives the origin for code that needs it.
- **Drag areas.** WebKit does not support `app-region`, so Helix reads the `app-region` declarations of `<style>` elements, style attributes and the style sheets it serves, and moves the window through the compositor when the page is pressed there. A `data-window-drag="drag"` or `"no-drag"` attribute marks an area too. Resize edges are thin strips over the page's border; a double-click on a drag area maximizes, a right-click opens the window menu. GTK draws a custom-frame window's shadow, as Windows does, where the compositor allows it: always under Wayland, and under X11 window managers that support it (GNOME's, KDE's). Its corners stay square.
- **X11 and Wayland.** GTK uses Wayland in Wayland sessions and X11 in X11 sessions (Xfce, Cinnamon, MATE and most tiling window managers); `GDK_BACKEND=x11` runs an app on X11 under Wayland too, through XWayland. `Desktop.WindowSystem` says which one an app uses. Window position, keep-above, attention, the window icon and global hotkeys depend on it:
  - **Under X11** they work as on Windows. `Bounds` and `SetBounds` include the window manager's frame, `Center` uses the monitor's work area, saved placement restores the position, `Topmost` and `Flash` go to the window manager as `_NET_WM_STATE_ABOVE` and `_NET_WM_STATE_DEMANDS_ATTENTION`, and `IconPath` sets the window's icon (its PNG and 32-bit images).
  - **Under Wayland** apps cannot place windows or know where they are: `Bounds` reports the size with X and Y 0, `SetBounds` sets the size, `Center`, `Topmost` and `Flash` do nothing, and saved placement restores the size and maximized state. `AddHotKey` throws, since Wayland gives apps no key grabs. An app also cannot bring itself to the front without the user's input: `Activate`, `Restore` after a minimize, and a later launch's `SecondInstance` make GNOME say that the app is ready instead.
- **Icons.** Docks and taskbars take the app's icon from its `.desktop` file, matched by the app ID (`WindowOptions.AppId`, else the executable's name). Under Wayland that is the only source; under X11 `IconPath` also sets the window's own icon, which window switchers show.
- **Taskbar progress and badges** use the launcher API of the Ubuntu dock, Dash to Dock and KDE, which find the app through the same `.desktop` file, named after the app ID (`<AppId>.desktop`). Without one, as under `dotnet run`, nothing shows; GNOME's own dash shows neither. Packages install theirs to `/usr/share/applications`; for development builds, `<HelixDesktopEntry>true</HelixDesktopEntry>` in the project writes one for the built executable to `~/.local/share/applications` on each Linux build, with the largest PNG image of `<ApplicationIcon>` as its icon (`<HelixAppId>` when the app sets `WindowOptions.AppId`, `<HelixDesktopName>` for the name shown); `dotnet clean` removes it. The launcher API has a value but no states: `Paused` looks like `Normal`, `Error` also marks the app as urgent (docks that support it draw attention to the icon), and `Indeterminate` hides the bar. Badges show counts; icon badges are not shown. Docks may count the app's unread notifications on their own.
- **Tray icons** are not available: `AddTrayIcon` returns an icon whose `IsShown` is false and whose `ShowNotification` returns false. GNOME shows tray icons only with an extension. **Global hotkeys** are key grabs under X11, which another app's grab of the same keys refuses, as on Windows; under Wayland, which would need the desktop portal's shortcut session, `AddHotKey` throws.
- **Notifications** go through the desktop's notification service. Buttons work; a reply field appears where the service supports inline replies (KDE), progress shows in the text as its percentage (KDE also draws a bar, GNOME none), and a click reaches the app only while it runs.
- **Dialogs and menus** are GTK's: `GtkFileDialog` (through the file chooser portal where there is one), `GtkAlertDialog` without icons, and popover menus at the pointer. File inputs open the same file dialog. A page cannot see a file's path, so Helix reads the paths of dropped files from the drop and of chosen files from the dialog, and `e.Files` holds them as on Windows.
- **Find in page** has no find bar; `WholeWord` matches at word starts.
- **Scrollbars** are the desktop's: GNOME's overlay scrollbars show while scrolling or near the edge. WebKitGTK (seen with 2.52) may leave out the vertical scrollbar of a scrolling element that contains another scrolling element; the inner one's scrollbars still show.
- **Printing** uses GTK's print dialog; `PrintToPdfAsync` prints to the "Print to File" printer.
- **Start at sign-in and URL schemes** are `.desktop` files in `~/.config/autostart` and `~/.local/share/applications`. **Single instance** forwards later launches over a socket in `$XDG_RUNTIME_DIR`. `Shell.MoveToTrash` throws for files on system mounts such as `/tmp`, which have no trash. A link nothing can open (no browser or mail app) is reported on stderr, as Windows shows its own message. **Power and session events** come from logind and UPower; `PreventSleep` takes a logind inhibitor, or the desktop portal's where logind asks for authentication.
- **Clipboard** is GTK's: text, HTML, files (as `text/uri-list`) and PNG images. Calls from other threads run on the UI thread and wait for it.
- **Automation.** `RemoteDebuggingPort` and `HELIX_DEBUG_PORT` open a small DevTools Protocol server in the app that answers `helix-probe` (`Runtime.evaluate`, `Input.*`, `Page.captureScreenshot`, console events). Input is real under X11 (XTest) and synthetic page events under Wayland. `<HelixAutomation>false</HelixAutomation>` leaves the server out of the executable (about 50 KB).

`scripts/linux/window-tests.sh` runs the window tests on a private Xvfb display, which is X11; with `openbox` installed, the X11 checks start it for the requests that need a window manager. `scripts/linux/check.sh` runs all Linux checks.

## macOS

The macOS host is an AppKit window with a WKWebView, written like the others: C# calling the Objective-C runtime through `LibraryImport` and typed function pointers to `objc_msgSend`, with the delegate classes it needs defined at run time. No Objective-C or Swift code, no bundle and no Xcode project are involved. Views, bindings, events, actions, regions, virtual lists, signals, hooks, effects, tracing, diagnostics, debug mode and hot reload work unchanged. The differences:

- **Page origin.** As on Linux, the page is served from `helix://app/`, a secure context; use relative URLs and `DesktopWindow.Origin`.
- **Keys.** Combinations are written for Windows and mean what Mac apps use there: in menu shortcuts and hotkeys `ctrl` is ⌘ Command, `alt` is ⌥ Option, `shift` is ⇧ and `meta` is ⌃ Control, so `ctrl+s` is ⌘S. The page's `.ctrl` and `.meta` filters and `HelixEvent.Ctrl` and `Meta` follow the same rule (`.ctrl` is ⌘, `.meta` is ⌃), so `on:keydown.ctrl.s` is ⌘S; DOM events in your own scripts keep the browser's `ctrlKey` and `metaKey`. `Desktop.KeyLabel("ctrl+shift+p")` writes ⇧⌘P for hints in the page.
- **Window frame.** A custom-frame window is a titled window whose content fills the title bar, with the title hidden, so the page draws its own title bar as on Windows, but the window keeps its traffic-light buttons, its rounded corners, shadow and resize edges. Helix centres the buttons on the page's title bar (the drag area under their top-left place) and indents them as far from its left edge as from its top; `<html>` gets `--window-controls-left`, the room they take in CSS pixels, so the title bar can pad its left by that and hide its own caption buttons with `[data-platform="macos"] .caption-controls { display: none; }`. The samples and the template do this. Drag areas work as on Linux (`app-region` declarations or `data-window-drag`): pressing there moves the window through AppKit, a double-click zooms it and a right-click opens the window menu. `SystemFrame = true` shows the standard title bar.
- **Window placement.** `Bounds` and `SetBounds` use top-left screen coordinates, with Y measured down from the top of the main screen, and include the title bar. `Center` centres in the visible frame (without the menu bar and the Dock). `Maximize` zooms the window to the visible frame; full screen counts as maximized too. `Topmost` uses the floating window level. `Flash` bounces the Dock icon once.
- **Menu bar.** Mac apps have one menu bar at the top of the screen: it shows the menus of the key window (or the window last brought to the front), between the application menu (About, Hide, Quit) and the Edit and Window menus, which provide copy and paste and window commands in the page. ⌘Q asks every window to close, which raises their closing events as a logoff would; a window that cancels keeps the app running.
- **Dock.** `SetBadge(count)` labels the Dock icon (icon badges are not shown); `SetProgress` draws a bar over the Dock icon, graphite for `Paused` and `Error`. An unbundled executable shows the generic executable icon, `IconPath` (an `.ico` or `.png`) replaces it while the app runs.
- **Tray icons** are status items in the menu bar, with the app's icon or the one given, and their menu on a click.
- **Global hotkeys** are Carbon hotkeys, which need no permission; keys another app holds exclusively are refused.
- **Notifications.** In an app bundle with a bundle identifier they go through the User Notifications framework, with buttons, a reply field and activation when clicked; the first one asks the user for permission. A plain executable, which that framework refuses, shows the title and text through AppleScript, without buttons or clicks. Progress shows in the text as on Linux.
- **Dialogs and menus** are AppKit's: `NSAlert`, `NSOpenPanel` and `NSSavePanel`, and popup menus at the pointer. File inputs open the same panel, and `e.Files` holds full paths as elsewhere.
- **Find in page** has no find bar: matches are highlighted and counted.
- **Printing** uses the system print dialog, which has Save as PDF; `PrintToPdfAsync` writes the PDF without a dialog.
- **Start at sign-in** is a launch agent in `~/Library/LaunchAgents`. **URL schemes** are handled by a small applet that Helix builds in `~/Applications/Helix Handlers` with `osacompile` and signs ad hoc, since macOS routes URLs to bundles only; it starts the app with the URL as its argument. **Single instance** forwards later launches over a local message port. **Power and session events** come from the workspace and screen lock notifications and the power sources; `PreventSleep` takes a power management assertion. `Shell.MoveToTrash` uses the Finder's trash.
- **Clipboard** is the general pasteboard: text, HTML, files and PNG images (TIFF images are converted).
- **Rendering while covered.** A window behind other windows or the lock screen keeps rendering, as on Windows and Linux, so timers, signals and animation frames keep running.
- **Virtual machines without a Metal GPU** (such as VMware's display adapter): WebKit cannot draw a CSS `filter` that changes after the page is drawn, so an element whose `filter` changes, for example `button:hover { filter: brightness(1.1) }`, disappears while hovered. A plain WKWebView without Helix does the same there. For hover and press feedback, change the background or use an inset `box-shadow` overlay instead, as the Showcase sample does.
- **Automation.** `RemoteDebuggingPort` and `HELIX_DEBUG_PORT` open the same small DevTools Protocol server as on Linux; input arrives as synthesized AppKit events, so it reaches the page as real clicks and keys without Accessibility permissions. The protocol's Ctrl modifier is ⌘ and its Meta is ⌃, so `helix-probe press ctrl+k` presses the same shortcut as on Windows. `<HelixAutomation>false</HelixAutomation>` leaves it out.
- **Profile.** The web data (storage, cookies, caches) lives in a WebKit data store of its own per app ID; the profile folder holds the app's other data.

`scripts/macos/window-tests.sh` runs the window tests in the logged-in user's session (also over ssh, and behind the lock screen); checks that would need Accessibility permission to post input to other apps report SKIP. `scripts/macos/check.sh` runs all macOS checks.

## Limitations

- Helix targets **Windows**, **Linux** and **macOS** on **x64** and **arm64**, all tested in CI; 32-bit x86 is not supported. The package and the template are tested on Windows x64 only.
- One blocking `Run` call runs a UI thread's windows: its own, any number of top-level windows opened with `Open()`, and owned windows.
- The reconciler is small, not a full virtual DOM: custom elements with internal state may need more work.
- Full screen reader and high-contrast audits have not been done.
- MSIX packaging is not tested.
- The custom-frame window uses its entire rectangle as client area and handles resize hit tests at its edges; maximized windows use the monitor work area. Caption controls must stay in normal layout: animated transforms and overlays above them need more hit-testing work.
