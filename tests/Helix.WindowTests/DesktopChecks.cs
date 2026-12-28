using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// Drives window control, secondary windows, dialogs, menus, tray, single instance, theme and clipboard in real windows.
internal static class DesktopChecks
{
    // HELIX_TEST_APPID lets a test run beside an open manual session, which holds the default single-instance claim.
    internal static readonly string AppId = Environment.GetEnvironmentVariable("HELIX_TEST_APPID") ?? "Helix.WindowTests";
    private const string WindowClass = "Helix.WebView2.Window.CSharp";
    private static readonly List<string> forwarded = [];
    internal const string Scheme = "helix-window-tests";

    internal static void Register(DesktopWindow window)
    {
        window.SecondInstance += args => { lock (forwarded) forwarded.AddRange(args); };
        // Secondary windows must be opened on the owner's UI thread, so the test asks the page to invoke these.
        window.On("open-child", _ => NewChild("Helix child", "probe").Open(window));
        window.On("open-top", _ => NewTopLevel().Open());
        // Registered on the UI thread, so a conflict throws where AddHotKey is called.
        if (OperatingSystem.IsLinux()) return; // The rest are Windows checks.
        window.On("hotkey-add", _ => hotKey = window.AddHotKey(HotKeys, () => Interlocked.Increment(ref hotKeyPresses)));
        window.On("hotkey-conflict", _ =>
        {
            try { children["Helix second"].AddHotKey(HotKeys, () => { }); hotKeyConflict = "registered twice"; }
            catch (InvalidOperationException e) { hotKeyConflict = e.Message; }
            children["Helix second"].AddHotKey(SecondHotKeys, () => { }); // Left registered: closing the window must free it.
        });
        window.On("hotkey-dispose", _ => hotKey?.Dispose());
        window.On("open-dialog", e => { _ = NewChild("Helix dialog", null).ShowDialogAsync(window); });
        // Without debug mode, as shipped: only text fields get a context menu.
        window.On("open-menus", _ =>
        {
            var child = new DesktopWindow(new WindowOptions { Title = "Helix menus", AppId = AppId, Width = 420, Height = 300 },
                () => Task.FromResult("<!doctype html><html><body><input id=\"field\" value=\"some text\"><p id=\"plain\" style=\"font-size:40px\">plain text</p></body></html>"));
            children["Helix menus"] = child;
            child.Open(window);
        });
        // The system frame: a drag area in the page must not turn into a caption.
        window.On("open-framed", _ =>
        {
            var child = new DesktopWindow(new WindowOptions { Title = "Helix framed", AppId = AppId, Width = 420, Height = 300, SystemFrame = true },
                () => Task.FromResult("<!doctype html><html><body style=\"margin:0\"><header style=\"height:60px;app-region:drag;-webkit-app-region:drag\">drag</header></body></html>"));
            children["Helix framed"] = child;
            child.Open(window);
        });
        window.On("open-backdrop", _ =>
        {
            var child = new DesktopWindow(new WindowOptions { Title = "Helix backdrop", AppId = AppId, Width = 420, Height = 300, BackgroundColor = BackdropFallback, Backdrop = WindowBackdrop.Mica },
                () => Task.FromResult("<!doctype html><html style=\"background:transparent\"><body style=\"background:transparent\"><h1>backdrop</h1></body></html>"));
            children["Helix backdrop"] = child;
            child.Open(window);
        });
    }
    private const uint BackdropFallback = 0xFF336699;
    private static DesktopWindow NewChild(string title, string? placement)
    {
        var child = new DesktopWindow(new WindowOptions { Title = title, AppId = AppId, Width = 420, Height = 300, PlacementKey = placement },
            () => Task.FromResult($"<!doctype html><html><body><h1 id=\"child\">{title}</h1></body></html>"));
        children[title] = child;
        return child;
    }
    private static readonly Dictionary<string, DesktopWindow> children = [];
    // No app uses F13-F24, so injecting these cannot disturb whatever has the focus.
    private const string HotKeys = "ctrl+alt+shift+F22", SecondHotKeys = "ctrl+alt+shift+F23";
    private const uint HotKeyModifiers = 0x7, F22 = 0x85, F23 = 0x86;
    private static HotKey? hotKey;
    private static int hotKeyPresses;
    private static string? hotKeyConflict;
    // Whether another app (this test process) could register the combination now. Registers and unregisters on one thread.
    private static bool HotKeyFree(uint key)
    {
        if (RegisterHotKey(0, 0x7A11, HotKeyModifiers, key) == 0) return false;
        UnregisterHotKey(0, 0x7A11);
        return true;
    }
    // A top-level window whose action awaits before it renders, and which takes over later launches once the main window closes.
    private static readonly List<string> secondForwarded = [];
    private static string later = "";
    private static readonly List<string> secondEnding = [];
    private static bool refuseClose;
    private static DesktopWindow NewTopLevel()
    {
        var second = new DesktopWindow(new WindowOptions { Title = "Helix second", AppId = AppId, Width = 420, Height = 300, Debug = true },
            () => Task.FromResult($"<!doctype html><html><body><h1 id=\"later\">{later}</h1></body></html>"));
        second.On("later", async (e, token) => { await Task.Delay(100, token); later = "done after await"; });
        second.SecondInstance += args => { lock (secondForwarded) secondForwarded.AddRange(args); };
        second.SessionEnding += reason => { lock (secondEnding) secondEnding.Add("ending " + reason); };
        second.Closing += e => { lock (secondEnding) secondEnding.Add("closing"); e.Cancel = refuseClose; };
        children["Helix second"] = second;
        return second;
    }
    /// <summary>The top-level window left open by <see cref="RunLast"/>, if a check failed while it was open.</summary>
    internal static void CloseSecond() { refuseClose = false; if (children.TryGetValue("Helix second", out var second) && !second.Completion.IsCompleted) _ = second.CloseAsync(); }
    internal static DesktopWindow? Second => children.GetValueOrDefault("Helix second");

    /// <summary>Closes the main window first: the second top-level window keeps running, with async work, and takes over
    /// later launches. Run returns only after it closes too.</summary>
    internal static async Task RunLast(DesktopWindow window, Func<string, Task> script, Func<bool> runReturned)
    {
        var step = "Main window closes first";
        try
        {
            await script("helix.invoke('open-top')");
            var second = await UntilValue(() => Find("Helix second"), "Second top-level window");
            var top = children["Helix second"];
            await top.Ready.WaitAsync(TimeSpan.FromSeconds(20));
            await window.CloseAsync();
            await window.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(300);
            if (runReturned() || top.Closed.IsCancellationRequested || IsWindow(second) == 0)
                throw new InvalidOperationException("Closing the main window ended the app while another top-level window was open.");

            step = "An action awaits and renders after the main window closed";
            await top.ExecuteScriptAsync("helix.invoke('later')");
            await WaitFor(top, "document.getElementById('later').textContent", "\"done after await\"");

            step = "A second launch reaches the remaining top-level window";
            using (var launch = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--forward to second") { UseShellExecute = false })!)
            {
                if (!launch.WaitForExit(15000) || launch.ExitCode != 0) throw new InvalidOperationException("The second instance did not forward and exit.");
            }
            await Until(() => { lock (secondForwarded) return string.Join(" ", secondForwarded) == "to second"; }, "Arguments forwarded to the remaining window");

            // Sent, as Windows sends them, so the loop must wake up by itself to end.
            step = "Logoff closes the last top-level window although Closing cancels, and Run returns";
            lock (secondEnding) secondEnding.Clear(); // An earlier second window closed normally.
            refuseClose = true;
            if (SendMessage(second, 0x11, 0, unchecked((nint)0x80000000)) != 1) // WM_QUERYENDSESSION, ENDSESSION_LOGOFF
                throw new InvalidOperationException("The window refused to let the session end.");
            if (top.Closed.IsCancellationRequested) throw new InvalidOperationException("The window closed before the session ended.");
            SendMessage(second, 0x16, 1, unchecked((nint)0x80000000)); // WM_ENDSESSION
            await top.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            lock (secondEnding) if (string.Join(",", secondEnding) != "ending Logoff,closing") throw new InvalidOperationException("Expected SessionEnding, then Closing, got " + string.Join(",", secondEnding) + ".");
            if (IsWindow(second) != 0) throw new InvalidOperationException("The window was not destroyed.");
            for (var i = 0; i < 100 && !runReturned(); i++) await Task.Delay(50);
            if (!runReturned()) throw new InvalidOperationException("Run did not return after logoff closed the last window.");
        }
        catch (Exception e) { throw new InvalidOperationException($"Desktop step '{step}': {e.Message}", e); }
    }

    internal static async Task Run(DesktopWindow window, Func<string, Task> script, Func<string, string, Task> expect)
    {
        var step = "start";
        try { await Steps(window, script, expect, name => step = name); }
        catch (Exception e) { throw new InvalidOperationException($"Desktop step '{step}': {e.Message}", e); }
    }
    private static async Task Steps(DesktopWindow window, Func<string, Task> script, Func<string, string, Task> expect, Action<string> step)
    {
        var main = Find(window.Title);

        // Accessibility: UI Automation (screen readers) can reach the page's controls by their accessible names.
        step("Accessibility");
        string? named = null;
        for (var attempt = 0; attempt < 30 && named is null; attempt++) // Chromium builds the tree on the first query, asynchronously.
        {
            named = await Task.Run(() => Automation.FindByName(main, "bubble"));
            if (named is null) await Task.Delay(100);
        }
        if (named != "bubble") throw new InvalidOperationException($"UI Automation did not find the page's 'bubble' button (found {named ?? "nothing"}).");
        if (await Task.Run(() => Automation.FindByName(main, "no such control 7f3a")) is { } phantom) throw new InvalidOperationException("UI Automation matched a name that is not on the page: " + phantom);
        await script("document.getElementById('bubble').setAttribute('aria-label', 'renamed for automation')");
        string? renamed = null;
        for (var attempt = 0; attempt < 30 && renamed is null; attempt++) // The accessibility tree updates asynchronously.
        {
            renamed = await Task.Run(() => Automation.FindByName(main, "renamed for automation"));
            if (renamed is null) await Task.Delay(100);
        }
        if (renamed != "renamed for automation") throw new InvalidOperationException("UI Automation does not follow the page's accessible names.");
        await script("document.getElementById('bubble').removeAttribute('aria-label')");

        // Touch: a tap reaches the page as touch input, and a touch drag scrolls (panning), instead of acting as a mouse.
        step("Touch");
        if (!InputDesktop.Skip("touch tap and pan, pen"))
        {
        NativeInput.TakeForeground(main);
        window.Topmost = true; // Injected touches go to whatever window is on top at that point.
        try
        {
            await Task.Delay(200);
            await script("window.touchTypes = []; document.getElementById('press').addEventListener('pointerdown', e => window.touchTypes.push(e.pointerType))");
            var ratio = double.Parse(await window.ExecuteScriptAsync("devicePixelRatio"), System.Globalization.CultureInfo.InvariantCulture);
            var press = await Center(window, "press");
            var tap = TouchInjection.ToScreen(main, press.X, press.Y, ratio);
            await TouchInjection.GestureAsync(tap, tap);
            await expect("window.touchTypes.join()", "\"touch\"");
            var (X, Y) = await Center(window, "scroller");
            var before = double.Parse(await window.ExecuteScriptAsync("document.getElementById('scroller').scrollTop"), System.Globalization.CultureInfo.InvariantCulture);
            var points = Enumerable.Range(0, 12).Select(i => TouchInjection.ToScreen(main, X, Y + 70 - i * 12, ratio)).ToArray();
            await TouchInjection.GestureAsync(points);
            await Task.Delay(300);
            var after = double.Parse(await window.ExecuteScriptAsync("document.getElementById('scroller').scrollTop"), System.Globalization.CultureInfo.InvariantCulture);
            if (after - before < 60) throw new InvalidOperationException($"A touch drag did not scroll the list ({before} -> {after}).");
            // Pen last: Windows ignores touch for a moment after pen input (palm rejection), so a pen first would stall the drag.
            await script("window.pressures = []; document.getElementById('press').addEventListener('pointerdown', e => window.pressures.push(e.pressure))");
            press = await Center(window, "press");
            tap = TouchInjection.ToScreen(main, press.X, press.Y, ratio);
            await TouchInjection.GestureAsync(pen: true, tap, tap);
            await expect("window.touchTypes.join() + '|' + (window.pressures[0] > 0.3 && window.pressures[0] < 0.7)", "\"touch,pen|true\"");
        }
        finally { window.Topmost = false; }
        }

        // Title, bounds, state, topmost, visibility.
        step("Title, bounds, state, topmost, visibility");
        window.Title = "Helix window tests renamed";
        await Until(() => Find("Helix window tests renamed") == main, "Title change");
        window.SetBounds(new WindowBounds(120, 110, 820, 560));
        await Until(() => Near(window.Bounds, new WindowBounds(120, 110, 820, 560)), $"SetBounds, was {window.Bounds}");
        window.Maximize();
        await Until(() => window.State == WindowState.Maximized, "Maximize");
        window.Restore();
        await Until(() => window.State == WindowState.Normal && Near(window.Bounds, new WindowBounds(120, 110, 820, 560)), "Restore");
        if (InputDesktop.IsCurrent) NativeInput.TakeForeground(main); // Raising a background window is ignored while another app is in use.
        window.Topmost = true;
        await Until(() => (GetWindowLongPtr(main, -20) & 8) != 0, "Topmost");
        window.Topmost = false;
        await Until(() => (GetWindowLongPtr(main, -20) & 8) == 0, "Not topmost");
        window.Hide();
        await Until(() => !window.IsVisible, "Hide");
        window.Show();
        await Until(() => window.IsVisible, "Show");
        window.SetProgress(0.4);
        window.SetProgress(null);

        // Zoom scales the page: devicePixelRatio grows, the layout viewport shrinks, and the client-size variables follow.
        // It stays across a reload.
        step("Zoom");
        var unzoomed = double.Parse(await window.ExecuteScriptAsync("devicePixelRatio"), System.Globalization.CultureInfo.InvariantCulture);
        string RatioIs(double zoom) => FormattableString.Invariant($"Math.abs(devicePixelRatio / {unzoomed} - {zoom}) < 0.01");
        const string clientVariableFollows = "Math.abs(parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--window-client-width')) - innerWidth) < 1";
        window.Zoom = 1.5;
        await WaitFor(window, RatioIs(1.5), "true");
        await WaitFor(window, clientVariableFollows, "true");
        await script("location.reload()");
        await Task.Delay(500);
        await WaitFor(window, RatioIs(1.5) + " && !!document.getElementById('bubble')", "true");
        window.Zoom = 1;
        await WaitFor(window, RatioIs(1), "true");
        await WaitFor(window, clientVariableFollows, "true");
        try { window.Zoom = 6; throw new InvalidOperationException("A zoom above 5 was accepted."); }
        catch (ArgumentOutOfRangeException) { }

        // Windows cannot read an overlay back, so these check that the taskbar accepted each call, and that a badge, not a
        // cleared one, is applied again when Explorer recreates the button or the window's scaling changes.
        step("The taskbar accepts badges and gets them again when it recreates the button or the scaling changes");
        if (!InputDesktop.Skip("taskbar badges", "a hidden desktop has no taskbar"))
        {
        var taskbarButtonCreated = RegisterWindowMessage("TaskbarButtonCreated");
        window.SetBadge(3);
        await Until(() => Volatile.Read(ref window.BadgesApplied) == 1, "Number badge applied");
        PostMessage(main, taskbarButtonCreated, 0, 0);
        await Until(() => Volatile.Read(ref window.BadgesApplied) == 2, "Number badge applied again for a new taskbar button");
        window.SetBadge(WriteIcon(Path.Combine(AppContext.BaseDirectory, "badge.ico")), "Sync failed");
        await Until(() => Volatile.Read(ref window.BadgesApplied) == 3, "Icon badge applied");
        PostMessage(main, taskbarButtonCreated, 0, 0);
        await Until(() => Volatile.Read(ref window.BadgesApplied) == 4, "Icon badge applied again for a new taskbar button");
        ChangeScale(main);
        await Until(() => Volatile.Read(ref window.BadgesApplied) == 5, "Icon badge applied again for a new scale");
        window.SetBadge(3);
        await Until(() => Volatile.Read(ref window.BadgesApplied) == 6, "Number badge applied instead of the icon");
        ChangeScale(main);
        await Until(() => Volatile.Read(ref window.BadgesApplied) == 7, "Number badge applied again for a new scale");
        window.SetBadge(null);
        await Until(() => Volatile.Read(ref window.BadgesApplied) == 8, "Badge cleared");
        PostMessage(main, taskbarButtonCreated, 0, 0);
        ChangeScale(main);
        await Task.Delay(300);
        if (Volatile.Read(ref window.BadgesApplied) != 8) throw new InvalidOperationException("A cleared badge was applied again.");
        }
        try { window.SetBadge("missing.ico", "Missing"); throw new InvalidOperationException("A missing badge icon was accepted."); }
        catch (FileNotFoundException) { }

        // Closing can be cancelled.
        step("Closing can be cancelled");
        var closeRequests = 0;
        void Keep(WindowClosingEventArgs e) { closeRequests++; e.Cancel = true; }
        window.Closing += Keep;
        _ = window.CloseAsync();
        await Until(() => closeRequests == 1, "Closing raised");
        await Task.Delay(300);
        if (window.Closed.IsCancellationRequested || !window.IsVisible) throw new InvalidOperationException("Cancelled close still closed the window.");
        window.Closing -= Keep;

        // Theme reaches the page.
        step("Theme reaches the page");
        var theme = SystemTheme.Current;
        await expect("document.documentElement.dataset.systemTheme + '|' + getComputedStyle(document.documentElement).getPropertyValue('--system-accent').trim()",
            $"\"{theme.Name}|{theme.AccentColor}\"");
        // The platform too, and only macOS reports room for window buttons; ctrl reads as the menus write it.
        await expect("document.documentElement.dataset.platform + '|' + getComputedStyle(document.documentElement).getPropertyValue('--window-controls-left').trim()", "\"windows|\"");
        if (Desktop.KeyLabel("ctrl+shift+p") != "Ctrl+Shift+P") throw new InvalidOperationException("KeyLabel: " + Desktop.KeyLabel("ctrl+shift+p"));
        await ThemeCheck.RunAsync(window, (expression, expected) => WaitFor(window, expression, expected)); // Only with HELIX_TEST_THEME=1.

        // A secondary window renders its own page, stays owned, and closes on its own; its placement is saved and restored.
        step("A secondary window renders its own page, stays owned, and closes on its own; its placement is saved and restored");
        await script("helix.invoke('open-child')");
        var child = await UntilValue(() => Find("Helix child"), "Child window");
        await children["Helix child"].Ready.WaitAsync(TimeSpan.FromSeconds(20));
        if (GetWindow(child, 4) != main) throw new InvalidOperationException("The child window is not owned by the main window.");
        if (await children["Helix child"].ExecuteScriptAsync("document.getElementById('child').textContent") != "\"Helix child\"")
            throw new InvalidOperationException("The child window did not render its page.");
        try { children["Helix child"].SetBadge(1); throw new InvalidOperationException("An owned window accepted a taskbar badge."); }
        catch (InvalidOperationException e) when (e.Message.Contains("no taskbar button", StringComparison.Ordinal)) { }
        children["Helix child"].SetBounds(new WindowBounds(200, 180, 500, 350));
        await Until(() => Near(children["Helix child"].Bounds, new WindowBounds(200, 180, 500, 350)), "Child bounds");
        await children["Helix child"].CloseAsync();
        await children["Helix child"].Completion.WaitAsync(TimeSpan.FromSeconds(10));
        if (window.Closed.IsCancellationRequested) throw new InvalidOperationException("Closing the child closed the owner.");
        await script("helix.invoke('open-child')");
        await Until(() => Find("Helix child") != 0, "Child window reopened");
        await children["Helix child"].Ready.WaitAsync(TimeSpan.FromSeconds(20));
        if (!Near(children["Helix child"].Bounds, new WindowBounds(200, 180, 500, 350)))
            throw new InvalidOperationException($"Placement was not restored: {children["Helix child"].Bounds}");
        await children["Helix child"].CloseAsync();
        await children["Helix child"].Completion.WaitAsync(TimeSpan.FromSeconds(10));

        // A top-level window has no owner and its own taskbar button, and closing it leaves the main window open.
        step("A top-level window has no owner and its own taskbar button");
        await script("helix.invoke('open-top')");
        var top = await UntilValue(() => Find("Helix second"), "Top-level window");
        await children["Helix second"].Ready.WaitAsync(TimeSpan.FromSeconds(20));
        if (GetWindow(top, 4) != 0) throw new InvalidOperationException("The top-level window has an owner.");
        if ((GetWindowLongPtr(top, -20) & 0x40000) == 0) throw new InvalidOperationException("The top-level window is not a taskbar window (WS_EX_APPWINDOW).");

        // Hotkeys: pressed through the input system they reach the handler whatever has the focus; a second registration
        // of the same keys fails; Dispose and closing the window unregister them.
        step("A hotkey runs its handler");
        if (!HotKeyFree(F22) || !HotKeyFree(F23)) throw new InvalidOperationException($"{HotKeys} or {SecondHotKeys} is already taken on this machine.");
        await script("helix.invoke('hotkey-add')");
        await Until(() => !HotKeyFree(F22), "Hotkey registered");
        var pressHotKeys = !InputDesktop.Skip("hotkey presses");
        if (pressHotKeys)
        {
            NativeInput.SystemChord(0x11, 0x12, 0x10, (ushort)F22); // Ctrl, Alt, Shift, F22
            await Until(() => Volatile.Read(ref hotKeyPresses) == 1, $"Hotkey handler ran once, ran {hotKeyPresses} times");
        }
        step("A second window registering the same hotkey gets an error");
        await script("helix.invoke('hotkey-conflict')");
        await Until(() => hotKeyConflict is not null && !HotKeyFree(F23), "Second registration attempted");
        if (!hotKeyConflict!.Contains("already registered", StringComparison.Ordinal)) throw new InvalidOperationException("A second registration of the same keys did not throw: " + hotKeyConflict);
        step("A disposed hotkey does nothing");
        await script("helix.invoke('hotkey-dispose')");
        await Until(() => HotKeyFree(F22), "Disposed hotkey unregistered");
        if (pressHotKeys)
        {
            NativeInput.SystemChord(0x11, 0x12, 0x10, (ushort)F22);
            await Task.Delay(500);
            if (Volatile.Read(ref hotKeyPresses) != 1) throw new InvalidOperationException("A disposed hotkey still ran its handler.");
        }

        step("Closing a top-level window leaves the main window open and frees its hotkeys");
        await children["Helix second"].CloseAsync();
        await children["Helix second"].Completion.WaitAsync(TimeSpan.FromSeconds(10));
        if (window.Closed.IsCancellationRequested || !window.IsVisible) throw new InvalidOperationException("Closing a top-level window closed the main window.");
        if (!HotKeyFree(F23)) throw new InvalidOperationException("A closed window's hotkey stayed registered.");

        // Context menus as shipped (no debug mode): cut/copy/paste on a text field, nothing on other content.
        step("Context menus");
        await script("helix.invoke('open-menus')");
        var menus = await UntilValue(() => Find("Helix menus"), "Menu test window");
        var menuWindow = children["Helix menus"];
        await menuWindow.Ready.WaitAsync(TimeSpan.FromSeconds(20));
        if (await menuWindow.ReadSettingsAsync() is not { ContextMenus: true, DevTools: false, Autofill: false, PasswordSaving: false } shipped)
            throw new InvalidOperationException("Shipped browser settings differ.");
        if (!InputDesktop.Skip("context menus by real right-click"))
        {
        NativeInput.TakeForeground(menus);
        menuWindow.Topmost = true;
        menuWindow.Activate();
        await Task.Delay(300);
        try
        {
            var popupsBefore = NativeInput.BrowserPopups();
            await NativeInput.SystemClickAsync(menuWindow, menus, "field", right: true);
            var popup = await UntilValue(() => NativeInput.BrowserPopups().Except(popupsBefore).FirstOrDefault(), "Text field context menu");
            NativeInput.SystemKey(0x1B); // Escape
            await Until(() => !NativeInput.BrowserPopups().Contains(popup), "Context menu closing");
            popupsBefore = NativeInput.BrowserPopups();
            await NativeInput.SystemClickAsync(menuWindow, menus, "plain", right: true);
            await Task.Delay(1000);
            if (NativeInput.BrowserPopups().Except(popupsBefore).Any()) throw new InvalidOperationException("Plain content showed a context menu.");
        }
        finally { menuWindow.Topmost = false; }
        }
        await menuWindow.CloseAsync();
        await menuWindow.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        // SystemFrame: Windows draws the caption, the page keeps the requested size, and maximizing fills the work area.
        step("A system frame window has a Windows caption around a page of the requested size");
        await script("helix.invoke('open-framed')");
        var framed = await UntilValue(() => Find("Helix framed"), "System frame window");
        var framedWindow = children["Helix framed"];
        await framedWindow.Ready.WaitAsync(TimeSpan.FromSeconds(20));
        if ((GetWindowLongPtr(framed, -16) & 0xC00000) != 0xC00000) throw new InvalidOperationException("The system frame window has no WS_CAPTION.");
        await WaitFor(framedWindow, "Math.abs(innerWidth - 420) <= 1 && Math.abs(innerHeight - 300) <= 1", "true");
        var (inPage, aboveClient) = CaptionHitTests(framed);
        if (inPage != 1) throw new InvalidOperationException($"The page's drag area hit-tests as {inPage}, not HTCLIENT, in a system frame.");
        if (aboveClient != 2) throw new InvalidOperationException($"The system caption hit-tests as {aboveClient}, not HTCAPTION.");
        framedWindow.Maximize();
        await Until(() => framedWindow.State == WindowState.Maximized, "System frame maximize");
        await Until(() => ClientFillsWorkArea(framed), "A maximized system frame window's client area filling the work area");
        framedWindow.Restore();
        await Until(() => framedWindow.State == WindowState.Normal, "System frame restore");
        await framedWindow.CloseAsync();
        await framedWindow.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        // Mica where Windows has it (11 22H2, build 22621, and later): a transparent WebView over the glass. Elsewhere the
        // window and the WebView keep the background color.
        var backdropSupported = Environment.OSVersion.Version.Build >= 22621;
        step(backdropSupported ? "A Mica window has a transparent WebView background" : "A Mica window falls back to its background color before Windows 11 22H2");
        await script("helix.invoke('open-backdrop')");
        await UntilValue(() => Find("Helix backdrop"), "Backdrop window");
        var backdropWindow = children["Helix backdrop"];
        await backdropWindow.Ready.WaitAsync(TimeSpan.FromSeconds(20));
        var webBackground = await backdropWindow.ReadWebBackgroundAsync();
        if (backdropWindow.Backdrop != (backdropSupported ? WindowBackdrop.Mica : WindowBackdrop.None))
            throw new InvalidOperationException($"The window reports backdrop {backdropWindow.Backdrop} on build {Environment.OSVersion.Version.Build}.");
        if (backdropSupported ? webBackground >> 24 != 0 : webBackground != BackdropFallback)
            throw new InvalidOperationException($"The WebView's background is {webBackground:X8} with backdrop {backdropWindow.Backdrop}.");
        await backdropWindow.CloseAsync();
        await backdropWindow.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        // A modal window disables its owner until it closes.
        step("A modal window disables its owner until it closes");
        await script("helix.invoke('open-dialog')");
        var dialog = await UntilValue(() => Find("Helix dialog"), "Modal window");
        await Until(() => IsWindowEnabled(main) == 0, "Owner disabled");
        PostMessage(dialog, 0x10, 0, 0);
        await children["Helix dialog"].Completion.WaitAsync(TimeSpan.FromSeconds(10));
        await Until(() => IsWindowEnabled(main) != 0, "Owner enabled again");

        // A native menu: Down, Down, Enter chooses the second entry; Escape cancels.
        step("A native menu: Down, Down, Enter chooses the second entry; Escape cancels");
        var menu = window.ShowMenuAsync([new MenuItem("first", "&First"), MenuItem.Separator, new MenuItem("second", "&Second")]);
        await PressInMenu(0x28, 0x28, 0x0D);
        if (await menu.WaitAsync(TimeSpan.FromSeconds(10)) != "second") throw new InvalidOperationException("The menu did not return the chosen entry.");
        menu = window.ShowMenuAsync([new MenuItem("first", "First")]);
        await PressInMenu(0x1B);
        if (await menu.WaitAsync(TimeSpan.FromSeconds(10)) is not null) throw new InvalidOperationException("A cancelled menu returned an entry.");

        // Alt+Space opens the system menu at the window's top-left corner.
        step("System menu position");
        PostMessage(main, 0x112, 0xF100, ' '); // WM_SYSCOMMAND SC_KEYMENU with Space, as Alt+Space sends
        var systemMenu = await UntilValue(MenuBarChecks.VisibleMenu, "System menu");
        await Task.Delay(200);
        var (menuRect, windowRect) = Rects(systemMenu, main);
        await PressInMenu(0x1B);
        if (menuRect.Left != windowRect.Left || menuRect.Top != windowRect.Top)
            throw new InvalidOperationException($"System menu at {menuRect.Left},{menuRect.Top}, window at {windowRect.Left},{windowRect.Top}.");

        // Message box: the Yes button's command.
        step("Message box: the Yes button's command");
        var message = window.ShowMessageAsync("Continue?", "Helix question", MessageButtons.YesNo, MessageIcon.Question);
        if (await Answer(message, "Helix question", 6) != MessageResult.Yes) throw new InvalidOperationException("The message box did not return Yes.");

        // File dialogs: accept the suggested name in a known folder, or cancel.
        step("File dialogs: accept the suggested name in a known folder, or cancel");
        // Not under %TEMP%, which the shell cannot resolve in some sandboxed shells.
        var folder = Path.Combine(AppContext.BaseDirectory, "dialog-files");
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "exists.txt"), "x");
        var save = window.SaveFileAsync(new FileDialogOptions { Title = "Helix save", Folder = folder, FileName = "new.txt", Filters = [new("Text", "*.txt")] });
        if (await Answer(save, "Helix save", 1) is not { } saved || !saved.Equals(Path.Combine(folder, "new.txt"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The save dialog did not return the suggested path.");
        var open = window.OpenFileAsync(new FileDialogOptions { Title = "Helix open", Folder = folder, FileName = "exists.txt" });
        if (await Answer(open, "Helix open", 1) is not { } opened || !opened.Equals(Path.Combine(folder, "exists.txt"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The open dialog did not return the existing file.");
        var picked = window.PickFolderAsync(new FileDialogOptions { Title = "Helix folder", Folder = folder });
        if (await Answer(picked, "Helix folder", 1) is not { } pickedFolder || !pickedFolder.Equals(folder, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"The folder picker did not return the start folder: {picked.Result}");
        var cancelled = window.OpenFileAsync(new FileDialogOptions { Title = "Helix cancel", Folder = folder });
        if (await Answer(cancelled, "Helix cancel", 2) is not null) throw new InvalidOperationException("A cancelled dialog returned a path.");

        // Tray icon: a simulated left click and a right-click menu.
        step("Tray icon: a simulated left click and a right-click menu");
        var tray = window.AddTrayIcon("Helix window tests");
        tray.Menu = [new MenuItem("show", "Show"), new MenuItem("quit", "Quit")];
        var clicks = 0; string? chosen = null;
        tray.Click += () => clicks++;
        tray.MenuItemClicked += id => chosen = id;
        PostMessage(main, 0x8000 + 72, 0, 0x400 | (1 << 16));
        await Until(() => clicks == 1, "Tray click");
        PostMessage(main, 0x8000 + 72, 0, 0x7B | (1 << 16));
        await PressInMenu(0x28, 0x28, 0x0D);
        await Until(() => chosen == "quit", "Tray menu choice");

        // Tray icon image: the image nearest the small-icon size is shown, a new one replaces it, and null returns to the window's.
        step("Tray icon image");
        var dpiContext = SetThreadDpiAwarenessContext(-4); // The small-icon size at system DPI, as the per-monitor-aware host sees it.
        var small = GetSystemMetrics(49);
        SetThreadDpiAwarenessContext(dpiContext);
        var applied = window.TrayState.Applied;
        tray.Icon = IconFile((small / 2, 0xFF2BC46C), (small * 2, 0xFF2B6CC4), (small, 0xFFC42B1C));
        await Until(() => window.TrayState.Icon != 0, "Tray icon");
        var first = window.TrayState.Icon;
        if (IconCenter(first) is var (width, color) && (width != small || color != 0xFFC42B1C))
            throw new InvalidOperationException($"The tray icon is {width} px with centre {color:X8}; expected the {small} px red image.");
        tray.Icon = IconFile((small * 2, 0xFF2B6CC4));
        await Until(() => window.TrayState.Icon != first && window.TrayState.Icon != 0, "Replaced tray icon");
        if (IconCenter(window.TrayState.Icon) is var (width2, color2) && (width2 != small || color2 != 0xFF2B6CC4))
            throw new InvalidOperationException($"The replaced tray icon is {width2} px with centre {color2:X8}; expected a {small} px blue image.");
        // The host sets the icon before the notification area answers, so the count can follow.
        if (window.TrayState.Shown) await Until(() => window.TrayState.Applied == applied + 2, "The notification area accepting both tray icons");
        tray.Icon = null;
        await Until(() => window.TrayState.Icon == 0, "Window icon back in the tray");
        try { tray.Icon = [1, 2, 3]; throw new InvalidOperationException("Data that is not an .ico file was accepted as a tray icon."); }
        catch (ArgumentException) { }
        tray.Dispose();
        if (tray.IsShown) throw new InvalidOperationException("A disposed tray icon is shown.");

        // Without a notification area the icon is not shown and nothing throws; a new taskbar brings it.
        step("Tray icon added without a taskbar, then with one");
        window.SimulateTrayArea(true);
        var earlier = window.AddTrayIcon("Helix window tests");
        await Until(() => earlier.IsShown, "Tray icon added");
        earlier.Dispose();
        window.SimulateTrayArea(false);
        var late = window.AddTrayIcon("Helix window tests"); // From this thread, so the removal and the add are still queued.
        var changes = 0;
        late.IsShownChanged += () => changes++;
        if (late.IsShown || late.ShowNotification("Helix", "Nowhere to show this."))
            throw new InvalidOperationException("A tray icon that was not added reports itself shown or notifying.");
        var taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        window.SimulateTrayArea(true);
        PostMessage(main, taskbarCreated, 0, 0);
        await Until(() => late.IsShown && changes == 1, "Tray icon added when the taskbar was created");
        window.SimulateTrayArea(false);
        PostMessage(main, taskbarCreated, 0, 0);
        await Until(() => !late.IsShown && changes == 2, "Tray icon lost with the taskbar");
        window.SimulateTrayArea(null);
        if (!InputDesktop.Skip("the tray icon on a real taskbar"))
        {
            PostMessage(main, taskbarCreated, 0, 0);
            await Until(() => late.IsShown, "Tray icon added to the taskbar");
        }
        late.Dispose();

        // A second launch forwards its arguments and exits.
        step("A second launch forwards its arguments and exits");
        using (var second = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--forward hello world") { UseShellExecute = false })!)
        {
            if (!second.WaitForExit(15000) || second.ExitCode != 0) throw new InvalidOperationException("The second instance did not forward and exit.");
        }
        await Until(() => { lock (forwarded) return string.Join(" ", forwarded) == "hello world"; }, "Forwarded arguments");

        // A link with a registered scheme, opened through the shell, starts a second instance that forwards it.
        step("A registered protocol's link reaches the running instance");
        lock (forwarded) forwarded.Clear();
        Shell.RegisterProtocol(Scheme);
        try
        {
            Shell.Open(Scheme + ":open?id=7&name=a%20b");
            await Until(() => { lock (forwarded) return string.Join(" ", forwarded) == Scheme + ":open?id=7&name=a%20b"; }, "Protocol link forwarded");
        }
        finally { Shell.UnregisterProtocol(Scheme); }

        // Flash: the shell hears that the taskbar button flashes (HSHELL_FLASH) while the window is in the background.
        step("Flash");
        if (!InputDesktop.Skip("taskbar flash", "a hidden desktop has no taskbar, and no shell hook messages"))
        {
            window.Minimize();
            await Until(() => window.State == WindowState.Minimized, "Minimized for flashing");
            if (!await Task.Run(() => ShellHookSees(0x8006, main, window.Flash))) throw new InvalidOperationException("Flash did not flash the taskbar button.");
            window.Restore();
            await Until(() => window.State == WindowState.Normal, "Restored after flashing");
        }

        // Clipboard round trip, restoring what was there.
        step("Clipboard round trip, restoring what was there");
        if (InputDesktop.Skip("clipboard round trip", "every desktop shares the user's clipboard")) return;
        var previous = SaveClipboard();
        try { ClipboardRoundTrips(); }
        finally { RestoreClipboard(previous); }
    }

    private static unsafe void ClipboardRoundTrips()
    {
        Clipboard.SetText("helix ✓ probe");
        if (Clipboard.GetText() is var text && text != "helix ✓ probe") throw new InvalidOperationException($"Clipboard returned {text}.");
        if (Clipboard.GetFiles() is not null || Clipboard.GetImage() is not null || Clipboard.GetHtml() is not null)
            throw new InvalidOperationException("Text on the clipboard must not read as files, an image or HTML.");

        var folder = Directory.CreateTempSubdirectory("helix-clipboard ✓");
        try
        {
            var file = Path.Combine(folder.FullName, "a b.txt");
            File.WriteAllText(file, "x");
            Clipboard.SetFiles(file, folder.FullName);
            if (Clipboard.GetFiles() is not [var first, var second] || first != file || second != folder.FullName)
                throw new InvalidOperationException("Files must round-trip as full paths, in order.");
            if (Clipboard.GetText() is not null) throw new InvalidOperationException("SetFiles must replace the text.");
        }
        finally { folder.Delete(recursive: true); }

        uint[] pixels = [0xFFFF0000, 0x8000FF00, 0xFF0000FF, 0x40FFFFFF];
        var png = Interop.ToastNative.Png(2, 2, pixels);
        Clipboard.SetImage(png);
        if (Clipboard.GetImage() is not { } image || !image.SequenceEqual(png)) throw new InvalidOperationException("The PNG must read back unchanged.");
        // Older readers get CF_DIB; a reader of CF_BITMAP gets one Windows makes from it.
        var dib = ReadClipboard(8);
        if (dib is null || !dib.AsSpan(40, 16).SequenceEqual(MemoryMarshal.AsBytes<uint>([pixels[2], pixels[3], pixels[0], pixels[1]]))
            || !ClipboardFormatAvailable(2)) throw new InvalidOperationException("The image must also be on the clipboard as a bottom-up DIB.");
        // An app that puts only a bitmap: GetImage converts it.
        WriteClipboard(8, dib);
        if (Clipboard.GetImage() is not { } converted || !converted.AsSpan().StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71])
            || !Interop.ClipboardNative.PngToDib(converted).AsSpan(40).SequenceEqual(Opaque(dib.AsSpan(40, 16))))
            throw new InvalidOperationException("A DIB must read as a PNG with the same colors.");

        Clipboard.SetHtml("<b>Größe</b> ✓", "Größe ✓");
        if (Clipboard.GetHtml() != "<b>Größe</b> ✓" || Clipboard.GetText() != "Größe ✓") throw new InvalidOperationException("HTML and its text must round-trip.");
        if (ReadClipboard(RegisterClipboardFormat("HTML Format")) is not { } clip || !System.Text.Encoding.UTF8.GetString(clip).Contains("<!--StartFragment--><b>Größe</b>"))
            throw new InvalidOperationException("The HTML Format must hold the fragment as UTF-8.");

        static byte[] Opaque(ReadOnlySpan<byte> bgra)
        {
            var result = bgra.ToArray();
            for (var i = 3; i < result.Length; i += 4) result[i] = 255; // A BI_RGB DIB has no alpha.
            return result;
        }
    }

    // Every format whose data is global memory, so the user's clipboard comes back after the round trips. GDI handles
    // (bitmaps, metafiles, palettes) are left out; Windows makes the bitmap again from the DIB.
    private static List<(uint Format, byte[] Data)> SaveClipboard()
    {
        var saved = new List<(uint, byte[])>();
        if (!OpenWithRetry()) throw new InvalidOperationException("The clipboard is in use.");
        try
        {
            for (var format = EnumClipboardFormats(0); format != 0; format = EnumClipboardFormats(format))
                if (format is not (2 or 3 or 9 or 14 or (>= 0x80 and <= 0x8E) or (>= 0x300 and <= 0x3FF)) && Global(GetClipboardData(format)) is { } data)
                    saved.Add((format, data));
        }
        finally { CloseClipboard(); }
        return saved;
    }
    private static void RestoreClipboard(List<(uint Format, byte[] Data)> saved)
    {
        if (!OpenWithRetry()) throw new InvalidOperationException("The clipboard is in use; it was not restored.");
        try
        {
            EmptyClipboard();
            foreach (var (format, data) in saved) SetClipboardData(format, Global(data));
        }
        finally { CloseClipboard(); }
    }
    private static byte[]? ReadClipboard(uint format)
    {
        if (!OpenWithRetry()) return null;
        try { return Global(GetClipboardData(format)); } finally { CloseClipboard(); }
    }
    private static void WriteClipboard(uint format, byte[] data)
    {
        if (!OpenWithRetry()) throw new InvalidOperationException("The clipboard is in use.");
        try { EmptyClipboard(); SetClipboardData(format, Global(data)); } finally { CloseClipboard(); }
    }
    // Clipboard viewers, such as Windows' clipboard history, open it briefly after each change.
    private static bool OpenWithRetry()
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (OpenClipboard(0) != 0) return true;
            Thread.Sleep(20);
        }
        return false;
    }
    private static bool ClipboardFormatAvailable(uint format) => IsClipboardFormatAvailable(format) != 0;
    private static unsafe byte[]? Global(nint memory)
    {
        var data = memory == 0 ? null : (byte*)GlobalLock(memory);
        if (data == null) return null;
        try { return new ReadOnlySpan<byte>(data, (int)GlobalSize(memory)).ToArray(); } finally { GlobalUnlock(memory); }
    }
    private static unsafe nint Global(byte[] data)
    {
        var memory = GlobalAlloc(2, (nuint)data.Length);
        data.CopyTo(new Span<byte>(GlobalLock(memory), data.Length));
        GlobalUnlock(memory);
        return memory;
    }

    // Sends a dialog command (IDOK 1, IDCANCEL 2, IDYES 6) until the dialog has finished initializing and answers.
    private static async Task<T> Answer<T>(Task<T> task, string title, int command)
    {
        for (var attempt = 0; attempt < 40 && !task.IsCompleted; attempt++)
        {
            var dialog = FindWindow("#32770", title);
            if (dialog != 0) PostMessage(dialog, 0x111, (nuint)command, 0);
            await Task.WhenAny(task, Task.Delay(250));
        }
        return await task.WaitAsync(TimeSpan.FromSeconds(1));
    }
    private static async Task<(double X, double Y)> Center(DesktopWindow window, string id)
    {
        using var rect = System.Text.Json.JsonDocument.Parse(await window.ExecuteScriptAsync($"(()=>{{const e=document.getElementById('{id}');e.scrollIntoView({{block:'nearest'}});const r=e.getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2];}})()"));
        return (rect.RootElement[0].GetDouble(), rect.RootElement[1].GetDouble());
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    // WM_DPICHANGED as Windows sends it, but with the window's own bounds, so that the window stays as it is.
    private static unsafe void ChangeScale(nint window)
    {
        var bounds = Rects(window, window).Window;
        SendMessage(window, 0x2E0, 96 | 96 << 16, (nint)(&bounds));
    }
    private static (Rect Menu, Rect Window) Rects(nint menu, nint window)
    {
        var previous = SetThreadDpiAwarenessContext(-4); // Physical pixels, as the host computes them.
        try { GetWindowRect(menu, out var m); GetWindowRect(window, out var w); return (m, w); }
        finally { SetThreadDpiAwarenessContext(previous); }
    }
    // WM_NCHITTEST at the horizontal middle, clear of the icon and caption buttons: 10 px into the client area (inside the
    // page's drag area) and 5 px above it (the system caption).
    private static (nint InPage, nint AboveClient) CaptionHitTests(nint window)
    {
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var origin = new Point();
            ClientToScreen(window, ref origin);
            GetClientRect(window, out var client);
            var x = origin.X + client.Right / 2;
            static nint Pack(int x, int y) => (nint)((x & 0xFFFF) | (y << 16));
            return (SendMessage(window, 0x84, 0, Pack(x, origin.Y + 10)), SendMessage(window, 0x84, 0, Pack(x, origin.Y - 5)));
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }
    private static bool ClientFillsWorkArea(nint window)
    {
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(MonitorFromWindow(window, 2), ref info) == 0) return false;
            GetClientRect(window, out var client);
            var origin = new Point();
            ClientToScreen(window, ref origin);
            // The caption sits above the client area, so only the sides and the bottom reach the work area's edges.
            return Math.Abs(origin.X - info.Work.Left) <= 1 && Math.Abs(client.Right - (info.Work.Right - info.Work.Left)) <= 1
                && Math.Abs(origin.Y + client.Bottom - info.Work.Bottom) <= 1;
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { internal uint Size; internal Rect Monitor, Work; internal uint Flags; }
    [DllImport("user32.dll")] private static extern int ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern int GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern int GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern int GetClientRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    private static bool Near(WindowBounds a, WindowBounds b) =>
        Math.Abs(a.X - b.X) <= 2 && Math.Abs(a.Y - b.Y) <= 2 && Math.Abs(a.Width - b.Width) <= 2 && Math.Abs(a.Height - b.Height) <= 2;
    // Look up Helix's host by class and title. The process's first visible window can belong to WebView2.
    internal static nint Find(string title) => FindWindow(WindowClass, title);

    /// <summary>Whether a shell hook message (such as HSHELL_FLASH) for <paramref name="target"/> arrives within two seconds of
    /// <paramref name="action"/>. Shell hooks reach registered top-level windows, so this thread makes a hidden one.</summary>
    private static bool ShellHookSees(nuint code, nint target, Action action)
    {
        var listener = Helix.Interop.Win32.CreateWindowEx(0, "Static", "Helix shell hook", 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0); // WS_POPUP
        if (listener == 0 || RegisterShellHookWindow(listener) == 0) throw new InvalidOperationException("Could not listen to shell hook messages.");
        try
        {
            var message = RegisterWindowMessage("SHELLHOOK");
            action();
            var end = Environment.TickCount64 + 2000;
            while (Environment.TickCount64 < end)
            {
                while (PeekMessage(out var received, listener, message, message, 1) != 0) // PM_REMOVE
                    if (received.WParam == code && received.LParam == target) return true;
                Thread.Sleep(20);
            }
            return false;
        }
        finally { DeregisterShellHookWindow(listener); Helix.Interop.Win32.DestroyWindow(listener); }
    }
    [DllImport("user32.dll")] private static extern int RegisterShellHookWindow(nint window);
    [DllImport("user32.dll")] private static extern int DeregisterShellHookWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] private static extern int PeekMessage(out Helix.Interop.Win32.Message message, nint window, uint first, uint last, uint remove);
    internal static async Task CheckClientSize(DesktopWindow window)
    {
        var main = await UntilValue(() => Find("Helix window tests"), "Test window");
        var dpiContext = SetThreadDpiAwarenessContext(-4);
        Rect client;
        try
        {
            GetWindowRect(main, out var outer);
            SetWindowPos(main, 0, 0, 0, outer.Right - outer.Left + 1, outer.Bottom - outer.Top + 1, 0x16);
            GetClientRect(main, out client);
        }
        finally { SetThreadDpiAwarenessContext(dpiContext); }
        var clientCheck = $"Math.abs(parseFloat(document.documentElement.style.getPropertyValue('--window-client-width')) * devicePixelRatio - {client.Right}) < 0.1 && Math.abs(parseFloat(document.documentElement.style.getPropertyValue('--window-client-height')) * devicePixelRatio - {client.Bottom}) < 0.1";
        await WaitFor(window, clientCheck, "true");
        await window.RefreshAsync();
        await WaitFor(window, clientCheck, "true");
    }
    private static async Task PressInMenu(params int[] keys)
    {
        var menu = await UntilValue(MenuBarChecks.VisibleMenu, "Popup menu");
        await Task.Delay(100);
        foreach (var key in keys) { PostMessage(menu, 0x100, (nuint)key, 0); await Task.Delay(50); }
    }
    private static async Task WaitFor(DesktopWindow window, string expression, string expected)
    {
        var actual = "";
        for (var i = 0; i < 400; i++) { if ((actual = await window.ExecuteScriptAsync(expression)) == expected) return; await Task.Delay(50); }
        throw new InvalidOperationException($"Expected {expression} to be {expected}, was {actual}.");
    }
    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 400; i++) { if (condition()) return; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not happen.");
    }
    private static async Task<nint> UntilValue(Func<nint> value, string what)
    {
        for (var i = 0; i < 400; i++) { if (value() is var found && found != 0) return found; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not appear.");
    }

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string? className, string? title);
    [DllImport("user32.dll")] private static extern int OpenClipboard(nint window);
    [DllImport("user32.dll")] private static extern int CloseClipboard();
    [DllImport("user32.dll")] private static extern int EmptyClipboard();
    [DllImport("user32.dll")] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] private static extern int IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")] private static extern unsafe void* GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern int GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] private static extern int IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern int IsWindow(nint window);
    [DllImport("user32.dll")] private static extern int RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern int UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern int PostMessage(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);

    // An .ico file with one solid 32-bit image per (size, ARGB colour), each a bottom-up DIB of twice the height with an AND mask.
    internal static byte[] IconFile(params (int Size, uint Color)[] images)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)images.Length);
        var offset = 6 + 16 * images.Length;
        foreach (var (size, _) in images)
        {
            var length = 40 + size * size * 4 + (size + 31) / 32 * 4 * size;
            writer.Write((byte)(size >= 256 ? 0 : size)); writer.Write((byte)(size >= 256 ? 0 : size)); writer.Write((byte)0); writer.Write((byte)0);
            writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(length); writer.Write(offset);
            offset += length;
        }
        foreach (var (size, color) in images)
        {
            writer.Write(40); writer.Write(size); writer.Write(size * 2); writer.Write((ushort)1); writer.Write((ushort)32);
            writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
            for (var i = 0; i < size * size; i++) writer.Write(color);
            writer.Write(new byte[(size + 31) / 32 * 4 * size]);
        }
        writer.Flush();
        return stream.ToArray();
    }
    // An icon's width and the ARGB colour of its centre pixel.
    private static unsafe (int Width, uint Color) IconCenter(nint icon)
    {
        if (GetIconInfo(icon, out var info) == 0) throw new InvalidOperationException("GetIconInfo failed.");
        var dc = GetDC(0);
        try
        {
            var header = new BitmapHeader { Size = 40 };
            GetDIBits(dc, info.Color, 0, 0, null, ref header, 0);
            int width = header.Width, height = Math.Abs(header.Height);
            header = new BitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            var pixels = new uint[width * height];
            fixed (uint* bits = pixels) GetDIBits(dc, info.Color, 0, (uint)height, bits, ref header, 0);
            return (width, pixels[height / 2 * width + width / 2]);
        }
        finally { ReleaseDC(0, dc); DeleteObject(info.Color); DeleteObject(info.Mask); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct IconInfoData { public int Icon; public uint X, Y; public nint Mask, Color; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapHeader { public int Size, Width, Height; public ushort Planes, BitCount; public int Compression, SizeImage, XPels, YPels, Used, Important; }
    [DllImport("user32.dll")] private static extern int GetIconInfo(nint icon, out IconInfoData info);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern int DeleteObject(nint value);
    [DllImport("gdi32.dll")] private static extern unsafe int GetDIBits(nint dc, nint bitmap, uint start, uint lines, void* bits, ref BitmapHeader header, uint usage);

    // A 16x16 32-bit .ico file: ICONDIR, one ICONDIRENTRY, then the image as a bottom-up DIB of twice the height with an AND mask.
    private static string WriteIcon(string path)
    {
        const int size = 16;
        var pixels = ShellNative.DrawBadge("!", size, 0xC42B1C);
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)1);
        writer.Write((byte)size); writer.Write((byte)size); writer.Write((byte)0); writer.Write((byte)0);
        writer.Write((ushort)1); writer.Write((ushort)32);
        writer.Write(40 + size * size * 4 + size * 4); writer.Write(6 + 16);
        writer.Write(40); writer.Write(size); writer.Write(size * 2); writer.Write((ushort)1); writer.Write((ushort)32);
        writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
        for (var y = size - 1; y >= 0; y--) for (var x = 0; x < size; x++) writer.Write(pixels[y * size + x]);
        writer.Write(new byte[size * 4]); // AND mask rows padded to 32 bits; zero leaves the alpha channel in charge.
        return path;
    }
}
