using System.Text.Json.Serialization;
using Helix;

namespace Showcase;

/// <summary>A page of the showcase.</summary>
public sealed record Section(string Id, string Title, string Eyebrow, string Icon, string Lead);

/// <summary>What the info panel says about an element with <c>data-info="key"</c>. <see cref="Works"/> names the
/// platforms of a feature that some lack; where <see cref="Available"/> is false the page dims its controls.</summary>
public sealed record Feature(string Title, string Text, string Api)
{
    public string? Works { get; init; }
    public bool Available { get; init; } = true;
    /// <summary>The feature, limited to the platforms <paramref name="works"/> names.</summary>
    public Feature Only(string works, bool available) => this with { Works = works, Available = available };
}

/// <summary>What this system offers, for the features that need a particular platform.</summary>
public static class Platform
{
    /// <summary>Windows 11 22H2 (build 22621) and later draw the Mica backdrop.</summary>
    public static bool Mica => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
    /// <summary>Placing windows, keeping them on top, flashing them and global hotkeys: Windows, and Linux under X11.</summary>
    public static bool WindowControl => Desktop.WindowSystem != WindowSystem.Wayland;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Dictionary<string, Feature>))]
[JsonSerializable(typeof(string))]
internal sealed partial class ShowcaseJson : JsonSerializerContext;

public static class Sections
{
    public static IReadOnlyList<Section> All { get; } =
    [
        new("inputs", "Bindings & events", "VIEWS AND DATA", "keyboard", "Fields, sliders and selects bound to C# properties, and DOM events that call C# handlers. No JavaScript in the app."),
        new("actions", "Actions", "ASYNC HANDLERS", "play", "Handlers can be async and long-running. They run in order, can be cancelled, can ignore repeated clicks, or keep only the newest result."),
        new("rendering", "Rendering", "FAST UPDATES", "list", "Every change renders the page by default. Regions, signals and virtual lists keep big or busy pages cheap, and the reconciler keeps what the user typed."),
        new("window", "Windows", "NATIVE CHROME", "window", "A custom title bar drawn by the page with native snapping and resizing, more windows of every kind, and the system’s theme."),
        new("desktop", "Desktop", "DESKTOP INTEGRATION", "monitor", "Dialogs, menus, the tray, global hotkeys, the taskbar, toast notifications and the shell, all from C#."),
        new("files", "Files & data", "IN AND OUT", "folder", "Drag files in and out, the clipboard in every format, find in page, printing and PDF export."),
        new("system", "System & tools", "THE REST", "pulse", "Power and session events, start at sign-in, one instance with links into the app, and tools to measure and debug."),
    ];

    public static Section Get(string id) => All.FirstOrDefault(s => s.Id == id) ?? All[0];

    /// <summary>The info panel's hook props: the current section, as JSON.</summary>
    public static string Props(string id) => System.Text.Json.JsonSerializer.Serialize(id, ShowcaseJson.Default.String);
}

public static class Features
{
    /// <summary>"true" for the aria-disabled attribute of a control whose feature this system lacks, else null, which Razor drops.</summary>
    public static string? Off(string key) => All.TryGetValue(key, out var feature) && !feature.Available ? "true" : null;

    public static Dictionary<string, Feature> All { get; } = new()
    {
        // Sections
        ["section:inputs"] = new Feature("Bindings & events", "Bind connects a named field to a C# setter; every edit updates the model and renders the page. on:<event> attributes call C# handlers with a typed HelixEvent. Point at any control on this page to learn what it uses.",
            "window.Bind(\"name\", (string v) => state.Name = v);\nwindow.On(\"pad\", e => state.Last = e);"),
        ["section:actions"] = new Feature("Actions", "Handlers registered with On or MapAction are actions. Repeated invocations of one action run in order, different actions run concurrently, and each gets a CancellationToken.",
            "window.On(\"import\", async (e, token) => { … });"),
        ["section:rendering"] = new Feature("Rendering", "After a handler, Helix renders the Razor view and the bridge reconciles the DOM, keeping elements with a stable id or data-key. Regions, signals and virtual lists render less.",
            "window.On(\"tick\", Tick, refresh: \"stamp\");\nwindow.Signal(\"cpu\", 0.42);"),
        ["section:window"] = new Feature("Windows", "DesktopWindow is a native window hosting the browser: Win32 and WebView2 on Windows, GTK and WebKitGTK on Linux. Its title bar here is HTML with app-region: drag; the system still owns dragging, snapping and resizing.",
            "new DesktopWindow(new WindowOptions { Title = \"…\" }, render)"),
        ["section:desktop"] = new Feature("Desktop", "Desktop APIs need no JavaScript. Properties and methods can be called from any thread; dialogs and menus return a Task and run on the window’s UI thread.",
            "await window.OpenFileAsync(options)"),
        ["section:files"] = new Feature("Files & data", "Files dropped on an on:drop element arrive as full paths, on:dragstart starts a native drag out, and Clipboard reads and writes text, HTML, files and PNG images.",
            "window.On(\"drop\", e => Import(e.Files));"),
        ["section:system"] = new Feature("System & tools", "Events for power and session changes, per-user startup and protocol registration, and the tools that make an app easy to test: tracing, diagnostics, debug mode and helix-probe.",
            "window.PowerChanged += change => …;"),

        // Chrome
        ["titlebar"] = new Feature("Custom title bar", "This bar is part of the page. CSS app-region: drag makes it a native caption: drag it, double-click to maximize, or snap it (Win+Arrow on Windows). Its buttons opt out with app-region: no-drag.",
            ".titlebar { app-region: drag; }\n.titlebar button { app-region: no-drag; }"),
        ["caption"] = new Feature("Caption buttons", "Plain HTML buttons whose formaction is a window command. window/menu on the form opens the system menu with Alt+Space. On macOS the page hides them: the window keeps its own buttons on the left of the title bar, and the page leaves room for them with --window-controls-left.",
            "<button formaction=\"window/minimize\">\n<button formaction=\"window/maximize\">\n<button formaction=\"window/close\">"),
        ["theme"] = new Feature("System theme", "SystemTheme.Current says whether the system uses dark mode, its accent colour and high contrast. <html> gets data-system-theme and --system-accent, and changes re-render the page and raise ThemeChanged.",
            "SystemTheme.Current.IsDark\nwindow.ThemeChanged += theme => …;"),
        ["shortcuts"] = new Feature("Keyboard shortcuts", "Shortcuts need no API: the <body> carries on:keydown.ctrl.f.prevent. .prevent stops the browser’s own handling of the key. On macOS ctrl is ⌘, and Desktop.KeyLabel writes the hints the platform’s way.",
            "<body on:keydown.ctrl.f.prevent=\"openFind\"\n      on:keydown.ctrl.l.prevent=\"clearLog\">"),
        ["log"] = new Feature("Activity log", "A region named “log”. Window events (tray, toasts, power, theme, other instances) render the page after their handlers, so their entries appear here at once.",
            "@await Region(\"log\", () => new LogView { State = State })"),

        // Bindings & events
        ["bind"] = new Feature("Two-way binding", "Each field has a name and a Bind registration. An edit calls the setter, then the page renders, so the preview on the right follows as you type. Write the parameter type: it picks the overload.",
            "window.Bind(\"name\", (string v) => state.Name = v);\nwindow.Bind(\"pro\", (bool v) => state.Pro = v);"),
        ["bind-text"] = new Feature("Text field", "A string binding sends every edit. While an input method composes text, the binding waits and gets the committed text once. Renders never overwrite what you are typing.",
            "<input name=\"name\" value=\"@State.Name\" />\nwindow.Bind(\"name\", (string v) => state.Name = v);"),
        ["bind-select"] = new Feature("Select", "A select binds like a text field: the setter receives the chosen option’s value.",
            "window.Bind(\"plan\", (string v) => state.Plan = v);"),
        ["bind-int"] = new Feature("Number field", "(int v) and (double v) bindings parse the value. Text that is not a number yet, such as an empty field or a lone minus sign, is skipped instead of failing.",
            "window.Bind(\"seats\", (int v) => state.Seats = Math.Clamp(v, 1, 500));"),
        ["bind-radio"] = new Feature("Radio group", "Radios with the same name form one binding. The checked radio sends its value.",
            "<input type=\"radio\" name=\"size\" value=\"m\" checked=\"@(State.Size == \"m\")\" />\nwindow.Bind(\"size\", (string v) => state.Size = v);"),
        ["bind-bool"] = new Feature("Checkbox", "A (bool v) binding receives the checked state. Razor drops checked=\"@false\" entirely, so the attribute follows the model.",
            "<input type=\"checkbox\" name=\"pro\" checked=\"@State.Pro\" />\nwindow.Bind(\"pro\", (bool v) => state.Pro = v);"),
        ["bind-multi"] = new Feature("Multiple selection", "A (string[] v) binding receives every selected option of a <select multiple>.",
            "window.Bind(\"tags\", (string[] v) => state.Tags = v);"),
        ["resources"] = new Feature("Generated content", "The avatar is an SVG that C# writes for each name. MapResources serves any path under a prefix from the app’s origin; the handler may be async, and null is a 404.",
            "window.MapResources(\"avatar/\", path =>\n    ResourceResponse.Text(Avatar(path), \"image/svg+xml\"));"),
        ["signal-slider"] = new Feature("Slider without renders", "refresh: Refresh.None updates the model without rendering, for input that arrives often. A signal shows the value. on:change marks the end of the drag, for example to group undo.",
            "window.Bind(\"volume\", (double v) => {\n    state.Volume = v;\n    window.Signal(\"volume\", v);\n}, refresh: Refresh.None);"),
        ["bind-change"] = new Feature("Validate on commit", "BindingUpdate.Change sends the value when the field commits: on Enter, on blur, or before its form submits. The setter validates once instead of on every keystroke.",
            "window.Bind(\"email\", (string v) => Validate(v),\n    update: BindingUpdate.Change);"),
        ["events"] = new Feature("Mouse events", "on:click, on:dblclick, on:auxclick and on:contextmenu call the same handler here. HelixEvent carries Type, Button, ClientX/Y, ScreenX/Y, the modifier keys and data-value-* values.",
            "<div on:click=\"pad\" on:contextmenu=\"pad\"\n     data-value-zone=\"pad\">\nwindow.On(\"pad\", e => state.PadEvent = e);"),
        ["keys"] = new Feature("Keyboard events", "on:keydown and on:keyup deliver Key, Code and the modifiers. Key names and modifiers filter events: on:keydown.escape, on:keydown.ctrl.k.",
            "<input on:keydown=\"key\" />\nwindow.On(\"key\", e => state.KeyEvent = e);"),
        ["key-modifiers"] = new Feature("Modifier filters", $"on:keydown.ctrl.enter.prevent runs only for {Desktop.KeyLabel("ctrl+enter")} and keeps the textarea from inserting a line. The event’s Value is the field’s text; the field is cleared because the handler doesn’t keep it.",
            "<textarea on:keydown.ctrl.enter.prevent=\"addNote\">\nwindow.On(\"addNote\", e => state.Notes.Add(e.Value!));"),
        ["debounce"] = new Feature("Debounce and throttle", "One field, three handlers. .throttle.500 runs at most every 500 ms, and the last event of a burst still runs. .debounce.400 waits until typing pauses for 400 ms. Each renders only the counters region.",
            "<input on:input=\"inputRaw\"\n       on:input.throttle.500=\"inputThrottled\"\n       on:input.debounce.400=\"inputDebounced\" />"),
        ["region"] = new Feature("Region render", "RefreshAsync(\"counters\") renders only that region; its factory runs again on its own, so it reads from state. A refresh: argument does the same, but Helix reports a refresh: region that the page doesn’t show, and this one exists only on this section.",
            "window.On(\"inputRaw\", _ => {\n    state.RawInputs++;\n    _ = window.RefreshAsync(\"counters\");\n}, refresh: Refresh.None);"),

        // Actions
        ["async-action"] = new Feature("Async work", "An async handler resumes on the window’s thread. From background work, InvokeAsync runs a callback there and renders the page. RefreshAsync(\"job\") shows progress while it runs, and SetProgress mirrors it on the taskbar button.",
            "window.On(\"import\", async (e, token) => {\n    await Task.Delay(100, token);\n    await window.RefreshAsync(\"job\");\n});"),
        ["cancel"] = new Feature("Stop", "on:click=\"cancel/import\" cancels the running action’s token. So do CancelAction(\"import\") and closing the window. Different actions run concurrently, so Stop works while the import runs.",
            "<button on:click=\"cancel/import\">Stop</button>"),
        ["ignore-running"] = new Feature("Ignore while running", "A second click often arrives before the render that disables a button. With IgnoreWhileRunning, invocations that arrive while one runs are acknowledged without running.",
            "window.On(\"save\", SaveAsync,\n    concurrency: ActionConcurrency.IgnoreWhileRunning);"),
        ["latest"] = new Feature("Latest result wins", "OnLatest splits a handler into load and apply. Each search cancels the previous one and only the newest result reaches apply, even when an older search finishes later.",
            "window.OnLatest(\"search\",\n    (e, token) => SearchAsync(e.Value, token),\n    results => state.Results = results);"),
        ["after-render"] = new Feature("Focus and scroll after a render", "Sending a message adds an element. AfterRender queues effects that the page applies once this handler’s render has arrived, so they can target elements the render just created.",
            "window.AfterRender.ScrollToEnd(\"chat-list\");\nwindow.AfterRender.Focus(\"message\");"),
        ["scroll-into-view"] = new Feature("Scroll into view", "ScrollIntoView scrolls as little as needed to show an element.",
            "window.AfterRender.ScrollIntoView(\"chat-0\");"),
        ["errors"] = new Feature("Unhandled exceptions", "Exceptions from handlers and renders, uncaught page errors and rejected promises arrive in UnhandledException. Without a subscriber they go to stderr.",
            "window.UnhandledException += ex => Log(ex.Message);"),

        // Rendering
        ["regions"] = new Feature("Regions", "Region wraps a view in an element with data-region. refresh: \"stamp\" or RefreshAsync(\"stamp\") renders just that element; the rest of the page isn’t touched.",
            "@await Region(\"stamp\", () => new StampView { State = State })"),
        ["render-page"] = new Feature("Render the page", "Without a refresh argument a handler renders the whole page. Both counters change.",
            "window.On(\"stampPage\", _ => state.Stamp());"),
        ["signals"] = new Feature("Signals", "Signal pushes a string, number or boolean to the page without rendering, from any thread and at any rate; the page applies the newest value at most once per frame. Attributes choose text, a style property, an attribute or a class.",
            "<b data-signal-text=\"cpuText\">\n<div data-signal-style=\"--level:cpu\">\n<div data-signal-class=\"hot:cpuHot\">\nwindow.Signal(\"cpu\", 0.73);"),
        ["virtual-list"] = new Feature("Virtual list", "Only the rows near the visible part of the scroll container exist in the page. Scrolling asks C# for more rows. Rows must all have the same height. Filtering re-renders through a binding.",
            "@await VirtualList(\"rows\", State.FilteredRows, 30,\n    (FileRow r) => new RowView { Row = r }, tag: \"tbody\")"),
        ["reconciler"] = new Feature("The reconciler", "Renders update the DOM in place. Elements with a stable id or data-key are moved, not replaced, so fields keep their text, focus and selection.",
            "<li data-key=\"@planet\">…</li>"),
        ["native-state"] = new Feature("Native open state", "<details>, <dialog> and popovers keep the open state the user gave them across renders. They follow the model only when it renders a different value than before.",
            "<dialog data-modal open=\"@State.DialogOpen\" on:close=\"dialogClosed\">"),
        ["details"] = new Feature("Details", "on:toggle reports the new state in e.Open. Renders leave the user’s choice alone.",
            "<details on:toggle=\"detailsToggled\">\nwindow.On(\"detailsToggled\", e => Log(e.Open));"),
        ["dialog"] = new Feature("Modal dialog", "<dialog data-modal open> opens with showModal(): a backdrop, focus trapping and Escape. on:close tells the model when the user dismissed it.",
            "window.On(\"dialogClosed\", _ => state.DialogOpen = false);"),
        ["popover"] = new Feature("Popover", "HTML popovers work without script and survive renders.",
            "<button popovertarget=\"tips\">…</button>\n<div id=\"tips\" popover>…</div>"),
        ["diagnostics"] = new Feature("Diagnostics", "Helix reports wiring mistakes as soon as the page shows them: unknown actions, misspelled modifiers, missing regions, duplicate keys. This app writes them to the log.",
            "window.Diagnostic += d =>\n    Log($\"{d.Code}: {d.Message}\");"),

        // Windows
        ["window-props"] = new Feature("Window properties", "Title, Zoom and Topmost can be set from any thread. Bounds are in device-independent pixels; the page shows them with a signal from a background task.",
            "window.Title = \"…\";\nwindow.Topmost = true;\nwindow.Zoom = 1.25;"),
        ["window-title"] = new Feature("Title", "Bound to window.Title: the taskbar, Alt+Tab and the custom title bar follow as you type.",
            "window.Bind(\"windowTitle\", (string v) => window.Title = v);"),
        ["zoom"] = new Feature("Zoom", "Scales the page like browser zoom, from 0.25 to 5. Users cannot change it with Ctrl+wheel.",
            "window.Zoom = 1.25;"),
        ["topmost"] = new Feature("Always on top", "Topmost keeps the window above other windows.",
            "window.Topmost = true;").Only("Windows, and Linux under X11. Wayland does not let apps do this.", Platform.WindowControl),
        ["window-ops"] = new Feature("Position and state", "Center, SetBounds, Maximize, Minimize, Restore, Show, Hide and Activate. PlacementKey saves and restores position, size and maximized state between runs. Under Wayland, Linux windows cannot choose their position, so only the size is set and restored.",
            "window.SetBounds(new WindowBounds(x, y, 1280, 820));\nwindow.Center();"),
        ["center"] = new Feature("Center", "Center moves the window to the middle of its monitor’s work area, the part without taskbars and panels.",
            "window.Center();").Only("Windows, and Linux under X11. Wayland does not let apps do this.", Platform.WindowControl),
        ["minimize"] = new Feature("Minimize and restore", "Minimizes the window, then restores and activates it two seconds later. Under Wayland an app cannot bring itself to the front without the user’s input, so GNOME shows that it is ready instead.",
            "window.Minimize();\nawait Task.Delay(2000, token);\nwindow.Restore();"),
        ["hide"] = new Feature("Hide and show", "Hide removes the window from the screen and the taskbar; Show brings it back.",
            "window.Hide(); … window.Show();"),
        ["flash"] = new Feature("Flash", "Flashes the taskbar button and title bar until the user switches to the window; X11 window managers mark the window as wanting attention. Switch to another app within three seconds to see it.",
            "window.Flash();").Only("Windows, and Linux under X11. Wayland does not let apps do this.", Platform.WindowControl),
        ["more-windows"] = new Feature("More windows", "One Run call drives any number of windows on its thread. Run returns after the last top-level window has closed. Completion completes when a window has closed.",
            "other.Open();\nchild.Open(owner);\nawait dialog.ShowDialogAsync(owner);"),
        ["window-toplevel"] = new Feature("Top-level window", "Open() shows another window with its own taskbar button. It stays open when this window closes.",
            "new DesktopWindow(options, render).Open();"),
        ["window-owned"] = new Feature("Owned window", "Open(owner) shows a window that stays above its owner, has no taskbar button and closes with it.",
            "palette.Open(window);"),
        ["window-dialog"] = new Feature("Modal dialog window", "ShowDialogAsync(owner) also disables the owner until the dialog closes, then completes. The dialog’s own handler stores its answer.",
            "await dialog.ShowDialogAsync(window);\nstate.DialogResult = answer;"),
        ["window-menu"] = new Feature("System frame and menu bar", "SystemFrame = true lets the system draw the title bar and borders. Such a window can have a native menu bar with access keys and shortcuts.",
            "child.Menu = [new MenuItem(\"file\", \"&File\") { Items = […] }];\nchild.MenuItemClicked += id => …;"),
        ["window-mica"] = new Feature("Mica backdrop", "Windows draws the Mica material, tinted by the wallpaper, behind a transparent page. Elsewhere the window keeps its background colour; window.Backdrop says which applies.",
            "new WindowOptions { Backdrop = WindowBackdrop.Mica }").Only("Windows 11 22H2 and later.", Platform.Mica),

        // Desktop
        ["dialogs"] = new Feature("Common dialogs", "The system’s file dialogs and message boxes. Each returns a Task; cancelling returns null.",
            "var path = await window.OpenFileAsync(new FileDialogOptions {\n    Filters = [new(\"Text\", \"*.txt;*.md\")] });"),
        ["dialog-open"] = new Feature("Open a file", "OpenFileAsync shows the open dialog with filters and returns the chosen path, or null.",
            "await window.OpenFileAsync(new FileDialogOptions { Title = \"…\" })"),
        ["dialog-open-many"] = new Feature("Open several files", "OpenFilesAsync allows a multiple selection and returns every path.",
            "string[] paths = await window.OpenFilesAsync();"),
        ["dialog-save"] = new Feature("Save as", "SaveFileAsync asks before overwriting an existing file. DefaultExtension is added when the user types none.",
            "await window.SaveFileAsync(new FileDialogOptions {\n    FileName = \"notes.txt\", DefaultExtension = \"txt\" })"),
        ["dialog-folder"] = new Feature("Pick a folder", "PickFolderAsync shows the folder picker.",
            "await window.PickFolderAsync()"),
        ["message-box"] = new Feature("Message box", "ShowMessageAsync shows a message box with buttons and an icon (Linux draws none) and returns the button that was pressed.",
            "await window.ShowMessageAsync(\"Save changes?\", \"Showcase\",\n    MessageButtons.YesNoCancel, MessageIcon.Question)"),
        ["show-in-folder"] = new Feature("Show in folder", "Opens the file manager (Explorer on Windows) with the file selected.",
            "Shell.ShowInFolder(path);"),
        ["context-menu"] = new Feature("Context menus", "on:contextmenu calls a handler (and always prevents the browser’s menu). ShowMenuAsync shows a native menu at the pointer and returns the chosen id, or null.",
            "var id = await window.ShowMenuAsync([\n    new MenuItem(\"open\", \"&Open\") { Shortcut = \"ctrl+o\" },\n    MenuItem.Separator, …]);"),
        ["tray"] = new Feature("Tray icon", "AddTrayIcon puts an icon in the notification area with a tooltip, a click event and a native menu. IsShown says whether it is there. Dispose removes it; closing the window does too.",
            "var tray = window.AddTrayIcon(\"Helix Showcase\");\ntray.Menu = [new MenuItem(\"show\", \"&Show\")];\ntray.Click += () => window.Activate();").Only("Windows only. On Linux the icon is not shown.", OperatingSystem.IsWindows()),
        ["tray-balloon"] = new Feature("Tray balloon", "A simple notification from the tray icon, shown as a toast on Windows 10 and 11. NotificationClicked reports a click.",
            "tray.ShowNotification(\"Hello\", \"From the tray icon\");").Only("Windows only, like the tray icon.", OperatingSystem.IsWindows()),
        ["hotkey"] = new Feature("Global hotkey", "AddHotKey registers a system-wide key combination. The handler runs on the UI thread even while another app has focus. It throws when another app already holds the keys.",
            "var key = window.AddHotKey(\"ctrl+alt+h\", () => window.Activate());\nkey.Dispose();").Only("Windows, and Linux under X11. Wayland does not let apps do this.", Platform.WindowControl),
        ["taskbar"] = new Feature("Taskbar button", "Progress with four states, a number badge in the accent colour, or your own badge icon. On Linux the Ubuntu dock, Dash to Dock and KDE show progress and counts for an app with a .desktop file named after its app id. Packages install one; the Showcase’s Linux build writes one (HelixDesktopEntry in its project). GNOME’s own dash shows neither.",
            "window.SetProgress(0.4);\nwindow.SetBadge(3);"),
        ["taskbar-progress"] = new Feature("Taskbar progress", "SetProgress(value, state) with Normal, Paused, Error and Indeterminate. null clears it. Linux docks show the value only: Paused looks like Normal, Error marks the app as urgent where the dock supports it, and Indeterminate hides the bar.",
            "window.SetProgress(0.4, ProgressState.Paused);\nwindow.SetProgress(null);"),
        ["taskbar-badge"] = new Feature("Taskbar badge", "SetBadge(count) shows a round badge; above 99 it shows 99+. 0 or null clears it. Windows 10 hides badges with small taskbar buttons.",
            "window.SetBadge(state.Badge);"),
        ["toast"] = new Feature("Toast notifications", "Notifications with buttons, a text box and progress. On Windows they are toasts: Helix writes and escapes the XML, registers the app on first use, and clicks arrive in NotificationActivated even after the app has exited. On Linux the desktop’s notification service shows them, a reply box only where it supports one (KDE), and clicks arrive while the app runs.",
            "window.ShowNotification(new Notification(\"Title\", \"Text\") {\n    Tag = \"demo\", Buttons = [new(\"ok\", \"OK\")],\n    Input = new(\"reply\", \"Type a reply\"),\n    Progress = new(0.2, \"Downloading\") });"),
        ["toast-progress"] = new Feature("Update a toast", "UpdateNotification changes the progress of the toast with that tag in place. It returns false once the toast is gone. On Linux the text shows the percentage; KDE also draws a bar, GNOME none.",
            "window.UpdateNotification(\"demo\", new(0.6, \"Downloading\"));"),
        ["toast-clear"] = new Feature("Clear toasts", "ClearNotifications removes this app’s notifications from the notification centre; RemoveNotification(tag) removes one. Notifications.Unregister, for an uninstaller, also removes the registration the first toast made.",
            "window.ClearNotifications();\nNotifications.Unregister();"),
        ["shell"] = new Feature("Shell", "Open files, folders, links and programs with their default handler, select a file in the file manager, or move it to the trash (the Recycle Bin on Windows).",
            "Shell.Open(\"https://…\");\nShell.MoveToTrash(path);"),
        ["links"] = new Feature("Links", "User-initiated http, https and mailto links open in the default browser. LinkOpening can inspect or cancel each one; this app logs it.",
            "window.LinkOpening += e => Log(e.Uri);  // e.Cancel = true"),
        ["shell-open"] = new Feature("Open a document", "Shell.Open opens a document, URL or folder with its default app, or runs a program. This writes a text file and opens it in your text editor.",
            "Shell.Open(path);"),
        ["trash"] = new Feature("Move to the trash", "Writes a file to the temp folder, then moves it to the trash (the Recycle Bin on Windows) without asking. It throws when the file would be deleted permanently instead, as on Linux for files under /tmp, so the file is written to the app’s data folder there.",
            "Shell.MoveToTrash(path);"),

        // Files & data
        ["drop"] = new Feature("Drop files in", "Any element with on:drop accepts files from the file manager or other apps. e.Files holds their full paths. While something is dragged over it, the element has a data-dragover attribute for styling.",
            "<div on:drop=\"drop\">…</div>\nwindow.On(\"drop\", e => state.Dropped.AddRange(e.Files));"),
        ["file-input"] = new Feature("File input", "A file input’s on:change, or a submitted form’s file fields, give C# the chosen files’ full paths.",
            "<input type=\"file\" multiple on:change=\"filesPicked\" />"),
        ["drag-out"] = new Feature("Drag files out", "draggable=\"true\" with on:dragstart starts a native drag. The handler writes the file and calls StartDragAsync while the button is held; it completes with the effect the target took.",
            "window.On(\"dragOut\", async (e, _) =>\n    await window.StartDragAsync([WriteFile(e[\"id\"])]));"),
        ["clipboard"] = new Feature("Clipboard", "Read and write text, HTML, files (as the file manager copies and pastes them) and PNG images, from any thread. Each Set replaces the clipboard’s contents; Get returns null when that format is missing.",
            "Clipboard.SetText(\"…\");\nClipboard.GetImage();  // PNG bytes or null"),
        ["clipboard-text"] = new Feature("Copy text", "SetText puts Unicode text on the clipboard.",
            "Clipboard.SetText(state.ClipText);"),
        ["clipboard-html"] = new Feature("Copy HTML", "SetHtml puts an HTML fragment for rich editors, such as word processors and mail apps, with plain text for apps that paste only text.",
            "Clipboard.SetHtml(\"<b>Helix</b> showcase\", \"Helix showcase\");"),
        ["clipboard-image"] = new Feature("Copy an image", "SetImage takes PNG bytes and keeps transparency; on Windows it also puts a bitmap for apps that do not read PNG. Paste it into an image editor.",
            "Clipboard.SetImage(png);"),
        ["clipboard-files"] = new Feature("Copy files", "SetFiles copies paths as the file manager’s Copy does. Paste them into a file manager window.",
            "Clipboard.SetFiles(path1, path2);"),
        ["clipboard-paste"] = new Feature("Read the clipboard", "Reads every format. A pasted image is served back to the page with MapResources.",
            "Clipboard.GetText(); Clipboard.GetHtml();\nClipboard.GetFiles(); Clipboard.GetImage();"),
        ["find"] = new Feature("Find in page", "FindAsync highlights the matches, selects the first and returns their number. ShowFindBar = false uses your own search box, as here. FindChanged reports the current match.",
            "await window.FindAsync(text, new FindOptions { ShowFindBar = false });\nwindow.FindChanged += s => state.Find = s;"),
        ["find-step"] = new Feature("Next and previous", "FindNext and FindPrevious wrap around; StopFind removes the highlights.",
            "window.FindNext(); window.FindPrevious(); window.StopFind();"),
        ["find-bar"] = new Feature("Browser find bar", "With ShowFindBar = true (the default) the browser shows its find bar with a counter and buttons, as Ctrl+F does in Edge. Without one, FindAsync still highlights the matches.",
            "new FindOptions { ShowFindBar = true }").Only("Windows. WebKitGTK, the Linux browser engine, has no find bar.", OperatingSystem.IsWindows()),
        ["print"] = new Feature("Printing", "Print preview, the system print dialog, silent printing to any printer, and PDF export. @media print styles the output.",
            "await window.PrintToPdfAsync(path,\n    new PrintOptions { Backgrounds = true });"),
        ["print-preview"] = new Feature("Print preview", "ShowPrintDialogAsync opens the browser’s print preview on Windows, as Ctrl+P does in Edge, and GTK’s print dialog on Linux. It completes once the dialog is open.",
            "await window.ShowPrintDialogAsync();"),
        ["print-system"] = new Feature("System print dialog", "system: true opens the system print dialog instead: on Windows its own, without a preview; on Linux the same GTK dialog.",
            "await window.ShowPrintDialogAsync(system: true);"),
        ["print-pdf"] = new Feature("Save as PDF", "Asks for a file name, writes the page as a PDF with backgrounds, header and footer, then shows it in the file manager.",
            "await window.PrintToPdfAsync(path, new PrintOptions {\n    Backgrounds = true, HeaderAndFooter = true });"),

        // System & tools
        ["power"] = new Feature("Power and session", "PowerChanged reports suspend, resume and AC or battery power; SessionChanged reports lock and unlock; SessionEnding comes before logoff and shutdown.",
            "window.PowerChanged += c => Log(c);\nwindow.SessionChanged += c => Log(c);"),
        ["idle"] = new Feature("Idle time", "Desktop.IdleTime is the time since the last keyboard, mouse or touch input in any app. A background task signals it every 100 ms.",
            "window.Signal(\"idle\", $\"{Desktop.IdleTime.TotalSeconds:0.0} s\");"),
        ["prevent-sleep"] = new Feature("Keep awake", "Desktop.PreventSleep keeps the computer from sleeping while idle until it is disposed. Closing the lid or choosing Sleep still sleeps.",
            "awake = Desktop.PreventSleep(\"Showcase demo\");\nawake.Dispose();"),
        ["startup"] = new Feature("Start at sign-in", "Startup.Enabled starts the executable when the current user signs in: through the Run key on Windows, where it reads false after the user disabled the app in Task Manager, and an autostart .desktop file on Linux.",
            "Startup.Enabled = true;\nStartup.Enable(\"--minimized\");"),
        ["single-instance"] = new Feature("One instance", "SingleInstance.Claim at startup lets only the first copy run. Later launches pass their arguments to its SecondInstance event, after its window is brought forward.",
            "if (!SingleInstance.Claim(args: args)) return;\nwindow.SecondInstance += args => …;"),
        ["protocol"] = new Feature("Custom URL protocol", "RegisterProtocol makes helix-showcase: links from a browser, a mail or Shell.Open start this executable, per user and without administrator rights (a .desktop file on Linux).",
            "Shell.RegisterProtocol(\"helix-showcase\");\nShell.UnregisterProtocol(\"helix-showcase\");"),
        ["protocol-open"] = new Feature("Follow a link", "Opens helix-showcase:hello through the system. Because the app is already running, the link arrives in SecondInstance. Register the protocol first.",
            "Shell.Open(\"helix-showcase:hello\");"),
        ["trace"] = new Feature("Tracing", "Subscribe to Trace to see each action, binding, render and effects application with its timings: handler time, markup time, bytes and the page’s own work. Without a subscriber nothing is measured.",
            "window.Trace += entry => Console.Error.WriteLine(entry);"),
        ["debug"] = new Feature("Debug mode", "WindowOptions.Debug = true or the environment variable HELIX_DEBUG=1 turns on F12 dev tools, page console output, an error overlay and a markup check after every render.",
            "HELIX_DEBUG=1 dotnet run   # PowerShell: $env:HELIX_DEBUG = 1"),
        ["hot-reload"] = new Feature("Hot reload", "dotnet watch applies edits to views, C# and embedded CSS while the app runs. The windows render again and keep their state, typed text and focus.",
            "dotnet watch --project samples/Showcase"),
        ["probe"] = new Feature("helix-probe", "Starts the app with a DevTools port and drives it with real keyboard and mouse input: fill, click, press, wait, screenshot.",
            "helix-probe ./Showcase click \"#nav-files\" screenshot files.png"),
        ["test-session"] = new Feature("Headless tests", "HelixTestSession runs a window’s bindings, handlers, renders, regions and signals without a native window. Invoke and BeginInvoke accept value and isChecked for field events.",
            "var session = HelixTestSession.Start(App.CreateWindow(new()));\nsession.Bind(\"name\", \"Ada\");"),
    };
}
