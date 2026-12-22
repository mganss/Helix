#!/bin/bash
# Publishes the samples with Native AOT for this machine's architecture (linux-x64 or linux-arm64) into artifacts/linux and writes artifacts/linux/size-report.json.
# Binaries depend on the glibc of the machine that builds them: publish on the oldest Ubuntu you support.
set -euo pipefail
cd "$(dirname "$0")/../.."
rid=linux-$([[ "$(uname -m)" == aarch64 ]] && echo arm64 || echo x64)
for sample in HelloWorld Minimal Workbench Showcase; do
  dotnet publish samples/$sample/$sample.csproj -c Release -r $rid -o artifacts/linux/$sample --nologo
done
size() { local file=$1; stat -c %s "$file"; }
minimal=$(size artifacts/linux/Minimal/Minimal)
interactive=$(size artifacts/linux/HelloWorld/HelloWorld)
workbench=$(size artifacts/linux/Workbench/Workbench)
showcase=$(size artifacts/linux/Showcase/Showcase)
glibc=$(ldd --version 2>&1 | awk 'NR == 1 { print $NF }')
cat > artifacts/linux/size-report.json <<EOF
{
    "platform": "$rid",
    "glibc": "$glibc",
    "minimalExecutableBytes": $minimal,
    "interactiveExecutableBytes": $interactive,
    "workbenchExecutableBytes": $workbench,
    "showcaseExecutableBytes": $showcase,
    "webViewRuntimeIncluded": false
}
EOF
cat artifacts/linux/size-report.json
