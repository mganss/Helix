using System.Runtime.InteropServices;
using static Helix.Interop.Mac.ObjC;

namespace Helix.Interop.Mac;

// Window control, dialogs, menus, find, printing, drag and drop, and desktop events. All members run on the main thread.
internal sealed unsafe partial class CocoaHost
{
    private nint lastMouseDown, blocker;
    private bool primaryDown, enabled = true;
    private WindowBounds bounds;

    private void Changed()
    {
        if (closed) return;
        bounds = ReadBounds();
        PlaceButtons(); WindowState(); ClientSize();
    }
    // The key window's menu bar is the application's; a disabled owner hands the keyboard to its modal window. The window last
    // brought to the front holds the menu bar too, as AppKit makes no window key while the application is not active.
    private static CocoaHost? menuOwner;
    private void BecameKey()
    {
        if (!enabled && owned.Find(static child => child.modalOwner is not null && !child.closed) is { } modal) { Send(modal.window, "makeKeyAndOrderFront:", 0); return; }
        TakeMenuBar();
        Changed();
    }
    private void TakeMenuBar()
    {
        menuOwner = this;
        Send(app, "setMainMenu:", menuBar != 0 ? menuBar : StandardMenu(null));
    }
    private void AttachDesktop()
    {
        if (events is null) return;
        MacDesktop.Subscribe();
    }
    private void DetachDesktop()
    {
        instance?.Dispose(); instance = null;
        TrayRemove();
        foreach (var id in hotKeys.ToArray()) UnregisterHotKey(id);
        if (menuOwner == this)
        {
            menuOwner = null;
            var pool = objc_autoreleasePoolPush();
            Send(app, "setMainMenu:", StandardMenu(null)); // Its commands would reach a closed window.
            objc_autoreleasePoolPop(pool);
        }
        if (menuBar != 0) { Release(menuBar); menuBar = 0; }
    }
    internal override (bool Suspend, bool Session) PowerRegistrations => (MacDesktop.Subscribed, MacDesktop.Subscribed);
    /// <summary>A desktop event for every window with events.</summary>
    internal static void RaiseAll(Action<IWindowEvents> raise)
    {
        foreach (var host in All())
            if (host is { closed: false, events: { } events })
                try { raise(events); } catch (Exception exception) { host.OnError(exception); }
    }
    /// <summary>The session is ending: the window closes after the event, as Windows closes it after WM_ENDSESSION.</summary>
    internal void EndSession(SessionEndReason reason)
    {
        if (closed) return;
        try { events?.SessionEnding(reason); } catch (Exception exception) { OnError(exception); }
        Send(window, "close");
    }

    private MacShell.InstanceListener? instance;
    internal override void MarkInstance(string id) => instance ??= MacShell.Listen(id);
    /// <summary>A later launch reached this process: the oldest open top-level window comes forward and gets its arguments.</summary>
    internal static void Forwarded(string[] args)
    {
        if (FirstTopLevel() is not { } host) return;
        host.Activate();
        try { host.events?.SecondInstance(args); } catch (Exception exception) { host.OnError(exception); }
    }

    internal override void SetTitle(string title)
    {
        var pool = objc_autoreleasePoolPush();
        Send(window, "setTitle:", Str(title));
        objc_autoreleasePoolPop(pool);
    }
    internal override void SetTopmost(bool topmost) => Send(window, "setLevel:", topmost ? 3 : 0); // NSFloatingWindowLevel, NSNormalWindowLevel
    private static bool activated;
    internal override void Show(int command)
    {
        switch (command)
        {
            case ShowHide: Send(window, "orderOut:", 0); return;
            case ShowMinimized: Front(); Send(window, "miniaturize:", 0); break;
            case ShowMaximized: Front(); if (!Bool(window, "isZoomed") && Resizable) Send(window, "zoom:", 0); break;
            case ShowRestore:
                if (Bool(window, "isMiniaturized")) Send(window, "deminiaturize:", 0);
                if (Bool(window, "isZoomed")) Send(window, "zoom:", 0);
                Front();
                break;
            default: Front(); break;
        }
        shown = true;
        Changed();
    }
    private void Front()
    {
        // A process started from a terminal is not active until it asks; the first window brings it forward.
        if (!activated) { activated = true; Send(app, "activateIgnoringOtherApps:", 1); }
        Send(window, "makeKeyAndOrderFront:", 0);
        if (menuOwner != this && enabled) { var pool = objc_autoreleasePoolPush(); TakeMenuBar(); objc_autoreleasePoolPop(pool); }
    }
    internal override void Activate()
    {
        if (Bool(window, "isMiniaturized")) Send(window, "deminiaturize:", 0);
        Send(app, "activateIgnoringOtherApps:", 1);
        Send(window, "makeKeyAndOrderFront:", 0);
        if (menuOwner != this && enabled) { var pool = objc_autoreleasePoolPush(); TakeMenuBar(); objc_autoreleasePoolPop(pool); }
    }
    // A disabled window keeps its look but takes no input: a view over the page swallows presses, and the keyboard goes to
    // its modal window.
    internal override void Enable(bool enabled)
    {
        this.enabled = enabled;
        if (enabled) { if (blocker != 0) { Send(blocker, "removeFromSuperview"); Release(blocker); blocker = 0; } return; }
        if (blocker != 0) return;
        var cls = DefineClass("HelixBlocker", "NSView", [],
            [
                ("mouseDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Swallow, "v@:@"),
                ("rightMouseDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Swallow, "v@:@"),
                ("scrollWheel:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Swallow, "v@:@"),
                ("acceptsFirstMouse:", (nint)(delegate* unmanaged<nint, nint, nint, byte>)&AcceptFirstMouse, BoolType + "@:@"),
            ]);
        blocker = Send(Send(cls, "alloc"), "initWithFrame:", Rect(view, "bounds"));
        Send(blocker, "setAutoresizingMask:", 2 | 16);
        Send(view, "addSubview:", blocker);
    }
    [UnmanagedCallersOnly] private static void Swallow(nint self, nint cmd, nint e) { }
    [UnmanagedCallersOnly] private static byte AcceptFirstMouse(nint self, nint cmd, nint e) => 1;
    internal override void BeginModal(WindowHost owner)
    {
        modalOwner = (CocoaHost)owner;
        modalOwner.Enable(false);
        Send(window, "setLevel:", Send(modalOwner.window, "level"));
    }
    internal override WindowState State => window == 0 ? Helix.WindowState.Normal
        : Bool(window, "isMiniaturized") ? Helix.WindowState.Minimized
        : Bool(window, "isZoomed") || (Send(window, "styleMask") & (1 << 14)) != 0 ? Helix.WindowState.Maximized // or full screen
        : Helix.WindowState.Normal;
    internal override bool IsVisible => window != 0 && Bool(window, "isVisible");
    internal override void Flash() => Send(app, "requestUserAttention:", 10); // NSInformationalRequest: the Dock icon bounces once

    // What the window tests read back from AppKit: the window's title and level, the Dock tile's badge, the status item, the
    // menu bar's titles and the main screen's visible frame in top-left coordinates.
    internal (string Title, long Level, string Badge, bool StatusItem, string[] MenuBar, WindowBounds WorkArea) MacReport()
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var menu = Send(app, "mainMenu");
            var titles = new string[menu == 0 ? 0 : (int)Send(menu, "numberOfItems")];
            for (var i = 0; i < titles.Length; i++) titles[i] = String(Send(Send(menu, "itemAtIndex:", (nint)i), "title")) ?? "";
            var screen = Send(Class("NSScreen"), "mainScreen");
            var visible = screen == 0 ? default : Rect(screen, "visibleFrame");
            var area = new WindowBounds((int)visible.X, (int)(MainScreenHeight() - visible.Y - visible.Height), (int)visible.Width, (int)visible.Height);
            return (String(Send(window, "title")) ?? "", (long)Send(window, "level"), String(Send(Send(app, "dockTile"), "badgeLabel")) ?? "", statusItem != 0, titles, area);
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    // Bounds are AppKit's frame, whose origin is the bottom left of the main screen, turned into top-left coordinates.
    private static double MainScreenHeight()
    {
        var screens = Send(Class("NSScreen"), "screens");
        return Count(screens) == 0 ? 0 : Rect(Item(screens, 0), "frame").Height;
    }
    private WindowBounds ReadBounds()
    {
        if (window == 0) return default;
        var frame = Rect(window, "frame");
        return new((int)Math.Round(frame.X), (int)Math.Round(MainScreenHeight() - frame.Y - frame.Height), (int)Math.Round(frame.Width), (int)Math.Round(frame.Height));
    }
    // DesktopWindow.Bounds reads it from any thread; AppKit's windows belong to the main thread, which keeps a copy current.
    internal override WindowBounds GetBounds() => closed ? default : pthread_main_np() != 0 ? ReadBounds() : bounds;
    internal override void SetBounds(WindowBounds bounds)
    {
        if (Bool(window, "isZoomed")) Send(window, "zoom:", 0);
        Send(window, "setFrame:display:", new CGRect(bounds.X, MainScreenHeight() - bounds.Y - bounds.Height, bounds.Width, bounds.Height), 1);
        this.bounds = ReadBounds();
    }
    // In the middle of the visible frame of the window's screen, as on Windows; AppKit's center puts windows above the middle.
    internal override void Center()
    {
        var screen = Send(window, "screen");
        if (screen == 0) screen = Send(Class("NSScreen"), "mainScreen");
        if (screen == 0) { Send(window, "center"); return; }
        var area = Rect(screen, "visibleFrame");
        var frame = Rect(window, "frame");
        var x = Math.Round(area.X + (area.Width - frame.Width) / 2);
        var y = Math.Round(area.Y + (area.Height - frame.Height) / 2);
        Send(window, "setFrameOrigin:", new CGPoint { X = x, Y = y });
        bounds = ReadBounds();
    }
    internal override (Win32.Rect Normal, bool Maximized) GetPlacement()
    {
        var zoomed = Bool(window, "isZoomed");
        // The zoomed frame is not the one to restore; AppKit keeps the user's frame until the window is unzoomed.
        var frame = zoomed ? normalFrame ?? ReadBounds() : ReadBounds();
        if (!zoomed) normalFrame = frame;
        return (new Win32.Rect { Left = frame.X, Top = frame.Y, Right = frame.X + frame.Width, Bottom = frame.Y + frame.Height }, zoomed);
    }
    private WindowBounds? normalFrame;
    internal override void RestorePlacement(Win32.Rect normal, bool maximized)
    {
        if (normal.Right - normal.Left < 50 || normal.Bottom - normal.Top < 50) return;
        var target = new WindowBounds(normal.Left, normal.Top, normal.Right - normal.Left, normal.Bottom - normal.Top);
        if (OnScreen(target)) SetBounds(target);
        else Send(window, "setContentSize:", new CGSize { Width = target.Width, Height = target.Height });
        normalFrame = ReadBounds();
        if (maximized && Resizable) Send(window, "zoom:", 0);
    }
    // Whether the strip along the window's top edge, where it is dragged from, lies on a screen.
    private static bool OnScreen(WindowBounds target)
    {
        var height = MainScreenHeight();
        var screens = Send(Class("NSScreen"), "screens");
        for (var i = 0; i < Count(screens); i++)
        {
            var frame = Rect(Item(screens, i), "visibleFrame");
            double top = height - frame.Y - frame.Height;
            if (target.X + target.Width > frame.X + 50 && target.X < frame.X + frame.Width - 50 && target.Y >= top && target.Y < top + frame.Height - 50) return true;
        }
        return false;
    }
    internal override void ApplyTheme(bool dark, uint? background)
    {
        // Dark title bars, dialogs and menus, and the page's prefers-color-scheme.
        var pool = objc_autoreleasePoolPush();
        Send(window, "setAppearance:", Send(Class("NSAppearance"), "appearanceNamed:", Str(dark ? "NSAppearanceNameDarkAqua" : "NSAppearanceNameAqua")));
        objc_autoreleasePoolPop(pool);
        if (background is { } argb) SetBackground(argb);
    }
    internal override void SetZoom(double factor)
    {
        zoom = factor;
        if (view != 0) Send(view, "setPageZoom:", factor);
        PlaceButtons();
    }
    internal override uint ReadWebBackground() => 0xFF000000 | background;
    internal override (bool Autofill, bool PasswordSaving, bool ContextMenus, bool DevTools) ReadSettings() => (false, false, true, devTools);

    // The application icon: WindowOptions.IconPath, an .ico file, which AppKit reads, for the Dock and dialogs.
    private static string? appIcon;
    private static void SetAppIcon(string path)
    {
        var full = Path.GetFullPath(path);
        if (appIcon == full || !File.Exists(full)) return;
        var image = Autorelease(Send(Send(Class("NSImage"), "alloc"), "initWithContentsOfFile:", Str(full)));
        if (image == 0) return;
        Send(app, "setApplicationIconImage:", image);
        appIcon = full;
    }

    // F12 opens Web Inspector in dev tools mode, as on the other platforms.
    private static nint keyMonitor;
    private static void TrackKeys()
    {
        if (keyMonitor != 0) return;
        var block = Block((nint)(delegate* unmanaged<nint, nint, nint>)&KeyDown, new object(), "@@?@");
        keyMonitor = Retain(Send(Class("NSEvent"), "addLocalMonitorForEventsMatchingMask:handler:", 1 << 10, block)); // NSEventMaskKeyDown
        ReleaseBlock(block);
    }
    [UnmanagedCallersOnly]
    private static nint KeyDown(nint block, nint e)
    {
        try
        {
            if (Send(e, "keyCode") == 0x6F && Find(Send(e, "window")) is { devTools: true } host) // kVK_F12
            {
                var inspector = Responds(host.view, "_inspector") ? Send(host.view, "_inspector") : 0;
                if (inspector != 0) { Send(inspector, "show"); return 0; }
            }
        }
        catch { }
        return e;
    }

    // Menus. Entries call back to the window's HelixHost with their position as tag; "&" access keys do not exist on macOS.
    [ThreadStatic] private static int popupChoice;
    internal override string? TrackMenu(IReadOnlyList<MenuItem> items, bool tray)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var commands = new List<MenuItem>();
            var menu = BuildMenu(items, commands, "helixPopupItem:");
            popupChoice = 0;
            if (tray && statusItem != 0)
            {
                var button = Send(statusItem, "button");
                var frame = Rect(button, "bounds");
                Send(menu, "popUpMenuPositioningItem:atLocation:inView:", 0, new CGPoint { X = 0, Y = frame.Height + 4 }, button);
            }
            else Send(menu, "popUpMenuPositioningItem:atLocation:inView:", 0, Point(Class("NSEvent"), "mouseLocation"), 0);
            // PopupItemChosen sets the choice from inside the menu's modal loop.
            var choice = Volatile.Read(ref popupChoice);
            return choice > 0 && choice <= commands.Count ? commands[choice - 1].Id : null;
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    /// <summary>An autoreleased NSMenu of the entries; commands get tags from one, in order, and call <paramref name="action"/>.</summary>
    private nint BuildMenu(IReadOnlyList<MenuItem> items, List<MenuItem> commands, string action, string title = "")
    {
        var menu = Autorelease(Send(Send(Class("NSMenu"), "alloc"), "initWithTitle:", Str(title)));
        Send(menu, "setAutoenablesItems:", 0);
        foreach (var item in items)
        {
            if (item.IsSeparator) { Send(menu, "addItem:", Send(Class("NSMenuItem"), "separatorItem")); continue; }
            var text = Label(item.Text);
            var (key, mask) = item.Shortcut is { } keys ? MacKeys.Equivalent(keys) : ("", 0);
            var entry = Autorelease(Send(Send(Class("NSMenuItem"), "alloc"), "initWithTitle:action:keyEquivalent:", Str(text), item.Items is null ? Sel(action) : 0, Str(key)));
            if (mask != 0) Send(entry, "setKeyEquivalentModifierMask:", mask);
            Send(entry, "setEnabled:", B(item.Enabled));
            if (item.Checked) Send(entry, "setState:", 1);
            if (item.Items is { } children) Send(entry, "setSubmenu:", BuildMenu(children, commands, action, text));
            else
            {
                commands.Add(item);
                Send(entry, "setTarget:", handler);
                Send(entry, "setTag:", commands.Count);
            }
            Send(menu, "addItem:", entry);
        }
        return menu;
    }
    /// <summary>"&amp;File" is "File"; "&amp;&amp;" a literal ampersand.</summary>
    internal static string Label(string text) => text.Replace("&&", "\u0001").Replace("&", "").Replace('\u0001', '&');

    // The menu bar of the key window: the application menu, the window's own menus with an Edit menu (WKWebView's copy and paste
    // keys come from there), and the Window menu.
    private nint menuBar;
    private readonly List<MenuItem> barCommands = [];
    internal override void SetMenuBar(IReadOnlyList<MenuItem>? items)
    {
        var pool = objc_autoreleasePoolPush();
        if (menuBar != 0) { Release(menuBar); menuBar = 0; }
        barCommands.Clear();
        if (items is { Count: > 0 }) menuBar = Retain(StandardMenu(this, items));
        if (menuOwner == this || Bool(window, "isKeyWindow") || (menuOwner is null && FirstTopLevel() == this)) TakeMenuBar();
        objc_autoreleasePoolPop(pool);
    }
    private void BarChosen(int tag)
    {
        if (tag >= 1 && tag <= barCommands.Count) events?.MenuCommand(barCommands[tag - 1].Id);
    }
    private static nint StandardMenu(CocoaHost? host, IReadOnlyList<MenuItem>? items = null)
    {
        var bar = Autorelease(Send(Send(Class("NSMenu"), "alloc"), "initWithTitle:", Str("")));
        var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "Helix";
        Submenu(bar, name, [("About " + name, "orderFrontStandardAboutPanel:", "", 0, 0), default,
            ("Hide " + name, "hide:", "h", 0, 0), ("Hide Others", "hideOtherApplications:", "h", 1 << 19, 0), ("Show All", "unhideAllApplications:", "", 0, 0), default,
            ("Quit " + name, "helixQuit:", "q", 0, appDelegate)]);
        var edit = true;
        if (host is not null && items is not null)
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Items is not { } children) continue;
                var title = Label(items[i].Text);
                if (title == "Edit") edit = false;
                var entry = Autorelease(Send(Send(Class("NSMenuItem"), "alloc"), "initWithTitle:action:keyEquivalent:", Str(title), 0, Str("")));
                Send(entry, "setSubmenu:", host.BuildMenu(children, host.barCommands, "helixMenuItem:", title));
                Send(bar, "addItem:", entry);
                if (i == 0 && edit) { EditMenu(bar); edit = false; }
            }
        if (edit) EditMenu(bar);
        var windows = Submenu(bar, "Window", [("Minimize", "performMiniaturize:", "m", 0, 0), ("Zoom", "performZoom:", "", 0, 0), default, ("Close", "performClose:", "w", 0, 0)]);
        Send(app, "setWindowsMenu:", windows);
        return bar;
    }
    private static void EditMenu(nint bar) => Submenu(bar, "Edit", [("Undo", "undo:", "z", 0, 0), ("Redo", "redo:", "z", 1 << 17, 0), default,
        ("Cut", "cut:", "x", 0, 0), ("Copy", "copy:", "c", 0, 0), ("Paste", "paste:", "v", 0, 0), ("Select All", "selectAll:", "a", 0, 0)]);
    // Standard entries go to the first responder (or the target given), with ⌘ and the extra modifiers.
    private static nint Submenu(nint bar, string title, ReadOnlySpan<(string Title, string Action, string Key, nint Modifiers, nint Target)> entries)
    {
        var menu = Autorelease(Send(Send(Class("NSMenu"), "alloc"), "initWithTitle:", Str(title)));
        foreach (var (text, action, key, modifiers, target) in entries)
        {
            if (text is null) { Send(menu, "addItem:", Send(Class("NSMenuItem"), "separatorItem")); continue; }
            var entry = Autorelease(Send(Send(Class("NSMenuItem"), "alloc"), "initWithTitle:action:keyEquivalent:", Str(text), Sel(action), Str(key)));
            if (modifiers != 0) Send(entry, "setKeyEquivalentModifierMask:", (1 << 20) | modifiers);
            if (target != 0) Send(entry, "setTarget:", target);
            Send(menu, "addItem:", entry);
        }
        var item = Autorelease(Send(Send(Class("NSMenuItem"), "alloc"), "initWithTitle:action:keyEquivalent:", Str(title), 0, Str("")));
        Send(item, "setSubmenu:", menu);
        Send(bar, "addItem:", item);
        return menu;
    }

    // Message boxes and file dialogs: AppKit's, run modally until answered.
    internal override MessageResult ShowMessage(string text, string title, MessageButtons buttons, MessageIcon icon)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var alert = Autorelease(New("NSAlert"));
            Send(alert, "setMessageText:", Str(title));
            Send(alert, "setInformativeText:", Str(text));
            Send(alert, "setAlertStyle:", icon switch { MessageIcon.Error => 2, MessageIcon.Warning => 0, _ => 1 }); // Critical, Warning, Informational
            // The first button is the default (Return), a button titled Cancel or No answers Escape.
            string[] labels = buttons switch
            {
                MessageButtons.OkCancel => ["OK", "Cancel"],
                MessageButtons.YesNo => ["Yes", "No"],
                MessageButtons.YesNoCancel => ["Yes", "No", "Cancel"],
                _ => ["OK"],
            };
            foreach (var label in labels) Send(alert, "addButtonWithTitle:", Str(label));
            if (buttons == MessageButtons.YesNo) Send(Item(Send(alert, "buttons"), 1), "setKeyEquivalent:", Str("\u001b"));
            var chosen = (int)(Send(alert, "runModal") - 1000); // NSAlertFirstButtonReturn
            return buttons switch
            {
                MessageButtons.OkCancel => chosen == 0 ? MessageResult.Ok : MessageResult.Cancel,
                MessageButtons.YesNo => chosen == 0 ? MessageResult.Yes : MessageResult.No,
                MessageButtons.YesNoCancel => chosen == 0 ? MessageResult.Yes : chosen == 1 ? MessageResult.No : MessageResult.Cancel,
                _ => MessageResult.Ok,
            };
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    internal override string[]? FileDialog(bool save, bool folder, bool multiple, FileDialogOptions options)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var panel = save ? Send(Class("NSSavePanel"), "savePanel") : Send(Class("NSOpenPanel"), "openPanel");
            if (options.Title is { } title) { Send(panel, "setTitle:", Str(title)); Send(panel, "setMessage:", Str(title)); }
            if (options.Folder is { } start && Directory.Exists(start)) Send(panel, "setDirectoryURL:", FileUrl(Path.GetFullPath(start)));
            if (options.FileName is { } name && save) Send(panel, "setNameFieldStringValue:", Str(Path.GetFileName(name)));
            if (!save)
            {
                Send(panel, "setCanChooseFiles:", B(!folder));
                Send(panel, "setCanChooseDirectories:", B(folder));
                Send(panel, "setAllowsMultipleSelection:", B(multiple));
            }
            Send(panel, "setCanCreateDirectories:", 1);
            // macOS shows no filter list: the dialog allows the extensions of every filter, or everything when one allows that.
            if (!folder && Extensions(options.Filters) is { Length: > 0 } extensions)
            {
                var types = new nint[extensions.Length];
                for (var i = 0; i < types.Length; i++) types[i] = Str(extensions[i]);
                Send(panel, "setAllowedFileTypes:", Array(types));
                if (save) Send(panel, "setAllowsOtherFileTypes:", 1);
            }
            if (Send(panel, "runModal") != 1) return null; // NSModalResponseOK
            string[] paths;
            if (save) paths = [UrlPath(Send(panel, "URL"))!];
            else
            {
                var urls = Send(panel, "URLs");
                paths = new string[Count(urls)];
                for (var i = 0; i < paths.Length; i++) paths[i] = UrlPath(Item(urls, i))!;
            }
            if (save && options.DefaultExtension is { Length: > 0 } extension && Path.GetExtension(paths[0]).Length == 0) paths[0] += "." + extension.TrimStart('.');
            return paths;
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    /// <summary>The extensions of "*.png;*.jpg" patterns, or none when a filter allows every file.</summary>
    internal static string[] Extensions(IReadOnlyList<FileFilter> filters)
    {
        var extensions = new List<string>();
        foreach (var filter in filters)
            foreach (var pattern in filter.Pattern.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (pattern is "*" or "*.*") return [];
                var dot = pattern.LastIndexOf('.');
                if (dot >= 0 && pattern[(dot + 1)..] is { Length: > 0 } extension && !extension.Contains('*') && !extensions.Contains(extension)) extensions.Add(extension);
            }
        return [.. extensions];
    }

    // Dropped and picked files. The page names the files it attaches to a message ("files:drop|pick:<names>\n<message>", see
    // the prologue), and the host puts their paths, which the page cannot see, in front of it, as on the other platforms.
    private readonly Dictionary<string, string> picked = new(StringComparer.Ordinal);
    private List<string> dropped = [];
    private void DropEntered(nint info)
    {
        dropped = [];
        var pasteboard = Send(info, "draggingPasteboard");
        var options = Dictionary([Str("NSPasteboardURLReadingFileURLsOnlyKey")], [Number(true)]);
        var urls = Send(pasteboard, "readObjectsForClasses:options:", Array([Class("NSURL")]), options);
        for (var i = 0; i < Count(urls); i++) if (UrlPath(Item(urls, i)) is { } path) dropped.Add(path);
    }
    private void OpenPanel(nint parameters, nint completion)
    {
        var panel = Send(Class("NSOpenPanel"), "openPanel");
        var directories = Bool(parameters, "allowsDirectories");
        Send(panel, "setCanChooseFiles:", 1);
        Send(panel, "setCanChooseDirectories:", B(directories));
        Send(panel, "setAllowsMultipleSelection:", B(Bool(parameters, "allowsMultipleSelection")));
        if (Send(panel, "runModal") != 1) { Invoke(completion, 0); return; }
        var urls = Send(panel, "URLs");
        for (var i = 0; i < Count(urls); i++) if (UrlPath(Item(urls, i)) is { } path) picked[Path.GetFileName(path)] = path;
        Invoke(completion, urls);
    }
    private string WithFiles(string text)
    {
        var colon = text.IndexOf(':', 6);
        var newline = text.IndexOf('\n');
        if (colon < 0 || newline < colon) return "";
        var drop = text.AsSpan(6, colon - 6).SequenceEqual("drop");
        var json = text[(newline + 1)..];
        var unmatched = new List<string>(dropped);
        var files = new global::System.Text.StringBuilder();
        foreach (var encoded in text[(colon + 1)..newline].Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            // A file name holds no '/', so the names cannot be mistaken; a drop of two files with one name keeps both.
            var name = Uri.UnescapeDataString(encoded);
            string? path;
            if (drop)
            {
                var index = unmatched.FindIndex(candidate => Path.GetFileName(candidate) == name);
                path = index < 0 ? null : unmatched[index];
                if (index >= 0) unmatched.RemoveAt(index);
            }
            else path = picked.GetValueOrDefault(name);
            if (path is not null) files.Append(files.Length == 0 ? "" : ",").Append(JsonValue.Quote(path));
        }
        return files.Length == 0 || !json.StartsWith('{') ? json : "{\"files\":[" + files + "]," + json[1..];
    }
    // Edit menus (cut, copy, paste, spelling) stay on editable targets; other targets show none unless dev tools are on.
    private void ContextMenu(nint menu)
    {
        if (devTools) return;
        var items = Send(menu, "itemArray");
        var editable = false;
        for (var i = 0; i < Count(items); i++) if (Send(Item(items, i), "action") == Sel("paste:")) editable = true;
        if (!editable) Send(menu, "removeAllItems");
    }

    // Dragging files out: an AppKit dragging session from the page's press, while the button is still down.
    private nuint dragMask;
    private TaskCompletionSource<uint>? dragCompletion;
    internal override Task<uint> StartDrag(IReadOnlyList<string> paths, uint allowed)
    {
        var completion = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
        Defer(() =>
        {
            var pool = objc_autoreleasePoolPush();
            try
            {
                if (closed || disposed || lastMouseDown == 0 || !primaryDown || (Send(Class("NSEvent"), "pressedMouseButtons") & 1) == 0) { completion.TrySetResult(0); return; }
                // DROPEFFECT copy 1, move 2, link 4 as NSDragOperation copy 1, link 2, move 16.
                dragMask = ((allowed & 1) != 0 ? 1u : 0) | ((allowed & 4) != 0 ? 2u : 0) | ((allowed & 2) != 0 ? 16u : 0);
                var location = Point(view, "convertPoint:fromView:", Point(lastMouseDown, "locationInWindow"), 0);
                var items = new nint[paths.Count];
                for (var i = 0; i < items.Length; i++)
                {
                    var item = Autorelease(Send(Send(Class("NSDraggingItem"), "alloc"), "initWithPasteboardWriter:", FileUrl(Path.GetFullPath(paths[i]))));
                    var icon = Send(Send(Class("NSWorkspace"), "sharedWorkspace"), "iconForFile:", Str(Path.GetFullPath(paths[i])));
                    Send(item, "setDraggingFrame:contents:", new CGRect(location.X - 16 + i * 8, location.Y - 16 + i * 8, 32, 32), icon);
                    items[i] = item;
                }
                dragCompletion = completion;
                var session = Send(view, "beginDraggingSessionWithItems:event:source:", Array(items), lastMouseDown, handler);
                if (session == 0) { dragCompletion = null; completion.TrySetResult(0); }
                primaryDown = false; // The session takes the press: no mouseUp reaches the page.
            }
            catch (Exception e) { completion.TrySetException(e); }
            finally { objc_autoreleasePoolPop(pool); }
        });
        return completion.Task;
    }
    private void DragDone(nuint operation)
    {
        var effect = ((operation & 1) != 0 ? 1u : 0) | ((operation & 16) != 0 ? 2u : 0) | ((operation & 2) != 0 ? 4u : 0);
        Interlocked.Exchange(ref dragCompletion, null)?.TrySetResult(effect);
    }

    // The tray icon is a status item in the menu bar; it shows the application's icon, or the one given.
    private nint statusItem;
    internal override void TrayAdd(string tooltip)
    {
        if (statusItem != 0) { TrayUpdate(tooltip); return; }
        var pool = objc_autoreleasePoolPush();
        statusItem = Retain(Send(Send(Class("NSStatusBar"), "systemStatusBar"), "statusItemWithLength:", -1.0)); // NSVariableStatusItemLength
        var button = Send(statusItem, "button");
        Send(button, "setTarget:", handler);
        Send(button, "setAction:", Sel("helixTray:"));
        Send(button, "sendActionOn:", (1 << 2) | (1 << 4)); // left and right mouse up
        TraySetIcon(trayIcon);
        TrayUpdate(tooltip);
        objc_autoreleasePoolPop(pool);
    }
    internal override void TrayUpdate(string tooltip)
    {
        if (statusItem == 0) return;
        var pool = objc_autoreleasePoolPush();
        Send(Send(statusItem, "button"), "setToolTip:", Str(tooltip));
        objc_autoreleasePoolPop(pool);
    }
    private byte[]? trayIcon;
    private int trayApplied;
    internal override void TraySetIcon(byte[]? ico)
    {
        trayIcon = ico;
        if (statusItem == 0) return;
        var pool = objc_autoreleasePoolPush();
        var image = ico is null ? Send(app, "applicationIconImage") : Autorelease(Send(Send(Class("NSImage"), "alloc"), "initWithData:", Data(ico)));
        if (image != 0)
        {
            image = Send(image, "copy");
            Send(image, "setSize:", new CGSize { Width = 18, Height = 18 });
            Send(Send(statusItem, "button"), "setImage:", Autorelease(image));
            trayApplied++;
        }
        objc_autoreleasePoolPop(pool);
    }
    internal override void TrayRemove()
    {
        if (statusItem == 0) return;
        Send(Send(Class("NSStatusBar"), "systemStatusBar"), "removeStatusItem:", statusItem);
        Release(statusItem);
        statusItem = 0;
    }
    internal override (nint Icon, int Applied, bool Shown) TrayState => (statusItem == 0 ? 0 : Send(Send(statusItem, "button"), "image"), trayApplied, statusItem != 0);
    private void TrayActivated()
    {
        var e = Send(app, "currentEvent");
        var right = e != 0 && (Send(e, "type") == 4 || (Send(e, "modifierFlags") & (1 << 18)) != 0); // NSEventTypeRightMouseUp, or Control-click
        if (right) events?.TrayMenu(); else events?.TrayClicked();
    }
    internal override bool TrayShown => statusItem != 0;
    internal override bool TrayNotify(string title, string text) { MacNotifications.ShowSimple(title, text); return true; }
    internal override bool TrayNotify(string title, string text, uint infoFlags, bool legacy) => TrayNotify(title, text);

    // The Dock icon shows progress and badges for the application.
    internal override void SetProgress(ProgressState state, double? value) => MacDesktop.DockProgress(state, value);
    internal override bool SetBadge(int count, string? file, string description) => MacDesktop.DockBadge(file is null ? count : 0);
    private readonly List<int> hotKeys = [];
    internal override int RegisterHotKey(int id, uint modifiers, uint key)
    {
        var hr = MacHotKeys.Register(this, id, modifiers, key);
        if (hr == 0) hotKeys.Add(id);
        return hr;
    }
    internal override void UnregisterHotKey(int id)
    {
        hotKeys.Remove(id);
        MacHotKeys.Unregister(this, id);
    }
    internal void HotKeyPressed(int id)
    {
        try { events?.HotKey(id); } catch (Exception exception) { OnError(exception); }
    }

    // Find in page: WebKit finds and selects matches; it reports no count, which the page counts.
    private string findText = "";
    private int findMatch, findCount;
    private bool findActive, findCase;
    internal override void StartFind(string text, FindOptions options, Action<int, int> completed)
    {
        findText = text; findCase = options.CaseSensitive;
        if (text.Length == 0) { StopFind(); completed(0, 0); return; }
        findActive = true; findMatch = 0; findCount = 0;
        var flags = (options.CaseSensitive ? "" : "i");
        var pattern = new global::System.Text.StringBuilder();
        foreach (var c in text) { if ("\\^$.*+?()[]{}|/-".Contains(c)) pattern.Append('\\'); pattern.Append(c); } // A JavaScript RegExp of the literal text
        if (options.WholeWord) pattern.Insert(0, "\\b").Append("\\b");
        CallFunction("""
            const re = new RegExp(pattern, 'g' + flags), walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
            let count = 0;
            for (let node; (node = walker.nextNode()) && count < 10000;) {
              const style = node.parentElement && getComputedStyle(node.parentElement);
              if (style && (style.display === 'none' || style.visibility === 'hidden')) continue;
              count += (node.data.match(re) || []).length;
            }
            return count;
            """.Replace("pattern", JsonValue.Quote(pattern.ToString())).Replace("+ flags", "+ " + JsonValue.Quote(flags)), (json, error) =>
        {
            if (!findActive || findText != text) return;
            findCount = int.TryParse(json, out var count) ? count : 0;
            findMatch = findCount > 0 ? 1 : 0;
            if (findCount > 0) Search(backwards: false, fromTop: true);
            completed(0, findCount);
            FindChanged?.Invoke(findMatch, findCount);
        });
    }
    private void Search(bool backwards, bool fromTop = false)
    {
        var pool = objc_autoreleasePoolPush();
        if (fromTop) Send(view, "evaluateJavaScript:completionHandler:", Str("getSelection().removeAllRanges()"), 0);
        var configuration = Autorelease(New("WKFindConfiguration"));
        Send(configuration, "setBackwards:", B(backwards));
        Send(configuration, "setCaseSensitive:", B(findCase));
        Send(configuration, "setWraps:", 1);
        var block = Block((nint)(delegate* unmanaged<nint, nint, void>)&Found, this, "v@?@");
        Send(view, "findString:withConfiguration:completionHandler:", Str(findText), configuration, block);
        ReleaseBlock(block);
        objc_autoreleasePoolPop(pool);
    }
    [UnmanagedCallersOnly] private static void Found(nint block, nint result) { }
    internal override void FindNext()
    {
        if (!findActive || findCount == 0) return;
        Search(backwards: false);
        findMatch = findMatch % findCount + 1;
        FindChanged?.Invoke(findMatch, findCount);
    }
    internal override void FindPrevious()
    {
        if (!findActive || findCount == 0) return;
        Search(backwards: true);
        findMatch = findMatch <= 1 ? findCount : findMatch - 1;
        FindChanged?.Invoke(findMatch, findCount);
    }
    internal override void StopFind()
    {
        if (!findActive) return;
        findActive = false; findMatch = findCount = 0;
        var pool = objc_autoreleasePoolPush();
        Send(view, "evaluateJavaScript:completionHandler:", Str("getSelection().removeAllRanges()"), 0);
        objc_autoreleasePoolPop(pool);
        FindChanged?.Invoke(0, 0);
    }
    internal override (int Match, int Count) Status() => findActive ? (findMatch, findCount) : (0, 0);

    // Printing through WebKit's print operation, run as a sheet: AppKit's print panel, a printer without it, and PDF files
    // through the save job.
    internal override void ShowPrintDialog(bool system) => RunPrint(null, null, showPanel: true, _ => { });
    internal override void Print(PrintOptions? options, Action<int, int> completed)
    {
        if (options?.Printer is { } printer && Send(Class("NSPrinter"), "printerWithName:", Str(printer)) == 0) { completed(0, 1); return; }
        RunPrint(options, null, showPanel: false, success => completed(0, success ? 0 : 2));
    }
    internal override void PrintToPdf(string path, PrintOptions? options, Action<int, int> completed)
    {
        if (File.Exists(path)) File.Delete(path);
        RunPrint(options, path, showPanel: false, _ => completed(0, File.Exists(path) ? 1 : 0));
    }
    private void RunPrint(PrintOptions? options, string? file, bool showPanel, Action<bool> done)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var info = Autorelease(Send(Send(Class("NSPrintInfo"), "sharedPrintInfo"), "copy"));
            var settings = Send(info, "dictionary");
            if (options is not null)
            {
                Send(info, "setOrientation:", options.Landscape ? 1 : 0);
                Send(settings, "setObject:forKey:", Number(options.Copies), Constant(AppKit, "NSPrintCopies"));
                if (options.Printer is { } printer) Send(info, "setPrinter:", Send(Class("NSPrinter"), "printerWithName:", Str(printer)));
                if (options.Pages is { Length: > 0 } pages && FirstRange(pages) is var (first, last))
                {
                    Send(settings, "setObject:forKey:", Number(false), Constant(AppKit, "NSPrintAllPages"));
                    Send(settings, "setObject:forKey:", Number(first), Constant(AppKit, "NSPrintFirstPage"));
                    Send(settings, "setObject:forKey:", Number(last), Constant(AppKit, "NSPrintLastPage"));
                }
            }
            if (file is not null)
            {
                Send(info, "setJobDisposition:", Constant(AppKit, "NSPrintSaveJob"));
                Send(settings, "setObject:forKey:", FileUrl(Path.GetFullPath(file)), Constant(AppKit, "NSPrintJobSavingURL"));
            }
            Send(info, "setHorizontalPagination:", 0); // NSPrintingPaginationModeAutomatic
            Send(info, "setVerticallyCentered:", 0);
            var operation = Send(view, "printOperationWithPrintInfo:", info);
            Send(operation, "setShowsPrintPanel:", B(showPanel));
            Send(operation, "setShowsProgressPanel:", B(showPanel));
            // WebKit's print view has no size of its own until it is given the page's.
            Send(Send(operation, "view"), "setFrame:", Rect(view, "bounds"));
            var context = GCHandle.ToIntPtr(GCHandle.Alloc(done));
            Send(operation, "runOperationModalForWindow:delegate:didRunSelector:contextInfo:", window, handler, Sel("printOperationDidRun:success:contextInfo:"), context);
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    /// <summary>The first and last page of "2-4" or "3"; the other ranges of a list are not printed.</summary>
    private static (int, int)? FirstRange(string pages)
    {
        var part = pages.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var p, ..] ? p : "";
        var dash = part.IndexOf('-');
        if (dash < 0) return int.TryParse(part, out var page) ? (page, page) : null;
        return int.TryParse(part[..dash], out var from) && int.TryParse(part[(dash + 1)..], out var to) ? (from, to) : null;
    }
}
