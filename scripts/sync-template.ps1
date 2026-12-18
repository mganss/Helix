$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
# The version CI builds with (CI_BUILD_VERSION), else the local one from Directory.Build.props.
$version = if ($env:CI_BUILD_VERSION) { $env:CI_BUILD_VERSION } else { ([xml](Get-Content (Join-Path $repo 'Directory.Build.props') -Raw)).SelectSingleNode('//CI_Build_Version').InnerText }
$source = Join-Path $repo 'samples/HelloWorld'
$destination = Join-Path $repo 'templates/helix'
New-Item -ItemType Directory -Force (Join-Path $destination 'assets') | Out-Null
foreach ($file in @('Program.cs','_ViewImports.cshtml','Main.cshtml','Counter.cshtml','Shell.cshtml','app.ico','assets/app.css')) {
    Copy-Item -LiteralPath (Join-Path $source $file) -Destination (Join-Path $destination $file)
}
$tools = Join-Path $destination '.config/dotnet-tools.json'
[IO.File]::WriteAllText($tools, ([IO.File]::ReadAllText($tools) -replace '"version": "[^"]+"', "`"version`": `"$version`""))
# A package reference imports Helix.targets (packed as Helix.UI.targets) by itself; the sample, with a project reference, imports it explicitly.
$project = [IO.File]::ReadAllText((Join-Path $source 'HelloWorld.csproj')).Replace('<ProjectReference Include="../../src/Helix/Helix.csproj" />', "<PackageReference Include=`"Helix.UI`" Version=`"$version`" />") -replace '\s*<Import Project="\.\./\.\./src/Helix/build/Helix\.targets" />', ''
[IO.File]::WriteAllText((Join-Path $destination 'HelloWorld.csproj'), $project)
$minimal = Join-Path $repo 'samples/Minimal'
$minimalTemplate = Join-Path $repo 'templates/helix-minimal'
foreach ($file in @('Program.cs','_ViewImports.cshtml','Main.cshtml')) {
    Copy-Item -LiteralPath (Join-Path $minimal $file) -Destination (Join-Path $minimalTemplate $file)
}
$project = [IO.File]::ReadAllText((Join-Path $minimal 'Minimal.csproj')).Replace('<ProjectReference Include="../../src/Helix/Helix.csproj" />', "<PackageReference Include=`"Helix.UI`" Version=`"$version`" />")
[IO.File]::WriteAllText((Join-Path $minimalTemplate 'Minimal.csproj'), $project)
