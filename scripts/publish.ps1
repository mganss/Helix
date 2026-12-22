param([string]$WorkbenchOutput = 'artifacts/workbench',
    [string]$Runtime = $(if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') { 'win-arm64' } else { 'win-x64' }))
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
Push-Location $repo
try {
    & "$PSScriptRoot/embed-bridge.ps1" -Check
    & dotnet publish samples/HelloWorld/HelloWorld.csproj -c Release -r $Runtime -o artifacts/hello --nologo
    if ($LASTEXITCODE) { throw 'Native AOT publish failed.' }
    & dotnet publish samples/Minimal/Minimal.csproj -c Release -r $Runtime -o artifacts/minimal --nologo
    if ($LASTEXITCODE) { throw 'Minimal Native AOT publish failed.' }
    & dotnet publish samples/Workbench/Workbench.csproj -c Release -r $Runtime -o $WorkbenchOutput --nologo
    if ($LASTEXITCODE) { throw 'Workbench Native AOT publish failed.' }
    & dotnet publish samples/Showcase/Showcase.csproj -c Release -r $Runtime -o artifacts/showcase --nologo
    if ($LASTEXITCODE) { throw 'Showcase Native AOT publish failed.' }
    $exe = Get-Item artifacts/hello/HelloWorld.exe
    $minimal = Get-Item artifacts/minimal/Minimal.exe
    $workbench = Get-Item (Join-Path $WorkbenchOutput 'Workbench.exe')
    $workbenchLoader = Get-Item (Join-Path $WorkbenchOutput 'WebView2Loader.dll')
    $showcase = Get-Item artifacts/showcase/Showcase.exe
    $showcaseLoader = Get-Item artifacts/showcase/WebView2Loader.dll
    $loader = Get-Item artifacts/hello/WebView2Loader.dll
    $measurement = [ordered]@{ platform=$Runtime; minimalExecutableBytes=$minimal.Length; interactiveExecutableBytes=$exe.Length; workbenchExecutableBytes=$workbench.Length; showcaseExecutableBytes=$showcase.Length; customNativeHostBytes=0; microsoftLoaderBytes=$loader.Length; workbenchMicrosoftLoaderBytes=$workbenchLoader.Length; showcaseMicrosoftLoaderBytes=$showcaseLoader.Length; minimalPayloadBytes=($minimal.Length+$loader.Length); interactivePayloadBytes=($exe.Length+$loader.Length); workbenchPayloadBytes=($workbench.Length+$workbenchLoader.Length); showcasePayloadBytes=($showcase.Length+$showcaseLoader.Length); webViewRuntimeIncluded=$false }
    $measurement | ConvertTo-Json | Tee-Object -FilePath artifacts/size-report.json
} finally { Pop-Location }
