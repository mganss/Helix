using static Helix.Interop.Win32;

namespace Helix.Interop;

// Runtime window control, top-level and owned windows, theme, tray and taskbar. All members run on the window's UI thread.
internal sealed unsafe partial class WindowsHost
{
    private const uint TrayMessage = 0x8000 + 72;
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private static readonly uint TaskbarButtonCreated = RegisterWindowMessage("TaskbarButtonCreated");
    // Work that must run after the current message is dispatched, such as cleaning up a destroyed secondary window.
    [ThreadStatic] private static List<Action>? deferred;
    // Windows without an owner. The message loop runs until none is left on its thread.
    [ThreadStatic] private static int openTopLevel;
    private bool topLevel;
    private string? instanceProperty;
    private bool trayAdded;
    private string trayTooltip = "";
    private nint trayIcon;

    /// <summary>Sees every window message first; a non-null result handles it.</summary>
    internal Func<uint, nuint, nint, nint?>? Hook { get; set; }
    /// <summary>Runs after the window is destroyed, outside its window procedure.</summary>
    internal Action? Destroyed { get; set; }
    internal nint ModalOwner { get; set; }
    internal nint Window => window;

    internal static void Defer(Action action) => (deferred ??= []).Add(action);
    internal static void RunDeferred()
    {
        while (deferred is { Count: > 0 } list)
        {
            var actions = list.ToArray();
            list.Clear();
            foreach (var action in actions) action();
        }
    }

    /// <summary>Starts WebView2 for a window whose owner's message loop is already running.</summary>
    internal void Open()
    {
        try { Start(); } catch (Exception exception) { OnError(exception); }
    }

    internal void MarkInstance(string id)
    {
        instanceProperty = ShellNative.InstanceProperty(id);
        SetProp(window, instanceProperty, 1);
    }

    internal void SetTitle(string title) => SetWindowText(window, title);
    internal void SetTopmost(bool topmost) => SetWindowPos(window, topmost ? -1 : -2, 0, 0, 0, 0, 0x13);
    internal void Show(int command) => ShowWindow(window, command);
    internal void Activate()
    {
        if (IsIconic(window) != 0) ShowWindow(window, 9);
        else if (IsWindowVisible(window) == 0) ShowWindow(window, 5);
        SetForegroundWindow(window);
    }
    internal void Enable(bool enabled) => EnableWindow(window, enabled ? 1 : 0);

    /// <summary>Callable from any thread: the caller's thread is made per-monitor aware for the call, so Windows does not
    /// scale the rectangle for a DPI-unaware thread.</summary>
    internal WindowBounds GetBounds()
    {
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            GetWindowRect(window, out var r);
            var dpi = (int)GetDpiForWindow(window);
            return new(MulDiv(r.Left, 96, dpi), MulDiv(r.Top, 96, dpi), MulDiv(r.Right - r.Left, 96, dpi), MulDiv(r.Bottom - r.Top, 96, dpi));
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }
    internal void SetBounds(WindowBounds bounds)
    {
        var dpi = (int)GetDpiForWindow(window);
        if (IsZoomed(window) != 0 || IsIconic(window) != 0) ShowWindow(window, 9);
        SetWindowPos(window, 0, MulDiv(bounds.X, dpi, 96), MulDiv(bounds.Y, dpi, 96), MulDiv(bounds.Width, dpi, 96), MulDiv(bounds.Height, dpi, 96), 0x14);
    }
    internal void Center()
    {
        if (!GetMaximizedArea(out _, out var work)) return;
        GetWindowRect(window, out var r);
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        SetWindowPos(window, 0, work.Left + (work.Right - work.Left - width) / 2, work.Top + (work.Bottom - work.Top - height) / 2, 0, 0, 0x15);
    }

    /// <summary>The restored bounds (physical pixels, workspace coordinates) and whether the window is maximized.</summary>
    internal (Rect Normal, bool Maximized) GetPlacement()
    {
        var placement = new WindowPlacement { Length = (uint)sizeof(WindowPlacement) };
        GetWindowPlacement(window, ref placement);
        return (placement.NormalPosition, placement.ShowCommand == 3 || (placement.ShowCommand == 2 && (placement.Flags & 2) != 0));
    }
    /// <summary>Applies saved bounds while the window is still hidden. Bounds on no current monitor are ignored.</summary>
    internal void RestorePlacement(Rect normal, bool maximized)
    {
        if (normal.Right - normal.Left < 50 || normal.Bottom - normal.Top < 50 || MonitorFromRect(normal, 0) == 0) return;
        var placement = new WindowPlacement { Length = (uint)sizeof(WindowPlacement), ShowCommand = 0, NormalPosition = normal };
        SetWindowPlacement(window, placement);
        initialShow = maximized ? 3 : 1;
    }

    internal void ApplyTheme(bool dark, uint? background)
    {
        var value = dark ? 1 : 0;
        DwmSetWindowAttribute(window, 20, &value, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE: dark frame edges on Windows 11, and a dark system caption.
        ApplyMenuTheme(dark);
        if (background is not { } argb || (argb | 0xFF000000) == backgroundArgb) return;
        SetBackground(argb);
        if (controller != 0 && Backdrop == WindowBackdrop.None) SetWebBackground();
    }
    // The page's own background color behind transparent content; transparent itself over a backdrop.
    private void SetWebBackground()
    {
        var controller2 = Com.Query(controller, WebView2Abi.Controller2.Iid);
        var argb = Backdrop == WindowBackdrop.None ? backgroundArgb : 0;
        try { Com.Check(Com.SetInt(controller2, WebView2Abi.Controller2.put_DefaultBackgroundColor, unchecked((int)System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(argb)))); }
        finally { Com.Release(ref controller2); }
    }
    /// <summary>For tests: the WebView's default background as ARGB.</summary>
    internal uint ReadWebBackground()
    {
        var controller2 = Com.Query(controller, WebView2Abi.Controller2.Iid);
        try { return System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(unchecked((uint)Com.GetInt(controller2, WebView2Abi.Controller2.get_DefaultBackgroundColor))); }
        finally { Com.Release(ref controller2); }
    }
    // DWMWA_SYSTEMBACKDROP_TYPE (38) exists from Windows 11 22H2; earlier versions reject it, and the window keeps its color.
    // The frame extended over the whole client area makes it glass: black GDI paint is transparent there, so the backdrop shows
    // through wherever the WebView's surface is transparent, including space a resize exposes before the page catches up.
    private void ApplyBackdrop()
    {
        var type = Backdrop == WindowBackdrop.Acrylic ? 3 : 2; // DWMSBT_TRANSIENTWINDOW, DWMSBT_MAINWINDOW
        if (DwmSetWindowAttribute(window, 38, &type, 4) < 0) { Backdrop = WindowBackdrop.None; return; }
        DwmExtendFrameIntoClientArea(window, new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 });
    }

    // A zoom set by the host stays across navigations and reloads; users cannot change it (IsZoomControlEnabled is off).
    internal void SetZoom(double factor)
    {
        zoom = factor;
        if (controller != 0) ApplyZoom();
    }
    private void ApplyZoom() =>
        Com.Check(((delegate* unmanaged[Stdcall]<nint, double, int>)Com.Method(controller, WebView2Abi.Controller.put_ZoomFactor))(controller, zoom));
    internal string? TrackMenu(IReadOnlyList<MenuItem> items, bool tray) => ShellNative.TrackMenu(window, items, tray);

    internal void TrayAdd(string tooltip)
    {
        trayTooltip = tooltip;
        var data = TrayData(0x87); // NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP (version 4 hides the tooltip without it)
        trayAdded = ShellNotifyIcon(0, ref data) != 0;
        data.Version = 4;
        if (trayAdded) ShellNotifyIcon(4, ref data); // NOTIFYICON_VERSION_4 events
    }
    internal void TrayUpdate(string tooltip)
    {
        trayTooltip = tooltip;
        if (!trayAdded) return;
        var data = TrayData(0x84); // NIF_TIP | NIF_SHOWTIP
        ShellNotifyIcon(1, ref data);
    }
    // NIIF_USER | NIIF_LARGE_ICON: the notification shows the app's icon, which since Vista comes from hBalloonIcon.
    internal void TrayNotify(string title, string text) => TrayNotify(title, text, 0x4 | 0x20, legacy: false);
    /// <summary>infoFlags: NIIF_* (0 none, 1 info, 4 user icon, 0x20 large). legacy: send it as a pre-Vista icon (version 0),
    /// as Windows Forms does. For diagnosing notifications that do not appear.</summary>
    internal void TrayNotify(string title, string text, uint infoFlags, bool legacy)
    {
        if (!trayAdded) throw new InvalidOperationException("The tray icon is not shown; notifications come from it.");
        var data = TrayData(0x10); // NIF_INFO
        Copy(title, data.InfoTitle, 64);
        Copy(text, data.Info, 256);
        data.InfoFlags = infoFlags;
        if ((infoFlags & 0x4) != 0) data.BalloonIcon = largeIcon != 0 ? largeIcon : LoadIcon(0, 32512);
        if (legacy) { var version = TrayData(0); version.Version = 0; ShellNotifyIcon(4, ref version); data.Version = 10000; } // uTimeout
        try { if (ShellNotifyIcon(1, ref data) == 0) throw new InvalidOperationException("Windows did not accept the notification."); }
        finally { if (legacy) { var version = TrayData(0); version.Version = 4; ShellNotifyIcon(4, ref version); } }
    }
    /// <summary>Shows an icon made from .ico file contents, or the window's small icon for null.</summary>
    internal void TraySetIcon(byte[]? ico)
    {
        var previous = trayIcon;
        trayIcon = ico is null ? 0 : ShellNative.CreateIcon(ico, GetSystemMetrics(49)); // SM_CXSMICON, as for the window icon
        if (trayAdded) { var data = TrayData(0x2); if (ShellNotifyIcon(1, ref data) != 0) TrayIconsApplied++; } // NIF_ICON
        if (previous != 0) DestroyIcon(previous);
    }
    /// <summary>For tests: the icon set with <see cref="TraySetIcon"/>, how often the notification area accepted one, and
    /// whether the icon is shown (a desktop without Explorer has no notification area).</summary>
    internal nint TrayIconHandle => trayIcon;
    internal int TrayIconsApplied;
    internal bool TrayShown => trayAdded;
    internal void TrayRemove()
    {
        if (trayIcon != 0) { DestroyIcon(trayIcon); trayIcon = 0; }
        if (!trayAdded) return;
        var data = TrayData(0);
        ShellNotifyIcon(2, ref data);
        trayAdded = false;
    }
    private NotifyIconData TrayData(uint flags)
    {
        var data = new NotifyIconData
        {
            Size = (uint)sizeof(NotifyIconData),
            Window = window,
            Id = 1,
            Flags = flags,
            CallbackMessage = TrayMessage,
            Icon = trayIcon != 0 ? trayIcon : smallIcon != 0 ? smallIcon : LoadIcon(0, 32512)
        };
        Copy(trayTooltip, data.Tip, 128);
        return data;
    }
    private static void Copy(string text, char* target, int capacity)
    {
        var length = Math.Min(text.Length, capacity - 1);
        text.AsSpan(0, length).CopyTo(new Span<char>(target, length));
        target[length] = '\0';
    }

    /// <summary>Drags the files out of the window once the current message has been handled, so the drag loop does not run inside
    /// a WebView2 event, and only while the left button that started the page's drag is still down. Completes with the DROPEFFECT
    /// the target took, 0 when the drag was cancelled, refused, or not started. Throws now when a path does not exist.</summary>
    internal Task<uint> StartDrag(IReadOnlyList<string> paths, uint allowed)
    {
        var data = DragSource.DataObject(paths);
        var completion = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
        Defer(() =>
        {
            // VK_LBUTTON as this thread last saw it. The page needs no release afterwards: the next mouse message carries the buttons.
            try { completion.TrySetResult(closed || disposed || GetKeyState(1) >= 0 ? 0 : DragSource.Run(window, data, allowed)); }
            catch (Exception e) { completion.TrySetException(e); }
            finally { Com.Release(ref data); }
        });
        return completion.Task;
    }

    internal static bool IsTaskbarButtonCreated(uint id) => id == TaskbarButtonCreated;
    internal const uint TrayCallback = TrayMessage;
}
