using System.Diagnostics;

namespace Helix.WindowTests;

// The Cocoa host's window and desktop features, where Windows has DesktopChecks, MenuBarChecks, PrintChecks and the rest. What
// AppKit shows (levels, the Dock badge, the status item, the menu bar) is read back from AppKit. Features that wait for a person
// (message boxes, file dialogs, popup menus) or need Accessibility access to post input (global hotkey presses) report SKIP.
internal static class MacChecks
{
    private static readonly List<string> passed = [], skipped = [];
    private static readonly List<string> forwarded = [];
    private static DesktopWindow? child;
    internal static string Summary => string.Join(", ", passed) + (skipped.Count == 0 ? "" : ". Skipped: " + string.Join(", ", skipped));

    internal static void Register(DesktopWindow window, ProbeState state)
    {
        window.SecondInstance += args => { lock (forwarded) forwarded.AddRange(args); };
        // Child windows open on the UI thread, inside an action.
        window.On("mac-open", e =>
        {
            var kind = e["kind"];
            child = new DesktopWindow(new WindowOptions
            {
                Title = "Helix " + kind, AppId = DesktopChecks.AppId, Width = 420, Height = 300, SystemFrame = kind is "framed" or "placed",
                PlacementKey = kind == "placed" ? "mac-placement" : null, BackgroundColor = 0xFF203040,
            }, () => Task.FromResult("<!doctype html><html><body style='background:#203040;color:white;margin:0'>"
                + (kind == "titlebar" ? "<header id=bar style='height:52px;app-region:drag;-webkit-app-region:drag;padding-left:var(--window-controls-left)'><span id=brand>Title</span></header>" : "")
                + "<p id=kind>" + kind + "</p></body></html>"));
            if (kind == "framed") child.Menu = [new("file", "&File") { Items = [new("open", "&Open") { Shortcut = "ctrl+o" }, MenuItem.Separator, new("quit", "&Quit")] }];
            if (kind == "modal") _ = child.ShowDialogAsync(window);
            else if (kind is "top" or "placed") child.Open();
            else child.Open(window);
        });
    }

    internal static async Task Run(DesktopWindow window, ProbeState state, Func<string, Task> script, Func<string, string, Task> expect, Func<string, string, Task> waitFor)
    {
        // The page runs on the app origin, a secure context, with the browser settings Windows has.
        await expect("location.href", "\"helix://app/index.html\"");
        await expect("window.isSecureContext", "true");
        var settings = await window.ReadSettingsAsync();
        Require(!settings.Autofill && !settings.PasswordSaving && settings.ContextMenus && settings.DevTools, "browser settings: " + settings);
        Require(await window.ReadWebBackgroundAsync() == 0xFFFFFFFF, "The web view's background must be the window's background colour.");
        Require(Desktop.WindowSystem == WindowSystem.MacOS, "Desktop.WindowSystem must say MacOS: " + Desktop.WindowSystem);
        Pass("app origin and browser settings");

        // Title, zoom, bounds in top-left screen coordinates, centring in the visible frame, and the window states.
        window.Title = "Helix window tests (renamed)";
        await Until(async () => (await Report(window)).Title == "Helix window tests (renamed)", async () => "NSWindow title: " + (await Report(window)).Title);
        // Zoom scales CSS pixels, so the page gets narrower; macOS 15's WebKit leaves devicePixelRatio as it was.
        var width = await window.ExecuteScriptAsync("innerWidth");
        window.Zoom = 1.25;
        await waitFor($"Math.abs(innerWidth * 1.25 - {width}) <= 2", "true");
        window.Zoom = 1;
        await waitFor($"innerWidth === {width}", "true");
        window.SetBounds(new WindowBounds(130, 110, 760, 520));
        await Until(() => Task.FromResult(Near(window.Bounds, new(130, 110, 760, 520))), () => Task.FromResult($"SetBounds, bounds {window.Bounds}"));
        window.Center();
        var area = (await Report(window)).WorkArea;
        await Until(() => Task.FromResult(Math.Abs(window.Bounds.X - (area.X + (area.Width - 760) / 2)) <= 2 && Math.Abs(window.Bounds.Y - (area.Y + (area.Height - 520) / 2)) <= 2),
            () => Task.FromResult($"Center in the visible frame {area}, bounds {window.Bounds}"));
        window.Minimize();
        await Until(() => Task.FromResult(window.State == WindowState.Minimized), () => Task.FromResult("Minimize, state " + window.State));
        window.Restore();
        await Until(() => Task.FromResult(window.State == WindowState.Normal && window.IsVisible), () => Task.FromResult("Restore after Minimize, state " + window.State));
        window.Maximize();
        await Until(() => Task.FromResult(window.State == WindowState.Maximized), () => Task.FromResult("Maximize, state " + window.State));
        window.Restore();
        await Until(() => Task.FromResult(window.State == WindowState.Normal), () => Task.FromResult("Restore after Maximize, state " + window.State));
        Pass("title, zoom, bounds, centring and window states");

        // Topmost is the floating window level; the badge is the Dock tile's; the tray icon is a status item.
        window.Topmost = true;
        await Until(async () => (await Report(window)).Level == 3, async () => "Topmost must float the window, level " + (await Report(window)).Level);
        window.Topmost = false;
        await Until(async () => (await Report(window)).Level == 0, async () => "Topmost = false must return to the normal level, level " + (await Report(window)).Level);
        window.Flash();
        window.SetBadge(7);
        await Until(async () => (await Report(window)).Badge == "7", async () => "SetBadge must label the Dock tile: '" + (await Report(window)).Badge + "'");
        window.SetBadge(null);
        await Until(async () => (await Report(window)).Badge == "", async () => "SetBadge(null) must clear the Dock tile: '" + (await Report(window)).Badge + "'");
        window.SetProgress(0.5);
        window.SetProgress(null);
        var tray = window.AddTrayIcon("Helix window tests");
        tray.Menu = [new("show", "Show"), MenuItem.Separator, new("exit", "Exit")];
        await Until(async () => (await Report(window)).StatusItem, () => Task.FromResult("AddTrayIcon must add a status item."));
        if (!tray.IsShown) throw new InvalidOperationException("The status item must count as a shown tray icon.");
        tray.Dispose();
        await Until(async () => !(await Report(window)).StatusItem, () => Task.FromResult("Disposing the tray icon must remove its status item."));
        Pass("topmost, flash, Dock badge and progress, tray icon");

        // Owned, modal, top-level and system-frame windows; the framed one's menu takes the menu bar while it is key.
        foreach (var kind in new[] { "owned", "modal", "top", "framed" })
        {
            var current = await OpenChild(script, kind);
            Require(await current.ExecuteScriptAsync("document.getElementById('kind').textContent") == "\"" + kind + "\"", $"The {kind} window shows its page.");
            if (kind == "framed")
            {
                await Until(async () => (await Report(current)).MenuBar is [_, "File", ..], async () => "The key window's menu must fill the menu bar: " + string.Join("|", (await Report(current)).MenuBar));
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

        // A custom frame keeps macOS's window buttons, centred on the page's title bar (its top drag area, 52 pixels high here),
        // and tells the page the room they take. Pages learn the platform, and KeyLabel writes ctrl as ⌘.
        await expect("document.documentElement.dataset.platform", "\"macos\"");
        Require(Desktop.KeyLabel("ctrl+s") == "⌘S", "KeyLabel on macOS: " + Desktop.KeyLabel("ctrl+s"));
        var titled = await OpenChild(script, "titlebar");
        (bool Visible, double Middle, double Left) buttons = default;
        await Until(async () => (buttons = (await titled.MacButtonsForTest()).GetValueOrDefault()) is { Visible: true } && Math.Abs(buttons.Middle - 26) <= 1.5,
            () => Task.FromResult($"The window buttons must show, centred on the 52-pixel title bar: visible {buttons.Visible}, middle {buttons.Middle}"));
        string inset = "";
        await Until(async () => (inset = await titled.ExecuteScriptAsync("document.getElementById('brand').getBoundingClientRect().left")) is var left
            && double.TryParse(left, System.Globalization.CultureInfo.InvariantCulture, out var x) && x > buttons.Left + 50,
            () => Task.FromResult($"--window-controls-left must leave the buttons room: the title starts at {inset}, the close button at {buttons.Left}"));
        await titled.CloseAsync();
        await titled.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Pass("window buttons on the page's title bar, --window-controls-left and data-platform");

        // A placed window comes back where it was closed.
        var placed = await OpenChild(script, "placed");
        placed.SetBounds(new WindowBounds(210, 160, 460, 340));
        await Until(() => Task.FromResult(Near(placed.Bounds, new(210, 160, 460, 340))), () => Task.FromResult($"SetBounds of a framed window, bounds {placed.Bounds}"));
        await placed.CloseAsync();
        await placed.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        placed = await OpenChild(script, "placed");
        await Until(() => Task.FromResult(Near(placed.Bounds, new(210, 160, 460, 340))), () => Task.FromResult($"Restored placement, bounds {placed.Bounds}"));
        await placed.CloseAsync();
        await placed.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Pass("placement");

        // Global hotkeys are Carbon hotkeys: the same keys twice are refused, and a disposed one can be registered again.
        await window.InvokeAsync(() =>
        {
            using (window.AddHotKey("ctrl+alt+shift+k", () => { }))
            {
                try { window.AddHotKey("ctrl+alt+shift+k", () => { }).Dispose(); throw new InvalidOperationException("Registering the same keys twice must fail."); }
                catch (InvalidOperationException e) when (e.Message.Contains("already registered", StringComparison.Ordinal)) { }
            }
            window.AddHotKey("ctrl+alt+shift+k", () => { }).Dispose();
        });
        Pass("global hotkey registration");
        Skip("global hotkey presses", "posting key events to other apps needs Accessibility access");

        // The clipboard, read back through NSPasteboard: text, HTML with its plain text, files and a PNG image.
        Clipboard.SetText("Größe ✓");
        Require(Clipboard.GetText() == "Größe ✓", "Clipboard text round trip: " + Clipboard.GetText());
        Clipboard.SetHtml("<b>bold</b>", "bold");
        Require(Clipboard.GetHtml()?.Contains("<b>bold</b>") == true && Clipboard.GetText() == "bold", "Clipboard HTML round trip: " + Clipboard.GetHtml());
        var file = Path.Combine(Path.GetTempPath(), "helix clipboard.txt");
        File.WriteAllText(file, "x");
        Clipboard.SetFiles(file);
        Require(Clipboard.GetFiles() is [var copied] && Path.GetFullPath(copied) == Path.GetFullPath(file), "Clipboard file round trip: " + string.Join("|", Clipboard.GetFiles() ?? []));
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");
        Clipboard.SetImage(png);
        Require(Clipboard.GetImage() is { Length: > 8 } image && image[1] == 'P', "Clipboard image round trip.");
        Pass("clipboard text, HTML, files and images");

        // PDF output through the print system's save job.
        var pdf = Path.Combine(Path.GetTempPath(), "helix-mac-checks.pdf");
        await window.PrintToPdfAsync(pdf, new() { Landscape = true });
        Require(File.Exists(pdf) && File.ReadAllBytes(pdf).AsSpan(0, 4).SequenceEqual("%PDF"u8), "PrintToPdfAsync must write a PDF.");
        File.Delete(pdf);
        Pass("PDF output");

        // A later launch forwards its arguments over the instance message port.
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

        // Start at sign-in: a launch agent in the user's Library, here under a temporary home.
        var home = Environment.GetEnvironmentVariable("HOME");
        var temp = Directory.CreateTempSubdirectory("helix-home").FullName;
        try
        {
            Environment.SetEnvironmentVariable("HOME", temp);
            Startup.Enable("--minimized");
            var agents = Directory.GetFiles(Path.Combine(temp, "Library", "LaunchAgents"), "local.helix.*.plist");
            Require(Startup.Enabled && agents is [var agent] && File.ReadAllText(agent).Contains("--minimized"), "Startup.Enable must write a launch agent.");
            Startup.Enabled = false;
            Require(!Startup.Enabled && Directory.GetFiles(Path.Combine(temp, "Library", "LaunchAgents")).Length == 0, "Turning startup off must remove the agent.");
            Pass("start at sign-in");
        }
        finally
        {
            Environment.SetEnvironmentVariable("HOME", home);
            Directory.Delete(temp, recursive: true);
        }

        // Desktop services.
        Require(SystemTheme.Current.AccentColor.Length == 7, "The theme must read.");
        _ = Desktop.OnBattery;
        Require(Desktop.IdleTime >= TimeSpan.Zero, "Idle time must read.");
        using (Desktop.PreventSleep("Helix window tests")) { }
        Pass("theme, battery, idle time and the sleep inhibitor");
        var (suspend, session) = window.PowerRegistrations;
        Require(suspend && session, "Power and session notifications must be observed.");
        Pass("power events");
        try { window.ShowNotification(new("Helix", "macOS window tests") { Tag = "mac" }); window.RemoveNotification("mac"); Pass("notifications"); }
        catch (InvalidOperationException e) { Skip("notifications", e.Message); }
        Skip("message boxes, file dialogs and popup menus", "they wait for a person; see --manual");
        Skip("dragging files out with the mouse", "posting mouse events needs Accessibility access");
    }

    private static Task<(string Title, long Level, string Badge, bool StatusItem, string[] MenuBar, WindowBounds WorkArea)> Report(DesktopWindow window) =>
        window.MacReportForTest().ContinueWith(t => t.Result ?? throw new InvalidOperationException("No AppKit window."), TaskScheduler.Default);
    private static async Task<DesktopWindow> OpenChild(Func<string, Task> script, string kind)
    {
        child = null;
        await script($"helix.invoke('mac-open', {{kind: '{kind}'}})");
        for (var i = 0; i < 100 && child is null; i++) await Task.Delay(50);
        var opened = child ?? throw new InvalidOperationException($"The {kind} window did not open.");
        await opened.Ready.WaitAsync(TimeSpan.FromSeconds(20));
        return opened;
    }
    private static async Task Until(Func<Task<bool>> condition, Func<Task<string>> failure)
    {
        for (var i = 0; i < 400; i++) { if (await condition()) return; await Task.Delay(50); }
        throw new InvalidOperationException(await failure());
    }
    private static bool Near(WindowBounds a, WindowBounds b) => Math.Abs(a.X - b.X) <= 2 && Math.Abs(a.Y - b.Y) <= 2 && Math.Abs(a.Width - b.Width) <= 2 && Math.Abs(a.Height - b.Height) <= 2;
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Pass(string what) => passed.Add(what);
    private static void Skip(string what, string why) => skipped.Add($"{what} ({why})");
}
