using System.Runtime.InteropServices;

namespace Helix.Interop;

// The menu bar, and the undocumented messages and uxtheme ordinals that draw menus dark.
internal static unsafe partial class Win32
{
    [StructLayout(LayoutKind.Sequential)] internal struct MenuBarInfo { internal uint Size; internal Rect Bar; internal nint Menu, MenuWindow; internal int Flags; }
    [StructLayout(LayoutKind.Sequential)] internal struct MenuItemInfo
    {
        internal uint Size, Mask, Type, State, Id;
        internal nint SubMenu, Checked, Unchecked;
        internal nuint Data;
        internal char* TypeData;
        internal uint Cch;
        internal nint Item;
    }
    // UAHMENU and UAHDRAWMENUITEM, the lParam of WM_UAHDRAWMENU (0x91) and WM_UAHDRAWMENUITEM (0x92), as Notepad++ declares them:
    // a DRAWITEMSTRUCT, then the menu, then the item's position (the metrics after it are not read).
    [StructLayout(LayoutKind.Sequential)] internal struct UahMenu { internal nint Menu, Dc; internal uint Flags; }
    [StructLayout(LayoutKind.Sequential)] internal struct UahDrawMenuItem
    {
        internal uint ControlType, ControlId, ItemId, ItemAction, ItemState;
        internal nint ItemWindow, ItemDc;
        internal Rect ItemRect;
        internal nuint ItemData;
        internal UahMenu Menu;
        internal int Position;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct OsVersionInfo { internal uint Size, Major, Minor, Build, Platform; internal fixed char ServicePack[128]; }
    [LibraryImport("ntdll.dll")] internal static partial int RtlGetVersion(ref OsVersionInfo info);
    [LibraryImport("user32.dll")] internal static partial nint CreateMenu();
    [LibraryImport("user32.dll")] internal static partial int SetMenu(nint window, nint menu);
    [LibraryImport("user32.dll")] internal static partial nint GetMenu(nint window);
    [LibraryImport("user32.dll")] internal static partial int DrawMenuBar(nint window);
    [LibraryImport("user32.dll")] internal static partial int GetMenuBarInfo(nint window, int objectId, int item, ref MenuBarInfo info);
    [LibraryImport("user32.dll", EntryPoint = "GetMenuItemInfoW")] internal static partial int GetMenuItemInfo(nint menu, uint item, int byPosition, ref MenuItemInfo info);
    [LibraryImport("user32.dll")] internal static partial nint GetWindowDC(nint window);
    [LibraryImport("user32.dll")] internal static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("user32.dll")] internal static partial int RedrawWindow(nint window, nint rect, nint region, uint flags);
    [LibraryImport("user32.dll")] internal static partial int SystemParametersInfoForDpi(uint action, uint parameter, void* value, uint flags, uint dpi);
    [LibraryImport("gdi32.dll", EntryPoint = "CreateFontIndirectW")] internal static partial nint CreateFontIndirect(void* font);
    [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16)] internal static partial nint LoadLibraryEx(string name, nint file, uint flags);
    [LibraryImport("kernel32.dll")] internal static partial nint GetProcAddress(nint module, nint ordinal);
}
