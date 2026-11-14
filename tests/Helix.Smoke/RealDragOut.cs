using System.Runtime.InteropServices;
using System.Text.Json;
using Helix.Probe;

namespace Helix.Smoke;

// Dragging files out of the app with the real mouse, the reverse of RealDrag: the manual test app's on:dragstart handler calls
// StartDragAsync, and an OLE drop target in this process, as Explorer would be, receives the files. The cursor moves for a few
// seconds and is put back.
internal static class RealDragOut
{
    internal static async Task<int> RunAsync(string manualApp)
    {
        Environment.SetEnvironmentVariable("HELIX_TEST_APPID", "Helix.WindowTests.DragOut");
        SetProcessDpiAwarenessContext(-4); // Physical pixels throughout: cursor, window rectangles and the page's coordinates.
        await using var app = await HelixProbe.LaunchAsync(manualApp, ["--manual"]);
        var window = app.WindowHandle;
        SetWindowPos(window, -1, 360, 120, 0, 0, 0x1); // Topmost, with room on its left for the drop target.
        await Task.Delay(300);
        using var source = JsonDocument.Parse(await app.EvalAsync("(()=>{const r=document.getElementById('dragsource');r.scrollIntoView({block:'center'});const b=r.getBoundingClientRect();return [(b.left+b.width/2)*devicePixelRatio,(b.top+b.height/2)*devicePixelRatio];})()"));
        var start = ToScreen(window, source.RootElement[0].GetDouble(), source.RootElement[1].GetDouble());
        GetWindowRect(window, out var bounds);
        var target = (X: bounds.Left - 160, Y: bounds.Top + 200);

        var received = new Target();
        using var ready = new ManualResetEventSlim();
        var done = false;
        var receiving = new Thread(() =>
        {
            OleInitialize(0);
            var hwnd = CreateWindowEx(0x8 | 0x80, "STATIC", "drop target", 0x90000100 /* WS_POPUP, WS_VISIBLE, SS_NOTIFY */, target.X - 100, target.Y - 100, 200, 200, 0, 0, 0, 0);
            var registered = RegisterDragDrop(hwnd, received);
            received.Trace.Enqueue($"registered 0x{registered:X8}");
            ready.Set();
            while (!Volatile.Read(ref done)) { Pump(); }
            RevokeDragDrop(hwnd);
            DestroyWindow(hwnd);
            OleUninitialize();
        });
        receiving.IsBackground = true;
        if (OperatingSystem.IsWindows()) receiving.SetApartmentState(ApartmentState.STA);
        receiving.Start();
        if (!ready.Wait(5000)) throw new InvalidOperationException("The drop target did not start.");

        GetCursorPos(out var saved);
        try
        {
            SetCursorPos(start.X, start.Y);
            await Task.Delay(200);
            Mouse(0x0002); // left button down on the draggable element
            await Task.Delay(100);
            for (var i = 1; i <= 6; i++) { SetCursorPos(start.X - i * 3, start.Y); Mouse(0x0001); await Task.Delay(30); } // past the drag threshold: dragstart
            await Task.Delay(300); // the page's message reaches the handler, which starts OLE's drag loop
            var from = (X: start.X - 18, Y: start.Y);
            for (var i = 1; i <= 20; i++)
            {
                SetCursorPos(from.X + (target.X - from.X) * i / 20, from.Y + (target.Y - from.Y) * i / 20);
                Mouse(0x0001);
                await Task.Delay(30);
            }
            for (var i = 0; i < 30; i++) { SetCursorPos(target.X + i % 7 - 3, target.Y + i % 5 - 2); Mouse(0x0001); await Task.Delay(40); } // hover
            Mouse(0x0004); // release: drop
            for (var i = 0; i < 50 && received.Files is null; i++) await Task.Delay(100);
        }
        finally
        {
            SetCursorPos(saved.X, saved.Y);
            Volatile.Write(ref done, true);
            receiving.Join(5000);
        }

        if (app.Process.HasExited) throw new InvalidOperationException($"The app exited during the drag with code 0x{app.Process.ExitCode:X8}.");
        string Log() => app.EvalAsync("document.getElementById('manual-log').textContent").GetAwaiter().GetResult();
        if (received.Files is not { } files || files.Length != 2 || !files[0].EndsWith("helix dragged.txt") || !files[1].EndsWith("helix dragged two.txt") || !files.All(File.Exists))
            throw new InvalidOperationException($"The drop target received {(received.Files is null ? "nothing" : string.Join(" | ", received.Files))} (target: {string.Join(" ", received.Trace)}). Log: {Log()}");
        for (var i = 0; i < 20 && !Log().Contains("dragged out: Copy"); i++) await Task.Delay(100);
        if (!Log().Contains("dragged out: Copy")) throw new InvalidOperationException("StartDragAsync did not report the copy. Log: " + Log());
        // After the drag the page has seen the button released: moving over it holds no button, and a press and release is a click.
        await app.EvalAsync("window.moveButtons=[];document.addEventListener('mousemove',e=>window.moveButtons.push(e.buttons),true);0");
        var press = ToScreen(window, source.RootElement[0].GetDouble(), source.RootElement[1].GetDouble());
        for (var i = 0; i < 5; i++) { SetCursorPos(press.X + i * 4, press.Y); Mouse(0x0001); await Task.Delay(40); }
        var buttons = await app.EvalAsync("JSON.stringify(window.moveButtons)");
        if (buttons is "\"[]\"" || buttons.Contains('1')) throw new InvalidOperationException($"After the drag the page saw mouse moves with buttons {buttons}, expected none held.");
        await app.EvalAsync("window.clicks=0;document.addEventListener('click',()=>window.clicks++,true);0");
        SetCursorPos(press.X, press.Y); Mouse(0x0002); await Task.Delay(50); Mouse(0x0004); await Task.Delay(300);
        SetCursorPos(saved.X, saved.Y);
        var clicks = await app.EvalAsync("window.clicks");
        if (clicks != "1") throw new InvalidOperationException($"A click after the drag reached the page {clicks} times, expected once.");
        Console.WriteLine("PASS: dragging files out of the page with the real mouse drops both files on another process's OLE drop target as a copy; the page takes clicks again afterwards");
        return 0;
    }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropTarget
    {
        [PreserveSig] int DragEnter(nint data, uint keys, Point point, ref uint effect);
        [PreserveSig] int DragOver(uint keys, Point point, ref uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop(nint data, uint keys, Point point, ref uint effect);
    }
    // Takes a copy when the source allows it, and reads the files from CF_HDROP, as Explorer does.
    private sealed class Target : IDropTarget
    {
        internal volatile string[]? Files;
        internal readonly System.Collections.Concurrent.ConcurrentQueue<string> Trace = new();
        public int DragEnter(nint data, uint keys, Point point, ref uint effect) { Trace.Enqueue($"enter:{effect}"); effect &= 1; return 0; }
        public int DragOver(uint keys, Point point, ref uint effect) { effect &= 1; return 0; }
        public int DragLeave() { Trace.Enqueue("leave"); return 0; }
        public int Drop(nint data, uint keys, Point point, ref uint effect)
        {
            Trace.Enqueue($"drop:{effect}");
            effect &= 1;
            Files = ReadFiles(data);
            return 0;
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct FormatEtc { internal ushort Format; internal nint Device; internal uint Aspect; internal int Index; internal uint Medium; }
    [StructLayout(LayoutKind.Sequential)] private struct StgMedium { internal uint Medium; internal nint Handle; internal nint Release; }
    private static unsafe string[]? ReadFiles(nint data)
    {
        var format = new FormatEtc { Format = 15, Aspect = 1, Index = -1, Medium = 1 }; // CF_HDROP
        StgMedium medium;
        if (((delegate* unmanaged[Stdcall]<nint, FormatEtc*, StgMedium*, int>)(*(void***)data)[3])(data, &format, &medium) < 0) return null;
        try
        {
            var files = new string[DragQueryFile(medium.Handle, uint.MaxValue, null, 0)];
            for (var i = 0u; i < files.Length; i++)
            {
                var buffer = new char[1024];
                fixed (char* file = buffer) files[i] = new string(file, 0, (int)DragQueryFile(medium.Handle, i, file, (uint)buffer.Length));
            }
            return files;
        }
        finally { ReleaseStgMedium(&medium); }
    }

    private static void Pump()
    {
        while (PeekMessage(out var message, 0, 0, 0, 1)) { TranslateMessage(ref message); DispatchMessage(ref message); }
        Thread.Sleep(10);
    }
    private static (int X, int Y) ToScreen(nint window, double x, double y)
    {
        var point = new Point { X = (int)x, Y = (int)y };
        ClientToScreen(window, ref point);
        return (point.X, point.Y);
    }
    private static void Mouse(uint flags)
    {
        var input = new Input { Type = 0, Mouse = new MouseInput { Flags = flags } };
        SendInput(1, [input], Marshal.SizeOf<Input>());
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { internal nint Window; internal uint Message; internal nint W, L; internal uint Time; internal Point Point; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { internal int Dx, Dy; internal uint Data, Flags, Time; internal nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Input { internal uint Type; internal MouseInput Mouse; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint exStyle, string className, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern int DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern int GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out Msg message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern int TranslateMessage(ref Msg message);
    [DllImport("user32.dll")] private static extern nint DispatchMessage(ref Msg message);
    [DllImport("ole32.dll")] private static extern int OleInitialize(nint reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
    [DllImport("ole32.dll")] private static extern int RegisterDragDrop(nint window, IDropTarget target);
    [DllImport("ole32.dll")] private static extern int RevokeDragDrop(nint window);
    [DllImport("ole32.dll")] private static extern unsafe void ReleaseStgMedium(StgMedium* medium);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern unsafe uint DragQueryFile(nint drop, uint index, char* file, uint length);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern int SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern int GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern int ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int SetProcessDpiAwarenessContext(nint context);
}
