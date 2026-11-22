using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Win32;
using Abi = Helix.Interop.WebView2Abi;

namespace Helix.Interop;

internal sealed unsafe partial class WindowsHost
{
    private void Menu(Point point)
    {
        var menu = GetSystemMenu(window, 0);
        EnableMenuItem(menu, SysRestore, IsZoomed(window) != 0 ? 0u : 1u);
        EnableMenuItem(menu, SysMaximize, IsZoomed(window) != 0 || !Resizable ? 1u : 0u);
        EnableMenuItem(menu, 0xF010, IsZoomed(window) != 0 ? 1u : 0u);
        EnableMenuItem(menu, 0xF000, IsZoomed(window) != 0 || !Resizable ? 1u : 0u);
        EnableMenuItem(menu, SysMinimize, IsIconic(window) != 0 ? 1u : 0u);
        var command = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, window, 0);
        if (command != 0) PostMessage(window, 0x112, command, (nint)((point.X & 0xFFFF) | (point.Y << 16)));
    }
    private bool GetMaximizedArea(out Rect monitor, out Rect work)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        if (GetMonitorInfo(MonitorFromWindow(window, 2), ref info) == 0)
        {
            monitor = work = default;
            return false;
        }
        monitor = info.Monitor; work = info.Work;
        for (uint edge = 0; edge < 4; edge++)
        {
            var bar = new AppBarData { Size = (uint)sizeof(AppBarData), Edge = edge, Rect = monitor };
            if (SHAppBarMessage(11, ref bar) == 0) continue;
            switch (edge) { case 0: work.Left += 2; break; case 1: work.Top += 2; break; case 2: work.Right -= 2; break; case 3: work.Bottom -= 2; break; }
        }
        return true;
    }
    private int HitTest(Point screen)
    {
        GetWindowRect(window, out var bounds);
        var dpi = GetDpiForWindow(window);
        var edge = GetSystemMetricsForDpi(32, dpi) + GetSystemMetricsForDpi(92, dpi);
        if (IsZoomed(window) == 0 && Resizable)
        {
            var left = screen.X < bounds.Left + edge; var right = screen.X >= bounds.Right - edge;
            var top = screen.Y < bounds.Top + edge; var bottom = screen.Y >= bounds.Bottom - edge;
            if (top) return left ? 13 : right ? 14 : 12;
            if (bottom) return left ? 16 : right ? 17 : 15;
            if (left) return 10;
            if (right) return 11;
        }
        ScreenToClient(window, ref screen);
        if (nonClient != 0)
        {
            int region = 0;
            if (((delegate* unmanaged[Stdcall]<nint, Point, int*, int>)Com.Method(nonClient, Abi.CompositionController4.GetNonClientRegionAtPoint))(nonClient, screen, &region) >= 0 && region == HtCaption) return HtCaption;
        }
        return HtClient;
    }
    // Black is transparent on the glass a backdrop needs (BLACK_BRUSH, a stock object that is never deleted).
    private nint Brush => Backdrop == WindowBackdrop.None ? backgroundBrush : GetStockObject(4);
    private static Point Position(nint packed) => new(unchecked((short)packed), unchecked((short)(packed >> 16)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Procedure(nint hwnd, uint id, nuint wp, nint lp)
    {
        WindowsHost? host = null;
        try
        {
            var token = GetWindowLongPtr(hwnd, -21);
            if (id == 0x81)
            {
                token = *(nint*)lp; // CREATESTRUCT.lpCreateParams is its first field.
                SetWindowLongPtr(hwnd, -21, token);
            }
            if (token == 0) return DefWindowProc(hwnd, id, wp, lp);
            host = (WindowsHost)GCHandle.FromIntPtr(token).Target!; host.window = hwnd;
            // DWM's hidden stock caption rectangles must not override custom hit tests or clicks.
            if (id is not (0x84 or 0x85 or 0x86)
                && DwmDefWindowProc(hwnd, id, wp, lp, out var handled) != 0) return handled;
            return host.WindowMessage(id, wp, lp);
        }
        catch (Exception exception)
        {
            host?.OnError(exception);
            return id == 0x81 ? 0 : DefWindowProc(hwnd, id, wp, lp);
        }
    }
    private nint WindowMessage(uint id, nuint wp, nint lp)
    {
        if (id == TaskbarCreated && trayAdded) { trayAdded = false; TrayAdd(trayTooltip); } // Explorer restarted.
        if (Hook is { } hook && hook(id, wp, lp) is { } handled) return handled;
        switch (id)
        {
            // The custom frame: the client area covers the whole window, hit tests come from the page, and nothing non-client
            // is painted. The system frame leaves all of this to DefWindowProc.
            case 0x83 when wp != 0 && !SystemFrame:
                if (IsZoomed(window) != 0 && GetMaximizedArea(out _, out var work))
                    *(Rect*)lp = work;
                return 0;
            case 0x84 when !SystemFrame: return HitTest(Position(lp));
            case 0x85 when !SystemFrame: return 0;
            case 0x86 when !SystemFrame: return 1;
            case 0x20 when (lp & 0xffff) == HtClient: UpdateCursor(); return 1;
            case >= 0x200 and <= 0x20E:
            case 0x2A3:
                if (composition == 0) break;
                var mouse = Position(lp);
                if (id is 0x20A or 0x20E) ScreenToClient(window, ref mouse);
                if (id == 0x200 && !trackingMouse)
                {
                    var track = new TrackMouse { Size = (uint)sizeof(TrackMouse), Flags = 2, Window = window };
                    trackingMouse = TrackMouseEvent(ref track) != 0;
                }
                if (id == 0x2A3) trackingMouse = false;
                if (id is 0x201 or 0x204 or 0x207 or 0x20B) { SetFocus(window); SetCapture(window); }
                if (id is 0x202 or 0x205 or 0x208 or 0x20C) ReleaseCapture();
                Com.Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, Point, int>)Com.Method(composition, Abi.CompositionController.SendMouseInput))(composition, id, (uint)wp & 0xffff, (uint)(wp >> 16), mouse));
                return 0;
            case 0x245 or 0x246 or 0x247 or 0x249 or 0x24A: // WM_POINTERUPDATE, DOWN, UP, ENTER, LEAVE
                if (ForwardPointer(id, (uint)(wp & 0xFFFF))) return 0;
                break;
            case 0x24:
                var minmax = (MinMaxInfo*)lp; var dpi = GetDpiForWindow(window);
                // The minimum is the page's size; a system frame is added around it.
                var minimum = new Rect { Right = MulDiv(minimumWidth, (int)dpi, 96), Bottom = MulDiv(minimumHeight, (int)dpi, 96) };
                if (SystemFrame) AdjustWindowRectExForDpi(ref minimum, (uint)GetWindowLongPtr(window, -16), GetMenu(window) != 0 ? 1 : 0, (uint)GetWindowLongPtr(window, -20), dpi);
                minmax->MinTrackSize = new Point(minimum.Right - minimum.Left, minimum.Bottom - minimum.Top);
                // The outer window, not just its client area, must stay inside the work area.
                // Otherwise the shell can treat it as full-screen and obscure the taskbar.
                // A system frame maximizes as Windows sizes it, with its borders past the work area's edges.
                if (!SystemFrame && GetMaximizedArea(out var monitor, out var maxWork))
                {
                    minmax->MaxPosition = new Point(maxWork.Left - monitor.Left, maxWork.Top - monitor.Top);
                    minmax->MaxSize = new Point(maxWork.Right - maxWork.Left, maxWork.Bottom - maxWork.Top);
                }
                return 0;
            case 0x2E0:
                var rect = *(Rect*)lp;
                SetWindowPos(window, 0, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, 0x14); Resize(); return 0;
            case 0x231: // WM_ENTERSIZEMOVE. A bounded update cadence leaves time for the browser/compositor to render.
                interactiveSizing = SetTimer(window, 71, 16, 0) != 0; return 0;
            case 0x113 when wp == 71:
                if (interactiveSizing) Resize(); return 0;
            case 0x232: // WM_EXITSIZEMOVE: apply the final exact client size, regardless of timer delivery.
                KillTimer(window, 71); interactiveSizing = false; Resize(); return 0;
            case 5:
                // WM_TIMER has low priority and can starve under continuous resize messages.
                // Apply eligible samples here too, while bounding expensive cross-process updates.
                if (!interactiveSizing || Environment.TickCount64 - lastViewportUpdate >= 16) Resize();
                if (sizeMode != (int)wp) { sizeMode = (int)wp; WindowState(); }
                return 0;
            case 3: if (controller != 0) Com.Call(controller, Abi.Controller.NotifyParentWindowPositionChanged); break;
            case 6: WindowState(); break;
            case 7: if (controller != 0) Com.SetInt(controller, Abi.Controller.MoveFocus, 0); break;
            case 0xA5 when wp == HtCaption: Menu(Position(lp)); return 0;
            case 0x112 when (wp & 0xFFF0) == SysKeyMenu && lp == 32 && !SystemFrame: Command(4); return 0; // A system frame's is placed by Windows.
            case DispatchMessageId: if (!disposed) dispatch(state); return 0;
            case 0x10:
                // A modal window re-enables its owner first; otherwise Windows activates another application.
                if (modalOwner != 0) EnableWindow(modalOwner, 1);
                CloseController(); DestroyWindow(window); return 0;
            case 2:
                closed = true;
                TrayRemove();
                if (topLevel) { topLevel = false; openTopLevel--; }
                if (instanceProperty is not null) RemoveProp(window, instanceProperty);
                if (Destroyed is { } destroyed) Defer(destroyed);
                return 0;
            case 0x82: SetWindowLongPtr(window, -21, 0); break;
            case 0x14:
                GetClientRect(window, out var client); FillRect((nint)wp, client, Brush); return 1;
            case 0xF:
                var dc = BeginPaint(window, out var paint);
                FillRect(dc, paint.Rect, Brush); EndPaint(window, paint); return 0;
        }
        return DefWindowProc(window, id, wp, lp);
    }
}
