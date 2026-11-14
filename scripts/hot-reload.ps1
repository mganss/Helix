$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
# Runs `dotnet watch` on samples/HelloWorld and edits its views, a handler and its stylesheet while it runs (restored afterwards).
# Opens the sample's window; run it through ./scripts/hidden.ps1 to keep it off the screen.
& dotnet run --project (Join-Path $repo 'tests/Helix.Smoke') -c Release -- --hot-reload (Join-Path $repo 'samples/HelloWorld')
if ($LASTEXITCODE) { throw 'Hot reload test failed.' }
