using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using static Helix.Interop.Linux.Gtk;

namespace Helix.Interop.Linux;

/// <summary>The part of the Chrome DevTools Protocol that helix-probe and the window tests use, for a WebKitGTK page, on
/// <see cref="WindowOptions.RemoteDebuggingPort"/>: Runtime.evaluate, Input.insertText, Input.dispatchKeyEvent and
/// Input.dispatchMouseEvent, Page.captureScreenshot, and console and exception events. Input is real (XTest) under X11 and
/// synthetic DOM events under Wayland. Like WebView2's port, any local process can then control the page.</summary>
internal sealed unsafe partial class LinuxAutomation : IDisposable
{
    private readonly nint listener, cancellable;
    private readonly int port;
    private readonly nint window;
    private GioSocket? socket;
    private static readonly Queue<(LinuxAutomation Owner, int Id, string Method, JsonElement Parameters)> commands = [];

    private LinuxAutomation(nint listener, int port, nint window)
    {
        this.listener = listener; this.port = port; this.window = window;
        cancellable = g_cancellable_new();
        new Thread(Accept) { IsBackground = true, Name = "Helix automation" }.Start();
    }
    internal static LinuxAutomation? Start(int port, nint window)
    {
        var listener = GioSocket.ListenLoopback(port);
        return listener == 0 ? null : new LinuxAutomation(listener, port, window);
    }

    // The page reports console output and uncaught errors through the bridge's channel while automation is on.
    internal const string PageScript = """
(() => {
  if (window !== window.top) return;
  const post = window.__helixHost.post, text = a => typeof a === 'string' ? a : (() => { try { return JSON.stringify(a); } catch { return String(a); } })();
  for (const level of ['log', 'info', 'warn', 'error', 'debug']) {
    const original = console[level];
    console[level] = (...args) => { post('automation:console:' + JSON.stringify({type: level === 'warn' ? 'warning' : level, args: args.map(text)})); original.apply(console, args); };
  }
  window.addEventListener('error', e => post('automation:exception:' + JSON.stringify({text: String(e.message), description: e.error?.stack ? String(e.error.stack) : String(e.message)})));
  window.addEventListener('unhandledrejection', e => post('automation:exception:' + JSON.stringify({text: 'Uncaught (in promise)', description: String(e.reason?.stack ?? e.reason)})));
})();
""";

    private void Accept()
    {
        while (GioSocket.Accept(listener, cancellable) is { } client)
            new Thread(() => Serve(client)) { IsBackground = true, Name = "Helix automation client" }.Start();
        GioSocket.Release(listener, cancellable);
    }
    // HTTP for the target list, then a WebSocket (RFC 6455) for commands.
    private void Serve(GioSocket client)
    {
        using (client)
        {
            var request = ReadRequest(client);
            if (request is null) return;
            var path = request.Split(' ', 3) is { Length: > 1 } parts ? parts[1] : "/";
            var key = Header(request, "Sec-WebSocket-Key");
            if (key is null)
            {
                var body = path.StartsWith("/json", StringComparison.Ordinal)
                    ? $"[{{\"id\":\"helix\",\"type\":\"page\",\"title\":\"Helix\",\"url\":\"{GtkHost.DocumentUrl}\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:{port}/devtools/page/helix\"}}]"
                    : "{}";
                var bytes = Encoding.UTF8.GetBytes(body);
                client.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
                client.Write(bytes);
                return;
            }
            var accept = Convert.ToBase64String(Sha1(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            client.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"));
            socket = client;
            Receive(client);
            socket = null;
        }
    }
    // SHA-1 (RFC 3174) for the WebSocket handshake only; System.Security.Cryptography would bring OpenSSL interop into every executable.
    internal static byte[] Sha1(byte[] message)
    {
        uint h0 = 0x67452301, h1 = 0xEFCDAB89, h2 = 0x98BADCFE, h3 = 0x10325476, h4 = 0xC3D2E1F0;
        var length = (message.Length + 9 + 63) / 64 * 64;
        var data = new byte[length];
        message.CopyTo(data, 0);
        data[message.Length] = 0x80;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(length - 8), (ulong)message.Length * 8);
        Span<uint> w = stackalloc uint[80];
        for (var chunk = 0; chunk < length; chunk += 64)
        {
            for (var i = 0; i < 16; i++) w[i] = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(chunk + i * 4));
            for (var i = 16; i < 80; i++) w[i] = uint.RotateLeft(w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16], 1);
            uint a = h0, b = h1, c = h2, d = h3, e = h4;
            for (var i = 0; i < 80; i++)
            {
                var (f, k) = i < 20 ? ((b & c) | (~b & d), 0x5A827999u) : i < 40 ? (b ^ c ^ d, 0x6ED9EBA1u) : i < 60 ? ((b & c) | (b & d) | (c & d), 0x8F1BBCDCu) : (b ^ c ^ d, 0xCA62C1D6u);
                var temp = uint.RotateLeft(a, 5) + f + e + k + w[i];
                e = d; d = c; c = uint.RotateLeft(b, 30); b = a; a = temp;
            }
            h0 += a; h1 += b; h2 += c; h3 += d; h4 += e;
        }
        var hash = new byte[20];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(hash, h0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(hash.AsSpan(4), h1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(hash.AsSpan(8), h2);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(hash.AsSpan(12), h3);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(hash.AsSpan(16), h4);
        return hash;
    }
    private static string? ReadRequest(GioSocket client)
    {
        var buffer = new List<byte>();
        Span<byte> one = stackalloc byte[1];
        while (buffer.Count < 16384)
        {
            if (client.Read(one) == 0) return null;
            buffer.Add(one[0]);
            if (buffer.Count >= 4 && buffer[^4] == '\r' && buffer[^3] == '\n' && buffer[^2] == '\r' && buffer[^1] == '\n') return Encoding.ASCII.GetString(buffer.ToArray());
        }
        return null;
    }
    private static string? Header(string request, string name)
    {
        foreach (var line in request.Split("\r\n"))
            if (line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) return line[(name.Length + 1)..].Trim();
        return null;
    }
    // Client frames are masked; text messages may come in fragments. Close ends the connection, ping gets a pong.
    private void Receive(GioSocket client)
    {
        using var message = new MemoryStream();
        Span<byte> header = stackalloc byte[14];
        Span<byte> mask = stackalloc byte[4];
        while (client.ReadExactly(header[..2]))
        {
            var opcode = header[0] & 0xF;
            var final = (header[0] & 0x80) != 0;
            var masked = (header[1] & 0x80) != 0;
            ulong length = (ulong)(header[1] & 0x7F);
            if (length == 126) { if (!client.ReadExactly(header[..2])) return; length = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(header); }
            else if (length == 127) { if (!client.ReadExactly(header[..8])) return; length = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(header); }
            if (length > 64 * 1024 * 1024) return;
            if (masked && !client.ReadExactly(mask)) return;
            var payload = new byte[length];
            if (!client.ReadExactly(payload)) return;
            if (masked) for (var i = 0; i < payload.Length; i++) payload[i] ^= mask[i & 3];
            switch (opcode)
            {
                case 0x8: client.Write([0x88, 0]); return;
                case 0x9: Frame(client, 0xA, payload); continue;
                case 0x0 or 0x1: message.Write(payload); break;
                default: continue;
            }
            if (!final) continue;
            using var document = JsonDocument.Parse(message.ToArray());
            message.SetLength(0);
            var root = document.RootElement;
            var parameters = root.TryGetProperty("params", out var p) ? p.Clone() : default;
            lock (commands) commands.Enqueue((this, root.GetProperty("id").GetInt32(), root.GetProperty("method").GetString() ?? "", parameters));
            g_idle_add((nint)(delegate* unmanaged[Cdecl]<nint, int>)&RunCommands, 0);
        }
    }
    private static void Frame(GioSocket client, byte opcode, ReadOnlySpan<byte> payload)
    {
        var header = payload.Length < 126 ? 2 : payload.Length < 65536 ? 4 : 10;
        var frame = new byte[header + payload.Length];
        frame[0] = (byte)(0x80 | opcode);
        if (header == 2) frame[1] = (byte)payload.Length;
        else if (header == 4) { frame[1] = 126; System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2), (ushort)payload.Length); }
        else { frame[1] = 127; System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(frame.AsSpan(2), (ulong)payload.Length); }
        payload.CopyTo(frame.AsSpan(header));
        client.Write(frame);
    }

    // Commands run on the UI thread, in order.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int RunCommands(nint data)
    {
        while (true)
        {
            (LinuxAutomation Owner, int Id, string Method, JsonElement Parameters) command;
            lock (commands) { if (commands.Count == 0) return 0; command = commands.Dequeue(); }
            try { command.Owner.Run(command.Id, command.Method, command.Parameters); }
            catch (Exception e) { command.Owner.Error(command.Id, e.Message); }
        }
    }
    private GtkHost? Host => GtkHost.ForAutomation(window);
    private void Run(int id, string method, JsonElement parameters)
    {
        if (Host is not { } host) { Error(id, "The window is closed."); return; }
        switch (method)
        {
            case "Runtime.enable" or "Page.enable" or "Runtime.disable" or "Page.disable": Reply(id, "{}"); break;
            case "Runtime.evaluate": Evaluate(host, id, parameters.GetProperty("expression").GetString() ?? ""); break;
            case "Input.insertText": Script(host, id, "document.execCommand('insertText', false, " + Quote(parameters.GetProperty("text").GetString() ?? "") + ")"); break;
            case "Input.dispatchKeyEvent": Key(host, id, parameters); break;
            case "Input.dispatchMouseEvent": Mouse(host, id, parameters); break;
            case "Page.captureScreenshot": Screenshot(host, id); break;
            default: Error(id, $"'{method}' wasn't found"); break;
        }
    }

    private sealed class Call(LinuxAutomation owner, int id, bool evaluate) { internal readonly LinuxAutomation Owner = owner; internal readonly int Id = id; internal readonly bool Evaluate = evaluate; }
    // Runtime.evaluate: the expression becomes the function's result, and a promise is awaited, as with awaitPromise. Host
    // functions are not subject to the page's Content Security Policy, which would refuse eval.
    private void Evaluate(GtkHost host, int id, string expression) =>
        host.CallFunction("return (\n" + expression + "\n);", 0,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&Called, GCHandle.ToIntPtr(GCHandle.Alloc(new Call(this, id, evaluate: true))));
    private void Script(GtkHost host, int id, string body) =>
        host.CallFunction(body + "; return null;", 0, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&Called, GCHandle.ToIntPtr(GCHandle.Alloc(new Call(this, id, evaluate: false))));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Called(nint source, nint result, nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var call = (Call)handle.Target!;
        handle.Free();
        nint error = 0;
        var value = webkit_web_view_call_async_javascript_function_finish(source, result, &error);
        if (value == 0)
        {
            var message = TakeError(error);
            if (!call.Evaluate) { call.Owner.Error(call.Id, message); return; }
            var text = Quote(message);
            call.Owner.Reply(call.Id, $"{{\"result\":{{\"type\":\"object\",\"subtype\":\"error\"}},\"exceptionDetails\":{{\"text\":{text},\"exception\":{{\"description\":{text}}}}}}}");
            return;
        }
        if (!call.Evaluate) { g_object_unref(value); call.Owner.Reply(call.Id, "{}"); return; }
        string reply;
        if (jsc_value_is_undefined(value) != 0) reply = "{\"result\":{\"type\":\"undefined\"}}";
        else
        {
            var json = Take(jsc_value_to_json(value, 0));
            reply = "{\"result\":{\"type\":\"" + (json.StartsWith('{') || json.StartsWith('[') || json == "null" ? "object" : json.StartsWith('"') ? "string" : json is "true" or "false" ? "boolean" : "number")
                + "\",\"value\":" + (json.Length == 0 ? "null" : json) + "}}";
        }
        g_object_unref(value);
        call.Owner.Reply(call.Id, reply);
    }

    private void Screenshot(GtkHost host, int id) =>
        webkit_web_view_get_snapshot(host.View, 0, 0, 0, (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&Snapshotted, // WEBKIT_SNAPSHOT_REGION_VISIBLE, OPTIONS_NONE
            GCHandle.ToIntPtr(GCHandle.Alloc(new Call(this, id, evaluate: false))));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Snapshotted(nint source, nint result, nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var call = (Call)handle.Target!;
        handle.Free();
        nint error = 0;
        var texture = webkit_web_view_get_snapshot_finish(source, result, &error);
        if (texture == 0) { call.Owner.Error(call.Id, TakeError(error)); return; }
        var bytes = gdk_texture_save_to_png_bytes(texture);
        nuint length;
        var png = new ReadOnlySpan<byte>((void*)g_bytes_get_data(bytes, (nint)(&length)), (int)length);
        var base64 = Convert.ToBase64String(png);
        g_bytes_unref(bytes); g_object_unref(texture);
        call.Owner.Reply(call.Id, "{\"data\":\"" + base64 + "\"}");
    }

    // Input: XTest under X11 moves the real pointer and presses real keys; elsewhere the page gets synthetic events.
    private void Mouse(GtkHost host, int id, JsonElement p)
    {
        var type = p.GetProperty("type").GetString();
        double x = p.GetProperty("x").GetDouble(), y = p.GetProperty("y").GetDouble();
        var button = p.TryGetProperty("button", out var b) ? b.GetString() : "none";
        var clicks = p.TryGetProperty("clickCount", out var c) ? c.GetInt32() : 1;
        if (X11.For(host.Surface) is { } x11)
        {
            var (rootX, rootY) = XTest.ToRoot(host, x11, x, y);
            XTestFakeMotionEvent(x11.Display, -1, rootX, rootY, 0);
            var number = button switch { "left" => 1u, "middle" => 2u, "right" => 3u, _ => 0u };
            if (number != 0 && type is "mousePressed" or "mouseReleased") XTestFakeButtonEvent(x11.Display, number, type == "mousePressed" ? 1 : 0, 0);
            X11.XFlush(x11.Display);
            Settle(id);
            return;
        }
        string px = N(x), py = N(y);
        var kind = type switch { "mousePressed" => "mousedown", "mouseReleased" => "mouseup", _ => "mousemove" };
        var index = button switch { "middle" => 1, "right" => 2, _ => 0 };
        Script(host, id, $"(() => {{ const t = document.elementFromPoint({px}, {py}) || document.body, o = {{bubbles: true, cancelable: true, composed: true, clientX: {px}, clientY: {py}, button: {index}, detail: {clicks}, view: window}};" +
            $" t.dispatchEvent(new MouseEvent('{kind}', o)); if ('{kind}' === 'mousedown' && t.focus) t.focus();" +
            $" if ('{kind}' === 'mouseup') {{ t.dispatchEvent(new MouseEvent({index} === 2 ? 'contextmenu' : 'click', o)); if ({clicks} === 2) t.dispatchEvent(new MouseEvent('dblclick', o)); }} }})()");
    }
    private void Key(GtkHost host, int id, JsonElement p)
    {
        var type = p.GetProperty("type").GetString();
        var key = p.TryGetProperty("key", out var k) ? k.GetString() ?? "" : "";
        var modifiers = p.TryGetProperty("modifiers", out var m) ? m.GetInt32() : 0;
        if (X11.For(host.Surface) is { } x11 && XTest.KeySym(key) is { } name)
        {
            var down = type is "keyDown" or "rawKeyDown";
            Span<string> held = [(modifiers & 2) != 0 ? "Control_L" : "", (modifiers & 1) != 0 ? "Alt_L" : "", (modifiers & 8) != 0 ? "Shift_L" : "", (modifiers & 4) != 0 ? "Super_L" : ""];
            if (down) foreach (var modifier in held) if (modifier.Length > 0) XTest.Key(x11, modifier, true);
            XTest.Key(x11, name, down);
            if (!down) foreach (var modifier in held) if (modifier.Length > 0) XTest.Key(x11, modifier, false);
            X11.XFlush(x11.Display);
            Settle(id);
            return;
        }
        if (type == "keyUp") { Script(host, id, $"document.activeElement?.dispatchEvent(new KeyboardEvent('keyup', {{key: {Quote(key)}, bubbles: true}}))"); return; }
        var init = $"{{key: {Quote(key)}, bubbles: true, cancelable: true, ctrlKey: {((modifiers & 2) != 0 ? "true" : "false")}, altKey: {((modifiers & 1) != 0 ? "true" : "false")}, shiftKey: {((modifiers & 8) != 0 ? "true" : "false")}, metaKey: {((modifiers & 4) != 0 ? "true" : "false")}}}";
        var text = p.TryGetProperty("text", out var t) ? t.GetString() : null;
        Script(host, id, $"(() => {{ const t = document.activeElement || document.body; if (t.dispatchEvent(new KeyboardEvent('keydown', {init}))" +
            (text is { Length: > 0 } && text != "\r" ? $" && t.dispatchEvent(new KeyboardEvent('keypress', {init}))) document.execCommand('insertText', false, {Quote(text)}); }})()"
            : key == "Enter" ? $") {{ const f = t.form; if (f && t.localName === 'input') f.requestSubmit(); else if (t.localName === 'button' || t.localName === 'a') t.click(); }} }})()" : ") {} })()"));
    }
    // XTest input reaches GTK through the X server; the reply waits until the event has been handled.
    private void Settle(int id)
    {
        var handle = GCHandle.Alloc((this, id));
        g_timeout_add(30, (nint)(delegate* unmanaged[Cdecl]<nint, int>)&Settled, GCHandle.ToIntPtr(handle));
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Settled(nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        var (owner, id) = ((LinuxAutomation, int))handle.Target!;
        handle.Free();
        owner.Reply(id, "{}");
        return 0;
    }

    /// <summary>A console call or uncaught error in the page, as a DevTools event.</summary>
    internal void PageMessage(string text)
    {
        if (text.StartsWith("console:", StringComparison.Ordinal))
        {
            using var document = JsonDocument.Parse(text[8..]);
            var root = document.RootElement;
            var args = string.Join(",", root.GetProperty("args").EnumerateArray().Select(a => "{\"type\":\"string\",\"value\":" + Quote(a.GetString() ?? "") + "}"));
            Send("{\"method\":\"Runtime.consoleAPICalled\",\"params\":{\"type\":" + Quote(root.GetProperty("type").GetString() ?? "log") + ",\"args\":[" + args + "]}}");
        }
        else if (text.StartsWith("exception:", StringComparison.Ordinal))
        {
            using var document = JsonDocument.Parse(text[10..]);
            var root = document.RootElement;
            Send("{\"method\":\"Runtime.exceptionThrown\",\"params\":{\"exceptionDetails\":{\"text\":" + Quote(root.GetProperty("text").GetString() ?? "")
                + ",\"exception\":{\"description\":" + Quote(root.GetProperty("description").GetString() ?? "") + "}}}}");
        }
    }

    private static string Quote(string text) => "\"" + JsonEncodedText.Encode(text) + "\"";
    private static string N(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    private void Reply(int id, string result) => Send("{\"id\":" + id + ",\"result\":" + result + "}");
    private void Error(int id, string message) => Send("{\"id\":" + id + ",\"error\":{\"code\":-32000,\"message\":" + Quote(message) + "}}");
    private void Send(string json)
    {
        if (socket is { } client) Frame(client, 0x1, Encoding.UTF8.GetBytes(json));
    }

    public void Dispose()
    {
        GioSocket.Stop(cancellable);
        socket?.Dispose();
    }

    /// <summary>Real input through the XTest extension when GDK runs on X11 (Xvfb in tests).</summary>
    private static class XTest
    {
        internal static (int X, int Y) ToRoot(GtkHost host, X11.Connection x11, double x, double y)
        {
            // Page coordinates are CSS pixels inside the web view, which fills the window below an optional menu bar.
            var (left, top) = host.ViewOrigin();
            int rootX, rootY;
            nuint child;
            X11.XTranslateCoordinates(x11.Display, x11.Window, X11.XDefaultRootWindow(x11.Display), (int)Math.Round(left + x * host.ZoomFactor), (int)Math.Round(top + y * host.ZoomFactor), &rootX, &rootY, &child);
            return (rootX, rootY);
        }
        internal static string? KeySym(string key) => key switch
        {
            "Enter" => "Return", "Escape" => "Escape", "Tab" => "Tab", "Backspace" => "BackSpace", "Delete" => "Delete",
            "ArrowUp" => "Up", "ArrowDown" => "Down", "ArrowLeft" => "Left", "ArrowRight" => "Right", "Home" => "Home", "End" => "End",
            " " => "space", _ when key.Length == 1 && char.IsAsciiLetterOrDigit(key[0]) => key.ToLowerInvariant(),
            _ when key.Length is 2 or 3 && key[0] == 'F' && char.IsAsciiDigit(key[1]) => key,
            _ => null,
        };
        internal static void Key(X11.Connection x11, string name, bool down)
        {
            var code = X11.XKeysymToKeycode(x11.Display, XStringToKeysym(name));
            if (code != 0) XTestFakeKeyEvent(x11.Display, code, down ? 1 : 0, 0);
        }
    }
    // From X11/extensions/XTest.h and X11/Xlib.h: Display* is a pointer, KeySym is an XID (unsigned long), KeyCode is unsigned char.
    [LibraryImport("libXtst.so.6")] private static partial int XTestFakeKeyEvent(nint display, uint keycode, int isPress, ulong delay);
    [LibraryImport("libXtst.so.6")] private static partial int XTestFakeButtonEvent(nint display, uint button, int isPress, ulong delay);
    [LibraryImport("libXtst.so.6")] private static partial int XTestFakeMotionEvent(nint display, int screen, int x, int y, ulong delay);
    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)] private static partial nuint XStringToKeysym(string name);
}
