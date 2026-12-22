# Working on this app

A desktop app built with [Helix](https://github.com/mganss/Helix): C# state, Razor views (`.cshtml`), and a WebView2 window on Windows, a GTK and WebKitGTK window on Linux, or an AppKit and WKWebView window on macOS. The page has no application JavaScript. HTML attributes call C# handlers, and the view renders again after each one. The full API is in the [usage guide](https://github.com/mganss/Helix/blob/main/docs/usage.md).

## How it fits together

- `Program.cs`: `App.CreateWindow(state)` builds the window and registers every binding and handler. `Main` only calls `Run()`. Tests use the same method.
- `AppState`: plain C# state. Handlers change it; views read it.
- `*.cshtml`: views inherit `Helix.RazorView`. Compose with `@await RenderAsync(new Part { ... })` and layouts with `Layout = new Shell()`. `Raw(...)` marks trusted HTML; everything else is encoded.

## Connecting HTML to C#

| HTML | C# |
| --- | --- |
| `<input name="title" value="@State.Title">` | `window.Bind("title", (string v) => state.Title = v);` (also `(bool v)`, `(double v)`, `(int v)`, and `(string[] v)` for `<select multiple>`) |
| `<form action="save">...<button type="submit">` | `window.On("save", e => ...)`. Fields arrive in `e["field"]`, checkbox groups in `e.GetAll("tags")`, and file inputs as paths in `e.Files`. |
| `<button on:click="select" data-value-id="@x.Id">` | `window.On("select", e => state.Select(e["id"]));` |
| `on:dblclick`, `on:contextmenu`, `on:keydown.enter`, `on:input.debounce.200`, `on:click.stop`, `on:keydown.ctrl.k` | Same `On` handler; `e.Key`, `e.Ctrl`, `e.Value`, `e.ClientX`... |
| `<div on:drop="import">` | `window.On("import", e => ... e.Files ...)`: full paths of files dropped from the file manager. The element has `data-dragover` while hovered. |
| `<li draggable="true" on:dragstart="export">` | `window.On("export", async (e, token) => await window.StartDragAsync([path]))`: drags existing files out to the file manager or other apps (copy only unless `allowed:` says otherwise). Call it at once, while the button is held. |
| `formaction="cancel/import"` | Cancels the running `import` handler's token. |
| `formaction="window/close"` (`minimize`, `maximize`, `menu`) | Native window commands. For a Windows-drawn title bar instead of the page's own, set `WindowOptions.SystemFrame = true` and remove the page's title bar. A system-frame window takes a native menu bar: `window.Menu = [new MenuItem("file", "&File") { Items = [new("open", "&Open…") { Shortcut = "ctrl+o" }] }]` with `window.MenuItemClicked += id => ...` (shortcuts included; `session.ChooseMenuItem(id)` in tests). |

Rules that prevent most bugs:

- **Write the lambda's parameter type** in `Bind`: `(string v) =>`, `(bool v) =>`. An untyped lambda can match several overloads.
- **Give repeated and interactive elements a stable `id` or `data-key`**, so focus, selection and scroll survive renders.
- **Focus or scroll from C#, not script:** inside a handler, `window.AfterRender.Focus("search")`, `.ScrollIntoView("row-7")` or `.ScrollToEnd("log")` applies after its render, so the element may be new.
- For startup work and from background tasks, await `window.Ready` (first page loaded, window shown; set startup focus with `ExecuteScriptAsync`), then use `await window.InvokeAsync(() => page.Reload())` to change state on the UI thread and render. Async callbacks work too.
- **Long work goes in async handlers** that take the token: `window.On("import", async (e, token) => { state.Busy = true; await window.RefreshAsync(); ... })`. Different handlers run concurrently; repeated calls of one handler run in order. Add `concurrency: ActionConcurrency.IgnoreWhileRunning` to drop clicks while it runs.
- **Searches and previews use `OnLatest`:** `window.OnLatest("search", (e, token) => service.SearchAsync(e["q"], token), r => state.Results = r, refresh: "results")`. Only the newest result applies and renders; the loader must not change state.
- **Don't name a lambda parameter `_` if the body uses `_ =` as a discard.** Inside the lambda, `_` is then the parameter.
- **Keep the executable small.** LINQ `Select` over a sequence of a class, or any LINQ over tuples, adds about 100 KB (the .NET runtime's type loader): use a loop or `List.ConvertAll`. The `JsonElement` overloads of `MapAction` and `Bind` add System.Text.Json, about 100 KB more; prefer the typed ones.

## Big or fast pages

- `@await Region("details", () => new Details { Item = State.Selected })` with `window.On("select", ..., refresh: "details")` re-renders only that part. The factory must read from `State`, not from values computed earlier in the page.
- `refresh: Refresh.None` on `On` or `Bind` renders nothing: for frequent input, paired with a signal or a later `RefreshAsync()`.
- `update: BindingUpdate.Change` on `Bind` sends the value when the field commits (blur, Enter, a checkbox or select change, before its form submits), not on every keystroke. Text bindings never receive unfinished IME text.
- `@await VirtualList("rows", State.Items, 28, (Item i) => new Row { Item = i }, tag: "tbody")` renders only the visible rows. Every row must be exactly 28 CSS px tall.
- `window.Signal("progress", 0.4)` with `<progress data-signal-attr="value:progress">` (also `data-signal-text`, `-style`, `-class`) updates values without rendering, from any thread.
- `<dialog data-modal open="@State.Confirming" on:close="cancelConfirm">` gives a real modal. `<details>` and `popover` need no code.

## Native features (no JavaScript)

`window.OpenFileAsync`, `SaveFileAsync`, `PickFolderAsync`, `ShowMessageAsync`, `ShowMenuAsync([new MenuItem("id", "&Text")])`, `AddTrayIcon` (`tray.Icon = File.ReadAllBytes("busy.ico")` changes its image; `null` restores the window icon; hide the window to the tray only when `tray.IsShown`), `AddHotKey("ctrl+alt+space", handler)` (system-wide; throws if another app holds it; dispose to unregister), `SetProgress`, `SetBadge(unreadCount)` (taskbar number badge; 0 or null clears it) or `SetBadge("file.ico", "description")`, `Title`, `SetBounds`, `Zoom` (1.25 shows the page at 125%), `Closing` (set `e.Cancel`; at logoff or shutdown `SessionEnding` runs first and the window closes anyway, so save synchronously), `PowerChanged` (`PowerChange.Resume`: sync again) and `SessionChanged` (lock, unlock), `LinkOpening` (inspect or cancel links that leave the app; like tray and theme events, it re-renders after the handler), `PrintToPdfAsync(path, new PrintOptions { Landscape = true })`, `ShowPrintDialogAsync()` (print preview) and `PrintAsync()` (no dialog; style the output with `@media print`), `await FindAsync(text)` (find in page: highlights, returns the count; `FindNext`, `FindPrevious`, `StopFind`; `FindChanged` gives "3 of 12" for your own search box with `new FindOptions { ShowFindBar = false }`; Ctrl+F is yours to bind), and `WindowOptions.PlacementKey`. More windows, opened inside a handler: `new DesktopWindow(...).Open()` for another top-level window (`Run` returns when the last one closes), `.Open(window)` for an owned window, or `await ShowDialogAsync(window)`. Notifications: `window.ShowNotification(new Notification("Title", "Text") { Tag = "sync", Buttons = [new("open", "Open")] })` shows a Windows toast; `NotificationActivated` gets the clicked button (`e.ButtonId`, null for the toast itself) and runs after the app is started with `-ToastActivated` (or `WindowOptions.NotificationLaunchArgument`) by a click after it exited; `UpdateNotification(tag, progress)` and `RemoveNotification(tag)` find it by tag. Also `SingleInstance.Claim(args: args)` (with `Shell.RegisterProtocol("myapp")`, `myapp:` links opened while the app runs arrive in `SecondInstance`), `window.Flash()` (taskbar attention), `using var awake = Desktop.PreventSleep("reason")`, `Startup.Enabled` (start at sign-in; `Startup.Enable("--minimized")` for arguments), `SystemTheme.Current`, `Shell.Open`, `Shell.MoveToTrash(path)`, and `Clipboard` (`GetText`/`SetText`, `GetFiles`/`SetFiles(paths)`, `GetImage`/`SetImage(pngBytes)`, `GetHtml`/`SetHtml(html, text)`; null when absent). Files: `window.MapResources("icons/", path => ResourceResponse.Bytes(...))`, or `<HelixEmbeddedAssets>wwwroot</HelixEmbeddedAssets>` with `WindowOptions.EmbeddedAssets = typeof(Program).Assembly`.

If something truly needs script (a canvas, a 60 fps drag), use a hook: `<canvas data-hook="chart" data-props="...">` plus `helix.hook('chart', { mounted(el, ctx) {...}, updated(el, ctx) {...} })`. Send to C# with `ctx.send('action', {...})`. Add listeners with `{ signal: ctx.signal }`; it aborts when the hook unmounts.

## Verify your change

1. **Build:** `dotnet build`. Warnings are errors.
2. **Test handlers and views without a window**, in a test project that references this one:
   ```csharp
   var session = Helix.Testing.HelixTestSession.Start(App.CreateWindow(new AppState()));
   session.Bind("name", "Ada");
   session.Invoke("greet");
   if (!session.Html.Contains("Hello, Ada.")) throw new Exception(session.Html);
   ```
   Both `Invoke` and `BeginInvoke` accept field state separately from `data-value-*` attributes, as in `session.Invoke("check", type: "change", value: "7", isChecked: false)`. `Invoke` waits for the handler and its render. `BeginInvoke` returns immediately. `session.Errors` lists exceptions; `session.Diagnostics` lists misspelled actions in the markup and misspelled regions, and should be empty; `session.Effects` lists what `AfterRender` queued; `session.Prints` lists print dialogs, printing and PDFs (nothing is printed or written); `session.Finds` lists find in page requests (`session.FindMatches` sets the count `FindAsync` returns; the page is not searched).
3. **Run it with debugging:** `$env:HELIX_DEBUG = "1"; dotnet run` (in a Linux or macOS shell, `HELIX_DEBUG=1 dotnet run`). This opens dev tools on F12, writes page `console` output to stderr, and shows C# exceptions and diagnostics (wiring mistakes) over the page. With `dotnet watch` instead of `dotnet run`, edits to `.cshtml`, C# and `assets/` files apply to the running window, which keeps its state; edits that hot reload cannot apply restart the app.
4. **Drive the real app and look at it** (works with the published executable too):
   ```bash
   dotnet tool restore
   dotnet publish -c Release -r win-x64 -o out   # on Linux: -r linux-x64, on macOS: -r osx-x64 or osx-arm64, then out/HelloWorld
   dotnet helix-probe out/HelloWorld.exe fill "#name" Ada press Enter wait "document.querySelector('h1').textContent" '"Hello, Ada."' screenshot shot.png console diagnostics
   ```
   Steps: `eval`, `wait EXPR JSON`, `click`, `rightclick`, `dblclick`, `type`, `fill`, `press` (`Enter`, `Escape`, `ctrl+k`), `screenshot`, `sleep`, `console`, `diagnostics` (prints wiring mistakes such as unknown actions, events, modifiers, regions or hooks; none should appear). To find what is slow, put `tracestart` before the steps and `trace` after them: each action's `handler` time, each render's `markup` time and `bytes`, and its `page` time (reconciling in the browser), in milliseconds. **Open the screenshot and check it**; layout bugs only show there. Input is real keyboard and mouse input through the browser.

## Publish

`dotnet publish -c Release -r win-x64` produces a Native AOT executable. Ship `WebView2Loader.dll` beside it. Users need the Evergreen WebView2 Runtime; if it is missing, `Run` throws `WebView2RuntimeNotFoundException`.

On Linux, `dotnet publish -c Release -r linux-x64` (run on Linux) produces one executable; users need `libgtk-4-1` and `libwebkitgtk-6.0-4` (else `BrowserEngineNotFoundException`). The page is served from `helix://app/` there, so use relative URLs. No tray icons. Under Wayland, window positions, `Topmost` and `Flash` are the compositor's, the app cannot bring itself to the front, and `AddHotKey` throws; under X11 (and with `GDK_BACKEND=x11`) they work. `Desktop.WindowSystem` says which applies. Docks show progress and badges only for an app with a `.desktop` file; `<HelixDesktopEntry>true</HelixDesktopEntry>` in the project writes one for development builds. The usage guide's Linux section lists the rest. `helix-probe` works the same; run it under `xvfb-run` to keep the desktop free.

On macOS, `dotnet publish -c Release -r osx-x64` (or `osx-arm64`, run on a Mac with the Xcode Command Line Tools) produces one executable that needs nothing installed. The page is served from `helix://app/` as on Linux. In menu shortcuts, hotkeys and `on:keydown.ctrl...` filters `ctrl` means ⌘ Command and `meta` means ⌃ Control, so write `ctrl+s` as on Windows, and show shortcuts with `Desktop.KeyLabel("ctrl+s")` (⌘S there, Ctrl+S elsewhere). The window keeps its traffic-light buttons on the page's title bar: `app.css` hides the page's caption buttons under `[data-platform="macos"]` and pads the title bar by `--window-controls-left`. The menu bar is at the top of the screen and shows the key window's menus. Full notifications (buttons, replies, clicks) and the app's own Dock name and icon need an `.app` bundle with a bundle identifier; a plain executable shows simple notifications. The usage guide's macOS section lists the rest. `helix-probe` works the same.
