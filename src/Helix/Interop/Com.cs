using System.Runtime.InteropServices;

namespace Helix.Interop;

// Explicit ABI calls keep the host independent of RCWs, ComImport, reflection, and dynamic code.
internal static unsafe class Com
{
    internal static void* Method(nint instance, int slot) => (*(void***)instance)[slot];
    internal static void Check(int result) { if (result < 0) throw new ComCallException(result); }
    internal static nint Query(nint instance, Guid iid)
    {
        Check(TryQuery(instance, iid, out var result));
        return result;
    }
    internal static int TryQuery(nint instance, Guid iid, out nint result)
    {
        nint value = 0;
        var hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Method(instance, 0))(instance, &iid, &value);
        result = value;
        return hr;
    }
    internal static void AddRef(nint instance) => ((delegate* unmanaged[Stdcall]<nint, uint>)Method(instance, 1))(instance);
    internal static void Release(ref nint instance)
    {
        var value = instance; instance = 0;
        if (value != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Method(value, 2))(value);
    }
    internal static int Call(nint instance, int slot) => ((delegate* unmanaged[Stdcall]<nint, int>)Method(instance, slot))(instance);
    internal static int SetInt(nint instance, int slot, int value) => ((delegate* unmanaged[Stdcall]<nint, int, int>)Method(instance, slot))(instance, value);
    internal static int SetPointer(nint instance, int slot, nint value) => ((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(instance, slot))(instance, value);
    internal static nint GetPointer(nint instance, int slot)
    {
        nint value = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(instance, slot))(instance, &value));
        return value;
    }
    internal static int GetInt(nint instance, int slot)
    {
        int value = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Method(instance, slot))(instance, &value));
        return value;
    }
    internal static string GetString(nint instance, int slot)
    {
        Check(TryGetString(instance, slot, out var text));
        return text;
    }
    internal static int TryGetString(nint instance, int slot, out string text)
    {
        char* value = null;
        var hr = ((delegate* unmanaged[Stdcall]<nint, char**, int>)Method(instance, slot))(instance, &value);
        try { text = value == null ? "" : new string(value); return hr; }
        finally { Win32.CoTaskMemFree((nint)value); }
    }
    internal static int String(nint instance, int slot, string value)
    {
        fixed (char* text = value) return ((delegate* unmanaged[Stdcall]<nint, char*, int>)Method(instance, slot))(instance, text);
    }
    internal static int StringCallback(nint instance, int slot, string value, nint callback)
    {
        fixed (char* text = value) return ((delegate* unmanaged[Stdcall]<nint, char*, nint, int>)Method(instance, slot))(instance, text, callback);
    }
    internal static long AddEvent(nint instance, int slot, nint callback)
    {
        long token = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)Method(instance, slot))(instance, callback, &token));
        return token;
    }
    internal static void RemoveEvent(nint instance, int slot, long token) =>
        ((delegate* unmanaged[Stdcall]<nint, long, int>)Method(instance, slot))(instance, token);
}

// WinRT and COM objects need COM on the calling thread. A UI thread already has it (STA), and so may a thread-pool thread (MTA).
internal readonly ref struct Apartment
{
    private readonly bool entered;
    private Apartment(bool entered) => this.entered = entered;
    internal static Apartment Enter() => new(Win32.CoInitializeEx(0, 0) >= 0); // COINIT_MULTITHREADED; S_FALSE must be balanced too.
    public void Dispose() { if (entered) Win32.CoUninitialize(); }
}

internal sealed class ComCallException(int result) : Exception("COM call failed")
{
    internal int Result { get; } = result;
}
