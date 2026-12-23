using System.Runtime.InteropServices;
using System.Text.Json;

namespace Helix.WindowTests;

// Real mouse input through the operating system. Posted WM_*BUTTON* messages do not work as a stand-in: WebView2 ignores
// mouse input that did not come from the input system, so these clicks move the cursor briefly and put it back.
internal static class NativeInput
{
    [StructLayout(LayoutKind.Sequential)] private struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { internal int Dx, Dy; internal uint Data, Flags, Time; internal nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Input { internal uint Type; internal MouseInput Mouse; }

    /// <summary>A click through the operating system (SendInput): the cursor moves to the element, clicks, and is put back.
    /// The window must be on top at that point.</summary>
    internal static async Task SystemClickAsync(DesktopWindow window, nint hwnd, string id, bool right = false)
    {
        using var rect = JsonDocument.Parse(await window.ExecuteScriptAsync(
            $"(()=>{{const e=document.getElementById('{id}');e.scrollIntoView({{block:'nearest'}});const r=e.getBoundingClientRect();return [Math.round((r.left+r.width/2)*devicePixelRatio),Math.round((r.top+r.height/2)*devicePixelRatio)];}})()"));
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            var point = new Point { X = rect.RootElement[0].GetInt32(), Y = rect.RootElement[1].GetInt32() };
            ClientToScreen(hwnd, ref point);
            GetCursorPos(out var saved);
            SetCursorPos(point.X, point.Y);
            await Task.Delay(50);
            Send(right ? 0x0008u : 0x0002u); // RIGHTDOWN / LEFTDOWN
            await Task.Delay(30);
            Send(right ? 0x0010u : 0x0004u); // RIGHTUP / LEFTUP
            await Task.Delay(100);
            SetCursorPos(saved.X, saved.Y);
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }
    private static void Send(uint flags)
    {
        var input = new Input { Type = 0, Mouse = new MouseInput { Flags = flags } };
        if (SendInput(1, [input], Marshal.SizeOf<Input>()) != 1) throw new InvalidOperationException("SendInput failed: " + Marshal.GetLastWin32Error());
    }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern int SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern int GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern int ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);

    /// <summary>Visible top-level windows of Chromium's widget classes (browser popups such as context menus).</summary>
    internal static HashSet<nint> BrowserPopups()
    {
        var found = new HashSet<nint>();
        var handle = GCHandle.Alloc(found);
        try { EnumWindows(Collect, GCHandle.ToIntPtr(handle)); } finally { handle.Free(); }
        return found;
    }
    private static readonly EnumProc Collect = (window, state) =>
    {
        var name = new char[64];
        var length = GetClassName(window, name, name.Length);
        if (IsWindowVisible(window) != 0 && new string(name, 0, length).StartsWith("Chrome_WidgetWin", StringComparison.Ordinal))
            ((HashSet<nint>)GCHandle.FromIntPtr(state).Target!).Add(window);
        return 1;
    };
    [StructLayout(LayoutKind.Sequential)] private struct KeyInput { internal ushort Key, Scan; internal uint Flags, Time; internal nint Extra; internal int Pad1, Pad2; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { internal uint Type; internal KeyInput Key; }
    /// <summary>Presses and releases a key through the operating system, into whatever has the keyboard focus.</summary>
    internal static void SystemKey(ushort key)
    {
        KeyboardInput[] inputs = [new() { Type = 1, Key = new KeyInput { Key = key } }, new() { Type = 1, Key = new KeyInput { Key = key, Flags = 2 } }];
        if (SendInput(2, inputs, Marshal.SizeOf<KeyboardInput>()) != 2) throw new InvalidOperationException("SendInput failed: " + Marshal.GetLastWin32Error());
    }
    /// <summary>Presses or releases one key through the operating system, for keys held across a delay.</summary>
    internal static void SystemKey(ushort key, bool down)
    {
        KeyboardInput[] inputs = [new() { Type = 1, Key = new KeyInput { Key = key, Flags = down ? 0u : 2u } }];
        if (SendInput(1, inputs, Marshal.SizeOf<KeyboardInput>()) != 1) throw new InvalidOperationException("SendInput failed: " + Marshal.GetLastWin32Error());
    }
    /// <summary>Presses the keys in order and releases them in reverse, as one SendInput call so nothing types in between.</summary>
    internal static void SystemChord(params ushort[] keys)
    {
        var inputs = keys.Select(k => new KeyboardInput { Type = 1, Key = new KeyInput { Key = k } })
            .Concat(keys.Reverse().Select(k => new KeyboardInput { Type = 1, Key = new KeyInput { Key = k, Flags = 2 } })).ToArray();
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<KeyboardInput>()) != inputs.Length) throw new InvalidOperationException("SendInput failed: " + Marshal.GetLastWin32Error());
    }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, KeyboardInput[] inputs, int size);

    /// <summary>Makes the window the foreground window. Without that, Windows silently ignores raising it (Topmost included)
    /// while another app, such as the terminal or agent that started the tests, is in front and in use.</summary>
    internal static void TakeForeground(nint window)
    {
        if (GetForegroundWindow() == window) return;
        // Sharing the foreground thread's input state lets SetForegroundWindow through without sending any input.
        var foreground = GetWindowThreadProcessId(GetForegroundWindow(), 0);
        var current = GetCurrentThreadId();
        var attached = foreground != 0 && foreground != current && AttachThreadInput(current, foreground, 1) != 0;
        try { SetForegroundWindow(window); }
        finally { if (attached) AttachThreadInput(current, foreground, 0); }
        if (GetForegroundWindow() == window) return;
        // A pressed Alt key lifts the foreground lock; it is released in this window, so no menu opens elsewhere.
        SystemKey(0x12, down: true);
        SetForegroundWindow(window);
        SystemKey(0x12, down: false);
        if (GetForegroundWindow() == window) return;
        throw new InvalidOperationException($"Could not bring the test window to the front; {InFront()} keeps it.");
    }
    /// <summary>The foreground window's title and process, for failure messages: keys typed for real go there.</summary>
    internal static string InFront()
    {
        var window = GetForegroundWindow();
        var title = new char[256];
        var length = GetWindowText(window, title, title.Length);
        GetWindowProcess(window, out var id);
        var name = "?";
        try { using var process = System.Diagnostics.Process.GetProcessById((int)id); name = process.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // It has exited, or there is no foreground window.
        return $"'{new string(title, 0, length)}' of {name}";
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] private static extern uint GetWindowProcess(nint window, out uint process);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, nint process);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern int AttachThreadInput(uint attach, uint to, int on);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, char[] text, int capacity);

    private delegate int EnumProc(nint window, nint state);
    [DllImport("user32.dll")] private static extern int EnumWindows(EnumProc callback, nint state);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, char[] name, int capacity);
    [DllImport("user32.dll")] private static extern int IsWindowVisible(nint window);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] internal static extern int PostMessage(nint window, uint message, nuint wParam, nint lParam);
}
