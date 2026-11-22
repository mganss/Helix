using System.Runtime.InteropServices;

namespace Helix.WindowTests;

// Input through the operating system (SendInput, touch injection, the real cursor) reaches only the desktop on screen. A run
// on another desktop (scripts/hidden.ps1), or while the screen is locked, skips the checks that need it and says so.
// Also compiled into Helix.Smoke.
internal static class InputDesktop
{
    /// <summary>Whether this process's desktop is the one receiving the user's input.</summary>
    internal static readonly bool IsCurrent = OperatingSystem.IsWindows() && Check();
    private static readonly List<string> skipped = [];

    /// <summary>Records the check as skipped and returns true when this process is not on the input desktop.</summary>
    internal static bool Skip(string check, string reason = "needs input to the desktop on screen")
    {
        if (IsCurrent) return false;
        lock (skipped) skipped.Add(check);
        Console.WriteLine($"SKIP: {check} ({reason})");
        return true;
    }

    /// <summary>The skipped checks, for the end of a PASS line, or an empty string.</summary>
    internal static string Summary { get { lock (skipped) return skipped.Count == 0 ? "" : $". Skipped on a hidden desktop: {string.Join(", ", skipped)}"; } }

    private static bool Check()
    {
        var input = OpenInputDesktop(0, 0, 0x0001); // DESKTOP_READOBJECTS; fails while the secure desktop (lock screen, UAC) has the input.
        if (input == 0) return false;
        try { return Name(input) == Name(GetThreadDesktop(GetCurrentThreadId())); }
        finally { CloseDesktop(input); }
    }
    private static string Name(nint desktop)
    {
        var name = new char[256];
        return GetUserObjectInformation(desktop, 2, name, name.Length * 2, out var length) != 0 ? new string(name, 0, Math.Max(0, length / 2 - 1)) : "";
    }
    [DllImport("user32.dll")] private static extern nint OpenInputDesktop(uint flags, int inherit, uint access);
    [DllImport("user32.dll")] private static extern int CloseDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW", CharSet = CharSet.Unicode)]
    private static extern int GetUserObjectInformation(nint handle, int index, [Out] char[] info, int length, out int needed);
}
