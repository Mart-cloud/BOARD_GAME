param(
    [string]$ServerUrl = 'http://127.0.0.1:5080'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

dotnet run --project (Join-Path $projectRoot 'tests\BoardGame.IntegrationTests\BoardGame.IntegrationTests.csproj') -- $ServerUrl

