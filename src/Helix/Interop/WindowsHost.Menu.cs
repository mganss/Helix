using static Helix.Interop.Win32;

namespace Helix.Interop;

// The menu bar of a system-frame window, its shortcuts, and dark menus. Only DesktopWindow reaches this code.
internal sealed unsafe partial class WindowsHost
{
    private nint menuBar;
    // Set by the first menu bar, so windows without one leave this code to the trimmer.
    private Func<uint, nuint, nint, nint?>? menuHook;
    private readonly List<MenuItem> barCommands = [];
    private readonly List<bool> barEnabled = [];
    private readonly List<(uint Modifiers, uint Key, int Command)> barShortcuts = [];
    private string barMnemonics = "";
    private bool altAlone, darkMenus;
    /// <summary>Sees keys WebView2 reports as accelerators (kind, virtual key, lParam); true marks them handled.</summary>
    internal Func<int, int, nint, bool>? MenuKeys { get; private set; }

    /// <summary>Replaces the menu bar; null or empty removes it. The window grows or shrinks by the bar, so the page keeps its size.</summary>
    internal override void SetMenuBar(IReadOnlyList<MenuItem>? items)
    {
        menuHook ??= MenuMessage;
        var previous = menuBar;
        GetClientRect(window, out var before);
        barCommands.Clear(); barEnabled.Clear(); barShortcuts.Clear();
        menuBar = items is { Count: > 0 } ? ShellNative.Build(CreateMenu(), items, barCommands, barEnabled, true) : 0;
        for (var i = 0; i < barCommands.Count; i++)
            if (barEnabled[i] && barCommands[i].Shortcut is { } keys)
            {
                var (modifiers, key) = DesktopWindow.ParseHotKey(keys);
                barShortcuts.Add((modifiers & 0xF, key, i + 1));
            }
        // A loop, not LINQ Select, which brings the runtime type loader into the app.
        var mnemonics = new System.Text.StringBuilder();
        if (items is not null) foreach (var item in items) mnemonics.Append(Mnemonic(item.Text));
        barMnemonics = mnemonics.ToString();
        MenuKeys = menuBar != 0 ? MenuKey : null;
        SetMenu(window, menuBar);
        if (previous != 0) DestroyMenu(previous);
        DrawMenuBar(window);
        GetClientRect(window, out var after);
        var grow = before.Bottom - after.Bottom;
        if (grow != 0 && IsIconic(window) == 0 && IsZoomed(window) == 0)
        {
            GetWindowRect(window, out var outer);
            SetWindowPos(window, 0, 0, 0, outer.Right - outer.Left, outer.Bottom - outer.Top + grow, 0x16); // SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE
        }
    }
    // The access key of "&File" is f; "&&" is a literal ampersand.
    private static string Mnemonic(string text)
    {
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] != '&') continue;
            if (text[i + 1] != '&') return char.IsAsciiLetterUpper(text[i + 1]) ? ((char)(text[i + 1] + 32)).ToString() : text[i + 1].ToString();
            i++;
        }
        return "";
    }
    private nint? MenuMessage(uint id, nuint wp, nint lp)
    {
        if (id == 0x111 && lp == 0 && wp >> 16 == 0 && BarCommand((int)(wp & 0xFFFF)) is { } command) // WM_COMMAND from the menu bar
        {
            events?.MenuCommand(command);
            return 0;
        }
        return id is 0x91 or 0x92 or 0x85 or 0x86 ? MenuBarMessage(id, wp, lp) : null; // Menu bar and non-client painting
    }
    /// <summary>The id of a menu bar entry from WM_COMMAND's command, or null.</summary>
    private string? BarCommand(int command) => menuBar != 0 && command >= 1 && command <= barCommands.Count ? barCommands[command - 1].Id : null;

    // Keys go to WebView2, not this window, so a Win32 accelerator table never sees them: shortcuts are matched here. Alt alone,
    // F10 and Alt with a top-level access key are passed to the window as the key messages Windows would have sent it, so
    // DefWindowProc enters the bar as it does for its own keys: with access keys underlined, which posting SC_KEYMENU is not.
    private bool MenuKey(int kind, int key, nint lParam)
    {
        bool down = kind is 0 or 2, repeat = (lParam & 0x40000000) != 0;
        if (key == 18) // VK_MENU
        {
            if (down) { if (!repeat) altAlone = true; return false; }
            if (!altAlone) return false;
            altAlone = false;
            PostMessage(window, 0x104, 18, (lParam & 0xFFFFFF) | 0x20000000); // WM_SYSKEYDOWN, Alt alone
            PostMessage(window, 0x105, 18, lParam);                          // WM_SYSKEYUP
            return true;
        }
        if (!down || key is 16 or 17) return false; // Shift and Ctrl alone leave Alt alone.
        altAlone = false;
        // A system key is one pressed with Alt, except F10.
        var modifiers = ((kind == 2 && key != 121) || GetKeyState(18) < 0 ? 1u : 0u) | (GetKeyState(17) < 0 ? 2u : 0u) | (GetKeyState(16) < 0 ? 4u : 0u)
            | (GetKeyState(0x5B) < 0 || GetKeyState(0x5C) < 0 ? 8u : 0u);
        foreach (var (shortcutModifiers, shortcutKey, command) in barShortcuts)
        {
            if (shortcutModifiers != modifiers || shortcutKey != key) continue;
            if (!repeat) PostMessage(window, 0x111, (nuint)command, 0); // WM_COMMAND, as the bar sends it
            return true;
        }
        if (repeat) return false;
        if (key == 121 && modifiers == 0) // F10
        {
            PostMessage(window, 0x104, 121, lParam);
            PostMessage(window, 0x105, 121, lParam | unchecked((nint)0xC0000000));
            return true;
        }
        var letter = key is >= 'A' and <= 'Z' ? (char)(key + 32) : (char)key; // Virtual keys of letters are their capitals.
        if (modifiers == 1 && char.IsAsciiLetterOrDigit(letter) && barMnemonics.Contains(letter))
        {
            PostMessage(window, 0x106, letter, lParam); // WM_SYSCHAR, which DefWindowProc turns into SC_KEYMENU
            return true;
        }
        return false;
    }

    // Popup menus (the bar's, ShowMenuAsync, tray and system menus) follow dark mode through uxtheme's SetPreferredAppMode
    // (ordinal 135, from Windows 10 1903) and FlushMenuThemes (136). Both are undocumented; without them menus stay light.
    private static bool darkModeLoaded;
    private static delegate* unmanaged[Stdcall]<int, int> setPreferredAppMode;
    private static delegate* unmanaged[Stdcall]<void> flushMenuThemes;
    private static delegate* unmanaged[Stdcall]<nint, byte, byte> allowDarkModeForWindow;
    private static bool LoadDarkMode()
    {
        if (darkModeLoaded) return setPreferredAppMode != null;
        darkModeLoaded = true;
        // Ordinal 135 was AllowDarkModeForApp before 1903. RtlGetVersion, not Environment.OSVersion, which grows every executable.
        var version = new OsVersionInfo { Size = (uint)sizeof(OsVersionInfo) };
        if (RtlGetVersion(ref version) != 0 || version.Major < 10 || version.Build < 18362) return false;
        var uxtheme = LoadLibraryEx("uxtheme.dll", 0, 0x800); // LOAD_LIBRARY_SEARCH_SYSTEM32
        if (uxtheme == 0) return false;
        nint mode = GetProcAddress(uxtheme, 135), flush = GetProcAddress(uxtheme, 136), allow = GetProcAddress(uxtheme, 133);
        if (mode == 0 || flush == 0 || allow == 0) return false;
        flushMenuThemes = (delegate* unmanaged[Stdcall]<void>)flush;
        allowDarkModeForWindow = (delegate* unmanaged[Stdcall]<nint, byte, byte>)allow;
        setPreferredAppMode = (delegate* unmanaged[Stdcall]<int, int>)mode;
        return true;
    }
    private void ApplyMenuTheme(bool dark)
    {
        if (!LoadDarkMode()) return;
        allowDarkModeForWindow(window, dark ? (byte)1 : (byte)0);
        setPreferredAppMode(dark ? 2 : 3); // ForceDark, ForceLight: the theme Helix applies, which follows Windows.
        flushMenuThemes();
        if (darkMenus == dark) return;
        darkMenus = dark;
        if (menuBar != 0) { DrawMenuBar(window); RedrawWindow(window, 0, 0, 0x401); } // RDW_INVALIDATE | RDW_FRAME
    }

    // Windows draws the menu bar light in any theme. In dark mode it is painted here through WM_UAHDRAWMENU and
    // WM_UAHDRAWMENUITEM, as Notepad++ does, and the light line Windows draws under it is painted over after non-client painting.
    private const uint BarColor = 0x2B2B2B, HotColor = 0x414141, PressedColor = 0x4D4D4D, TextColor = 0xFFFFFF, DisabledColor = 0x7A7A7A;
    /// <summary>Paints the dark menu bar; null leaves the message to the window procedure.</summary>
    private nint? MenuBarMessage(uint id, nuint wp, nint lp)
    {
        if (menuBar == 0) return null;
        if (!darkMenus) return null;
        switch (id)
        {
            case 0x91: // WM_UAHDRAWMENU
            {
                var info = new MenuBarInfo { Size = (uint)sizeof(MenuBarInfo) };
                if (GetMenuBarInfo(window, -3, 0, ref info) == 0) return null; // OBJID_MENU
                GetWindowRect(window, out var outer);
                var bar = new Rect { Left = info.Bar.Left - outer.Left, Top = info.Bar.Top - outer.Top, Right = info.Bar.Right - outer.Left, Bottom = info.Bar.Bottom - outer.Top };
                Fill(((UahMenu*)lp)->Dc, bar, BarColor);
                return 1;
            }
            case 0x92: // WM_UAHDRAWMENUITEM
                DrawBarItem((UahDrawMenuItem*)lp);
                return 1;
            case 0x85 or 0x86: // WM_NCPAINT, WM_NCACTIVATE
            {
                var painted = DefWindowProc(window, id, wp, lp);
                GetClientRect(window, out var client);
                var origin = new Point(0, 0);
                ClientToScreen(window, ref origin);
                GetWindowRect(window, out var outer);
                var left = origin.X - outer.Left; var top = origin.Y - outer.Top;
                var dc = GetWindowDC(window);
                Fill(dc, new Rect { Left = left, Top = top - 1, Right = left + client.Right, Bottom = top }, BarColor);
                ReleaseDC(window, dc);
                return painted;
            }
        }
        return null;
    }
    /// <summary>For tests: the ODS_* state of the last bar entry painted dark.</summary>
    private uint barItemState;
    internal override uint BarItemState => barItemState;
    private void DrawBarItem(UahDrawMenuItem* item)
    {
        var buffer = stackalloc char[256];
        var info = new MenuItemInfo { Size = (uint)sizeof(MenuItemInfo), Mask = 0x40, TypeData = buffer, Cch = 255 }; // MIIM_STRING
        if (GetMenuItemInfo(item->Menu.Menu, (uint)item->Position, 1, ref info) == 0) info.Cch = 0;
        var itemState = item->ItemState; // ODS_SELECTED 1, ODS_GRAYED 2, ODS_DISABLED 4, ODS_HOTLIGHT 0x40, ODS_NOACCEL 0x100
        barItemState = itemState;
        var dc = item->ItemDc;
        Fill(dc, item->ItemRect, (itemState & 1) != 0 ? PressedColor : (itemState & 0x40) != 0 ? HotColor : BarColor);
        // The menu font for this window's DPI: lfMenuFont of NONCLIENTMETRICSW, 224 bytes in.
        var metrics = stackalloc byte[504];
        *(uint*)metrics = 504;
        var font = SystemParametersInfoForDpi(0x29, 504, metrics, 0, GetDpiForWindow(window)) != 0 ? CreateFontIndirect(metrics + 224) : 0;
        var previous = font != 0 ? SelectObject(dc, font) : 0;
        SetBkMode(dc, 1); // TRANSPARENT
        SetTextColor(dc, (itemState & 6) != 0 ? DisabledColor : TextColor);
        var rect = item->ItemRect;
        DrawText(dc, new string(buffer, 0, (int)info.Cch), (int)info.Cch, ref rect, 0x25 | ((itemState & 0x100) != 0 ? 0x100000u : 0)); // DT_CENTER | DT_VCENTER | DT_SINGLELINE, DT_HIDEPREFIX
        if (font != 0) { SelectObject(dc, previous); DeleteObject(font); }
    }
    private static void Fill(nint dc, Rect rect, uint color)
    {
        var brush = CreateSolidBrush(color);
        FillRect(dc, rect, brush);
        DeleteObject(brush);
    }
}
