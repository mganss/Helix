using Helix;
using Helix.Testing;

// The menu bar without a window: assignment rules, shortcut labels, and ChooseMenuItem in the headless session.
internal static class MenuChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(DesktopWindow.ShortcutLabel("ctrl+o") == "Ctrl+O" && DesktopWindow.ShortcutLabel("shift+ctrl+s") == "Ctrl+Shift+S"
            && DesktopWindow.ShortcutLabel("alt+F4") == "Alt+F4" && DesktopWindow.ShortcutLabel("delete") == "Del" && DesktopWindow.ShortcutLabel("ctrl+arrowup") == "Ctrl+Up"
            && DesktopWindow.ShortcutLabel("meta+1") == "Win+1", "Shortcuts are shown as Windows menus write them.");

        var custom = new DesktopWindow(new WindowOptions(), () => Task.FromResult(""));
        try { custom.Menu = [new MenuItem("a", "A")]; check(false, "A custom-frame window must refuse a menu bar."); }
        catch (InvalidOperationException e) { check(e.Message.Contains("SystemFrame", StringComparison.Ordinal), "A custom-frame window refuses a menu bar and names SystemFrame."); }

        var chosen = "";
        var window = new DesktopWindow(new WindowOptions { SystemFrame = true }, () => Task.FromResult($"<p id=\"chosen\">{chosen}</p>"));
        try { window.Menu = [new MenuItem("file", "&File") { Items = [new("open", "&Open") { Shortcut = "ctrl+banana" }] }]; check(false, "An unknown shortcut key must throw."); }
        catch (ArgumentException) { check(window.Menu is null, "An invalid shortcut, even in a submenu, throws and leaves the bar unchanged."); }
        window.Menu =
        [
            new MenuItem("file", "&File") { Items = [new("open", "&Open…") { Shortcut = "ctrl+o" }, MenuItem.Separator, new("exit", "E&xit")] },
            new MenuItem("edit", "&Edit") { Enabled = false, Items = [new("undo", "&Undo")] },
            new MenuItem("help", "&Help") { Items = [new("about", "&About") { Enabled = false }] },
        ];
        window.MenuItemClicked += id => chosen = id;
        var session = HelixTestSession.Start(window);
        session.ChooseMenuItem("open");
        check(chosen == "open" && session.Html.Contains("<p id=\"chosen\">open</p>"), "ChooseMenuItem raises MenuItemClicked and renders after it.");
        foreach (var id in new[] { "undo", "about", "missing", "file" })
        {
            try { session.ChooseMenuItem(id); check(false, $"ChooseMenuItem(\"{id}\") must throw."); }
            catch (ArgumentException) { }
        }
        check(chosen == "open", "Disabled entries, entries under a disabled submenu, submenus and unknown ids cannot be chosen.");
        window.Menu = null;
        check(window.Menu is null, "A null menu removes the bar.");
    }
}
