#!/bin/bash
# The macOS half of "Verify every change" in AGENTS.md: build, managed checks, window tests in the GUI session, and the Native
# AOT publish with its size report. Needs the .NET SDK of global.json and the Xcode Command Line Tools (xcode-select --install).
set -euo pipefail
cd "$(dirname "$0")/../.."
dotnet build Helix.slnx -c Debug --nologo -v q
dotnet run --project tests/Helix.Tests --no-build
scripts/macos/window-tests.sh
scripts/macos/publish.sh
