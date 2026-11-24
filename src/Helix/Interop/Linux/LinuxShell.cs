using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

/// <summary>Opening, showing and trashing files, URL schemes and start at sign-in, through GIO and freedesktop .desktop files.</summary>
internal static unsafe class LinuxShell
{
    internal static void OpenUri(string uri)
    {
        nint error = 0;
        if (g_app_info_launch_default_for_uri(uri, 0, &error) == 0) throw new InvalidOperationException($"Could not open {uri}: {TakeError(error)}");
    }
    /// <summary>A URL as it is, or a path as a file URI.</summary>
    internal static void Open(string target) => OpenUri(IsUri(target) ? target : FileUri(Path.GetFullPath(target)));
    /// <summary>Whether the target is a URL: a scheme (a letter, then letters, digits, +, - or .) and a colon, as in https://,
    /// mailto: and an app's own scheme:link, and no existing file or folder of that name.</summary>
    internal static bool IsUri(string target)
    {
        var colon = target.IndexOf(':');
        if (colon < 1 || !char.IsAsciiLetter(target[0])) return false;
        foreach (var c in target.AsSpan(1, colon - 1))
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.')) return false;
        return !File.Exists(target) && !Directory.Exists(target);
    }
    private static string FileUri(string path)
    {
        nint error = 0;
        var uri = g_filename_to_uri(path, null, &error);
        if (uri == 0) throw new ArgumentException($"{path} is not a valid path: {TakeError(error)}", nameof(path));
        return Take(uri);
    }
    /// <summary>The file manager with the item selected (org.freedesktop.FileManager1), else its folder.</summary>
    internal static void ShowInFolder(string path)
    {
        path = Path.GetFullPath(path);
        var reply = DBus.Call(DBus.SessionBus, "org.freedesktop.FileManager1", "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1", "ShowItems",
            DBus.Tuple(DBus.Strings([FileUri(path)]), DBus.String("")));
        if (reply != 0) { g_variant_unref(reply); return; }
        Open(Path.GetDirectoryName(path) ?? path);
    }
    internal static void MoveToTrash(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException($"{path} does not exist.", path);
        var file = g_file_new_for_path(path);
        nint error = 0;
        var trashed = g_file_trash(file, 0, &error) != 0;
        g_object_unref(file);
        if (!trashed) throw new IOException($"{path} could not be moved to the trash: {TakeError(error)}");
    }

    private static string DataHome => Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } data ? data
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
    private static string ConfigHome => Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config ? config
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
    private static string Executable => Environment.ProcessPath ?? throw new InvalidOperationException("The executable's path is unknown.");
    // Exec keys quote arguments with double quotes and escape ", `, $ and \ inside them.
    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$") + "\"";

    /// <summary>A hidden .desktop file per scheme that starts this executable with the link, made the default handler.</summary>
    internal static void RegisterProtocol(string scheme)
    {
        var id = AppIdentity.Resolve(null);
        var folder = Path.Combine(DataHome, "applications");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"{id}-{scheme}-handler.desktop");
        File.WriteAllText(file, $"[Desktop Entry]\nType=Application\nName={id}\nExec={Quote(Executable)} %u\nMimeType=x-scheme-handler/{scheme};\nNoDisplay=true\nTerminal=false\n");
        var info = g_desktop_app_info_new_from_filename(file);
        if (info == 0) throw new IOException($"{file} is not a valid .desktop file.");
        nint error = 0;
        var set = g_app_info_set_as_default_for_type(info, "x-scheme-handler/" + scheme, &error) != 0;
        g_object_unref(info);
        if (!set) throw new IOException($"Could not register {scheme}: links: {TakeError(error)}");
    }
    internal static void UnregisterProtocol(string scheme)
    {
        var file = Path.Combine(DataHome, "applications", $"{AppIdentity.Resolve(null)}-{scheme}-handler.desktop");
        if (File.Exists(file)) File.Delete(file);
        g_app_info_reset_type_associations("x-scheme-handler/" + scheme);
    }

    // Start at sign-in: an autostart .desktop file named after the executable, as the Run key is on Windows.
    private static string AutostartFile => Path.Combine(ConfigHome, "autostart", AppIdentity.Resolve(null) + ".desktop");
    internal static bool StartupEnabled
    {
        get
        {
            if (!File.Exists(AutostartFile)) return false;
            var text = File.ReadAllText(AutostartFile);
            return text.Contains("\nExec=" + Quote(Executable), StringComparison.Ordinal) && !text.Contains("\nHidden=true", StringComparison.Ordinal)
                && !text.Contains("\nX-GNOME-Autostart-enabled=false", StringComparison.Ordinal);
        }
    }
    internal static void EnableStartup(string? arguments, bool keepArguments)
    {
        if (keepArguments && File.Exists(AutostartFile))
        {
            var exec = File.ReadAllLines(AutostartFile).FirstOrDefault(line => line.StartsWith("Exec=" + Quote(Executable), StringComparison.Ordinal));
            if (exec is not null) arguments = exec[("Exec=" + Quote(Executable)).Length..].Trim();
        }
        Directory.CreateDirectory(Path.GetDirectoryName(AutostartFile)!);
        var line = Quote(Executable) + (string.IsNullOrWhiteSpace(arguments) ? "" : " " + arguments);
        File.WriteAllText(AutostartFile, $"[Desktop Entry]\nType=Application\nName={AppIdentity.Resolve(null)}\nExec={line}\nX-GNOME-Autostart-enabled=true\nTerminal=false\n");
    }
    internal static void DisableStartup() { if (File.Exists(AutostartFile)) File.Delete(AutostartFile); }

    /// <summary>The socket of the first instance of an app, in the user's runtime folder.</summary>
    internal static string InstanceSocket(string id) => Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime ? runtime : Path.GetTempPath(),
        "helix-" + id + ".sock");
    /// <summary>Sends a later launch's arguments to the first instance; false when none listens.</summary>
    internal static bool Forward(string id, string[] args)
    {
        using var socket = GioSocket.ConnectUnix(InstanceSocket(id));
        return socket is not null && socket.Write(Encoding.UTF8.GetBytes(string.Join('\0', args) + "\0\0"));
    }
}

/// <summary>The first instance's end of <see cref="LinuxShell.Forward"/>: accepts launches and raises them on the window's UI thread.</summary>
internal sealed unsafe class SingleInstanceListener : IDisposable
{
    private readonly nint listener, cancellable;
    private readonly string path;
    private readonly nint window;
    private static readonly Queue<(nint Window, string[] Args)> received = [];
    private SingleInstanceListener(nint listener, string path, nint window)
    {
        this.listener = listener; this.path = path; this.window = window;
        cancellable = g_cancellable_new();
    }

    internal static SingleInstanceListener? Start(string id, nint window)
    {
        var path = LinuxShell.InstanceSocket(id);
        if (File.Exists(path) && !LinuxShell.Forward(id, [])) File.Delete(path); // Left by an instance that crashed.
        var listener = GioSocket.ListenUnix(path);
        if (listener == 0) return null;
        var instance = new SingleInstanceListener(listener, path, window);
        new Thread(instance.Accept) { IsBackground = true, Name = "Helix single instance" }.Start();
        return instance;
    }
    private void Accept()
    {
        Span<byte> chunk = stackalloc byte[4096];
        while (GioSocket.Accept(listener, cancellable) is { } client)
        {
            using (client)
            {
                using var buffer = new MemoryStream();
                for (int read; (read = client.Read(chunk)) > 0;) buffer.Write(chunk[..read]);
                var text = Encoding.UTF8.GetString(buffer.ToArray());
                if (!text.EndsWith("\0\0", StringComparison.Ordinal) || text.Length == 2) continue; // Incomplete, or a liveness probe.
                lock (received) received.Enqueue((window, text[..^2].Split('\0')));
                g_idle_add((nint)(delegate* unmanaged[Cdecl]<nint, int>)&Deliver, 0);
            }
        }
        GioSocket.Release(listener, cancellable);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Deliver(nint data)
    {
        while (true)
        {
            (nint Window, string[] Args) item;
            lock (received) { if (received.Count == 0) return 0; item = received.Dequeue(); }
            GtkHost.Forwarded(item.Window, item.Args);
        }
    }
    public void Dispose()
    {
        GioSocket.Stop(cancellable);
        try { File.Delete(path); } catch (IOException) { }
    }
}
