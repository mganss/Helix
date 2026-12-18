using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Helix.Probe;

/// <summary>Launches a Helix app with a DevTools port and drives its page: evaluate, wait, click, type, press keys,
/// take screenshots, and read console output. Input goes through the browser's input pipeline, not synthetic DOM events.</summary>
public sealed partial class HelixProbe : IAsyncDisposable
{
    private readonly ClientWebSocket socket = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> pending = new();
    private readonly CancellationTokenSource stop = new();
    private readonly List<string> console = [];
    private int nextId;
    private Task? receiving;

    public Process Process { get; }
    /// <summary>Console output and uncaught exceptions, as "level: text".</summary>
    public IReadOnlyList<string> Console { get { lock (console) return [.. console]; } }

    private HelixProbe(Process process) => Process = process;

    /// <summary>Starts <paramref name="executable"/> with HELIX_DEBUG_PORT set and connects to its page.</summary>
    public static async Task<HelixProbe> LaunchAsync(string executable, IEnumerable<string>? arguments = null, TimeSpan? timeout = null)
    {
        var port = FreePort();
        var start = new ProcessStartInfo(Path.GetFullPath(executable)) { UseShellExecute = false };
        foreach (var argument in arguments ?? []) start.ArgumentList.Add(argument);
        start.Environment["HELIX_DEBUG_PORT"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start " + executable);
        try { return await AttachAsync(process, port, timeout ?? TimeSpan.FromSeconds(30)); }
        catch { try { process.Kill(); } catch { } throw; }
    }

    /// <summary>Connects to an app already started with HELIX_DEBUG_PORT=<paramref name="port"/>.</summary>
    public static async Task<HelixProbe> AttachAsync(Process process, int port, TimeSpan timeout)
    {
        using var http = new HttpClient();
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (process.HasExited) throw new InvalidOperationException($"The app exited with code {process.ExitCode} before its page was ready.");
            try
            {
                using var list = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/json/list"));
                foreach (var target in list.RootElement.EnumerateArray())
                    if (target.GetProperty("type").GetString() == "page" && target.GetProperty("url").GetString() is "https://app.helix.local/index.html" or "helix://app/index.html")
                    {
                        var probe = new HelixProbe(process);
                        await probe.socket.ConnectAsync(new Uri(target.GetProperty("webSocketDebuggerUrl").GetString()!), CancellationToken.None);
                        probe.receiving = probe.ReceiveAsync();
                        await probe.SendAsync("Runtime.enable");
                        await probe.SendAsync("Page.enable");
                        await probe.WaitForAsync("!!window.helix && document.readyState === 'complete'", "true", deadline - DateTime.UtcNow);
                        return probe;
                    }
            }
            catch (HttpRequestException) { }
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The app's DevTools page did not appear.");
            await Task.Delay(100);
        }
    }

    /// <summary>Evaluates an expression (awaiting promises) and returns its value as JSON text, e.g. <c>"\"Hello\""</c>.</summary>
    public async Task<string> EvalAsync(string expression)
    {
        var result = await SendAsync("Runtime.evaluate", w =>
        {
            w.WriteString("expression", expression);
            w.WriteBoolean("returnByValue", true);
            w.WriteBoolean("awaitPromise", true);
            w.WriteBoolean("userGesture", true);
        });
        if (result.TryGetProperty("exceptionDetails", out var error))
            throw new InvalidOperationException("Script error: " + (error.TryGetProperty("exception", out var e) && e.TryGetProperty("description", out var d) ? d.GetString() : error.GetRawText()));
        var value = result.GetProperty("result");
        return value.TryGetProperty("value", out var json) ? json.GetRawText() : value.GetProperty("type").GetString() == "undefined" ? "null" : value.GetRawText();
    }

    /// <summary>Polls until the expression's JSON equals <paramref name="expected"/>, e.g. <c>WaitForAsync("document.title", "\"Saved\"")</c>.</summary>
    public async Task WaitForAsync(string expression, string expected, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        string actual;
        while (true)
        {
            try { if ((actual = await EvalAsync(expression)) == expected) return; }
            catch (InvalidOperationException e) { actual = e.Message; }
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Expected {expression} to be {expected}, was {actual}.");
            await Task.Delay(50, stop.Token);
        }
    }

    /// <summary>Clicks the center of the first element matching the selector with real mouse input.</summary>
    public async Task ClickAsync(string selector, string button = "left", int clickCount = 1)
    {
        var (x, y) = await CenterAsync(selector);
        await MouseAsync("mouseMoved", x, y, "none", 0);
        await MouseAsync("mousePressed", x, y, button, clickCount);
        await MouseAsync("mouseReleased", x, y, button, clickCount);
    }
    /// <summary>Focuses the element, puts the caret at the end, and types as a user would (one input event per character).</summary>
    public Task TypeAsync(string selector, string text) => TypeCoreAsync(selector, text, clear: false);
    /// <summary>Replaces a field's text by typing, like selecting all and typing over it.</summary>
    public Task FillAsync(string selector, string text) => TypeCoreAsync(selector, text, clear: true);
    private async Task TypeCoreAsync(string selector, string text, bool clear)
    {
        var target = JsonSerializer.Serialize(selector);
        var start = clear ? "0" : "e.value.length";
        await EvalAsync($"(() => {{ const e = document.querySelector({target}); if (!e) throw new Error('No element matches ' + {target}); e.focus(); " +
            $"if (typeof e.setSelectionRange === 'function') e.setSelectionRange({start}, e.value.length); }})()");
        if (clear) await PressAsync("Delete");
        foreach (var character in text) await SendAsync("Input.insertText", w => w.WriteString("text", character.ToString()));
    }
    /// <summary>Presses a key in the focused element: Enter, Escape, Tab, Backspace, ArrowDown, a letter, ...
    /// Modifiers: 1 Alt, 2 Ctrl, 4 Meta, 8 Shift.</summary>
    public async Task PressAsync(string key, int modifiers = 0)
    {
        var (code, virtualKey, text) = KeyInfo(key);
        var typesText = text is not null && (modifiers & 7) == 0; // Ctrl, Alt or Meta make a shortcut, not text.
        foreach (var down in new[] { true, false })
            await SendAsync("Input.dispatchKeyEvent", w =>
            {
                w.WriteString("type", !down ? "keyUp" : typesText ? "keyDown" : "rawKeyDown");
                w.WriteString("key", key); w.WriteString("code", code);
                w.WriteNumber("windowsVirtualKeyCode", virtualKey); w.WriteNumber("modifiers", modifiers);
                if (down && typesText) w.WriteString("text", text);
            });
    }
    /// <summary>Wiring mistakes the page and the app found so far (unknown actions, events, modifiers, regions and hooks,
    /// duplicate IDs and keys), as "severity code: message".</summary>
    public async Task<IReadOnlyList<string>> DiagnosticsAsync()
    {
        using var list = JsonDocument.Parse(await EvalAsync("helix.diagnostics().map(d => d.severity + ' ' + d.code + ': ' + d.message)"));
        return [.. list.RootElement.EnumerateArray().Select(d => d.GetString() ?? "")];
    }
    /// <summary>Starts recording timings of actions, bindings, renders and effects in the page (the latest 500 entries), until it reloads.</summary>
    public Task StartTraceAsync() => EvalAsync("helix.startTrace()");
    /// <summary>The timings recorded since <see cref="StartTraceAsync"/>, one JSON object per entry, durations in milliseconds.
    /// Compare an action's <c>handler</c>, a render's <c>markup</c> and <c>bytes</c> (host) with its <c>page</c> time (browser).</summary>
    public async Task<IReadOnlyList<string>> TraceAsync()
    {
        using var list = JsonDocument.Parse(await EvalAsync("helix.trace()"));
        return [.. list.RootElement.EnumerateArray().Select(e => e.GetRawText())];
    }
    /// <summary>A PNG of the page as rendered.</summary>
    public async Task<byte[]> ScreenshotAsync()
    {
        var result = await SendAsync("Page.captureScreenshot", w => w.WriteString("format", "png"));
        return Convert.FromBase64String(result.GetProperty("data").GetString()!);
    }

    /// <summary>The app's top-level Helix window on Windows; 0 elsewhere.</summary>
    public nint WindowHandle => OperatingSystem.IsWindows() ? FindWindow((uint)Process.Id) : 0;

    /// <summary>Asks the app to close (WM_CLOSE on Windows, SIGTERM on Linux) and waits for it to exit; kills it after the timeout.</summary>
    public async Task CloseAsync(TimeSpan? timeout = null)
    {
        if (Process.HasExited) return;
        if (OperatingSystem.IsWindows()) PostMessage(WindowHandle, 0x10, 0, 0);
        else Kill(Process.Id, 15); // SIGTERM: Helix closes its windows as on Ctrl+C.
        using var wait = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(10));
        try { await Process.WaitForExitAsync(wait.Token); }
        catch (OperationCanceledException) { Process.Kill(); }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        await stop.CancelAsync();
        try { socket.Abort(); } catch { }
        if (receiving is not null) try { await receiving; } catch { }
        socket.Dispose();
        stop.Dispose();
        Process.Dispose();
    }

    private async Task<(double X, double Y)> CenterAsync(string selector)
    {
        var json = await EvalAsync($"(() => {{ const e = document.querySelector({JsonSerializer.Serialize(selector)}); if (!e) throw new Error('No element matches ' + {JsonSerializer.Serialize(selector)}); e.scrollIntoView({{block: 'nearest'}}); const r = e.getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2]; }})()");
        using var point = JsonDocument.Parse(json);
        return (point.RootElement[0].GetDouble(), point.RootElement[1].GetDouble());
    }
    private Task<JsonElement> MouseAsync(string type, double x, double y, string button, int clicks) => SendAsync("Input.dispatchMouseEvent", w =>
    {
        w.WriteString("type", type); w.WriteNumber("x", x); w.WriteNumber("y", y);
        w.WriteString("button", button); w.WriteNumber("clickCount", clicks);
    });
    private static (string Code, int VirtualKey, string? Text) KeyInfo(string key) => key switch
    {
        "Enter" => ("Enter", 13, "\r"),
        "Escape" => ("Escape", 27, null),
        "Tab" => ("Tab", 9, null),
        "Backspace" => ("Backspace", 8, null),
        "Delete" => ("Delete", 46, null),
        "ArrowUp" => ("ArrowUp", 38, null),
        "ArrowDown" => ("ArrowDown", 40, null),
        "ArrowLeft" => ("ArrowLeft", 37, null),
        "ArrowRight" => ("ArrowRight", 39, null),
        "Home" => ("Home", 36, null),
        "End" => ("End", 35, null),
        " " => ("Space", 32, " "),
        _ when key.Length == 1 && char.IsLetter(key[0]) => ("Key" + char.ToUpperInvariant(key[0]), char.ToUpperInvariant(key[0]), key),
        _ when key.Length == 1 && char.IsDigit(key[0]) => ("Digit" + key, key[0], key),
        _ when key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key[1..], out var f) => (key, 111 + f, null),
        _ => throw new ArgumentException("Unknown key " + key, nameof(key))
    };

    /// <summary>Sends a raw DevTools Protocol command and returns its result.</summary>
    public async Task<JsonElement> SendAsync(string method, Action<Utf8JsonWriter>? parameters = null)
    {
        var id = Interlocked.Increment(ref nextId);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = completion;
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject(); w.WriteNumber("id", id); w.WriteString("method", method);
            w.WriteStartObject("params"); parameters?.Invoke(w); w.WriteEndObject();
            w.WriteEndObject();
        }
        await socket.SendAsync(buffer.ToArray(), WebSocketMessageType.Text, true, stop.Token);
        return await completion.Task.WaitAsync(TimeSpan.FromSeconds(30), stop.Token);
    }
    private async Task ReceiveAsync()
    {
        var buffer = new byte[1 << 16];
        using var message = new MemoryStream();
        while (!stop.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            var part = await socket.ReceiveAsync(buffer, stop.Token);
            if (part.MessageType == WebSocketMessageType.Close) break;
            await message.WriteAsync(buffer.AsMemory(0, part.Count), stop.Token);
            if (!part.EndOfMessage) continue;
            using var document = JsonDocument.Parse(message.ToArray());
            message.SetLength(0);
            var root = document.RootElement;
            if (root.TryGetProperty("id", out var id) && pending.TryRemove(id.GetInt32(), out var completion))
            {
                if (root.TryGetProperty("error", out var error)) completion.TrySetException(new InvalidOperationException(error.GetRawText()));
                else completion.TrySetResult(root.GetProperty("result").Clone());
            }
            else if (root.TryGetProperty("method", out var method)) Record(method.GetString(), root.GetProperty("params"));
        }
    }
    private void Record(string? method, JsonElement data)
    {
        string? line = method switch
        {
            "Runtime.consoleAPICalled" => data.GetProperty("type").GetString() + ": " + string.Join(" ", data.GetProperty("args").EnumerateArray()
                .Select(a => a.TryGetProperty("value", out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : a.TryGetProperty("description", out var d) ? d.GetString() : a.GetProperty("type").GetString())),
            "Runtime.exceptionThrown" => "exception: " + (data.GetProperty("exceptionDetails").TryGetProperty("exception", out var e) && e.TryGetProperty("description", out var d) ? d.GetString() : data.GetProperty("exceptionDetails").GetProperty("text").GetString()),
            _ => null
        };
        if (line is not null) lock (console) console.Add(line);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; } finally { listener.Stop(); }
    }

    private static unsafe nint FindWindow(uint process)
    {
        var search = (Process: process, Found: (nint)0);
        EnumWindows(&Match, (nint)(&search));
        return search.Found;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static unsafe int Match(nint window, nint state)
    {
        var search = (ValueTuple<uint, nint>*)state;
        GetWindowThreadProcessId(window, out var owner);
        if (owner != search->Item1 || GetWindow(window, 4) != 0) return 1;
        var name = stackalloc char[64];
        if (GetClassName(window, name, 64) == 0 || new string(name) != "Helix.WebView2.Window.CSharp") return 1;
        search->Item2 = window;
        return 0;
    }
    [LibraryImport("user32.dll")] private static unsafe partial int EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> callback, nint state);
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint window, uint command);
    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")] private static unsafe partial int GetClassName(nint window, char* name, int capacity);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] private static partial int PostMessage(nint window, uint message, nuint wParam, nint lParam);
    [LibraryImport("libc", EntryPoint = "kill")] private static partial int Kill(int process, int signal);
}
