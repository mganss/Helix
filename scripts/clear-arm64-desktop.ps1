# Clears the desktop of GitHub's windows-11-arm runner for the window tests, which need the foreground. For CI only: it stops
# processes and blocks wsl.exe on the machine it runs on.
param([switch]$KeepWsl)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'This script is only for GitHub Actions runners.' }

# The image starts "wsl.exe --update" again about every 90 s, each time in a new terminal window that takes the foreground and
# with it the keys the tests type. With a debugger set, Windows starts that instead of wsl.exe; systray.exe exits at once.
if (-not $KeepWsl) {
    $options = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\wsl.exe'
    $null = New-Item $options -Force
    Set-ItemProperty $options Debugger "$env:windir\System32\systray.exe"
    Get-Process wsl -ErrorAction SilentlyContinue | ForEach-Object { "stopping wsl.exe ($($_.Id))"; Stop-Process $_ -Force -ErrorAction Continue }
}

Add-Type -Namespace Ci -Name Window -MemberDefinition @"
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int size);
"@
# The image can also start with sign-in and search windows that keep the foreground.
$window = [IntPtr]::Zero
while (($window = [Ci.Window]::FindWindowEx([IntPtr]::Zero, $window, [NullString]::Value, 'Microsoft account')) -ne [IntPtr]::Zero) {
    $owner = [uint32]0
    $null = [Ci.Window]::GetWindowThreadProcessId($window, [ref]$owner)
    $process = Get-Process -Id $owner -ErrorAction SilentlyContinue
    "sign-in window $window of $($process.ProcessName) ($owner)"
    if ($process -and $process.ProcessName -ne 'explorer') { Stop-Process -Id $owner -Force -ErrorAction Continue }
}
# Stopping the search panel's process brings the panel back later, so dismiss it with Escape, and wait until no panel has been
# in front for 15 s.
$quiet = 0
foreach ($attempt in 1..20) {
    Start-Sleep 3
    $front = [Ci.Window]::GetForegroundWindow()
    $text = [Text.StringBuilder]::new(256)
    $null = [Ci.Window]::GetWindowText($front, $text, 256)
    $owner = [uint32]0
    $null = [Ci.Window]::GetWindowThreadProcessId($front, [ref]$owner)
    $name = (Get-Process -Id $owner -ErrorAction SilentlyContinue).ProcessName
    "in front: '$text' of $name"
    if ($name -in 'SearchHost', 'WWAHost', 'StartMenuExperienceHost') {
        $quiet = 0
        [Ci.Window]::keybd_event(0x1B, 0, 0, [UIntPtr]::Zero)
        [Ci.Window]::keybd_event(0x1B, 0, 2, [UIntPtr]::Zero)
    }
    elseif (++$quiet -eq 5) { break }
}
