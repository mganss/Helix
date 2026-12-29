using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Helix.Interop;

namespace Helix;

// Runtime window control, secondary windows, native dialogs and menus, tray, taskbar and theme.
public sealed partial class DesktopWindow : IWindowEvents
{
    private string title = "";
    private bool topmost;
    private TrayIcon? tray;
    private (double? Value, ProgressState State) progress;
    private (int Count, string? File, string Description) badge = (0, null, "");
    private bool owned;
    private SystemTheme? appliedTheme;
    private readonly List<Action<WindowHost>> beforeCreate = [];
    private readonly TaskCompletionSource closedCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private GCHandle self;
    private bool cleanedUp, topLevel;
    private string? instanceId;
    private UiContext? context;
    private WindowHost Host => Native.Get(handle);

    /// <summary>Raised when the window is about to close (close button, Alt+F4, taskbar, <see cref="CloseAsync"/>, and after
    /// <see cref="SessionEnding"/>, when <see cref="WindowClosingEventArgs.Cancel"/> is ignored).</summary>
    public event Action<WindowClosingEventArgs>? Closing;
    /// <summary>Another launch of the app called <see cref="SingleInstance.Claim"/> with these arguments.
    /// The window has already been restored and brought forward; the page renders after the handler.</summary>
    public event Action<string[]>? SecondInstance;
    /// <summary>The Windows theme changed; <see cref="SystemTheme.Current"/> has the new one. The page renders after the handler.</summary>
    public event Action<SystemTheme>? ThemeChanged;
    /// <summary>A user-clicked http, https or mailto link is about to open in the default application. Runs on the UI thread;
    /// the page renders after the handler.</summary>
    public event Action<LinkOpeningEventArgs>? LinkOpening;
    /// <summary>Completes after the window has closed and released its resources.</summary>
    public Task Completion => closedCompletion.Task;

    /// <summary>The title bar text; <see cref="WindowOptions.Title"/> until set.</summary>
    public string Title
    {
        get => title.Length == 0 ? options.Title : title;
        set { title = value; OnHost(host => host.SetTitle(value)); }
    }
    /// <summary>Whether the window stays above other apps' windows.</summary>
    public bool Topmost
    {
        get => topmost;
        set { topmost = value; OnHost(host => host.SetTopmost(value)); }
    }
    /// <summary>Scales the page like browser zoom: 1.25 shows it at 125%. From 0.25 to 5; the default is 1. Users cannot change it.</summary>
    public double Zoom
    {
        get => zoom;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 0.25);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 5.0);
            zoom = value;
            OnHost(host => host.SetZoom(value));
        }
    }
    private double zoom = 1;
    /// <summary>The <see cref="WindowOptions.Backdrop"/> in effect once the window exists: None where Windows has no backdrops.</summary>
    public WindowBackdrop Backdrop => handle == 0 ? WindowBackdrop.None : Host.Backdrop;
    /// <summary>Whether the window is restored, minimized or maximized; Normal before it exists.</summary>
    public WindowState State => handle == 0 ? WindowState.Normal : Host.State;
    /// <summary>Whether the window exists and is shown, not hidden.</summary>
    public bool IsVisible => handle != 0 && Host.IsVisible;
    /// <summary>The outer bounds in device-independent pixels.</summary>
    public WindowBounds Bounds => handle == 0 ? new(0, 0, options.Width, options.Height) : Host.GetBounds();
    /// <summary>Moves and sizes the window; <paramref name="bounds"/> are outer bounds in device-independent pixels.</summary>
    public void SetBounds(WindowBounds bounds) => OnHost(host => host.SetBounds(bounds));
    /// <summary>Centers the window on its monitor's work area.</summary>
    public void Center() => OnHost(host => host.Center());
    /// <summary>Shows a hidden window.</summary>
    public void Show() => OnHost(host => host.Show(WindowHost.ShowNormal));
    /// <summary>Hides the window and its taskbar button; the window keeps running.</summary>
    public void Hide() => OnHost(host => host.Show(WindowHost.ShowHide));
    /// <summary>Minimizes the window.</summary>
    public void Minimize() => OnHost(host => host.Show(WindowHost.ShowMinimized));
    /// <summary>Maximizes the window; does nothing when it is not resizable.</summary>
    public void Maximize() { if (options.Resizable) OnHost(host => host.Show(WindowHost.ShowMaximized)); }
    /// <summary>Restores a minimized or maximized window to its normal size.</summary>
    public void Restore() => OnHost(host => host.Show(WindowHost.ShowRestore));
    /// <summary>Shows, restores and brings the window to the foreground.</summary>
    public void Activate() => OnHost(host => host.Activate());

    /// <summary>Opens this window as another top-level window of the app, with its own taskbar button. It stays open when the
    /// window that opened it closes; <see cref="Run"/> returns after the last one has closed. Call on the UI thread of a
    /// running window, for example inside one of its actions.</summary>
    public void Open()
    {
        if (UiContext.OnThread is null)
            throw new InvalidOperationException("Open a window on the UI thread of a running window, for example inside one of its actions.");
        topLevel = true;
        OpenCore(null, modal: false);
    }
    /// <summary>Opens this window as a secondary window of <paramref name="owner"/>: it stays above the owner, has no taskbar
    /// button of its own, and closes with it. Call on the owner's UI thread, for example inside one of its actions.</summary>
    public void Open(DesktopWindow owner) => OpenCore(owner, modal: false);
    /// <summary>Opens this window modally: <paramref name="owner"/> is disabled until it closes. Completes when it has closed.</summary>
    public Task ShowDialogAsync(DesktopWindow owner)
    {
        OpenCore(owner, modal: true);
        return Completion;
    }
    private void OpenCore(DesktopWindow? owner, bool modal)
    {
        if (owner is not null && (owner.handle == 0 || Environment.CurrentManagedThreadId != owner.uiThread))
            throw new InvalidOperationException("Open a window on its running owner's UI thread, for example inside one of the owner's actions.");
        Begin();
        owned = owner is not null;
        try { CreateNative(owner?.Host); }
        catch { Cleanup(); throw; }
        Host.Destroyed = Cleanup;
        if (modal) Host.BeginModal(owner!.Host);
        Host.Open();
    }

    /// <summary>Answers page requests to <c>https://app.helix.local/&lt;prefix&gt;...</c> with the path after the prefix
    /// (percent-decoded, without query). A null response is a 404. Register before Run; the longest matching prefix wins.</summary>
    public void MapResources(string prefix, Func<string, ResourceResponse?> handler) =>
        MapResources(prefix, (path, _) => Task.FromResult(handler(path)));
    /// <summary>Asynchronous <see cref="MapResources(string, Func{string, ResourceResponse?})"/>; the token ends with the window.</summary>
    public void MapResources(string prefix, Func<string, CancellationToken, Task<ResourceResponse?>> handler)
    {
        if (hasRun) throw new InvalidOperationException("Register resources before Run.");
        resourceHandlers.Add((prefix.TrimStart('/'), handler));
        resourceHandlers.Sort((a, b) => b.Prefix.Length.CompareTo(a.Prefix.Length));
    }
    private readonly List<(string Prefix, Func<string, CancellationToken, Task<ResourceResponse?>> Handler)> resourceHandlers = [];
    private Dictionary<string, string>? embeddedNames;
    private readonly Dictionary<string, ResourceResponse> embeddedCache = new(StringComparer.OrdinalIgnoreCase);
    // Runs inside WebView2's request event on the UI thread. Async answers keep the request open with a deferral and
    // finish on the window's synchronization context, so the COM calls stay on the UI thread. A failed task answers 500.
    private bool AnswerResource(nint args, string path)
    {
        if (ResolveResource(path) is not { } pending) return false;
        var host = Host;
        if (pending.IsCompleted) { host.Respond(args, Outcome(pending)); return true; }
        var deferral = host.DeferRequest(args);
        pending.ContinueWith(completed =>
        {
            try { if (handle != 0) host.Respond(args, Outcome(completed)); }
            catch (Exception e) { Report(e); }
            finally { host.CompleteRequest(args, deferral); }
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return true;
    }
    private static ResourceResponse Outcome(Task<ResourceResponse?> completed) =>
        completed.IsCompletedSuccessfully ? completed.Result ?? ResourceResponse.NotFound : ResourceResponse.ServerError;
    private Task<ResourceResponse?>? ResolveResource(string path)
    {
        foreach (var (prefix, handler) in resourceHandlers)
        {
            if (!path.StartsWith(prefix, StringComparison.Ordinal)) continue;
            try { return handler(path[prefix.Length..], Closed); }
            catch (Exception e) { Report(e); return Task.FromResult<ResourceResponse?>(ResourceResponse.ServerError); }
        }
        if (sourceAssets?.Invoke(path) is { } edited) return Task.FromResult<ResourceResponse?>(edited);
        return options.EmbeddedAssets is { } assembly && Embedded(assembly, path) is { } response ? Task.FromResult<ResourceResponse?>(response) : null;
    }
    // Embedded assets use logical names "helix/<path>" (see build/Helix.targets); folders may use either slash.
    private ResourceResponse? Embedded(System.Reflection.Assembly assembly, string path)
    {
        if (embeddedCache.TryGetValue(path, out var cached)) return cached;
        embeddedNames ??= assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("helix/", StringComparison.Ordinal) || name.StartsWith("helix\\", StringComparison.Ordinal))
            .ToDictionary(name => name[6..].Replace('\\', '/'), name => name, StringComparer.OrdinalIgnoreCase);
        if (!embeddedNames.TryGetValue(path, out var resource) || assembly.GetManifestResourceStream(resource) is not { } stream) return null;
        using (stream)
        {
            var content = new byte[stream.Length];
            stream.ReadExactly(content);
            return embeddedCache[path] = new ResourceResponse(content, ResourceResponse.ContentTypeFor(path));
        }
    }

    /// <summary>Shows a native popup menu at the mouse pointer and returns the chosen entry's id, or null.</summary>
    public Task<string?> ShowMenuAsync(IReadOnlyList<MenuItem> items) => OnUiAsync(() => Host.TrackMenu(items, tray: false));
    /// <summary>Shows a native message box and returns the chosen button. The title defaults to the window's <see cref="Title"/>.</summary>
    public Task<MessageResult> ShowMessageAsync(string text, string? title = null, MessageButtons buttons = MessageButtons.Ok, MessageIcon icon = MessageIcon.None) =>
        OnUiAsync(() => Host.ShowMessage(text, title ?? Title, buttons, icon));
    /// <summary>Returns the chosen file, or null when cancelled.</summary>
    public Task<string?> OpenFileAsync(FileDialogOptions? options = null) =>
        OnUiAsync(() => Host.FileDialog(false, false, false, options ?? new())?[0]);
    /// <summary>Returns the chosen files, or none when cancelled.</summary>
    public Task<string[]> OpenFilesAsync(FileDialogOptions? options = null) =>
        OnUiAsync(() => Host.FileDialog(false, false, true, options ?? new()) ?? []);
    /// <summary>Returns the chosen path, or null when cancelled. Overwriting an existing file is confirmed by the dialog.</summary>
    public Task<string?> SaveFileAsync(FileDialogOptions? options = null) =>
        OnUiAsync(() => Host.FileDialog(true, false, false, options ?? new())?[0]);
    /// <summary>Returns the chosen folder, or null when cancelled.</summary>
    public Task<string?> PickFolderAsync(FileDialogOptions? options = null) =>
        OnUiAsync(() => Host.FileDialog(false, true, false, options ?? new())?[0]);

    /// <summary>Drags files or folders out of the window, as from Explorer, while the mouse button that started the page's drag is
    /// still held: call it from an <c>on:dragstart</c> handler, on an element with <c>draggable="true"</c>. Completes with the
    /// effect the drop target took; <see cref="DragEffect.None"/> when the drag was cancelled, refused, or the button was already
    /// released. Throws when a path does not exist. With <see cref="DragEffect.Move"/> the target moves the files itself.</summary>
    public async Task<DragEffect> StartDragAsync(IReadOnlyList<string> paths, DragEffect allowed = DragEffect.Copy)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) throw new ArgumentException("Pass at least one path.", nameof(paths));
        if ((allowed & (DragEffect.Copy | DragEffect.Move | DragEffect.Link)) == 0 || (allowed & ~(DragEffect.Copy | DragEffect.Move | DragEffect.Link)) != 0)
            throw new ArgumentOutOfRangeException(nameof(allowed), "Allow Copy, Move, Link, or a combination.");
        var full = FullPaths(paths);
        foreach (var path in full)
            if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException($"{path} does not exist.", path);
        if (headless is not null) { headless.Drag(new(full, allowed)); return headless.DragResult & allowed; }
        var drag = await OnUiAsync(() => Host.StartDrag(full, (uint)allowed));
        return (DragEffect)await drag;
    }

    /// <summary>Flashes the taskbar button and title bar until the user switches to the window, to ask for attention.</summary>
    public void Flash() => OnHost(host => host.Flash());

    /// <summary>Shows progress on the taskbar button; null clears it. Values run from 0 to 1.</summary>
    public void SetProgress(double? value, ProgressState state = ProgressState.Normal)
    {
        progress = (value, state);
        OnHost(host => host.SetProgress(state, value));
    }

    /// <summary>Shows a number on the taskbar button, such as an unread count, drawn as a round badge in the accent colour;
    /// 0 or null clears it. Numbers above 99 show as 99+. Windows 10 hides badges while small taskbar buttons are on.</summary>
    public void SetBadge(int? count)
    {
        ThrowIfOwned();
        badge = (Math.Max(count ?? 0, 0), null, count is > 0 ? ShellNative.BadgeText(count.Value) : "");
        OnHost(ApplyBadge);
    }
    /// <summary>Shows an .ico file as the taskbar badge; <paramref name="description"/> is what screen readers announce.</summary>
    public void SetBadge(string iconPath, string description)
    {
        ArgumentException.ThrowIfNullOrEmpty(iconPath);
        ArgumentNullException.ThrowIfNull(description);
        ThrowIfOwned();
        var file = Path.GetFullPath(iconPath);
        if (!File.Exists(file)) throw new FileNotFoundException("The badge icon does not exist.", file);
        badge = (0, file, description);
        OnHost(ApplyBadge);
    }
    private void ThrowIfOwned()
    {
        if (owned) throw new InvalidOperationException("An owned window has no taskbar button; set the badge on its owner.");
    }
    // Also after Explorer recreates the taskbar button and when the accent colour or the window's scaling changes.
    private void ApplyBadge(WindowHost host)
    {
        var (count, file, description) = badge;
        try { if (host.SetBadge(count, file, description)) BadgesApplied++; }
        catch (InvalidOperationException e) { Report(e); }
    }
    /// <summary>For tests: how often the taskbar accepted the badge.</summary>
    internal int BadgesApplied;

    /// <summary>Adds this window's notification-area icon (one per window). Dispose it to remove it.</summary>
    public TrayIcon AddTrayIcon(string tooltip)
    {
        if (tray is not null) throw new InvalidOperationException("The window already has a tray icon.");
        var icon = tray = new TrayIcon(this, tooltip);
        OnHost(host => { host.TrayAdd(tooltip); icon.Added = true; });
        return icon;
    }
    internal bool IsTrayShown(TrayIcon icon) => tray == icon && icon.Added && handle != 0 && Host.TrayShown;
    /// <summary>For tests, on Windows: replaces the notification area's answer to the next adds.</summary>
    internal void SimulateTrayArea(bool? accepts) => OnHost(host => ((WindowsHost)host).TrayAreaForTest = accepts);
    /// <summary>For tests: the host's tray icon state.</summary>
    internal (nint Icon, int Applied, bool Shown) TrayState => handle == 0 ? default : Host.TrayState;
    /// <summary>For tests on Linux: what the X11 window manager reports for the window, or null under Wayland.</summary>
    internal Task<(bool WindowManager, string[] States, int[] IconWidths, (int X, int Y, int Width, int Height)? WorkArea)?> X11ReportForTest() =>
        OnUiAsync(() => OperatingSystem.IsLinux() ? ((Interop.Linux.GtkHost)Host).X11Report() : null);
    internal Task<(string Title, long Level, string Badge, bool StatusItem, string[] MenuBar, WindowBounds WorkArea)?> MacReportForTest() =>
        OnUiAsync(() => OperatingSystem.IsMacOS() ? ((Interop.Mac.CocoaHost)Host).MacReport() : ((string, long, string, bool, string[], WindowBounds)?)null);
    /// <summary>For tests on macOS: whether the window buttons show, the middle of the close button below the window's top and
    /// its left edge, in points.</summary>
    internal Task<(bool Visible, double Middle, double Left)?> MacButtonsForTest() =>
        OnUiAsync(() => OperatingSystem.IsMacOS() ? ((Interop.Mac.CocoaHost)Host).ButtonsReport() : ((bool, double, double)?)null);
    internal void RemoveTray(TrayIcon icon)
    {
        if (tray != icon) return;
        tray = null;
        OnHost(host => host.TrayRemove());
    }

    /// <summary>Registers a system-wide key combination such as <c>"ctrl+alt+space"</c> (helix-probe's <c>press</c> syntax:
    /// ctrl, alt, shift or meta, then a letter, digit, F1-F24 or a named key). The handler runs on the UI thread even while
    /// another app has focus, and the page renders after it. Throws <see cref="InvalidOperationException"/> when another
    /// app already holds the combination, and on Linux under Wayland, which has no hotkeys for apps (X11 does); registered
    /// before <see cref="Run"/> or from another thread, that failure goes to <see cref="UnhandledException"/> instead.
    /// Dispose the result to unregister it.</summary>
    public HotKey AddHotKey(string keys, Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var (modifiers, key) = ParseHotKey(keys);
        var hotKey = new HotKey(this, keys, Interlocked.Increment(ref lastHotKey));
        var throwHere = handle != 0 && Environment.CurrentManagedThreadId == uiThread;
        OnHost(host =>
        {
            if (hotKey.Disposed) return;
            var error = host.RegisterHotKey(hotKey.Id, modifiers, key);
            if (error == 0) { hotKeys[hotKey.Id] = handler; return; }
            var failure = new InvalidOperationException(error == 1409 // ERROR_HOTKEY_ALREADY_REGISTERED
                ? $"The hotkey {keys} is already registered by another app or window."
                : error == 50 ? $"Could not register the hotkey {keys}: system-wide hotkeys are not available on this platform." // ERROR_NOT_SUPPORTED
                : $"Could not register the hotkey {keys} (error {error}).");
            if (throwHere) throw failure;
            Report(failure);
        });
        return hotKey;
    }
    // Hosts unregister a window's hotkeys when it is destroyed, so only Dispose needs to.
    internal void RemoveHotKey(HotKey hotKey) =>
        OnHost(host => { if (hotKeys.Remove(hotKey.Id)) host.UnregisterHotKey(hotKey.Id); });
    private readonly Dictionary<int, Action> hotKeys = [];
    private int lastHotKey;

    // The modifiers (with MOD_NOREPEAT, so holding the keys raises the handler once) and the virtual key. Also parses menu
    // shortcuts. It lowercases ASCII and parses digits itself, which is smaller than culture-aware casing and int.TryParse.
    internal static (uint Modifiers, uint Key) ParseHotKey(string keys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keys);
        var parts = keys.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = 0x4000u;
        for (var i = 0; i < parts.Length - 1; i++) // Not parts[..^1]: GetSubArray brings the runtime type loader along.
            modifiers |= Lower(parts[i]) switch
            {
                "alt" => 1u, "ctrl" => 2u, "shift" => 4u, "meta" => 8u,
                _ => throw new ArgumentException($"Unknown modifier '{parts[i]}' in '{keys}'. Use ctrl, alt, shift or meta.", nameof(keys))
            };
        var name = Lower(parts[^1]);
        uint key = name switch
        {
            "enter" => 13, "escape" => 27, "tab" => 9, "backspace" => 8, "delete" => 46, "insert" => 45, "space" or " " => 32,
            "arrowup" => 38, "arrowdown" => 40, "arrowleft" => 37, "arrowright" => 39,
            "home" => 36, "end" => 35, "pageup" => 33, "pagedown" => 34,
            _ when name.Length == 1 && char.IsAsciiLetter(name[0]) => (uint)(name[0] - 32),
            _ when name.Length == 1 && char.IsAsciiDigit(name[0]) => name[0],
            _ when name.Length is 2 or 3 && name[0] == 'f' && char.IsAsciiDigit(name[1]) && (name.Length == 2 || char.IsAsciiDigit(name[2]))
                && (name.Length == 2 ? name[1] - '0' : (name[1] - '0') * 10 + name[2] - '0') is var f && f is >= 1 and <= 24 => (uint)(111 + f),
            _ => throw new ArgumentException($"Unknown key '{parts[^1]}' in '{keys}'. Use a letter, digit, F1-F24, Enter, Escape, Tab, Space, " +
                "Backspace, Delete, Insert, Home, End, PageUp, PageDown or an arrow key (ArrowUp...).", nameof(keys))
        };
        return (modifiers, key);

        static string Lower(string text)
        {
            var chars = text.ToCharArray();
            for (var i = 0; i < chars.Length; i++) if (char.IsAsciiLetterUpper(chars[i])) chars[i] = (char)(chars[i] + 32);
            return new string(chars);
        }
    }

    /// <summary>Runs on the UI thread now or soon; before the window exists, runs once it is created.</summary>
    internal void OnHost(Action<WindowHost> action)
    {
        if (handle == 0) { if (!lifetime.IsCancellationRequested) beforeCreate.Add(action); return; }
        if (Environment.CurrentManagedThreadId == uiThread) { action(Host); return; }
        Enqueue(_ => { if (handle != 0) action(Host); }, null);
    }
    private Task<T> OnUiAsync<T>(Func<T> callback)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = OnUiAsync(() => { completion.TrySetResult(callback()); return Task.CompletedTask; })
            .ContinueWith(t => { if (t.Exception is { } e) completion.TrySetException(e.InnerExceptions); else if (t.IsCanceled) completion.TrySetCanceled(lifetime.Token); },
                TaskContinuationOptions.NotOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously);
        return completion.Task;
    }

    /// <summary>Runs this window without a native window, for <see cref="Testing.HelixTestSession"/>.</summary>
    internal string StartHeadless(Testing.HelixTestSession session)
    {
        Begin();
        headless = session;
        pageLoaded = true; // There is no window to load it in.
        return RenderPageHtmlAsync().GetAwaiter().GetResult();
    }
    internal Task<string> RenderPageForTestAsync() => RenderPageHtmlAsync();
    // What closing does to work in flight, for headless checks.
    internal void CloseForTest() => lifetime.Cancel();
    internal Task<(bool Autofill, bool PasswordSaving, bool ContextMenus, bool DevTools)> ReadSettingsAsync() => OnUiAsync(() => Host.ReadSettings());
    internal Task<uint> ReadWebBackgroundAsync() => OnUiAsync(() => Host.ReadWebBackground());
    private void Begin()
    {
        if (hasRun) throw new InvalidOperationException("A window can only run once.");
        Native.ThrowIfUnsupported();
        hasRun = true;
        uiThread = Environment.CurrentManagedThreadId;
    }
    // What the first page threw, when the host rendered it: Run rethrows it.
    private ExceptionDispatchInfo? initialPageFailure;
    // With renderWhileLoading the Windows host renders the first page once WebView2 is starting, so the two overlap.
    private unsafe void CreateNative(WindowHost? owner, bool renderWhileLoading = false)
    {
        var initial = renderWhileLoading ? "" : RenderPageHtmlAsync().GetAwaiter().GetResult();
        self = GCHandle.Alloc(this);
        handle = Native.Create(options.Title, initial, BridgeSource.Script, options, &Receive, &Drain, GCHandle.ToIntPtr(self), owner, Background(SystemTheme.Current));
        if (handle == 0) throw new InvalidOperationException("Could not create the native window.");
        context = UiContext.OnThread!;
        context.Add(this);
        var host = Host;
        if (renderWhileLoading)
            host.InitialPage = () =>
            {
                try { return RenderPageHtmlAsync().GetAwaiter().GetResult(); }
                catch (Exception e) { initialPageFailure = ExceptionDispatchInfo.Capture(e); throw; }
            };
        onBattery = Desktop.OnBattery;
        host.Attach(this);
        host.LinkOpening = uri =>
        {
            if (LinkOpening is not { } opening) return true;
            var args = new LinkOpeningEventArgs(uri);
            try { RunEvent(() => opening(args)); } catch (Exception e) { Report(e); return false; }
            return !args.Cancel;
        };
        if (resourceHandlers.Count > 0 || options.EmbeddedAssets is not null) host.Resources = AnswerResource;
        appliedTheme = SystemTheme.Current;
        host.ApplyTheme(appliedTheme.IsDark, Background(appliedTheme));
        applyMenu?.Invoke(host); // Before placement, which saved the window with its bar.
        RestorePlacement(host);
        foreach (var action in beforeCreate) action(host);
        beforeCreate.Clear();
        StartHotReload();
    }
    // Once, when the native window is destroyed or its message loop has ended.
    private void Cleanup()
    {
        if (cleanedUp) return;
        cleanedUp = true;
        context?.Remove(this);
        stopHotReload?.Invoke();
        lifetime.Cancel();
        connected.TrySetCanceled(lifetime.Token);
        ready.TrySetCanceled(lifetime.Token);
        // Renders still waiting for the page never run; their callers see the window close.
        pendingPage?.TrySetCanceled(lifetime.Token);
        foreach (var waiting in pendingRegions.Values) waiting.TrySetCanceled(lifetime.Token);
        pendingPage = null; pendingRegions.Clear();
        lock (work)
        {
            if (handle != 0) Native.Destroy(handle);
            handle = 0;
        }
        if (self.IsAllocated) self.Free();
        // Later launches keep finding the app through the oldest top-level window still open.
        if (instanceId is not null && context?.Windows().FirstOrDefault(w => w.topLevel) is { } heir) heir.MarkInstance(instanceId);
        closedCompletion.TrySetResult();
    }
    private void MarkInstance(string id)
    {
        instanceId = id;
        Host.MarkInstance(id); // Found by SingleInstance.Claim in later launches.
        ToastActivator.SetReceiver(ToastNative.ModelId(id), this); // And notification clicks reach it.
    }
    /// <summary>Asks every top-level window on this window's UI thread to close. Callable from any thread.</summary>
    internal void CloseTopLevel()
    {
        foreach (var window in context?.Windows() ?? []) if (window.topLevel) _ = window.CloseAsync();
    }
    private uint Background(SystemTheme theme) => theme.IsDark && options.DarkBackgroundColor is { } dark ? dark : options.BackgroundColor;

    // The host's window events. They run inside the window procedure or a native callback, so failures are reported, never thrown.
    bool IWindowEvents.Closing()
    {
        try
        {
            if (Closing is { } closing)
            {
                var args = new WindowClosingEventArgs();
                closing(args);
                if (args.Cancel && !sessionEnding) return false;
            }
            SavePlacement();
        }
        catch (Exception e) { Report(e); }
        return true;
    }
    void IWindowEvents.Loaded() { pageLoaded = true; CompleteReady(); }
    void IWindowEvents.SecondInstance(string[] args) => Enqueue(_ => RunEvent(() => SecondInstance?.Invoke(args)), null);
    void IWindowEvents.TrayClicked() { if (tray is { } icon) Guard(() => RunEvent(icon.OnClick)); }
    void IWindowEvents.TrayMenu()
    {
        if (tray is not { } icon || icon.Menu.Count == 0) return;
        Guard(() => { if (Host.TrackMenu(icon.Menu, tray: true) is { } chosen) RunEvent(() => icon.OnMenu(chosen)); });
    }
    void IWindowEvents.TrayNotificationClicked() { if (tray is { } icon) Guard(() => RunEvent(icon.OnNotificationClick)); }
    void IWindowEvents.TrayShownChanged() { if (tray is { HandlesShownChanged: true } icon) Guard(() => RunEvent(icon.OnShownChanged)); }
    bool IWindowEvents.HotKey(int id)
    {
        if (!hotKeys.TryGetValue(id, out var pressed)) return false;
        Guard(() => RunEvent(pressed));
        return true;
    }
    void IWindowEvents.Power(PowerSignal signal) => Guard(() => PowerMessage(signal));
    void IWindowEvents.Session(SessionChange change) => Guard(() => RunEvent(() => SessionChanged?.Invoke(change)));
    void IWindowEvents.SessionEnding(SessionEndReason reason)
    {
        sessionEnding = true;
        try { SessionEnding?.Invoke(reason); } catch (Exception e) { Report(e); }
    }
    void IWindowEvents.SettingsChanged() => Guard(() =>
    {
        SystemTheme.Refresh();
        if (SystemTheme.Current == appliedTheme) return;
        appliedTheme = SystemTheme.Current;
        Host.ApplyTheme(appliedTheme.IsDark, Background(appliedTheme));
        PostTheme();
        if (badge.Count > 0) ApplyBadge(Host); // Drawn in the accent colour.
        // The handler first, so the render shows what it changed too.
        var theme = appliedTheme;
        RunEvent(() => ThemeChanged?.Invoke(theme));
    });
    void IWindowEvents.TaskbarButtonCreated() => Guard(() =>
    {
        if (progress.Value is not null) Host.SetProgress(progress.State, progress.Value);
        if (badge.Count > 0 || badge.File is not null) ApplyBadge(Host);
    });
    void IWindowEvents.ScaleChanged() => Guard(() =>
    {
        if (badge.Count > 0 || badge.File is not null) ApplyBadge(Host);
    });
    void IWindowEvents.MenuCommand(string id) => Guard(() => RunEvent(() => MenuItemClicked?.Invoke(id)));
    private void Guard(Action action)
    {
        try { action(); } catch (Exception e) { Report(e); }
    }

    // A loop, not LINQ Select: Select over a sequence of a reference type is a generic virtual call in shared code, which
    // brings the runtime type loader (about 100 KB) into the app.
    internal static string[] FullPaths(IEnumerable<string> paths)
    {
        var full = new List<string>();
        foreach (var path in paths) full.Add(Path.GetFullPath(path));
        return full.ToArray();
    }

    private void PostTheme()
    {
        var theme = SystemTheme.Current;
        Post(w => { w.WriteString("kind", "theme"); w.WriteString("name", theme.Name); w.WriteString("accent", theme.AccentColor); w.WriteBoolean("highContrast", theme.HighContrast); });
    }

    private string? PlacementFile()
    {
        if (options.PlacementKey is not { } key) return null;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppIdentity.Resolve(options.AppId), "placement-" + AppIdentity.SafeName(key) + ".json");
    }
    private void SavePlacement()
    {
        if (PlacementFile() is not { } file) return;
        try
        {
            var (normal, maximized) = Host.GetPlacement();
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var writer = new JsonOutput();
            writer.WriteStartObject();
            writer.WriteNumber("left", normal.Left); writer.WriteNumber("top", normal.Top);
            writer.WriteNumber("right", normal.Right); writer.WriteNumber("bottom", normal.Bottom);
            writer.WriteBoolean("maximized", maximized);
            writer.WriteEndObject();
            File.WriteAllText(file, writer.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Placement is a convenience. */ }
    }
    private void RestorePlacement(WindowHost host)
    {
        if (PlacementFile() is not { } file || !File.Exists(file)) return;
        try
        {
            var root = JsonValue.Parse(File.ReadAllText(file));
            var normal = new Win32.Rect { Left = root.Get("left").GetInt32(), Top = root.Get("top").GetInt32(), Right = root.Get("right").GetInt32(), Bottom = root.Get("bottom").GetInt32() };
            host.RestorePlacement(normal, root.Get("maximized").GetBoolean());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or MicroJson.ParserException or KeyNotFoundException or InvalidOperationException) { }
    }
}
