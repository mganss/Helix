using System.Diagnostics;
using System.Text;
using Helix;

namespace Showcase;

public static partial class App
{
    static readonly string TempFolder = Path.Combine(Path.GetTempPath(), "Helix Showcase");

    static void RegisterWindows(DesktopWindow window, AppState state)
    {
        window.Bind("windowTitle", (string v) =>
        {
            state.WindowTitle = v;
            window.Title = v.Trim().Length == 0 ? "Helix Showcase" : v;
        });
        window.Bind("zoom", (double v) => window.Zoom = state.Zoom = Math.Clamp(v, 0.5, 1.5));
        window.Bind("topmost", (bool v) => window.Topmost = state.Topmost = v);

        window.On("windowOp", async (e, token) =>
        {
            switch (e["op"])
            {
                case "center": window.Center(); break;
                case "size":
                    var bounds = window.Bounds;
                    window.SetBounds(new WindowBounds(bounds.X, bounds.Y, 1280, 820));
                    break;
                case "maximize":
                    if (window.State == WindowState.Maximized) window.Restore(); else window.Maximize();
                    break;
                case "minimize":
                    window.Minimize();
                    await Task.Delay(2000, token);
                    window.Restore();
                    window.Activate();
                    break;
                case "hide":
                    window.Hide();
                    await Task.Delay(2000, token);
                    window.Show();
                    window.Activate();
                    break;
                case "flash":
                    state.Write("window", "Flashing in 3 seconds: switch to another window");
                    await window.RefreshAsync("log");
                    await Task.Delay(3000, token);
                    window.Flash();
                    break;
            }
        });

        window.On("openWindow", async (e, token) =>
        {
            var kind = e["kind"];
            switch (kind)
            {
                case "toplevel":
                case "owned":
                    var other = Child(kind, kind == "owned" ? "Owned window" : "Top-level window", 520, 360);
                    other.On("hello", e =>
                    {
                        state.Write("window", $"Hello from the {(kind == "owned" ? "owned" : "top-level")} window");
                        _ = window.RefreshAsync("log");
                    });
                    if (kind == "owned") other.Open(window); else other.Open();
                    _ = TrackAsync(other);
                    break;
                case "dialog":
                    string? answer = null;
                    var dialog = Child("dialog", "Choose a colour", 440, 300, resizable: false);
                    dialog.On("answer", a =>
                    {
                        answer = a["answer"];
                        _ = dialog.CloseAsync();
                    });
                    await dialog.ShowDialogAsync(window);
                    state.DialogResult = answer ?? "nothing";
                    state.Write("window", $"The dialog returned {state.DialogResult}");
                    break;
                case "menu":
                    var wrap = true;
                    var framed = Child("menu", "Native menu bar", 560, 360, systemFrame: true);
                    IReadOnlyList<MenuItem> Bar() =>
                    [
                        new("file", "&File") { Items = [new("new", "&New") { Shortcut = "ctrl+n" }, new("open", "&Open…") { Shortcut = "ctrl+o" }, MenuItem.Separator, new("close", "&Close") { Shortcut = "ctrl+w" }] },
                        new("view", "&View") { Items = [new("wrap", "&Word wrap") { Checked = wrap }, new("zoom", "&Zoom") { Items = [new("zoom-in", "Zoom &in") { Shortcut = "ctrl+shift+i" }, new("zoom-out", "Zoom &out") { Enabled = false }] }] },
                        new("help", "&Help") { Items = [new("about", "&About Helix") { Shortcut = "F1" }] },
                    ];
                    framed.Menu = Bar();
                    framed.MenuItemClicked += id =>
                    {
                        state.Write("menu", "Menu bar: " + id);
                        if (id == "wrap") { wrap = !wrap; framed.Menu = Bar(); }
                        if (id == "close") _ = framed.CloseAsync();
                        _ = window.RefreshAsync("log");
                    };
                    framed.Open();
                    _ = TrackAsync(framed);
                    break;
                case "mica":
                    var mica = Child("mica", "Mica backdrop", 560, 380, backdrop: WindowBackdrop.Mica);
                    mica.Open();
                    state.Write("window", $"Mica window opened; backdrop in effect: {mica.Backdrop}");
                    _ = TrackAsync(mica);
                    break;
            }
        });

        async Task TrackAsync(DesktopWindow child)
        {
            state.OpenWindows++;
            await window.RefreshAsync();
            await child.Completion;
            state.OpenWindows--;
            await window.RefreshAsync();
        }
    }

    // Other windows share the stylesheet; ChildWindow.cshtml renders each kind.
    static DesktopWindow Child(string kind, string title, int width, int height, bool systemFrame = false, bool resizable = true, WindowBackdrop backdrop = WindowBackdrop.None) =>
        new(new WindowOptions
        {
            Title = title,
            Width = width,
            Height = height,
            MinimumWidth = 360,
            MinimumHeight = 240,
            Resizable = resizable,
            SystemFrame = systemFrame,
            Backdrop = backdrop,
            BackgroundColor = 0xFFF4F6F9,
            DarkBackgroundColor = 0xFF101318,
            EmbeddedAssets = typeof(App).Assembly,
        }, () => new Views.ChildWindow { Kind = kind, Title = title, SystemFrame = systemFrame }.RenderAsync());

    static void RegisterDesktop(DesktopWindow window, AppState state)
    {
        window.On("dialog", async (e, token) =>
        {
            switch (e["kind"])
            {
                case "open":
                    if (await window.OpenFileAsync(new FileDialogOptions { Title = "Open a file", Filters = [new("Text and Markdown", "*.txt;*.md"), new("All files", "*.*")] }) is { } file)
                    {
                        state.LastPath = file;
                        state.Write("dialog", $"Opened {Path.GetFileName(file)} ({new FileInfo(file).Length:N0} bytes)");
                    }
                    else state.Write("dialog", "Open cancelled");
                    break;
                case "openMany":
                    var files = await window.OpenFilesAsync(new FileDialogOptions { Title = "Open files" });
                    if (files.Length > 0) state.LastPath = files[0];
                    state.Write("dialog", files.Length == 0 ? "Open cancelled" : $"Chose {files.Length} file{(files.Length == 1 ? "" : "s")}");
                    break;
                case "save":
                    if (await window.SaveFileAsync(new FileDialogOptions { Title = "Save notes", FileName = "Helix notes.txt", DefaultExtension = "txt", Filters = [new("Text", "*.txt")] }) is { } target)
                    {
                        await File.WriteAllTextAsync(target, $"Written by Helix Showcase at {DateTime.Now:F}.{Environment.NewLine}", token);
                        state.LastPath = target;
                        state.Write("dialog", "Saved " + target);
                    }
                    else state.Write("dialog", "Save cancelled");
                    break;
                case "folder":
                    var folder = await window.PickFolderAsync();
                    if (folder is not null) state.LastPath = folder;
                    state.Write("dialog", folder is null ? "No folder chosen" : "Folder: " + folder);
                    break;
                case "message":
                    var result = await window.ShowMessageAsync("Do you like what you see so far?", "Helix Showcase", MessageButtons.YesNoCancel, MessageIcon.Question);
                    state.Write("dialog", "Message box: " + result);
                    break;
                case "warning":
                    await window.ShowMessageAsync("Nothing is wrong. This is what a warning looks like.", "Helix Showcase", MessageButtons.Ok, MessageIcon.Warning);
                    state.Write("dialog", "Warning acknowledged");
                    break;
            }
        });
        window.On("showInFolder", _ => { if (state.LastPath is { } path) Shell.ShowInFolder(path); });

        window.On("contextMenu", async (e, token) =>
        {
            var choice = await window.ShowMenuAsync(
            [
                new MenuItem("open", "&Open") { Shortcut = "ctrl+o" },
                new MenuItem("pin", "&Pinned") { Checked = state.Pinned },
                new MenuItem("share", "&Share") { Items = [new("copy-path", "Copy &path"), new("copy-name", "Copy &name")] },
                MenuItem.Separator,
                new MenuItem("rename", "&Rename") { Shortcut = "F2" },
                new MenuItem("delete", "&Delete") { Shortcut = "Delete", Enabled = false },
            ]);
            switch (choice)
            {
                case "pin": state.Pinned = !state.Pinned; break;
                case "copy-path": Clipboard.SetText(@"C:\Reports\Quarterly report.md"); break;
                case "copy-name": Clipboard.SetText("Quarterly report.md"); break;
            }
            state.Write("menu", choice is null ? "Context menu dismissed" : "Context menu: " + choice);
        });

        TrayIcon? tray = null;
        window.On("tray", e =>
        {
            switch (e["op"])
            {
                case "add" when tray is null:
                    tray = window.AddTrayIcon("Helix Showcase");
                    tray.Menu = [new("show", "&Show Helix Showcase"), new("balloon", "Show a &balloon"), MenuItem.Separator, new("remove", "&Remove this icon")];
                    tray.Click += () =>
                    {
                        if (window.State == WindowState.Minimized) window.Restore();
                        window.Show();
                        window.Activate();
                        state.Write("tray", "Tray icon clicked");
                    };
                    tray.MenuItemClicked += id =>
                    {
                        state.Write("tray", "Tray menu: " + id);
                        if (id == "show") { window.Show(); window.Activate(); }
                        if (id == "balloon") tray.ShowNotification("Helix Showcase", "Hello from the tray icon.");
                        if (id == "remove") { tray.Dispose(); tray = null; state.HasTray = false; }
                    };
                    tray.NotificationClicked += () => state.Write("tray", "Balloon clicked");
                    state.HasTray = true;
                    state.Write("tray", "Tray icon added");
                    break;
                case "balloon":
                    tray?.ShowNotification("Helix Showcase", "Hello from the tray icon. Click me.");
                    break;
                case "remove":
                    tray?.Dispose();
                    tray = null;
                    state.HasTray = false;
                    state.Write("tray", "Tray icon removed");
                    break;
            }
        });

        HotKey? hotKey = null;
        window.On("hotkey", _ =>
        {
            if (hotKey is not null)
            {
                hotKey.Dispose();
                hotKey = null;
                state.Write("hotkey", Desktop.KeyLabel("ctrl+alt+h") + " unregistered");
            }
            else
            {
                try
                {
                    hotKey = window.AddHotKey("ctrl+alt+h", () =>
                    {
                        if (window.State == WindowState.Minimized) window.Restore();
                        window.Show();
                        window.Activate();
                        state.Write("hotkey", Desktop.KeyLabel("ctrl+alt+h") + " pressed");
                    });
                    state.Write("hotkey", Desktop.KeyLabel("ctrl+alt+h") + " registered");
                }
                catch (InvalidOperationException ex) { state.Write("hotkey", ex.Message); }
            }
            state.HasHotKey = hotKey is not null;
        });

        window.On("progress", e =>
        {
            switch (e["state"])
            {
                case "normal": window.SetProgress(0.4); break;
                case "paused": window.SetProgress(0.6, ProgressState.Paused); break;
                case "error": window.SetProgress(0.8, ProgressState.Error); break;
                case "busy": window.SetProgress(0, ProgressState.Indeterminate); break;
                default: window.SetProgress(null); break;
            }
            state.Write("taskbar", "Taskbar progress: " + e["state"]);
        });
        window.On("badge", e =>
        {
            var delta = int.Parse(e["delta"], System.Globalization.CultureInfo.InvariantCulture);
            state.Badge = delta == 0 ? 0 : state.Badge + delta;
            window.SetBadge(state.Badge);
        });

        var toastProgress = 0.0;
        window.On("toast", e =>
        {
            switch (e["op"])
            {
                case "show":
                    toastProgress = 0.2;
                    window.ShowNotification(new Notification("Exporting your report", "Pick a button, type a reply, or click the toast.")
                    {
                        Tag = "export",
                        Arguments = "export",
                        Buttons = [new("open", "Open"), new("later", "Later")],
                        Input = new("reply", "Type a reply"),
                        Progress = new(toastProgress, "Exporting") { Title = "Quarterly report.pdf", ValueText = "1 of 5 pages" },
                    });
                    state.Write("toast", "Toast shown");
                    break;
                case "progress":
                    toastProgress = Math.Min(1, toastProgress + 0.2);
                    var pages = (int)Math.Round(toastProgress * 5);
                    var shown = window.UpdateNotification("export", new(toastProgress, toastProgress >= 1 ? "Done" : "Exporting") { Title = "Quarterly report.pdf", ValueText = $"{pages} of 5 pages" });
                    state.Write("toast", shown ? $"Toast progress {toastProgress * 100:0}%" : "The toast is gone: show it again");
                    break;
                case "clear":
                    window.ClearNotifications();
                    Notifications.Unregister();   // removes the registration the first toast made; the next toast makes it again
                    state.Write("toast", "Toasts cleared and the app unregistered");
                    break;
            }
        });

        window.On("shell", e =>
        {
            switch (e["op"])
            {
                case "document":
                    Directory.CreateDirectory(TempFolder);
                    var note = Path.Combine(TempFolder, "Helix note.txt");
                    File.WriteAllText(note, "Opened with the default text editor by Helix Showcase.");
                    Shell.Open(note);
                    state.Write("shell", "Opened " + Path.GetFileName(note));
                    break;
                case "trash":
                    // GIO cannot trash files on system mounts such as /tmp, so on Linux the file goes to the app's data folder.
                    var folder = OperatingSystem.IsWindows() ? TempFolder : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Helix Showcase");
                    Directory.CreateDirectory(folder);
                    var file = Path.Combine(folder, $"Trash me {DateTime.Now:HHmmss}.txt");
                    File.WriteAllText(file, "Moved to the trash by Helix Showcase.");
                    try
                    {
                        Shell.MoveToTrash(file);
                        state.Write("shell", $"Moved {Path.GetFileName(file)} to the {(OperatingSystem.IsWindows() ? "Recycle Bin" : "trash")}");
                    }
                    catch (IOException ex) { state.Write("shell", ex.Message); }
                    break;
            }
        });
    }

    static void RegisterFiles(DesktopWindow window, AppState state)
    {
        void Add(IReadOnlyList<string> paths, string how)
        {
            foreach (var path in paths)
            {
                state.Dropped.Remove(path);
                state.Dropped.Insert(0, path);
            }
            if (state.Dropped.Count > 5) state.Dropped.RemoveRange(5, state.Dropped.Count - 5);
            if (paths.Count > 0) state.LastPath = paths[0];
            state.Write("files", $"{how} {paths.Count} item{(paths.Count == 1 ? "" : "s")}");
        }
        window.On("drop", e => Add(e.Files, "Dropped"));
        window.On("filesPicked", e => Add(e.Files, "Picked"));

        window.On("dragOut", async (e, token) =>
        {
            Directory.CreateDirectory(TempFolder);
            string path;
            if (e["id"] == "report")
            {
                path = Path.Combine(TempFolder, "Helix report.csv");
                var csv = new StringBuilder("Id,Name,Kind,Size,Modified\r\n");
                foreach (var row in state.Rows.Take(1000))
                    csv.Append($"{row.Id},{row.Name},{row.Kind},{row.Size},{row.Modified:s}\r\n");
                await File.WriteAllTextAsync(path, csv.ToString(), token);
            }
            else
            {
                path = Path.Combine(TempFolder, "Helix note.txt");
                await File.WriteAllTextAsync(path, $"Dragged out of Helix Showcase at {DateTime.Now:T}.\r\n", token);
            }
            var effect = await window.StartDragAsync([path]);
            state.Write("files", effect == DragEffect.None ? "Drag cancelled" : $"{Path.GetFileName(path)} dropped: {effect}");
        });

        window.Bind("clipText", (string v) => state.ClipText = v);
        window.On("copy", e =>
        {
            switch (e["kind"])
            {
                case "text":
                    Clipboard.SetText(state.ClipText);
                    break;
                case "html":
                    Clipboard.SetHtml("<p><b>Helix</b> <i>Showcase</i>: <span style=\"color:#2f7cf6\">rich text</span> from C#.</p>", "Helix Showcase: rich text from C#.");
                    break;
                case "image":
                    Clipboard.SetImage(Png.Rings(160));
                    break;
                case "files":
                    Directory.CreateDirectory(TempFolder);
                    var first = Path.Combine(TempFolder, "First copy.txt");
                    var second = Path.Combine(TempFolder, "Second copy.txt");
                    File.WriteAllText(first, "One");
                    File.WriteAllText(second, "Two");
                    Clipboard.SetFiles(first, second);
                    break;
            }
            state.Write("clipboard", "Copied " + e["kind"]);
        });
        window.On("paste", _ =>
        {
            var text = Clipboard.GetText();
            state.PastedText = text is { Length: > 160 } ? text[..160] + "…" : text;
            state.PastedHtml = Clipboard.GetHtml();
            state.PastedFiles = Clipboard.GetFiles();
            state.PastedImage = Clipboard.GetImage();
            state.PasteCount++;
            state.Write("clipboard", "Read the clipboard");
        });
        window.MapResources("clipboard/", _ => state.PastedImage is { } png ? ResourceResponse.Bytes(png, "image/png") : null);

        window.Bind("findBar", (bool v) => state.FindBar = v);
        window.On("find", async (e, token) =>
        {
            state.FindText = e["findText"];
            if (state.FindText.Trim().Length == 0) { window.StopFind(); state.Find = null; return; }
            try
            {
                var count = await window.FindAsync(state.FindText, new FindOptions { ShowFindBar = state.FindBar });
                state.Find = new FindStatus(count > 0 ? 1 : 0, count);
            }
            catch (NotSupportedException ex) { state.Write("files", ex.Message); }
        });
        window.On("findStep", e =>
        {
            switch (e["step"])
            {
                case "next": window.FindNext(); break;
                case "previous": window.FindPrevious(); break;
                default: window.StopFind(); state.Find = null; break;
            }
        });

        window.On("print", async (e, token) =>
        {
            switch (e["kind"])
            {
                case "preview": await window.ShowPrintDialogAsync(); break;
                case "system": await window.ShowPrintDialogAsync(system: true); break;
                case "pdf":
                    if (await window.SaveFileAsync(new FileDialogOptions { FileName = "Helix Showcase.pdf", DefaultExtension = "pdf", Filters = [new("PDF", "*.pdf")] }) is { } path)
                    {
                        await window.PrintToPdfAsync(path, new PrintOptions { Backgrounds = true, HeaderAndFooter = true });
                        state.LastPath = path;
                        state.Write("print", "Saved " + Path.GetFileName(path));
                        Shell.ShowInFolder(path);
                    }
                    break;
            }
        });
    }

    static void RegisterSystem(DesktopWindow window, AppState state)
    {
        IDisposable? awake = null;
        window.Bind("keepAwake", (bool v) =>
        {
            awake?.Dispose();
            awake = v ? Desktop.PreventSleep("Helix Showcase demo") : null;
            state.KeepAwake = v;
            state.Write("power", v ? "Keeping the computer awake" : "Sleep allowed again");
        });
        window.Bind("startup", (bool v) =>
        {
            Startup.Enabled = v;
            state.Write("system", "Start at sign-in: " + (Startup.Enabled ? "on" : "off"));
        });

        window.On("instance", e =>
        {
            switch (e["op"])
            {
                case "second":
                    Process.Start(Environment.ProcessPath!, "--hello-from-a-second-copy")?.Dispose();
                    break;
                case "register":
                    Shell.RegisterProtocol(Protocol);
                    state.Write("system", $"Registered {Protocol}: links");
                    break;
                case "link":
                    Shell.Open(Protocol + ":hello");
                    break;
                case "unregister":
                    Shell.UnregisterProtocol(Protocol);
                    state.Write("system", $"Unregistered {Protocol}: links");
                    break;
            }
        });

        // No refresh from Trace itself: renders are traced too, so that would never stop.
        void Record(HelixTraceEntry entry)
        {
            state.Traces.Add(entry);
            if (state.Traces.Count > 40) state.Traces.RemoveAt(0);
        }
        window.Bind("tracing", (bool v) =>
        {
            if (v == state.Tracing) return;
            if (v) window.Trace += Record; else window.Trace -= Record;
            state.Tracing = v;
        });
        window.On("clearTraces", _ => state.Traces.Clear());
    }
}
