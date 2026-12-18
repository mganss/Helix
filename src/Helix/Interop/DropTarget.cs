using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static Helix.Interop.Win32;
using Abi = Helix.Interop.WebView2Abi;

namespace Helix.Interop;

/// <summary>The window's OLE IDropTarget. With composition hosting the WebView has no window of its own to receive drops,
/// so the host forwards each drag event, in client coordinates, to ICoreWebView2CompositionController3.</summary>
internal sealed unsafe class DropTarget
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Instance { internal nint Vtable; internal int References; internal nint Target; }
    private static readonly Guid Unknown = new("00000000-0000-0000-C000-000000000046"), Iid = new("00000122-0000-0000-C000-000000000046");
    private static readonly nint Vtable = CreateVtable();
    private readonly nint window;
    private nint controller;
    private readonly Action<Exception> onError;
    internal nint Pointer { get; private set; }

    /// <summary>Takes its own reference to <paramref name="controller3"/>.</summary>
    internal DropTarget(nint window, nint controller3, Action<Exception> onError)
    {
        this.window = window; this.onError = onError;
        Com.AddRef(controller3); controller = controller3;
        var memory = (Instance*)NativeMemory.AllocZeroed((nuint)sizeof(Instance));
        memory->Vtable = Vtable;
        memory->References = 1;
        memory->Target = GCHandle.ToIntPtr(GCHandle.Alloc(this));
        Pointer = (nint)memory;
    }
    /// <summary>Drops this object's own reference; OLE keeps its own until RevokeDragDrop.</summary>
    internal void Release()
    {
        Com.Release(ref controller);
        var pointer = Pointer; Pointer = 0;
        if (pointer != 0) ReleaseCore((Instance*)pointer);
    }

    private static nint CreateVtable()
    {
        var table = (nint*)NativeMemory.Alloc((nuint)(7 * sizeof(nint)));
        table[0] = (nint)(delegate* unmanaged[Stdcall]<Instance*, Guid*, nint*, int>)&QueryInterface;
        table[1] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&AddRef;
        table[2] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&ReleaseEntry;
        table[3] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint, uint, Point, uint*, int>)&DragEnter;
        table[4] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint, Point, uint*, int>)&DragOver;
        table[5] = (nint)(delegate* unmanaged[Stdcall]<Instance*, int>)&DragLeave;
        table[6] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint, uint, Point, uint*, int>)&Drop;
        return (nint)table;
    }
    private static DropTarget Target(Instance* self) => (DropTarget)GCHandle.FromIntPtr(self->Target).Target!;
    private Point Client(Point screen) { ScreenToClient(window, ref screen); return screen; }
    /// <summary>For diagnosing drops: each call, the effects the source permits, and what WebView2 answered.</summary>
    internal static Action<string>? Diagnostic { get; set; }
    private int Forward(Func<DropTarget, int> call, uint* effect, string step = "", Point? screen = null)
    {
        // OLE calls in through its own hidden window, which is DPI-unaware, so the thread is unaware during the call. The
        // point is in physical pixels, though, and an unaware ScreenToClient would offset it by the scaled window position.
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            if (controller == 0) { if (effect != null) *effect = 0; return 0; }
            var offered = effect != null ? *effect : 0;
            var result = call(this);
            Diagnostic?.Invoke($"{step}: source permits {offered}, WebView2 answered {(effect != null ? *effect : 0)} (0x{result:X8})"
                + (screen is { } point ? $" at client {Client(point).X},{Client(point).Y}" : ""));
            return result;
        }
        catch (Exception e)
        {
            try { onError(e); } catch { }
            if (effect != null) *effect = 0;
            return 0;
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(Instance* self, Guid* requested, nint* value)
    {
        if (value == null || requested == null) return unchecked((int)0x80004003);
        *value = 0;
        if (*requested != Unknown && *requested != Iid) return unchecked((int)0x80004002);
        Interlocked.Increment(ref self->References); *value = (nint)self; return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Instance* self) => (uint)Interlocked.Increment(ref self->References);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ReleaseEntry(Instance* self) => ReleaseCore(self);
    private static uint ReleaseCore(Instance* self)
    {
        var count = Interlocked.Decrement(ref self->References);
        if (count == 0) { GCHandle.FromIntPtr(self->Target).Free(); NativeMemory.Free(self); }
        return (uint)count;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DragEnter(Instance* self, nint data, uint keys, Point point, uint* effect) => Target(self).Forward(t =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, Point, uint*, int>)Com.Method(t.controller, Abi.CompositionController3.DragEnter))(t.controller, data, keys, t.Client(point), effect), effect, "enter", point);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DragOver(Instance* self, uint keys, Point point, uint* effect) => Target(self).Forward(t =>
        ((delegate* unmanaged[Stdcall]<nint, uint, Point, uint*, int>)Com.Method(t.controller, Abi.CompositionController3.DragOver))(t.controller, keys, t.Client(point), effect), effect, "over", point);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DragLeave(Instance* self) => Target(self).Forward(t => Com.Call(t.controller, Abi.CompositionController3.DragLeave), null, "leave");
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Drop(Instance* self, nint data, uint keys, Point point, uint* effect) => Target(self).Forward(t =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, Point, uint*, int>)Com.Method(t.controller, Abi.CompositionController3.Drop))(t.controller, data, keys, t.Client(point), effect), effect, "drop", point);
}
