using System.Runtime.InteropServices;
using static Helix.Interop.Win32;

namespace Helix.Interop;

// Runtime window control, top-level and owned windows, theme, tray and taskbar. All members run on the window's UI thread.
internal sealed unsafe partial class WindowsHost
{
    private const uint TrayMessage = 0x8000 + 72;
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private static readonly uint TaskbarButtonCreated = RegisterWindowMessage("TaskbarButtonCreated");
    // Windows without an owner. The message loop runs until none is left on its thread.
    [ThreadStatic] private static int openTopLevel;
    private bool topLevel;
    private string? instanceProperty;
    private bool trayAdded, trayWanted;
    /// <summary>For tests: whether the notification area accepts the icon; null asks Windows.</summary>
    internal bool? TrayAreaForTest;
    private string trayTooltip = "";
    private nint trayIcon;
    private int trayIconsApplied;
    private nint modalOwner;
    private IWindowEvents? events;
    private nint suspendNotification;
    private bool sessionNotification;

    /// <summary>Sees every window message first; a non-null result handles it.</summary>
    private Func<uint, nuint, nint, nint?>? Hook { get; set; }
    internal nint Window => window;

    /// <summary>Starts WebView2 for a window whose owner's message loop is already running.</summary>
    internal override void Open()
    {
        try { Start(); } catch (Exception exception) { OnError(exception); }
    }

    // Top-level windows get WM_POWERBROADCAST anyway; the registration adds sleep on modern standby systems.
    internal override void Attach(IWindowEvents events)
    {
        this.events = events;
        Hook = DesktopMessage;
        suspendNotification = RegisterSuspendResumeNotification(window, 0); // DEVICE_NOTIFY_WINDOW_HANDLE
        sessionNotification = WTSRegisterSessionNotification(window, 0) != 0; // NOTIFY_FOR_THIS_SESSION
    }
    private void StopPowerEvents()
    {
        if (suspendNotification != 0) UnregisterSuspendResumeNotification(suspendNotification);
        if (sessionNotification) WTSUnRegisterSessionNotification(window);
        suspendNotification = 0; sessionNotification = false;
    }
    internal override (bool Suspend, bool Session) PowerRegistrations => (suspendNotification != 0, sessionNotification);

    // The messages an interactive window turns into events. Runs inside the window procedure, before the host's own handling.
    private nint? DesktopMessage(uint id, nuint wp, nint lp)
    {
        var windowEvents = this.events!;
        if (menuHook?.Invoke(id, wp, lp) is { } menuHandled) return menuHandled;
        switch (id)
        {
            case 0x10: // WM_CLOSE
                // A window that failed closes without asking: an app that hides on close would linger without a page.
                return result < 0 || windowEvents.Closing() ? null : 0;
            case 0x4A when ((CopyData*)lp)->Data == ShellNative.ForwardMarker: // WM_COPYDATA from SingleInstance
                var forwarded = ShellNative.ReadForwarded(lp);
                Activate();
                windowEvents.SecondInstance(forwarded);
                return 1;
            case TrayMessage:
                switch ((uint)(lp & 0xFFFF))
                {
                    case 0x400 or 0x401: windowEvents.TrayClicked(); break; // NIN_SELECT, NIN_KEYSELECT
                    case 0x7B: windowEvents.TrayMenu(); break; // WM_CONTEXTMENU
                    case 0x405: windowEvents.TrayNotificationClicked(); break; // NIN_BALLOONUSERCLICK
                }
                return 0;
            case 0x218: // WM_POWERBROADCAST
                switch (wp)
                {
                    case 0x4: windowEvents.Power(PowerSignal.Suspend); break; // PBT_APMSUSPEND
                    case 0x7 or 0x12: windowEvents.Power(PowerSignal.Resume); break; // PBT_APMRESUMESUSPEND, PBT_APMRESUMEAUTOMATIC
                    case 0xA: windowEvents.Power(PowerSignal.StatusChanged); break; // PBT_APMPOWERSTATUSCHANGE
                }
                return null;
            case 0x2B1 when wp is 7 or 8: // WM_WTSSESSION_CHANGE: WTS_SESSION_LOCK, UNLOCK
                windowEvents.Session(wp == 7 ? SessionChange.Lock : SessionChange.Unlock);
                return null;
            case 0x16 when wp != 0: // WM_ENDSESSION with the session really ending
                EndSession(lp);
                return 0;
            case 2: StopPowerEvents(); return null; // WM_DESTROY
            case 0x312 when windowEvents.HotKey((int)wp): return 0; // WM_HOTKEY
            case 0x1A or 0x15 or 0x320: // WM_SETTINGCHANGE, WM_SYSCOLORCHANGE, WM_DWMCOLORIZATIONCOLORCHANGED
                windowEvents.SettingsChanged();
                return null;
            case 0x2E0: // WM_DPICHANGED; the window procedure resizes the window.
                windowEvents.ScaleChanged();
                return null;
        }
        if (id == TaskbarButtonCreated) windowEvents.TaskbarButtonCreated();
        return null;
    }
    // Windows may end the process once WM_ENDSESSION returns, so the window closes here: Closing runs (see WM_CLOSE), the
    // placement is saved and WebView2 shuts down.
    private void EndSession(nint flags)
    {
        var reason = ((ulong)flags & 1) != 0 ? SessionEndReason.CloseApp // ENDSESSION_CLOSEAPP
            : ((ulong)flags & 0x80000000) != 0 ? SessionEndReason.Logoff : SessionEndReason.Shutdown; // ENDSESSION_LOGOFF
        events!.SessionEnding(reason);
        SendMessage(window, 0x10, 0, 0); // WM_CLOSE
        // The message was sent, not posted, so the loop may wait in GetMessage; this lets it clean up and end after the last window.
        PostThreadMessage(GetCurrentThreadId(), 0, 0, 0);
    }

    internal override void MarkInstance(string id)
    {
        instanceProperty = ShellNative.InstanceProperty(id);
        SetProp(window, instanceProperty, 1);
    }

    internal override void SetTitle(string title) => SetWindowText(window, title);
    internal override void SetTopmost(bool topmost) => SetWindowPos(window, topmost ? -1 : -2, 0, 0, 0, 0, 0x13);
    internal override void Show(int command) => ShowWindow(window, command);
    internal override void Activate()
    {
        if (IsIconic(window) != 0) ShowWindow(window, 9);
        else if (IsWindowVisible(window) == 0) ShowWindow(window, 5);
        SetForegroundWindow(window);
    }
    internal override void Enable(bool enabled) => EnableWindow(window, enabled ? 1 : 0);
    internal override void BeginModal(WindowHost owner)
    {
        var ownerHost = (WindowsHost)owner;
        modalOwner = ownerHost.window;
        ownerHost.Enable(false);
    }
    internal override WindowState State => IsIconic(window) != 0 ? Helix.WindowState.Minimized : IsZoomed(window) != 0 ? Helix.WindowState.Maximized : Helix.WindowState.Normal;
    internal override bool IsVisible => IsWindowVisible(window) != 0;
    internal override void Flash() => FlashWindowEx(new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = window, Flags = 0xF }); // FLASHW_ALL | FLASHW_TIMERNOFG

    /// <summary>Callable from any thread: the caller's thread is made per-monitor aware for the call, so Windows does not
    /// scale the rectangle for a DPI-unaware thread.</summary>
    internal override WindowBounds GetBounds()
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
    internal override void SetBounds(WindowBounds bounds)
    {
        var dpi = (int)GetDpiForWindow(window);
        if (IsZoomed(window) != 0 || IsIconic(window) != 0) ShowWindow(window, 9);
        SetWindowPos(window, 0, MulDiv(bounds.X, dpi, 96), MulDiv(bounds.Y, dpi, 96), MulDiv(bounds.Width, dpi, 96), MulDiv(bounds.Height, dpi, 96), 0x14);
    }
    internal override void Center()
    {
        if (!GetMaximizedArea(out _, out var work)) return;
        GetWindowRect(window, out var r);
        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        SetWindowPos(window, 0, work.Left + (work.Right - work.Left - width) / 2, work.Top + (work.Bottom - work.Top - height) / 2, 0, 0, 0x15);
    }

    /// <summary>The restored bounds (physical pixels, workspace coordinates) and whether the window is maximized.</summary>
    internal override (Rect Normal, bool Maximized) GetPlacement()
    {
        var placement = new WindowPlacement { Length = (uint)sizeof(WindowPlacement) };
        GetWindowPlacement(window, ref placement);
        return (placement.NormalPosition, placement.ShowCommand == 3 || (placement.ShowCommand == 2 && (placement.Flags & 2) != 0));
    }
    internal override void RestorePlacement(Rect normal, bool maximized)
    {
        if (normal.Right - normal.Left < 50 || normal.Bottom - normal.Top < 50 || MonitorFromRect(normal, 0) == 0) return;
        var placement = new WindowPlacement { Length = (uint)sizeof(WindowPlacement), ShowCommand = 0, NormalPosition = normal };
        SetWindowPlacement(window, placement);
        initialShow = maximized ? 3 : 1;
    }

    internal override void ApplyTheme(bool dark, uint? background)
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
    internal override uint ReadWebBackground()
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
    internal override void SetZoom(double factor)
    {
        zoom = factor;
        if (controller != 0) ApplyZoom();
    }
    private void ApplyZoom() =>
        Com.Check(((delegate* unmanaged[Stdcall]<nint, double, int>)Com.Method(controller, WebView2Abi.Controller.put_ZoomFactor))(controller, zoom));
    internal override string? TrackMenu(IReadOnlyList<MenuItem> items, bool tray) => ShellNative.TrackMenu(window, items, tray);
    internal override MessageResult ShowMessage(string text, string title, MessageButtons buttons, MessageIcon icon) => ShellNative.Message(window, text, title, buttons, icon);
    internal override string[]? FileDialog(bool save, bool folder, bool multiple, FileDialogOptions options) => ShellNative.FileDialog(window, save, folder, multiple, options);

    internal override void SetProgress(ProgressState state, double? value) => ShellNative.SetProgress(window, state, value);
    internal override bool SetBadge(int count, string? file, string description)
    {
        var size = GetSystemMetricsForDpi(49, GetDpiForWindow(window)); // SM_CXSMICON
        nint icon = 0;
        if (file is not null)
        {
            icon = LoadImage(0, file, 1, size, size, 0x10); // IMAGE_ICON, LR_LOADFROMFILE
            if (icon == 0) throw new InvalidOperationException($"Could not load {file} as an icon.");
        }
        else if (count > 0)
            icon = ShellNative.CreateIcon(ShellNative.DrawBadge(description, size, Convert.ToUInt32(SystemTheme.Current.AccentColor[1..], 16)), size);
        try { return ShellNative.SetOverlay(window, icon, description) >= 0; }
        finally { if (icon != 0) DestroyIcon(icon); }
    }
    internal override int RegisterHotKey(int id, uint modifiers, uint key) =>
        Win32.RegisterHotKey(window, id, modifiers, key) != 0 ? 0 : Marshal.GetLastPInvokeError();
    // Windows unregisters a window's hotkeys when it is destroyed, so only Dispose needs to.
    internal override void UnregisterHotKey(int id) => Win32.UnregisterHotKey(window, id);

    internal override void TrayAdd(string tooltip)
    {
        trayTooltip = tooltip;
        trayWanted = true;
        var data = TrayData(0x87); // NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP (version 4 hides the tooltip without it)
        trayAdded = TrayAreaForTest ?? ShellNotifyIcon(0, ref data) != 0;
        data.Version = 4;
        if (trayAdded) ShellNotifyIcon(4, ref data); // NOTIFYICON_VERSION_4 events
    }
    // A taskbar was created: Explorer restarted, or the first add came before there was one.
    private void TrayRestore()
    {
        var shown = trayAdded;
        var data = TrayData(0);
        ShellNotifyIcon(2, ref data); // Windows also sends this when the DPI changes, with the icon still there.
        TrayAdd(trayTooltip);
        if (shown != trayAdded) events?.TrayShownChanged();
    }
    internal override bool TrayShown => trayAdded;
    internal override void TrayUpdate(string tooltip)
    {
        trayTooltip = tooltip;
        if (!trayAdded) return;
        var data = TrayData(0x84); // NIF_TIP | NIF_SHOWTIP
        ShellNotifyIcon(1, ref data);
    }
    // NIIF_USER | NIIF_LARGE_ICON: the notification shows the app's icon, which since Vista comes from hBalloonIcon.
    internal override bool TrayNotify(string title, string text) => TrayNotify(title, text, 0x4 | 0x20, legacy: false);
    /// <summary>infoFlags: NIIF_* (0 none, 1 info, 4 user icon, 0x20 large). legacy: send it as a pre-Vista icon (version 0),
    /// as Windows Forms does. For diagnosing notifications that do not appear.</summary>
    internal override bool TrayNotify(string title, string text, uint infoFlags, bool legacy)
    {
        if (!trayAdded) return false;
        var data = TrayData(0x10); // NIF_INFO
        Copy(title, data.InfoTitle, 64);
        Copy(text, data.Info, 256);
        data.InfoFlags = infoFlags;
        if ((infoFlags & 0x4) != 0) data.BalloonIcon = largeIcon != 0 ? largeIcon : LoadIcon(0, 32512);
        if (legacy) { var version = TrayData(0); version.Version = 0; ShellNotifyIcon(4, ref version); data.Version = 10000; } // uTimeout
        try { return ShellNotifyIcon(1, ref data) != 0; }
        finally { if (legacy) { var version = TrayData(0); version.Version = 4; ShellNotifyIcon(4, ref version); } }
    }
    /// <summary>Shows an icon made from .ico file contents, or the window's small icon for null.</summary>
    internal override void TraySetIcon(byte[]? ico)
    {
        var previous = trayIcon;
        trayIcon = ico is null ? 0 : ShellNative.CreateIcon(ico, GetSystemMetrics(49)); // SM_CXSMICON, as for the window icon
        if (trayAdded) { var data = TrayData(0x2); if (ShellNotifyIcon(1, ref data) != 0) Interlocked.Increment(ref trayIconsApplied); } // NIF_ICON
        if (previous != 0) DestroyIcon(previous);
    }
    // A desktop without Explorer has no notification area, so the icon may not be shown.
    internal override (nint Icon, int Applied, bool Shown) TrayState => (trayIcon, Volatile.Read(ref trayIconsApplied), trayAdded);
    internal override void TrayRemove()
    {
        if (trayIcon != 0) { DestroyIcon(trayIcon); trayIcon = 0; }
        trayWanted = false;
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
    internal override Task<uint> StartDrag(IReadOnlyList<string> paths, uint allowed)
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
}
