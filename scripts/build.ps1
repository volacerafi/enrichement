# Builds Windowpane into dist\. Needs the .NET 10 SDK; no admin rights.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

Push-Location $root
try {
    & $dotnet restore Windowpane.slnx --locked-mode
    if ($LASTEXITCODE) { throw 'restore failed' }
    foreach ($project in 'src\Windowpane.App', 'src\Windowpane.Mcp') {
        & $dotnet publish $project --no-restore -c Release -o dist
        if ($LASTEXITCODE) { throw "$project did not build (is Windowpane still running?)" }
    }
}
finally { Pop-Location }
Write-Host "Ready: $(Join-Path $root 'dist\Windowpane.exe')"
