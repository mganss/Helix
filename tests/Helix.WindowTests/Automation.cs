using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// A minimal UI Automation client (what screen readers use), through raw COM calls with slots from UIAutomationClient.h.
internal static unsafe class Automation
{
    [StructLayout(LayoutKind.Sequential)] private struct Variant { internal ushort Type, R1, R2, R3; internal nint Value, Extra; }
    private static readonly Guid Clsid = new("FF48DBA4-60EF-4201-AA87-54103EEF594E"), Iid = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");

    /// <summary>The accessible name of the first descendant of the window with this name, or null when UI Automation cannot see it.</summary>
    internal static string? FindByName(nint window, string name)
    {
        if (CoCreateInstance(Clsid, 0, 1, Iid, out var automation) < 0) throw new InvalidOperationException("UI Automation is unavailable.");
        nint root = 0, condition = 0, found = 0;
        var text = Marshal.StringToBSTR(name);
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Method(automation, 6))(automation, window, &root));
            var value = new Variant { Type = 8, Value = text }; // VT_BSTR
            Check(((delegate* unmanaged[Stdcall]<nint, int, Variant, nint*, int>)Method(automation, 23))(automation, 30005, value, &condition)); // UIA_NamePropertyId
            Check(((delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)Method(root, 5))(root, 4, condition, &found)); // TreeScope_Descendants
            if (found == 0) return null;
            nint result = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(found, 23))(found, &result));
            try { return Marshal.PtrToStringBSTR(result); } finally { Marshal.FreeBSTR(result); }
        }
        finally
        {
            Marshal.FreeBSTR(text);
            Release(found); Release(condition); Release(root); Release(automation);
        }
    }
    private static void* Method(nint instance, int slot) => (*(void***)instance)[slot];
    private static void Check(int hr) { if (hr < 0) throw new COMException("UI Automation call failed", hr); }
    private static void Release(nint instance) { if (instance != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Method(instance, 2))(instance); }
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);
}
