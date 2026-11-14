param([string]$Executable = 'artifacts/workbench/Workbench.exe')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
Push-Location $repo
try {
    $path = if ([IO.Path]::IsPathRooted($Executable)) { $Executable } else { Join-Path $repo $Executable }
    & dotnet run --project tests/Helix.WorkbenchTests -c Release -- $path
    if ($LASTEXITCODE) { throw 'Workbench tests failed.' }
} finally { Pop-Location }
