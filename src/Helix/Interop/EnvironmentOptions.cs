using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Abi = Helix.Interop.WebView2Abi;

namespace Helix.Interop;

/// <summary>ICoreWebView2EnvironmentOptions with extra browser arguments. An elevated process gets no arguments from
/// WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS, only those passed here; otherwise the loader appends that variable to them.</summary>
internal static unsafe class EnvironmentOptions
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Instance { internal nint Vtable; internal int References; internal nint Arguments; }
    private const int NotImplemented = unchecked((int)0x80004001), NoInterface = unchecked((int)0x80004002), NullPointer = unchecked((int)0x80004003);
    // The oldest runtime the options accept: the first WebView2 release, so passing options does not require a newer runtime.
    private const string TargetVersion = "86.0.616.0";
    private static readonly Guid Unknown = new(0u, 0, 0, 0xC0, 0, 0, 0, 0, 0, 0, 0x46);
    private static readonly nint Vtable = CreateVtable();

    /// <summary>A new object with one reference, which the caller releases.</summary>
    internal static nint Create(string arguments)
    {
        var memory = (Instance*)NativeMemory.AllocZeroed((nuint)sizeof(Instance));
        memory->Vtable = Vtable;
        memory->References = 1;
        memory->Arguments = Marshal.StringToCoTaskMemUni(arguments);
        return (nint)memory;
    }

    private static nint CreateVtable()
    {
        var table = (nint*)NativeMemory.Alloc((nuint)(11 * sizeof(nint)));
        table[0] = (nint)(delegate* unmanaged[Stdcall]<Instance*, Guid*, nint*, int>)&QueryInterface;
        table[1] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&AddRef;
        table[2] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&Release;
        table[Abi.EnvironmentOptions.get_AdditionalBrowserArguments] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint*, int>)&GetArguments;
        table[Abi.EnvironmentOptions.put_AdditionalBrowserArguments] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint, int>)&PutString;
        table[Abi.EnvironmentOptions.get_Language] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint*, int>)&GetLanguage;
        table[Abi.EnvironmentOptions.put_Language] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint, int>)&PutString;
        table[Abi.EnvironmentOptions.get_TargetCompatibleBrowserVersion] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint*, int>)&GetTargetVersion;
        table[Abi.EnvironmentOptions.put_TargetCompatibleBrowserVersion] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint, int>)&PutString;
        table[Abi.EnvironmentOptions.get_AllowSingleSignOnUsingOSPrimaryAccount] = (nint)(delegate* unmanaged[Stdcall]<Instance*, int*, int>)&GetSingleSignOn;
        table[Abi.EnvironmentOptions.put_AllowSingleSignOnUsingOSPrimaryAccount] = (nint)(delegate* unmanaged[Stdcall]<Instance*, int, int>)&PutSingleSignOn;
        return (nint)table;
    }

    // The caller frees returned strings with CoTaskMemFree. A null string means the default.
    private static int Return(nint* value, string? text)
    {
        if (value == null) return NullPointer;
        *value = Marshal.StringToCoTaskMemUni(text);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(Instance* self, Guid* requested, nint* value)
    {
        if (value == null) return NullPointer;
        *value = 0;
        if (requested == null) return NullPointer;
        if (*requested != Unknown && *requested != Abi.EnvironmentOptions.Iid) return NoInterface;
        Interlocked.Increment(ref self->References); *value = (nint)self; return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Instance* self) => (uint)Interlocked.Increment(ref self->References);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(Instance* self) => ReleaseCore(self);
    private static uint ReleaseCore(Instance* self)
    {
        var count = Interlocked.Decrement(ref self->References);
        if (count == 0) { Marshal.FreeCoTaskMem(self->Arguments); NativeMemory.Free(self); }
        return (uint)count;
    }
    /// <summary>Releases the reference <see cref="Create"/> returned.</summary>
    internal static void Free(nint options) => ReleaseCore((Instance*)options);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetArguments(Instance* self, nint* value) => Return(value, Marshal.PtrToStringUni(self->Arguments));
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetLanguage(Instance* self, nint* value) => Return(value, null);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetTargetVersion(Instance* self, nint* value) => Return(value, TargetVersion);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetSingleSignOn(Instance* self, int* value)
    {
        if (value == null) return NullPointer;
        *value = 0;
        return 0;
    }
    // WebView2 only reads the options.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int PutString(Instance* self, nint value) => NotImplemented;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int PutSingleSignOn(Instance* self, int value) => NotImplemented;
}
