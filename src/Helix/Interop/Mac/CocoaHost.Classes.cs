using System.Runtime.InteropServices;
using static Helix.Interop.Mac.ObjC;

namespace Helix.Interop.Mac;

// The Objective-C classes Helix defines at run time: HelixHost, each window's delegate for AppKit and WebKit; HelixWebView,
// a WKWebView that also reports presses, drops and context menus; HelixAppDelegate for the application. Methods never let a
// managed exception unwind into AppKit.
internal sealed unsafe partial class CocoaHost
{
    private static void DefineClasses()
    {
        var b = BoolType;
        hostClass = DefineClass("HelixHost", "NSObject",
            ["NSWindowDelegate", "WKNavigationDelegate", "WKUIDelegate", "WKScriptMessageHandler", "WKURLSchemeHandler", "NSDraggingSource"],
            [
                ("windowShouldClose:", (nint)(delegate* unmanaged<nint, nint, nint, byte>)&WindowShouldClose, b + "@:@"),
                ("windowWillClose:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowWillClose, "v@:@"),
                ("windowDidResize:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowChanged, "v@:@"),
                ("windowDidMove:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowChanged, "v@:@"),
                ("windowDidMiniaturize:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowChanged, "v@:@"),
                ("windowDidDeminiaturize:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowChanged, "v@:@"),
                ("windowDidEnterFullScreen:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowChanged, "v@:@"),
                ("windowDidExitFullScreen:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowChanged, "v@:@"),
                ("windowDidBecomeKey:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowBecameKey, "v@:@"),
                ("windowDidResignKey:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowChanged, "v@:@"),
                ("windowDidChangeBackingProperties:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowChanged, "v@:@"),
                ("webView:decidePolicyForNavigationAction:decisionHandler:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DecidePolicy, "v@:@@@?"),
                ("webView:didCommitNavigation:", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&DidCommit, "v@:@@"),
                ("webView:didFinishNavigation:", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&DidFinish, "v@:@@"),
                ("webView:didFailProvisionalNavigation:withError:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidFail, "v@:@@@"),
                ("webView:didFailNavigation:withError:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidFail, "v@:@@@"),
                ("webViewWebContentProcessDidTerminate:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&ProcessTerminated, "v@:@"),
                ("webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint>)&CreateWebView, "@@:@@@@"),
                ("webView:runOpenPanelWithParameters:initiatedByFrame:completionHandler:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&RunOpenPanel, "v@:@@@@?"),
                ("webViewDidClose:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&ViewClosed, "v@:@"),
                ("userContentController:didReceiveScriptMessage:", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&MessageReceived, "v@:@@"),
                ("webView:startURLSchemeTask:", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&TaskStarted, "v@:@@"),
                ("webView:stopURLSchemeTask:", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&TaskStopped, "v@:@@"),
                ("helixMenuItem:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MenuItemChosen, "v@:@"),
                ("helixPopupItem:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&PopupItemChosen, "v@:@"),
                ("helixTray:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&TrayClicked, "v@:@"),
                ("printOperationDidRun:success:contextInfo:", (nint)(delegate* unmanaged<nint, nint, nint, byte, nint, void>)&PrintDidRun, "v@:@" + b + "^v"),
                ("draggingSession:sourceOperationMaskForDraggingContext:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nuint>)&DragMask, "Q@:@q"),
                ("draggingSession:endedAtPoint:operation:", (nint)(delegate* unmanaged<nint, nint, nint, CGPoint, nuint, void>)&DragEnded, "v@:@{CGPoint=dd}Q"),
            ]);
        viewClass = DefineClass("HelixWebView", "WKWebView", [],
            [
                ("mouseDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&ViewMouseDown, "v@:@"),
                ("mouseUp:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&ViewMouseUp, "v@:@"),
                ("rightMouseDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&ViewRightMouseDown, "v@:@"),
                ("draggingEntered:", (nint)(delegate* unmanaged<nint, nint, nint, nuint>)&ViewDraggingEntered, "Q@:@"),
                ("willOpenMenu:withEvent:", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&ViewWillOpenMenu, "v@:@@"),
            ]);
        DefineClass("HelixAppDelegate", "NSObject", ["NSApplicationDelegate"],
            [
                ("applicationShouldTerminate:", (nint)(delegate* unmanaged<nint, nint, nint, nuint>)&ShouldTerminate, "Q@:@"),
                ("applicationShouldHandleReopen:hasVisibleWindows:", (nint)(delegate* unmanaged<nint, nint, nint, byte, byte>)&Reopen, b + "@:@" + b),
                ("helixQuit:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Quit, "v@:@"),
                ("helixSystem:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&SystemNotification, "v@:@"),
            ]);
    }

    /// <summary>Runs a method body for the host of a delegate or view, inside an autorelease pool, reporting failures to the host.</summary>
    private static void With(nint key, Action<CocoaHost> body)
    {
        if (Find(key) is not { } host) return;
        var pool = objc_autoreleasePoolPush();
        try { body(host); }
        catch (Exception exception) { host.OnError(exception); }
        finally { objc_autoreleasePoolPop(pool); }
    }

    [UnmanagedCallersOnly]
    private static byte WindowShouldClose(nint self, nint cmd, nint sender)
    {
        if (Find(self) is not { } host) return 1;
        try { return host.events?.Closing() == false ? (byte)0 : (byte)1; }
        catch (Exception exception) { host.OnError(exception); return 1; }
    }
    [UnmanagedCallersOnly] private static void WindowWillClose(nint self, nint cmd, nint notification) => With(self, host => host.WillClose());
    [UnmanagedCallersOnly] private static void WindowChanged(nint self, nint cmd, nint notification) => With(self, host => host.Changed());
    [UnmanagedCallersOnly] private static void WindowBecameKey(nint self, nint cmd, nint notification) => With(self, host => host.BecameKey());
    [UnmanagedCallersOnly] private static void DecidePolicy(nint self, nint cmd, nint webView, nint action, nint decisionHandler)
    {
        if (Find(self) is not { } host) { Invoke(decisionHandler, 0); return; }
        var pool = objc_autoreleasePoolPush();
        try { host.DecidePolicy(action, decisionHandler); }
        catch (Exception exception) { host.OnError(exception); }
        finally { objc_autoreleasePoolPop(pool); }
    }
    [UnmanagedCallersOnly] private static void DidCommit(nint self, nint cmd, nint webView, nint navigation) => With(self, host => host.Committed());
    [UnmanagedCallersOnly] private static void DidFinish(nint self, nint cmd, nint webView, nint navigation) => With(self, host => host.Finished());
    [UnmanagedCallersOnly] private static void DidFail(nint self, nint cmd, nint webView, nint navigation, nint error) => With(self, host => host.NavigationFailed(error));
    [UnmanagedCallersOnly] private static void ProcessTerminated(nint self, nint cmd, nint webView) => With(self, host =>
    {
        host.stage = "Web process, which ended";
        host.Fail(Failed);
    });
    // window.open and target=_blank: no second web view; a user's link opens in the default application.
    [UnmanagedCallersOnly]
    private static nint CreateWebView(nint self, nint cmd, nint webView, nint configuration, nint action, nint features)
    {
        With(self, host => { if (Send(action, "navigationType") == 0) host.OpenExternal(UrlText(Send(Send(action, "request"), "URL")) ?? ""); });
        return 0;
    }
    [UnmanagedCallersOnly] private static void RunOpenPanel(nint self, nint cmd, nint webView, nint parameters, nint frame, nint completion)
    {
        if (Find(self) is not { closed: false } host) { Invoke(completion, 0); return; }
        var pool = objc_autoreleasePoolPush();
        try { host.OpenPanel(parameters, completion); }
        catch (Exception exception) { Invoke(completion, 0); host.OnError(exception); }
        finally { objc_autoreleasePoolPop(pool); }
    }
    [UnmanagedCallersOnly] private static void ViewClosed(nint self, nint cmd, nint webView) => With(self, host => host.Command(3));
    [UnmanagedCallersOnly] private static void MessageReceived(nint self, nint cmd, nint userContentController, nint message) => With(self, host =>
    {
        if (host.closed) return;
        var body = Send(message, "body");
        if (body != 0 && Bool(body, "isKindOfClass:", Class("NSString"))) host.Receive(String(body)!);
    });
    [UnmanagedCallersOnly] private static void TaskStarted(nint self, nint cmd, nint webView, nint task)
    {
        if (Find(self) is not { } host) return;
        var pool = objc_autoreleasePoolPush();
        try { host.StartTask(task); }
        catch (Exception exception) { host.OnError(exception); }
        finally { objc_autoreleasePoolPop(pool); }
    }
    [UnmanagedCallersOnly] private static void TaskStopped(nint self, nint cmd, nint webView, nint task)
    {
        if (Find(self) is { } host) host.stoppedTasks.Add(task);
    }
    [UnmanagedCallersOnly] private static void MenuItemChosen(nint self, nint cmd, nint item) => With(self, host => host.BarChosen((int)Send(item, "tag")));
    [UnmanagedCallersOnly] private static void PopupItemChosen(nint self, nint cmd, nint item) => popupChoice = (int)Send(item, "tag");
    [UnmanagedCallersOnly] private static void TrayClicked(nint self, nint cmd, nint sender) => With(self, host => host.TrayActivated());
    [UnmanagedCallersOnly] private static void PrintDidRun(nint self, nint cmd, nint operation, byte success, nint context)
    {
        var handle = GCHandle.FromIntPtr(context);
        var done = (Action<bool>)handle.Target!;
        handle.Free();
        try { done(success != 0); } catch { }
    }
    [UnmanagedCallersOnly] private static nuint DragMask(nint self, nint cmd, nint session, nint context) => Find(self)?.dragMask ?? 0;
    [UnmanagedCallersOnly] private static void DragEnded(nint self, nint cmd, nint session, CGPoint point, nuint operation) => With(self, host => host.DragDone(operation));

    // The web view: presses start window drags and drags out, drops bring file paths, context menus keep edit commands only.
    [UnmanagedCallersOnly] private static void ViewMouseDown(nint self, nint cmd, nint e)
    {
        if (Find(self) is { } host)
        {
            if (host.lastMouseDown != 0) Release(host.lastMouseDown);
            host.lastMouseDown = Retain(e);
            host.primaryDown = true;
        }
        Super(self, Class("WKWebView"), "mouseDown:", e);
    }
    [UnmanagedCallersOnly] private static void ViewMouseUp(nint self, nint cmd, nint e)
    {
        if (Find(self) is { } host) host.primaryDown = false;
        Super(self, Class("WKWebView"), "mouseUp:", e);
    }
    [UnmanagedCallersOnly] private static void ViewRightMouseDown(nint self, nint cmd, nint e)
    {
        if (Find(self) is { } host) { if (host.lastMouseDown != 0) Release(host.lastMouseDown); host.lastMouseDown = Retain(e); }
        Super(self, Class("WKWebView"), "rightMouseDown:", e);
    }
    [UnmanagedCallersOnly] private static nuint ViewDraggingEntered(nint self, nint cmd, nint info)
    {
        With(self, host => host.DropEntered(info));
        return (nuint)Super(self, Class("WKWebView"), "draggingEntered:", info);
    }
    [UnmanagedCallersOnly] private static void ViewWillOpenMenu(nint self, nint cmd, nint menu, nint e) => With(self, host => host.ContextMenu(menu));

    // The application: Quit closes the windows as their close buttons do; logout and shutdown are the session ending.
    [UnmanagedCallersOnly]
    private static nuint ShouldTerminate(nint self, nint cmd, nint sender)
    {
        var pool = objc_autoreleasePoolPush();
        try { foreach (var host in All()) if (!host.closed && host.topLevel) host.EndSession(SessionEndReason.Logoff); }
        catch { }
        finally { objc_autoreleasePoolPop(pool); }
        return 0; // NSTerminateCancel: Run returns once the windows have closed, and the process ends then.
    }
    [UnmanagedCallersOnly]
    private static byte Reopen(nint self, nint cmd, nint sender, byte visible)
    {
        // A click on the Dock icon brings back a hidden window, as a taskbar click restores one.
        if (visible == 0) With(FirstTopLevel()?.handler ?? 0, host => host.Show(ShowNormal));
        return 1;
    }
    [UnmanagedCallersOnly]
    private static void Quit(nint self, nint cmd, nint sender)
    {
        var pool = objc_autoreleasePoolPush();
        try { foreach (var host in All()) if (!host.closed && host.topLevel) host.RequestClose(); }
        catch { }
        finally { objc_autoreleasePoolPop(pool); }
    }
    [UnmanagedCallersOnly]
    private static void SystemNotification(nint self, nint cmd, nint notification)
    {
        var pool = objc_autoreleasePoolPush();
        try { MacDesktop.Notified(String(Send(notification, "name")) ?? ""); }
        catch { }
        finally { objc_autoreleasePoolPop(pool); }
    }
}
