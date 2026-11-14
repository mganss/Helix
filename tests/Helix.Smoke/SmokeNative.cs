using System.Runtime.InteropServices;

namespace Helix.Smoke;

// Native checks against the app's window from another process. These messages enter the real host window procedure.
internal static partial class SmokeNative
{
    [StructLayout(LayoutKind.Sequential)] private struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { internal uint Size; internal Rect Monitor, Work; internal uint Flags; }
    [LibraryImport("user32.dll")] private static partial int GetClientRect(nint window, out Rect rect);
    [LibraryImport("user32.dll")] private static partial int GetWindowRect(nint window, out Rect rect);
    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint window, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [LibraryImport("user32.dll")] private static partial int IsWindowVisible(nint window);
    [LibraryImport("user32.dll")] private static partial nint SetThreadDpiAwarenessContext(nint context);
    [LibraryImport("user32.dll")] private static partial int ClientToScreen(nint window, ref Point point);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")] private static partial nint SendMessage(nint window, uint message, nuint wp, nint lp);
    [LibraryImport("user32.dll")] private static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    /// <summary>True when the window has big and small icons that are not the system's default application icon.</summary>
    internal static bool HasOwnIcon(nint hwnd)
    {
        var standard = LoadIcon(0, 32512);
        var big = SendMessage(hwnd, 0x7F, 1, 0);   // WM_GETICON, ICON_BIG
        var small = SendMessage(hwnd, 0x7F, 0, 0); // ICON_SMALL
        return big != 0 && small != 0 && big != standard && small != standard;
    }
    [LibraryImport("user32.dll", EntryPoint = "LoadIconW")] private static partial nint LoadIcon(nint instance, nint name);

    internal static async Task CheckResizeBorder(nint hwnd)
    {
        for (var i = 0; i < 100 && IsWindowVisible(hwnd) == 0; i++) await Task.Delay(20);
        var previousDpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            GetWindowRect(hwnd, out var outer);
            GetClientRect(hwnd, out var bounds);
            var origin = new Point(); ClientToScreen(hwnd, ref origin);
            if (origin.X != outer.Left || origin.Y != outer.Top || bounds.Right != outer.Right - outer.Left || bounds.Bottom != outer.Bottom - outer.Top)
                throw new InvalidOperationException("Window client area does not fill the window.");
            (int x, int y, int hit)[] edges = [
                (outer.Left + 1, (outer.Top + outer.Bottom) / 2, 10),
                (outer.Right - 2, (outer.Top + outer.Bottom) / 2, 11),
                ((outer.Left + outer.Right) / 2, outer.Top + 1, 12),
                (outer.Left + 1, outer.Top + 1, 13),
                (outer.Right - 2, outer.Top + 1, 14),
                ((outer.Left + outer.Right) / 2, outer.Bottom - 2, 15),
                (outer.Left + 1, outer.Bottom - 2, 16),
                (outer.Right - 2, outer.Bottom - 2, 17)
            ];
            foreach (var (x, y, hit) in edges)
                if ((int)SendMessage(hwnd, 0x84, 0, (nint)((x & 0xffff) | (y << 16))) != hit)
                    throw new InvalidOperationException($"Incorrect resize hit test at {x},{y}.");
        }
        finally { SetThreadDpiAwarenessContext(previousDpi); }
    }

    internal static void CheckMaximizedWorkArea(nint hwnd)
    {
        var previousDpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info) == 0 || GetWindowRect(hwnd, out var bounds) == 0)
                throw new InvalidOperationException("Could not query maximized window geometry.");
            if (bounds.Left < info.Work.Left || bounds.Top < info.Work.Top || bounds.Right > info.Work.Right || bounds.Bottom > info.Work.Bottom ||
                bounds.Left > info.Work.Left + 2 || bounds.Top > info.Work.Top + 2 || bounds.Right < info.Work.Right - 2 || bounds.Bottom < info.Work.Bottom - 2)
                throw new InvalidOperationException($"Maximized outer window [{bounds.Left},{bounds.Top},{bounds.Right},{bounds.Bottom}] does not fit work area [{info.Work.Left},{info.Work.Top},{info.Work.Right},{info.Work.Bottom}].");
        }
        finally { SetThreadDpiAwarenessContext(previousDpi); }
    }

    internal static void CheckClientHit(nint hwnd, int x, int y)
    {
        var previousDpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            var screen = new Point { X = x, Y = y }; ClientToScreen(hwnd, ref screen);
            var hit = SendMessage(hwnd, 0x84, 0, (nint)((screen.X & 0xffff) | (screen.Y << 16)));
            if (hit != 1) throw new InvalidOperationException($"Caption button returned non-client hit {hit}.");
        }
        finally { SetThreadDpiAwarenessContext(previousDpi); }
    }

    internal static async Task ResizeContinuously(nint hwnd)
    {
        SendMessage(hwnd, 0x231, 0, 0); try
        {
            for (var i = 0; i < 160; i++)
            {
                var step = i % 40; if (step > 20) step = 40 - step;
                var dpi = SetThreadDpiAwarenessContext(-4);
                try { SetWindowPos(hwnd, 0, 0, 0, 900 + step * 12, 650 + step * 6, 0x4016); }
                finally { SetThreadDpiAwarenessContext(dpi); }
                await Task.Delay(8);
            }
        }
        finally { SendMessage(hwnd, 0x232, 0, 0); }
    }
}
