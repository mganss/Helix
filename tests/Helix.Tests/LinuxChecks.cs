using Helix;
using Helix.Interop.Linux;

// The Linux host's pure parts, checked on every platform: the automation handshake, shortcuts as GTK accelerators and keys.
internal static class LinuxChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(Convert.ToHexString(LinuxAutomation.Sha1("abc"u8.ToArray())) == "A9993E364706816ABA3E25717850C26C9CD0D89D"
            && Convert.ToHexString(LinuxAutomation.Sha1([])) == "DA39A3EE5E6B4B0D3255BFEF95601890AFD80709",
            "SHA-1 must match the RFC 3174 test vectors.");
        check(Convert.ToBase64String(LinuxAutomation.Sha1(System.Text.Encoding.ASCII.GetBytes("dGhlIHNhbXBsZSBub25jZQ==258EAFA5-E914-47DA-95CA-C5AB0DC85B11")))
            == "s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", "The WebSocket accept key must match RFC 6455's example.");
        check(GtkHost.Accelerator("ctrl+shift+s") == "<Control><Shift>s" && GtkHost.Accelerator("alt+F4") == "<Alt>F4"
            && GtkHost.Accelerator("ctrl+pagedown") == "<Control>Page_Down" && GtkHost.Accelerator("meta+1") == "<Super>1",
            "Menu shortcuts must become GTK accelerators.");
        check(GtkHost.VirtualKey('s') == 'S' && GtkHost.VirtualKey('S') == 'S' && GtkHost.VirtualKey('7') == '7'
            && GtkHost.VirtualKey(Gtk.GDK_KEY_F12) == 123 && GtkHost.VirtualKey(Gtk.GDK_KEY_Return) == 13 && GtkHost.VirtualKey(Gtk.GDK_KEY_Page_Down) == 34,
            "GDK key values must map to the virtual keys shortcuts are parsed into.");
        check(GtkHost.Modifiers(Gtk.GDK_CONTROL_MASK | Gtk.GDK_SHIFT_MASK) == 6 && GtkHost.Modifiers(Gtk.GDK_ALT_MASK) == 1 && GtkHost.Modifiers(Gtk.GDK_SUPER_MASK) == 8,
            "GDK modifier masks must map to the shortcut modifiers.");
        var (modifiers, key) = DesktopWindow.ParseHotKey("ctrl+shift+s");
        check(GtkHost.Modifiers(Gtk.GDK_CONTROL_MASK | Gtk.GDK_SHIFT_MASK) == (modifiers & 0xF) && GtkHost.VirtualKey('s') == key,
            "A key press matches the menu shortcut it was written as.");
        var regions = GtkHost.AppRegions("/* bar */ .titlebar { height: 2rem; app-region: drag; -webkit-app-region: drag }\n.titlebar button, .tabs{app-region:no-drag}"
            + " @media (x) { .y { color: red } } .z { app-region: none } .w { content: 'app-region' }");
        check(regions.SequenceEqual([(".titlebar", "drag"), (".titlebar", "drag"), (".titlebar button, .tabs", "no-drag")]),
            "Drag regions must be read from style sheet text: " + string.Join("; ", regions));
        check(AppIdentity.SafeName("a:b/c\\d*e?f\"g<h>i|j\u0001") == "a_b_c_d_e_f_g_h_i_j_", "App names must lose the characters Windows refuses, on every platform.");
        // Before GTK starts, the window system GDK will choose: GDK_BACKEND, else Wayland where its socket exists.
        var (savedBackend, savedDisplay, savedRuntime) = (Environment.GetEnvironmentVariable("GDK_BACKEND"), Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"), Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"));
        var runtime = Directory.CreateTempSubdirectory("helix-runtime").FullName;
        try
        {
            File.WriteAllText(Path.Combine(runtime, "wayland-test"), "");
            Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", runtime);
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", "wayland-test");
            Environment.SetEnvironmentVariable("GDK_BACKEND", "x11,wayland");
            var forced = LinuxDesktop.WindowSystem();
            Environment.SetEnvironmentVariable("GDK_BACKEND", null);
            var socket = LinuxDesktop.WindowSystem();
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", "wayland-missing");
            var none = LinuxDesktop.WindowSystem();
            check(forced == WindowSystem.X11 && socket == WindowSystem.Wayland && none == WindowSystem.X11,
                $"The window system before GTK starts must follow GDK_BACKEND, then the Wayland socket: {forced}, {socket}, {none}");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GDK_BACKEND", savedBackend);
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", savedDisplay);
            Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", savedRuntime);
            Directory.Delete(runtime, recursive: true);
        }
        check(LinuxShell.IsUri("helix-showcase:hello") && LinuxShell.IsUri("https://example.com") && LinuxShell.IsUri("mailto:a@b.c")
            && !LinuxShell.IsUri("/tmp/a:b.txt") && !LinuxShell.IsUri("notes.txt") && !LinuxShell.IsUri(":x") && !LinuxShell.IsUri("a b:c"),
            "Shell.Open must tell links, own schemes included, from paths.");
        check(GtkHost.Quote("/home/a \"b\"\\c\nd ✓") == "\"/home/a \\\"b\\\"\\\\c\\u000ad ✓\"", "Paths must become JSON strings: " + GtkHost.Quote("/home/a \"b\"\\c\nd ✓"));
        uint[] keys = ['A', 'Z', '0', '9', 13, 27, 9, 8, 46, 45, 32, 38, 40, 37, 39, 36, 35, 33, 34, 112, 123, 135];
        check(keys.All(k => GtkHost.VirtualKey(GtkHost.Keyval(k)) == k) && GtkHost.Keyval('K') == 'k' && GtkHost.Keyval(500) == 0,
            "Hotkeys' virtual keys must map to X keysyms and back.");
        // A 2x1 32-bit .ico image with an empty alpha channel: its AND mask makes the second pixel transparent.
        var ico = new byte[6 + 16 + 40 + 8 + 8];
        ico[2] = 1; ico[4] = 1; ico[6] = 2; ico[7] = 1; // ICONDIR (type 1, one image), then the entry: 2 by 1 pixels
        BitConverter.TryWriteBytes(ico.AsSpan(6 + 8), 56); BitConverter.TryWriteBytes(ico.AsSpan(6 + 12), 22);
        BitConverter.TryWriteBytes(ico.AsSpan(22), 40); BitConverter.TryWriteBytes(ico.AsSpan(26), 2); BitConverter.TryWriteBytes(ico.AsSpan(30), 2);
        BitConverter.TryWriteBytes(ico.AsSpan(34), (short)1); BitConverter.TryWriteBytes(ico.AsSpan(36), (short)32);
        BitConverter.TryWriteBytes(ico.AsSpan(62), 0x00102030u); BitConverter.TryWriteBytes(ico.AsSpan(66), 0x00405060u);
        ico[70] = 0x40; // mask row: the second pixel is transparent
        var images = X11.ReadIcon(ico);
        check(images is [(2, 1, [0xFF102030u, 0u])], "A 32-bit .ico image must read as straight ARGB, its AND mask applied: "
            + string.Join(";", images.Select(i => $"{i.Width}x{i.Height} {string.Join(",", i.Pixels.Select(p => p.ToString("X8")))}")));
    }
}
