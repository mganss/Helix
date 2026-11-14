using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Helix.Interop;

/// <summary>An STA IUnknown callback with native reference counting and a rooted managed target.</summary>
internal sealed unsafe class ComCallback : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Instance { internal nint Vtable; internal int References; internal nint Target; }
    private static readonly Guid Unknown = new(0u, 0, 0, 0xC0, 0, 0, 0, 0, 0, 0, 0x46);
    private static readonly nint EventVtable = CreateVtable(false), CompletionVtable = CreateVtable(true);
    private readonly Guid iid;
    private readonly Action<nint, nint>? onEvent;
    private readonly Action<int, nint>? onCompletion;
    private readonly Action<Exception> onError;
    internal nint Pointer { get; private set; }

    internal ComCallback(Guid iid, Action<nint, nint> onEvent, Action<Exception> onError) : this(iid, onError, false) => this.onEvent = onEvent;
    internal ComCallback(Guid iid, Action<int, nint> onCompletion, Action<Exception> onError) : this(iid, onError, true) => this.onCompletion = onCompletion;
    private ComCallback(Guid iid, Action<Exception> onError, bool completion)
    {
        this.iid = iid; this.onError = onError;
        var memory = (Instance*)NativeMemory.AllocZeroed((nuint)sizeof(Instance));
        memory->Vtable = completion ? CompletionVtable : EventVtable;
        memory->References = 1;
        try { memory->Target = GCHandle.ToIntPtr(GCHandle.Alloc(this)); }
        catch { NativeMemory.Free(memory); throw; }
        Pointer = (nint)memory;
    }
    public void Dispose()
    {
        var pointer = Pointer; Pointer = 0;
        if (pointer != 0) ReleaseCore((Instance*)pointer);
    }
    private static nint CreateVtable(bool completion)
    {
        var table = (nint*)NativeMemory.Alloc((nuint)(4 * sizeof(nint)));
        table[0] = (nint)(delegate* unmanaged[Stdcall]<Instance*, Guid*, nint*, int>)&QueryInterface;
        table[1] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&AddRef;
        table[2] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&Release;
        table[3] = completion ? (nint)(delegate* unmanaged[Stdcall]<Instance*, int, nint, int>)&Complete
            : (nint)(delegate* unmanaged[Stdcall]<Instance*, nint, nint, int>)&Invoke;
        return (nint)table;
    }
    private static ComCallback Target(Instance* self) => (ComCallback)GCHandle.FromIntPtr(self->Target).Target!;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(Instance* self, Guid* requested, nint* value)
    {
        if (value == null) return unchecked((int)0x80004003);
        *value = 0;
        if (requested == null) return unchecked((int)0x80004003);
        if (*requested != Unknown && *requested != Target(self).iid) return unchecked((int)0x80004002);
        Interlocked.Increment(ref self->References); *value = (nint)self; return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Instance* self) => (uint)Interlocked.Increment(ref self->References);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(Instance* self) => ReleaseCore(self);
    private static uint ReleaseCore(Instance* self)
    {
        var count = Interlocked.Decrement(ref self->References);
        if (count == 0) { GCHandle.FromIntPtr(self->Target).Free(); NativeMemory.Free(self); }
        return (uint)count;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Invoke(Instance* self, nint sender, nint args)
    {
        var target = Target(self);
        try { target.onEvent!(sender, args); return 0; }
        catch (Exception e) { target.Report(e); return e.HResult; }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Complete(Instance* self, int result, nint value)
    {
        var target = Target(self);
        try { target.onCompletion!(result, value); return 0; }
        catch (Exception e) { target.Report(e); return e.HResult; }
    }
    private void Report(Exception exception) { try { onError(exception); } catch { /* Never unwind into COM. */ } }
}
