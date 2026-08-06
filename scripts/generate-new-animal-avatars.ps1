Add-Type -AssemblyName System.Drawing

$outputDirectory = Join-Path $PSScriptRoot '..\src\BoardGame.Server\wwwroot\assets\avatars'
$pixelSize = 4

function New-PixelAvatar {
    param(
        [string]$Name,
        [hashtable]$Palette,
        [string[]]$Rows
    )

    if ($Rows.Count -ne 16 -or $Rows.Where({ $_.Length -ne 16 }).Count -gt 0) {
        throw "$Name must use a 16 by 16 pixel grid."
    }

    $bitmap = [System.Drawing.Bitmap]::new(64, 64, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.Clear([System.Drawing.Color]::Transparent)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::None
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor

    for ($y = 0; $y -lt 16; $y++) {
        for ($x = 0; $x -lt 16; $x++) {
            $key = [string]$Rows[$y][$x]
            if ($key -eq '.') { continue }
            $brush = [System.Drawing.SolidBrush]::new(
                [System.Drawing.ColorTranslator]::FromHtml($Palette[$key]))
            $graphics.FillRectangle($brush, $x * $pixelSize, $y * $pixelSize, $pixelSize, $pixelSize)
            $brush.Dispose()
        }
    }

    $path = Join-Path $outputDirectory "$Name.png"
    $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose()
    $bitmap.Dispose()
}

New-PixelAvatar -Name 'capybara' -Palette @{
    D = '#222733'; F = '#94623f'; L = '#c28a58'; S = '#d7aa73'; N = '#34272a'
} -Rows @(
    '................',
    '...DD......DD...',
    '..DFFDDDDDDFFD..',
    '.DFFFFFFFFFFFFD.',
    'DFFFFFFFFFFFFFFD',
    'DFFLLFFFFFFLLFFD',
    'DFFFFFFFFFFFFFFD',
    'DFFFFSSSSSSFFFFD',
    'DFFFSSSSSSFFFFFD',
    'DFFFSSSNSSFFFFFD',
    'DFFFSSSSSSFFFFFD',
    '.DFFFFFFFFFFFFD.',
    '..DFFFFFFFFFFD..',
    '...DDFFFFFFDD...',
    '.....DDDDDD.....',
    '................'
)

New-PixelAvatar -Name 'penguin' -Palette @{
    D = '#202631'; P = '#344454'; W = '#edf0e7'; O = '#e8a13b'
} -Rows @(
    '................',
    '.....DDDDDD.....',
    '...DDPPPPPPDD...',
    '..DPPPPPPPPPPD..',
    '.DPPPWWWWWWPPPD.',
    'DPPPWWWWWWWWPPPD',
    'DPPPWWDWWDWWPPPD',
    'DPPPWWWWWWWWPPPD',
    'DPPPWWWOOOWWPPPD',
    'DPPPWWWWWWWWPPPD',
    'DPPPPWWWWWWPPPPD',
    'DPPPPWWWWWWPPPPD',
    '.DPPPWWWWWWPPPD.',
    '..DDPPPPPPPPDD..',
    '...OO......OO...',
    '................'
)

New-PixelAvatar -Name 'rabbit' -Palette @{
    D = '#252a35'; G = '#858a96'; P = '#e49aaa'; W = '#e9e6dc'; N = '#5a3540'
} -Rows @(
    '..DDD......DDD..',
    '.DGGGD....DGGGD.',
    '.DGPGD....DGPGD.',
    '.DGPGD....DGPGD.',
    '..DGGD....DGGD..',
    '.DGGGDDDDDDGGGD.',
    'DGGGGGGGGGGGGGGD',
    'DGGGGDGGGGDGGGGD',
    'DGGGGGGGGGGGGGGD',
    'DGGGWWWWWWWWGGGD',
    'DGGGWWWNNWWWGGGD',
    'DGGGWWWWWWWWGGGD',
    '.DGGGGGGGGGGGGD.',
    '..DGGGGGGGGGGD..',
    '...DDGGGGGGDD...',
    '.....DDDDDD.....'
)

New-PixelAvatar -Name 'cockroach' -Palette @{
    D = '#27242a'; B = '#795038'; A = '#b47a43'
} -Rows @(
    '..D..........D..',
    '...D........D...',
    '....D......D....',
    '.....DDDDDD.....',
    '...DDBBBBBBDD...',
    '..DDBBAAAABBDD..',
    'DD.DBBBDBBBBD.DD',
    '.DDDDBBAABBDDDD.',
    '..DDBBBDBBBBDD..',
    'DD.DBBAAAABBD.DD',
    '.DDDDBBDBBDDDD..',
    '..DDBBAAAABBDD..',
    'DD.DBBBDBBBBD.DD',
    '...DDBBBBBBDD...',
    '....DDDDDDDD....',
    '................'
)
