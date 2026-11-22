using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

// What GTK 4 dropped for X11 and Wayland does not allow apps: a window's position, keep-above, attention requests, its icon, and
// system-wide hotkeys. When GDK runs on X11 they go through Xlib and the window manager's hints (EWMH) on GDK's own connection;
// under Wayland the host does without. libX11 loads on the first call, so Wayland sessions never need it.
internal static unsafe partial class X11
{
    /// <summary>The X window of a GDK surface, on GDK's X connection.</summary>
    internal readonly record struct Connection(nint Display, nuint Window);
    internal readonly record struct Edges(int Left, int Right, int Top, int Bottom);

    /// <summary>Whether GDK runs on X11: an X11 session, or GDK_BACKEND=x11 under Wayland (through XWayland).</summary>
    internal static bool Active => GdkDisplay() != 0;
    private static nint GdkDisplay()
    {
        var display = gdk_display_get_default();
        try { return display != 0 && g_type_check_instance_is_a(display, gdk_x11_display_get_type()) != 0 ? display : 0; }
        catch (EntryPointNotFoundException) { return 0; } // A GTK built without its X11 backend.
    }
    internal static Connection? For(nint surface)
    {
        var display = surface == 0 ? 0 : GdkDisplay();
        return display == 0 ? null : new Connection(gdk_x11_display_get_xdisplay(display), gdk_x11_surface_get_xid(surface));
    }

    private static readonly Dictionary<string, nuint> atoms = [];
    private static nuint Atom(nint display, string name)
    {
        if (!atoms.TryGetValue(name, out var atom)) atoms[name] = atom = XInternAtom(display, name, 0);
        return atom;
    }
    private const nuint AtomType = 4, Cardinal = 6; // XA_ATOM, XA_CARDINAL

    /// <summary>The items of a format-32 window property (CARDINAL or ATOM), which Xlib hands over as C longs.</summary>
    private static nuint[] Property(nint display, nuint window, string name, nuint type)
    {
        nuint actualType, count, after;
        int format;
        nint data;
        if (XGetWindowProperty(display, window, Atom(display, name), 0, 1 << 16, 0, type, &actualType, &format, &count, &after, &data) != 0 || data == 0) return [];
        try { return format == 32 ? new ReadOnlySpan<nuint>((void*)data, (int)count).ToArray() : []; }
        finally { XFree(data); }
    }
    private static Edges ReadEdges(Connection x, string name) => Property(x.Display, x.Window, name, Cardinal) is [var left, var right, var top, var bottom]
        ? new((int)left, (int)right, (int)top, (int)bottom) : default;
    /// <summary>The window manager's frame around the window (_NET_FRAME_EXTENTS), and the shadow GTK draws inside its own
    /// window when it decorates it itself (_GTK_FRAME_EXTENTS).</summary>
    internal static (Edges Frame, Edges Shadow) Extents(Connection x) => (ReadEdges(x, "_NET_FRAME_EXTENTS"), ReadEdges(x, "_GTK_FRAME_EXTENTS"));

    /// <summary>The window's outer rectangle in screen pixels: with the window manager's frame, without GTK's shadow.</summary>
    internal static (int X, int Y, int Width, int Height) Bounds(Connection x)
    {
        nuint root, child;
        int left, top;
        uint width, height, border, depth;
        XGetGeometry(x.Display, x.Window, &root, &left, &top, &width, &height, &border, &depth);
        XTranslateCoordinates(x.Display, x.Window, root, 0, 0, &left, &top, &child);
        var (frame, shadow) = Extents(x);
        return (left + shadow.Left - frame.Left, top + shadow.Top - frame.Top,
            (int)width - shadow.Left - shadow.Right + frame.Left + frame.Right, (int)height - shadow.Top - shadow.Bottom + frame.Top + frame.Bottom);
    }
    /// <summary>Moves the window's outer top-left corner to a point in screen pixels. With the default (north-west) gravity the
    /// window manager puts its frame's corner there.</summary>
    internal static void Move(Connection x, int left, int top)
    {
        var shadow = Extents(x).Shadow;
        XMoveWindow(x.Display, x.Window, left - shadow.Left, top - shadow.Top);
        XFlush(x.Display);
    }

    /// <summary>Asks the window manager to add or remove a _NET_WM_STATE entry, such as _NET_WM_STATE_ABOVE.</summary>
    internal static void SetState(Connection x, string state, bool on)
    {
        var message = new ClientMessage
        {
            Type = 33, // ClientMessage
            Display = x.Display, Window = x.Window, MessageType = Atom(x.Display, "_NET_WM_STATE"), Format = 32,
            L0 = on ? 1 : 0, L1 = (nint)Atom(x.Display, state), L3 = 1, // _NET_WM_STATE_ADD or _REMOVE; source: an application
        };
        XSendEvent(x.Display, XDefaultRootWindow(x.Display), 0, 0x180000, &message); // SubstructureRedirectMask | SubstructureNotifyMask
        XFlush(x.Display);
    }
    // XClientMessageEvent inside the 24-long XEvent union (X11/Xlib.h).
    [StructLayout(LayoutKind.Sequential, Size = 192)]
    private struct ClientMessage
    {
        internal int Type;
        internal nuint Serial;
        internal int SendEvent;
        internal nint Display;
        internal nuint Window, MessageType;
        internal int Format;
        internal nint L0, L1, L2, L3, L4;
    }

    /// <summary>For tests: whether a window manager runs, and the window's _NET_WM_STATE entries and icon widths.</summary>
    internal static (bool WindowManager, string[] States, int[] IconWidths) Report(Connection x)
    {
        var manager = Property(x.Display, XDefaultRootWindow(x.Display), "_NET_SUPPORTING_WM_CHECK", 33).Length > 0; // XA_WINDOW
        var atomList = Property(x.Display, x.Window, "_NET_WM_STATE", AtomType);
        var states = new string[atomList.Length];
        for (var i = 0; i < states.Length; i++)
        {
            var name = XGetAtomName(x.Display, atomList[i]);
            states[i] = Utf8(name) ?? "";
            XFree(name);
        }
        var icon = Property(x.Display, x.Window, "_NET_WM_ICON", Cardinal);
        var widths = new List<int>();
        for (var at = 0; at + 2 <= icon.Length; at += 2 + (int)(icon[at] * icon[at + 1])) widths.Add((int)icon[at]);
        return (manager, states, [.. widths]);
    }

    /// <summary>The _NET_WM_ICON items for an .ico file (its PNG and 32-bit images) or a PNG file, or null when it holds no
    /// image this reads. Format-32 items travel as C longs: width, height, then straight-alpha ARGB pixels, per image.</summary>
    internal static nint[]? IconData(string path)
    {
        var data = new List<nint>();
        foreach (var (width, height, pixels) in ReadIcon(File.ReadAllBytes(path)))
        {
            data.Add(width); data.Add(height);
            foreach (var pixel in pixels) data.Add((nint)pixel);
        }
        return data.Count == 0 ? null : [.. data];
    }
    /// <summary>Sets _NET_WM_ICON, which X11 taskbars and window switchers show.</summary>
    internal static void SetIcon(Connection x, nint[] items)
    {
        fixed (nint* array = items) XChangeProperty(x.Display, x.Window, Atom(x.Display, "_NET_WM_ICON"), Cardinal, 32, 0, (nint)array, items.Length); // PropModeReplace
        XFlush(x.Display);
    }
    internal static List<(int Width, int Height, uint[] Pixels)> ReadIcon(ReadOnlySpan<byte> file)
    {
        var images = new List<(int, int, uint[])>();
        if (IsPng(file)) { if (Png(file) is { } single) images.Add(single); return images; }
        // ICONDIR: reserved 0, type 1, count; then 16-byte entries with the image's size and offset at 8 and 12.
        if (file.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(file) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(file[2..]) != 1) return images;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(file[4..]);
        for (var i = 0; i < count && 6 + i * 16 + 16 <= file.Length; i++)
        {
            var entry = file[(6 + i * 16)..];
            int size = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]), offset = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
            if (offset <= 0 || size <= 0 || offset > file.Length - size) continue;
            var image = file.Slice(offset, size);
            if ((IsPng(image) ? Png(image) : Dib(image)) is { } found) images.Add(found);
        }
        return images;
    }
    private static bool IsPng(ReadOnlySpan<byte> data) => data.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']);
    // Decoded by GDK, which downloads premultiplied B8G8R8A8: on little-endian machines premultiplied 0xAARRGGBB.
    private static (int, int, uint[])? Png(ReadOnlySpan<byte> data)
    {
        nint bytes, error = 0;
        fixed (byte* start = data) bytes = g_bytes_new((nint)start, (nuint)data.Length);
        var texture = gdk_texture_new_from_bytes(bytes, &error);
        g_bytes_unref(bytes);
        if (texture == 0) { TakeError(error); return null; }
        int width = gdk_texture_get_width(texture), height = gdk_texture_get_height(texture);
        var pixels = new uint[width * height];
        fixed (uint* target = pixels) gdk_texture_download(texture, (nint)target, (nuint)(width * 4));
        g_object_unref(texture);
        for (var i = 0; i < pixels.Length; i++)
        {
            var pixel = pixels[i];
            var alpha = pixel >> 24;
            if (alpha is 0 or 255) continue;
            uint Straight(int shift) => Math.Min(255, ((pixel >> shift) & 255) * 255 / alpha) << shift;
            pixels[i] = pixel & 0xFF000000 | Straight(16) | Straight(8) | Straight(0);
        }
        return (width, height, pixels);
    }
    // A 32-bit BITMAPINFOHEADER image: rows bottom first, the height doubled for the AND mask, which decides transparency
    // when the alpha channel is empty. Older 1- to 24-bit images are skipped; current icon tools write PNG or 32-bit.
    private static (int, int, uint[])? Dib(ReadOnlySpan<byte> data)
    {
        if (data.Length < 40) return null;
        int header = BinaryPrimitives.ReadInt32LittleEndian(data), width = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        var height = BinaryPrimitives.ReadInt32LittleEndian(data[8..]) / 2;
        if (BinaryPrimitives.ReadUInt16LittleEndian(data[14..]) != 32 || width is <= 0 or > 1024 || height is <= 0 or > 1024 || header < 40) return null;
        int stride = width * 4, maskStride = (width + 31) / 32 * 4;
        if ((long)header + stride * height > data.Length) return null;
        var pixels = new uint[width * height];
        var opaque = false;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var pixel = BinaryPrimitives.ReadUInt32LittleEndian(data[(header + y * stride + x * 4)..]); // BGRA: 0xAARRGGBB
                pixels[(height - 1 - y) * width + x] = pixel;
                opaque |= pixel >> 24 != 0;
            }
        var mask = header + stride * height;
        if (!opaque && mask + maskStride * height <= data.Length)
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var transparent = (data[mask + y * maskStride + x / 8] & (0x80 >> (x % 8))) != 0;
                    ref var pixel = ref pixels[(height - 1 - y) * width + x];
                    pixel = transparent ? 0 : pixel | 0xFF000000;
                }
        return (width, height, pixels);
    }

    // System-wide hotkeys: passive key grabs on the root window, whose events GDK's xevent signal shows before GDK handles them.
    // X counts Caps Lock and Num Lock as modifiers, so each combination is grabbed with and without them.
    private sealed record Grab(nint Host, int Id, uint Keycode, uint Modifiers);
    private static readonly List<Grab> grabs = [];
    private static readonly HashSet<uint> held = [];
    private static bool listening;
    private static ReadOnlySpan<uint> LockMasks => [0, 2, 16, 18]; // none, LockMask, Mod2Mask (Num Lock), both
    private const uint ModifierMask = 0x4D; // ShiftMask, ControlMask, Mod1Mask (Alt), Mod4Mask (Super)

    /// <summary>Grabs a hotkey (MOD_* modifiers and a virtual key, as <see cref="DesktopWindow.ParseHotKey"/> returns them) for
    /// a window; returns 0, or the Windows error code DesktopWindow reports.</summary>
    internal static int RegisterHotKey(nint host, int id, uint modifiers, uint key)
    {
        var display = GdkDisplay();
        if (display == 0) return 50; // ERROR_NOT_SUPPORTED: Wayland gives apps no key grabs.
        var xdisplay = gdk_x11_display_get_xdisplay(display);
        var keysym = GtkHost.Keyval(key);
        var keycode = keysym == 0 ? 0u : XKeysymToKeycode(xdisplay, keysym);
        if (keycode == 0) return 87; // ERROR_INVALID_PARAMETER: the keyboard map has no such key.
        var mask = ((modifiers & 1) != 0 ? 8u : 0) | ((modifiers & 2) != 0 ? 4u : 0) | ((modifiers & 4) != 0 ? 1u : 0) | ((modifiers & 8) != 0 ? 64u : 0);
        foreach (var grab in grabs) if (grab.Keycode == keycode && grab.Modifiers == mask) return 1409; // ERROR_HOTKEY_ALREADY_REGISTERED, as Windows says within one app too
        if (!listening) { Connect(display, "xevent", (delegate* unmanaged[Cdecl]<nint, nint, nint, int>)&XEvent, 0); listening = true; }
        var root = XDefaultRootWindow(xdisplay);
        gdk_x11_display_error_trap_push(display);
        foreach (var locks in LockMasks) XGrabKey(xdisplay, (int)keycode, mask | locks, root, 0, 1, 1); // GrabModeAsync
        var error = gdk_x11_display_error_trap_pop(display); // Waits for the server's answer.
        if (error != 0)
        {
            gdk_x11_display_error_trap_push(display); // Releases the variants that did succeed; never another client's.
            foreach (var locks in LockMasks) XUngrabKey(xdisplay, (int)keycode, mask | locks, root);
            gdk_x11_display_error_trap_pop(display);
            return error == 10 ? 1409 : 31; // BadAccess: another app holds the combination; else ERROR_GEN_FAILURE
        }
        grabs.Add(new(host, id, keycode, mask));
        return 0;
    }
    internal static void UnregisterHotKey(nint host, int id) => Ungrab(grab => grab.Host == host && grab.Id == id);
    /// <summary>Releases a closed window's hotkeys, as Windows does when a window is destroyed.</summary>
    internal static void UnregisterHotKeys(nint host) { if (grabs.Count > 0) Ungrab(grab => grab.Host == host); }
    private static void Ungrab(Predicate<Grab> match)
    {
        var display = GdkDisplay();
        if (display == 0) return;
        var xdisplay = gdk_x11_display_get_xdisplay(display);
        var root = XDefaultRootWindow(xdisplay);
        foreach (var grab in grabs.FindAll(match))
        {
            foreach (var locks in LockMasks) XUngrabKey(xdisplay, (int)grab.Keycode, grab.Modifiers | locks, root);
            grabs.Remove(grab);
        }
        XFlush(xdisplay);
    }
    // XKeyEvent (X11/Xlib.h, LP64): type at 0, window at 32, root at 40, state at 80, keycode at 84.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int XEvent(nint display, nint xevent, nint data)
    {
        var type = *(int*)xevent;
        if (type is not (2 or 3) || *(nuint*)(xevent + 32) != *(nuint*)(xevent + 40)) return 0; // KeyPress or KeyRelease on the root window
        var keycode = *(uint*)(xevent + 84);
        if (type == 3) return held.Remove(keycode) ? 1 : 0; // The release ends a press, whichever modifiers are still down.
        var state = *(uint*)(xevent + 80) & ModifierMask;
        foreach (var grab in grabs)
        {
            if (grab.Keycode != keycode || grab.Modifiers != state) continue;
            if (held.Add(keycode)) GtkHost.Raise(grab.Host, events => events.HotKey(grab.Id)); // Auto-repeat runs it once, as MOD_NOREPEAT.
            return 1;
        }
        return 0;
    }

    // From X11/Xlib.h: Display* is a pointer; Window, Atom and KeySym are XIDs (unsigned long); KeyCode is unsigned char.
    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)] private static partial nuint XInternAtom(nint display, string name, int onlyIfExists);
    [LibraryImport("libX11.so.6")] private static partial nint XGetAtomName(nint display, nuint atom);
    [LibraryImport("libX11.so.6")] private static partial int XGetWindowProperty(nint display, nuint window, nuint property, nint offset, nint length, int delete, nuint type, nuint* actualType, int* actualFormat, nuint* count, nuint* bytesAfter, nint* data);
    [LibraryImport("libX11.so.6")] private static partial int XChangeProperty(nint display, nuint window, nuint property, nuint type, int format, int mode, nint data, int count);
    [LibraryImport("libX11.so.6")] private static partial int XFree(nint data);
    [LibraryImport("libX11.so.6")] private static partial int XGetGeometry(nint display, nuint drawable, nuint* root, int* x, int* y, uint* width, uint* height, uint* border, uint* depth);
    [LibraryImport("libX11.so.6")] private static partial int XMoveWindow(nint display, nuint window, int x, int y);
    [LibraryImport("libX11.so.6")] private static partial int XSendEvent(nint display, nuint window, int propagate, nint mask, ClientMessage* message);
    [LibraryImport("libX11.so.6")] private static partial int XGrabKey(nint display, int keycode, uint modifiers, nuint window, int ownerEvents, int pointerMode, int keyboardMode);
    [LibraryImport("libX11.so.6")] private static partial int XUngrabKey(nint display, int keycode, uint modifiers, nuint window);
    [LibraryImport("libX11.so.6")] internal static partial int XFlush(nint display);
    [LibraryImport("libX11.so.6")] internal static partial byte XKeysymToKeycode(nint display, nuint keysym);
    [LibraryImport("libX11.so.6")] internal static partial nuint XDefaultRootWindow(nint display);
    [LibraryImport("libX11.so.6")] internal static partial int XTranslateCoordinates(nint display, nuint source, nuint destination, int x, int y, int* rootX, int* rootY, nuint* child);
}
