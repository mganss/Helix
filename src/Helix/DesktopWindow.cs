using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Helix;

/// <summary>Settings a <see cref="DesktopWindow"/> is created with.</summary>
public sealed record WindowOptions
{
    /// <summary>The window's title.</summary>
    public string Title { get; init; } = "Helix";
    /// <summary>The initial width in device-independent pixels.</summary>
    public int Width { get; init; } = 960;
    /// <summary>The initial height in device-independent pixels.</summary>
    public int Height { get; init; } = 640;
    /// <summary>The smallest width the user can resize the window to.</summary>
    public int MinimumWidth { get; init; } = 320;
    /// <summary>The smallest height the user can resize the window to.</summary>
    public int MinimumHeight { get; init; } = 200;
    /// <summary>Opaque ARGB backing color shown while the browser is rendering a resized viewport. Match the page background.</summary>
    public uint BackgroundColor { get; init; } = 0xFFFFFFFF;
    /// <summary>A folder whose files the page can load from <see cref="DesktopWindow.Origin"/>, after mapped and embedded resources.</summary>
    public string? AssetDirectory { get; init; }
    /// <summary>Stable application name for per-user data. Defaults to the executable's name; independent of <see cref="Title"/>.</summary>
    public string? AppId { get; init; }
    /// <summary>The browser profile folder. Defaults to %LOCALAPPDATA%\&lt;AppId&gt;\WebView2 on Windows and
    /// ~/.local/share/&lt;AppId&gt;/WebKit on Linux.</summary>
    public string? UserDataDirectory { get; init; }
    /// <summary>Path to an .ico file. Defaults to the executable's own icon (set with &lt;ApplicationIcon&gt;). On Linux it is the
    /// window's icon under X11; docks, and Wayland, take the icon from the app's .desktop file.</summary>
    public string? IconPath { get; init; }
    /// <summary>Enables F12 and the Inspect menu. <see cref="Debug"/> enables it too.</summary>
    public bool DevTools { get; init; }
    /// <summary>Developer mode: dev tools, page console output on stderr, and an in-page overlay for C# exceptions.
    /// Also enabled by the HELIX_DEBUG=1 environment variable, so a release build can be debugged without rebuilding.</summary>
    public bool Debug { get; init; }
    /// <summary>Opens the Chrome DevTools Protocol on this local port, for tools such as helix-probe or Playwright (on Linux, the
    /// subset helix-probe uses). Also set by HELIX_DEBUG_PORT. The app then uses a separate -Debug profile, so it can run beside a normal instance.
    /// Never enable it in a shipped configuration: any local process can then control the page.</summary>
    public int? RemoteDebuggingPort { get; init; }
    /// <summary>Backing color while Windows uses dark mode; <see cref="BackgroundColor"/> otherwise.</summary>
    public uint? DarkBackgroundColor { get; init; }
    /// <summary>Mica or Acrylic behind the page on Windows 11 22H2 and later, where the page's background is transparent.
    /// Elsewhere the window shows <see cref="BackgroundColor"/>; <see cref="DesktopWindow.Backdrop"/> says which applies.</summary>
    public WindowBackdrop Backdrop { get; init; }
    /// <summary>False: no resize edges and no maximize.</summary>
    public bool Resizable { get; init; } = true;
    /// <summary>True: the system (Windows, or GTK on Linux) draws the title bar, caption buttons and borders, and the page needs no title bar of its own.
    /// <see cref="Width"/> and <see cref="Height"/> stay the page's size; <c>app-region</c> drag areas are ignored.</summary>
    public bool SystemFrame { get; init; }
    /// <summary>False: the window starts hidden (e.g. a tray app); call <see cref="DesktopWindow.Show"/> later.</summary>
    public bool ShowOnStart { get; init; } = true;
    /// <summary>True: the window shows at once in the background color, not when the page has loaded. Windows only.</summary>
    public bool ShowBeforeLoad { get; init; }
    /// <summary>Saves the window's position, size and maximized state when it closes, and restores them, under this name.</summary>
    public string? PlacementKey { get; init; }
    /// <summary>Serves files embedded with <c>&lt;HelixEmbeddedAssets&gt;wwwroot&lt;/HelixEmbeddedAssets&gt;</c> at
    /// <c>https://app.helix.local/&lt;path&gt;</c> (<c>helix://app/&lt;path&gt;</c> on Linux), so the app ships as one executable. Pass <c>typeof(Program).Assembly</c>.</summary>
    public System.Reflection.Assembly? EmbeddedAssets { get; init; }
    /// <summary>The argument Windows starts the app with when a notification is clicked after the app exited, such as
    /// <c>"--toast-activated"</c> to match the app's other options. One argument: no spaces or quotes.</summary>
    public string NotificationLaunchArgument
    {
        get;
        init
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            foreach (var c in value)
                if (char.IsWhiteSpace(c) || c == '"') throw new ArgumentException("The notification launch argument must be one argument, without spaces or quotes.", nameof(value));
            field = value;
        }
    } = "-ToastActivated";

    // A DevTools port gets its own profile: WebView2 will not start a second browser with different arguments on a profile an
    // already running instance uses, and probe runs should not touch the user's data.
    internal string ResolveUserDataDirectory() => UserDataDirectory is not null ? Path.GetFullPath(UserDataDirectory)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppIdentity.Resolve(AppId),
            (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? "WebKit" : "WebView2") + (ResolveDebuggingPort() is null ? "" : "-Debug"));
    internal bool ResolveDebug() => Debug || Environment.GetEnvironmentVariable("HELIX_DEBUG") == "1";
    internal bool ResolveDevTools() => DevTools || ResolveDebug();
    internal int? ResolveDebuggingPort() =>
        RemoteDebuggingPort ?? (int.TryParse(Environment.GetEnvironmentVariable("HELIX_DEBUG_PORT"), out var port) && port is > 0 and < 65536 ? port : null);
}

/// <summary>The browser engine the window needs is not installed: the WebView2 Runtime on Windows, WebKitGTK on Linux.</summary>
public class BrowserEngineNotFoundException(string message) : Exception(message);

/// <summary>The WebView2 Runtime is not installed. Install the Evergreen runtime: https://go.microsoft.com/fwlink/p/?LinkId=2124703</summary>
public sealed class WebView2RuntimeNotFoundException() : BrowserEngineNotFoundException(
    "The Microsoft Edge WebView2 Runtime is not installed. Install the Evergreen runtime from https://go.microsoft.com/fwlink/p/?LinkId=2124703 or ship its bootstrapper with the app.");

/// <summary>An uncaught error or unhandled promise rejection in the page, reported through <see cref="DesktopWindow.UnhandledException"/>.</summary>
public sealed class HelixScriptException(string message, string? scriptStack) : Exception(message)
{
    /// <summary>The page's JavaScript stack trace, when it had one.</summary>
    public string? ScriptStack { get; } = scriptStack;
    /// <summary>The message followed by <see cref="ScriptStack"/>.</summary>
    public override string ToString() => ScriptStack is null ? Message : Message + Environment.NewLine + ScriptStack;
}

/// <summary>A single STA window. Routes and bindings are direct delegates; there is no runtime type discovery.</summary>
public sealed partial class DesktopWindow(WindowOptions options, Func<Task<string>> render)
{
    // Actions receive the submitted values and, for on: attributes and submits, the event that triggered them.
    // Task, not ValueTask: a ValueTask of a reference type in a generic delegate takes the runtime type loader into the app.
    private readonly Dictionary<string, Func<JsonValue, JsonValue?, CancellationToken, Task<JsonValue?>>> actions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action<JsonValue>> bindings = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> work = new();
    private readonly CancellationTokenSource lifetime = new();
    // Touched only on the UI thread: invocations of one action queue behind each other; different actions run concurrently.
    private readonly Dictionary<string, Task> actionTails = new(StringComparer.Ordinal);
    // Queued actions share one source per name; an OnLatest action's source is its newest invocation's.
    private readonly Dictionary<string, CancellationTokenSource> actionCancellations = new(StringComparer.Ordinal);
    private readonly HashSet<string> ignoredWhileRunning = new(StringComparer.Ordinal), latestActions = new(StringComparer.Ordinal);
    // OnLatest sources cancelled by a newer invocation rather than by a cancel, until their invocation ends.
    private readonly HashSet<CancellationTokenSource> supersededSources = [];
    // Render scheduling, UI thread only. A page render covers every region; region renders replace one element.
    // Completions carry the ID (revision) of the render that covered them.
    private TaskCompletionSource<int>? pendingPage;
    private readonly Dictionary<string, TaskCompletionSource<int>> pendingRegions = new(StringComparer.Ordinal);
    private bool rendering;
    private Dictionary<string, Func<Task<string>>> regions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int First, int Count)> viewports = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Refresh> actionRefresh = new(StringComparer.Ordinal), bindingRefresh = new(StringComparer.Ordinal);
    private readonly HashSet<string> changeBindings = new(StringComparer.Ordinal);
    // Every region name any render produced; a refresh of another name is probably misspelled. UI thread only.
    private readonly HashSet<string> seenRegions = new(StringComparer.Ordinal);
    private bool pageRendered;
    // Diagnostics, UI thread only: keys already reported, and the host's own, sent again to a reloaded page.
    private readonly HashSet<string> reportedDiagnostics = new(StringComparer.Ordinal);
    private readonly List<HelixDiagnostic> hostDiagnostics = [];
    // Signals may be set from any thread. Values are JSON; the latest value per name wins.
    private readonly Lock signalLock = new();
    private readonly Dictionary<string, JsonValue> signalValues = new(StringComparer.Ordinal);
    private Dictionary<string, JsonValue> pendingSignals = new(StringComparer.Ordinal);
    private bool signalsScheduled;
    private nint handle;
    private int uiThread;
    private int revision;
    private Testing.HelixTestSession? headless;
    private readonly bool debug = options.ResolveDebug();
    private bool hasRun;
    private readonly TaskCompletionSource connected = new(); // The page's bridge has said ready.
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool pageLoaded;
    /// <summary>Completes when the first page has loaded, its bridge is connected and the window is shown (unless it starts
    /// hidden) with keyboard focus given to the page; cancelled when the window closes first. Use it for startup work.</summary>
    public Task Ready => ready.Task;
    private void CompleteReady() { if (pageLoaded && connected.Task.IsCompletedSuccessfully) ready.TrySetResult(); }
    /// <summary>Exceptions from handlers, renders and the page (<see cref="HelixScriptException"/>). Without a subscriber they are written to stderr.</summary>
    public event Action<Exception>? UnhandledException;
    /// <summary>Page <c>console</c> output (level: log, info, warn, error, debug), in <see cref="WindowOptions.Debug"/> mode.
    /// Without a subscriber it is written to stderr.</summary>
    public event Action<string, string>? ConsoleMessage;
    /// <summary>Wiring mistakes: unknown actions, events, modifiers, regions and hooks, duplicate IDs and keys, effects whose element
    /// is missing. Each is reported
    /// once, on the UI thread. Without a subscriber they are written to stderr; in <see cref="WindowOptions.Debug"/> mode the page shows them too.</summary>
    public event Action<HelixDiagnostic>? Diagnostic;
    /// <summary>Cancelled when the window closes.</summary>
    public CancellationToken Closed => lifetime.Token;
    /// <summary>The origin pages and resources are served from: <c>https://app.helix.local/</c> on Windows, <c>helix://app/</c> on
    /// Linux and macOS, where WebKit cannot serve https itself. Pages that use relative URLs need neither.</summary>
    public static string Origin => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? Interop.Linux.GtkHost.DocumentUrl[..12] : "https://app.helix.local/";

    // JsonElement appears only in the public overloads that take one, so apps that never call them leave System.Text.Json out.
    internal static JsonElement ToElement(JsonValue? value)
    {
        if (value is null) return default;
        using var document = JsonDocument.Parse(value.ToJson());
        return document.RootElement.Clone();
    }
    internal static JsonValue? FromElement(JsonElement element) => element.ValueKind == JsonValueKind.Undefined ? null : JsonValue.Parse(element.GetRawText());
    private void AddAction(string name, Func<JsonValue, JsonValue?, CancellationToken, Task<JsonValue?>> action, Refresh refresh,
        ActionConcurrency concurrency = ActionConcurrency.Queue, bool latest = false)
    {
        if (hasRun) throw new InvalidOperationException("Register actions before Run.");
        if (name.StartsWith("window/", StringComparison.Ordinal) || name.StartsWith("cancel/", StringComparison.Ordinal))
            throw new ArgumentException("window/ and cancel/ actions are reserved.", nameof(name));
        if (concurrency is not (ActionConcurrency.Queue or ActionConcurrency.IgnoreWhileRunning)) throw new ArgumentOutOfRangeException(nameof(concurrency));
        actions.Add(name, action);
        actionRefresh[name] = refresh;
        if (latest) latestActions.Add(name);
        else if (concurrency == ActionConcurrency.IgnoreWhileRunning) ignoredWhileRunning.Add(name);
    }
    /// <summary>Handles <c>on:click="name"</c> (and any other <c>on:</c> attribute or form action) with the triggering event.
    /// Afterwards the page renders, or only the region named by <paramref name="refresh"/>, or nothing with <see cref="Refresh.None"/>.</summary>
    public void On(string name, Action<HelixEvent> handler, Refresh refresh = default) =>
        AddAction(name, (value, detail, _) => { handler(new HelixEvent(value, detail)); return Task.FromResult<JsonValue?>(null); }, refresh);
    /// <summary>Asynchronous <see cref="On(string, Action{HelixEvent}, Refresh)"/>, with the same ordering and cancellation as actions.
    /// <paramref name="concurrency"/> sets what an invocation does while an earlier one runs.</summary>
    public void On(string name, Func<HelixEvent, CancellationToken, Task> handler, Refresh refresh = default, ActionConcurrency concurrency = ActionConcurrency.Queue) =>
        AddAction(name, async (value, detail, ct) => { await handler(new HelixEvent(value, detail), ct); return default; }, refresh, concurrency);
    /// <summary>Registers an action. Repeated invocations of one action run in order, or are ignored while one runs with
    /// <see cref="ActionConcurrency.IgnoreWhileRunning"/>; different actions run concurrently.
    /// The token is cancelled by <see cref="CancelAction"/>, a <c>cancel/&lt;name&gt;</c> form action, or closing the window.</summary>
    public void MapAction(string name, Func<CancellationToken, Task> action, Refresh refresh = default, ActionConcurrency concurrency = ActionConcurrency.Queue) =>
        AddAction(name, async (_, _, ct) => { await action(ct); return null; }, refresh, concurrency);
    /// <summary>Registers an action that receives form data and returns a reply. Afterwards the page renders, as <paramref name="refresh"/> sets.
    /// <paramref name="concurrency"/> sets what an invocation does while an earlier one runs; an ignored one replies <c>null</c>.</summary>
    public void MapAction(string name, Func<JsonElement, CancellationToken, ValueTask<JsonElement>> action, Refresh refresh = default,
        ActionConcurrency concurrency = ActionConcurrency.Queue) =>
        AddAction(name, async (value, _, ct) => FromElement(await action(ToElement(value), ct)), refresh, concurrency);
    /// <summary>Handles an action whose newest invocation wins, such as a search: each invocation cancels the previous
    /// <paramref name="load"/>, and only the newest result reaches <paramref name="apply"/> (on the UI thread) and renders, even when
    /// a load ignores its token. <paramref name="load"/> returns a result and leaves UI state alone; it runs on the UI thread
    /// until it awaits, so move heavy computation to <c>Task.Run</c>. <c>cancel/&lt;name&gt;</c>, <see cref="CancelAction"/> and
    /// closing the window also discard a pending result.</summary>
    public void OnLatest<T>(string name, Func<HelixEvent, CancellationToken, Task<T>> load, Action<T> apply, Refresh refresh = default)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(apply);
        AddAction(name, async (value, detail, ct) =>
        {
            var result = await load(new HelixEvent(value, detail), ct);
            // A newer invocation, a cancel or closing cancels the token, so a stale result never applies. Back on the UI
            // thread nothing else can cancel between this check and apply.
            ct.ThrowIfCancellationRequested();
            apply(result);
            return default;
        }, refresh, latest: true);
    }
    /// <summary>Binds a named field. Each change renders the page, or only the region named by <paramref name="refresh"/>,
    /// or nothing with <see cref="Refresh.None"/> (for frequent input; show its effect with a signal or a later refresh).
    /// <paramref name="update"/> sets when the field sends: on every edit, or with <see cref="BindingUpdate.Change"/> when it commits.</summary>
    public void Bind(string name, Action<JsonElement> setter, Refresh refresh = default, BindingUpdate update = BindingUpdate.Input) =>
        AddBinding(name, value => setter(ToElement(value)), refresh, update);
    /// <summary>Binds a text field, or any field, to its value as text.</summary>
    public void Bind(string name, Action<string> setter, Refresh refresh = default, BindingUpdate update = BindingUpdate.Input) =>
        AddBinding(name, e => setter(e.Text()), refresh, update);
    /// <summary>Binds a number field or slider. Values that are not numbers yet (an empty field, a lone minus sign) are skipped.
    /// Write the parameter type: <c>Bind("volume", (double v) => ...)</c>.</summary>
    public void Bind(string name, Action<double> setter, Refresh refresh = default, BindingUpdate update = BindingUpdate.Input) =>
        AddBinding(name, e => { if (Number(e) is { } value) setter(value); }, refresh, update);
    /// <summary>Binds a field whose value is a whole number, such as a select of indexes.</summary>
    public void Bind(string name, Action<int> setter, Refresh refresh = default, BindingUpdate update = BindingUpdate.Input) =>
        AddBinding(name, e => { if (Number(e) is { } value && double.IsInteger(value) && value is >= int.MinValue and <= int.MaxValue) setter((int)value); }, refresh, update);
    /// <summary>Binds a <c>&lt;select multiple&gt;</c>: every selected option's value.</summary>
    public void Bind(string name, Action<string[]> setter, Refresh refresh = default, BindingUpdate update = BindingUpdate.Input) => AddBinding(name, e => setter(
        e.Kind == JsonKind.Array ? e.Texts() : e.Kind == JsonKind.String ? [e.GetString() ?? ""] : []), refresh, update);
    /// <summary>Binds a checkbox, or any field whose value is true/false.</summary>
    public void Bind(string name, Action<bool> setter, Refresh refresh = default, BindingUpdate update = BindingUpdate.Input) => AddBinding(name, e => setter(
        e.Kind == JsonKind.True || (e.Kind == JsonKind.String && e.GetString() is "true" or "on")), refresh, update);
    private void AddBinding(string name, Action<JsonValue> setter, Refresh refresh, BindingUpdate update)
    {
        if (hasRun) throw new InvalidOperationException("Register bindings before Run.");
        if (update is not (BindingUpdate.Input or BindingUpdate.Change)) throw new ArgumentOutOfRangeException(nameof(update));
        bindings.Add(name, setter);
        bindingRefresh[name] = refresh;
        if (update == BindingUpdate.Change) changeBindings.Add(name);
    }
    private static double? Number(JsonValue e) => e.Kind switch
    {
        JsonKind.Number => e.GetDouble(),
        JsonKind.String when double.TryParse(e.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) => value,
        _ => null
    };

    /// <summary>Cancels the running and queued invocations of an action.</summary>
    public Task CancelAction(string name) => OnUiAsync(() =>
    {
        if (actionCancellations.Remove(name, out var source)) source.Cancel();
        return Task.CompletedTask;
    });

    /// <summary>Runs the UI thread's loop (Win32 messages, or GLib's main loop on Linux). Call once on the main thread marked [STAThread]. Returns after this window and
    /// every window opened with <see cref="Open()"/> have closed.</summary>
    public void Run()
    {
        Begin();
        topLevel = true;
        var previous = SynchronizationContext.Current;
        var uiContext = UiContext.OnThread = new UiContext();
        SynchronizationContext.SetSynchronizationContext(uiContext);
        ConsoleClose.Register(this);
        try
        {
            CreateNative(null, renderWhileLoading: OperatingSystem.IsWindows());
            var host = Host;
            host.Destroyed = Cleanup; // This window may close first while others stay open.
            MarkInstance(AppIdentity.Resolve(options.AppId));
            StartNotifications(Interop.ToastNative.ModelId(options.AppId));
            var result = host.Run();
            initialPageFailure?.Throw();
            if (result < 0) throw host.Failure(result);
        }
        finally
        {
            ConsoleClose.Unregister(this);
            Cleanup();
            foreach (var window in uiContext.Windows()) window.Cleanup(); // Still open after WM_QUIT.
            Interop.ToastActivator.Stop();
            Interop.WindowHost.RunDeferred();
            UiContext.OnThread = null;
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>Runs a callback on the window's UI thread and renders the page when it succeeds.</summary>
    public Task InvokeAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return InvokeAsync(() => { action(); return Task.CompletedTask; });
    }

    /// <summary>Runs an async callback on the UI thread, then renders. Background calls run in order.</summary>
    public Task InvokeAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Closed.IsCancellationRequested) return Task.FromCanceled(Closed);
        // Calls from a handler can be awaited even inside another invocation.
        if (Environment.CurrentManagedThreadId == uiThread)
            return headless is null ? Run() : headless.OnContext(Run);
        return OnUiAsync(Queue);

        async Task Queue()
        {
            var previous = invocationTail;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            invocationTail = done.Task;
            try { await previous; await Run(); }
            finally { done.SetResult(); }
        }

        async Task Run()
        {
            Closed.ThrowIfCancellationRequested();
            await action();
            Closed.ThrowIfCancellationRequested();
            await RequestRender();
        }
    }

    private Task invocationTail = Task.CompletedTask;

    /// <summary>Re-renders the view. Safe from any thread, including inside a running action (e.g. to show progress).
    /// Requests made while a render is in flight are coalesced into one more render.</summary>
    public Task RefreshAsync() => OnUiAsync(() => RequestRender());
    /// <summary>Re-renders one <c>Region</c> or <c>VirtualList</c> of the last page render; the rest of the page is untouched.
    /// An unknown region renders the page.</summary>
    public Task RefreshAsync(string region) => OnUiAsync(() => RequestRender(region));

    /// <summary>Pushes a value to elements with <c>data-signal-text</c>, <c>-attr</c>, <c>-style</c> or <c>-class</c>, without rendering.
    /// Safe from any thread and at any rate: the latest value wins and the page applies changes once per frame.</summary>
    public void Signal(string name, string? value) => SetSignal(name, JsonValue.String(value));
    /// <summary>Pushes a number as <see cref="Signal(string, string?)"/> does; NaN and infinities are sent as null.</summary>
    public void Signal(string name, double value) => SetSignal(name, double.IsFinite(value) ? JsonValue.Number(value) : JsonValue.Null);
    /// <summary>Pushes true or false as <see cref="Signal(string, string?)"/> does.</summary>
    public void Signal(string name, bool value) => SetSignal(name, JsonValue.Boolean(value));
    private void SetSignal(string name, JsonValue value)
    {
        lock (signalLock)
        {
            signalValues[name] = value;
            pendingSignals[name] = value;
            if (signalsScheduled) return;
            signalsScheduled = true;
        }
        if (!Enqueue(_ => FlushSignals(), null)) lock (signalLock) signalsScheduled = false; // Sent on ready instead.
    }
    private void FlushSignals()
    {
        Dictionary<string, JsonValue> values;
        lock (signalLock)
        {
            values = pendingSignals;
            pendingSignals = new(StringComparer.Ordinal);
            signalsScheduled = false;
        }
        if (connected.Task.IsCompletedSuccessfully) PostSignals(values);
    }
    private void PostSignals(Dictionary<string, JsonValue> values)
    {
        if (values.Count == 0) return;
        Post(w =>
        {
            w.WriteString("kind", "signals");
            w.WriteStartObject("values");
            foreach (var (key, value) in values) { w.WritePropertyName(key); w.WriteValue(value); }
            w.WriteEndObject();
        });
    }

    /// <summary>Closes the window as its close button does; <see cref="Closing"/> can keep it open.</summary>
    public Task CloseAsync() => OnUiAsync(() => { Native.Command(handle, 3); return Task.CompletedTask; });

    /// <summary>Optional escape hatch: runs a script in the page and returns its result as JSON; normal form binding requires no JavaScript.</summary>
    public async Task<string> ExecuteScriptAsync(string script)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await OnUiAsync(() =>
        {
            StartScript(script, completion);
            return Task.CompletedTask;
        });
        return await completion.Task.WaitAsync(Closed);
    }
    private unsafe void StartScript(string script, TaskCompletionSource<string> completion)
    {
        var state = GCHandle.Alloc(completion);
        Native.Execute(handle, script, &ScriptCompleted, GCHandle.ToIntPtr(state));
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void ScriptCompleted(nint state, int result, char* json)
    {
        var token = GCHandle.FromIntPtr(state);
        try
        {
            var completion = (TaskCompletionSource<string>)token.Target!;
            if (result < 0) completion.TrySetException(new InvalidOperationException($"ExecuteScript failed: 0x{result:X8}" + (*json != 0 ? ": " + new string(json) : "")));
            else completion.TrySetResult(new string(json));
        }
        finally { token.Free(); }
    }

    /// <summary>Raises a <c>CustomEvent</c> named <paramref name="name"/> on the page's <c>window</c>, with <paramref name="value"/> as its <c>detail</c>.</summary>
    public Task SendAsync(string name, JsonElement value) => OnUiAsync(() =>
    {
        Post(writer => { writer.WriteString("kind", "event"); writer.WriteString("name", name); writer.WritePropertyName("value"); writer.WriteValue(FromElement(value)); });
        return Task.CompletedTask;
    });

    private Task OnUiAsync(Func<Task> callback)
    {
        if (handle == 0 && headless is null) return Task.FromException(new InvalidOperationException("The window is not running."));
        if (Environment.CurrentManagedThreadId == uiThread) return callback();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // A posted close can run before a WaitAsync continuation. Settle the same task from both paths.
        var registration = Closed.Register(() => completion.TrySetCanceled(Closed));
        Enqueue(async _ =>
        {
            try { await callback(); completion.TrySetResult(); }
            catch (Exception e) { completion.TrySetException(e); }
            finally { registration.Dispose(); }
        }, null);
        return completion.Task;
    }

    private bool Enqueue(SendOrPostCallback callback, object? state)
    {
        if (headless is not null) { headless.Post(callback, state); return true; }
        lock (work)
        {
            if (handle == 0 || Closed.IsCancellationRequested) return false;
            work.Enqueue((callback, state));
            Native.Dispatch(handle);
            return true;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void Receive(nint state, char* json)
    {
        var self = (DesktopWindow)GCHandle.FromIntPtr(state).Target!;
        try { self.Accept(new string(json)); }
        catch (Exception e) { self.Report(e); }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Drain(nint state)
    {
        var self = (DesktopWindow)GCHandle.FromIntPtr(state).Target!;
        // One failing callback must not hold back the ones queued after it: their dispatch message is already used up.
        while (self.work.TryDequeue(out var item))
        {
            try { item.Callback(item.State); }
            catch (Exception e) { self.Report(e); }
        }
    }
    private void Report(Exception exception)
    {
        try
        {
            // In debug mode the page shows C# failures too, so they are seen where they happen.
            if (debug && exception is not HelixScriptException && connected.Task.IsCompletedSuccessfully)
                Post(w => { w.WriteString("kind", "overlay"); w.WriteString("text", exception.ToString()); });
            if (UnhandledException is { } handler) { handler(exception); return; }
            // Without a subscriber, errors must still be visible to whoever runs the app.
            var text = "Helix: " + exception + Environment.NewLine;
            StandardError.Write(text);
            if (System.Diagnostics.Debugger.IsLogging()) System.Diagnostics.Debugger.Log(0, "Helix", text);
        }
        catch { /* Never unwind into unmanaged code. */ }
    }

    // UI thread. A diagnostic from the page is already listed and shown there; the host's own are sent to the page for that.
    internal void Diagnose(HelixDiagnostic diagnostic, bool fromPage = false)
    {
        if (reportedDiagnostics.Count >= 1000 || !reportedDiagnostics.Add(diagnostic.Key)) return;
        try
        {
            if (!fromPage)
            {
                hostDiagnostics.Add(diagnostic);
                if (connected.Task.IsCompletedSuccessfully) PostDiagnostic(diagnostic);
            }
            if (Diagnostic is { } handler) { handler(diagnostic); return; }
            var text = "Helix: " + diagnostic + Environment.NewLine;
            StandardError.Write(text);
            if (System.Diagnostics.Debugger.IsLogging()) System.Diagnostics.Debugger.Log(0, "Helix", text);
        }
        catch (Exception e) { Report(e); }
    }
    private void PostDiagnostic(HelixDiagnostic d) => Post(w =>
    {
        w.WriteString("kind", "diagnostic");
        w.WriteStartObject("diagnostic");
        w.WriteString("code", d.Code); w.WriteString("severity", d.Severity == DiagnosticSeverity.Error ? "error" : "warning");
        w.WriteString("message", d.Message); w.WriteString("action", d.Action); w.WriteString("region", d.Region); w.WriteString("element", d.ElementId);
        w.WriteEndObject();
    });
    private static int WindowCommand(string name) => name switch { "window/minimize" => 1, "window/maximize" => 2, "window/close" => 3, "window/menu" => 4, _ => 0 };
    internal bool IsKnownAction(string name) => actions.ContainsKey(name) || WindowCommand(name) != 0
        || (name.StartsWith("cancel/", StringComparison.Ordinal) && actions.ContainsKey(name["cancel/".Length..]));
    internal static HelixDiagnostic UnknownAction(string name) => new("unknown-action", DiagnosticSeverity.Error,
        name.StartsWith("cancel/", StringComparison.Ordinal) ? $"'{name}' cancels an action that is not registered."
        : name.StartsWith("window/", StringComparison.Ordinal) ? $"Unknown window command '{name}'. Use window/minimize, window/maximize, window/close or window/menu."
        : $"Unknown action '{name}'. Register it with On or MapAction.") { Action = name };
    private void CheckRegion(string region, string? action = null, string? binding = null)
    {
        if (!pageRendered || seenRegions.Contains(region)) return;
        var source = action is not null ? $"Action '{action}' refreshes" : binding is not null ? $"Binding '{binding}' refreshes" : "A refresh names";
        Diagnose(new("unknown-region", DiagnosticSeverity.Warning,
            $"{source} region '{region}', which no render has produced, so the whole page renders instead.") { Action = action, Region = region });
    }
    private static string? Text(JsonValue e, string name) => e[name] is { Kind: JsonKind.String } p ? p.GetString() : null;

    internal async void Accept(string json)
    {
        long id = 0;
        try
        {
            var message = JsonValue.Parse(json, maxDepth: 32);
            id = message.Get("id").GetInt64();
            var kind = message.Get("kind").GetString();
            var name = message.Get("name").GetString() ?? "";
            var value = message.Get("value");
            var detail = message["event"];
            if (message["files"] is { } files) detail = WithFiles(detail, files);
            switch (kind)
            {
                case "bind":
                    // Setters run synchronously in arrival order, so a field's value is applied before a later submit starts.
                    if (bindings.TryGetValue(name, out var setter))
                    {
                        var bindEffects = RenderEffects.Begin(this);
                        var bindTrace = BeginTrace(TraceKind.Binding, name);
                        try
                        {
                            setter(value);
                            bindTrace?.Handle();
                            var rendered = await Render(bindingRefresh[name]);
                            bindTrace?.Render(rendered);
                            var applied = ApplyEffects(bindEffects, bindTrace?.Id ?? 0, name);
                            if (bindTrace is not null) { bindTrace.Effects = applied; bindTrace.Outcome = TraceOutcome.Completed; }
                        }
                        finally { bindEffects.Close(); if (bindTrace is not null) EndTrace(bindTrace); }
                    }
                    Reply(id, default, null);
                    break;
                case "invoke" or "event" when !IsKnownAction(name):
                    // A diagnostic, not an unhandled error: the page gets an error reply, and nothing is reported twice.
                    Diagnose(UnknownAction(name));
                    if (id != 0) Reply(id, default, $"Unknown action '{name}'.");
                    break;
                case "invoke" or "event" when name.StartsWith("window/", StringComparison.Ordinal):
                    Native.Command(handle, WindowCommand(name));
                    Reply(id, default, null);
                    break;
                case "invoke" or "event" when name.StartsWith("cancel/", StringComparison.Ordinal):
                    await CancelAction(name["cancel/".Length..]);
                    Reply(id, default, null);
                    break;
                case "invoke" or "event":
                    // The effects scope lasts for this message only: an async method's AsyncLocal changes end with it.
                    var effects = RenderEffects.Begin(this);
                    var trace = BeginTrace(TraceKind.Action, name);
                    try
                    {
                        var (result, ran, outcome) = await RunAction(name, actions[name], value, detail, effects, trace);
                        trace?.Handle();
                        // Not inside trace?.Render(...): a null-conditional call skips evaluating its argument.
                        var rendered = kind == "invoke" && ran ? await Render(actionRefresh[name], name) : 0;
                        trace?.Render(rendered);
                        var applied = ApplyEffects(effects, trace?.Id ?? 0, name);
                        if (trace is not null) { trace.Effects = applied; trace.Outcome = outcome; }
                        Reply(id, result, null);
                    }
                    finally { effects.Close(); if (trace is not null) EndTrace(trace); }
                    break;
                case "ready":
                    // A second ready is a reloaded page (a changed script under hot reload, or a reload from the dev tools). It
                    // shows the first render's markup, so it renders again after the reply.
                    var reloaded = !connected.TrySetResult();
                    if (reloaded) { pageTrace = false; FlushAwaitingPage(); } // The old page's buffer and reports are gone.
                    Post(w =>
                    {
                        w.WriteString("kind", "reply"); w.WriteNumber("id", id);
                        w.WriteStartObject("value"); w.WriteStartArray("bindings");
                        foreach (var key in bindings.Keys) w.WriteStringValue(key);
                        // Registration decides when a field sends; the page sends these bindings' values when the field commits.
                        w.WriteEndArray(); w.WriteStartArray("change");
                        foreach (var key in changeBindings) w.WriteStringValue(key);
                        // With the action names the page checks its markup without anyone clicking.
                        w.WriteEndArray(); w.WriteStartArray("actions");
                        foreach (var key in actions.Keys) w.WriteStringValue(key);
                        foreach (var key in (string[])["window/minimize", "window/maximize", "window/close", "window/menu"]) w.WriteStringValue(key);
                        w.WriteEndArray(); w.WriteBoolean("debug", debug); w.WriteEndObject();
                    });
                    PostTheme();
                    lock (signalLock) PostSignals(new Dictionary<string, JsonValue>(signalValues, StringComparer.Ordinal));
                    foreach (var reported in hostDiagnostics) PostDiagnostic(reported);
                    foreach (var (key, refresh) in actionRefresh) if (refresh.Region is { } region) CheckRegion(region, action: key);
                    foreach (var (key, refresh) in bindingRefresh) if (refresh.Region is { } region) CheckRegion(region, binding: key);
                    CompleteReady(); // After what was waiting for the page has been posted to it.
                    if (reloaded || pendingPage is not null || pendingRegions.Count > 0) await RequestRender();
                    break;
                case "diagnostic":
                    Diagnose(new HelixDiagnostic(Text(value, "code") ?? "unknown", Text(value, "severity") == "error" ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning,
                        Text(value, "message") ?? "") { Action = Text(value, "action"), Region = Text(value, "region"), ElementId = Text(value, "element") }, fromPage: true);
                    break;
                case "trace":
                    PageTrace(value);
                    break;
                case "viewport":
                    // A virtual list scrolled past its rendered rows.
                    viewports[name] = (value.Get("first").GetInt32(), value.Get("count").GetInt32());
                    await RequestRender(name);
                    break;
                case "console":
                    var level = value["level"]?.GetString() ?? "log";
                    var line = value["text"]?.GetString() ?? "";
                    if (ConsoleMessage is { } console) console(level, line);
                    else StandardError.Write($"[page {level}] {line}" + Environment.NewLine);
                    break;
                case "error":
                    Report(new HelixScriptException(
                        value["message"]?.GetString() ?? "Script error", value["stack"]?.GetString()));
                    break;
                default: throw new InvalidOperationException("Unknown message kind.");
            }
        }
        catch (OperationCanceledException) when (Closed.IsCancellationRequested) { }
        catch (Exception e) { if (id != 0) Reply(id, default, "The application could not process the request."); Report(e); }
    }

    // The host adds the paths of attached files next to the message; handlers see them as HelixEvent.Files.
    private static JsonValue WithFiles(JsonValue? detail, JsonValue files) => JsonValue.Object([.. detail?.Properties ?? [], new("files", files)]);
    // Ran is false for an invocation that must not render: ignored while running, or a superseded or cancelled OnLatest one.
    // A cancelled queued action still renders, as before, since it may have changed state before the cancel.
    private async Task<(JsonValue? Result, bool Ran, TraceOutcome Outcome)> RunAction(string name, Func<JsonValue, JsonValue?, CancellationToken, Task<JsonValue?>> action,
        JsonValue value, JsonValue? detail, RenderEffects.Scope effects, InvocationTrace? trace)
    {
        CancellationTokenSource? source;
        if (latestActions.Contains(name))
        {
            // Does not queue: the previous load is cancelled, and its result is discarded even if it ignores the token.
            if (actionCancellations.Remove(name, out var previousSource)) { supersededSources.Add(previousSource); previousSource.Cancel(); }
            actionCancellations[name] = source = CancellationTokenSource.CreateLinkedTokenSource(Closed);
            trace?.Start();
            try { return (await action(value, detail, source.Token), true, TraceOutcome.Completed); }
            catch (OperationCanceledException) when (source.IsCancellationRequested && !Closed.IsCancellationRequested)
            {
                effects.Close();
                return (default, false, supersededSources.Contains(source) ? TraceOutcome.Superseded : TraceOutcome.Cancelled);
            }
            finally
            {
                if (actionCancellations.TryGetValue(name, out var current) && current == source) actionCancellations.Remove(name);
                supersededSources.Remove(source);
                source.Dispose(); // One per keystroke; each is linked to Closed.
            }
        }
        if (ignoredWhileRunning.Contains(name) && actionTails.ContainsKey(name)) return (default, false, TraceOutcome.Ignored);
        if (!actionCancellations.TryGetValue(name, out source))
            actionCancellations[name] = source = CancellationTokenSource.CreateLinkedTokenSource(Closed);
        var previous = actionTails.GetValueOrDefault(name) ?? Task.CompletedTask;
        var run = Run();
        actionTails[name] = run;
        try { return (await run, true, TraceOutcome.Completed); }
        catch (OperationCanceledException) when (source.IsCancellationRequested && !Closed.IsCancellationRequested) { effects.Close(); return (default, true, TraceOutcome.Cancelled); }
        finally { if (actionTails.TryGetValue(name, out var tail) && tail == run) actionTails.Remove(name); }

        async Task<JsonValue?> Run()
        {
            try { await previous; } catch { /* The previous invocation reported its own failure. */ }
            source.Token.ThrowIfCancellationRequested();
            trace?.Start();
            return await action(value, detail, source.Token);
        }
    }

    // A handler's automatic render, completing with the render's ID; with Refresh.None the reply is sent at once.
    private Task<int> Render(Refresh refresh, string? action = null) => refresh.IsNone ? Task.FromResult(0) : RequestRender(refresh.Region, action);
    private Task<int> RequestRender(string? region = null, string? action = null)
    {
        if (region is not null) CheckRegion(region, action);
        TaskCompletionSource<int> completion;
        if (region is null || pendingPage is not null || !regions.ContainsKey(region))
            completion = pendingPage ??= new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        else if (!pendingRegions.TryGetValue(region, out completion!))
            pendingRegions[region] = completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        // WebView2 rejects messages until the page has loaded (E_PENDING), so a render requested before then, such as one after
        // a notification click that started the app, waits for the page's ready message.
        if (!rendering && (connected.Task.IsCompletedSuccessfully || handle == 0)) _ = RenderLoop();
        return completion.Task;
    }
    private async Task RenderLoop()
    {
        rendering = true;
        try
        {
            while (pendingPage is not null || pendingRegions.Count > 0)
            {
                if (pendingPage is { } page)
                {
                    pendingPage = null;
                    var covered = pendingRegions.Values.ToArray();
                    pendingRegions.Clear();
                    try { var id = await RenderPageAsync(); page.TrySetResult(id); foreach (var c in covered) c.TrySetResult(id); }
                    catch (Exception e) { page.TrySetException(e); foreach (var c in covered) c.TrySetException(e); }
                }
                else
                {
                    var (name, completion) = pendingRegions.First();
                    pendingRegions.Remove(name);
                    try { completion.TrySetResult(await RenderRegionAsync(name)); }
                    catch (Exception e) { completion.TrySetException(e); }
                }
            }
        }
        finally { rendering = false; }
    }

    private async Task<string> RenderPageHtmlAsync()
    {
        var renderContext = new RenderContext(Viewport);
        RenderContext.Current.Value = renderContext;
        try
        {
            var html = await render();
            regions = renderContext.Regions;
            seenRegions.UnionWith(regions.Keys);
            pageRendered = true;
            return html;
        }
        finally { RenderContext.Current.Value = null; }
    }
    // Each returns the render's ID: its revision, which the page reports its own time for when tracing.
    private async Task<int> RenderPageAsync()
    {
        var started = Tracing ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var html = await RenderPageHtmlAsync();
        var id = ++revision;
        var bytes = Post(w => { w.WriteString("kind", "render"); w.WriteNumber("revision", id); w.WriteString("html", html); if (started != 0) w.WriteBoolean("trace", true); });
        if (started != 0) AwaitPage(new HelixTraceEntry { Kind = TraceKind.Render, Id = id, MarkupTime = System.Diagnostics.Stopwatch.GetElapsedTime(started), Bytes = bytes });
        return id;
    }
    private async Task<int> RenderRegionAsync(string name)
    {
        // A page render since the request may have removed the region; like an unknown region, it then renders the page.
        if (!regions.TryGetValue(name, out var region)) return await RenderPageAsync();
        var started = Tracing ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var renderContext = new RenderContext(Viewport);
        RenderContext.Current.Value = renderContext;
        string html;
        try { html = await region(); }
        finally { RenderContext.Current.Value = null; }
        foreach (var (key, factory) in renderContext.Regions) { regions[key] = factory; seenRegions.Add(key); }
        var id = ++revision;
        var bytes = Post(w =>
        {
            w.WriteString("kind", "region"); w.WriteString("name", name); w.WriteNumber("revision", id); w.WriteString("html", html);
            if (started != 0) w.WriteBoolean("trace", true);
        });
        if (started != 0) AwaitPage(new HelixTraceEntry { Kind = TraceKind.Render, Id = id, Name = name, MarkupTime = System.Diagnostics.Stopwatch.GetElapsedTime(started), Bytes = bytes });
        return id;
    }
    private (int First, int Count)? Viewport(string name) => viewports.TryGetValue(name, out var viewport) ? viewport : null;

    private void Reply(long id, JsonValue? result, string? error) => Post(w =>
    {
        w.WriteString("kind", "reply"); w.WriteNumber("id", id); w.WritePropertyName("value"); w.WriteValue(result);
        if (error is not null) w.WriteString("error", error);
    });
    // Returns the message's size in UTF-8 bytes; 0 when there is no page to post to.
    private int Post(Action<JsonOutput> write)
    {
        if ((handle == 0 && headless is null) || Closed.IsCancellationRequested) return 0;
        var writer = new JsonOutput();
        writer.WriteStartObject(); write(writer); writer.WriteEndObject();
        var json = writer.ToString();
        if (headless is not null) { headless.Receive(json); return Encoding.UTF8.GetByteCount(json); }
        var result = Native.Post(handle, json);
        if (result < 0) throw new InvalidOperationException($"WebView2 message failed: 0x{result:X8}");
        return Encoding.UTF8.GetByteCount(json);
    }
    // The UI thread's context. Continuations run in the queue of any window still open on the thread, so work a window
    // started keeps going after that window closes while others stay open.
    private sealed class UiContext : SynchronizationContext
    {
        [ThreadStatic] internal static UiContext? OnThread;
        private readonly List<DesktopWindow> windows = [];
        internal void Add(DesktopWindow window) { lock (windows) windows.Add(window); }
        internal void Remove(DesktopWindow window) { lock (windows) windows.Remove(window); }
        internal DesktopWindow[] Windows() { lock (windows) return [.. windows]; }
        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (windows) foreach (var window in windows) if (window.Enqueue(d, state)) return;
        }
        public override SynchronizationContext CreateCopy() => this;
    }
}

