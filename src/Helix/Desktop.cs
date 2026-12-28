using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Helix.Interop;
using static Helix.Interop.Win32;

namespace Helix;

/// <summary>Whether a window is restored, minimized or maximized.</summary>
public enum WindowState
{
    /// <summary>Neither minimized nor maximized.</summary>
    Normal,
    /// <summary>Minimized to the taskbar or Dock.</summary>
    Minimized,
    /// <summary>Filling the screen's work area.</summary>
    Maximized,
}

/// <summary>A material Windows 11 draws behind the page, seen through its transparent parts.</summary>
public enum WindowBackdrop
{
    /// <summary>No material: the window's own background.</summary>
    None,
    /// <summary>Mica, an opaque material tinted by the desktop wallpaper.</summary>
    Mica,
    /// <summary>Acrylic, a translucent blur of what is behind the window.</summary>
    Acrylic,
}

/// <summary>A window's outer position and size in device-independent pixels (96 per inch).</summary>
public readonly record struct WindowBounds(int X, int Y, int Width, int Height);

/// <summary>The argument of <see cref="DesktopWindow.Closing"/>.</summary>
public sealed class WindowClosingEventArgs
{
    /// <summary>Set to keep the window open, for example to hide it to the tray or ask about unsaved work.</summary>
    public bool Cancel { get; set; }
}

/// <summary>The argument of <see cref="DesktopWindow.LinkOpening"/>.</summary>
/// <param name="uri">The address the user clicked.</param>
public sealed class LinkOpeningEventArgs(string uri)
{
    /// <summary>The http, https or mailto address the user clicked.</summary>
    public string Uri { get; } = uri;
    /// <summary>Set to keep the link from opening in the default browser or mail client.</summary>
    public bool Cancel { get; set; }
}

/// <summary>An entry of a file dialog's type list.</summary>
/// <param name="Name">The label shown, such as <c>"Images"</c>.</param>
/// <param name="Pattern">Wildcards separated by semicolons, such as <c>"*.png;*.jpg"</c>.</param>
public sealed record FileFilter(string Name, string Pattern);

/// <summary>Settings for the open, save and folder dialogs of <see cref="DesktopWindow"/>.</summary>
public sealed record FileDialogOptions
{
    /// <summary>The dialog's title; null uses the system's.</summary>
    public string? Title { get; init; }
    /// <summary>The suggested file name (save) or initially typed name (open).</summary>
    public string? FileName { get; init; }
    /// <summary>The folder the dialog starts in.</summary>
    public string? Folder { get; init; }
    /// <summary>For example <c>[new("Images", "*.png;*.jpg"), new("All files", "*.*")]</c>.</summary>
    public IReadOnlyList<FileFilter> Filters { get; init; } = [];
    /// <summary>Added to a typed save name without an extension, without the dot: <c>"txt"</c>.</summary>
    public string? DefaultExtension { get; init; }
}

/// <summary>The buttons of <see cref="DesktopWindow.ShowMessageAsync"/>.</summary>
public enum MessageButtons
{
    /// <summary>OK.</summary>
    Ok,
    /// <summary>OK and Cancel.</summary>
    OkCancel,
    /// <summary>Yes and No.</summary>
    YesNo,
    /// <summary>Yes, No and Cancel.</summary>
    YesNoCancel,
}
/// <summary>The icon of <see cref="DesktopWindow.ShowMessageAsync"/>.</summary>
public enum MessageIcon
{
    /// <summary>No icon.</summary>
    None,
    /// <summary>An information icon.</summary>
    Information,
    /// <summary>A warning icon.</summary>
    Warning,
    /// <summary>An error icon.</summary>
    Error,
    /// <summary>A question mark.</summary>
    Question,
}
/// <summary>The button the user chose in <see cref="DesktopWindow.ShowMessageAsync"/>.</summary>
public enum MessageResult
{
    /// <summary>OK.</summary>
    Ok,
    /// <summary>Cancel, or the dialog was closed without a choice.</summary>
    Cancel,
    /// <summary>Yes.</summary>
    Yes,
    /// <summary>No.</summary>
    No,
}

/// <summary>A native menu entry. <see cref="Id"/> is what a menu returns when the entry is chosen.
/// Put <c>&amp;</c> before a letter of <see cref="Text"/> to make it the access key.</summary>
public sealed record MenuItem(string Id, string Text)
{
    /// <summary>Whether the entry can be chosen; a disabled entry is greyed out.</summary>
    public bool Enabled { get; init; } = true;
    /// <summary>Whether the entry shows a check mark.</summary>
    public bool Checked { get; init; }
    /// <summary>Entries of a submenu. Its own <see cref="Id"/> is never returned.</summary>
    public IReadOnlyList<MenuItem>? Items { get; init; }
    /// <summary>Keys shown right-aligned, written as for <see cref="DesktopWindow.AddHotKey"/>: <c>"ctrl+o"</c>. In
    /// <see cref="DesktopWindow.Menu"/> they also choose the entry while the window has focus.</summary>
    public string? Shortcut
    {
        get => shortcut;
        init { shortcut = value; ShellNative.ShortcutLabel ??= DesktopWindow.ShortcutLabel; } // Only apps that set shortcuts keep their parser.
    }
    private readonly string? shortcut;
    /// <summary>A line between groups of entries.</summary>
    public static MenuItem Separator { get; } = new("", "");
    internal bool IsSeparator => Text.Length == 0;
}

/// <summary>How <see cref="DesktopWindow.SetProgress"/> shows progress on the taskbar button.</summary>
public enum ProgressState
{
    /// <summary>A green bar.</summary>
    Normal,
    /// <summary>A yellow bar.</summary>
    Paused,
    /// <summary>A red bar.</summary>
    Error,
    /// <summary>A moving bar without a value, for work of unknown length.</summary>
    Indeterminate,
}

/// <summary>What a drop target may do with dragged files, and what it did (<see cref="DesktopWindow.StartDragAsync"/>).</summary>
[Flags]
public enum DragEffect
{
    /// <summary>Nothing: the drag was cancelled or refused.</summary>
    None = 0,
    /// <summary>The target copies the files.</summary>
    Copy = 1,
    /// <summary>The target moves the files.</summary>
    Move = 2,
    /// <summary>The target creates links to the files.</summary>
    Link = 4,
}

/// <summary>The system's app theme (on macOS the appearance, accent colour and Increase Contrast). Pages also get it as <c>data-system-theme</c>, <c>data-high-contrast</c> and the
/// <c>--system-accent</c> CSS property on &lt;html&gt;; CSS <c>prefers-color-scheme</c> follows it as well.</summary>
public sealed record SystemTheme(bool IsDark, string AccentColor, bool HighContrast)
{
    /// <summary><c>"dark"</c> or <c>"light"</c>.</summary>
    public string Name => IsDark ? "dark" : "light";
    /// <summary>The theme now. Views can read it while rendering, e.g. <c>data-bs-theme="@SystemTheme.Current.Name"</c>.</summary>
    public static SystemTheme Current { get; private set; } = Read();
    private static SystemTheme Read() => OperatingSystem.IsLinux() ? Interop.Linux.LinuxDesktop.ReadTheme() : OperatingSystem.IsMacOS() ? Interop.Mac.MacDesktop.ReadTheme() : ShellNative.ReadTheme();
    internal static bool Refresh()
    {
        var theme = Read();
        if (theme == Current) return false;
        Current = theme;
        return true;
    }
}

/// <summary>Opening files and links, the Recycle Bin, and link protocols registered for the app.</summary>
public static class Shell
{
    /// <summary>Opens a URL, document or folder with its default application. Validate targets that come from users or the page.</summary>
    public static void Open(string target)
    {
        if (OperatingSystem.IsLinux()) Interop.Linux.LinuxShell.Open(target);
        else if (OperatingSystem.IsMacOS()) Interop.Mac.MacShell.Open(target);
        else ShellExecute(0, "open", target, null, null, 1);
    }
    /// <summary>Opens Explorer (the file manager on Linux, Finder on macOS) with the file or folder selected.</summary>
    public static void ShowInFolder(string path)
    {
        if (OperatingSystem.IsLinux()) Interop.Linux.LinuxShell.ShowInFolder(path);
        else if (OperatingSystem.IsMacOS()) Interop.Mac.MacShell.ShowInFolder(path);
        else ShellExecute(0, "open", "explorer.exe", "/select,\"" + Path.GetFullPath(path) + "\"", null, 1);
    }
    /// <summary>Moves a file or folder to the Recycle Bin, without asking. Throws <see cref="FileNotFoundException"/> when it does not
    /// exist and <see cref="IOException"/> when it cannot be recycled (it is then left in place, never deleted permanently).</summary>
    public static void MoveToTrash(string path)
    {
        if (OperatingSystem.IsLinux()) Interop.Linux.LinuxShell.MoveToTrash(path);
        else if (OperatingSystem.IsMacOS()) Interop.Mac.MacShell.MoveToTrash(path);
        else ShellIntegration.MoveToTrash(path);
    }
    /// <summary>Makes links such as <c>myapp:open?id=7</c> start this executable for the current user, with the link as its only
    /// argument. With <see cref="SingleInstance.Claim"/>, a link opened while the app runs reaches <see cref="DesktopWindow.SecondInstance"/>.
    /// On Linux this writes a .desktop file for the scheme and makes it the default handler; on macOS a small handler app in
    /// ~/Applications/Helix Handlers that LaunchServices opens the links with.</summary>
    public static void RegisterProtocol(string scheme)
    {
        if (OperatingSystem.IsLinux()) Interop.Linux.LinuxShell.RegisterProtocol(scheme);
        else if (OperatingSystem.IsMacOS()) Interop.Mac.MacShell.RegisterProtocol(scheme);
        else ShellIntegration.RegisterProtocol(scheme);
    }
    /// <summary>Removes the current user's registration of <paramref name="scheme"/>, for uninstallers.</summary>
    public static void UnregisterProtocol(string scheme)
    {
        if (OperatingSystem.IsLinux()) Interop.Linux.LinuxShell.UnregisterProtocol(scheme);
        else if (OperatingSystem.IsMacOS()) Interop.Mac.MacShell.UnregisterProtocol(scheme);
        else ShellIntegration.UnregisterProtocol(scheme);
    }
}

/// <summary>Starting the app when the user signs in to Windows, through the current user's <c>Run</c> key, named after the executable.</summary>
public static class Startup
{
    /// <summary>Whether Windows starts this executable at sign-in: false after the user turned it off in Task Manager or the
    /// executable moved. Setting true keeps the arguments of an earlier <see cref="Enable"/> and undoes Task Manager's Disable.</summary>
    public static bool Enabled
    {
        get => OperatingSystem.IsLinux() ? Interop.Linux.LinuxShell.StartupEnabled : OperatingSystem.IsMacOS() ? Interop.Mac.MacShell.StartupEnabled : ShellIntegration.StartupEnabled;
        set
        {
            if (OperatingSystem.IsLinux()) { if (value) Interop.Linux.LinuxShell.EnableStartup(null, keepArguments: true); else Interop.Linux.LinuxShell.DisableStartup(); }
            else if (OperatingSystem.IsMacOS()) { if (value) Interop.Mac.MacShell.EnableStartup(null, keepArguments: true); else Interop.Mac.MacShell.DisableStartup(); }
            else if (value) ShellIntegration.EnableStartup(null, keepArguments: true);
            else ShellIntegration.DisableStartup();
        }
    }
    /// <summary>Starts this executable at sign-in with <paramref name="arguments"/>, such as <c>"--minimized"</c>. On Linux this is
    /// an autostart .desktop file, on macOS a launch agent in ~/Library/LaunchAgents.</summary>
    public static void Enable(string arguments)
    {
        if (OperatingSystem.IsLinux()) Interop.Linux.LinuxShell.EnableStartup(arguments, keepArguments: false);
        else if (OperatingSystem.IsMacOS()) Interop.Mac.MacShell.EnableStartup(arguments, keepArguments: false);
        else ShellIntegration.EnableStartup(arguments, keepArguments: false);
    }
}

/// <summary>A change reported by <see cref="DesktopWindow.PowerChanged"/>.</summary>
public enum PowerChange
{
    /// <summary>The computer is about to sleep or hibernate.</summary>
    Suspend,
    /// <summary>The computer woke up. Network connections may still be coming back.</summary>
    Resume,
    /// <summary>The computer switched to AC power.</summary>
    AcPower,
    /// <summary>The computer switched to battery power.</summary>
    Battery,
}
/// <summary>A change reported by <see cref="DesktopWindow.SessionChanged"/>.</summary>
public enum SessionChange
{
    /// <summary>The user locked the session.</summary>
    Lock,
    /// <summary>The user unlocked the session.</summary>
    Unlock,
}
/// <summary>Why <see cref="DesktopWindow.SessionEnding"/> was raised.</summary>
public enum SessionEndReason
{
    /// <summary>The computer is shutting down or restarting.</summary>
    Shutdown,
    /// <summary>The user is signing out.</summary>
    Logoff,
    /// <summary>An installer or update needs the app's files (Restart Manager); Windows itself keeps running.</summary>
    CloseApp,
}

/// <summary>The window system an app's windows use. Window position, <c>Topmost</c>, <c>Flash</c> and <c>AddHotKey</c> work on
/// Windows, X11 and macOS, not on Wayland.</summary>
public enum WindowSystem
{
    /// <summary>Windows.</summary>
    Windows,
    /// <summary>X11 on Linux, including XWayland.</summary>
    X11,
    /// <summary>Wayland on Linux.</summary>
    Wayland,
    /// <summary>macOS.</summary>
    MacOS,
}

/// <summary>State of the computer and the user's session, for every window.</summary>
public static unsafe class Desktop
{
    /// <summary>The window system: Windows, or on Linux the one GTK uses, which is Wayland in a Wayland session unless
    /// GDK_BACKEND=x11. Before the first window, the one GTK will choose.</summary>
    public static WindowSystem WindowSystem => OperatingSystem.IsLinux() ? Interop.Linux.LinuxDesktop.WindowSystem() : OperatingSystem.IsMacOS() ? WindowSystem.MacOS : WindowSystem.Windows;
    /// <summary>How long since the user last used the keyboard, mouse or touch in this session.</summary>
    public static TimeSpan IdleTime
    {
        get
        {
            if (OperatingSystem.IsLinux()) return Interop.Linux.LinuxDesktop.IdleTime;
            if (OperatingSystem.IsMacOS()) return Interop.Mac.MacDesktop.IdleTime;
            var info = new LastInputInfo { Size = (uint)sizeof(LastInputInfo) };
            return GetLastInputInfo(ref info) == 0 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time));
        }
    }
    /// <summary>Whether the computer runs on battery now. <see cref="DesktopWindow.PowerChanged"/> reports changes.</summary>
    public static bool OnBattery => OperatingSystem.IsLinux() ? Interop.Linux.LinuxDesktop.OnBattery : OperatingSystem.IsMacOS() ? Interop.Mac.MacDesktop.OnBattery : GetSystemPowerStatus(out var status) != 0 && status.AcLineStatus == 0;
    /// <summary>Keeps the computer from sleeping while idle until the result is disposed or the app exits, as for a download.
    /// <paramref name="keepDisplayOn"/> also keeps the screen on, as for a presentation. <c>powercfg /requests</c> shows <paramref name="reason"/>.</summary>
    public static IDisposable PreventSleep(string reason, bool keepDisplayOn = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        if (OperatingSystem.IsLinux()) return new Interop.Linux.LinuxDesktop.SleepInhibitor(reason, keepDisplayOn);
        if (OperatingSystem.IsMacOS()) return new Interop.Mac.MacDesktop.SleepInhibitor(reason, keepDisplayOn);
        return new ShellIntegration.PowerRequest(reason, keepDisplayOn);
    }
    /// <summary>Keys as this platform writes them, for hints in the page: <c>"ctrl+shift+p"</c> is Ctrl+Shift+P on Windows and
    /// Linux and ⇧⌘P on macOS, where ctrl is ⌘ as in menus, hotkeys and <c>.ctrl</c> filters. A lone modifier, as in "ctrl+click",
    /// is allowed: <c>"ctrl"</c> is Ctrl or ⌘. Throws for keys <see cref="DesktopWindow.AddHotKey"/> would refuse.</summary>
    public static string KeyLabel(string keys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keys);
        var name = keys.Trim();
        var lone = name.Equals("ctrl", StringComparison.OrdinalIgnoreCase) || name.Equals("alt", StringComparison.OrdinalIgnoreCase)
            || name.Equals("shift", StringComparison.OrdinalIgnoreCase) || name.Equals("meta", StringComparison.OrdinalIgnoreCase);
        if (lone) keys += "+a";
        if (!OperatingSystem.IsMacOS()) return lone ? DesktopWindow.ShortcutLabel(keys)[..^2] : DesktopWindow.ShortcutLabel(keys);
        // Apple's order and symbols: ⌃ Control, ⌥ Option, ⇧ Shift, ⌘ Command, then the key.
        var (modifiers, key) = DesktopWindow.ParseHotKey(keys);
        var label = ((modifiers & 8) != 0 ? "⌃" : "") + ((modifiers & 1) != 0 ? "⌥" : "") + ((modifiers & 4) != 0 ? "⇧" : "") + ((modifiers & 2) != 0 ? "⌘" : "");
        if (lone) return label;
        return label + key switch
        {
            13 => "↩", 27 => "⎋", 9 => "⇥", 8 => "⌫", 46 => "⌦", 45 => "Help", 32 => "Space",
            38 => "↑", 40 => "↓", 37 => "←", 39 => "→", 36 => "↖", 35 => "↘", 33 => "⇞", 34 => "⇟",
            >= 112 and <= 135 => "F" + (key - 111),
            _ => ((char)key).ToString(),
        };
    }
}

/// <summary>Keeps one running instance per user.</summary>
public static class SingleInstance
{
    private static Mutex? claimed;

    /// <summary>Returns true in the first instance. In a later instance, sends <paramref name="args"/> to the first one's
    /// <see cref="DesktopWindow.SecondInstance"/> event, brings its window forward, and returns false; then exit.</summary>
    public static bool Claim(string? appId = null, string[]? args = null)
    {
        var id = AppIdentity.Resolve(appId);
        var mutex = new Mutex(true, "Local\\Helix." + id, out var created);
        if (created) { claimed = mutex; return true; }
        mutex.Dispose();
        // The first instance may still be starting; wait briefly for its window.
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (OperatingSystem.IsLinux() ? Interop.Linux.LinuxShell.Forward(id, args ?? []) : OperatingSystem.IsMacOS() ? Interop.Mac.MacShell.Forward(id, args ?? []) : ShellNative.Forward(id, args ?? [])) return false;
            Thread.Sleep(100);
        }
        return false;
    }
}

internal static class AppIdentity
{
    internal static string Resolve(string? appId)
    {
        var id = SafeName(appId ?? Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "Helix");
        id = id.Trim().TrimEnd('.');
        return id.Length == 0 ? "Helix" : id;
    }
    /// <summary>The name with the characters Windows refuses in file names replaced, on every platform, so an app's folders
    /// and files are named the same everywhere.</summary>
    internal static string SafeName(string name)
    {
        var chars = name.ToCharArray();
        for (var i = 0; i < chars.Length; i++) if (chars[i] < ' ' || chars[i] is '"' or '<' or '>' or '|' or ':' or '*' or '?' or '\\' or '/') chars[i] = '_';
        return new string(chars);
    }
}

/// <summary>A notification-area icon owned by a window. Events run on the window's UI thread, and the page renders after them.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly DesktopWindow owner;
    private string tooltip;
    internal TrayIcon(DesktopWindow owner, string tooltip) { this.owner = owner; this.tooltip = tooltip; }

    // The host's state is the previous icon's until the window's thread has added this one.
    internal volatile bool Added;
    /// <summary>Whether the icon is in the notification area. False without a taskbar, on Linux, and until the window's thread
    /// has added it. Check it before hiding the window to the tray.</summary>
    public bool IsShown => owner.IsTrayShown(this);
    /// <summary><see cref="IsShown"/> changed because a taskbar was created: at sign-in, or when Explorer restarted.</summary>
    public event Action? IsShownChanged;
    /// <summary>The text shown when the pointer rests on the icon.</summary>
    public string Tooltip
    {
        get => tooltip;
        set { tooltip = value; owner.OnHost(host => host.TrayUpdate(value)); }
    }
    /// <summary>The contents of an .ico file to show, such as a status or one frame of an animation; null (the default) shows the
    /// window's icon. The image closest to the small-icon size is used. Throws <see cref="ArgumentException"/> for other data.</summary>
    public byte[]? Icon
    {
        get => icon;
        set
        {
            if (value is not null) ShellNative.IconImage(value, 16);
            icon = value;
            owner.OnHost(host => host.TraySetIcon(value));
        }
    }
    private byte[]? icon;
    /// <summary>Shown on right-click. A chosen entry raises <see cref="MenuItemClicked"/> with its id.</summary>
    public IReadOnlyList<MenuItem> Menu { get; set; } = [];
    /// <summary>Left click or Enter on the icon.</summary>
    public event Action? Click;
    /// <summary>An entry of <see cref="Menu"/> was chosen; the argument is its id.</summary>
    public event Action<string>? MenuItemClicked;
    /// <summary>The user clicked a notification shown with <see cref="ShowNotification(string, string)"/>.</summary>
    public event Action? NotificationClicked;

    /// <summary>Shows a notification from this icon; Windows 10 and 11 display it as a toast. False when nothing could be shown,
    /// for example because the icon is not shown. From another thread the call is queued and the result is <see cref="IsShown"/>.</summary>
    public bool ShowNotification(string title, string text) => Notify(host => host.TrayNotify(title, text));
    internal bool ShowNotification(string title, string text, uint infoFlags, bool legacy) => Notify(host => host.TrayNotify(title, text, infoFlags, legacy));
    private bool Notify(Func<WindowHost, bool> show)
    {
        var shown = IsShown;
        owner.OnHost(host => shown = show(host)); // At once on the window's thread, so the result is the host's.
        return shown;
    }
    /// <summary>Removes the icon from the notification area.</summary>
    public void Dispose() => owner.RemoveTray(this);

    internal void OnClick() => Click?.Invoke();
    internal bool HandlesShownChanged => IsShownChanged is not null;
    internal void OnShownChanged() => IsShownChanged?.Invoke();
    internal void OnMenu(string id) => MenuItemClicked?.Invoke(id);
    internal void OnNotificationClick() => NotificationClicked?.Invoke();
}

/// <summary>A system-wide key combination registered with <see cref="DesktopWindow.AddHotKey"/>. Dispose it to unregister.</summary>
public sealed class HotKey : IDisposable
{
    private readonly DesktopWindow owner;
    internal readonly int Id;
    internal volatile bool Disposed;
    internal HotKey(DesktopWindow owner, string keys, int id) { this.owner = owner; Keys = keys; Id = id; }

    /// <summary>The combination as it was given, for example <c>"ctrl+alt+space"</c>.</summary>
    public string Keys { get; }
    /// <summary>Unregisters the combination. Calling it again does nothing.</summary>
    public void Dispose()
    {
        if (Disposed) return;
        Disposed = true;
        owner.RemoveHotKey(this);
    }
}

internal static unsafe class ShellNative
{
    private static readonly nint CurrentUser = unchecked((int)0x80000001);
    private static readonly Guid FileOpenDialog = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"), FileSaveDialog = new("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B");
    private static readonly Guid FileOpenDialogIid = new("D57C7288-D4AD-4768-BE02-9D969532D960"), FileSaveDialogIid = new("84BCCD23-5FDE-4CDB-AEA4-AF64B83D78AB");
    private static readonly Guid ShellItemIid = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    private static readonly Guid TaskbarList = new("56FDF344-FD6D-11D0-958A-006097C9A090"), TaskbarList3Iid = new("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF");
    private const int Cancelled = unchecked((int)0x800704C7);
    internal const nuint ForwardMarker = 0x584C4548; // "HELX"

    internal static SystemTheme ReadTheme()
    {
        uint light = 1, size = 4;
        RegGetValue(CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0x10, 0, &light, ref size);
        uint accent = 0; size = 4;
        string color;
        if (RegGetValue(CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentColorMenu", 0x10, 0, &accent, ref size) == 0)
            color = $"#{accent & 255:X2}{(accent >> 8) & 255:X2}{(accent >> 16) & 255:X2}"; // Stored as ABGR.
        else if (DwmGetColorizationColor(out var argb, out _) >= 0)
            color = $"#{(argb >> 16) & 255:X2}{(argb >> 8) & 255:X2}{argb & 255:X2}";
        else color = "#0078D4";
        var contrast = new HighContrast { Size = (uint)sizeof(HighContrast) };
        var high = SystemParametersInfo(0x42, contrast.Size, &contrast, 0) != 0 && (contrast.Flags & 1) != 0;
        return new SystemTheme(light == 0, color, high);
    }

    internal static string[]? FileDialog(nint owner, bool save, bool folder, bool multiple, FileDialogOptions options)
    {
        Com.Check(CoCreateInstance(save ? FileSaveDialog : FileOpenDialog, 0, 1, save ? FileSaveDialogIid : FileOpenDialogIid, out var dialog));
        var strings = new List<nint>();
        nint start = 0, item = 0, items = 0;
        try
        {
            uint flags = 0;
            Com.Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Com.Method(dialog, 10))(dialog, &flags));
            flags |= 0x40; // File system items only.
            if (folder) flags |= 0x20;
            if (multiple) flags |= 0x200;
            flags |= save ? 0x2u : 0x1800u; // Save: confirm overwrite. Open: path and file must exist.
            Com.Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Com.Method(dialog, 9))(dialog, flags));
            if (options.Title is { } title) Com.Check(Com.String(dialog, 17, title));
            if (options.FileName is { } name) Com.Check(Com.String(dialog, 15, name));
            if (options.DefaultExtension is { } extension) Com.Check(Com.String(dialog, 22, extension.TrimStart('.')));
            if (options.Folder is { } path && SHCreateItemFromParsingName(Path.GetFullPath(path), 0, ShellItemIid, out start) >= 0)
                Com.Check(Com.SetPointer(dialog, 12, start));
            if (options.Filters.Count > 0 && !folder)
            {
                var specs = stackalloc FilterSpec[options.Filters.Count];
                for (var i = 0; i < options.Filters.Count; i++)
                {
                    var spec = new FilterSpec { Name = (char*)Marshal.StringToCoTaskMemUni(options.Filters[i].Name), Spec = (char*)Marshal.StringToCoTaskMemUni(options.Filters[i].Pattern) };
                    strings.Add((nint)spec.Name); strings.Add((nint)spec.Spec);
                    specs[i] = spec;
                }
                Com.Check(((delegate* unmanaged[Stdcall]<nint, uint, FilterSpec*, int>)Com.Method(dialog, 4))(dialog, (uint)options.Filters.Count, specs));
            }
            var shown = ((delegate* unmanaged[Stdcall]<nint, nint, int>)Com.Method(dialog, 3))(dialog, owner);
            if (shown == Cancelled) return null;
            Com.Check(shown);
            if (save || !multiple) { item = Com.GetPointer(dialog, 20); return [ItemPath(item)]; }
            items = Com.GetPointer(dialog, 27);
            uint count = 0;
            Com.Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Com.Method(items, 7))(items, &count));
            var paths = new string[count];
            for (uint i = 0; i < count; i++)
            {
                nint entry = 0;
                Com.Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Com.Method(items, 8))(items, i, &entry));
                try { paths[i] = ItemPath(entry); } finally { Com.Release(ref entry); }
            }
            return paths;
        }
        finally
        {
            foreach (var text in strings) Marshal.FreeCoTaskMem(text);
            Com.Release(ref items); Com.Release(ref item); Com.Release(ref start); Com.Release(ref dialog);
        }
    }
    private static string ItemPath(nint item)
    {
        char* path = null;
        Com.Check(((delegate* unmanaged[Stdcall]<nint, uint, char**, int>)Com.Method(item, 5))(item, 0x80058000, &path));
        try { return new string(path); } finally { CoTaskMemFree((nint)path); }
    }

    internal static MessageResult Message(nint owner, string text, string title, MessageButtons buttons, MessageIcon icon)
    {
        var type = buttons switch { MessageButtons.OkCancel => 1u, MessageButtons.YesNoCancel => 3u, MessageButtons.YesNo => 4u, _ => 0u };
        type |= icon switch { MessageIcon.Error => 0x10u, MessageIcon.Question => 0x20u, MessageIcon.Warning => 0x30u, MessageIcon.Information => 0x40u, _ => 0u };
        return MessageBox(owner, text, title, type) switch { 1 => MessageResult.Ok, 6 => MessageResult.Yes, 7 => MessageResult.No, _ => MessageResult.Cancel };
    }

    /// <summary>Formats <see cref="MenuItem.Shortcut"/>; set by its first use, so apps without shortcuts leave the parser out.</summary>
    internal static Func<string, string>? ShortcutLabel;
    /// <summary>Shows a popup menu at the cursor and returns the chosen entry's id.</summary>
    internal static string? TrackMenu(nint window, IReadOnlyList<MenuItem> items, bool tray)
    {
        var commands = new List<MenuItem>();
        var menu = Build(CreatePopupMenu(), items, commands, null, true);
        try
        {
            GetCursorPos(out var point);
            if (tray) SetForegroundWindow(window); // Otherwise a tray menu does not close when clicking elsewhere.
            var command = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, window, 0); // TPM_RETURNCMD | TPM_RIGHTBUTTON
            if (tray) PostMessage(window, 0, 0, 0);
            return command == 0 ? null : commands[(int)command - 1].Id;
        }
        finally { DestroyMenu(menu); }
    }
    /// <summary>Appends the entries to <paramref name="menu"/>. Command ids are positions in <paramref name="commands"/> plus one;
    /// <paramref name="enabled"/> gets, for each, false when the entry or a submenu above it is disabled.</summary>
    internal static nint Build(nint menu, IReadOnlyList<MenuItem> items, List<MenuItem> commands, List<bool>? enabled, bool active)
    {
        foreach (var item in items)
        {
            if (item.IsSeparator) { AppendMenu(menu, 0x800, 0, null); continue; }
            var state = (item.Enabled ? 0u : 1u) | (item.Checked ? 8u : 0u);
            var text = item.Shortcut is { } keys && ShortcutLabel is { } label ? item.Text + "\t" + label(keys) : item.Text;
            if (item.Items is { } children) AppendMenu(menu, 0x10 | state, (nuint)Build(CreatePopupMenu(), children, commands, enabled, active && item.Enabled), text);
            else { commands.Add(item); enabled?.Add(active && item.Enabled); AppendMenu(menu, state, (nuint)commands.Count, text); }
        }
        return menu;
    }

    [ThreadStatic] private static nint taskbar;
    internal static void SetProgress(nint window, ProgressState state, double? value)
    {
        if (!Taskbar()) return;
        var flags = value is null ? 0 : state switch { ProgressState.Indeterminate => 1, ProgressState.Error => 4, ProgressState.Paused => 8, _ => 2 };
        ((delegate* unmanaged[Stdcall]<nint, nint, int, int>)Com.Method(taskbar, 10))(taskbar, window, flags);
        if (value is { } fraction && state != ProgressState.Indeterminate)
            ((delegate* unmanaged[Stdcall]<nint, nint, ulong, ulong, int>)Com.Method(taskbar, 9))(taskbar, window, (ulong)Math.Round(Math.Clamp(fraction, 0, 1) * 10000), 10000);
    }
    private static bool Taskbar()
    {
        if (taskbar != 0) return true;
        if (CoCreateInstance(TaskbarList, 0, 1, TaskbarList3Iid, out var created) < 0) return false;
        if (Com.Call(created, 3) < 0) { Com.Release(ref created); return false; } // HrInit
        taskbar = created;
        return true;
    }

    /// <summary>ITaskbarList3::SetOverlayIcon; a zero icon clears the badge. The taskbar keeps its own copy of the icon.</summary>
    internal static int SetOverlay(nint window, nint icon, string description)
    {
        if (!Taskbar()) return -1;
        fixed (char* text = description)
            return ((delegate* unmanaged[Stdcall]<nint, nint, nint, char*, int>)Com.Method(taskbar, 18))(taskbar, window, icon, text);
    }

    internal static string BadgeText(int count) => count > 99 ? "99+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A round badge: <paramref name="text"/> centred on a circle of <paramref name="accent"/> (0xRRGGBB), in white or
    /// black, whichever reads better. Returns straight-alpha 0xAARRGGBB pixels, top row first.</summary>
    internal static uint[] DrawBadge(string text, int size, uint accent)
    {
        // Drawn at eight times the size and averaged down, which smooths the edges and centres the text to a fraction of a pixel.
        const int scale = 8;
        int wide = size * 2 * scale, high = size * scale;
        // How far the text may reach from the centre, and a first font size, which is reduced until the text fits.
        var reach = high * (text.Length > 2 ? 0.44 : 0.41);
        var em = (int)(high * (text.Length == 1 ? 0.8 : 0.75));
        byte[] coverage;
        int top, bottom, left, right;
        while (true)
        {
            // Three characters are drawn narrower than the font's own width, so that they can be taller.
            // Small badges get bold text, whose strokes stay bright when averaged.
            coverage = Ink(text, wide, high, em, text.Length > 2 ? (int)Math.Round(em * 0.42) : 0, size < 24 ? 700 : 600);
            (top, bottom, left, right) = (high, -1, wide, -1);
            for (var y = 0; y < high; y++)
                for (var x = 0; x < wide; x++)
                    if (coverage[y * wide + x] > 127) { top = Math.Min(top, y); bottom = Math.Max(bottom, y); left = Math.Min(left, x); right = Math.Max(right, x); }
            double middleX = (left + right) / 2.0, middleY = (top + bottom) / 2.0, farthest = 0;
            for (var y = top; y <= bottom; y++)
                for (var x = left; x <= right; x++)
                    if (coverage[y * wide + x] > 127) farthest = Math.Max(farthest, Math.Sqrt((x - middleX) * (x - middleX) + (y - middleY) * (y - middleY)));
            if (farthest <= reach || em <= scale) break;
            em = Math.Max(scale, Math.Min(em - 1, (int)(em * reach / farthest)));
        }
        // Font metrics put digits below the middle of the line, so centre the inked pixels themselves.
        var (shiftX, shiftY) = bottom < 0 ? (0, 0) : ((left + right + 1 - high) / 2, (top + bottom + 1 - high) / 2);

        uint red = accent >> 16 & 255, green = accent >> 8 & 255, blue = accent & 255;
        var ink = 0.2126 * red + 0.7152 * green + 0.0722 * blue < 160 ? 255u : 0u;
        var pixels = new uint[size * size];
        var radius = size / 2.0;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var alpha = Math.Clamp(radius + 0.5 - Math.Sqrt(Math.Pow(x + 0.5 - radius, 2) + Math.Pow(y + 0.5 - radius, 2)), 0, 1);
                if (alpha == 0) continue;
                var sum = 0u;
                for (var sy = y * scale + shiftY; sy < (y + 1) * scale + shiftY; sy++)
                    for (var sx = x * scale + shiftX; sx < (x + 1) * scale + shiftX; sx++)
                        if (sx >= 0 && sx < wide && sy >= 0 && sy < high) sum += coverage[sy * wide + sx];
                var t = sum / (scale * scale);
                uint Mix(uint from) => (from * (255 - t) + ink * t + 127) / 255;
                pixels[y * size + x] = (uint)Math.Round(alpha * 255) << 24 | Mix(red) << 16 | Mix(green) << 8 | Mix(blue);
            }
        return pixels;
    }
    // GDI draws the text as grey coverage on black; the circle and colours are composed in DrawBadge, since GDI has no alpha.
    // An average character width of 0 keeps the font's own.
    private static byte[] Ink(string text, int width, int height, int em, int characterWidth, int weight)
    {
        var dc = CreateCompatibleDC(0);
        var bitmap = Dib(width, height, out var bits);
        var font = CreateFont(-em, characterWidth, 0, 0, weight, 0, 0, 0, 1, 0, 0, 4, 0, "Segoe UI"); // DEFAULT_CHARSET, ANTIALIASED_QUALITY (grey, not ClearType)
        try
        {
            var oldBitmap = SelectObject(dc, bitmap);
            var oldFont = SelectObject(dc, font);
            SetTextColor(dc, 0xFFFFFF);
            SetBkMode(dc, 1); // TRANSPARENT
            var rect = new Rect { Right = width, Bottom = height };
            DrawText(dc, text, text.Length, ref rect, 0x825); // DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX
            GdiFlush();
            SelectObject(dc, oldFont);
            SelectObject(dc, oldBitmap);
            var coverage = new byte[width * height];
            for (var i = 0; i < coverage.Length; i++) { var p = bits[i]; coverage[i] = (byte)(((p >> 16 & 255) + (p >> 8 & 255) + (p & 255)) / 3); }
            return coverage;
        }
        finally { DeleteObject(font); DeleteObject(bitmap); DeleteDC(dc); }
    }
    /// <summary>The image to scale to <paramref name="size"/>: the smallest at least that size, else the largest; then the most
    /// colours. Throws <see cref="ArgumentException"/> for data that is not an .ico file.</summary>
    internal static (int Offset, int Length) IconImage(ReadOnlySpan<byte> ico, int size)
    {
        // ICONDIR (reserved 0, type 1, count), then a 16-byte ICONDIRENTRY per image; a width of 0 means 256.
        var count = ico.Length < 6 || ReadUInt16(ico) != 0 || ReadUInt16(ico[2..]) != 1 ? 0 : ReadUInt16(ico[4..]);
        if (count == 0 || ico.Length < 6 + 16 * count) throw new ArgumentException("This is not the contents of an .ico file.", nameof(ico));
        (int Width, int Bits, int Offset, int Length) best = default;
        for (var i = 0; i < count; i++)
        {
            var entry = ico.Slice(6 + 16 * i, 16);
            var image = (Width: entry[0] == 0 ? 256 : entry[0], Bits: ReadUInt16(entry[6..]), Offset: ReadInt32(entry[12..]), Length: ReadInt32(entry[8..]));
            if (image.Offset < 6 || image.Length <= 0 || (long)image.Offset + image.Length > ico.Length)
                throw new ArgumentException("The .ico file is truncated.", nameof(ico));
            if (best.Length == 0 || Better(image.Width, image.Bits, best.Width, best.Bits)) best = image;
        }
        return (best.Offset, best.Length);

        bool Better(int width, int bits, int bestWidth, int bestBits) =>
            (width >= size) != (bestWidth >= size) ? width >= size
            : width != bestWidth ? (width >= size ? width < bestWidth : width > bestWidth)
            : bits > bestBits;
        static int ReadUInt16(ReadOnlySpan<byte> data) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data);
        static int ReadInt32(ReadOnlySpan<byte> data) => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data);
    }
    /// <summary>An icon from .ico file contents, made from the image closest to <paramref name="size"/>. The caller destroys it.</summary>
    internal static nint CreateIcon(byte[] ico, int size)
    {
        var (offset, length) = IconImage(ico, size);
        fixed (byte* bits = &ico[offset])
        {
            var icon = CreateIconFromResourceEx(bits, (uint)length, 1, 0x00030000, size, size, 0);
            return icon != 0 ? icon : throw new ArgumentException("The .ico file's image could not be read.", nameof(ico));
        }
    }
    /// <summary>An alpha icon from <see cref="DrawBadge"/> pixels. The caller destroys it.</summary>
    internal static nint CreateIcon(uint[] pixels, int size)
    {
        var color = Dib(size, size, out var bits);
        new ReadOnlySpan<uint>(pixels).CopyTo(new Span<uint>(bits, pixels.Length));
        var mask = new byte[(size + 15) / 16 * 2 * size]; // All zero: the alpha channel decides.
        fixed (byte* maskBits = mask)
        {
            var monochrome = CreateBitmap(size, size, 1, 1, maskBits);
            try { return CreateIconIndirect(new IconInfo { Icon = 1, Mask = monochrome, Color = color }); }
            finally { DeleteObject(monochrome); DeleteObject(color); }
        }
    }
    // A top-down 32-bit bitmap whose pixels start out transparent black.
    private static nint Dib(int width, int height, out uint* bits)
    {
        var header = new BitmapInfoHeader { Size = (uint)sizeof(BitmapInfoHeader), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        void* memory;
        var bitmap = CreateDIBSection(0, header, 0, &memory, 0, 0);
        if (bitmap == 0) throw new InvalidOperationException("Could not create a bitmap for the badge.");
        bits = (uint*)memory;
        new Span<uint>(bits, width * height).Clear();
        return bitmap;
    }

    internal static string InstanceProperty(string id) => "Helix.Instance." + id;
    private sealed class Search(string property) { internal readonly string Property = property; internal nint Found; }
    internal static bool Forward(string id, string[] args)
    {
        var search = new Search(InstanceProperty(id));
        var handle = GCHandle.Alloc(search);
        try { EnumWindows(&Find, GCHandle.ToIntPtr(handle)); } finally { handle.Free(); }
        if (search.Found == 0) return false;
        AllowSetForegroundWindow(-1);
        var payload = string.Join('\0', args);
        fixed (char* text = payload)
        {
            var data = new CopyData { Data = ForwardMarker, Size = (uint)(payload.Length * 2), Pointer = text };
            return SendMessageTimeout(search.Found, 0x4A, 0, (nint)(&data), 2, 5000, out _) != 0;
        }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Find(nint window, nint state)
    {
        var search = (Search)GCHandle.FromIntPtr(state).Target!;
        if (GetProp(window, search.Property) == 0) return 1;
        search.Found = window;
        return 0;
    }
    internal static string[] ReadForwarded(nint copyData)
    {
        var data = (CopyData*)copyData;
        if (data->Data != ForwardMarker) return [];
        var text = new string((char*)data->Pointer, 0, (int)(data->Size / 2));
        return text.Length == 0 ? [] : text.Split('\0');
    }
}
