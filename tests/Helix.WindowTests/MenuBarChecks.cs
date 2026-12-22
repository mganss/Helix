using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// The native menu bar of a system-frame window: what Windows holds, WM_COMMAND, the page's size, dark painting, and, on the
// desktop on screen, shortcuts, Alt, F10 and access keys typed for real.
internal static class MenuBarChecks
{
    private const string Title = "Helix menu bar";
    private static DesktopWindow? bar;
    private static readonly List<string> clicked = [];

    internal static void Register(DesktopWindow window) =>
        window.On("open-menu-bar", _ =>
        {
            bar = new DesktopWindow(new WindowOptions { Title = Title, AppId = DesktopChecks.AppId, Width = 420, Height = 300, SystemFrame = true },
                () => Task.FromResult("<!doctype html><html><body style=\"margin:0\"><input id=\"field\"></body></html>"))
            {
                Menu =
                [
                    new MenuItem("file", "&File") { Items = [new("open", "&Open…") { Shortcut = "ctrl+o" }, MenuItem.Separator, new("exit", "E&xit")] },
                    new MenuItem("view", "&View") { Items = [new("wrap", "&Word wrap") { Checked = true }, new("zoom", "&Zoom") { Enabled = false, Shortcut = "ctrl+shift+z" }] },
                ],
            };
            bar.MenuItemClicked += id => { lock (clicked) clicked.Add(id); };
            bar.Open(window);
        });

    internal static async Task Run(DesktopWindow window, Func<string, Task> script)
    {
        var step = "Open";
        try
        {
            step = "A custom-frame window refuses a menu bar";
            try { window.Menu = [new MenuItem("a", "A")]; throw new InvalidOperationException("The custom-frame window accepted a menu bar."); }
            catch (InvalidOperationException e) when (e.Message.Contains("SystemFrame", StringComparison.Ordinal)) { }

            step = "The bar Windows holds";
            await script("helix.invoke('open-menu-bar')");
            var hwnd = await Until(() => FindWindow("Helix.WebView2.Window.CSharp", Title), "Menu bar window");
            await bar!.Ready.WaitAsync(TimeSpan.FromSeconds(20));
            var menu = GetMenu(hwnd);
            Require(menu != 0 && GetMenuItemCount(menu) == 2, "The window has no menu bar of two entries.");
            Require(Text(menu, 0) == "&File" && Text(menu, 1) == "&View", $"Top-level entries are {Text(menu, 0)} and {Text(menu, 1)}.");
            var file = GetSubMenu(menu, 0); var view = GetSubMenu(menu, 1);
            Require(Text(file, 0) == "&Open…\tCtrl+O" && Text(file, 2) == "E&xit", $"File holds {Text(file, 0)} and {Text(file, 2)}.");
            Require((Type(file, 1) & 0x800) != 0, "The second File entry is not a separator.");
            Require((State(view, 0) & 8) != 0, "Word wrap is not checked."); // MFS_CHECKED
            Require((State(view, 1) & 3) != 0 && Text(view, 1) == "&Zoom\tCtrl+Shift+Z", "Zoom is not disabled with its shortcut.");

            step = "The page keeps its size";
            await PageSize(420, 300);

            step = "WM_COMMAND raises MenuItemClicked";
            PostMessage(hwnd, 0x111, (nuint)GetMenuItemID(file, 2), 0);
            await Until(() => { lock (clicked) return clicked.Count == 1 && clicked[0] == "exit"; }, "MenuItemClicked for exit");

            step = "Replacing and removing the bar";
            bar.Menu = [new MenuItem("help", "&Help") { Items = [new("about", "&About")] }];
            await Until(() => GetMenu(hwnd) is var m && m != 0 && GetMenuItemCount(m) == 1 && Text(m, 0) == "&Help", "Replaced bar");
            await PageSize(420, 300);
            bar.Menu = null;
            await Until(() => GetMenu(hwnd) == 0, "Removed bar");
            await PageSize(420, 300);
            bar.Menu = [new MenuItem("file", "&File") { Items = [new("open", "&Open…") { Shortcut = "ctrl+o" }] }];
            await Until(() => GetMenu(hwnd) != 0, "Bar again");
            await PageSize(420, 300);

            // Windows 10 1903 and later have the uxtheme ordinals; the bar is painted dark, including the line under it.
            step = "Dark and light menu bar";
            if (Environment.OSVersion.Version.Build >= 18362)
            {
                await bar.SetMenuThemeForTest(dark: true);
                await Task.Delay(300);
                var (inBar, underBar) = BarPixels(hwnd, "menu-bar-dark");
                if (Environment.GetEnvironmentVariable("HELIX_MENU_CAPTURE") is { Length: > 0 }) await CapturePopup("popup-dark");
                Require(Brightness(inBar) < 0x50 && Brightness(underBar) < 0x50, $"Dark bar pixels are {inBar:X6} and {underBar:X6} under it.");
                await bar.SetMenuThemeForTest(dark: false);
                await Task.Delay(300);
                (inBar, underBar) = BarPixels(hwnd, "menu-bar-light");
                if (Environment.GetEnvironmentVariable("HELIX_MENU_CAPTURE") is { Length: > 0 }) await CapturePopup("popup-light");
                Require(Brightness(inBar) > 0xC0, $"Light bar pixel is {inBar:X6}.");
                await bar.SetMenuThemeForTest(SystemTheme.Current.IsDark);
            }

            if (!InputDesktop.Skip("menu bar shortcuts, Alt, F10 and access keys"))
            {
                NativeInput.TakeForeground(hwnd);
                bar.Topmost = true;
                bar.Activate();
                await Task.Delay(300);
                try
                {
                    step = "Ctrl+O typed in the page raises MenuItemClicked once, and the page does not get it";
                    await bar.ExecuteScriptAsync("window.keys = []; addEventListener('keydown', e => window.keys.push(e.key)); document.getElementById('field').focus()");
                    lock (clicked) clicked.Clear();
                    NativeInput.SystemKey(0x11, true); await Task.Delay(50);
                    NativeInput.SystemKey(0x4F, true); await Task.Delay(600); // Long enough to auto-repeat.
                    NativeInput.SystemKey(0x4F, false); await Task.Delay(50);
                    NativeInput.SystemKey(0x11, false);
                    await Until(() => { lock (clicked) return clicked.Count > 0; }, "MenuItemClicked for Ctrl+O");
                    await Task.Delay(300);
                    lock (clicked) Require(clicked.Count == 1 && clicked[0] == "open", "Ctrl+O raised " + string.Join(",", clicked));
                    // Ctrl alone reaches the page (it may start anything); the O must not.
                    var keys = await bar.ExecuteScriptAsync("window.keys.join()");
                    Require(keys == "\"Control\"", "The page got Ctrl+O's keys: " + keys);

                    var thread = GetWindowThreadProcessId(hwnd, 0);
                    // Painted dark here, so the state Windows gives the entry is seen: without ODS_NOACCEL, access keys are underlined.
                    step = "Alt alone enters the menu bar and underlines its access keys";
                    await bar.SetMenuThemeForTest(dark: true);
                    NativeInput.SystemKey(0x12);
                    await Until(() => InMenuMode(thread), "Menu mode after Alt");
                    await Task.Delay(200);
                    var itemState = await bar.BarItemStateForTest();
                    if (Environment.GetEnvironmentVariable("HELIX_MENU_CAPTURE") is { Length: > 0 }) BarPixels(hwnd, "menu-bar-alt");
                    NativeInput.SystemKey(0x1B);
                    await Until(() => !InMenuMode(thread), "Leaving menu mode with Escape");
                    await bar.SetMenuThemeForTest(SystemTheme.Current.IsDark);
                    Require((itemState & 0x100) == 0, $"The bar's access keys are hidden after Alt (ODS_NOACCEL in state {itemState:X}).");
                    step = "F10 enters the menu bar";
                    NativeInput.SystemKey(0x79);
                    await Until(() => InMenuMode(thread), "Menu mode after F10");
                    NativeInput.SystemKey(0x1B);
                    await Until(() => !InMenuMode(thread), "Leaving menu mode with Escape");
                    step = "Alt+F opens File";
                    NativeInput.SystemChord(0x12, 0x46);
                    await Until(() => FindWindow("#32768", null), "File menu after Alt+F");
                    NativeInput.SystemKey(0x1B); await Task.Delay(100); NativeInput.SystemKey(0x1B);
                    await Until(() => !InMenuMode(thread), "Leaving the menu with Escape");
                }
                finally { bar.Topmost = false; }
            }
            // Windows places a system frame's system menu (Alt+Space) inside the visible frame, not at the window rectangle,
            // which includes invisible resize borders.
            step = "The system menu of a system frame opens inside the visible frame";
            PostMessage(hwnd, 0x112, 0xF100, ' '); // WM_SYSCOMMAND SC_KEYMENU with Space, as Alt+Space is forwarded
            var systemMenu = await Until(VisibleMenu, "System menu");
            await Task.Delay(200);
            var (menuRect, frame) = SystemMenuAndFrame(systemMenu, hwnd);
            PostMessage(systemMenu, 0x100, 0x1B, 0);
            await Until(() => VisibleMenu() == 0, "System menu closing");
            // With menus set to open to the left of the hand (MenuDropAlignment, the right-handed pen setting), Windows sometimes
            // lines up the menu's right edge with the caption icon instead, then clamps it at the screen edge; in about half the
            // runs here, from the moment the window opens. Notepad and a fresh Helix window never did. Only the top is checked then.
            var rightAligned = 0;
            SystemParametersInfo(0x1B, 0, ref rightAligned, 0); // SPI_GETMENUDROPALIGNMENT
            if (rightAligned != 0) Console.WriteLine("SKIP: the system menu's left edge (menus open right-aligned on this machine)");
            Require((rightAligned != 0 || menuRect.Left >= frame.Left) && menuRect.Top >= frame.Top,
                $"The system menu is at {menuRect.Left},{menuRect.Top}, outside the visible frame at {frame.Left},{frame.Top}.");

            await bar.CloseAsync();
            await bar.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception e) { throw new InvalidOperationException($"Menu bar step '{step}': {e.Message}", e); }
    }

    private static async Task PageSize(int width, int height)
    {
        var expected = "true";
        for (var i = 0; i < 100; i++)
        {
            string? actual = await bar!.ExecuteScriptAsync($"Math.abs(innerWidth - {width}) <= 1 && Math.abs(innerHeight - {height}) <= 1");
            if (actual == expected) return;
            await Task.Delay(50);
        }
        throw new InvalidOperationException($"The page is {await bar!.ExecuteScriptAsync("innerWidth + 'x' + innerHeight")}, not {width}x{height}.");
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 100; i++) { if (condition()) return; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not happen.");
    }
    private static async Task<nint> Until(Func<nint> value, string what)
    {
        for (var i = 0; i < 100; i++) { if (value() is var found && found != 0) return found; await Task.Delay(50); }
        throw new InvalidOperationException(what + " did not appear.");
    }
    // Windows keeps menu windows around hidden, at 0,0, so only a visible one is the open menu.
    private static nint VisibleMenu() => FindWindow("#32768", null) is var menu && menu != 0 && IsWindowVisible(menu) != 0 ? menu : 0;
    private static bool InMenuMode(uint thread)
    {
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(thread, ref info) != 0 && (info.Flags & 4) != 0; // GUI_INMENUMODE
    }
    // Physical pixels; the frame as DWM draws it, or the window rectangle where DWM has none (a hidden desktop).
    private static unsafe (Rect Menu, Rect Frame) SystemMenuAndFrame(nint menu, nint window)
    {
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            GetWindowRect(menu, out var menuRect);
            Rect frame;
            if (DwmGetWindowAttribute(window, 9, &frame, sizeof(Rect)) < 0) GetWindowRect(window, out frame); // DWMWA_EXTENDED_FRAME_BOUNDS
            return (menuRect, frame);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }
    private static int Brightness(uint rgb) => (int)(((rgb >> 16) & 255) + ((rgb >> 8) & 255) + (rgb & 255)) / 3;

    // The window as PrintWindow draws it: a pixel at the bar's right end, clear of its entries, and one on the line under it.
    private static (uint InBar, uint UnderBar) BarPixels(nint window, string name)
    {
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var info = new MenuBarInfo { Size = Marshal.SizeOf<MenuBarInfo>() };
            if (GetMenuBarInfo(window, -3, 0, ref info) == 0) throw new InvalidOperationException("GetMenuBarInfo failed.");
            GetWindowRect(window, out var outer);
            var origin = new Point();
            ClientToScreen(window, ref origin);
            var (pixels, width) = Capture(window, name);
            return (pixels[((info.Bar.Top + info.Bar.Bottom) / 2 - outer.Top) * width + info.Bar.Right - outer.Left - 6] & 0xFFFFFF,
                pixels[(origin.Y - outer.Top - 1) * width + origin.X - outer.Left + 20] & 0xFFFFFF);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }
    // Top row first. With HELIX_MENU_CAPTURE set to a folder, also saved there as <name>.bmp, to look at.
    private static unsafe (uint[] Pixels, int Width) Capture(nint window, string name)
    {
        GetWindowRect(window, out var outer);
        int width = outer.Right - outer.Left, height = outer.Bottom - outer.Top;
        var screen = GetDC(0);
        var dc = CreateCompatibleDC(screen);
        var header = new BitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        void* bits;
        var bitmap = CreateDIBSection(screen, ref header, 0, &bits, 0, 0);
        var old = SelectObject(dc, bitmap);
        try
        {
            if (PrintWindow(window, dc, 0) == 0) throw new InvalidOperationException("PrintWindow failed.");
            var pixels = new ReadOnlySpan<uint>(bits, width * height).ToArray();
            if (Environment.GetEnvironmentVariable("HELIX_MENU_CAPTURE") is { Length: > 0 } folder)
            {
                using var writer = new BinaryWriter(File.Create(Path.Combine(folder, name + ".bmp")));
                writer.Write((ushort)0x4D42); writer.Write(54 + pixels.Length * 4); writer.Write(0); writer.Write(54);
                writer.Write(40); writer.Write(width); writer.Write(-height); writer.Write((ushort)1); writer.Write((ushort)32);
                writer.Write(0); writer.Write(pixels.Length * 4); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
                foreach (var pixel in pixels) writer.Write(pixel | 0xFF000000);
            }
            return (pixels, width);
        }
        finally { SelectObject(dc, old); DeleteObject(bitmap); DeleteDC(dc); ReleaseDC(0, screen); }
    }
    // A popup menu of the bar window, captured while open, then cancelled.
    private static async Task CapturePopup(string name)
    {
        var shown = bar!.ShowMenuAsync([new MenuItem("a", "&Open…") { Shortcut = "ctrl+o" }, new MenuItem("b", "&Recent") { Items = [new("c", "One")] },
            MenuItem.Separator, new MenuItem("d", "&Word wrap") { Checked = true }, new MenuItem("e", "&Disabled") { Enabled = false }]);
        var popup = await Until(() => FindWindow("#32768", null), "Popup menu");
        await Task.Delay(300);
        var previous = SetThreadDpiAwarenessContext(-4);
        try { Capture(popup, name); } finally { SetThreadDpiAwarenessContext(previous); }
        PostMessage(popup, 0x100, 0x1B, 0);
        await shown.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static string Text(nint menu, int position)
    {
        var buffer = new char[256];
        var length = GetMenuString(menu, (uint)position, buffer, buffer.Length, 0x400); // MF_BYPOSITION
        return new string(buffer, 0, length);
    }
    private static uint State(nint menu, int position) => Info(menu, position).State;
    private static uint Type(nint menu, int position) => Info(menu, position).Type;
    private static MenuItemInfo Info(nint menu, int position)
    {
        var info = new MenuItemInfo { Size = Marshal.SizeOf<MenuItemInfo>(), Mask = 0x101 }; // MIIM_STATE | MIIM_FTYPE
        if (GetMenuItemInfo(menu, (uint)position, 1, ref info) == 0) throw new InvalidOperationException("GetMenuItemInfo failed.");
        return info;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MenuBarInfo { internal int Size; internal Rect Bar; internal nint Menu, MenuWindow; internal int Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct MenuItemInfo { internal int Size; internal uint Mask, Type, State, Id; internal nint SubMenu, Checked, Unchecked; internal nuint Data; internal nint TypeData; internal uint Cch; internal nint Item; }
    [StructLayout(LayoutKind.Sequential)] private struct GuiThreadInfo { internal int Size; internal uint Flags; internal nint Active, Focus, Capture, MenuOwner, MoveSize, Caret; internal Rect CaretRect; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapHeader { public int Size, Width, Height; public ushort Planes, BitCount; public int Compression, SizeImage, XPels, YPels, Used, Important; }
    [DllImport("user32.dll")] private static extern int IsWindowVisible(nint window);
    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string? className, string? title);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern int SystemParametersInfo(uint action, uint param, ref int value, uint flags);
    [DllImport("user32.dll")] private static extern nint GetMenu(nint window);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] private static extern nint GetSubMenu(nint menu, int position);
    [DllImport("user32.dll")] private static extern uint GetMenuItemID(nint menu, int position);
    [DllImport("user32.dll", EntryPoint = "GetMenuStringW", CharSet = CharSet.Unicode)] private static extern int GetMenuString(nint menu, uint item, [Out] char[] text, int capacity, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMenuItemInfoW")] private static extern int GetMenuItemInfo(nint menu, uint item, int byPosition, ref MenuItemInfo info);
    [DllImport("user32.dll")] private static extern int GetMenuBarInfo(nint window, int objectId, int item, ref MenuBarInfo info);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern int PostMessage(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, nint process);
    [DllImport("user32.dll")] private static extern int GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")] private static extern int GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern int ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("dwmapi.dll")] private static extern unsafe int DwmGetWindowAttribute(nint window, uint attribute, void* value, int size);
    [DllImport("user32.dll")] private static extern int PrintWindow(nint window, nint dc, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern int DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint value);
    [DllImport("gdi32.dll")] private static extern int DeleteObject(nint value);
    [DllImport("gdi32.dll")] private static extern unsafe nint CreateDIBSection(nint dc, ref BitmapHeader header, uint usage, void** bits, nint section, uint offset);
}
