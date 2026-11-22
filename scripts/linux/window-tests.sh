#!/bin/bash
# Runs tests/Helix.WindowTests in real GTK windows on a private Xvfb display, so the desktop stays free. GDK uses X11 there,
# which lets helix-probe and the checks inject real input with XTest. The X11 checks start openbox, when it is installed, for
# the keep-above and attention requests that need a window manager.
set -euo pipefail
cd "$(dirname "$0")/../.."
dotnet build tests/Helix.WindowTests -c Release --nologo -v q
exec env -u WAYLAND_DISPLAY -u DISPLAY GDK_BACKEND=x11 xvfb-run -a -s '-screen 0 1600x1000x24' \
  tests/Helix.WindowTests/bin/linux/Release/net10.0/Helix.WindowTests "$@"
