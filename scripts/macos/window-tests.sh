#!/bin/bash
# Runs tests/Helix.WindowTests in real Cocoa windows. It needs the user's GUI session (log in once; over ssh the windows open
# on the console's desktop) and keeps the display awake while it runs. Windows keep rendering behind the lock screen.
set -euo pipefail
cd "$(dirname "$0")/../.."
dotnet build tests/Helix.WindowTests -c Release --nologo -v q
exec caffeinate -d -i tests/Helix.WindowTests/bin/macos/Release/net10.0/Helix.WindowTests "$@"
