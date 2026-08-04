param(
    [ValidateRange(1024, 65535)]
    [int]$Port = 5080
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:ASPNETCORE_URLS = "http://0.0.0.0:$Port"

dotnet run --project (Join-Path $projectRoot 'src\BoardGame.Server\BoardGame.Server.csproj')

