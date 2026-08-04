param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$webOutput = Join-Path $ProjectRoot 'src\BoardGame.Server\wwwroot\assets\avatars'
$unityOutput = Join-Path $ProjectRoot 'client-unity\Assets\Resources\Avatars'
New-Item -ItemType Directory -Path $webOutput, $unityOutput -Force | Out-Null

$scale = 4
$ink = '#17202A'
$paper = '#FFF4D6'
$white = '#FFFFFF'

function Brush([string]$color) {
    return [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml($color))
}

function Rect($graphics, [string]$color, [int]$x, [int]$y, [int]$width, [int]$height) {
    $brush = Brush $color
    try { $graphics.FillRectangle($brush, $x * $scale, $y * $scale, $width * $scale, $height * $scale) }
    finally { $brush.Dispose() }
}

function Poly($graphics, [string]$color, [int[][]]$points) {
    $brush = Brush $color
    $scaled = @($points | ForEach-Object { [System.Drawing.Point]::new($_[0] * $scale, $_[1] * $scale) })
    try { $graphics.FillPolygon($brush, $scaled) }
    finally { $brush.Dispose() }
}

function Eyes($graphics, [int]$leftX, [int]$rightX, [int]$y) {
    Rect $graphics $white $leftX $y 2 2
    Rect $graphics $white $rightX $y 2 2
    Rect $graphics $ink ($leftX + 1) ($y + 1) 1 1
    Rect $graphics $ink ($rightX + 1) ($y + 1) 1 1
}

function Backdrop($graphics, [string]$outer, [string]$inner) {
    Rect $graphics $outer 3 0 10 16
    Rect $graphics $outer 1 2 14 12
    Rect $graphics $outer 0 4 16 8
    Rect $graphics $inner 3 1 10 14
    Rect $graphics $inner 2 3 12 10
    Rect $graphics $inner 1 5 14 6
}

function Draw-Avatar([string]$id) {
    $bitmap = [System.Drawing.Bitmap]::new(64, 64, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.Clear([System.Drawing.Color]::Transparent)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::None
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor

    switch ($id) {
        'snake' {
            Backdrop $graphics '#24443D' '#35665A'
            Rect $graphics $ink 4 3 7 4; Rect $graphics '#63C174' 5 4 5 2
            Eyes $graphics 6 9 4
            Rect $graphics $ink 8 6 4 3; Rect $graphics '#63C174' 9 6 2 2
            Rect $graphics $ink 5 8 7 3; Rect $graphics '#63C174' 6 9 5 1
            Rect $graphics $ink 4 10 3 3; Rect $graphics '#63C174' 5 10 1 2
            Rect $graphics $ink 5 12 7 2; Rect $graphics '#63C174' 6 12 5 1
            Rect $graphics '#F06A65' 3 5 2 1
        }
        'crab' {
            Backdrop $graphics '#3D3148' '#61496A'
            Rect $graphics $ink 4 6 8 6; Rect $graphics '#F05A56' 5 7 6 4
            Rect $graphics $ink 2 5 3 3; Rect $graphics '#F05A56' 1 3 3 3; Rect $graphics '#F05A56' 2 6 2 1
            Rect $graphics $ink 11 5 3 3; Rect $graphics '#F05A56' 12 3 3 3; Rect $graphics '#F05A56' 12 6 2 1
            Eyes $graphics 5 9 7
            Rect $graphics $ink 3 12 2 2; Rect $graphics $ink 6 12 2 2; Rect $graphics $ink 9 12 2 2; Rect $graphics $ink 12 12 2 2
        }
        'horse' {
            Backdrop $graphics '#294457' '#3D6B7A'
            Poly $graphics $ink @(@(4,5),@(5,1),@(7,4),@(11,3),@(12,6),@(11,14),@(5,14),@(4,5))
            Rect $graphics '#A9683F' 5 5 6 8; Rect $graphics '#D9955E' 6 6 4 6
            Rect $graphics $ink 4 3 2 6; Rect $graphics '#3B2A25' 4 4 1 4
            Eyes $graphics 6 9 7
            Rect $graphics $paper 7 11 3 1; Rect $graphics $ink 6 13 1 1; Rect $graphics $ink 10 13 1 1
        }
        'donkey' {
            Backdrop $graphics '#3E3A52' '#625C78'
            Rect $graphics $ink 4 1 3 6; Rect $graphics $ink 9 1 3 6
            Rect $graphics '#9DA3AA' 5 2 1 4; Rect $graphics '#9DA3AA' 10 2 1 4
            Rect $graphics $ink 4 5 8 9; Rect $graphics '#8E969F' 5 6 6 7
            Rect $graphics '#CED2D4' 6 10 4 3; Eyes $graphics 5 9 7
            Rect $graphics $ink 6 12 1 1; Rect $graphics $ink 9 12 1 1
        }
        'camel' {
            Backdrop $graphics '#51412B' '#80633A'
            Rect $graphics $ink 2 8 12 5; Rect $graphics '#D7A85C' 3 9 10 3
            Rect $graphics $ink 4 5 4 5; Rect $graphics $ink 8 4 4 6
            Rect $graphics '#D7A85C' 5 6 2 3; Rect $graphics '#D7A85C' 9 5 2 4
            Rect $graphics $ink 11 2 4 8; Rect $graphics '#D7A85C' 12 3 2 6
            Rect $graphics $white 12 4 1 1; Rect $graphics $ink 3 12 2 3; Rect $graphics $ink 11 12 2 3
        }
        'crocodile' {
            Backdrop $graphics '#273E43' '#3C6261'
            Rect $graphics $ink 1 6 14 6; Rect $graphics '#5BAA62' 2 7 12 4
            Rect $graphics '#78C86F' 2 7 8 2; Rect $graphics $paper 10 10 1 1; Rect $graphics $paper 12 10 1 1
            Rect $graphics $white 9 6 2 2; Rect $graphics $ink 10 7 1 1
            Rect $graphics $ink 2 4 2 3; Rect $graphics $ink 5 5 2 2; Rect $graphics $ink 8 4 2 3
        }
        'shark' {
            Backdrop $graphics '#173E5B' '#245D7E'
            Poly $graphics $ink @(@(1,8),@(5,4),@(10,4),@(14,2),@(13,7),@(15,10),@(10,10),@(6,13),@(5,10),@(1,8))
            Poly $graphics '#5EA9C9' @(@(2,8),@(6,5),@(11,5),@(13,4),@(12,8),@(14,9),@(9,9),@(6,11),@(6,9),@(2,8))
            Rect $graphics $white 8 6 2 2; Rect $graphics $ink 9 7 1 1
            Rect $graphics $paper 10 9 3 1
        }
        'cat' {
            Backdrop $graphics '#40334F' '#655079'
            Poly $graphics $ink @(@(3,6),@(3,2),@(6,4),@(10,4),@(13,2),@(13,12),@(11,14),@(5,14),@(3,12),@(3,6))
            Poly $graphics '#D98B45' @(@(4,6),@(4,4),@(6,5),@(10,5),@(12,4),@(12,11),@(10,13),@(6,13),@(4,11),@(4,6))
            Eyes $graphics 5 9 7
            Rect $graphics '#F3A0A8' 7 9 2 1; Rect $graphics $ink 8 10 1 2
            Rect $graphics $paper 1 9 4 1; Rect $graphics $paper 11 9 4 1
        }
        'dog' {
            Backdrop $graphics '#29434C' '#446A70'
            Rect $graphics $ink 2 4 4 8; Rect $graphics $ink 10 4 4 8
            Rect $graphics '#74472E' 3 5 2 6; Rect $graphics '#74472E' 11 5 2 6
            Rect $graphics $ink 4 3 8 11; Rect $graphics '#C98752' 5 4 6 9
            Eyes $graphics 5 9 6
            Rect $graphics $paper 6 9 4 3; Rect $graphics $ink 7 9 2 2; Rect $graphics '#F08B8B' 7 12 2 1
        }
        'butterfly' {
            Backdrop $graphics '#3F3157' '#644A7C'
            Rect $graphics $ink 7 3 2 11; Rect $graphics '#F2C14E' 7 5 2 7
            Rect $graphics $ink 2 3 5 9; Rect $graphics $ink 9 3 5 9
            Rect $graphics '#E95D8F' 3 4 3 7; Rect $graphics '#62C6D4' 10 4 3 7
            Rect $graphics $paper 4 5 1 2; Rect $graphics $paper 11 5 1 2
            Rect $graphics $ink 5 1 1 3; Rect $graphics $ink 10 1 1 3
        }
        'sheep' {
            Backdrop $graphics '#385046' '#567566'
            Rect $graphics $ink 3 3 10 10
            Rect $graphics $white 4 2 3 3; Rect $graphics $white 7 1 3 3; Rect $graphics $white 10 2 3 3
            Rect $graphics $white 2 5 3 4; Rect $graphics $white 11 5 3 4
            Rect $graphics '#B7A78F' 5 5 6 8; Eyes $graphics 5 9 7
            Rect $graphics $ink 7 10 2 2
        }
        'cow' {
            Backdrop $graphics '#34404B' '#52616E'
            Poly $graphics $paper @(@(2,4),@(5,5),@(11,5),@(14,4),@(12,7),@(12,13),@(4,13),@(4,7),@(2,4))
            Rect $graphics $ink 3 3 3 2; Rect $graphics $ink 10 3 3 2
            Rect $graphics '#40352F' 5 5 3 4; Rect $graphics '#40352F' 10 7 2 3
            Eyes $graphics 5 9 7
            Rect $graphics '#E7A4A0' 5 10 6 3; Rect $graphics $ink 6 11 1 1; Rect $graphics $ink 9 11 1 1
        }
        'elephant' {
            Backdrop $graphics '#2E405D' '#465E83'
            Rect $graphics $ink 1 4 5 9; Rect $graphics $ink 10 4 5 9
            Rect $graphics '#8493A8' 2 5 3 7; Rect $graphics '#8493A8' 11 5 3 7
            Rect $graphics $ink 4 3 8 10; Rect $graphics '#9AA9BC' 5 4 6 8
            Eyes $graphics 5 9 6
            Rect $graphics $ink 7 9 3 6; Rect $graphics '#9AA9BC' 8 9 1 5; Rect $graphics '#9AA9BC' 9 13 2 1
        }
        'tiger' {
            Backdrop $graphics '#49352A' '#724C32'
            Poly $graphics $ink @(@(3,5),@(3,2),@(6,4),@(10,4),@(13,2),@(13,12),@(11,14),@(5,14),@(3,12),@(3,5))
            Rect $graphics '#F09536' 4 5 8 7; Rect $graphics '#F09536' 5 12 6 1
            Rect $graphics $ink 7 4 2 4; Rect $graphics $ink 4 6 2 1; Rect $graphics $ink 10 6 2 1
            Eyes $graphics 5 9 7
            Rect $graphics $paper 6 9 4 3; Rect $graphics $ink 7 9 2 1
        }
        'zebra' {
            Backdrop $graphics '#303C44' '#4C5C63'
            Rect $graphics $ink 4 1 3 6; Rect $graphics $ink 9 1 3 6
            Rect $graphics $paper 5 2 1 4; Rect $graphics $paper 10 2 1 4
            Rect $graphics $ink 4 4 8 10; Rect $graphics $paper 5 5 6 8
            Rect $graphics $ink 5 5 2 2; Rect $graphics $ink 9 7 2 2; Rect $graphics $ink 5 9 2 2
            Eyes $graphics 5 9 7
            Rect $graphics $ink 6 12 1 1; Rect $graphics $ink 9 12 1 1
        }
        'gorilla' {
            Backdrop $graphics '#34343C' '#52515C'
            Rect $graphics $ink 2 5 12 8; Rect $graphics '#343239' 3 4 10 9
            Rect $graphics '#665E5B' 5 5 6 8; Rect $graphics '#8B7D76' 5 9 6 3
            Rect $graphics $ink 4 3 3 4; Rect $graphics $ink 9 3 3 4
            Eyes $graphics 5 9 7
            Rect $graphics $ink 6 10 1 1; Rect $graphics $ink 9 10 1 1; Rect $graphics $ink 6 12 4 1
        }
    }

    $path = Join-Path $webOutput ($id + '.png')
    try { $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png) }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
    Copy-Item -LiteralPath $path -Destination (Join-Path $unityOutput ($id + '.png')) -Force
}

$avatars = @(
    'snake', 'crab', 'horse', 'donkey', 'camel', 'crocodile', 'shark', 'cat',
    'dog', 'butterfly', 'sheep', 'cow', 'elephant', 'tiger', 'zebra', 'gorilla'
)

foreach ($avatar in $avatars) { Draw-Avatar $avatar }
Write-Output "Generated $($avatars.Count) pixel avatars in $webOutput and $unityOutput."
