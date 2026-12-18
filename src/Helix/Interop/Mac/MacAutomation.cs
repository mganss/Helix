using System.Runtime.InteropServices;
using System.Text;
using static Helix.Interop.Mac.ObjC;

namespace Helix.Interop.Mac;

/// <summary>The part of the Chrome DevTools Protocol that helix-probe and the window tests use, for a WKWebView page, on
/// <see cref="WindowOptions.RemoteDebuggingPort"/>, as <see cref="Linux.LinuxAutomation"/> serves it on Linux. Input is real
/// AppKit events sent to the window, which the web view handles as the user's. Like WebView2's port, any local process can
/// then control the page.</summary>
internal sealed unsafe partial class MacAutomation : IDisposable
{
    internal const string PageScript = Linux.LinuxAutomation.PageScript;
    private readonly int port;
    private readonly CocoaHost host;
    private int listener;
    private volatile int client = -1;
    private static readonly Queue<(MacAutomation Owner, int Id, string Method, JsonValue Parameters)> commands = [];

    [LibraryImport("libc")] private static partial int socket(int domain, int type, int protocol);
    [LibraryImport("libc")] private static partial int setsockopt(int socket, int level, int name, int* value, uint length);
    [LibraryImport("libc")] private static partial int bind(int socket, byte* address, uint length);
    [LibraryImport("libc")] private static partial int listen(int socket, int backlog);
    [LibraryImport("libc")] private static partial int accept(int socket, byte* address, uint* length);
    [LibraryImport("libc")] private static partial nint read(int socket, byte* buffer, nint length);
    [LibraryImport("libc")] private static partial nint write(int socket, byte* buffer, nint length);
    [LibraryImport("libc")] private static partial int close(int socket);
    [LibraryImport("libc")] private static partial int shutdown(int socket, int how);

    private MacAutomation(int listener, int port, CocoaHost host)
    {
        this.listener = listener; this.port = port; this.host = host;
        new Thread(Accept) { IsBackground = true, Name = "Helix automation" }.Start();
    }
    internal static MacAutomation? Start(int port, CocoaHost host)
    {
        var fd = socket(2, 1, 0); // AF_INET, SOCK_STREAM
        if (fd < 0) return null;
        var one = 1;
        setsockopt(fd, 0xFFFF, 4, &one, 4); // SOL_SOCKET, SO_REUSEADDR
        // struct sockaddr_in on macOS: length, family, port (big-endian), address 127.0.0.1, padding.
        var address = stackalloc byte[16];
        new Span<byte>(address, 16).Clear();
        address[0] = 16; address[1] = 2; address[2] = (byte)(port >> 8); address[3] = (byte)port;
        address[4] = 127; address[7] = 1;
        if (bind(fd, address, 16) != 0 || listen(fd, 8) != 0) { close(fd); return null; }
        return new MacAutomation(fd, port, host);
    }

    private void Accept()
    {
        while (listener >= 0)
        {
            var fd = accept(listener, null, null);
            if (fd < 0) return;
            new Thread(() => Serve(fd)) { IsBackground = true, Name = "Helix automation client" }.Start();
        }
    }
    private static bool ReadExactly(int fd, Span<byte> buffer)
    {
        fixed (byte* data = buffer)
            for (var done = 0; done < buffer.Length;)
            {
                var n = read(fd, data + done, buffer.Length - done);
                if (n <= 0) return false;
                done += (int)n;
            }
        return true;
    }
    private static void Write(int fd, ReadOnlySpan<byte> bytes)
    {
        fixed (byte* data = bytes)
            for (nint done = 0, n; done < bytes.Length; done += n)
                if ((n = write(fd, data + done, bytes.Length - done)) <= 0) return;
    }
    // HTTP for the target list, then a WebSocket (RFC 6455) for commands.
    private void Serve(int fd)
    {
        try
        {
            var request = new List<byte>();
            Span<byte> one = stackalloc byte[1];
            while (request.Count < 16384 && ReadExactly(fd, one))
            {
                request.Add(one[0]);
                if (request.Count >= 4 && request[^4] == '\r' && request[^3] == '\n' && request[^2] == '\r' && request[^1] == '\n') break;
            }
            var text = Encoding.ASCII.GetString(request.ToArray());
            var path = text.Split(' ', 3) is { Length: > 1 } parts ? parts[1] : "/";
            string? key = null;
            foreach (var line in text.Split("\r\n"))
                if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase)) key = line[18..].Trim();
            if (key is null)
            {
                var body = Encoding.UTF8.GetBytes(path.StartsWith("/json", StringComparison.Ordinal)
                    ? $"[{{\"id\":\"helix\",\"type\":\"page\",\"title\":\"Helix\",\"url\":\"{CocoaHost.DocumentUrl}\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:{port}/devtools/page/helix\"}}]"
                    : "{}");
                Write(fd, Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                Write(fd, body);
                return;
            }
            var accept = Convert.ToBase64String(Linux.LinuxAutomation.Sha1(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            Write(fd, Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"));
            client = fd;
            Receive(fd);
            if (client == fd) client = -1;
        }
        finally { close(fd); }
    }
    private void Receive(int fd)
    {
        using var message = new MemoryStream();
        Span<byte> header = stackalloc byte[14];
        Span<byte> mask = stackalloc byte[4];
        while (ReadExactly(fd, header[..2]))
        {
            var opcode = header[0] & 0xF;
            var final = (header[0] & 0x80) != 0;
            var masked = (header[1] & 0x80) != 0;
            ulong length = (ulong)(header[1] & 0x7F);
            if (length == 126) { if (!ReadExactly(fd, header[..2])) return; length = global::System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(header); }
            else if (length == 127) { if (!ReadExactly(fd, header[..8])) return; length = global::System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(header); }
            if (length > 64 * 1024 * 1024) return;
            if (masked && !ReadExactly(fd, mask)) return;
            var payload = new byte[length];
            if (!ReadExactly(fd, payload)) return;
            if (masked) for (var i = 0; i < payload.Length; i++) payload[i] ^= mask[i & 3];
            switch (opcode)
            {
                case 0x8: Write(fd, [0x88, 0]); return;
                case 0x9: Frame(fd, 0xA, payload); continue;
                case 0x0 or 0x1: message.Write(payload); break;
                default: continue;
            }
            if (!final) continue;
            var root = JsonValue.Parse(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
            message.SetLength(0);
            lock (commands) commands.Enqueue((this, root.Get("id").GetInt32(), root.Get("method").GetString() ?? "", root["params"] ?? JsonValue.Null));
            dispatch_async_f(MainQueue, 0, &RunCommands);
        }
    }
    private static readonly Lock writing = new();
    private static void Frame(int fd, byte opcode, ReadOnlySpan<byte> payload)
    {
        var header = payload.Length < 126 ? 2 : payload.Length < 65536 ? 4 : 10;
        var frame = new byte[header + payload.Length];
        frame[0] = (byte)(0x80 | opcode);
        if (header == 2) frame[1] = (byte)payload.Length;
        else if (header == 4) { frame[1] = 126; global::System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2), (ushort)payload.Length); }
        else { frame[1] = 127; global::System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(frame.AsSpan(2), (ulong)payload.Length); }
        payload.CopyTo(frame.AsSpan(header));
        lock (writing) Write(fd, frame);
    }

    // Commands run on the main thread, in order.
    [UnmanagedCallersOnly]
    private static void RunCommands(nint data)
    {
        while (true)
        {
            (MacAutomation Owner, int Id, string Method, JsonValue Parameters) command;
            lock (commands) { if (commands.Count == 0) return; command = commands.Dequeue(); }
            var pool = objc_autoreleasePoolPush();
            try { command.Owner.Run(command.Id, command.Method, command.Parameters); }
            catch (Exception e) { command.Owner.Error(command.Id, e.Message); }
            finally { objc_autoreleasePoolPop(pool); }
        }
    }
    private void Run(int id, string method, JsonValue parameters)
    {
        if (host.View == 0) { Error(id, "The window is closed."); return; }
        switch (method)
        {
            case "Runtime.enable" or "Page.enable" or "Runtime.disable" or "Page.disable": Reply(id, "{}"); break;
            case "Runtime.evaluate": Evaluate(id, parameters.Get("expression").GetString() ?? ""); break;
            case "Input.insertText":
                host.CallFunction("document.execCommand('insertText', false, " + JsonValue.Quote(parameters.Get("text").GetString() ?? "") + "); return null;",
                    (_, error) => { if (error is null) Reply(id, "{}"); else Error(id, error); });
                break;
            case "Input.dispatchKeyEvent": Key(id, parameters); break;
            case "Input.dispatchMouseEvent": Mouse(id, parameters); break;
            case "Page.captureScreenshot": Screenshot(id); break;
            default: Error(id, $"'{method}' wasn't found"); break;
        }
    }
    // Runtime.evaluate: the expression becomes the function's result, and a promise is awaited, as with awaitPromise. Host
    // functions are not subject to the page's Content Security Policy, which would refuse eval.
    private void Evaluate(int id, string expression) => host.CallFunction("return (\n" + expression + "\n);", (json, error) =>
    {
        if (error is not null)
        {
            var text = JsonValue.Quote(error);
            Reply(id, $"{{\"result\":{{\"type\":\"object\",\"subtype\":\"error\"}},\"exceptionDetails\":{{\"text\":{text},\"exception\":{{\"description\":{text}}}}}}}");
            return;
        }
        if (json is null or "undefined") { Reply(id, "{\"result\":{\"type\":\"undefined\"}}"); return; }
        var type = json.StartsWith('{') || json.StartsWith('[') || json == "null" ? "object" : json.StartsWith('"') ? "string" : json is "true" or "false" ? "boolean" : "number";
        Reply(id, "{\"result\":{\"type\":\"" + type + "\",\"value\":" + json + "}}");
    });

    private void Screenshot(int id)
    {
        var block = Block((nint)(delegate* unmanaged<nint, nint, nint, void>)&Snapshotted, Tuple.Create(this, id), "v@?@@");
        Send(host.View, "takeSnapshotWithConfiguration:completionHandler:", 0, block);
        ReleaseBlock(block);
    }
    [UnmanagedCallersOnly]
    private static void Snapshotted(nint block, nint image, nint error)
    {
        var (owner, id) = BlockState<Tuple<MacAutomation, int>>(block);
        var pool = objc_autoreleasePoolPush();
        try
        {
            if (image == 0) { owner.Error(id, ErrorText(error)); return; }
            var bitmap = Send(Class("NSBitmapImageRep"), "imageRepWithData:", Send(image, "TIFFRepresentation"));
            var png = Send(bitmap, "representationUsingType:properties:", 4, Send(Class("NSDictionary"), "dictionary")); // NSBitmapImageFileTypePNG
            owner.Reply(id, "{\"data\":\"" + Convert.ToBase64String(Bytes(png)) + "\"}");
        }
        catch (Exception e) { owner.Error(id, e.Message); }
        finally { objc_autoreleasePoolPop(pool); }
    }

    // Input: AppKit events sent through the application, as the window server's would be.
    private bool leftDown, rightDown, queued;
    // The protocol's Ctrl is ⌘ and its Meta ⌃, as ctrl and meta are in Helix's menus, hotkeys and key filters, so a script's
    // ctrl+k reaches the same shortcut as on Windows and Linux.
    private static nint Flags(int modifiers) => ((modifiers & 1) != 0 ? MacKeys.Option : 0) | ((modifiers & 2) != 0 ? MacKeys.Command : 0)
        | ((modifiers & 4) != 0 ? MacKeys.Control : 0) | ((modifiers & 8) != 0 ? MacKeys.Shift : 0);
    private void Mouse(int id, JsonValue p)
    {
        var type = p.Get("type").GetString();
        double x = p.Get("x").GetDouble(), y = p.Get("y").GetDouble();
        var button = p["button"] is { } b ? b.GetString() : "none";
        var clicks = p["clickCount"]?.GetInt32() ?? 1;
        var flags = Flags(p["modifiers"]?.GetInt32() ?? 0);
        var view = host.View;
        // Page coordinates are CSS pixels in the web view; the event wants the window's, whose origin is the bottom left.
        var bounds = Rect(view, "bounds");
        var local = new CGPoint { X = x * host.ZoomFactor, Y = Bool(view, "isFlipped") ? y * host.ZoomFactor : bounds.Height - y * host.ZoomFactor };
        var location = Point(view, "convertPoint:toView:", local, 0);
        nint kind;
        switch (type)
        {
            case "mousePressed":
                kind = button == "right" ? 3 : button == "middle" ? 25 : 1;
                if (button == "right") rightDown = true; else if (button == "left") leftDown = true;
                break;
            case "mouseReleased":
                kind = button == "right" ? 4 : button == "middle" ? 26 : 2;
                if (button == "right") rightDown = false; else if (button == "left") leftDown = false;
                break;
            default: kind = leftDown ? 6 : rightDown ? 7 : 5; break; // dragged or moved
        }
        var e = ((delegate* unmanaged<nint, nint, nint, CGPoint, nint, double, nint, nint, nint, nint, float, nint>)MsgSend)(Class("NSEvent"),
            Sel("mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:"),
            kind, location, flags, Uptime(), Send(host.Window, "windowNumber"), 0, 0, kind is 5 or 6 or 7 ? 0 : clicks, kind is 1 or 3 or 6 or 7 or 25 ? 1f : 0f);
        if (kind is 1 or 3) Send(host.Window, "makeKeyAndOrderFront:", 0);
        // A press on a native control outside the page, such as the window buttons, starts AppKit's tracking loop, which
        // waits for the release in the event queue: both go through the queue then.
        if (kind is 1 or 3 or 25)
        {
            var frame = Send(Send(host.Window, "contentView"), "superview");
            var hit = frame == 0 ? 0 : Send(frame, "hitTest:", location);
            queued = hit != 0 && !Bool(hit, "isDescendantOf:", view);
        }
        var app = Send(Class("NSApplication"), "sharedApplication");
        if (queued) Send(app, "postEvent:atStart:", e, 0); else Send(app, "sendEvent:", e);
        if (kind is 2 or 4 or 26) queued = false;
        Settle(id);
    }
    private static double Uptime() => Double(Send(Class("NSProcessInfo"), "processInfo"), "systemUptime");
    private void Key(int id, JsonValue p)
    {
        var type = p.Get("type").GetString();
        if (type == "char") { Reply(id, "{}"); return; }
        var key = p["key"]?.GetString() ?? "";
        var flags = Flags(p["modifiers"]?.GetInt32() ?? 0);
        var (code, characters) = Keystroke(key);
        var text = p["text"]?.GetString() is { Length: > 0 } typed && type != "keyUp" ? typed : characters;
        if (text == "\r\n") text = "\r";
        var down = type is "keyDown" or "rawKeyDown";
        var e = ((delegate* unmanaged<nint, nint, nint, CGPoint, nint, double, nint, nint, nint, nint, byte, ushort, nint>)MsgSend)(Class("NSEvent"),
            Sel("keyEventWithType:location:modifierFlags:timestamp:windowNumber:context:characters:charactersIgnoringModifiers:isARepeat:keyCode:"),
            down ? 10 : 11, default, flags, Uptime(), Send(host.Window, "windowNumber"), 0, Str(text), Str(characters.ToLowerInvariant()), 0, (ushort)code);
        Send(Send(Class("NSApplication"), "sharedApplication"), "sendEvent:", e);
        Settle(id);
    }
    /// <summary>The key code and characters AppKit gives a key named as DOM's KeyboardEvent.key.</summary>
    private static (int Code, string Characters) Keystroke(string key) => key switch
    {
        "Enter" => (0x24, "\r"), "Tab" => (0x30, "\t"), "Backspace" => (0x33, "\u007f"), "Escape" => (0x35, "\u001b"), " " => (0x31, " "),
        "Delete" => (0x75, ""), "ArrowUp" => (0x7E, ""), "ArrowDown" => (0x7D, ""), "ArrowLeft" => (0x7B, ""), "ArrowRight" => (0x7C, ""),
        "Home" => (0x73, ""), "End" => (0x77, ""), "PageUp" => (0x74, ""), "PageDown" => (0x79, ""),
        _ when key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out var f) && f is >= 1 and <= 20 => (MacKeys.KeyCode((uint)(111 + f)), ((char)(0xF704 + f - 1)).ToString()),
        _ when key.Length == 1 && char.IsAsciiLetterOrDigit(key[0]) => (MacKeys.KeyCode(char.ToUpperInvariant(key[0])), key),
        _ => (0, key),
    };
    // The web view hands events to its web process; the reply waits until they have had time to arrive.
    private void Settle(int id)
    {
        var handle = GCHandle.Alloc(Tuple.Create(this, id));
        dispatch_after_f(dispatch_time(0, 40_000_000), MainQueue, GCHandle.ToIntPtr(handle), &Settled);
    }
    [UnmanagedCallersOnly]
    private static void Settled(nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var (owner, id) = (Tuple<MacAutomation, int>)handle.Target!;
        handle.Free();
        owner.Reply(id, "{}");
    }

    /// <summary>A console call or uncaught error in the page, as a DevTools event.</summary>
    internal void PageMessage(string text)
    {
        if (text.StartsWith("console:", StringComparison.Ordinal))
        {
            var root = JsonValue.Parse(text[8..]);
            var args = new StringBuilder();
            foreach (var a in root.Get("args").Items) args.Append(args.Length == 0 ? "" : ",").Append("{\"type\":\"string\",\"value\":").Append(JsonValue.Quote(a.GetString() ?? "")).Append('}');
            SendText("{\"method\":\"Runtime.consoleAPICalled\",\"params\":{\"type\":" + JsonValue.Quote(root.Get("type").GetString() ?? "log") + ",\"args\":[" + args + "]}}");
        }
        else if (text.StartsWith("exception:", StringComparison.Ordinal))
        {
            var root = JsonValue.Parse(text[10..]);
            SendText("{\"method\":\"Runtime.exceptionThrown\",\"params\":{\"exceptionDetails\":{\"text\":" + JsonValue.Quote(root.Get("text").GetString() ?? "")
                + ",\"exception\":{\"description\":" + JsonValue.Quote(root.Get("description").GetString() ?? "") + "}}}}");
        }
    }
    private void Reply(int id, string result) => SendText("{\"id\":" + id + ",\"result\":" + result + "}");
    private void Error(int id, string message) => SendText("{\"id\":" + id + ",\"error\":{\"code\":-32000,\"message\":" + JsonValue.Quote(message) + "}}");
    private void SendText(string json)
    {
        if (client is var fd and >= 0) Frame(fd, 0x1, Encoding.UTF8.GetBytes(json));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref listener, -1) is var fd and >= 0) { shutdown(fd, 2); close(fd); }
        if (client is var connection and >= 0) shutdown(connection, 2);
    }
}
