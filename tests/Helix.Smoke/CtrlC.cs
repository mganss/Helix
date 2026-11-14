using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Helix.Smoke;

// Ctrl+C (sent as Ctrl+Break, see below) in the console of a console-subsystem Helix app: the window closes properly (exit code 0, not the
// STATUS_CONTROL_C_EXIT of a killed process), and WebView2's processes, which share that console, print nothing there.
internal static class CtrlC
{
    internal static async Task<int> RunAsync(string executable, string[] arguments)
    {
        // A console of its own, which this process can join to send the Ctrl+C and read the text afterwards.
        // Shell execute (for a new console) takes arguments as one string; ArgumentList is not passed on.
        var start = new ProcessStartInfo(Path.GetFullPath(executable), string.Join(' ', arguments)) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized };
        using var app = Process.Start(start) ?? throw new InvalidOperationException("Could not start " + executable);
        for (var i = 0; i < 100 && app.MainWindowHandle == 0; i++) { await Task.Delay(100); app.Refresh(); }
        if (app.MainWindowHandle == 0) throw new InvalidOperationException("The app's window did not appear.");
        await Task.Delay(1500); // Let WebView2 start its processes, which join the same console.

        FreeConsole();
        if (AttachConsole((uint)app.Id) == 0) throw new InvalidOperationException("Could not attach to the app's console: " + Marshal.GetLastWin32Error());
        string text;
        try
        {
            SetConsoleCtrlHandler(Survive, 1); // This process survives the Ctrl+Break it sends.
            // Ctrl+Break: processes started from a shell that ignores Ctrl+C inherit that, but cannot ignore Ctrl+Break.
            // Helix handles both alike; check Ctrl+C itself by hand (the window tests' --manual mode).
            if (GenerateConsoleCtrlEvent(1, 0) == 0) throw new InvalidOperationException("GenerateConsoleCtrlEvent failed: " + Marshal.GetLastWin32Error());
            if (!app.WaitForExit(15000)) { app.Kill(true); throw new InvalidOperationException("The app did not exit after Ctrl+C."); }
            await Task.Delay(500); // WebView2's processes finish writing.
            text = ReadScreen();
        }
        finally { FreeConsole(); SetConsoleCtrlHandler(Survive, 0); }

        var errors = text.Split('\n').Where(line => line.Contains(":ERROR:", StringComparison.Ordinal)).ToArray();
        if (app.ExitCode != 0) throw new InvalidOperationException($"Ctrl+C ended the app with exit code 0x{app.ExitCode:X8} instead of closing it.");
        if (!text.Contains("Helix manual test", StringComparison.Ordinal)) throw new InvalidOperationException("Could not read the app's console.");
        if (errors.Length > 0) throw new InvalidOperationException("The console shows WebView2 errors: " + string.Join(" | ", errors.Select(e => e.Trim())));
        return 0;
    }

    private static string ReadScreen()
    {
        var output = CreateFile("CONOUT$", 0xC0000000, 3, 0, 3, 0, 0);
        if (output == -1) return "";
        try
        {
            GetConsoleScreenBufferInfo(output, out var info);
            var text = new StringBuilder();
            var line = new char[info.Width];
            for (short y = 0; y <= info.CursorY; y++)
            {
                ReadConsoleOutputCharacter(output, line, (uint)line.Length, (uint)(y << 16), out var read);
                text.Append(line, 0, (int)read).Append('\n');
            }
            return text.ToString();
        }
        finally { CloseHandle(output); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenBufferInfo { internal short Width, Height, CursorX, CursorY; internal ushort Attributes; internal short Left, Top, Right, Bottom, MaxWidth, MaxHeight; }
    [DllImport("kernel32.dll")] private static extern int FreeConsole();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern int AttachConsole(uint process);
    private delegate int Handler(uint signal);
    private static readonly Handler Survive = _ => 1;
    [DllImport("kernel32.dll")] private static extern int SetConsoleCtrlHandler(Handler handler, int add);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern int GenerateConsoleCtrlEvent(uint signal, uint group);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32.dll")] private static extern int CloseHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern int GetConsoleScreenBufferInfo(nint output, out ScreenBufferInfo info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int ReadConsoleOutputCharacter(nint output, [Out] char[] text, uint length, uint coordinate, out uint read);
}
