param(
    [ValidateSet('Windows', 'Android', 'iOS')]
    [string]$Target = 'Windows',
    [string]$UnityRoot = 'H:\Board_game_download'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$editor = Join-Path $UnityRoot 'Editors\6000.3.21f1\Editor\Unity.exe'
$project = Join-Path $projectRoot 'client-unity'
$logDirectory = Join-Path $UnityRoot 'logs'
$log = Join-Path $logDirectory ("build-{0}.log" -f $Target.ToLowerInvariant())
$methods = @{
    Windows = 'BoardGame.Client.Editor.BoardGameBuild.BuildWindows'
    Android = 'BoardGame.Client.Editor.BoardGameBuild.BuildAndroid'
    iOS = 'BoardGame.Client.Editor.BoardGameBuild.BuildIos'
}

if (-not (Test-Path -LiteralPath $editor)) {
    throw "Unity Editor not found: $editor"
}

$env:TEMP = Join-Path $UnityRoot 'temp'
$env:TMP = $env:TEMP
$env:UPM_CACHE_ROOT = Join-Path $UnityRoot 'UnityCache'
$env:UPM_NPM_CACHE_PATH = Join-Path $env:UPM_CACHE_ROOT 'npm'
$env:UPM_GIT_LFS_CACHE_PATH = Join-Path $env:UPM_CACHE_ROOT 'git-lfs'

New-Item -ItemType Directory -Path $env:TEMP, $env:UPM_CACHE_ROOT, $logDirectory -Force | Out-Null
$arguments = @(
    '-batchmode'
    '-nographics'
    '-quit'
    '-projectPath', $project
    '-executeMethod', $methods[$Target]
    '-logFile', $log
)
$process = Start-Process -FilePath $editor -ArgumentList $arguments -WindowStyle Hidden -PassThru
$process.WaitForExit()
$process.Refresh()

if ($process.ExitCode -ne 0) {
    Get-Content -LiteralPath $log -Tail 120
    throw "Unity $Target build failed with exit code $($process.ExitCode)."
}

Get-Content -LiteralPath $log -Tail 40
