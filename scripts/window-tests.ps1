$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
# Opens a real WebView2 window, drives the bridge, and exits with 0 on success.
& dotnet run --project (Join-Path $repo 'tests/Helix.WindowTests') -c Release
if ($LASTEXITCODE) { throw 'Window tests failed.' }
# Ctrl+C (sent as Ctrl+Break) in a console app's console closes its window properly.
& dotnet run --project (Join-Path $repo 'tests/Helix.Smoke') -c Release -- --ctrl-c (Join-Path $repo 'tests/Helix.WindowTests/bin/Release/net10.0/Helix.WindowTests.exe') --manual
if ($LASTEXITCODE) { throw 'Console close test failed.' }
# A real OLE drag from another process, with real mouse input, drops files on the page. It moves the cursor for a few seconds.
& dotnet run --project (Join-Path $repo 'tests/Helix.Smoke') -c Release -- --drag (Join-Path $repo 'tests/Helix.WindowTests/bin/Release/net10.0/Helix.WindowTests.exe')
if ($LASTEXITCODE) { throw 'Drag test failed.' }
# Files dragged out of the page with the real mouse reach an OLE drop target in another process.
& dotnet run --project (Join-Path $repo 'tests/Helix.Smoke') -c Release -- --drag-out (Join-Path $repo 'tests/Helix.WindowTests/bin/Release/net10.0/Helix.WindowTests.exe')
if ($LASTEXITCODE) { throw 'Drag-out test failed.' }
