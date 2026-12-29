using System.Runtime.InteropServices;

namespace Helix.Interop;

// Win32 BOOLs are 32-bit integers. All structs are blittable; strings are source-marshalled UTF-16.
internal static unsafe partial class Win32
{
    [StructLayout(LayoutKind.Sequential)] internal struct Point(int x, int y) { internal int X = x, Y = y; }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Margins { internal int Left, Right, Top, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Message { internal nint Window; internal uint Id; internal nuint WParam; internal nint LParam; internal uint Time; internal Point Point; internal uint Private; }
    [StructLayout(LayoutKind.Sequential)] internal struct WindowClass
    {
        internal uint Size, Style;
        internal delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> Procedure;
        internal int ClassExtra, WindowExtra;
        internal nint Instance, Icon, Cursor, Background;
        internal char* MenuName;
        internal char* ClassName;
        internal nint SmallIcon;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct MonitorInfo { internal uint Size; internal Rect Monitor, Work; internal uint Flags; }
    [StructLayout(LayoutKind.Sequential)] internal struct AppBarData { internal uint Size; internal nint Window; internal uint Callback, Edge; internal Rect Rect; internal nint LParam; }
    [StructLayout(LayoutKind.Sequential)] internal struct MinMaxInfo { internal Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)] internal struct TrackMouse { internal uint Size, Flags; internal nint Window; internal uint HoverTime; }
    [StructLayout(LayoutKind.Sequential)] internal struct Paint { internal nint Dc; internal int Erase; internal Rect Rect; internal int Restore, Incremental; internal fixed byte Reserved[32]; }
    [LibraryImport("gdi32.dll")] internal static partial nint CreateSolidBrush(uint color);
    [LibraryImport("gdi32.dll")] internal static partial nint GetStockObject(int index);
    [LibraryImport("gdi32.dll")] internal static partial int DeleteObject(nint value);
    [LibraryImport("user32.dll")] internal static partial int FillRect(nint dc, in Rect rect, nint brush);
    [LibraryImport("user32.dll")] internal static partial nint BeginPaint(nint window, out Paint paint);
    [LibraryImport("user32.dll")] internal static partial int EndPaint(nint window, in Paint paint);

    [LibraryImport("ole32.dll")] internal static partial int CoInitializeEx(nint reserved, uint flags);
    [LibraryImport("ole32.dll")] internal static partial void CoUninitialize();
    [LibraryImport("ole32.dll")] internal static partial void CoTaskMemFree(nint memory);
    [LibraryImport("shlwapi.dll")] internal static partial nint SHCreateMemStream(byte* data, uint length);
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateFile(string name, uint access, uint share, nint security, uint creation, uint attributes, nint template);
    [LibraryImport("kernel32.dll")] internal static partial int WriteFile(nint file, void* buffer, uint bytes, out uint written, nint overlapped);
    [LibraryImport("kernel32.dll")] internal static partial int CloseHandle(nint handle);
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)] internal static partial nint GetModuleHandle(string? name);
    [LibraryImport("user32.dll")] internal static partial nint SetThreadDpiAwarenessContext(nint context);
    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)] internal static partial ushort RegisterClassEx(in WindowClass value);
    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")] internal static partial nint LoadCursor(nint instance, nint name);
    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial nint CreateWindowEx(uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] internal static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] internal static partial nint SetWindowLongPtr(nint window, int index, nint value);
    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")] internal static partial nint DefWindowProc(nint window, uint message, nuint wParam, nint lParam);
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW", SetLastError = true)] internal static partial int GetMessage(out Message message, nint window, uint minimum, uint maximum);
    [LibraryImport("user32.dll")] internal static partial int TranslateMessage(in Message message);
    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")] internal static partial nint DispatchMessage(in Message message);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] internal static partial int PostMessage(nint window, uint message, nuint wParam, nint lParam);
    [LibraryImport("user32.dll")] internal static partial int DestroyWindow(nint window);
    [LibraryImport("user32.dll")] internal static partial int IsWindow(nint window);
    [LibraryImport("user32.dll")] internal static partial int IsZoomed(nint window);
    [LibraryImport("user32.dll")] internal static partial int IsIconic(nint window);
    [LibraryImport("user32.dll")] internal static partial int ShowWindow(nint window, int command);
    [LibraryImport("user32.dll")] internal static partial int UpdateWindow(nint window);
    [LibraryImport("user32.dll")] internal static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll")] internal static partial int GetClientRect(nint window, out Rect rect);
    [LibraryImport("user32.dll")] internal static partial int GetWindowRect(nint window, out Rect rect);
    [LibraryImport("user32.dll")] internal static partial int ScreenToClient(nint window, ref Point point);
    [LibraryImport("user32.dll")] internal static partial int ClientToScreen(nint window, ref Point point);
    [LibraryImport("user32.dll")] internal static partial uint GetDpiForWindow(nint window);
    [LibraryImport("user32.dll")] internal static partial uint GetDpiForSystem();
    [LibraryImport("user32.dll")] internal static partial int GetSystemMetricsForDpi(int index, uint dpi);
    [LibraryImport("user32.dll")] internal static partial int AdjustWindowRectExForDpi(ref Rect rect, uint style, int menu, uint extendedStyle, uint dpi);
    [LibraryImport("kernel32.dll")] internal static partial int MulDiv(int number, int numerator, int denominator);
    [LibraryImport("user32.dll")] internal static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] internal static partial nint GetSystemMenu(nint window, int revert);
    [LibraryImport("user32.dll")] internal static partial uint EnableMenuItem(nint menu, uint item, uint enable);
    [LibraryImport("user32.dll")] internal static partial uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint rect);
    [LibraryImport("user32.dll")] internal static partial nint MonitorFromWindow(nint window, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] internal static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [LibraryImport("shell32.dll")] internal static partial nuint SHAppBarMessage(uint message, ref AppBarData data);
    [LibraryImport("user32.dll")] internal static partial int TrackMouseEvent(ref TrackMouse track);
    [LibraryImport("user32.dll")] internal static partial nint SetFocus(nint window);
    [LibraryImport("user32.dll")] internal static partial nint SetCapture(nint window);
    [LibraryImport("user32.dll")] internal static partial int ReleaseCapture();
    [LibraryImport("user32.dll")] internal static partial nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback);
    [LibraryImport("user32.dll")] internal static partial int KillTimer(nint window, nuint id);
    [LibraryImport("user32.dll")] internal static partial nint SetCursor(nint cursor);
    [LibraryImport("dwmapi.dll")] internal static partial int DwmDefWindowProc(nint window, uint message, nuint wParam, nint lParam, out nint result);
    [LibraryImport("dwmapi.dll")] internal static partial int DwmExtendFrameIntoClientArea(nint window, in Margins margins);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")] internal static partial nint SendMessage(nint window, uint message, nuint wParam, nint lParam);
    [LibraryImport("user32.dll")] internal static partial int DestroyIcon(nint icon);
    [LibraryImport("user32.dll")] internal static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll", EntryPoint = "LoadImageW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);
    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint ExtractIconEx(string file, int index, nint* large, nint* small, uint count);
    [LibraryImport("shell32.dll", EntryPoint = "ShellExecuteW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint ShellExecute(nint window, string? operation, string file, string? parameters, string? directory, int show);
    [LibraryImport("dcomp.dll")] internal static partial int DCompositionCreateDevice(nint dxgiDevice, in Guid iid, out nint device);

    [LibraryImport("WebView2Loader.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    internal static partial int CreateCoreWebView2EnvironmentWithOptions(string? executableFolder, string userDataFolder, nint options, nint completion);
}
