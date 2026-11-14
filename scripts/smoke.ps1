param([string]$Executable = 'artifacts/hello/HelloWorld.exe', [switch]$Resize)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$path = if ([IO.Path]::IsPathRooted($Executable)) { $Executable } else { Join-Path $repo $Executable }
$path = (Resolve-Path -LiteralPath $path).Path
# The app runs unmodified; tests/Helix.Smoke drives it from outside through helix-probe (DevTools Protocol + Win32).
[string[]]$arguments = @($path)
if ($Resize) { $arguments += '--resize' }
$output = & dotnet run --project (Join-Path $repo 'tests/Helix.Smoke') -c Release -- @arguments
$output | Write-Output
if ($LASTEXITCODE) { throw 'Smoke test failed.' }
