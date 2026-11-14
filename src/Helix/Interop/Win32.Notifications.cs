using System.Runtime.InteropServices;

namespace Helix.Interop;

// WinRT activation, HSTRINGs, class object registration and the registry, for toast notifications.
internal static unsafe partial class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct UserInputData { internal char* Key, Value; }

    [LibraryImport("combase.dll")] internal static partial int WindowsCreateString(char* text, uint length, out nint value);
    [LibraryImport("combase.dll")] internal static partial int WindowsDeleteString(nint value);
    [LibraryImport("combase.dll")] internal static partial char* WindowsGetStringRawBuffer(nint value, uint* length);
    [LibraryImport("combase.dll")] internal static partial int RoGetActivationFactory(nint classId, in Guid iid, out nint factory);
    [LibraryImport("combase.dll")] internal static partial int RoActivateInstance(nint classId, out nint instance);
    [LibraryImport("ole32.dll")] internal static partial int CoRegisterClassObject(in Guid clsid, nint factory, uint context, uint flags, out uint cookie);
    [LibraryImport("ole32.dll")] internal static partial int CoRevokeClassObject(uint cookie);
    [LibraryImport("advapi32.dll", EntryPoint = "RegSetKeyValueW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int RegSetKeyValue(nint key, string subKey, string? value, uint type, string data, uint size);
    [LibraryImport("advapi32.dll", EntryPoint = "RegDeleteTreeW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int RegDeleteTree(nint key, string subKey);
    [LibraryImport("shell32.dll", EntryPoint = "SHDefExtractIconW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHDefExtractIcon(string file, int index, uint flags, nint* large, nint* small, uint size);
    [LibraryImport("user32.dll")] internal static partial int GetIconInfo(nint icon, out IconInfo info);
    [LibraryImport("gdi32.dll")] internal static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, void* bits, BitmapInfoHeader* header, uint usage);
}
