namespace Helix.Interop;

/// <summary>What a native window reports to <see cref="DesktopWindow"/>, on the UI thread.</summary>
internal interface IWindowEvents
{
    /// <summary>The user or the app asked the window to close; false keeps it open.</summary>
    bool Closing();
    /// <summary>The page finished loading: the window is shown, unless it starts hidden, and the page has the focus.</summary>
    void Loaded();
    void SecondInstance(string[] args);
    void TrayClicked();
    void TrayMenu();
    void TrayNotificationClicked();
    void TrayShownChanged();
    /// <summary>A registered hotkey was pressed; false when the id is not this window's.</summary>
    bool HotKey(int id);
    void Power(PowerSignal signal);
    void Session(SessionChange change);
    /// <summary>The session is ending; the window closes right after.</summary>
    void SessionEnding(SessionEndReason reason);
    /// <summary>Theme, accent or contrast settings may have changed.</summary>
    void SettingsChanged();
    /// <summary>The taskbar button was created again, so progress and badge must be set again.</summary>
    void TaskbarButtonCreated();
    /// <summary>The window's scaling changed, so what is drawn for a scale, the badge, must be drawn again.</summary>
    void ScaleChanged();
    void MenuCommand(string id);
}

internal enum PowerSignal { Suspend, Resume, StatusChanged }

/// <summary>A native window with a web view: the part of a Helix window each platform implements. Every member runs on the
/// window's UI thread unless it says otherwise.</summary>
internal abstract class WindowHost : IDisposable
{
    // ShowWindow commands, which every host understands.
    internal const int ShowHide = 0, ShowNormal = 5, ShowMinimized = 6, ShowMaximized = 3, ShowRestore = 9;

    // Work that must run after the current message or callback is handled, such as cleaning up a destroyed secondary window.
    [ThreadStatic] private static List<Action>? deferred;
    internal static void Defer(Action action)
    {
        // AppKit delivers WebKit callbacks through run loop sources, not events, so the loop may not come round: drain from the queue.
        if (OperatingSystem.IsMacOS() && deferred is not { Count: > 0 }) Mac.CocoaHost.Later(static () => { });
        (deferred ??= []).Add(action);
    }
    internal static void RunDeferred()
    {
        while (deferred is { Count: > 0 } list)
        {
            var actions = list.ToArray();
            list.Clear();
            foreach (var action in actions) action();
        }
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

    /// <summary>Where the current step of starting the browser is, for error messages.</summary>
    internal abstract string Stage { get; }
    /// <summary>The handle <see cref="Native"/> hands out for this host.</summary>
    internal abstract nint Handle { get; }
    /// <summary>Renders the first page while the web view starts, instead of before the window exists (Windows only).</summary>
    internal Func<string>? InitialPage { get; set; }
    /// <summary>Runs after the window is destroyed, outside its window procedure.</summary>
    internal Action? Destroyed { get; set; }
    /// <summary>Asked before a link opens outside the app; false keeps it closed.</summary>
    internal Func<string, bool>? LinkOpening { get; set; }
    /// <summary>Answers requests below the app origin other than the document, given the request and the decoded path after the
    /// origin, by calling <see cref="Respond"/> now or after <see cref="DeferRequest"/>. False means not handled, and the asset
    /// folder is tried next. Set before the window starts.</summary>
    internal Func<nint, string, bool>? Resources { get; set; }
    /// <summary>The backdrop asked for, and after <see cref="Create"/> the one in effect: None where the platform refused it.</summary>
    internal WindowBackdrop Backdrop { get; set; }

    internal abstract nint Create(string title, int width, int height, WindowHost? owner);
    /// <summary>Runs the UI thread's loop until its last top-level window closes; returns a failure code, 0 for success.</summary>
    internal abstract int Run();
    /// <summary>Starts the browser of a window opened while its owner's loop already runs.</summary>
    internal abstract void Open();
    /// <summary>The exception for a failed <see cref="Run"/> result.</summary>
    internal abstract Exception Failure(int result);
    internal abstract void SetBackground(uint argb);
    /// <summary>Reports window events to <paramref name="events"/>: called once by an interactive window after it is created.</summary>
    internal abstract void Attach(IWindowEvents events);

    internal abstract int Post(string json);
    /// <summary>Asks the loop to call the window's dispatch callback. Callable from any thread.</summary>
    internal abstract void Dispatch();
    /// <summary>1 minimize, 2 maximize or restore, 3 close, 4 window menu.</summary>
    internal abstract void Command(int command);
    internal abstract unsafe void Execute(string code, delegate* unmanaged[Cdecl]<nint, int, char*, void> callback, nint callbackState);
    internal abstract void Respond(nint request, ResourceResponse response);
    /// <summary>Keeps a request open after the event returns; returns the deferral to pass to <see cref="CompleteRequest"/>.</summary>
    internal abstract nint DeferRequest(nint request);
    /// <summary>Ends a deferred request; safe after the window has closed.</summary>
    internal abstract void CompleteRequest(nint request, nint deferral);
    internal abstract void MarkInstance(string id);

    internal abstract void SetTitle(string title);
    internal abstract void SetTopmost(bool topmost);
    internal abstract void Show(int command);
    internal abstract void Activate();
    internal abstract void Enable(bool enabled);
    /// <summary>Disables <paramref name="owner"/> until this window closes.</summary>
    internal abstract void BeginModal(WindowHost owner);
    internal abstract WindowState State { get; }
    internal abstract bool IsVisible { get; }
    /// <summary>Callable from any thread.</summary>
    internal abstract WindowBounds GetBounds();
    internal abstract void SetBounds(WindowBounds bounds);
    internal abstract void Center();
    /// <summary>The restored bounds in the platform's pixels and whether the window is maximized.</summary>
    internal abstract (Win32.Rect Normal, bool Maximized) GetPlacement();
    /// <summary>Applies saved bounds while the window is still hidden. Bounds on no current monitor are ignored.</summary>
    internal abstract void RestorePlacement(Win32.Rect normal, bool maximized);
    internal abstract void ApplyTheme(bool dark, uint? background);
    internal abstract void SetZoom(double factor);
    internal abstract void Flash();

    internal abstract string? TrackMenu(IReadOnlyList<MenuItem> items, bool tray);
    internal abstract void SetMenuBar(IReadOnlyList<MenuItem>? items);
    internal abstract MessageResult ShowMessage(string text, string title, MessageButtons buttons, MessageIcon icon);
    internal abstract string[]? FileDialog(bool save, bool folder, bool multiple, FileDialogOptions options);
    internal abstract Task<uint> StartDrag(IReadOnlyList<string> paths, uint allowed);

    internal abstract void TrayAdd(string tooltip);
    internal abstract void TrayUpdate(string tooltip);
    /// <summary>False when nothing was shown.</summary>
    internal abstract bool TrayNotify(string title, string text);
    internal abstract bool TrayNotify(string title, string text, uint infoFlags, bool legacy);
    /// <summary>Whether the icon is in the notification area. Callable from any thread.</summary>
    internal abstract bool TrayShown { get; }
    internal abstract void TraySetIcon(byte[]? ico);
    internal abstract void TrayRemove();
    /// <summary>For tests: the icon set, how often the notification area accepted one, and whether the icon is shown.</summary>
    internal abstract (nint Icon, int Applied, bool Shown) TrayState { get; }

    internal abstract void SetProgress(ProgressState state, double? value);
    /// <summary>Shows a badge: an icon file, a drawn count, or nothing for 0 without a file. True when the platform accepted it.</summary>
    internal abstract bool SetBadge(int count, string? file, string description);
    /// <summary>0 on success, else the platform's error code (1409 for a combination another app holds).</summary>
    internal abstract int RegisterHotKey(int id, uint modifiers, uint key);
    internal abstract void UnregisterHotKey(int id);

    internal Action<int, int>? FindChanged;
    internal abstract void StartFind(string text, FindOptions options, Action<int, int> completed);
    internal abstract void FindNext();
    internal abstract void FindPrevious();
    internal abstract void StopFind();
    internal abstract (int Match, int Count) Status();

    internal abstract void ShowPrintDialog(bool system);
    internal abstract void Print(PrintOptions? options, Action<int, int> completed);
    internal abstract void PrintToPdf(string path, PrintOptions? options, Action<int, int> completed);

    /// <summary>For tests: the browser settings in effect.</summary>
    internal abstract (bool Autofill, bool PasswordSaving, bool ContextMenus, bool DevTools) ReadSettings();
    /// <summary>For tests: the web view's default background as ARGB.</summary>
    internal abstract uint ReadWebBackground();
    /// <summary>For tests: whether power and session notifications are registered.</summary>
    internal abstract (bool Suspend, bool Session) PowerRegistrations { get; }
    /// <summary>For tests: the state of the last menu bar entry painted dark.</summary>
    internal virtual uint BarItemState => 0;

    public abstract void Dispose();
}
