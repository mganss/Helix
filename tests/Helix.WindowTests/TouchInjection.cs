using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// Real touch input through Windows' synthetic pointer device (InjectSyntheticPointerInput, Windows 10 1809+).
// Points are physical screen pixels. The test keeps its window topmost so injected touches cannot land elsewhere.
internal static class TouchInjection
{
    [StructLayout(LayoutKind.Sequential)] private struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PointerInfo
    {
        internal uint Type, Id, Frame, Flags;
        internal nint Device, Target;
        internal Point Pixel, Himetric, PixelRaw, HimetricRaw;
        internal uint Time, History; internal int Data; internal uint Keys;
        internal ulong Performance; internal uint ButtonChange;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TouchInfo { internal PointerInfo Pointer; internal uint Flags, Mask; internal Rect Contact, ContactRaw; internal uint Orientation, Pressure; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PenInfo { internal PointerInfo Pointer; internal uint Flags, Mask, Pressure, Rotation; internal int TiltX, TiltY; }
    [StructLayout(LayoutKind.Explicit, Size = 152)]
    private struct PointerTypeInfo { [FieldOffset(0)] internal uint Type; [FieldOffset(8)] internal TouchInfo Touch; [FieldOffset(8)] internal PenInfo Pen; }

    /// <summary>Touches down at the first point, moves through the rest, and lifts at the last.</summary>
    internal static Task GestureAsync(params (int X, int Y)[] points) => GestureAsync(pen: false, points);
    /// <summary>The same with a pen (PT_PEN) in contact, at half pressure.</summary>
    internal static async Task GestureAsync(bool pen, params (int X, int Y)[] points)
    {
        if (Marshal.SizeOf<PointerInfo>() != 96 || Marshal.SizeOf<TouchInfo>() != 144 || Marshal.SizeOf<PenInfo>() != 120) throw new InvalidOperationException("Pointer struct layout mismatch.");
        var type = pen ? 3u : 2u;
        var device = CreateSyntheticPointerDevice(type, 1, 1); // one contact, default feedback
        if (device == 0) throw new InvalidOperationException("Synthetic touch input is unavailable: " + Marshal.GetLastPInvokeError());
        try
        {
            for (var i = 0; i < points.Length; i++)
            {
                var flags = i == 0 ? 0x10006u : 0x20006u; // DOWN or UPDATE, with INRANGE | INCONTACT
                Inject(device, type, points[i], flags);
                await Task.Delay(16);
            }
            Inject(device, type, points[^1], 0x40000); // UP
            // A pen hovers after lifting; this frame takes it out of range, as a real pen moving away does.
            if (type == 3) { await Task.Delay(16); Inject(device, type, points[^1], 0x20000); }
            await Task.Delay(50);
        }
        finally { DestroySyntheticPointerDevice(device); }
    }
    private static void Inject(nint device, uint type, (int X, int Y) point, uint flags)
    {
        var info = new PointerTypeInfo { Type = type };
        if (type == 3)
        {
            info.Pen.Pointer.Type = 3;
            info.Pen.Pointer.Flags = flags;
            info.Pen.Pointer.Pixel = new Point { X = point.X, Y = point.Y };
            info.Pen.Mask = 0x1; // pressure
            info.Pen.Pressure = 512;
            if (InjectSyntheticPointerInput(device, [info], 1) == 0) throw new InvalidOperationException("InjectSyntheticPointerInput failed: " + Marshal.GetLastPInvokeError());
            return;
        }
        info.Touch.Pointer.Type = 2;
        info.Touch.Pointer.Flags = flags;
        info.Touch.Pointer.Pixel = new Point { X = point.X, Y = point.Y };
        info.Touch.Mask = 0x7; // contact area, orientation, pressure
        info.Touch.Contact = new Rect { Left = point.X - 2, Top = point.Y - 2, Right = point.X + 2, Bottom = point.Y + 2 };
        info.Touch.Orientation = 90;
        info.Touch.Pressure = 32000;
        if (InjectSyntheticPointerInput(device, [info], 1) == 0) throw new InvalidOperationException("InjectSyntheticPointerInput failed: " + Marshal.GetLastPInvokeError());
    }

    /// <summary>Physical screen coordinates of a point given in the page's CSS pixels.</summary>
    internal static (int X, int Y) ToScreen(nint window, double cssX, double cssY, double devicePixelRatio)
    {
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var point = new Point { X = (int)Math.Round(cssX * devicePixelRatio), Y = (int)Math.Round(cssY * devicePixelRatio) };
            ClientToScreen(window, ref point);
            return (point.X, point.Y);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern nint CreateSyntheticPointerDevice(uint type, uint maxCount, uint feedback);
    [DllImport("user32.dll", SetLastError = true)] private static extern int InjectSyntheticPointerInput(nint device, PointerTypeInfo[] info, uint count);
    [DllImport("user32.dll")] private static extern void DestroySyntheticPointerDevice(nint device);
    [DllImport("user32.dll")] private static extern int ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
}
