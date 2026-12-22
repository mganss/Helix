using System.Runtime.InteropServices;
using static Helix.Interop.Mac.ObjC;

namespace Helix.Interop.Mac;

/// <summary>An AppKit window with a WKWebView: the macOS host, written like <see cref="Linux.GtkHost"/>. Every call goes through the
/// Objective-C runtime (<see cref="ObjC"/>); delegates are classes Helix defines at run time with unmanaged methods.</summary>
internal sealed unsafe partial class CocoaHost : WindowHost
{
    internal const string DocumentUrl = "helix://app/index.html";
    private const string Origin = "helix://app/";
    private const int Abort = unchecked((int)0x80004004), Failed = unchecked((int)0x80004005);
    // Hosts by their delegate and web view objects, which the runtime hands to the methods Helix defines.
    private static readonly Dictionary<nint, CocoaHost> live = [];
    // Windows without an owner. The loop runs until none is left.
    private static int openTopLevel;
    private static bool initialized;
    private static nint app;
    private readonly string html, script, assets, userData;
    private readonly bool devTools;
    private readonly int minimumWidth, minimumHeight;
    private readonly delegate* unmanaged[Cdecl]<nint, char*, void> message;
    private readonly delegate* unmanaged[Cdecl]<nint, void> dispatch;
    private readonly nint state;
    private readonly List<ScriptCall> scripts = [];
    private readonly HashSet<nint> stoppedTasks = [];
    private GCHandle root;
    private nint window, view, controller, handler;
    private bool closed, disposed, topLevel, loaded, shown;
    private int result;
    private string stage = "Browser start";
    private CocoaHost? owner, modalOwner;
    private readonly List<CocoaHost> owned = [];
    private MacAutomation? automation;
    private IWindowEvents? events;
    private double zoom = 1;
    private uint background = 0xFFFFFFFF;
    private string? lastWindowState;
    private bool lastWindowActive;
    private int titleTop, titleBottom, controls = -1, lastControls = -1;
    internal bool Resizable { get; set; } = true;
    internal bool SystemFrame { get; set; }
    internal bool StartHidden { get; set; }
    internal int? DebuggingPort { get; set; }
    internal string? IconPath { get; set; }
    internal override string Stage => stage;
    internal override nint Handle => GCHandle.ToIntPtr(root);
    internal nint Window => window;
    internal nint View => view;
    internal double ZoomFactor => zoom;

    internal CocoaHost(string html, string script, string assets, string userData, int minimumWidth, int minimumHeight, bool devTools,
        delegate* unmanaged[Cdecl]<nint, char*, void> message, delegate* unmanaged[Cdecl]<nint, void> dispatch, nint state)
    {
        this.html = html; this.script = script; this.assets = assets; this.userData = userData; this.devTools = devTools;
        this.minimumWidth = minimumWidth; this.minimumHeight = minimumHeight;
        this.message = message; this.dispatch = dispatch; this.state = state;
        Backdrop = WindowBackdrop.None; // Mica and Acrylic are Windows materials.
    }

    internal override Exception Failure(int result) => new InvalidOperationException($"WKWebView failed at {stage} (0x{Native.Hex(result)}).");

    /// <summary>Starts AppKit on the main thread, once per process: the application, its menu bar and Helix's classes.</summary>
    private static void Initialize()
    {
        if (initialized) return;
        if (pthread_main_np() == 0) throw new InvalidOperationException("On macOS, Helix windows run on the main thread: call Run from Main.");
        LoadFrameworks();
        var pool = objc_autoreleasePoolPush();
        try
        {
            DefineClasses();
            app = Send(Class("NSApplication"), "sharedApplication");
            Send(app, "setActivationPolicy:", 0); // NSApplicationActivationPolicyRegular: a Dock icon and a menu bar, also without a bundle
            appDelegate = New("HelixAppDelegate");
            Send(app, "setDelegate:", appDelegate);
            Send(app, "setMainMenu:", StandardMenu(null));
            Send(app, "finishLaunching");
            initialized = true;
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    private static nint appDelegate, viewClass;
    internal static nint AppDelegate => appDelegate;

    internal override nint Create(string title, int width, int height, WindowHost? owner)
    {
        Initialize();
        var pool = objc_autoreleasePoolPush();
        try
        {
            root = GCHandle.Alloc(this);
            handler = Send(Class("HelixHost"), "new");
            lock (live) live[handler] = this;
            // Titled, closable, miniaturizable and, unless fixed, resizable; a custom frame draws the page under a transparent
            // title bar, so the page's drag areas take its place, and the window buttons, shadow and rounded corners stay
            // macOS's: PlaceButtons puts the buttons on the page's title bar.
            nint style = 1 | 2 | 4 | (Resizable ? 8 : 0) | (SystemFrame ? 0 : 1 << 15); // Titled, Closable, Miniaturizable, Resizable, FullSizeContentView
            window = Send(Send(Class("NSWindow"), "alloc"), "initWithContentRect:styleMask:backing:defer:", new CGRect(0, 0, width, height), style, 2, 0);
            Send(window, "setReleasedWhenClosed:", 0);
            Send(window, "setTitle:", Str(title));
            Send(window, "setDelegate:", handler);
            Send(window, "setTabbingMode:", 2); // NSWindowTabbingModeDisallowed: no "Show Tab Bar" in the View menu
            if (minimumWidth > 0 || minimumHeight > 0) Send(window, "setContentMinSize:", new CGSize { Width = minimumWidth, Height = minimumHeight });
            if (!SystemFrame)
            {
                Send(window, "setTitlebarAppearsTransparent:", 1);
                Send(window, "setTitleVisibility:", 1); // NSWindowTitleHidden
            }
            if (owner is CocoaHost ownerHost) { this.owner = ownerHost; ownerHost.owned.Add(this); }
            else { topLevel = true; openTopLevel++; }
            Send(window, "center");

            var configuration = New("WKWebViewConfiguration");
            controller = Send(configuration, "userContentController");
            var automationScript = DebuggingPort is not null && AutomationSupported ? MacAutomation.PageScript + "\n" : "";
            var user = Send(Send(Class("WKUserScript"), "alloc"), "initWithSource:injectionTime:forMainFrameOnly:",
                Str(WebKitPage.Prologue + "\n" + (SystemFrame ? "" : TitleBarScript + "\n") + automationScript + script), 0, 1); // WKUserScriptInjectionTimeAtDocumentStart
            Send(controller, "addUserScript:", user);
            Release(user);
            Send(controller, "addScriptMessageHandler:name:", handler, Str("helix"));
            Send(configuration, "setURLSchemeHandler:forURLScheme:", handler, Str("helix"));
            if (DataStore(userData) is not 0 and var store) Send(configuration, "setWebsiteDataStore:", store);
            var preferences = Send(configuration, "preferences");
            if (devTools) Send(preferences, "setValue:forKey:", Number(true), Str("developerExtrasEnabled"));
            Send(preferences, "setJavaScriptCanOpenWindowsAutomatically:", 0);

            var content = Send(window, "contentView");
            view = Send(Send(viewClass, "alloc"), "initWithFrame:configuration:", Rect(content, "bounds"), configuration);
            Release(configuration);
            lock (live) { live[view] = this; live[window] = this; }
            Send(view, "setNavigationDelegate:", handler);
            Send(view, "setUIDelegate:", handler);
            Send(view, "setAllowsMagnification:", 0);
            Send(view, "setAllowsBackForwardNavigationGestures:", 0);
            if (devTools && Responds(view, "setInspectable:")) Send(view, "setInspectable:", 1);
            Send(view, "setValue:forKey:", Number(false), Str("drawsBackground")); // The window's background shows until the page paints.
            // A covered window keeps rendering and running timers and animation frames, as with WebView2 and WebKitGTK: WebKit
            // would treat it as hidden, also behind the lock screen.
            if (Responds(view, "_setWindowOcclusionDetectionEnabled:")) Send(view, "_setWindowOcclusionDetectionEnabled:", 0);
            Send(view, "setAutoresizingMask:", 2 | 16); // NSViewWidthSizable | NSViewHeightSizable
            Send(window, "setContentView:", view);
            ApplyBackground();
            if (zoom is not 1.0) Send(view, "setPageZoom:", zoom);
            if (IconPath is { } icon) SetAppIcon(icon);
            TrackKeys();
            if (DebuggingPort is { } port && AutomationSupported) automation = MacAutomation.Start(port, this);
            stage = "Browser start";
            return Handle;
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    /// <summary>False with &lt;HelixAutomation&gt;false&lt;/HelixAutomation&gt;: the DevTools server is trimmed away.</summary>
    [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Helix.Automation.IsSupported")]
    private static bool AutomationSupported => !AppContext.TryGetSwitch("Helix.Automation.IsSupported", out var supported) || supported;

    // A data store per profile folder, as WebView2's user data folder: macOS 14 keeps stores by identifier, which is derived
    // from the folder. Older systems share the process's default store.
    private static readonly Dictionary<string, nint> stores = new(StringComparer.Ordinal);
    private static nint DataStore(string userData)
    {
        if (stores.TryGetValue(userData, out var store)) return store;
        var cls = Class("WKWebsiteDataStore");
        if (!Responds(cls, "dataStoreForIdentifier:")) return 0;
        Span<byte> hash = stackalloc byte[16];
        var bytes = global::System.Text.Encoding.UTF8.GetBytes(userData);
        // Two FNV-1a hashes make the 128 bits of the identifier; it only has to tell folders apart.
        ulong a = 14695981039346656037, b = 1099511628211 ^ 0x9E3779B97F4A7C15;
        foreach (var value in bytes) { a = (a ^ value) * 1099511628211; b = (b ^ value) * 0x100000001B3 + 0x9E37; }
        global::System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(hash, a);
        global::System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(hash[8..], b);
        hash[6] = (byte)(hash[6] & 0x0F | 0x80); hash[8] = (byte)(hash[8] & 0x3F | 0x80); // version 8, RFC 9562 variant
        nint uuid;
        fixed (byte* bits = hash) uuid = Autorelease(Send(Send(Class("NSUUID"), "alloc"), "initWithUUIDBytes:", (nint)bits));
        store = Retain(Send(cls, "dataStoreForIdentifier:", uuid));
        stores[userData] = store;
        return store;
    }

    private static CocoaHost? Find(nint key)
    {
        lock (live) return live.TryGetValue(key, out var host) && !host.disposed ? host : null;
    }
    internal static CocoaHost? FirstTopLevel()
    {
        lock (live) foreach (var host in live.Values) if (host.topLevel && !host.closed && !host.disposed) return host;
        return null;
    }
    internal static CocoaHost[] All()
    {
        lock (live) return [.. live.Values.Distinct()];
    }

    // The loop: AppKit's events, one autorelease pool each, and Helix's deferred work after each. Dispatched work (dispatch_async_f
    // on the main queue) runs inside the wait, also in modal loops such as dialogs and menus, as posted messages do on Windows.
    internal override int Run()
    {
        try { Start(); } catch (Exception exception) { OnError(exception); }
        var future = Send(Class("NSDate"), "distantFuture");
        var mode = Str("kCFRunLoopDefaultMode");
        Retain(mode);
        while (openTopLevel > 0)
        {
            var pool = objc_autoreleasePoolPush();
            try
            {
                var e = Send(app, "nextEventMatchingMask:untilDate:inMode:dequeue:", -1, future, mode, 1);
                if (e != 0) Send(app, "sendEvent:", e);
                RunDeferred();
            }
            catch (Exception exception) { (FirstTopLevel() ?? this).OnError(exception); }
            finally { objc_autoreleasePoolPop(pool); }
        }
        Release(mode);
        RunDeferred();
        return result;
    }
    internal override void Open()
    {
        try { Start(); } catch (Exception exception) { OnError(exception); }
    }
    private void Start()
    {
        stage = "Document navigation";
        var pool = objc_autoreleasePoolPush();
        Send(view, "loadRequest:", Send(Class("NSURLRequest"), "requestWithURL:", Url(DocumentUrl)));
        objc_autoreleasePoolPop(pool);
    }
    /// <summary>Wakes the loop, so it sees deferred work or that the last window closed.</summary>
    internal static void Wake()
    {
        if (app == 0) return;
        var pool = objc_autoreleasePoolPush();
        var e = ((delegate* unmanaged<nint, nint, nint, CGPoint, nint, double, nint, nint, short, nint, nint, nint>)MsgSend)(Class("NSEvent"),
            Sel("otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:"), 15, default, 0, 0, 0, 0, 0, 0, 0); // NSEventTypeApplicationDefined
        Send(app, "postEvent:atStart:", e, 0);
        objc_autoreleasePoolPop(pool);
    }
    internal override void Attach(IWindowEvents events)
    {
        this.events = events;
        AttachDesktop();
    }

    internal override void SetBackground(uint argb)
    {
        background = argb;
        if (window != 0) ApplyBackground();
    }
    private void ApplyBackground()
    {
        var color = Send(Class("NSColor"), "colorWithSRGBRed:green:blue:alpha:", ((background >> 16) & 255) / 255.0, ((background >> 8) & 255) / 255.0, (background & 255) / 255.0, 1.0);
        Send(window, "setBackgroundColor:", color);
        if (Responds(view, "setUnderPageBackgroundColor:")) Send(view, "setUnderPageBackgroundColor:", color);
    }
    internal override int Post(string json)
    {
        if (closed || disposed) return 0;
        if (view == 0 || !loaded) return unchecked((int)0x8000000A); // E_PENDING, as WebView2 before the page loads
        var pool = objc_autoreleasePoolPush();
        Send(view, "evaluateJavaScript:completionHandler:", Str("__helixReceive(" + json + ")"), 0);
        objc_autoreleasePoolPop(pool);
        return 0;
    }
    internal override void Dispatch()
    {
        nint key = handler;
        dispatch_async_f(MainQueue, key, &Dispatched);
    }
    [UnmanagedCallersOnly]
    private static void Dispatched(nint key)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            if (Find(key) is { closed: false } host) host.dispatch(host.state);
            RunDeferred();
        }
        catch { /* Never unwind into libdispatch. */ }
        finally { objc_autoreleasePoolPop(pool); }
    }
    /// <summary>Runs an action on the main thread soon, after the current event.</summary>
    internal static void Later(Action action)
    {
        var handle = GCHandle.Alloc(action);
        dispatch_async_f(MainQueue, GCHandle.ToIntPtr(handle), &RunLater);
    }
    [UnmanagedCallersOnly]
    private static void RunLater(nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var action = (Action)handle.Target!;
        handle.Free();
        var pool = objc_autoreleasePoolPush();
        try { action(); RunDeferred(); } catch { } finally { objc_autoreleasePoolPop(pool); }
    }
    internal override void Command(int command)
    {
        if (closed || disposed) return;
        switch (command)
        {
            case 1: Send(window, "miniaturize:", 0); break;
            case 2 when Resizable: Send(window, "zoom:", 0); break;
            case 3: Later(() => { if (!closed && !disposed) RequestClose(); }); break; // Posted, as WM_CLOSE: callers finish first.
            case 4: WindowMenu(); break;
        }
    }
    /// <summary>Asks the app, then closes: the close button, Cmd+W and Close in the window menu.</summary>
    private void RequestClose()
    {
        try { if (events?.Closing() == false) return; }
        catch (Exception exception) { OnError(exception); }
        Send(window, "close");
    }
    // The window menu macOS has no equivalent of for a page's title bar: a popup of the same entries.
    private void WindowMenu()
    {
        var zoomed = Bool(window, "isZoomed");
        var chosen = TrackMenu([
            new MenuItem("zoom", zoomed ? "Restore" : "Zoom") { Enabled = Resizable },
            new MenuItem("minimize", "Minimize"),
            MenuItem.Separator,
            new MenuItem("close", "Close") { Shortcut = "ctrl+w" }], tray: false);
        switch (chosen)
        {
            case "zoom": Send(window, "zoom:", 0); break;
            case "minimize": Send(window, "miniaturize:", 0); break;
            case "close": RequestClose(); break;
        }
    }

    internal override void Execute(string code, delegate* unmanaged[Cdecl]<nint, int, char*, void> callback, nint callbackState)
    {
        var call = new ScriptCall(callback, callbackState);
        if (closed || disposed || view == 0) { call.Complete(Abort, ""); return; }
        scripts.RemoveAll(static item => item.Completed); scripts.Add(call);
        var pool = objc_autoreleasePoolPush();
        var block = Block((nint)(delegate* unmanaged<nint, nint, nint, void>)&Evaluated, call, "v@?@@");
        Send(view, "evaluateJavaScript:completionHandler:", Str(code), block);
        ReleaseBlock(block);
        objc_autoreleasePoolPop(pool);
    }
    [UnmanagedCallersOnly]
    private static void Evaluated(nint block, nint value, nint error)
    {
        var call = BlockState<ScriptCall>(block);
        try
        {
            // A result WebKit cannot pass back (a promise, a node) still ran; WebView2 returns {} for those.
            if (error != 0) { call.Complete(ErrorCode(error) == 5 ? 0 : Failed, ErrorCode(error) == 5 ? "{}" : ErrorText(error)); return; } // WKErrorJavaScriptResultTypeIsUnsupported
            call.Complete(0, Json(value) ?? "null");
        }
        catch { call.Complete(Failed, ""); }
    }
    private sealed class ScriptCall(delegate* unmanaged[Cdecl]<nint, int, char*, void> callback, nint state)
    {
        internal bool Completed { get; private set; }
        internal void Complete(int hr, string value)
        {
            if (Completed) return;
            Completed = true;
            fixed (char* text = value) callback(state, hr, text);
        }
    }
    /// <summary>Runs a function body in the page, awaiting a returned promise; the completion gets the result's JSON or an error.</summary>
    internal void CallFunction(string body, Action<string?, string?> completed)
    {
        if (closed || disposed) { completed(null, "The window is closed."); return; }
        var pool = objc_autoreleasePoolPush();
        var block = Block((nint)(delegate* unmanaged<nint, nint, nint, void>)&Called, completed, "v@?@@");
        Send(view, "callAsyncJavaScript:arguments:inFrame:inContentWorld:completionHandler:", Str(body), Send(Class("NSDictionary"), "dictionary"), 0,
            Send(Class("WKContentWorld"), "pageWorld"), block);
        ReleaseBlock(block);
        objc_autoreleasePoolPop(pool);
    }
    [UnmanagedCallersOnly]
    private static void Called(nint block, nint value, nint error)
    {
        var completed = BlockState<Action<string?, string?>>(block);
        try { if (error != 0) completed(null, ErrorText(error)); else completed(value == 0 ? "undefined" : Json(value) ?? "null", null); }
        catch { }
    }

    // Page messages: window commands as plain strings, everything else as JSON for DesktopWindow.
    private void Receive(string text)
    {
        if (text.StartsWith("automation:", StringComparison.Ordinal)) { automation?.PageMessage(text[11..]); return; }
        if (text.StartsWith("window:", StringComparison.Ordinal))
        {
            var command = text.AsSpan(7);
            if (command.SequenceEqual("minimize")) Command(1);
            else if (command.SequenceEqual("maximize")) Command(2);
            else if (command.SequenceEqual("close")) Command(3);
            else if (command.SequenceEqual("menu")) Command(4);
            else if (command.StartsWith("drag:") && !SystemFrame) BeginMove();
            else if (command.StartsWith("titlebar:") && command[9..].IndexOf(':') is > 0 and var colon)
            {
                titleTop = Digits(command.Slice(9, colon)); titleBottom = Digits(command[(10 + colon)..]);
                PlaceButtons();
            }
            return;
        }
        if (text.StartsWith("files:", StringComparison.Ordinal)) text = WithFiles(text);
        if (text.Length > 1024 * 1024 || !text.StartsWith('{')) return;
        fixed (char* json = text) message(state, json);
    }
    private static int Digits(ReadOnlySpan<char> text)
    {
        var value = 0;
        foreach (var c in text) { if (!char.IsAsciiDigit(c) || value > 100_000) return 0; value = value * 10 + c - '0'; }
        return value;
    }

    // The page's title bar: the drag area under the window buttons, whose top and bottom (CSS pixels) it reports when they
    // change, and when the host has read the drag areas of the style sheets it serves.
    private const string TitleBarScript = """
(() => {
  if (window !== window.top) return;
  let last = '';
  const measure = () => {
    // The first drag area under the buttons' place, past the no-drag controls the page may put there, then its outermost part.
    let report = '0:0';
    for (let el of document.elementsFromPoint(40, 4)) {
      if (window.__helixRegion(el) !== 'drag') continue;
      while (el.parentElement && window.__helixRegion(el.parentElement) === 'drag') el = el.parentElement;
      const r = el.getBoundingClientRect();
      if (r.top >= 0 && r.height > 0 && r.height < innerHeight / 3) report = Math.round(r.top) + ':' + Math.round(r.bottom);
      break;
    }
    if (report !== last) { last = report; window.__helixHost.post('window:titlebar:' + report); }
  };
  Object.defineProperty(window, '__helixTitleBar', {value: measure});
  document.addEventListener('DOMContentLoaded', measure);
  window.addEventListener('load', measure);
  window.addEventListener('helixrender', measure);
  window.addEventListener('resize', measure);
})();
""";

    // macOS's window buttons in a custom frame: centred on the page's title bar and as far from its left edge as from its top,
    // as a window with a toolbar places them, else where AppKit puts them. The page gets the room they take, in CSS pixels, as
    // --window-controls-left. AppKit lays them out again when the window changes, so this runs after it.
    private void PlaceButtons()
    {
        if (SystemFrame || window == 0 || closed) return;
        var close = Send(window, "standardWindowButton:", 0);
        var minimize = Send(window, "standardWindowButton:", 1);
        var maximize = Send(window, "standardWindowButton:", 2);
        if (close == 0 || minimize == 0 || maximize == 0) return;
        if ((Send(window, "styleMask") & (1 << 14)) != 0) { controls = 0; WindowState(); return; } // Full screen: the buttons are in the menu bar.
        var button = Rect(close, "frame");
        var pitch = Rect(minimize, "frame").X - button.X;
        if (titleBottom > titleTop)
        {
            var middle = (titleTop + titleBottom) / 2.0 * zoom;
            var height = Math.Max(button.Height, Math.Round(middle * 2));
            var x = Math.Max(7, Math.Round(middle - button.Height / 2));
            var container = Send(Send(close, "superview"), "superview"); // NSTitlebarContainerView
            var frame = Rect(container, "frame");
            frame.Y = Rect(Send(container, "superview"), "bounds").Height - height;
            frame.Height = height;
            Send(container, "setFrame:", frame);
            var y = Math.Round((height - button.Height) / 2);
            Send(close, "setFrameOrigin:", new CGPoint { X = x, Y = y });
            Send(minimize, "setFrameOrigin:", new CGPoint { X = x + pitch, Y = y });
            Send(maximize, "setFrameOrigin:", new CGPoint { X = x + 2 * pitch, Y = y });
        }
        var left = Rect(close, "frame").X;
        controls = (int)Math.Ceiling((Rect(maximize, "frame").X + button.Width + left) / zoom);
        WindowState();
    }

    internal (bool Visible, double Middle, double Left) ButtonsReport()
    {
        var close = Send(window, "standardWindowButton:", 0);
        if (close == 0) return (false, 0, 0);
        // The button's frame in window coordinates, whose origin is at the bottom left.
        var inWindow = Rect(Send(close, "superview"), "convertRect:toView:", Rect(close, "frame"), 0);
        var height = Rect(window, "frame").Height;
        return (!Bool(close, "isHiddenOrHasHiddenAncestor"), height - (inWindow.Y + inWindow.Height / 2), inWindow.X);
    }

    // The press that started the page's drag moves the window, as the title bar would: AppKit tracks the mouse from there.
    private void BeginMove()
    {
        if (lastMouseDown == 0 || (Send(Class("NSEvent"), "pressedMouseButtons") & 1) == 0) return;
        Send(window, "performWindowDragWithEvent:", lastMouseDown);
    }

    // Only the document navigates the page; user-initiated web and mail links open in the default application.
    private void DecidePolicy(nint action, nint decisionHandler)
    {
        var url = UrlText(Send(Send(action, "request"), "URL")) ?? "";
        var mainFrame = Send(action, "targetFrame") is not 0 and var frame && Bool(frame, "isMainFrame");
        if (url == DocumentUrl && mainFrame) { Invoke(decisionHandler, 1); return; } // WKNavigationActionPolicyAllow
        // Subframes may load the app's own resources, and about:blank and srcdoc frames stay in the page.
        if (!mainFrame && (url.StartsWith(Origin, StringComparison.Ordinal) || url.StartsWith("about:", StringComparison.Ordinal))) { Invoke(decisionHandler, 1); return; }
        Invoke(decisionHandler, 0); // Cancel
        if (Send(action, "navigationType") == 0) OpenExternal(url); // WKNavigationTypeLinkActivated: a user's click
    }
    private void OpenExternal(string uri)
    {
        var isWeb = uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        if (!isWeb && !uri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return;
        if (uri.AsSpan().IndexOfAny('"', '\r', '\n') >= 0) return;
        if (LinkOpening?.Invoke(uri) == false) return;
        MacShell.OpenUrl(uri); // As on Windows, a link nothing can open is not the page's failure.
    }

    private void Committed() { loaded = true; }
    private void Finished()
    {
        stage = "Running";
        // Before showing: a window shown without a first responder picks the view as Tab would, and WebKit then focuses the
        // page's first element, with its focus ring.
        Send(window, "makeFirstResponder:", view);
        if (!StartHidden && !shown) Show(ShowNormal);
        PlaceButtons(); WindowState(); ClientSize();
        events?.Loaded();
    }
    private void NavigationFailed(nint error)
    {
        // A cancelled load (NSURLErrorCancelled, or WebKit's "frame load interrupted" 102) is a navigation the policy refused.
        var code = ErrorCode(error);
        if (code is -999 or 102) return;
        stage = "Document navigation, " + ErrorText(error);
        Fail(Failed);
    }

    internal void ClientSize()
    {
        if (view == 0 || !loaded) return;
        var viewBounds = Rect(view, "bounds");
        var scale = Double(window, "backingScaleFactor");
        Post($"{{\"kind\":\"client\",\"width\":{(int)Math.Round(viewBounds.Width * scale)},\"height\":{(int)Math.Round(viewBounds.Height * scale)}}}");
    }
    internal void WindowState()
    {
        if (view == 0 || !loaded) return;
        var name = State switch { Helix.WindowState.Minimized => "minimized", Helix.WindowState.Maximized => "maximized", _ => "normal" };
        var active = Bool(window, "isKeyWindow");
        if (name == lastWindowState && active == lastWindowActive && controls == lastControls) return;
        lastWindowState = name; lastWindowActive = active; lastControls = controls;
        Post("{\"kind\":\"window\",\"state\":\"" + name + "\",\"active\":" + (active ? "true" : "false")
            + (controls >= 0 ? ",\"controls\":" + controls : "") + "}");
    }

    // App requests: the document, then application handlers and embedded assets, then the asset folder.
    private void StartTask(nint task)
    {
        stoppedTasks.Remove(task);
        try
        {
            var url = UrlText(Send(Send(task, "request"), "URL")) ?? "";
            if (url == DocumentUrl) { Respond(task, global::System.Text.Encoding.UTF8.GetBytes(html), 200, "text/html; charset=utf-8", "no-store"); return; }
            if (!url.StartsWith(Origin, StringComparison.Ordinal)) { Respond(task, ResourceResponse.NotFound); return; }
            var path = RequestPath(url.AsSpan(Origin.Length));
            if (Resources?.Invoke(task, path) == true) return;
            if (assets.Length != 0) ServeFile(task, path);
            else Respond(task, ResourceResponse.NotFound);
        }
        catch (Exception exception) { Respond(task, ResourceResponse.NotFound); OnError(exception); }
    }
    internal override void Respond(nint request, ResourceResponse response)
    {
        if (disposed || closed) return;
        if (!SystemFrame && response.ContentType.StartsWith("text/css", StringComparison.Ordinal)) ReportRegions(global::System.Text.Encoding.UTF8.GetString(response.Content.Span));
        Respond(request, response.Content.Span, response.StatusCode, response.ContentType, response.CacheControl);
    }
    private void Respond(nint task, ReadOnlySpan<byte> bytes, int status, string contentType, string cacheControl)
    {
        // A task WebKit stopped (its page went away) throws on every call.
        if (stoppedTasks.Contains(task) || closed) return;
        var pool = objc_autoreleasePoolPush();
        try
        {
            var headers = Dictionary([Str("Content-Type"), Str("Cache-Control"), Str("Content-Length")],
                [Str(contentType), Str(cacheControl), Str(bytes.Length.ToString(global::System.Globalization.CultureInfo.InvariantCulture))]);
            var url = Send(Send(task, "request"), "URL");
            var response = Autorelease(Send(Send(Class("NSHTTPURLResponse"), "alloc"), "initWithURL:statusCode:HTTPVersion:headerFields:", url, status, Str("HTTP/1.1"), headers));
            Send(task, "didReceiveResponse:", response);
            Send(task, "didReceiveData:", Data(bytes));
            Send(task, "didFinish");
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    /// <summary>Tells the page the app-region rules of a style sheet it loads, which WebKit's CSS parser would drop.</summary>
    private void ReportRegions(string css)
    {
        var rules = WebKitPage.AppRegions(css);
        if (rules.Count == 0 || view == 0) return;
        var json = new global::System.Text.StringBuilder("[");
        foreach (var (selector, value) in rules)
            json.Append(json.Length > 1 ? "," : "").Append('[').Append(JsonValue.Quote(selector)).Append(",\"").Append(value).Append("\"]");
        var pool = objc_autoreleasePoolPush();
        Send(view, "evaluateJavaScript:completionHandler:", Str("window.__helixRegions?.(" + json.Append(']') + ");window.__helixTitleBar?.()"), 0);
        objc_autoreleasePoolPop(pool);
    }
    /// <summary>A file below the asset folder; anything else, including paths that leave the folder, is a 404.</summary>
    private void ServeFile(nint task, string path)
    {
        var assetRoot = Path.TrimEndingDirectorySeparator(assets) + Path.DirectorySeparatorChar;
        var file = Path.GetFullPath(Path.Combine(assetRoot, path.Replace('\\', '/')));
        if (path.Length == 0 || !file.StartsWith(assetRoot, StringComparison.Ordinal) || !File.Exists(file)) { Respond(task, ResourceResponse.NotFound); return; }
        byte[] bytes;
        try { bytes = File.ReadAllBytes(file); }
        catch (IOException) { Respond(task, ResourceResponse.NotFound); return; }
        var contentType = ResourceResponse.ContentTypeFor(file);
        if (!SystemFrame && contentType.StartsWith("text/css", StringComparison.Ordinal)) ReportRegions(global::System.Text.Encoding.UTF8.GetString(bytes));
        Respond(task, bytes, 200, contentType, "no-cache");
    }
    internal override nint DeferRequest(nint request) => Retain(request);
    internal override void CompleteRequest(nint request, nint deferral)
    {
        if (deferral == 0) return;
        if (pthread_main_np() != 0) { stoppedTasks.Remove(deferral); Release(deferral); }
        else Later(() => { stoppedTasks.Remove(deferral); Release(deferral); });
    }

    private void OnError(Exception exception) => Fail(exception.HResult < 0 ? exception.HResult : Failed);
    private void Fail(int hr)
    {
        if (hr >= 0 || closed || disposed) return;
        result = hr;
        if (window != 0) Send(window, "close");
    }
    // windowWillClose: the window is going; owned windows go with it, as on Windows.
    private void WillClose()
    {
        if (closed) return;
        closed = true;
        foreach (var child in owned.ToArray()) if (!child.closed && child.window != 0) Send(child.window, "close");
        owner?.owned.Remove(this);
        if (modalOwner is { closed: false } previous) { previous.Enable(true); Send(previous.window, "makeKeyAndOrderFront:", 0); }
        try { DetachDesktop(); } catch { }
        if (topLevel) { topLevel = false; openTopLevel--; }
        if (Destroyed is { } destroyed) Defer(destroyed);
        Wake();
    }

    public override void Dispose()
    {
        if (disposed) return;
        foreach (var call in scripts) call.Complete(Abort, "");
        disposed = true;
        automation?.Dispose(); automation = null;
        if (topLevel) { topLevel = false; openTopLevel--; Wake(); }
        if (window != 0)
        {
            var pool = objc_autoreleasePoolPush();
            if (!closed) { closed = true; Send(window, "close"); }
            // The content controller and the configuration keep the handler; the web view and window keep their delegates.
            Send(controller, "removeScriptMessageHandlerForName:", Str("helix"));
            Send(view, "setNavigationDelegate:", 0);
            Send(view, "setUIDelegate:", 0);
            Send(window, "setDelegate:", 0);
            Release(view); Release(window);
            objc_autoreleasePoolPop(pool);
        }
        lock (live) { live.Remove(handler); live.Remove(view); live.Remove(window); }
        Release(handler);
        window = view = controller = handler = 0;
        if (lastMouseDown != 0) { Release(lastMouseDown); lastMouseDown = 0; }
        if (root.IsAllocated) root.Free();
    }
}
