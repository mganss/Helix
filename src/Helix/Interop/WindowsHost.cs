using System.Runtime.InteropServices;
using static Helix.Interop.Win32;
using Abi = Helix.Interop.WebView2Abi;

namespace Helix.Interop;

internal sealed unsafe partial class WindowsHost : IDisposable
{
    private const string DocumentUrl = "https://app.helix.local/index.html";
    private const uint DispatchMessageId = 0x8000 + 71;
    private const int HtClient = 1, HtCaption = 2;
    private const uint SysMinimize = 0xF020, SysMaximize = 0xF030, SysClose = 0xF060, SysRestore = 0xF120, SysKeyMenu = 0xF100;
    private const int Abort = unchecked((int)0x80004004);
    private readonly string html, script, assets, userData;
    private readonly string? iconPath;
    private readonly bool devTools;
    private readonly int minimumWidth, minimumHeight;
    private nint largeIcon, smallIcon, web11;
    private readonly delegate* unmanaged[Cdecl]<nint, char*, void> message;
    private readonly delegate* unmanaged[Cdecl]<nint, void> dispatch;
    private readonly nint state;
    private readonly List<(nint Instance, int RemoveSlot, long Token)> subscriptions = [];
    private readonly List<ScriptCall> scripts = [];
    private GCHandle root;
    private nint window, environment, controller, composition, nonClient, device, target, visual, web, backgroundBrush;
    private bool trackingMouse;
    private int viewportWidth = -1, viewportHeight = -1;
    private uint backgroundArgb;
    private double zoom = 1;
    private bool interactiveSizing;
    private long lastViewportUpdate;
    private bool controllerClosed;
    private int sizeMode = -1;
    private string? lastWindowState;
    private bool lastWindowActive;
    private bool closed, disposed, initializedCom, dpiAware;
    // The thread's DPI awareness before its first window, restored when its last window is gone, not when the first one
    // that set it closes while others are open.
    [ThreadStatic] private static int dpiAwareHosts;
    [ThreadStatic] private static nint previousDpiContext;
    private int result;
    private int initialShow = 1;
    private DropTarget? dropTarget;
    internal bool Resizable { get; set; } = true;
    internal bool SystemFrame { get; set; }
    internal bool StartHidden { get; set; }
    /// <summary>The backdrop asked for, and after <see cref="Create"/> the one in effect: None where Windows refused it.</summary>
    internal WindowBackdrop Backdrop { get; set; }
    internal int? DebuggingPort { get; set; }
    internal string Stage { get; private set; } = "Environment creation";
    internal nint Handle => GCHandle.ToIntPtr(root);

    internal WindowsHost(string html, string script, string assets, string userData, int minimumWidth, int minimumHeight, bool devTools, string? iconPath,
        delegate* unmanaged[Cdecl]<nint, char*, void> message, delegate* unmanaged[Cdecl]<nint, void> dispatch, nint state)
    {
        this.html = html; this.script = script; this.assets = assets; this.userData = userData;
        this.devTools = devTools; this.iconPath = iconPath;
        this.minimumWidth = minimumWidth; this.minimumHeight = minimumHeight;
        this.message = message; this.dispatch = dispatch; this.state = state;
    }
    internal nint Create(string title, int width, int height, nint owner = 0)
    {
        Com.Check(OleInitialize(0)); initializedCom = true; // An STA with OLE, which drag and drop needs.
        var previous = SetThreadDpiAwarenessContext(-4);
        if (dpiAwareHosts++ == 0) previousDpiContext = previous;
        dpiAware = true;
        root = GCHandle.Alloc(this);
        const string className = "Helix.WebView2.Window.CSharp";
        fixed (char* name = className)
        {
            var klass = new WindowClass { Size = (uint)sizeof(WindowClass), Style = 8, Procedure = &Procedure,
                Instance = GetModuleHandle(null), Cursor = LoadCursor(0, 32512), ClassName = name };
            if (RegisterClassEx(klass) == 0 && Marshal.GetLastPInvokeError() != 1410)
                throw new InvalidOperationException($"RegisterClassEx failed: {Marshal.GetLastPInvokeError()}");
            var dpi = GetDpiForSystem();
            // Custom frame: WS_POPUP | WS_THICKFRAME | WS_SYSMENU | min/max boxes | WS_CLIPCHILDREN | WS_CLIPSIBLINGS. The system
            // frame swaps WS_POPUP for WS_CAPTION, and a fixed-size one also drops WS_THICKFRAME. A fixed-size window has no maximize
            // box. Owned windows stay above their owner and get no taskbar button of their own (no WS_EX_APPWINDOW).
            var style = SystemFrame ? Resizable ? 0x06CF0000u : 0x06CA0000u : Resizable ? 0x860F0000u : 0x860E0000u;
            var extended = owner == 0 ? 0x40000u : 0u;
            // Width and height are the page's size, so a system frame is added around them.
            var bounds = new Rect { Right = MulDiv(width, (int)dpi, 96), Bottom = MulDiv(height, (int)dpi, 96) };
            if (SystemFrame) AdjustWindowRectExForDpi(ref bounds, style, 0, extended, dpi);
            window = CreateWindowEx(extended, className, title, style,
                int.MinValue, int.MinValue, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, owner, 0, klass.Instance, Handle);
        }
        if (window == 0) throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastPInvokeError()}");
        if (owner == 0) { topLevel = true; openTopLevel++; }
        SetIcons();
        if (Backdrop != WindowBackdrop.None) ApplyBackdrop();
        if (!SystemFrame && Backdrop == WindowBackdrop.None) DwmExtendFrameIntoClientArea(window, new Margins { Left = 1, Right = 1, Top = 1, Bottom = 1 });
        SetWindowPos(window, 0, 0, 0, 0, 0, 0x37);
        return Handle;
    }
    private void SetIcons()
    {
        // An explicit .ico file, else the executable's first icon group (from <ApplicationIcon>).
        if (iconPath is not null)
        {
            var file = Path.GetFullPath(iconPath);
            largeIcon = LoadImage(0, file, 1, GetSystemMetrics(11), GetSystemMetrics(12), 0x10);
            smallIcon = LoadImage(0, file, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0x10);
        }
        else if (Environment.ProcessPath is { } exe)
        {
            nint large = 0, small = 0;
            if (ExtractIconEx(exe, 0, &large, &small, 1) != 0) { largeIcon = large; smallIcon = small; }
        }
        if (largeIcon != 0) SendMessage(window, 0x80, 1, largeIcon);
        if (smallIcon != 0) SendMessage(window, 0x80, 0, smallIcon);
    }
    // Only user-initiated web and mail links leave the app, and only to the default browser or mail client.
    private void OpenExternal(string uri)
    {
        // A prefix check, not System.Uri, keeps the static executable small. The shell parses the URL itself.
        var isWeb = uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        if (!isWeb && !uri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return;
        if (isWeb && uri.AsSpan(uri.IndexOf("//", StringComparison.Ordinal) + 2).StartsWith("app.helix.local", StringComparison.OrdinalIgnoreCase)) return;
        if (uri.AsSpan().IndexOfAny('"', '\r', '\n') >= 0) return;
        if (LinkOpening?.Invoke(uri) == false) return;
        ShellExecute(window, "open", uri, null, null, 1);
    }
    /// <summary>Asked before a link opens outside the app; false keeps it closed.</summary>
    internal Func<string, bool>? LinkOpening { get; set; }
    /// <summary>The browser settings in effect, read back from WebView2 (for tests).</summary>
    internal (bool Autofill, bool PasswordSaving, bool ContextMenus, bool DevTools) ReadSettings()
    {
        var settings = Com.GetPointer(web, Abi.WebView.get_Settings);
        var settings4 = Com.Query(settings, Abi.Settings4.Iid);
        try
        {
            return (Com.GetInt(settings4, Abi.Settings4.get_IsGeneralAutofillEnabled) != 0, Com.GetInt(settings4, Abi.Settings4.get_IsPasswordAutosaveEnabled) != 0,
                Com.GetInt(settings, Abi.Settings.get_AreDefaultContextMenusEnabled) != 0, Com.GetInt(settings, Abi.Settings.get_AreDevToolsEnabled) != 0);
        }
        finally { Com.Release(ref settings4); Com.Release(ref settings); }
    }
    internal void SetBackground(uint argb)
    {
        backgroundArgb = argb | 0xFF000000;
        var brush = CreateSolidBrush(((argb >> 16) & 255) | (argb & 0xFF00) | ((argb & 255) << 16));
        if (brush == 0) throw new InvalidOperationException("Could not create the window background brush.");
        if (backgroundBrush != 0) DeleteObject(backgroundBrush);
        backgroundBrush = brush;
    }
    internal int Run()
    {
        try { Start(); } catch (Exception exception) { OnError(exception); }
        while (openTopLevel > 0)
        {
            var status = GetMessage(out var nativeMessage, 0, 0, 0);
            if (status <= 0)
            {
                if (status < 0) result = unchecked((int)(0x80070000u | (uint)Marshal.GetLastPInvokeError()));
                break;
            }
            TranslateMessage(nativeMessage); DispatchMessage(nativeMessage);
            RunDeferred();
        }
        RunDeferred();
        return result;
    }
    private void Start()
    {
        using var callback = new ComCallback(Abi.CreateCoreWebView2EnvironmentCompletedHandler.Iid, (int status, nint value) =>
        {
            RestoreBrowserArguments();
            if (disposed) return;
            Com.Check(status); environment = Com.Query(value, Abi.Environment3.Iid);
            Stage = "Composition controller creation";
            using var completed = new ComCallback(Abi.CreateCoreWebView2CompositionControllerCompletedHandler.Iid, (int hr, nint value) =>
            {
                if (disposed) return;
                Com.Check(hr); Com.AddRef(value); composition = value; controller = Com.Query(value, Abi.Controller.Iid); nonClient = Com.Query(value, Abi.CompositionController4.Iid); ConfigureComposition(); Configure();
            }, OnError);
            Com.Check(((delegate* unmanaged[Stdcall]<nint,nint,nint,int>)Com.Method(environment, Abi.Environment3.CreateCoreWebView2CompositionController))(environment, window, completed.Pointer));
        }, OnError);
        // The loader reads extra browser arguments from this variable (Helix passes no options object). It is set only while the
        // browser starts, so processes the app launches later do not inherit the debugging port.
        if (DebuggingPort is { } port)
        {
            previousArguments = Environment.GetEnvironmentVariable(BrowserArguments);
            Environment.SetEnvironmentVariable(BrowserArguments, (previousArguments is { Length: > 0 } user ? user + " " : "")
                + $"--remote-debugging-port={port} --remote-allow-origins=http://127.0.0.1:{port}");
            argumentsSet = true;
        }
        try { Com.Check(CreateCoreWebView2EnvironmentWithOptions(null, userData, 0, callback.Pointer)); }
        catch { RestoreBrowserArguments(); throw; }
    }
    private const string BrowserArguments = "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS";
    private string? previousArguments;
    private bool argumentsSet;
    private void RestoreBrowserArguments()
    {
        if (!argumentsSet) return;
        argumentsSet = false;
        Environment.SetEnvironmentVariable(BrowserArguments, previousArguments);
    }
    private void ConfigureComposition()
    {
        var iid = new Guid("C37EA93A-E7AA-450D-B16F-9746CB0407F3");
        Com.Check(DCompositionCreateDevice(0, iid, out device));
        fixed (nint* result = &target)
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)Com.Method(device, 6))(device, window, 1, result));
        fixed (nint* result = &visual)
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Com.Method(device, 7))(device, result));
        Com.Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Com.Method(target, 3))(target, visual));
        Com.Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Com.Method(composition, Abi.CompositionController.put_RootVisualTarget))(composition, visual));
        Com.Check(Com.Call(device, 3));
        Subscribe(composition, Abi.CompositionController.add_CursorChanged, Abi.CompositionController.remove_CursorChanged,
            Abi.CursorChangedEventHandler.Iid, _ => UpdateCursor());
        // Drops (files from Explorer, and drags inside the page) reach the WebView only through the host window.
        if (Com.TryQuery(composition, Abi.CompositionController3.Iid, out var controller3) >= 0)
        {
            try
            {
                dropTarget = new DropTarget(window, controller3, OnError);
                if (RegisterDragDrop(window, dropTarget.Pointer) < 0) { dropTarget.Release(); dropTarget = null; }
            }
            finally { Com.Release(ref controller3); }
        }
    }
    private void UpdateCursor()
    {
        if (composition != 0) SetCursor(Com.GetPointer(composition, Abi.CompositionController.get_Cursor));
    }
    private void Configure()
    {
        Stage = "Controller interfaces";
        web = Com.GetPointer(controller, Abi.Controller.get_CoreWebView2);
        SetWebBackground();
        if (zoom != 1) ApplyZoom();
        Stage = "WebView2 non-client settings";
        var settings = Com.GetPointer(web, Abi.WebView.get_Settings);
        try
        {
            // app-region drag areas exist only in a custom frame; with the system frame the caption is the only drag area.
            if (!SystemFrame)
            {
                var settings9 = Com.Query(settings, Abi.Settings9.Iid);
                try { Com.Check(Com.SetInt(settings9, Abi.Settings9.put_IsNonClientRegionSupportEnabled, 1)); }
                finally { Com.Release(ref settings9); }
            }
            Com.Check(Com.SetInt(settings, Abi.Settings.put_AreHostObjectsAllowed, 0));
            Com.Check(Com.SetInt(settings, Abi.Settings.put_AreDevToolsEnabled, devTools ? 1 : 0));
            // Edit menus (cut/copy/paste, spelling) stay available on text fields; other targets show none
            // unless dev tools are on. Without ContextMenuRequested support, menus stay off entirely.
            if (Com.TryQuery(web, Abi.WebView11.Iid, out var extended11) >= 0) web11 = extended11;
            Com.Check(Com.SetInt(settings, Abi.Settings.put_AreDefaultContextMenusEnabled, web11 != 0 ? 1 : 0));
            if (web11 != 0)
                Subscribe(web11, Abi.WebView11.add_ContextMenuRequested, Abi.WebView11.remove_ContextMenuRequested, Abi.ContextMenuRequestedEventHandler.Iid, args =>
                {
                    if (devTools) return;
                    var target = Com.GetPointer(args, Abi.ContextMenuRequestedEventArgs.get_ContextMenuTarget);
                    try { if (Com.GetInt(target, Abi.ContextMenuTarget.get_IsEditable) != 0) return; }
                    finally { Com.Release(ref target); }
                    Com.Check(Com.SetInt(args, Abi.ContextMenuRequestedEventArgs.put_Handled, 1));
                });
            Com.Check(Com.SetInt(settings, Abi.Settings.put_IsStatusBarEnabled, 0));
            Com.Check(Com.SetInt(settings, Abi.Settings.put_IsZoomControlEnabled, 0));
            OptionalSetting(settings, Abi.Settings3.Iid, Abi.Settings3.put_AreBrowserAcceleratorKeysEnabled, 0);
            OptionalSetting(settings, Abi.Settings5.Iid, Abi.Settings5.put_IsPinchZoomEnabled, 0);
            // Browser autofill and password prompts do not belong on an application's own forms.
            OptionalSetting(settings, Abi.Settings4.Iid, Abi.Settings4.put_IsPasswordAutosaveEnabled, 0);
            OptionalSetting(settings, Abi.Settings4.Iid, Abi.Settings4.put_IsGeneralAutofillEnabled, 0);
        }
        finally { Com.Release(ref settings); }
        Subscribe(controller, Abi.Controller.add_AcceleratorKeyPressed, Abi.Controller.remove_AcceleratorKeyPressed, Abi.AcceleratorKeyPressedEventHandler.Iid, args =>
        {
            var key = Com.GetInt(args, Abi.AcceleratorKeyPressedEventArgs.get_VirtualKey);
            if (MenuKeys is { } menuKeys && menuKeys(Com.GetInt(args, Abi.AcceleratorKeyPressedEventArgs.get_KeyEventKind), key, Com.GetPointer(args, Abi.AcceleratorKeyPressedEventArgs.get_KeyEventLParam)))
            {
                Com.Check(Com.SetInt(args, Abi.AcceleratorKeyPressedEventArgs.put_Handled, 1));
                return;
            }
            if (devTools && key == 123 && Com.GetInt(args, Abi.AcceleratorKeyPressedEventArgs.get_KeyEventKind) == 0)
            {
                Com.Check(Com.SetInt(args, Abi.AcceleratorKeyPressedEventArgs.put_Handled, 1));
                Com.Check(Com.Call(web, Abi.WebView.OpenDevToolsWindow));
                return;
            }
            if (Com.GetInt(args, Abi.AcceleratorKeyPressedEventArgs.get_KeyEventKind) == 2 && key is 32 or 115)
            {
                Com.Check(Com.SetInt(args, Abi.AcceleratorKeyPressedEventArgs.put_Handled, 1));
                PostMessage(window, 0x112, key == 115 ? SysClose : SysKeyMenu, key == 32 ? 32 : 0);
            }
        });
        Subscribe(web, Abi.WebView.add_NavigationStarting, Abi.WebView.remove_NavigationStarting, Abi.NavigationStartingEventHandler.Iid, args =>
        {
            var uri = Com.GetString(args, Abi.NavigationStartingEventArgs.get_Uri);
            var allowed = uri == DocumentUrl;
            Trace(allowed ? "Navigation allowed" : "Navigation blocked");
            Com.Check(Com.SetInt(args, Abi.NavigationStartingEventArgs.put_Cancel, allowed ? 0 : 1));
            if (!allowed && Com.GetInt(args, Abi.NavigationStartingEventArgs.get_IsUserInitiated) != 0) OpenExternal(uri);
        });
        Subscribe(web, Abi.WebView.add_NewWindowRequested, Abi.WebView.remove_NewWindowRequested, Abi.NewWindowRequestedEventHandler.Iid, args =>
        {
            Com.Check(Com.SetInt(args, Abi.NewWindowRequestedEventArgs.put_Handled, 1));
            if (Com.GetInt(args, Abi.NewWindowRequestedEventArgs.get_IsUserInitiated) != 0)
                OpenExternal(Com.GetString(args, Abi.NewWindowRequestedEventArgs.get_Uri));
        });
        Subscribe(web, Abi.WebView.add_PermissionRequested, Abi.WebView.remove_PermissionRequested, Abi.PermissionRequestedEventHandler.Iid,
            args => Com.Check(Com.SetInt(args, Abi.PermissionRequestedEventArgs.put_State, 2)));
        Subscribe(web, Abi.WebView.add_WebMessageReceived, Abi.WebView.remove_WebMessageReceived, Abi.WebMessageReceivedEventHandler.Iid, Receive);
        Subscribe(web, Abi.WebView.add_WindowCloseRequested, Abi.WebView.remove_WindowCloseRequested, Abi.WindowCloseRequestedEventHandler.Iid,
            _ => PostMessage(window, 0x10, 0, 0));
        Subscribe(web, Abi.WebView.add_WebResourceRequested, Abi.WebView.remove_WebResourceRequested, Abi.WebResourceRequestedEventHandler.Iid, args =>
        {
            var request = Com.GetPointer(args, Abi.WebResourceRequestedEventArgs.get_Request);
            string uri;
            try { uri = Com.GetString(request, Abi.WebResourceRequest.get_Uri); }
            finally { Com.Release(ref request); }
            if (uri == DocumentUrl) { Respond(args, System.Text.Encoding.UTF8.GetBytes(html), 200, "text/html; charset=utf-8", "no-store"); return; }
            if (!uri.StartsWith(Origin, StringComparison.Ordinal)) return;
            // Application handlers and embedded assets first, then the asset folder.
            var path = RequestPath(uri.AsSpan(Origin.Length));
            if (Resources?.Invoke(args, path) == true) return;
            if (assets.Length != 0) ServeFile(args, path);
        });
        fixed (char* filter = Resources is null && assets.Length == 0 ? DocumentUrl : Origin + "*")
            Com.Check(((delegate* unmanaged[Stdcall]<nint,char*,int,int>)Com.Method(web, Abi.WebView.AddWebResourceRequestedFilter))(web,filter,0));
        Subscribe(web, Abi.WebView.add_NavigationCompleted, Abi.WebView.remove_NavigationCompleted, Abi.NavigationCompletedEventHandler.Iid, args =>
        {
            if (Com.GetInt(args, Abi.NavigationCompletedEventArgs.get_IsSuccess) == 0)
            {
                var error = Com.GetInt(args, Abi.NavigationCompletedEventArgs.get_WebErrorStatus);
                if (error != 14) { Stage = $"Document navigation, WebErrorStatus={error}"; Fail(unchecked((int)0x80004005)); }
                return;
            }
            Trace("Navigation succeeded"); WindowState(); ClientSize();
            if (!StartHidden) ShowWindow(window, initialShow);
            Com.Check(Com.SetInt(controller, Abi.Controller.MoveFocus, 1));
        });
        Stage = "Bridge registration";
        using var registered = new ComCallback(Abi.AddScriptToExecuteOnDocumentCreatedCompletedHandler.Iid, (int hr, nint _) =>
        {
            if (disposed) return;
            Com.Check(hr); Stage = "Document navigation"; Com.Check(Com.String(web, Abi.WebView.Navigate, DocumentUrl));
        }, OnError);
        Com.Check(Com.StringCallback(web, Abi.WebView.AddScriptToExecuteOnDocumentCreated, script, registered.Pointer));
        Resize(); Com.Check(Com.SetInt(controller, Abi.Controller.put_IsVisible, 1));
    }
    private const string Origin = "https://app.helix.local/";
    /// <summary>Answers requests below the app origin other than the document, given the request's event arguments and the
    /// decoded path after the origin, by calling <see cref="Respond(nint, ResourceResponse)"/> now or after <see cref="Defer"/>.
    /// False means not handled, and the asset folder is tried next. Set before the window starts.</summary>
    internal Func<nint, string, bool>? Resources { get; set; }
    internal void Respond(nint args, ResourceResponse response)
    {
        if (disposed || closed) return;
        Respond(args, response.Content.ToArray(), response.StatusCode, response.ContentType, response.CacheControl);
    }
    /// <summary>Keeps a request open after the event returns; returns the deferral to pass to <see cref="Complete"/>.</summary>
    internal nint Defer(nint args)
    {
        Com.AddRef(args);
        return Com.GetPointer(args, Abi.WebResourceRequestedEventArgs.GetDeferral);
    }
    internal static void Complete(nint args, nint deferral)
    {
        Com.Call(deferral, Abi.Deferral.Complete);
        Com.Release(ref deferral);
        Com.Release(ref args);
    }
    private void Respond(nint args, byte[] bytes, int status, string contentType, string cacheControl)
    {
        nint stream;
        fixed (byte* data = bytes) stream = SHCreateMemStream(data, (uint)bytes.Length);
        if (stream == 0) throw new OutOfMemoryException();
        Respond(args, stream, status, contentType, cacheControl);
    }
    /// <summary>A file below the asset folder, streamed from disk; anything else, including paths that leave the folder, is a 404.</summary>
    private void ServeFile(nint args, string path)
    {
        var root = Path.TrimEndingDirectorySeparator(assets) + Path.DirectorySeparatorChar;
        var file = Path.GetFullPath(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));
        nint stream = 0;
        if (path.Length == 0 || !file.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)
            || SHCreateStreamOnFileEx(file, 0x40, 0x80, 0, 0, out stream) < 0) // STGM_READ | STGM_SHARE_DENY_NONE
        {
            Respond(args, ResourceResponse.NotFound.Content.ToArray(), 404, ResourceResponse.NotFound.ContentType, "no-cache");
            return;
        }
        Respond(args, stream, 200, ResourceResponse.ContentTypeFor(file), "no-cache");
    }
    /// <summary>The percent-decoded path after the origin, without query or fragment.</summary>
    internal static string RequestPath(ReadOnlySpan<char> rest)
    {
        var end = rest.IndexOfAny('?', '#');
        if (end >= 0) rest = rest[..end];
        if (!rest.Contains('%')) return rest.ToString();
        var bytes = new List<byte>(rest.Length);
        for (var i = 0; i < rest.Length; i++)
        {
            if (rest[i] == '%' && i + 2 < rest.Length && byte.TryParse(rest.Slice(i + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out var value)) { bytes.Add(value); i += 2; }
            else bytes.AddRange(System.Text.Encoding.UTF8.GetBytes(rest.Slice(i, 1).ToString()));
        }
        return System.Text.Encoding.UTF8.GetString(bytes.ToArray());
    }
    private void Respond(nint args, nint stream, int status, string contentType, string cacheControl)
    {
        nint response = 0;
        try
        {
            fixed (char* reason = status == 200 ? "OK" : status == 404 ? "Not Found" : "Error", headers = $"Content-Type: {contentType}\r\nCache-Control: {cacheControl}")
                Com.Check(((delegate* unmanaged[Stdcall]<nint,nint,int,char*,char*,nint*,int>)Com.Method(environment, Abi.Environment3.CreateWebResourceResponse))(environment,stream,status,reason,headers,&response));
            Com.Check(Com.SetPointer(args, Abi.WebResourceRequestedEventArgs.put_Response, response));
        }
        finally { Com.Release(ref response); Com.Release(ref stream); }
    }
    private static void OptionalSetting(nint settings, Guid iid, int slot, int value)
    {
        if (Com.TryQuery(settings, iid, out var extended) < 0) return;
        try { Com.Check(Com.SetInt(extended, slot, value)); } finally { Com.Release(ref extended); }
    }
    private void Subscribe(nint instance, int addSlot, int removeSlot, Guid iid, Action<nint> action)
    {
        using var callback = new ComCallback(iid, (nint _, nint args) => { if (!disposed && !closed) action(args); }, OnError);
        subscriptions.Add((instance, removeSlot, Com.AddEvent(instance, addSlot, callback.Pointer)));
    }
    private void Receive(nint args)
    {
        if (Com.GetString(args, Abi.WebMessageReceivedEventArgs.get_Source) != DocumentUrl) return;
        if (Com.TryGetString(args, Abi.WebMessageReceivedEventArgs.TryGetWebMessageAsString, out var text) >= 0)
        {
            if (text == "window:minimize") Command(1);
            else if (text == "window:maximize") Command(2);
            else if (text == "window:close") Command(3);
            else if (text == "window:menu") Command(4);
        }
        else
        {
            text = Com.GetString(args, Abi.WebMessageReceivedEventArgs.get_WebMessageAsJson);
            if (text.Length > 1024 * 1024) return;
            // Files sent with postMessageWithAdditionalObjects (dropped or picked in the page) carry their real paths.
            if (FilePaths(args) is { Length: > 0 } files && text.StartsWith('{')) text = "{\"files\":" + files + "," + text[1..];
            fixed (char* json = text) message(state, json);
        }
    }
    /// <summary>The paths of ICoreWebView2File objects attached to a web message, as a JSON array, or null.</summary>
    private static string? FilePaths(nint args)
    {
        if (Com.TryQuery(args, Abi.WebMessageReceivedEventArgs2.Iid, out var args2) < 0) return null;
        nint objects = 0;
        try
        {
            objects = Com.GetPointer(args2, Abi.WebMessageReceivedEventArgs2.get_AdditionalObjects);
            if (objects == 0) return null;
            var count = Com.GetInt(objects, Abi.ObjectCollectionView.get_Count);
            if (count == 0) return null;
            var json = new System.Text.StringBuilder("[");
            for (var i = 0; i < count; i++)
            {
                nint item = 0, file = 0;
                try
                {
                    Com.Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Com.Method(objects, Abi.ObjectCollectionView.GetValueAtIndex))(objects, (uint)i, &item));
                    if (item == 0 || Com.TryQuery(item, Abi.File.Iid, out file) < 0) continue;
                    if (json.Length > 1) json.Append(',');
                    json.Append('"');
                    // A small escaper instead of JsonEncodedText, whose encoders would grow every executable.
                    foreach (var c in Com.GetString(file, Abi.File.get_Path))
                        if (c is '"' or '\\') json.Append('\\').Append(c);
                        else if (c < ' ') json.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                        else json.Append(c);
                    json.Append('"');
                }
                finally { Com.Release(ref file); Com.Release(ref item); }
            }
            return json.Append(']').ToString();
        }
        finally { Com.Release(ref objects); Com.Release(ref args2); }
    }
    private void Resize()
    {
        GetClientRect(window, out var bounds);
        Resize(bounds.Right, bounds.Bottom);
    }
    private void Resize(int width, int height)
    {
        if (controller == 0 || width <= 0 || height <= 0 || (width == viewportWidth && height == viewportHeight)) return;
        var bounds = new Rect { Right = width, Bottom = height };
        Com.Check(((delegate* unmanaged[Stdcall]<nint, Rect, int>)Com.Method(controller, Abi.Controller.put_Bounds))(controller, bounds));

        viewportWidth = width; viewportHeight = height;
        lastViewportUpdate = Environment.TickCount64;
        ClientSize();
    }
    // Chromium rounds its surface up at fractional DPI; the page needs the unclipped native client size.
    private void ClientSize() => Post($"{{\"kind\":\"client\",\"width\":{viewportWidth},\"height\":{viewportHeight}}}");
    private void WindowState()
    {
        if (web == 0) return;
        var name = IsIconic(window) != 0 ? "minimized" : IsZoomed(window) != 0 ? "maximized" : "normal";
        var active = GetForegroundWindow() == window;
        if (name == lastWindowState && active == lastWindowActive) return;
        lastWindowState = name; lastWindowActive = active;
        Post("{\"kind\":\"window\",\"state\":\"" + name + "\",\"active\":" + (active ? "true" : "false") + "}");
    }
    internal int Post(string json) => closed || disposed ? 0 : web != 0 ? Com.String(web, Abi.WebView.PostWebMessageAsJson, json) : unchecked((int)0x8000000A);
    internal void Dispatch() => PostMessage(window, DispatchMessageId, 0, 0);
    internal void Command(int command)
    {
        if (closed || disposed) return;
        if (command == 3) { PostMessage(window, 0x10, 0, 0); return; }
        if (command == 2 && !Resizable) return;
        // Alt+Space: at the window's top-left, as Windows does. Windows places a system frame's menu itself, below the caption icon;
        // the window's rectangle there includes invisible resize borders.
        if (command == 4 && SystemFrame) PostMessage(window, 0x112, SysKeyMenu, ' ');
        else if (command == 4) { GetWindowRect(window, out var r); Menu(new Point(r.Left, r.Top)); }
        else PostMessage(window, 0x112, command switch { 1 => SysMinimize, 2 => IsZoomed(window) != 0 ? SysRestore : SysMaximize, 3 => SysClose, _ => 0 }, 0);
    }
    private void OnError(Exception exception) => Fail(exception is ComFailure failure ? failure.Result : exception.HResult);
    private void Fail(int hr)
    {
        if (hr >= 0 || closed || disposed) return;
        Trace(Stage + $" (0x{hr:X8})"); result = hr; PostMessage(window, 0x10, 0, 0);
    }
    [System.Diagnostics.Conditional("DEBUG")]
    private static void Trace(string text)
    {
        var path = Environment.GetEnvironmentVariable("HELIX_TRACE");
        if (string.IsNullOrEmpty(path)) return;
        var file = CreateFile(path, 4, 3, 0, 4, 0x80, 0);
        if (file == -1) return;
        try { fixed (char* value = text + "\r\n") WriteFile(file, value, (uint)((text.Length + 2) * sizeof(char)), out _, 0); }
        finally { CloseHandle(file); }
    }
    internal void Execute(string code, delegate* unmanaged[Cdecl]<nint, int, char*, void> callback, nint callbackState)
    {
        var call = new ScriptCall(callback, callbackState);
        if (closed || disposed || web == 0) { call.Complete(Abort, ""); return; }
        scripts.RemoveAll(static item => item.Completed); scripts.Add(call);
        using var completed = new ComCallback(Abi.ExecuteScriptCompletedHandler.Iid,
            (int hr, nint json) => call.Complete(hr, json == 0 ? "null" : new string((char*)json)), exception => call.Complete(exception.HResult, ""));
        var status = Com.StringCallback(web, Abi.WebView.ExecuteScript, code, completed.Pointer);
        if (status < 0) call.Complete(status, "");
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
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var call in scripts) call.Complete(Abort, "");
        foreach (var entry in subscriptions) Com.RemoveEvent(entry.Instance, entry.RemoveSlot, entry.Token);
        subscriptions.Clear();
        if (dropTarget is not null) { if (IsWindow(window) != 0) RevokeDragDrop(window); dropTarget.Release(); dropTarget = null; }
        CloseController();
        if (IsWindow(window) != 0) DestroyWindow(window);
        if (backgroundBrush != 0) { DeleteObject(backgroundBrush); backgroundBrush = 0; }
        if (largeIcon != 0) { DestroyIcon(largeIcon); largeIcon = 0; }
        if (smallIcon != 0) { DestroyIcon(smallIcon); smallIcon = 0; }
        Com.Release(ref find); Com.Release(ref web11); Com.Release(ref web); Com.Release(ref nonClient); Com.Release(ref controller); Com.Release(ref composition);
        Com.Release(ref visual); Com.Release(ref target); Com.Release(ref device);
        Com.Release(ref environment);
        if (root.IsAllocated) root.Free();
        if (dpiAware && --dpiAwareHosts == 0 && previousDpiContext != 0) SetThreadDpiAwarenessContext(previousDpiContext);
        if (initializedCom) OleUninitialize();
    }
    private void CloseController()
    {
        if (controller == 0 || controllerClosed) return;
        controllerClosed = true;
        Com.Call(controller, Abi.Controller.Close);
    }
}

