using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// The GTK host's window and desktop features, where Windows has DesktopChecks, MenuBarChecks, PrintChecks and the rest. Features
// that need a compositor, a notification service or a person (positions, notifications, dialogs, menus) report SKIP.
internal static class LinuxChecks
{
    private static readonly List<string> passed = [], skipped = [];
    private static readonly List<string> forwarded = [];
    private static DesktopWindow? child;
    internal static string Summary => string.Join(", ", passed) + (skipped.Count == 0 ? "" : ". Skipped: " + string.Join(", ", skipped));

    internal static void Register(DesktopWindow window, ProbeState state)
    {
        window.SecondInstance += args => { lock (forwarded) forwarded.AddRange(args); };
        // Child windows open on the UI thread, inside an action.
        window.On("linux-open", e =>
        {
            var kind = e["kind"];
            child = new DesktopWindow(new WindowOptions
            {
                Title = "Helix " + kind, AppId = DesktopChecks.AppId, Width = 420, Height = 300, SystemFrame = kind is "framed" or "placed",
                PlacementKey = kind == "placed" ? "linux-placement" : null, BackgroundColor = 0xFF203040, IconPath = kind == "placed" ? IconFile : null,
            }, () => Task.FromResult("<!doctype html><html><body style='background:#203040;color:white'><p id=kind>" + kind + "</p>"
                + (kind == "droptarget" ? "<div id=zone on:drop=linux-dropped style='position:fixed;inset:40px 20px 20px;border:2px dashed white'>drop here</div>" : "")
                + "</body></html>"));
            if (kind == "droptarget") child.On("linux-dropped", dropped => droppedPaths = [.. dropped.Files]);
            if (kind == "framed") child.Menu = [new("file", "&File") { Items = [new("open", "&Open") { Shortcut = "ctrl+o" }, MenuItem.Separator, new("quit", "&Quit")] }];
            if (kind == "modal") _ = child.ShowDialogAsync(window);
            else if (kind is "top" or "placed") child.Open();
            else child.Open(window);
        });
        // Hotkeys registered on the UI thread, so a refused registration throws where AddHotKey is called.
        window.On("linux-hotkey", e =>
        {
            var keys = e["keys"];
            try { hotKeys[keys] = window.AddHotKey(keys, () => Interlocked.Increment(ref hotKeyPresses)); hotKeyError = null; }
            catch (InvalidOperationException failure) { hotKeyError = failure.Message; }
        });
        window.On("linux-hotkey-dispose", e => { if (hotKeys.Remove(e["keys"], out var hotKey)) hotKey.Dispose(); });
    }
    private static string[]? droppedPaths;
    private static readonly Dictionary<string, HotKey> hotKeys = [];
    private static int hotKeyPresses;
    private static string? hotKeyError;
    private static readonly string IconFile = Path.Combine(Path.GetTempPath(), "helix-linux-checks.ico");

    internal static async Task Run(DesktopWindow window, ProbeState state, Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        // The page runs on the app origin, a secure context, with the browser settings Windows has.
        await expect("location.href", "\"helix://app/index.html\"");
        await expect("window.isSecureContext", "true");
        var settings = await window.ReadSettingsAsync();
        Require(!settings.Autofill && !settings.PasswordSaving && settings.ContextMenus && settings.DevTools, "browser settings: " + settings);
        Require(await window.ReadWebBackgroundAsync() == 0xFFFFFFFF, "The web view's background must be the window's background colour.");
        Pass("app origin and browser settings");

        // Window control the toolkit answers without a compositor.
        window.Title = "Helix window tests (renamed)";
        window.Zoom = 1.25;
        await waitFor("Math.round(devicePixelRatio * 100) / 100 === 1.25 || devicePixelRatio > 1", "true");
        window.Zoom = 1;
        Require(window.IsVisible && window.State == WindowState.Normal && window.Bounds.Width > 0, $"window state {window.State}, bounds {window.Bounds}");
        Pass("title, zoom, state and size");

        // Owned, modal, top-level and system-frame windows with a menu bar open and close.
        foreach (var kind in new[] { "owned", "modal", "top", "framed" })
        {
            child = null;
            await script($"helix.invoke('linux-open', {{kind: '{kind}'}})");
            for (var i = 0; i < 100 && child is not { } opened; i++) await Task.Delay(50);
            var current = child ?? throw new InvalidOperationException($"The {kind} window did not open.");
            await current.Ready.WaitAsync(TimeSpan.FromSeconds(20));
            Require(await current.ExecuteScriptAsync("document.getElementById('kind').textContent") == "\"" + kind + "\"", $"The {kind} window shows its page.");
            if (kind == "framed")
            {
                var chosen = "";
                current.MenuItemClicked += id => chosen = id;
                await current.ChooseMenuItemForTest("open");
                Require(chosen == "open", "A menu bar entry must raise MenuItemClicked.");
            }
            await current.CloseAsync();
            await current.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Require(!window.Closed.IsCancellationRequested, "The main window must stay open after its children close.");
        Pass("owned, modal, top-level and system-frame windows with a menu bar");

        // The clipboard, read back through GDK: text, HTML with its plain text, files and a PNG image.
        Clipboard.SetText("Größe ✓");
        Require(Clipboard.GetText() == "Größe ✓", "Clipboard text round trip: " + Clipboard.GetText());
        Clipboard.SetHtml("<b>bold</b>", "bold");
        Require(Clipboard.GetHtml()?.Contains("<b>bold</b>") == true && Clipboard.GetText() == "bold", "Clipboard HTML round trip: " + Clipboard.GetHtml());
        var file = Path.Combine(Path.GetTempPath(), "helix clipboard.txt");
        File.WriteAllText(file, "x");
        Clipboard.SetFiles(file);
        Require(Clipboard.GetFiles() is [var copied] && copied == file, "Clipboard file round trip: " + string.Join("|", Clipboard.GetFiles() ?? []));
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");
        Clipboard.SetImage(png);
        Require(Clipboard.GetImage() is { Length: > 8 } image && image[1] == 'P', "Clipboard image round trip.");
        Pass("clipboard text, HTML, files and images");

        // PDF output through the Print to File printer.
        var pdf = Path.Combine(Path.GetTempPath(), "helix-linux-checks.pdf");
        await window.PrintToPdfAsync(pdf, new() { Landscape = true });
        Require(File.Exists(pdf) && File.ReadAllBytes(pdf).AsSpan(0, 4).SequenceEqual("%PDF"u8), "PrintToPdfAsync must write a PDF.");
        File.Delete(pdf);
        Pass("PDF output");

        // A later launch forwards its arguments over the instance socket.
        var launcher = Path.Combine(AppContext.BaseDirectory, "Helix.WindowTests");
        if (File.Exists(launcher))
        {
            using var second = Process.Start(launcher, ["--forward", "alpha", "beta two"]);
            await second.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
            for (var i = 0; i < 100 && forwarded.Count < 2; i++) await Task.Delay(50);
            Require(second.ExitCode == 0 && forwarded.SequenceEqual(["alpha", "beta two"]), "A second launch must forward its arguments: " + string.Join("|", forwarded));
            Pass("single instance");
        }
        else Skip("single instance", "no app host next to the tests");

        // Start at sign-in and URL schemes: .desktop files in the user's folders.
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var temp = Directory.CreateTempSubdirectory("helix-xdg").FullName;
        try
        {
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(temp, "config"));
            Startup.Enable("--minimized");
            Require(Startup.Enabled && File.ReadAllText(Path.Combine(temp, "config", "autostart", Path.GetFileNameWithoutExtension(Environment.ProcessPath) + ".desktop")).Contains("--minimized"), "Startup.Enable must write an autostart entry.");
            Startup.Enabled = false;
            Require(!Startup.Enabled, "Turning startup off must remove the entry.");
            Pass("start at sign-in");
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", configHome);
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", dataHome);
            Directory.Delete(temp, recursive: true);
        }

        // Desktop services that may be missing in a test session.
        Require(SystemTheme.Current.AccentColor.Length == 7, "The theme must read.");
        _ = Desktop.OnBattery;
        _ = Desktop.IdleTime;
        try { using (Desktop.PreventSleep("Helix window tests")) { } Pass("sleep inhibitor"); }
        catch (InvalidOperationException e) { Skip("sleep inhibitor", e.Message); }
        var (suspend, _) = window.PowerRegistrations;
        if (suspend) Pass("power events"); else Skip("power events", "no logind on the system bus");
        try { window.ShowNotification(new("Helix", "Linux window tests") { Tag = "linux" }); window.RemoveNotification("linux"); Pass("notifications"); }
        catch (InvalidOperationException e) { Skip("notifications", e.Message); }
        if (await window.X11ReportForTest() is { } x11)
        {
            // A window manager only for these checks: the input checks above assume none moves or focuses windows.
            using var manager = x11.WindowManager ? null : StartWindowManager();
            var managed = x11.WindowManager;
            for (var i = 0; i < 100 && manager is not null && !managed; i++) { await Task.Delay(50); managed = (await window.X11ReportForTest())?.WindowManager == true; }
            if (manager is not null) await Task.Delay(1000); // It takes over the open windows after announcing itself.
            try { await X11Checks(window, state, script, managed); }
            finally
            {
                // A window left open by a failed check would keep Run going, and the failure would never be reported.
                if (child is { } open && !open.Closed.IsCancellationRequested) await open.CloseAsync();
                manager?.Kill(); manager?.WaitForExit(5000);
            }
        }
        else
        {
            Skip("window position, topmost, flash and icon", "Wayland does not let apps place or mark windows");
            Skip("global hotkeys", "Wayland gives apps no key grabs");
        }
        Skip("message boxes, file dialogs and popup menus", "they wait for a person; see --manual");
        using (var tray = window.AddTrayIcon("Helix window tests"))
            if (tray.IsShown || tray.ShowNotification("Helix", "Nowhere to show this."))
                throw new InvalidOperationException("Linux has no tray icons, so none may report itself shown or notifying.");
        Skip("tray icons", "not available on Linux");
    }

    // Under X11 (Xvfb in scripts/linux/window-tests.sh) windows are placed, raised and marked through Xlib, and hotkeys are key
    // grabs. Keep-above and attention go through the window manager, which the script starts when openbox is installed.
    private static async Task X11Checks(DesktopWindow window, ProbeState state, Func<string, Task> script, bool windowManager)
    {
        Require(Desktop.WindowSystem == WindowSystem.X11, "Desktop.WindowSystem must say X11 when GDK runs on X11: " + Desktop.WindowSystem);
        window.SetBounds(new WindowBounds(130, 110, 760, 520));
        await Until(() => Near(window.Bounds, new(130, 110, 760, 520)), () => $"SetBounds under X11, bounds {window.Bounds}");
        window.Center();
        var area = (await window.X11ReportForTest())?.WorkArea ?? throw new InvalidOperationException("No monitor work area under X11.");
        await Until(() => Math.Abs(window.Bounds.X - (area.X + (area.Width - 760) / 2)) <= 2 && Math.Abs(window.Bounds.Y - (area.Y + (area.Height - 520) / 2)) <= 2,
            () => $"Center in the work area {area}, bounds {window.Bounds}");
        Pass("window position (X11)");

        // A placed window comes back where it was closed, with its frame, and shows the icon of WindowOptions.IconPath.
        File.WriteAllBytes(IconFile, TestIcon());
        var placed = await OpenChild(script, "placed");
        await Until(() => placed.Bounds.Width > 0, () => "The placed window's bounds");
        placed.SetBounds(new WindowBounds(210, 160, 460, 340));
        await Until(() => Near(placed.Bounds, new(210, 160, 460, 340)), () => $"SetBounds of a framed window, bounds {placed.Bounds}");
        var report = await placed.X11ReportForTest();
        var icons = report?.IconWidths ?? [];
        Require(icons.SequenceEqual([1, 2]), "WindowOptions.IconPath must set _NET_WM_ICON from the .ico's PNG and 32-bit images: "
            + (report is null ? "the window is not mapped" : "widths " + string.Join(",", icons)));
        await placed.CloseAsync();
        await placed.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        placed = await OpenChild(script, "placed");
        await Until(() => Near(placed.Bounds, new(210, 160, 460, 340)), () => $"Restored placement under X11, bounds {placed.Bounds}");
        Pass("placement with position and the window icon (X11)");

        if (windowManager)
        {
            window.Topmost = true;
            await Until(() => States(window).Contains("_NET_WM_STATE_ABOVE"), () => "Topmost must ask the window manager to keep the window above: " + string.Join(" ", States(window)));
            window.Topmost = false;
            await Until(() => !States(window).Contains("_NET_WM_STATE_ABOVE"), () => "Topmost = false must end keep-above.");
            // The placed window has the focus; the main window, behind it, asks for attention.
            window.Flash();
            await Until(() => States(window).Contains("_NET_WM_STATE_DEMANDS_ATTENTION"), () => "Flash must mark the window as demanding attention: " + string.Join(" ", States(window)));
            Pass("topmost and flash (X11 window manager)");
        }
        else Skip("topmost and flash", "no window manager on the X display; install openbox");
        await placed.CloseAsync();
        await placed.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        // A hotkey runs once per press, auto-repeat included; the same keys twice, or keys another X client holds, are refused.
        const string keys = "ctrl+alt+shift+k", taken = "ctrl+alt+shift+j";
        await script($"helix.invoke('linux-hotkey', {{keys: '{keys}'}})");
        Require(hotKeyError is null, "AddHotKey under X11: " + hotKeyError);
        TestX11.Press("k", hold: 1500); // Past the server's auto-repeat delay.
        await Until(() => Volatile.Read(ref hotKeyPresses) == 1, () => $"The hotkey must run its handler once per press, ran {hotKeyPresses} times");
        TestX11.Press("k");
        await Until(() => Volatile.Read(ref hotKeyPresses) == 2, () => $"A second press must run it again, ran {hotKeyPresses} times");
        await script($"helix.invoke('linux-hotkey', {{keys: '{keys}'}})");
        Require(hotKeyError?.Contains("already registered", StringComparison.Ordinal) == true, "Registering the same keys twice must fail: " + hotKeyError);
        await script($"helix.invoke('linux-hotkey-dispose', {{keys: '{keys}'}})");
        TestX11.Press("k");
        await Task.Delay(300);
        Require(Volatile.Read(ref hotKeyPresses) == 2, "A disposed hotkey must not run.");
        using (TestX11.Grab("j"))
        {
            await script($"helix.invoke('linux-hotkey', {{keys: '{taken}'}})");
            Require(hotKeyError?.Contains("already registered", StringComparison.Ordinal) == true, "Keys another X client grabbed must be refused: " + hotKeyError);
        }
        Pass("global hotkeys (X11)");

        // A real drag with the mouse: files dragged out of this page (on:dragstart, StartDragAsync) drop on another window's
        // page, whose on:drop handler gets their paths, as from a file manager.
        window.SetBounds(new WindowBounds(0, 0, 640, 560));
        var target = await OpenChild(script, "droptarget");
        target.SetBounds(new WindowBounds(680, 40, 420, 300));
        await Until(() => Near(window.Bounds, new(0, 0, 640, 560)) && Near(target.Bounds, new(680, 40, 420, 300)), () => $"windows side by side: {window.Bounds}, {target.Bounds}");
        var (sourceX, sourceY) = await Center(window, "dragsource");
        var (zoneX, zoneY) = await Center(target, "zone");
        state.DraggedOut = "";
        droppedPaths = null;
        TestX11.Move(sourceX, sourceY);
        await Task.Delay(200);
        TestX11.Button(true);
        for (var i = 1; i <= 6; i++) { TestX11.Move(sourceX + i * 4, sourceY); await Task.Delay(40); } // past the drag threshold: dragstart
        await Task.Delay(400); // the handler starts GTK's drag
        for (var i = 1; i <= 20; i++) { TestX11.Move(sourceX + (zoneX - sourceX) * i / 20, sourceY + (zoneY - sourceY) * i / 20); await Task.Delay(40); }
        for (var i = 0; i < 10; i++) { TestX11.Move(zoneX + i % 3, zoneY); await Task.Delay(40); } // hover, as a hand does
        TestX11.Button(false);
        await Until(() => droppedPaths is not null, () => $"The drop reached no handler (the drag ended with {state.DraggedOut}).");
        Require(droppedPaths!.Select(Path.GetFileName).SequenceEqual(["first.txt", "second file.txt"]) && droppedPaths!.All(File.Exists),
            "Dropped files must arrive with their paths: " + string.Join(" | ", droppedPaths!));
        await Until(() => state.DraggedOut == "Copy", () => "StartDragAsync must report the copy, reported " + state.DraggedOut);
        await target.CloseAsync();
        await target.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Pass("dragging files out and dropping them in with the mouse (X11)");

        static string[] States(DesktopWindow window) => window.X11ReportForTest().GetAwaiter().GetResult()?.States ?? [];
        // An element's centre in screen pixels: custom-frame windows have no frame, and the page fills them at zoom 1.
        static async Task<(int X, int Y)> Center(DesktopWindow window, string id)
        {
            var point = await window.ExecuteScriptAsync($"(() => {{ const e = document.getElementById('{id}'); e.scrollIntoView({{block: 'center'}}); const r = e.getBoundingClientRect(); return Math.round(r.left + r.width / 2) + ',' + Math.round(r.top + r.height / 2); }})()");
            var parts = point.Trim('"').Split(',');
            return (window.Bounds.X + int.Parse(parts[0]), window.Bounds.Y + int.Parse(parts[1]));
        }
    }
    private static Process? StartWindowManager()
    {
        // Its output goes nowhere: an unread pipe that fills would stop the window manager, and every X client with it.
        if (!File.Exists("/usr/bin/openbox")) return null;
        return Process.Start(new ProcessStartInfo("sh", ["-c", "exec /usr/bin/openbox --sm-disable > /dev/null 2>&1"]));
    }
    private static async Task<DesktopWindow> OpenChild(Func<string, Task> script, string kind)
    {
        child = null;
        await script($"helix.invoke('linux-open', {{kind: '{kind}'}})");
        for (var i = 0; i < 100 && child is null; i++) await Task.Delay(50);
        var opened = child ?? throw new InvalidOperationException($"The {kind} window did not open.");
        await opened.Ready.WaitAsync(TimeSpan.FromSeconds(20));
        // The page is ready before the window manager has mapped the window; until then bounds are the ones asked for.
        for (var i = 0; i < 100 && await opened.X11ReportForTest() is null; i++) await Task.Delay(50);
        return opened;
    }
    // An .ico with a 1-pixel PNG image and a 2-pixel 32-bit image (rows bottom first, then an empty AND mask).
    private static byte[] TestIcon()
    {
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");
        var dib = new byte[40 + 2 * 2 * 4 + 2 * 4];
        BitConverter.TryWriteBytes(dib.AsSpan(0), 40); BitConverter.TryWriteBytes(dib.AsSpan(4), 2); BitConverter.TryWriteBytes(dib.AsSpan(8), 4);
        BitConverter.TryWriteBytes(dib.AsSpan(12), (short)1); BitConverter.TryWriteBytes(dib.AsSpan(14), (short)32);
        for (var i = 0; i < 4; i++) BitConverter.TryWriteBytes(dib.AsSpan(40 + i * 4), 0xFF336699u);
        var file = new byte[6 + 2 * 16 + png.Length + dib.Length];
        BitConverter.TryWriteBytes(file.AsSpan(2), (short)1); BitConverter.TryWriteBytes(file.AsSpan(4), (short)2);
        var offset = 6 + 2 * 16;
        foreach (var (image, size, at) in new[] { (png, 1, 0), (dib, 2, 1) })
        {
            var entry = file.AsSpan(6 + at * 16);
            entry[0] = entry[1] = (byte)size;
            BitConverter.TryWriteBytes(entry[4..], (short)1); BitConverter.TryWriteBytes(entry[6..], (short)32);
            BitConverter.TryWriteBytes(entry[8..], image.Length); BitConverter.TryWriteBytes(entry[12..], offset);
            image.CopyTo(file, offset);
            offset += image.Length;
        }
        return file;
    }
    private static bool Near(WindowBounds a, WindowBounds b) =>
        Math.Abs(a.X - b.X) <= 2 && Math.Abs(a.Y - b.Y) <= 2 && Math.Abs(a.Width - b.Width) <= 2 && Math.Abs(a.Height - b.Height) <= 2;
    private static async Task Until(Func<bool> condition, Func<string> failure)
    {
        for (var i = 0; i < 100; i++) { if (condition()) return; await Task.Delay(50); }
        throw new InvalidOperationException(failure());
    }

    // Input and grabs from a second X client, as another app on the desktop.
    private static class TestX11
    {
        private static nint display;
        private static nint Display => display != 0 ? display : display = XOpenDisplay(null) is not 0 and var opened ? opened : throw new InvalidOperationException("No X display.");
        /// <summary>Presses Ctrl+Alt+Shift and the key; held for <paramref name="hold"/> milliseconds, the X server repeats it.</summary>
        internal static void Press(string key, int hold = 0)
        {
            string[] modifiers = ["Control_L", "Alt_L", "Shift_L"];
            foreach (var modifier in modifiers) Key(modifier, true);
            Key(key, true);
            XFlush(Display);
            if (hold > 0) Thread.Sleep(hold);
            Key(key, false);
            foreach (var modifier in modifiers) Key(modifier, false);
            XFlush(Display);
        }
        private static void Key(string name, bool down) => XTestFakeKeyEvent(Display, XKeysymToKeycode(Display, XStringToKeysym(name)), down ? 1 : 0, 0);
        internal static void Move(int x, int y) { XTestFakeMotionEvent(Display, -1, x, y, 0); XFlush(Display); }
        internal static void Button(bool down) { XTestFakeButtonEvent(Display, 1, down ? 1 : 0, 0); XFlush(Display); }
        /// <summary>Grabs Ctrl+Alt+Shift and the key on the root window, as another app would, until disposed.</summary>
        internal static IDisposable Grab(string key)
        {
            var code = XKeysymToKeycode(Display, XStringToKeysym(key));
            var root = XDefaultRootWindow(Display);
            XGrabKey(Display, code, 1 | 4 | 8, root, 0, 1, 1); // ShiftMask | ControlMask | Mod1Mask, GrabModeAsync
            XSync(Display, 0);
            return new Release(() => { XUngrabKey(Display, code, 1 | 4 | 8, root); XSync(Display, 0); });
        }
        private sealed class Release(Action release) : IDisposable { public void Dispose() => release(); }
        [DllImport("libX11.so.6")] private static extern nint XOpenDisplay([MarshalAs(UnmanagedType.LPUTF8Str)] string? name);
        [DllImport("libX11.so.6")] private static extern int XFlush(nint display);
        [DllImport("libX11.so.6")] private static extern int XSync(nint display, int discard);
        [DllImport("libX11.so.6")] private static extern nuint XStringToKeysym([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport("libX11.so.6")] private static extern byte XKeysymToKeycode(nint display, nuint keysym);
        [DllImport("libX11.so.6")] private static extern nuint XDefaultRootWindow(nint display);
        [DllImport("libX11.so.6")] private static extern int XGrabKey(nint display, int keycode, uint modifiers, nuint window, int ownerEvents, int pointerMode, int keyboardMode);
        [DllImport("libX11.so.6")] private static extern int XUngrabKey(nint display, int keycode, uint modifiers, nuint window);
        [DllImport("libXtst.so.6")] private static extern int XTestFakeKeyEvent(nint display, uint keycode, int isPress, nuint delay);
        [DllImport("libXtst.so.6")] private static extern int XTestFakeMotionEvent(nint display, int screen, int x, int y, nuint delay);
        [DllImport("libXtst.so.6")] private static extern int XTestFakeButtonEvent(nint display, uint button, int isPress, nuint delay);
    }

    private static void Pass(string check) => passed.Add(check);
    private static void Skip(string check, string reason)
    {
        skipped.Add(check);
        Console.WriteLine($"SKIP: {check} ({reason})");
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
