$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

dotnet build (Join-Path $projectRoot 'BoardGame.sln')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

dotnet run --project (Join-Path $projectRoot 'tests\BoardGame.Tests\BoardGame.Tests.csproj') --no-build
exit $LASTEXITCODE
