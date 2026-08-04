param(
    [string]$UnityRoot = 'H:\Board_game_download'
)

$ErrorActionPreference = 'Stop'
$hub = Join-Path $UnityRoot 'UnityHub\Unity Hub.exe'

if (-not (Test-Path -LiteralPath $hub)) {
    throw "Unity Hub not found: $hub"
}

# Some IDE terminals export this for their own Electron helpers. Unity Hub must run as an Electron app.
Remove-Item Env:ELECTRON_RUN_AS_NODE -ErrorAction SilentlyContinue
$env:TEMP = Join-Path $UnityRoot 'temp'
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Path $env:TEMP -Force | Out-Null
Start-Process -FilePath $hub -WorkingDirectory (Split-Path -Parent $hub)
