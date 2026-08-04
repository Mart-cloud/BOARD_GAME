$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$outputPath = Join-Path $projectRoot 'deploy\output\server'
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

dotnet publish `
    (Join-Path $projectRoot 'src\BoardGame.Server\BoardGame.Server.csproj') `
    --configuration Release `
    --runtime win-x64 `
    --self-contained false `
    --output $outputPath

Write-Host "Published server: $outputPath"

