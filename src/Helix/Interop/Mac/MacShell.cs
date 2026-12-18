using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using static Helix.Interop.Mac.ObjC;

namespace Helix.Interop.Mac;

/// <summary>Opening, showing and trashing files through NSWorkspace and NSFileManager; URL schemes through a small handler
/// app that LaunchServices knows; start at sign-in through a launch agent; and single-instance forwarding through a
/// CoreFoundation message port.</summary>
internal static unsafe partial class MacShell
{
    private static nint Workspace => Send(Class("NSWorkspace"), "sharedWorkspace");

    /// <summary>Opens a URL in its default application; false when nothing opens it.</summary>
    internal static bool OpenUrl(string uri)
    {
        LoadFrameworks();
        var pool = objc_autoreleasePoolPush();
        try { return Url(uri) is not 0 and var url && Bool(Workspace, "openURL:", url); }
        finally { objc_autoreleasePoolPop(pool); }
    }
    internal static void Open(string target)
    {
        LoadFrameworks();
        var pool = objc_autoreleasePoolPush();
        try
        {
            var url = IsUri(target) ? Url(target) : FileUrl(Path.GetFullPath(target));
            if (url == 0 || !Bool(Workspace, "openURL:", url)) throw new InvalidOperationException($"Could not open {target}.");
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    /// <summary>Whether the target is a URL: a scheme and a colon, and no existing file or folder of that name.</summary>
    private static bool IsUri(string target)
    {
        var colon = target.IndexOf(':');
        if (colon < 1 || !char.IsAsciiLetter(target[0])) return false;
        foreach (var c in target.AsSpan(1, colon - 1))
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.')) return false;
        return !File.Exists(target) && !Directory.Exists(target);
    }
    internal static void ShowInFolder(string path)
    {
        LoadFrameworks();
        var pool = objc_autoreleasePoolPush();
        Send(Workspace, "activateFileViewerSelectingURLs:", Array([FileUrl(Path.GetFullPath(path))]));
        objc_autoreleasePoolPop(pool);
    }
    internal static void MoveToTrash(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException($"{path} does not exist.", path);
        LoadFrameworks();
        var pool = objc_autoreleasePoolPush();
        try
        {
            nint error = 0;
            var manager = Send(Class("NSFileManager"), "defaultManager");
            if ((byte)Send(manager, "trashItemAtURL:resultingItemURL:error:", FileUrl(path), 0, (nint)(&error)) == 0)
                throw new IOException($"{path} could not be moved to the trash: {ErrorText(error)}");
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    private static string Executable => Environment.ProcessPath ?? throw new InvalidOperationException("The executable's path is unknown.");
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // URL schemes belong to app bundles on macOS, and LaunchServices hands the link to the app as an Apple event, not an argument.
    // For an executable outside a bundle, Helix writes a tiny AppleScript applet that declares the scheme and starts the
    // executable with the link, as the Windows registration does; SingleInstance then forwards it to a running instance.
    private static string HandlerApp(string scheme) => Path.Combine(Home, "Applications", "Helix Handlers", $"{AppIdentity.Resolve(null)} {scheme}.app");
    private const string LsRegister = "/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister";
    [LibraryImport("/System/Library/Frameworks/CoreServices.framework/CoreServices")] private static partial int LSSetDefaultHandlerForURLScheme(nint scheme, nint bundleId);
    internal static void RegisterProtocol(string scheme)
    {
        var app = HandlerApp(scheme);
        var id = "local.helix." + new string(global::System.Array.ConvertAll((AppIdentity.Resolve(null) + "." + scheme).ToCharArray(), c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '-'));
        if (Directory.Exists(app)) Directory.Delete(app, recursive: true);
        Directory.CreateDirectory(Path.GetDirectoryName(app)!);
        static string AppleScript(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        Run("/usr/bin/osacompile", "-o", app, "-e", "on open location u",
            "-e", $"do shell script quoted form of {AppleScript(Executable)} & \" \" & quoted form of u & \" > /dev/null 2>&1 &\"", "-e", "end open location");
        var plist = Path.Combine(app, "Contents", "Info.plist");
        foreach (var command in (ReadOnlySpan<string>)[$"Set :CFBundleIdentifier {id}", "Add :LSUIElement bool true", "Add :CFBundleURLTypes array",
            "Add :CFBundleURLTypes:0 dict", $"Add :CFBundleURLTypes:0:CFBundleURLName string {id}", "Add :CFBundleURLTypes:0:CFBundleURLSchemes array",
            $"Add :CFBundleURLTypes:0:CFBundleURLSchemes:0 string {scheme}"])
            Run("/usr/libexec/PlistBuddy", "-c", command, plist);
        Run("/usr/bin/codesign", "--force", "--sign", "-", app); // Apple silicon runs only signed code; the edit broke the applet's signature.
        Run(LsRegister, "-f", app);
        LoadFrameworks();
        var pool = objc_autoreleasePoolPush();
        try
        {
            var status = LSSetDefaultHandlerForURLScheme(Str(scheme), Str(id));
            if (status != 0) throw new IOException($"Could not register {scheme}: links (LaunchServices error {status}).");
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    internal static void UnregisterProtocol(string scheme)
    {
        var app = HandlerApp(scheme);
        if (!Directory.Exists(app)) return;
        try { Run(LsRegister, "-u", app); } catch (IOException) { }
        Directory.Delete(app, recursive: true);
    }
    private static void Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException($"Could not start {program}.");
        var error = process.StandardError.ReadToEnd();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException($"{Path.GetFileName(program)} failed: {error.Trim()}");
    }

    // Start at sign-in: a launch agent named after the executable, which launchd starts when the user logs in.
    private static string Agent => Path.Combine(Home, "Library", "LaunchAgents", "local.helix." + AppIdentity.Resolve(null) + ".plist");
    private static string Xml(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    private static string ShellQuote(string text) => "'" + text.Replace("'", "'\\''") + "'";
    internal static bool StartupEnabled => File.Exists(Agent) && File.ReadAllText(Agent).Contains("<string>exec " + Xml(ShellQuote(Executable)), StringComparison.Ordinal);
    internal static void EnableStartup(string? arguments, bool keepArguments)
    {
        if (keepArguments && File.Exists(Agent))
        {
            var text = File.ReadAllText(Agent);
            var start = text.IndexOf("<key>HelixArguments</key>", StringComparison.Ordinal);
            if (start >= 0 && text.IndexOf("<string>", start, StringComparison.Ordinal) is var open and >= 0 && text.IndexOf("</string>", open, StringComparison.Ordinal) is var close and >= 0)
                arguments = text[(open + 8)..close].Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
        }
        var command = "exec " + ShellQuote(Executable) + (string.IsNullOrWhiteSpace(arguments) ? "" : " " + arguments);
        Directory.CreateDirectory(Path.GetDirectoryName(Agent)!);
        File.WriteAllText(Agent, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>Label</key><string>{Xml(Path.GetFileNameWithoutExtension(Agent))}</string>
              <key>ProgramArguments</key><array><string>/bin/sh</string><string>-c</string><string>{Xml(command)}</string></array>
              <key>HelixArguments</key><string>{Xml(arguments ?? "")}</string>
              <key>RunAtLoad</key><true/>
              <key>LimitLoadToSessionType</key><string>Aqua</string>
            </dict>
            </plist>

            """);
    }
    internal static void DisableStartup() { if (File.Exists(Agent)) File.Delete(Agent); }

    // Single instance: the first instance listens on a local message port named after the app; later launches send it their
    // arguments, which arrive on the main run loop.
    [StructLayout(LayoutKind.Sequential)] private struct PortContext { internal nint Version, Info, Retain, Release, Description; }
    [LibraryImport(ObjC.CoreFoundation)] private static partial nint CFMessagePortCreateLocal(nint allocator, nint name, delegate* unmanaged<nint, int, nint, nint, nint> callout, PortContext* context, byte* shouldFree);
    [LibraryImport(ObjC.CoreFoundation)] private static partial nint CFMessagePortCreateRemote(nint allocator, nint name);
    [LibraryImport(ObjC.CoreFoundation)] private static partial nint CFMessagePortCreateRunLoopSource(nint allocator, nint port, nint order);
    [LibraryImport(ObjC.CoreFoundation)] private static partial int CFMessagePortSendRequest(nint port, int id, nint data, double sendTimeout, double receiveTimeout, nint replyMode, nint* reply);
    [LibraryImport(ObjC.CoreFoundation)] private static partial void CFMessagePortInvalidate(nint port);
    [LibraryImport(ObjC.CoreFoundation)] private static partial void CFRunLoopRemoveSource(nint loop, nint source, nint mode);
    [LibraryImport(ObjC.CoreFoundation)] private static partial nint CFDataCreate(nint allocator, byte* bytes, nint length);
    [LibraryImport(ObjC.CoreFoundation)] private static partial byte* CFDataGetBytePtr(nint data);
    [LibraryImport(ObjC.CoreFoundation)] private static partial nint CFDataGetLength(nint data);
    private static string PortName(string id) => "local.helix.instance." + id;

    internal static bool Forward(string id, string[] args)
    {
        LoadFrameworks();
        var pool = objc_autoreleasePoolPush();
        try
        {
            var port = CFMessagePortCreateRemote(0, Str(PortName(id)));
            if (port == 0) return false;
            var bytes = Encoding.UTF8.GetBytes(string.Join('\0', args));
            nint data;
            fixed (byte* b = bytes) data = CFDataCreate(0, b, bytes.Length);
            var status = CFMessagePortSendRequest(port, 1, data, 5, 0, 0, null);
            MacDesktop.CFRelease(data);
            CFMessagePortInvalidate(port);
            MacDesktop.CFRelease(port);
            return status == 0;
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    internal static InstanceListener? Listen(string id)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var context = default(PortContext);
            byte shouldFree;
            var port = CFMessagePortCreateLocal(0, Str(PortName(id)), &Received, &context, &shouldFree);
            if (port == 0) return null; // Another process holds the name.
            var source = CFMessagePortCreateRunLoopSource(0, port, 0);
            var modes = Constant(ObjC.CoreFoundation, "kCFRunLoopCommonModes");
            MacDesktop.CFRunLoopAddSource(MacDesktop.CFRunLoopGetMain(), source, modes);
            return new InstanceListener(port, source, modes);
        }
        finally { objc_autoreleasePoolPop(pool); }
    }
    [UnmanagedCallersOnly]
    private static nint Received(nint port, int id, nint data, nint info)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var length = data == 0 ? 0 : (int)CFDataGetLength(data);
            var text = length == 0 ? "" : Encoding.UTF8.GetString(CFDataGetBytePtr(data), length);
            var args = text.Length == 0 ? [] : text.Split('\0');
            CocoaHost.Later(() => CocoaHost.Forwarded(args)); // After the reply, so the sender is not kept waiting by the app.
        }
        catch { }
        finally { objc_autoreleasePoolPop(pool); }
        return 0;
    }
    internal sealed class InstanceListener(nint port, nint source, nint modes) : IDisposable
    {
        public void Dispose()
        {
            if (port == 0) return;
            CFRunLoopRemoveSource(MacDesktop.CFRunLoopGetMain(), source, modes);
            CFMessagePortInvalidate(port);
            MacDesktop.CFRelease(source);
            MacDesktop.CFRelease(port);
            port = 0;
        }
    }
}
