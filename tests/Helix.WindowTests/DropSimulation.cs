using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// Plays the part of OLE's drag loop: a shell data object for real files (what Explorer drags), delivered to the drop target
// that the window registered, at a screen point. Must run on the window's UI thread, where that drop target lives.
internal static class DropSimulation
{
    [StructLayout(LayoutKind.Sequential)] private struct Point { internal int X, Y; }
    private static readonly Guid DataObjectIid = new("0000010E-0000-0000-C000-000000000046");

    /// <summary>Drags the files over the point like a mouse would (repeated DragOver while the page answers), then drops.
    /// Returns the effects from the last DragOver and from Drop (1 = copy).</summary>
    internal static async Task<(int Over, int Drop)> DropAsync(nint window, string[] files, int clientX, int clientY, uint allowed = 1)
    {
        var target = GetProp(window, "OleDropTargetInterface"); // Where RegisterDragDrop keeps an in-process target.
        if (target == 0) throw new InvalidOperationException($"Window 0x{window:X} has no registered OLE drop target.");
        var folder = ILCreateFromPath(Path.GetDirectoryName(files[0])!);
        var full = files.Select(ILCreateFromPath).ToArray();
        nint data = 0;
        try
        {
            data = CreateData(folder, [.. full.Select(ILFindLastID)]);
            var point = new Point { X = clientX, Y = clientY };
            ClientToScreen(window, ref point);
            Enter(target, data, point, allowed);
            var over = 0;
            // WebView2 learns the page's dropEffect asynchronously, as in a real drag where the mouse keeps moving.
            // The first answers can be defaults given before the page has handled dragover; keep moving and take the settled one.
            // A slow machine may take longer to answer, so an answer of no effect gets up to two seconds.
            for (var i = 0; i < 20 || (over == 0 && i < 80); i++) { await Task.Delay(25); over = Over(target, point, allowed); }
            return (over, Drop(target, data, point, allowed));
        }
        finally
        {
            Release(data);
            foreach (var pidl in full) ILFree(pidl);
            ILFree(folder);
        }
    }
    private static unsafe void Release(nint instance) { if (instance != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Method(instance, 2))(instance); }
    private static unsafe nint CreateData(nint folder, nint[] children)
    {
        fixed (nint* items = children)
        {
            Marshal.ThrowExceptionForHR(SHCreateDataObject(folder, (uint)children.Length, items, 0, DataObjectIid, out var data));
            return data;
        }
    }
    // allowed: the effects the drag source permits (1 copy, 2 move, 4 link); the target answers with the one it takes.
    private static unsafe void Enter(nint target, nint data, Point point, uint allowed)
    {
        var effect = allowed; // left button down
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, uint, Point, uint*, int>)Method(target, 3))(target, data, 1, point, &effect));
    }
    private static unsafe int Over(nint target, Point point, uint allowed)
    {
        var effect = allowed;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, uint, Point, uint*, int>)Method(target, 4))(target, 1, point, &effect));
        return (int)effect;
    }
    private static unsafe int Drop(nint target, nint data, Point point, uint allowed)
    {
        var effect = allowed;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, uint, Point, uint*, int>)Method(target, 6))(target, data, 0, point, &effect));
        return (int)effect;
    }
    private static unsafe void* Method(nint instance, int slot) => (*(void***)instance)[slot];

    [DllImport("user32.dll", EntryPoint = "GetPropW", CharSet = CharSet.Unicode)] private static extern nint GetProp(nint window, string name);
    [DllImport("user32.dll")] private static extern int ClientToScreen(nint window, ref Point point);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint ILCreateFromPath(string path);
    [DllImport("shell32.dll")] private static extern nint ILFindLastID(nint pidl);
    [DllImport("shell32.dll")] private static extern void ILFree(nint pidl);
    [DllImport("shell32.dll")] private static extern unsafe int SHCreateDataObject(nint folder, uint count, nint* children, nint inner, in Guid iid, out nint data);
}
