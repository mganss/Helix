using System.Runtime.InteropServices;

namespace Helix.Interop;

// Shell, dialog, menu, tray, clipboard and theme declarations. Layouts are checked in tests/Helix.Tests/InteropChecks.cs.
internal static unsafe partial class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowPlacement { internal uint Length, Flags, ShowCommand; internal Point MinPosition, MaxPosition; internal Rect NormalPosition; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct PointerInfo
    {
        internal uint Type, Id, Frame, Flags;
        internal nint Device, Target;
        internal Point Pixel, Himetric, PixelRaw, HimetricRaw;
        internal uint Time, History; internal int Data; internal uint Keys;
        internal ulong Performance; internal uint ButtonChange;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct PointerTouchInfo { internal PointerInfo Pointer; internal uint Flags, Mask; internal Rect Contact, ContactRaw; internal uint Orientation, Pressure; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct PointerPenInfo { internal PointerInfo Pointer; internal uint Flags, Mask, Pressure, Rotation; internal int TiltX, TiltY; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct CopyData { internal nuint Data; internal uint Size; internal void* Pointer; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct HighContrast { internal uint Size, Flags; internal char* Scheme; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct FilterSpec { internal char* Name, Spec; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct NotifyIconData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, CallbackMessage;
        internal nint Icon;
        internal fixed char Tip[128];
        internal uint State, StateMask;
        internal fixed char Info[256];
        internal uint Version;
        internal fixed char InfoTitle[64];
        internal uint InfoFlags;
        internal Guid Item;
        internal nint BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapInfoHeader
    {
        internal uint Size;
        internal int Width, Height;
        internal ushort Planes, BitCount;
        internal uint Compression, SizeImage;
        internal int XPelsPerMeter, YPelsPerMeter;
        internal uint ColorsUsed, ColorsImportant;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct IconInfo { internal int Icon; internal uint HotspotX, HotspotY; internal nint Mask, Color; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct FlashInfo { internal uint Size; internal nint Window; internal uint Flags, Count, Timeout; }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowTextW", StringMarshalling = StringMarshalling.Utf16)] internal static partial int SetWindowText(nint window, string text);
    [LibraryImport("user32.dll")] internal static partial int SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] internal static partial int EnableWindow(nint window, int enable);
    [LibraryImport("user32.dll")] internal static partial int FlashWindowEx(in FlashInfo info);
    [LibraryImport("user32.dll")] internal static partial int IsWindowVisible(nint window);
    [LibraryImport("user32.dll")] internal static partial int GetWindowPlacement(nint window, ref WindowPlacement placement);
    [LibraryImport("user32.dll")] internal static partial int SetWindowPlacement(nint window, in WindowPlacement placement);
    [LibraryImport("user32.dll")] internal static partial nint MonitorFromRect(in Rect rect, uint flags);
    [LibraryImport("user32.dll")] internal static partial int GetCursorPos(out Point point);
    [LibraryImport("user32.dll")] internal static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll")] internal static partial int DestroyMenu(nint menu);
    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)] internal static partial int AppendMenu(nint menu, uint flags, nuint id, string? text);
    [LibraryImport("user32.dll")] internal static partial int EndMenu();
    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)] internal static partial int MessageBox(nint window, string text, string caption, uint type);
    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)] internal static partial uint RegisterWindowMessage(string name);
    [LibraryImport("user32.dll", EntryPoint = "SetPropW", StringMarshalling = StringMarshalling.Utf16)] internal static partial int SetProp(nint window, string name, nint value);
    [LibraryImport("user32.dll", EntryPoint = "GetPropW", StringMarshalling = StringMarshalling.Utf16)] internal static partial nint GetProp(nint window, string name);
    [LibraryImport("user32.dll", EntryPoint = "RemovePropW", StringMarshalling = StringMarshalling.Utf16)] internal static partial nint RemoveProp(nint window, string name);
    [LibraryImport("user32.dll")] internal static partial int EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> callback, nint state);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] internal static partial nint SendMessageTimeout(nint window, uint message, nuint wParam, nint lParam, uint flags, uint timeout, out nuint result);
    [LibraryImport("user32.dll")] internal static partial int AllowSetForegroundWindow(int process);
    [LibraryImport("user32.dll", SetLastError = true)] internal static partial int RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [LibraryImport("user32.dll")] internal static partial int UnregisterHotKey(nint window, int id);
    [LibraryImport("user32.dll", EntryPoint = "LoadIconW")] internal static partial nint LoadIcon(nint instance, nint name);
    [LibraryImport("user32.dll")] internal static partial nint CreateIconIndirect(in IconInfo info);
    [LibraryImport("user32.dll")] internal static partial nint CreateIconFromResourceEx(byte* bits, uint size, int icon, uint version, int width, int height, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "DrawTextW", StringMarshalling = StringMarshalling.Utf16)] internal static partial int DrawText(nint dc, string text, int length, ref Rect rect, uint format);
    [LibraryImport("gdi32.dll")] internal static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] internal static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] internal static partial nint SelectObject(nint dc, nint value);
    [LibraryImport("gdi32.dll")] internal static partial nint CreateDIBSection(nint dc, in BitmapInfoHeader info, uint usage, void** bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] internal static partial nint CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, void* bits);
    [LibraryImport("gdi32.dll", EntryPoint = "CreateFontW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut,
        uint charSet, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);
    [LibraryImport("gdi32.dll")] internal static partial uint SetTextColor(nint dc, uint color);
    [LibraryImport("gdi32.dll")] internal static partial int SetBkMode(nint dc, int mode);
    [LibraryImport("gdi32.dll")] internal static partial int GdiFlush();
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")] internal static partial int SystemParametersInfo(uint action, uint parameter, void* value, uint flags);
    [LibraryImport("user32.dll")] internal static partial int OpenClipboard(nint window);
    [LibraryImport("user32.dll")] internal static partial int CloseClipboard();
    [LibraryImport("user32.dll")] internal static partial int EmptyClipboard();
    [LibraryImport("user32.dll")] internal static partial nint GetClipboardData(uint format);
    [LibraryImport("user32.dll")] internal static partial nint SetClipboardData(uint format, nint memory);
    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)] internal static partial uint RegisterClipboardFormat(string name);
    [LibraryImport("shell32.dll", EntryPoint = "DragQueryFileW")] internal static partial uint DragQueryFile(nint drop, uint index, char* file, uint length);
    [LibraryImport("kernel32.dll")] internal static partial nint GlobalAlloc(uint flags, nuint bytes);
    [LibraryImport("kernel32.dll")] internal static partial nint GlobalFree(nint memory);
    [LibraryImport("kernel32.dll")] internal static partial void* GlobalLock(nint memory);
    [LibraryImport("kernel32.dll")] internal static partial int GlobalUnlock(nint memory);
    [LibraryImport("kernel32.dll")] internal static partial nuint GlobalSize(nint memory);
    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")] internal static partial int ShellNotifyIcon(uint message, ref NotifyIconData data);
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)] internal static partial int SHCreateItemFromParsingName(string path, nint context, in Guid iid, out nint item);
    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHCreateStreamOnFileEx(string file, uint mode, uint attributes, int create, nint template, out nint stream);
    [LibraryImport("user32.dll")] internal static partial int GetPointerType(uint id, out uint type);
    [LibraryImport("user32.dll")] internal static partial int GetPointerInfo(uint id, out PointerInfo info);
    [LibraryImport("user32.dll")] internal static partial int GetPointerTouchInfo(uint id, out PointerTouchInfo info);
    [LibraryImport("user32.dll")] internal static partial int GetPointerPenInfo(uint id, out PointerPenInfo info);
    [LibraryImport("user32.dll")] internal static partial int GetPointerDeviceRects(nint device, out Rect pointerDevice, out Rect display);
    [LibraryImport("kernel32.dll")] internal static partial int SetConsoleCtrlHandler(delegate* unmanaged[Stdcall]<uint, int> handler, int add);
    [LibraryImport("ole32.dll")] internal static partial int OleInitialize(nint reserved);
    [LibraryImport("ole32.dll")] internal static partial void OleUninitialize();
    [LibraryImport("ole32.dll")] internal static partial int RegisterDragDrop(nint window, nint target);
    [LibraryImport("ole32.dll")] internal static partial int RevokeDragDrop(nint window);
    [LibraryImport("ole32.dll")] internal static partial int DoDragDrop(nint data, nint source, uint allowed, uint* effect);
    [LibraryImport("ole32.dll")] internal static partial void ReleaseStgMedium(void* medium);
    [LibraryImport("shell32.dll", EntryPoint = "ILCreateFromPathW", StringMarshalling = StringMarshalling.Utf16)] internal static partial nint ILCreateFromPath(string path);
    [LibraryImport("shell32.dll")] internal static partial void ILFree(nint list);
    [LibraryImport("shell32.dll")] internal static partial nint ILClone(nint list);
    [LibraryImport("shell32.dll")] internal static partial int ILRemoveLastID(nint list);
    [LibraryImport("shell32.dll")] internal static partial int ILIsParent(nint parent, nint child, int immediate);
    [LibraryImport("shell32.dll")] internal static partial nint ILFindChild(nint parent, nint child);
    [LibraryImport("shell32.dll")] internal static partial int SHCreateDataObject(nint folder, uint count, nint* children, nint inner, in Guid iid, out nint data);
    [LibraryImport("user32.dll")] internal static partial short GetKeyState(int key);
    [LibraryImport("ole32.dll")] internal static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);
    [LibraryImport("advapi32.dll", EntryPoint = "RegGetValueW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int RegGetValue(nint key, string subKey, string value, uint flags, nint type, void* data, ref uint size);
    [LibraryImport("advapi32.dll", EntryPoint = "RegDeleteKeyValueW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int RegDeleteKeyValue(nint key, string subKey, string value);
    [LibraryImport("dwmapi.dll")] internal static partial int DwmSetWindowAttribute(nint window, uint attribute, void* value, uint size);
    [LibraryImport("dwmapi.dll")] internal static partial int DwmGetColorizationColor(out uint color, out int opaque);
}
