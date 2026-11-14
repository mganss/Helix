using System.Runtime.InteropServices;
using System.Security.Principal;
using Helix;
using Helix.Interop;
using Microsoft.Win32;

// Starting at sign-in, URL protocols, keeping the computer awake and the Recycle Bin, against the real registry and shell.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static partial class ShellChecks
{
    internal static void Run(Action<bool, string> check)
    {
        StartupChecks(check);
        ProtocolChecks(check);
        PowerRequestChecks(check);
        TrashChecks(check);
    }

    private static void StartupChecks(Action<bool, string> check)
    {
        var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath)!;
        using var run = Registry.CurrentUser.CreateSubKey(ShellIntegration.RunKey);
        using var approved = Registry.CurrentUser.CreateSubKey(ShellIntegration.ApprovedKey);
        var (savedRun, savedApproved) = (run.GetValue(name), approved.GetValue(name));
        try
        {
            Startup.Enabled = false;
            check(!Startup.Enabled && run.GetValue(name) is null, "Startup.Enabled = false removes the Run value.");
            Startup.Enable("--minimized");
            var command = $"\"{Environment.ProcessPath}\" --minimized";
            check(Startup.Enabled && (string?)run.GetValue(name) == command, "Startup.Enable writes the quoted executable and its arguments to the Run key.");
            Startup.Enabled = true;
            check((string?)run.GetValue(name) == command, "Setting Startup.Enabled to true keeps the arguments of an earlier Enable.");
            approved.SetValue(name, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary); // As Task Manager's Disable
            check(!Startup.Enabled, "Startup.Enabled is false after the user disabled the app in Task Manager.");
            Startup.Enabled = true;
            check(Startup.Enabled && approved.GetValue(name) is null && (string?)run.GetValue(name) == command, "Enabling again undoes Task Manager's Disable and keeps the arguments.");
            run.SetValue(name, @"""C:\Elsewhere\app.exe"" --minimized");
            check(!Startup.Enabled, "Startup.Enabled is false when the Run value starts another executable.");
            Startup.Enabled = true;
            check((string?)run.GetValue(name) == $"\"{Environment.ProcessPath}\"", "Enabling rewrites a Run value that starts another executable.");
            Startup.Enabled = false;
            check(!Startup.Enabled && run.GetValue(name) is null, "Disabling removes the Run value.");
        }
        finally
        {
            if (savedRun is null) run.DeleteValue(name, false); else run.SetValue(name, savedRun);
            if (savedApproved is null) approved.DeleteValue(name, false); else approved.SetValue(name, savedApproved, RegistryValueKind.Binary);
        }
        check(ShellIntegration.CommandFile(@"""C:\A b\c.exe"" -x") == @"C:\A b\c.exe" && ShellIntegration.CommandFile(@"C:\a\c.exe -x") == @"C:\a\c.exe",
            "Run commands are split into the executable, quoted or not, and its arguments.");
    }

    private static void ProtocolChecks(Action<bool, string> check)
    {
        foreach (var invalid in new[] { "", "1app", "my app", "app:", @"app\x", "äpp" })
        {
            var threw = false;
            try { Helix.Shell.UnregisterProtocol(invalid); } catch (ArgumentException) { threw = true; }
            try { Helix.Shell.RegisterProtocol(invalid); threw = false; } catch (ArgumentException) { }
            check(threw, $"'{invalid}' is refused as a URL scheme, so it can never name another key under Software\\Classes.");
        }
        const string scheme = "helix-tests.check+1";
        var key = @"Software\Classes\" + scheme;
        try
        {
            using (var stale = Registry.CurrentUser.CreateSubKey(key + @"\shell\open\ddeexec")) stale.SetValue("", "stale");
            Helix.Shell.RegisterProtocol("Helix-Tests.Check+1");
            using var registered = Registry.CurrentUser.OpenSubKey(key);
            using var command = Registry.CurrentUser.OpenSubKey(key + @"\shell\open\command");
            check(registered?.GetValue("URL Protocol") is "" && (string?)registered.GetValue("") == "URL:" + scheme
                && (string?)command?.GetValue("") == $"\"{Environment.ProcessPath}\" \"%1\"",
                "RegisterProtocol registers the lower-case scheme as a URL protocol that starts this executable with the link.");
            check(Registry.CurrentUser.OpenSubKey(key + @"\shell\open\ddeexec") is null, "RegisterProtocol drops an earlier registration's entries.");
            Helix.Shell.UnregisterProtocol(scheme);
            check(Registry.CurrentUser.OpenSubKey(key) is null, "UnregisterProtocol removes the scheme.");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(key, false); }
    }

    private static void PowerRequestChecks(Action<bool, string> check)
    {
        // ES_SYSTEM_REQUIRED (1) and ES_DISPLAY_REQUIRED (2) in the system's execution state reflect every process's requests.
        var before = ExecutionState();
        var awake = Desktop.PreventSleep("Helix tests");
        var held = ExecutionState();
        using (var display = Desktop.PreventSleep("Helix tests: display", keepDisplayOn: true))
            check((ExecutionState() & 3) == 3, "PreventSleep(keepDisplayOn: true) keeps the display on.");
        check((held & 1) != 0, $"PreventSleep keeps the computer awake (execution state {held:X}).");
        awake.Dispose();
        awake.Dispose();
        var after = ExecutionState();
        check((before & 3) != 0 || (after & 3) == 0, $"Disposing the requests lets the computer sleep again (execution state {before:X} -> {after:X}).");
        var threw = false;
        try { Desktop.PreventSleep(""); } catch (ArgumentException) { threw = true; }
        check(threw, "PreventSleep needs a reason.");
    }
    private static uint ExecutionState() => CallNtPowerInformation(16, 0, 0, out var state, 4) == 0 ? state : throw new InvalidOperationException("No execution state.");
    [LibraryImport("powrprof.dll")] private static partial uint CallNtPowerInformation(int level, nint input, uint inputLength, out uint output, uint outputLength);

    private static void TrashChecks(Action<bool, string> check)
    {
        // Not under %TEMP%, which the shell cannot resolve in some sandboxed shells.
        var folder = Path.Combine(AppContext.BaseDirectory, "trash-checks");
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        var file = Path.Combine(folder, $"trash ✓ {Guid.NewGuid():N}.txt");
        var directory = Path.Combine(folder, $"folder {Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(directory, "inner"));
        File.WriteAllText(file, "x");
        File.WriteAllText(Path.Combine(directory, "inner", "y.txt"), "y");
        try
        {
            Helix.Shell.MoveToTrash(file); // From this MTA thread: runs on a thread of its own.
            check(!File.Exists(file) && Recycled(file), "MoveToTrash moves a file to the Recycle Bin.");
            Exception? error = null;
            var sta = new Thread(() => { try { Helix.Shell.MoveToTrash(directory); } catch (Exception e) { error = e; } });
            sta.SetApartmentState(ApartmentState.STA);
            sta.Start(); sta.Join();
            check(error is null && !Directory.Exists(directory) && Recycled(directory), $"MoveToTrash moves a folder to the Recycle Bin from an STA thread. {error?.Message}");
            var threw = false;
            try { Helix.Shell.MoveToTrash(file); } catch (FileNotFoundException) { threw = true; }
            check(threw, "MoveToTrash throws FileNotFoundException for a missing file.");
        }
        finally
        {
            Purge(file); Purge(directory);
            Directory.Delete(folder, recursive: true);
        }
    }
    // $Recycle.Bin\<SID>\$I… records the original path (version 2: version, size, time, name length, name); $R… is the item.
    private static IEnumerable<string> Records(string path)
    {
        var bin = Path.Combine(Path.GetPathRoot(path)!, "$Recycle.Bin", WindowsIdentity.GetCurrent().User!.Value);
        foreach (var record in Directory.EnumerateFiles(bin, "$I*"))
        {
            var data = File.ReadAllBytes(record);
            if (data.Length > 28 && BitConverter.ToInt64(data, 0) == 2
                && string.Equals(System.Text.Encoding.Unicode.GetString(data, 28, data.Length - 28).TrimEnd('\0'), path, StringComparison.OrdinalIgnoreCase))
                yield return record;
        }
    }
    private static bool Recycled(string path) => Records(path).Any();
    private static void Purge(string path)
    {
        foreach (var record in Records(path).ToList())
        {
            var item = Path.Combine(Path.GetDirectoryName(record)!, "$R" + Path.GetFileName(record)[2..]);
            if (Directory.Exists(item)) Directory.Delete(item, recursive: true); else File.Delete(item);
            File.Delete(record);
        }
    }
}
