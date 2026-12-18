using System.Runtime.InteropServices;
using System.Text;

namespace Helix;

/// <summary>Writes the app's own error output to the standard error stream. Not Console.Error: that pulls System.Console and
/// every encoding a console may use into each executable.</summary>
internal static unsafe partial class StandardError
{
    /// <summary>Takes the output instead, for tests.</summary>
    internal static Action<string>? Capture;

    internal static void Write(string text)
    {
        if (Capture is { } capture) { capture(text); return; }
        try
        {
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                fixed (byte* data = bytes)
                    for (nint done = 0, n; done < bytes.Length; done += n)
                        if ((n = WriteFile(2, data + done, bytes.Length - done)) <= 0) return;
                return;
            }
            var handle = GetStdHandle(-12); // STD_ERROR_HANDLE
            if (handle is 0 or -1) return; // A GUI app started without a console or redirection has none.
            fixed (char* chars = text)
            {
                // A console shows UTF-16 as is; a pipe or file gets UTF-8.
                if (GetConsoleMode(handle, out _) != 0) { WriteConsole(handle, chars, (uint)text.Length, out _, 0); return; }
                var bytes = Encoding.UTF8.GetBytes(text);
                fixed (byte* data = bytes) Interop.Win32.WriteFile(handle, data, (uint)bytes.Length, out _, 0);
            }
        }
        catch { /* Error output must never fail the caller. */ }
    }

    [LibraryImport("kernel32.dll")] private static partial nint GetStdHandle(int handle);
    [LibraryImport("kernel32.dll")] private static partial int GetConsoleMode(nint handle, out uint mode);
    [LibraryImport("kernel32.dll", EntryPoint = "WriteConsoleW")] private static partial int WriteConsole(nint handle, char* text, uint length, out uint written, nint reserved);
    [LibraryImport("libc", EntryPoint = "write")] private static partial nint WriteFile(int fd, byte* data, nint count);
}
