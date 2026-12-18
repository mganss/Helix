#!/bin/bash
# Publishes the samples with Native AOT for this Mac's architecture (osx-x64 or osx-arm64) into artifacts/macos and writes
# artifacts/macos/size-report.json. Native AOT links with the Xcode Command Line Tools (xcode-select --install).
set -euo pipefail
cd "$(dirname "$0")/../.."
rid=osx-$([[ "$(uname -m)" == arm64 ]] && echo arm64 || echo x64)
for sample in HelloWorld Minimal Workbench Showcase; do
  dotnet publish samples/$sample/$sample.csproj -c Release -r $rid -o artifacts/macos/$sample --nologo
done
size() { local file=$1; stat -f %z "$file"; }
minimal=$(size artifacts/macos/Minimal/Minimal)
interactive=$(size artifacts/macos/HelloWorld/HelloWorld)
workbench=$(size artifacts/macos/Workbench/Workbench)
showcase=$(size artifacts/macos/Showcase/Showcase)
macos=$(sw_vers -productVersion)
printf '{\n    "platform": "%s",\n    "macOS": "%s",\n    "minimalExecutableBytes": %s,\n    "interactiveExecutableBytes": %s,\n    "workbenchExecutableBytes": %s,\n    "showcaseExecutableBytes": %s,\n    "webViewRuntimeIncluded": false\n}\n' \
  "$rid" "$macos" "$minimal" "$interactive" "$workbench" "$showcase" > artifacts/macos/size-report.json
cat artifacts/macos/size-report.json
