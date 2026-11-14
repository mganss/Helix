# Runs a command on a separate desktop that is never shown: its windows, dialogs and consoles stay off the user's screen.
#   ./scripts/hidden.ps1 ./scripts/window-tests.ps1
#   ./scripts/hidden.ps1 dotnet run --project tests/Helix.WindowTests -c Release
# Output streams here and the exit code is passed on. Ending this script ends everything the command started.
# Input through the operating system does not reach a hidden desktop, so the tests skip those checks (SKIP: lines) and the
# clipboard check: a hidden run is not full verification.
if ($args.Count -eq 0) { Write-Output 'Usage: ./scripts/hidden.ps1 <script.ps1 | program> [arguments]'; exit 2 }
$ErrorActionPreference = 'Stop'

if (-not ('HelixHiddenRun' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

public sealed class HelixHiddenRun : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo { public int Size; public string Reserved, Desktop, Title; public int X, Y, Width, Height, Columns, Rows, Fill, Flags; public short Show, Reserved2; public IntPtr Reserved3, Input, Output, Error; }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo { public IntPtr Process, Thread; public int ProcessId, ThreadId; }
    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimits { public long ProcessTime, JobTime; public uint Flags; public UIntPtr MinWorkingSet, MaxWorkingSet; public uint ActiveProcesses; public UIntPtr Affinity; public uint Priority, Scheduling; }
    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimits { public BasicLimits Basic; public ulong R1, R2, R3, R4, R5, R6; public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateJobObjectW(IntPtr security, string name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int type, ref ExtendedLimits info, int length);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processSecurity, IntPtr threadSecurity, bool inherit, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInfo info);
    [DllImport("kernel32.dll")] static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    IntPtr desktop, job, process;

    public HelixHiddenRun(string desktopName, string commandLine, string directory)
    {
        desktop = CreateDesktopW(desktopName, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000 /* GENERIC_ALL */, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateDesktop");
        // Closing the job ends every process in it: the command, its children, and build servers they started there.
        job = CreateJobObjectW(IntPtr.Zero, null);
        var limits = new ExtendedLimits();
        limits.Basic.Flags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if (job == IntPtr.Zero || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(ExtendedLimits)))) throw new Win32Exception(Marshal.GetLastWin32Error(), "job object");
        var startup = new StartupInfo { Size = Marshal.SizeOf(typeof(StartupInfo)), Desktop = @"WinSta0\" + desktopName };
        ProcessInfo info;
        // Suspended until it is in the job; CREATE_NO_WINDOW gives it a console without a window.
        if (!CreateProcessW(null, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, false, 0x00000004 | 0x08000000, IntPtr.Zero, directory, ref startup, out info))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcess");
        process = info.Process;
        if (!AssignProcessToJobObject(job, process)) { var error = Marshal.GetLastWin32Error(); TerminateProcess(process, 1); CloseHandle(info.Thread); throw new Win32Exception(error, "AssignProcessToJobObject"); }
        ResumeThread(info.Thread);
        CloseHandle(info.Thread);
    }

    public bool Wait(int milliseconds) { return WaitForSingleObject(process, (uint)milliseconds) == 0; }
    public int ExitCode { get { uint code; GetExitCodeProcess(process, out code); return (int)code; } }

    public void Dispose()
    {
        if (job != IntPtr.Zero) { CloseHandle(job); job = IntPtr.Zero; }
        if (process != IntPtr.Zero) { CloseHandle(process); process = IntPtr.Zero; }
        if (desktop != IntPtr.Zero) { CloseDesktop(desktop); desktop = IntPtr.Zero; }
    }
}
'@
}

function Quote([string]$value) {
    if ($value -ne '' -and $value -notmatch '[\s"]') { return $value }
    return '"' + ($value -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'
}
[string[]]$words = $args
if ($words[0] -like '*.ps1') {
    $shell = (Get-Process -Id $PID).Path # the PowerShell running this script
    $rest = if ($words.Count -gt 1) { $words[1..($words.Count - 1)] } else { @() }
    $words = @($shell, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Resolve-Path -LiteralPath $words[0]).Path) + $rest
}
$log = Join-Path ([IO.Path]::GetTempPath()) "helix-hidden-$PID.log"
# cmd redirects into a file this script follows; code page 65001 makes .NET and PowerShell write UTF-8 there.
$commandLine = 'cmd.exe /s /c "chcp 65001 >nul & ' + (($words | ForEach-Object { Quote $_ }) -join ' ') + ' > ' + (Quote $log) + ' 2>&1"'

$run = [HelixHiddenRun]::new("Helix-$PID", $commandLine, (Get-Location).ProviderPath)
$reader = $null
try {
    $decoder = [Text.Encoding]::UTF8.GetDecoder()
    $buffer = New-Object byte[] 65536
    $chars = New-Object char[] 65536
    $pending = ''
    while ($true) {
        $done = $run.Wait(200) # short waits, so Ctrl+C reaches this script
        if ($null -eq $reader -and (Test-Path -LiteralPath $log)) {
            $reader = [IO.FileStream]::new($log, 'Open', 'Read', 'ReadWrite, Delete')
        }
        if ($null -ne $reader) {
            while (($read = $reader.Read($buffer, 0, $buffer.Length)) -gt 0) {
                $pending += [string]::new($chars, 0, $decoder.GetChars($buffer, 0, $read, $chars, 0))
                $lines = $pending -split "`r?`n"
                $pending = $lines[-1]
                if ($lines.Count -gt 1) { $lines[0..($lines.Count - 2)] | Write-Output }
            }
        }
        if ($done) { break }
    }
    if ($pending) { Write-Output $pending }
    $code = $run.ExitCode
}
finally {
    $run.Dispose()
    if ($null -ne $reader) { $reader.Dispose() }
    Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
}
exit $code
