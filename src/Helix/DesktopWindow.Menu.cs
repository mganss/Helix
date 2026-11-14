using Helix.Interop;

namespace Helix;

// The native menu bar of a window with the system frame.
public sealed partial class DesktopWindow
{
    private IReadOnlyList<MenuItem>? menu;
    // Set by the first assignment, so windows without a bar leave the menu bar code to the trimmer.
    private Action<WindowsHost>? applyMenu;
    private Func<uint, nuint, nint, nint?>? menuMessages;

    /// <summary>The menu bar under the title bar of a window with <see cref="WindowOptions.SystemFrame"/>; null or empty removes it.
    /// Assigning replaces the whole bar. Windows provides Alt, F10, <c>&amp;</c> access keys and arrow keys; each entry's
    /// <see cref="MenuItem.Shortcut"/> chooses it while the window has focus. A chosen entry raises <see cref="MenuItemClicked"/>.
    /// The bar is added to the frame: the page keeps its size. Throws <see cref="InvalidOperationException"/> without the system frame.</summary>
    public IReadOnlyList<MenuItem>? Menu
    {
        get => menu;
        set
        {
            if (!options.SystemFrame)
                throw new InvalidOperationException("A native menu bar needs WindowOptions.SystemFrame; draw the bar in the page and use ShowMenuAsync for its menus.");
            if (value is not null) CheckShortcuts(value);
            menu = value;
            applyMenu ??= host => host.SetMenuBar(menu);
            menuMessages ??= MenuMessage;
            if (handle != 0) OnHost(host => host.SetMenuBar(value));
        }
    }
    /// <summary>An entry of <see cref="Menu"/> was chosen, with the mouse, the keyboard or its shortcut. Runs on the UI thread; the
    /// page renders after the handler.</summary>
    public event Action<string>? MenuItemClicked;

    private static void CheckShortcuts(IReadOnlyList<MenuItem> items)
    {
        foreach (var item in items)
        {
            if (item.Shortcut is { } keys) ParseHotKey(keys);
            if (item.Items is { } children) CheckShortcuts(children);
        }
    }
    private nint? MenuMessage(uint id, nuint wp, nint lp)
    {
        if (id == 0x111 && lp == 0 && wp >> 16 == 0 && Host.BarCommand((int)(wp & 0xFFFF)) is { } command) // WM_COMMAND from the menu bar
        {
            RunEvent(() => MenuItemClicked?.Invoke(command));
            return 0;
        }
        return id is 0x91 or 0x92 or 0x85 or 0x86 ? Host.MenuBarMessage(id, wp, lp) : null; // Menu bar and non-client painting
    }
    internal Task ChooseMenuItemForTest(string id) => EventForTest(() => MenuItemClicked?.Invoke(id));
    /// <summary>For tests: draws the window's menus as in dark or light mode, whatever the Windows theme.</summary>
    internal Task<uint> BarItemStateForTest() => OnUiAsync(() => Host.BarItemState);
    internal Task SetMenuThemeForTest(bool dark) => OnUiAsync(() => { Host.ApplyTheme(dark, null); return 0; });

    /// <summary>The keys as menus show them: <c>"ctrl+shift+s"</c> is <c>Ctrl+Shift+S</c>. Throws for keys AddHotKey would refuse.</summary>
    internal static string ShortcutLabel(string keys)
    {
        var (modifiers, key) = ParseHotKey(keys);
        var label = ((modifiers & 2) != 0 ? "Ctrl+" : "") + ((modifiers & 4) != 0 ? "Shift+" : "") + ((modifiers & 1) != 0 ? "Alt+" : "") + ((modifiers & 8) != 0 ? "Win+" : "");
        return label + key switch
        {
            13 => "Enter", 27 => "Esc", 9 => "Tab", 8 => "Backspace", 46 => "Del", 45 => "Ins", 32 => "Space",
            38 => "Up", 40 => "Down", 37 => "Left", 39 => "Right", 36 => "Home", 35 => "End", 33 => "PgUp", 34 => "PgDn",
            >= 112 and <= 120 => "F" + (char)('0' + key - 111),
            >= 121 and <= 135 => "F" + (char)('0' + (key - 111) / 10) + (char)('0' + (key - 111) % 10),
            _ => ((char)key).ToString(),
        };
    }
}
