using System.Runtime.InteropServices;
using static Helix.Interop.Win32;
using Abi = Helix.Interop.WebView2Abi;

namespace Helix.Interop;

// Touch and pen. With composition hosting the WebView only gets pointer input the host forwards, and Windows would otherwise
// turn touch into mouse messages: taps click, but touch panning, pinch and pointerType 'touch'/'pen' never reach the page.
internal sealed unsafe partial class WindowsHost
{
    /// <summary>Forwards a touch or pen WM_POINTER message; false for mouse and touchpad pointers, which stay mouse messages.</summary>
    private bool ForwardPointer(uint message, uint id)
    {
        if (composition == 0 || environment == 0 || GetPointerType(id, out var type) == 0 || type is not (2 or 3)) return false; // PT_TOUCH, PT_PEN
        if (GetPointerInfo(id, out var info) == 0) return false;
        nint pointer = 0;
        try
        {
            Com.Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Com.Method(environment, Abi.Environment3.CreateCoreWebView2PointerInfo))(environment, &pointer));
            Set(pointer, Abi.PointerInfo.put_PointerKind, type);
            Set(pointer, Abi.PointerInfo.put_PointerId, id);
            Set(pointer, Abi.PointerInfo.put_FrameId, info.Frame);
            Set(pointer, Abi.PointerInfo.put_PointerFlags, info.Flags);
            GetPointerDeviceRects(info.Device, out var deviceRect, out var display);
            SetRect(pointer, Abi.PointerInfo.put_PointerDeviceRect, deviceRect);
            SetRect(pointer, Abi.PointerInfo.put_DisplayRect, display);
            // Locations are in client coordinates; HIMETRIC values scale with the device-to-display ratio.
            var pixel = Client(info.Pixel);
            var raw = Client(info.PixelRaw);
            SetPoint(pointer, Abi.PointerInfo.put_PixelLocation, pixel);
            SetPoint(pointer, Abi.PointerInfo.put_PixelLocationRaw, raw);
            SetPoint(pointer, Abi.PointerInfo.put_HimetricLocation, Himetric(pixel, deviceRect, display));
            SetPoint(pointer, Abi.PointerInfo.put_HimetricLocationRaw, Himetric(raw, deviceRect, display));
            Set(pointer, Abi.PointerInfo.put_Time, info.Time);
            Set(pointer, Abi.PointerInfo.put_HistoryCount, info.History);
            Set(pointer, Abi.PointerInfo.put_InputData, (uint)info.Data);
            Set(pointer, Abi.PointerInfo.put_KeyStates, info.Keys);
            Com.Check(((delegate* unmanaged[Stdcall]<nint, ulong, int>)Com.Method(pointer, Abi.PointerInfo.put_PerformanceCount))(pointer, info.Performance));
            Set(pointer, Abi.PointerInfo.put_ButtonChangeKind, info.ButtonChange);
            if (type == 3 && GetPointerPenInfo(id, out var pen) != 0)
            {
                Set(pointer, Abi.PointerInfo.put_PenFlags, pen.Flags);
                Set(pointer, Abi.PointerInfo.put_PenMask, pen.Mask);
                Set(pointer, Abi.PointerInfo.put_PenPressure, pen.Pressure);
                Set(pointer, Abi.PointerInfo.put_PenRotation, pen.Rotation);
                Set(pointer, Abi.PointerInfo.put_PenTiltX, (uint)pen.TiltX);
                Set(pointer, Abi.PointerInfo.put_PenTiltY, (uint)pen.TiltY);
            }
            else if (type == 2 && GetPointerTouchInfo(id, out var touch) != 0)
            {
                Set(pointer, Abi.PointerInfo.put_TouchFlags, touch.Flags);
                Set(pointer, Abi.PointerInfo.put_TouchMask, touch.Mask);
                SetRect(pointer, Abi.PointerInfo.put_TouchContact, Client(touch.Contact));
                SetRect(pointer, Abi.PointerInfo.put_TouchContactRaw, Client(touch.ContactRaw));
                Set(pointer, Abi.PointerInfo.put_TouchOrientation, touch.Orientation);
                Set(pointer, Abi.PointerInfo.put_TouchPressure, touch.Pressure);
            }
            // COREWEBVIEW2_POINTER_EVENT_KIND values are the WM_POINTER message ids.
            Com.Check(((delegate* unmanaged[Stdcall]<nint, int, nint, int>)Com.Method(composition, Abi.CompositionController.SendPointerInput))(composition, (int)message, pointer));
            return true;
        }
        finally { Com.Release(ref pointer); }
    }
    private static void Set(nint pointer, int slot, uint value) => Com.Check(Com.SetInt(pointer, slot, unchecked((int)value)));
    private static void SetPoint(nint pointer, int slot, Point value) => Com.Check(((delegate* unmanaged[Stdcall]<nint, Point, int>)Com.Method(pointer, slot))(pointer, value));
    private static void SetRect(nint pointer, int slot, Rect value) => Com.Check(((delegate* unmanaged[Stdcall]<nint, Rect, int>)Com.Method(pointer, slot))(pointer, value));
    private Point Client(Point screen) { ScreenToClient(window, ref screen); return screen; }
    private Rect Client(Rect screen)
    {
        var topLeft = Client(new Point(screen.Left, screen.Top));
        var bottomRight = Client(new Point(screen.Right, screen.Bottom));
        return new Rect { Left = topLeft.X, Top = topLeft.Y, Right = bottomRight.X, Bottom = bottomRight.Y };
    }
    private static Point Himetric(Point pixel, Rect device, Rect display)
    {
        int width = display.Right - display.Left, height = display.Bottom - display.Top;
        return width <= 0 || height <= 0 ? pixel
            : new Point(MulDiv(pixel.X, device.Right - device.Left, width), MulDiv(pixel.Y, device.Bottom - device.Top, height));
    }
}
