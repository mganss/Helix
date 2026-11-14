using System.Runtime.InteropServices;
using System.Text.Json;
using Helix.Probe;

namespace Helix.Smoke;

// A real OLE drag from another process, as Explorer does it: this process is the drag source (DoDragDrop with a shell data
// object for real files), the mouse button and moves come from the input system, and the drop lands on the manual test app's
// drop zone. The cursor moves for a few seconds and is put back.
internal static class RealDrag
{
    internal static async Task<int> RunAsync(string manualApp)
    {
        // Its own single-instance identity, so the run works beside an open manual session.
        Environment.SetEnvironmentVariable("HELIX_TEST_APPID", "Helix.WindowTests.Drag");
        SetProcessDpiAwarenessContext(-4); // Physical pixels throughout: cursor, window rectangles and the page's coordinates.
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "drag-files")).FullName;
        string[] files = [Path.Combine(folder, "dragged.txt"), Path.Combine(folder, "dragged two.txt")];
        foreach (var file in files) File.WriteAllText(file, "x");

        await using var app = await HelixProbe.LaunchAsync(manualApp, ["--manual"]);
        var window = app.WindowHandle;
        SetWindowPos(window, -1, 320, 120, 0, 0, 0x1); // Topmost, so the drag lands on it, with room on its left for the source.
        await Task.Delay(300);
        using var zone = JsonDocument.Parse(await app.EvalAsync("(()=>{const r=document.getElementById('dropzone');r.scrollIntoView({block:'center'});const b=r.getBoundingClientRect();return [(b.left+b.width/2)*devicePixelRatio,(b.top+b.height/2)*devicePixelRatio];})()"));
        var target = ToScreen(window, zone.RootElement[0].GetDouble(), zone.RootElement[1].GetDouble());
        // Where the page sees the drop, in physical client pixels, to compare with where the cursor was.
        await app.EvalAsync("document.addEventListener('drop', e => window.dropAt = [e.clientX * devicePixelRatio, e.clientY * devicePixelRatio], true)");
        GetWindowRect(window, out var bounds);
        var start = (X: bounds.Left - 100, Y: bounds.Top + 150); // inside the source window below, left of the app

        GetCursorPos(out var saved);
        var effect = 0u;
        using var pressed = new ManualResetEventSlim();
        var dragging = new Thread(() =>
        {
            OleInitialize(0);
            var data = DataObject(files);
            if (OperatingSystem.IsWindows()) DragImage(data); // as Explorer gives one
            // The drag starts on a window of this thread, as in Explorer: the button press there gives the drag loop the mouse.
            var source = CreateWindowEx(0x8 | 0x80, "STATIC", "drag source", 0x90000100 /* WS_POPUP, WS_VISIBLE, SS_NOTIFY: hit-testable */, start.X - 50, start.Y - 50, 100, 100, 0, 0, 0, 0);
            SetForegroundWindow(source);
            Pump();
            SetCursorPos(start.X, start.Y);
            Mouse(0x0002); // left button down: DoDragDrop runs while it is held
            Pump(); // DoDragDrop reads the button from this thread's input state, which the press message updates
            pressed.Set();
            Trace.Enqueue("start");
            var hr = DoDragDrop(data, new Source(), 7, out effect); // the source permits copy, move and link, like Explorer
            Trace.Enqueue($"done hr=0x{hr:X8}");
            Marshal.Release(data);
            DestroyWindow(source);
            OleUninitialize();
        });
        dragging.IsBackground = true; // A stuck drag loop must not keep the test alive.
        if (OperatingSystem.IsWindows()) dragging.SetApartmentState(ApartmentState.STA);
        dragging.Start();
        if (!pressed.Wait(5000)) throw new InvalidOperationException("The drag source did not start.");
        await Task.Delay(200);
        for (var i = 1; i <= 20; i++) // Move to the zone in steps, as a hand would.
        {
            SetCursorPos(start.X + (target.X - start.X) * i / 20, start.Y + (target.Y - start.Y) * i / 20);
            Mouse(0x0001, 0, 0);
            await Task.Delay(30);
        }
        for (var i = 0; i < 60; i++) { SetCursorPos(target.X + i % 7 - 3, target.Y + i % 5 - 2); Mouse(0x0001, 0, 0); await Task.Delay(40); } // hover, as a hand does
        Mouse(0x0004); // release: drop
        dragging.Join(5000);
        SetCursorPos(saved.X, saved.Y);
        await Task.Delay(500);

        if (app.Process.HasExited) throw new InvalidOperationException($"The app exited during the drag with code 0x{app.Process.ExitCode:X8} (drag finished: {!dragging.IsAlive}, effect {effect}).");
        var log = await app.EvalAsync("document.getElementById('manual-log').textContent");
        var dragLines = string.Join(" / ", log.Split("\\n").Select(l => l.Trim()).Where(l => l.Contains("drag ") || l.Contains("dropped")).Take(30));
        if (!log.Contains("dropped: ") || !log.Contains("dragged two.txt"))
            throw new InvalidOperationException($"The drop did not reach the page (DoDragDrop effect {effect}; source {string.Join(" ", Trace)}). Page: {await app.EvalAsync("document.getElementById('drag-diag').textContent")} Log: {dragLines}");
        using var dropAt = JsonDocument.Parse(await app.EvalAsync("window.dropAt"));
        var (expectedX, expectedY) = (zone.RootElement[0].GetDouble(), zone.RootElement[1].GetDouble());
        var (seenX, seenY) = (dropAt.RootElement[0].GetDouble(), dropAt.RootElement[1].GetDouble());
        // The hover jiggles a few pixels around the target; at 250% scaling, 15 physical pixels is 6 CSS pixels.
        if (Math.Abs(seenX - expectedX) > 15 || Math.Abs(seenY - expectedY) > 15)
            throw new InvalidOperationException($"The page saw the drop at {seenX:0},{seenY:0}, but the cursor was at {expectedX:0},{expectedY:0} (physical client pixels). Log: {dragLines}");
        Console.WriteLine($"PASS: a real OLE drag from another process, with a drag image, drops two files on the zone where the cursor is (effect {effect})");
        return 0;
    }

    [ComImport, Guid("00000121-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropSource
    {
        [PreserveSig] int QueryContinueDrag(int escapePressed, uint keyState);
        [PreserveSig] int GiveFeedback(uint effect);
    }
    // Drops when the left button is released, as a real drag source does.
    internal static readonly System.Collections.Concurrent.ConcurrentQueue<string> Trace = new();
    private sealed class Source : IDropSource
    {
        private int calls;
        public int QueryContinueDrag(int escapePressed, uint keyState)
        {
            if (calls++ == 0 || (keyState & 1) == 0) Trace.Enqueue($"query{calls}:keys={keyState},esc={escapePressed}");
            return escapePressed != 0 ? 0x40101 : (keyState & 1) == 0 ? 0x40100 : 0;
        }
        public int GiveFeedback(uint effect) => 0x40102; // DRAGDROP_S_USEDEFAULTCURSORS
    }

    private static nint DataObject(string[] files)
    {
        var folder = ILCreateFromPath(Path.GetDirectoryName(files[0])!);
        var full = files.Select(ILCreateFromPath).ToArray();
        var children = full.Select(ILFindLastID).ToArray();
        var iid = new Guid("0000010E-0000-0000-C000-000000000046");
        Marshal.ThrowExceptionForHR(SHCreateDataObject(folder, (uint)children.Length, children, 0, ref iid, out var data));
        return data; // The data object copies the item IDs; the originals leak for the test's short life.
    }
    // A drag image as Explorer gives one: IDragSourceHelper adds its formats to the data object and shows a layered window.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static int DragImage(nint data)
    {
        var helperType = Type.GetTypeFromCLSID(new Guid("4657278A-411B-11D2-839A-00C04FD918D0"))!;
        var helper = (IDragSourceHelper)Activator.CreateInstance(helperType)!;
        var image = new ShDragImage { Width = 64, Height = 64, OffsetX = 10, OffsetY = 10, Bitmap = CreateBitmap(64, 64, 1, 32, 0) };
        return helper.InitializeFromBitmap(ref image, data);
    }
    [ComImport, Guid("DE5BF786-477A-11D2-839D-00C04FD918D0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDragSourceHelper
    {
        [PreserveSig] int InitializeFromBitmap(ref ShDragImage image, nint data);
        [PreserveSig] int InitializeFromWindow(nint window, ref Point point, nint data);
    }
    [StructLayout(LayoutKind.Sequential)] private struct ShDragImage { internal int Width, Height, OffsetX, OffsetY; internal nint Bitmap; internal uint Key; }
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int width, int height, uint planes, uint bits, nint data);
    private static void Pump()
    {
        for (var i = 0; i < 10; i++) { while (PeekMessage(out var message, 0, 0, 0, 1)) { TranslateMessage(ref message); DispatchMessage(ref message); } Thread.Sleep(20); }
    }
    private static (int X, int Y) ToScreen(nint window, double x, double y)
    {
        var previous = SetThreadDpiAwarenessContext(-4);
        try { var point = new Point { X = (int)x, Y = (int)y }; ClientToScreen(window, ref point); return (point.X, point.Y); }
        finally { SetThreadDpiAwarenessContext(previous); }
    }
    private static void Mouse(uint flags, int dx = 0, int dy = 0)
    {
        var input = new Input { Type = 0, Mouse = new MouseInput { Dx = dx, Dy = dy, Flags = flags } };
        SendInput(1, [input], Marshal.SizeOf<Input>());
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { internal nint Window; internal uint Message; internal nint W, L; internal uint Time; internal Point Point; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint exStyle, string className, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern int DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern int SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern int GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out Msg message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern int TranslateMessage(ref Msg message);
    [DllImport("user32.dll")] private static extern nint DispatchMessage(ref Msg message);
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { internal int Dx, Dy; internal uint Data, Flags, Time; internal nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Input { internal uint Type; internal MouseInput Mouse; }
    [DllImport("ole32.dll")] private static extern int OleInitialize(nint reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
    [DllImport("ole32.dll")] private static extern int DoDragDrop(nint data, IDropSource source, uint allowed, out uint effect);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint ILCreateFromPath(string path);
    [DllImport("shell32.dll")] private static extern nint ILFindLastID(nint pidl);
    [DllImport("shell32.dll")] private static extern int SHCreateDataObject(nint folder, uint count, nint[] children, nint inner, ref Guid iid, out nint data);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern int SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern int GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern int ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] private static extern int SetProcessDpiAwarenessContext(nint context);
}
