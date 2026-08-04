param(
    [string]$UnityRoot = 'H:\Board_game_download'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$editor = Join-Path $UnityRoot 'Editors\6000.3.21f1\Editor\Unity.exe'
$project = Join-Path $projectRoot 'client-unity'

if (-not (Test-Path -LiteralPath $editor)) {
    throw "Unity Editor not found: $editor"
}

$env:TEMP = Join-Path $UnityRoot 'temp'
$env:TMP = $env:TEMP
$env:UPM_CACHE_ROOT = Join-Path $UnityRoot 'UnityCache'
$env:UPM_NPM_CACHE_PATH = Join-Path $env:UPM_CACHE_ROOT 'npm'
$env:UPM_GIT_LFS_CACHE_PATH = Join-Path $env:UPM_CACHE_ROOT 'git-lfs'

New-Item -ItemType Directory -Path $env:TEMP, $env:UPM_CACHE_ROOT -Force | Out-Null
Start-Process -FilePath $editor -ArgumentList '-projectPath', $project
