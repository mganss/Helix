#!/bin/bash
# The Linux half of "Verify every change" in AGENTS.md: build, managed checks, generated signatures, window tests on a
# private Xvfb display, and the Native AOT publish with its size report. Run from WSL or any Linux with the packages below.
#   sudo apt install libgtk-4-dev libwebkitgtk-6.0-dev gir1.2-glib-2.0-dev clang zlib1g-dev xvfb xauth libxtst6
set -euo pipefail
cd "$(dirname "$0")/../.."
dotnet build Helix.slnx -c Debug --nologo -v q
env -u DISPLAY -u WAYLAND_DISPLAY dotnet run --project tests/Helix.Tests --no-build
dotnet run scripts/generate-gtk-abi.cs -- --check
scripts/linux/window-tests.sh
scripts/linux/publish.sh
