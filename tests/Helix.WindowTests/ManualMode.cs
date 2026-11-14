namespace Helix.WindowTests;

// `dotnet run --project tests/Helix.WindowTests -c Release -- --manual` opens the probe page without running the automated
// checks, with buttons for the features that need a person to look at. Results appear in the log.
internal static class ManualMode
{
    internal static void Register(DesktopWindow window, ProbeState state)
    {
        state.Manual = true;
        Console.WriteLine("Helix manual test: close the window or press Ctrl+C."); // Also what the Ctrl+C test looks for.
        void Note(string text) { state.ManualLog.Insert(0, $"{DateTime.Now:HH:mm:ss} {text}"); }
        TrayIcon? tray = null;
        window.On("manual-tray", e =>
        {
            if (tray is not null) return;
            tray = window.AddTrayIcon("Helix manual test");
            tray.Menu = [new MenuItem("show", "&Show window"), MenuItem.Separator, new MenuItem("note", "Write to &log")];
            tray.Click += () => { window.Activate(); Note("tray icon clicked"); _ = window.RefreshAsync(); };
            tray.MenuItemClicked += id => { Note("tray menu: " + id); if (id == "show") window.Activate(); _ = window.RefreshAsync(); };
            tray.NotificationClicked += () => { Note("notification clicked"); _ = window.RefreshAsync(); };
            Note("tray icon added");
        });
        window.On("manual-notify", e =>
        {
            if (tray is null) { Note("add the tray icon first"); return; }
            // Variants for diagnosing a missing toast; "helix" is what ShowNotification sends.
            var variant = e["variant"];
            try
            {
                switch (variant)
                {
                    case "info": tray.ShowNotification("Helix (info icon)", "Variant: NIIF_INFO, version 4.", 0x1, legacy: false); break;
                    case "legacy": tray.ShowNotification("Helix (as Windows Forms)", "Variant: NIIF_INFO, version 0.", 0x1, legacy: true); break;
                    case "plain": tray.ShowNotification("Helix (no icon)", "Variant: NIIF_NONE, version 4.", 0x0, legacy: false); break;
                    default: tray.ShowNotification("Helix", "A notification from the manual test. Click it."); variant = "helix"; break;
                }
                Note("notification sent: " + variant);
            }
            catch (InvalidOperationException ex) { Note("notification refused (" + variant + "): " + ex.Message); }
        });
        // Toasts: buttons, a reply box and progress; a click is logged, also one that started the app after it exited.
        window.NotificationActivated += e =>
        {
            Note($"notification activated: arguments '{e.Arguments}', button '{e.ButtonId}', reply '{e.Input.GetValueOrDefault("reply")}'");
            window.Activate();
        };
        window.On("manual-toast", _ =>
        {
            window.ShowNotification(new Notification("Helix manual test", "Click a button, type a reply, or click the toast.")
            {
                Tag = "manual", Arguments = "manual toast",
                Buttons = [new("yes", "Yes"), new("no", "No")], Input = new("reply", "Type a reply"),
                Progress = new(0.3, "Working") { Title = "Progress", ValueText = "3 of 10" },
            });
            Note("toast shown");
        });
        window.On("manual-toast-progress", _ =>
            Note("toast progress updated: " + window.UpdateNotification("manual", new(0.8, "Almost done") { Title = "Progress", ValueText = "8 of 10" })));
        window.On("manual-toast-clear", _ =>
        {
            window.ClearNotifications();
            Notifications.Unregister(DesktopChecks.AppId);
            Note("toasts cleared and the app unregistered");
        });
        window.On("manual-print", async (e, _) =>
        {
            await window.ShowPrintDialogAsync(system: e["system"] == "true");
            Note(e["system"] == "true" ? "system print dialog opened" : "print dialog opened");
        });
        window.FindChanged += status => Note($"find: match {status.Match} of {status.Count}");
        window.On("manual-find", async (e, _) =>
        {
            switch (e["kind"])
            {
                case "next": window.FindNext(); break;
                case "previous": window.FindPrevious(); break;
                case "stop": window.StopFind(); break;
                default: Note($"find returned {await window.FindAsync("toast", new() { ShowFindBar = e["kind"] != "quiet" })}"); break;
            }
        });
        window.On("manual-copy", e =>
        {
            switch (e["kind"])
            {
                case "image":
                    // A 96-pixel gradient whose right half fades out, to show whether a paste keeps transparency.
                    var pixels = new uint[96 * 96];
                    for (var y = 0; y < 96; y++)
                        for (var x = 0; x < 96; x++)
                            pixels[y * 96 + x] = (uint)(x < 48 ? 255 : 255 - (x - 48) * 5) << 24 | (uint)(x * 255 / 95) << 16 | (uint)(y * 255 / 95) << 8 | 0x80;
                    Clipboard.SetImage(Helix.Interop.ToastNative.Png(96, 96, pixels));
                    Note("copied a 96 x 96 image");
                    break;
                case "html":
                    Clipboard.SetHtml("<p><b>Bold</b>, <i>italic</i> and <a href=\"https://example.com\">a link</a>: Größe ✓</p>", "Bold, italic and a link: Größe ✓");
                    Note("copied HTML");
                    break;
                case "files":
                    var folder = Path.Combine(Path.GetTempPath(), "helix-clipboard");
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, "first.txt"), "first");
                    File.WriteAllText(Path.Combine(folder, "second ✓.txt"), "second");
                    Clipboard.SetFiles(Path.Combine(folder, "first.txt"), Path.Combine(folder, "second ✓.txt"));
                    Note("copied 2 files from " + folder);
                    break;
                default:
                    var image = Clipboard.GetImage();
                    var html = Clipboard.GetHtml();
                    Note($"clipboard: files [{string.Join(", ", Clipboard.GetFiles() ?? [])}], image {(image is null ? "none" : image.Length + " PNG bytes")}, " +
                        $"html {(html is null ? "none" : html.Length + " chars")}, text {Clipboard.GetText()?.Length.ToString() ?? "none"}");
                    break;
            }
        });
        window.On("manual-progress", e =>
        {
            var value = e["value"];
            window.SetProgress(value == "none" ? null : double.Parse(value, System.Globalization.CultureInfo.InvariantCulture),
                e["state"] switch { "paused" => ProgressState.Paused, "error" => ProgressState.Error, "busy" => ProgressState.Indeterminate, _ => ProgressState.Normal });
            Note($"taskbar progress {value} {e["state"]}");
        });
        window.On("manual-badge", e =>
        {
            window.SetBadge(int.Parse(e["count"], System.Globalization.CultureInfo.InvariantCulture));
            Note("taskbar badge " + e["count"]);
        });
        window.On("manual-backdrop", e =>
        {
            var kind = e["kind"] == "acrylic" ? WindowBackdrop.Acrylic : WindowBackdrop.Mica;
            var framed = e["frame"] == "system";
            var titleBar = framed ? "" : "<header style=\"height:36px;display:flex;align-items:center;padding-left:12px;app-region:drag;-webkit-app-region:drag\">" +
                $"{kind} backdrop<form action=\"window/close\" style=\"margin-left:auto;app-region:no-drag;-webkit-app-region:no-drag\"><button>Close</button></form></header>";
            var page = "<!doctype html><html style=\"background:transparent;color-scheme:light dark\"><body style=\"margin:0;background:transparent;font:14px 'Segoe UI'\">" + titleBar +
                "<main style=\"padding:16px\"><p>The page's background is transparent here.</p>" +
                "<div style=\"padding:16px;border-radius:8px;background:color-mix(in srgb, Canvas 60%, transparent)\">A card at 60% opacity.</div></main></body></html>";
            var backdrop = new DesktopWindow(new WindowOptions { Title = $"{kind} backdrop", AppId = DesktopChecks.AppId, Width = 520, Height = 360, SystemFrame = framed,
                Backdrop = kind, BackgroundColor = 0xFFF3F3F3, DarkBackgroundColor = 0xFF202020 }, () => Task.FromResult(page));
            backdrop.Open();
            Note($"{kind} window opened ({(framed ? "system frame" : "custom frame")}): backdrop in effect {backdrop.Backdrop}");
        });
        window.On("manual-menu-bar", e =>
        {
            var wrap = true;
            DesktopWindow? menuWindow = null;
            IReadOnlyList<MenuItem> Bar() =>
            [
                new MenuItem("file", "&File") { Items = [new("open", "&Open…") { Shortcut = "ctrl+o" }, new("save", "&Save") { Shortcut = "ctrl+s" }, MenuItem.Separator, new("exit", "E&xit")] },
                new MenuItem("edit", "&Edit") { Items = [new("undo", "&Undo") { Shortcut = "ctrl+z", Enabled = false }, new("find", "&Find…") { Shortcut = "ctrl+f" }] },
                new MenuItem("view", "&View") { Items = [new("wrap", "&Word wrap") { Checked = wrap }, new("more", "&More") { Items = [new("deep", "&Nested entry") { Shortcut = "ctrl+shift+n" }] }] },
                new MenuItem("help", "&Help") { Items = [new("about", "&About") { Shortcut = "F1" }] },
            ];
            menuWindow = new DesktopWindow(new WindowOptions { Title = "Menu bar", AppId = DesktopChecks.AppId, Width = 520, Height = 300, SystemFrame = true,
                BackgroundColor = 0xFFFFFFFF, DarkBackgroundColor = 0xFF202020 },
                () => Task.FromResult("<!doctype html><html style=\"color-scheme:light dark\"><body style=\"font:14px 'Segoe UI'\"><p>Type here; Ctrl+O, Ctrl+S, Ctrl+F, F1 and Ctrl+Shift+N choose menu entries.</p>" +
                    "<textarea style=\"width:90%;height:100px\"></textarea><p><button on:click=\"popup\">Popup menu</button></p></body></html>"))
            { Menu = Bar() };
            menuWindow.MenuItemClicked += id =>
            {
                Note("menu bar: " + id);
                if (id == "wrap") { wrap = !wrap; menuWindow.Menu = Bar(); }
                if (id == "exit") _ = menuWindow.CloseAsync();
                _ = window.RefreshAsync();
            };
            menuWindow.On("popup", async (_, _) =>
            {
                Note("popup menu: " + (await menuWindow.ShowMenuAsync([new MenuItem("cut", "Cu&t") { Shortcut = "ctrl+x" }, new MenuItem("copy", "&Copy") { Shortcut = "ctrl+c" },
                    MenuItem.Separator, new MenuItem("checked", "C&hecked") { Checked = true }, new MenuItem("off", "&Disabled") { Enabled = false }]) ?? "none"));
                _ = window.RefreshAsync();
            });
            menuWindow.Open();
            Note("menu bar window opened");
        });
        IDisposable? awake = null;
        window.SecondInstance +=args => Note("second instance: " + string.Join(" | ", args));
        window.On("manual-shell", async (e, token) =>
        {
            switch (e["kind"])
            {
                case "flash":
                    Note("flashing in 3 seconds: switch to another window");
                    await Task.Delay(3000, token);
                    window.Flash();
                    break;
                case "awake":
                    if (awake is null) { awake = Desktop.PreventSleep("Helix manual test", keepDisplayOn: true); Note("preventing sleep and keeping the display on"); }
                    else { awake.Dispose(); awake = null; Note("sleep allowed again"); }
                    break;
                case "startup":
                    if (Startup.Enabled) Startup.Enabled = false; else Startup.Enable("--manual");
                    Note("start at sign-in: " + Startup.Enabled);
                    break;
                case "protocol":
                    Shell.RegisterProtocol(DesktopChecks.Scheme);
                    Note($"registered {DesktopChecks.Scheme}: links");
                    break;
                case "unprotocol":
                    Shell.UnregisterProtocol(DesktopChecks.Scheme);
                    Note($"unregistered {DesktopChecks.Scheme}: links");
                    break;
                case "trash":
                    var file = Path.Combine(Path.GetTempPath(), $"Helix trash test {DateTime.Now:HHmmss}.txt");
                    File.WriteAllText(file, "Moved to the Recycle Bin by the Helix manual test.");
                    Shell.MoveToTrash(file);
                    Note("moved to the Recycle Bin: " + file + (File.Exists(file) ? " (still there!)" : ""));
                    break;
            }
        });
        window.On("manual-open",async (e, token) => Note("open: " + (await window.OpenFileAsync(new FileDialogOptions { Title = "Pick any file", Filters = [new("Text", "*.txt"), new("All files", "*.*")] }) ?? "cancelled")));
        window.On("manual-save", async (e, token) => Note("save: " + (await window.SaveFileAsync(new FileDialogOptions { Title = "Choose where to save", FileName = "notes.txt", DefaultExtension = "txt" }) ?? "cancelled")));
        window.On("manual-folder", async (e, token) => Note("folder: " + (await window.PickFolderAsync(new FileDialogOptions { Title = "Pick a folder" }) ?? "cancelled")));
        window.On("manual-menu", async (e, token) => Note("menu: " + (await window.ShowMenuAsync([new MenuItem("a", "&First"), new MenuItem("b", "&Second") { Checked = true },
            new MenuItem("sub", "&More") { Items = [new MenuItem("c", "&Third"), new MenuItem("d", "&Disabled") { Enabled = false }] }]) ?? "cancelled")));
        window.On("dropped", e => Note("dropped: " + string.Join(" | ", e.Files)));
        // Two files to drag out, to Explorer, the desktop, an editor, or back onto the drop zone above.
        window.On("drag-out", async (e, token) =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "drag-out")).FullName;
            string[] files = [Path.Combine(folder, "helix dragged.txt"), Path.Combine(folder, "helix dragged two.txt")];
            foreach (var file in files) File.WriteAllText(file, "Dragged out of the Helix manual test at " + DateTime.Now);
            Note("dragged out: " + await window.StartDragAsync(files));
        });
        // Drag diagnostics from the host side: each OLE call, with repeated DragOver answers collapsed.
        var lastDrag = "";
        Helix.Interop.DropTarget.Diagnostic = line =>
        {
            if (line == lastDrag) return;
            lastDrag = line;
            Note("drag " + line);
            // Not during the drag: a render then could move what is under the cursor.
            if (line.StartsWith("leave") || line.StartsWith("drop")) _ = window.RefreshAsync();
        };
        window.On("multi", e => Note("submitted tags " + string.Join(",", e.GetAll("tags")) + " files " + string.Join(" | ", e.Files)));
        window.LinkOpening += args => Note("link opening (allowed): " + args.Uri);
        window.ThemeChanged += theme => Note($"theme changed: {theme.Name}, accent {theme.AccentColor}, high contrast {theme.HighContrast}");
        window.PowerChanged += change => Note($"power: {change} (on battery: {Desktop.OnBattery}, idle {Desktop.IdleTime.TotalSeconds:0} s)");
        window.SessionChanged += change => Note($"session: {change} (idle {Desktop.IdleTime.TotalSeconds:0} s)");
        // The page is gone after logoff, so this goes to a file.
        window.SessionEnding += reason => File.AppendAllText(Path.Combine(Path.GetTempPath(), "helix-manual-session.log"), $"{DateTime.Now:u} session ending: {reason}{Environment.NewLine}");
        window.Closing += _ => File.AppendAllText(Path.Combine(Path.GetTempPath(), "helix-manual-session.log"), $"{DateTime.Now:u} closing{Environment.NewLine}");
        window.Bind("notes", (string v) => state.Notes = v);
        window.Bind("choice", (string v) => state.Choice = v);
    }
}
