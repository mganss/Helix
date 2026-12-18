# Packs the library, helix-probe and the templates, creates an app from each template against those packages and publishes it.
# The interactive app is then driven with helix-probe and hot reloaded; -PackageOnly stops after the publish (for CI without a desktop).
param([switch]$PackageOnly)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
# The version CI builds with (CI_BUILD_VERSION), else the local one from Directory.Build.props.
$version = if ($env:CI_BUILD_VERSION) { $env:CI_BUILD_VERSION } else { ([xml](Get-Content (Join-Path $repo 'Directory.Build.props') -Raw)).SelectSingleNode('//CI_Build_Version').InnerText }
Push-Location $repo
try {
    $runId = [Guid]::NewGuid().ToString('N')
    $env:DOTNET_CLI_HOME = Join-Path $repo ('artifacts/template-home-' + $runId)
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    # Otherwise the first run adds this run's tools folder to the user's PATH in the registry, once per run.
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
    & dotnet pack src/Helix/Helix.csproj -c Release -o artifacts/packages --nologo
    if ($LASTEXITCODE) { throw 'Library packaging failed.' }
    & dotnet pack tools/Helix.Probe/Helix.Probe.csproj -c Release -o artifacts/packages --nologo
    if ($LASTEXITCODE) { throw 'Probe packaging failed.' }
    & "$PSScriptRoot/sync-template.ps1"
    & dotnet pack templates/Helix.UI.Templates.csproj -c Release -o artifacts/packages --nologo
    if ($LASTEXITCODE) { throw 'Template packaging failed.' }
    & dotnet new install "./artifacts/packages/Helix.UI.Templates.$version.nupkg" --force
    if ($LASTEXITCODE) { throw 'Template installation failed.' }
    $feed = [Security.SecurityElement]::Escape((Join-Path $repo 'artifacts/packages'))
    $cache = [Security.SecurityElement]::Escape((Join-Path $env:USERPROFILE '.nuget/packages'))
    $isolatedPackages = Join-Path $env:DOTNET_CLI_HOME 'packages'
    $config = Join-Path $repo 'artifacts/template.nuget.config'
    [IO.File]::WriteAllText($config, "<configuration><packageSources><clear/><add key='local' value='$feed'/><add key='cache' value='$cache'/><add key='nuget.org' value='https://api.nuget.org/v3/index.json'/></packageSources><packageSourceMapping><packageSource key='local'><package pattern='Helix.UI'/><package pattern='Helix.Probe'/></packageSource><packageSource key='cache'><package pattern='*'/></packageSource><packageSource key='nuget.org'><package pattern='*'/></packageSource></packageSourceMapping></configuration>")
    foreach ($template in @('helix','helix-minimal')) {
        $name = if ($template -eq 'helix') { 'TemplateDemo' } else { 'TemplateMinimal' }
        $destination = "artifacts/template-test/$runId/$name"
        & dotnet new $template -n $name -o $destination --force
        if ($LASTEXITCODE) { throw 'Template creation failed.' }
        & dotnet restore "$destination/$name.csproj" -r win-x64 --configfile $config --packages $isolatedPackages
        if ($LASTEXITCODE) { throw 'Template restore failed.' }
        & dotnet publish "$destination/$name.csproj" -c Release -r win-x64 --no-restore -o "artifacts/template-publish/$name" --nologo
        if ($LASTEXITCODE) { throw 'Template publish failed.' }
        if ($template -eq 'helix' -and !$PackageOnly) {
            # An agent in a new app: restore helix-probe from the app's tool manifest and drive the published app with it.
            Push-Location $destination
            try {
                & dotnet tool restore --configfile $config
                if ($LASTEXITCODE) { throw 'Tool restore failed.' }
                $exe = Join-Path $repo "artifacts/template-publish/$name/$name.exe"
                $probe = & dotnet tool run helix-probe $exe fill '#name' Probe press Enter wait "document.querySelector('h1').textContent.includes('Probe')" true screenshot (Join-Path $repo 'artifacts/template-probe.png') diagnostics
                $probe | Write-Output
                if ($LASTEXITCODE) { throw 'helix-probe could not drive the template app.' }
                if ($probe -match '^(warning|error) ') { throw 'The template app reported diagnostics.' }
            } finally { Pop-Location }
            # Hot reload through the package's build targets: dotnet watch applies view, handler and stylesheet edits to the
            # running app. Its restore needs the same feed and package folder, given only to that process.
            Copy-Item $config (Join-Path $destination 'nuget.config')
            & dotnet build tests/Helix.Smoke -c Release --nologo -v q
            if ($LASTEXITCODE) { throw 'Smoke test build failed.' }
            $packages = $env:NUGET_PACKAGES
            $env:NUGET_PACKAGES = $isolatedPackages
            try { & dotnet run --project tests/Helix.Smoke -c Release --no-build -- --hot-reload $destination }
            finally { $env:NUGET_PACKAGES = $packages }
            if ($LASTEXITCODE) { throw 'Hot reload of the template app failed.' }
        }
    }
} finally {
    # Each run's CLI home (with its package folder) and generated apps would otherwise pile up in artifacts.
    if ($runId) {
        foreach ($folder in @($env:DOTNET_CLI_HOME, (Join-Path $repo "artifacts/template-test/$runId"))) {
            if ($folder -and (Test-Path $folder)) { Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue }
        }
    }
    Pop-Location
}


