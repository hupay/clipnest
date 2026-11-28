$ErrorActionPreference = 'Stop'

try { Add-Type -AssemblyName System.Drawing.Common } catch { Add-Type -AssemblyName System.Drawing }

$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root 'src\ClipNest.App\Assets'
[System.IO.Directory]::CreateDirectory($outDir) | Out-Null
$icoPath = Join-Path $outDir 'ClipNest.ico'
$pngPath = Join-Path $outDir 'ClipNest-256.png'

function New-RoundedPath {
    param([int]$x, [int]$y, [int]$w, [int]$h, [int]$r)
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $d = [Math]::Max(1, $r * 2)
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconBitmap {
    param([int]$size)

    $bitmap = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $graphics.Clear([System.Drawing.Color]::Transparent)

    # 底板：圆角方格 + 深青渐变
    $pad = [Math]::Max(0, [int]($size * 0.02))
    $tileSize = $size - 2 * $pad
    $radius = [Math]::Max(1, [int]($tileSize * 0.24))
    $tile = New-RoundedPath $pad $pad $tileSize $tileSize $radius

    $p1 = [System.Drawing.Point]::new(0, 0)
    $p2 = [System.Drawing.Point]::new($size, $size)
    $c1 = [System.Drawing.Color]::FromArgb(255, 20, 148, 136)
    $c2 = [System.Drawing.Color]::FromArgb(255, 7, 58, 54)
    $gradient = [System.Drawing.Drawing2D.LinearGradientBrush]::new($p1, $p2, $c1, $c2)
    $graphics.FillPath($gradient, $tile)

    # 三张错位卡片，呼应产品里的「随手存 / 堆叠」
    $cardW = [int]($size * 0.40)
    $cardH = [int]($size * 0.46)
    $cardR = [Math]::Max(1, [int]($size * 0.085))
    $cards = @(
        @{ X = 0.14; Y = 0.31; A = 70 },
        @{ X = 0.24; Y = 0.22; A = 120 },
        @{ X = 0.34; Y = 0.13; A = 255 }
    )

    foreach ($card in $cards) {
        $cx = [int]($size * $card.X)
        $cy = [int]($size * $card.Y)
        $path = New-RoundedPath $cx $cy $cardW $cardH $cardR
        $brush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb([int]$card.A, 255, 255, 255))
        $graphics.FillPath($brush, $path)
        $brush.Dispose()
        $path.Dispose()
    }

    # 最前卡片上的两条文字线
    $lineBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 15, 118, 110))
    $lx = [int]($size * 0.39)
    $ly = [int]($size * 0.235)
    $lw = [Math]::Max(2, [int]($size * 0.22))
    $lh = [Math]::Max(1, [int]($size * 0.035))
    $gap = [Math]::Max(2, [int]($size * 0.075))
    $graphics.FillRectangle($lineBrush, $lx, $ly, $lw, $lh)
    $graphics.FillRectangle($lineBrush, $lx, $ly + $gap, [Math]::Max(1, [int]($lw * 0.62)), $lh)
    $lineBrush.Dispose()

    if ($size -ge 32) {
        $dotBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(220, 94, 234, 212))
        $dotSize = [Math]::Max(2, [int]($size * 0.05))
        $graphics.FillEllipse($dotBrush, [int]($size * 0.18), [int]($size * 0.52), $dotSize, $dotSize)
        $dotBrush.Dispose()
    }

    $gradient.Dispose()
    $tile.Dispose()
    $graphics.Dispose()
    return $bitmap
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = [System.Collections.Generic.List[byte[]]]::new()

foreach ($size in $sizes) {
    $bitmap = New-IconBitmap $size
    $stream = [System.IO.MemoryStream]::new()
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $images.Add($stream.ToArray())

    if ($size -eq 256) {
        $bitmap.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }

    $stream.Dispose()
    $bitmap.Dispose()
}

$file = [System.IO.File]::Create($icoPath)
$writer = [System.IO.BinaryWriter]::new($file)
$writer.Write([UInt16]0)
$writer.Write([UInt16]1)
$writer.Write([UInt16]$sizes.Count)

$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $size = $sizes[$i]
    $dimension = if ($size -ge 256) { 0 } else { $size }
    $writer.Write([Byte]$dimension)
    $writer.Write([Byte]$dimension)
    $writer.Write([Byte]0)
    $writer.Write([Byte]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]32)
    $writer.Write([UInt32]$images[$i].Length)
    $writer.Write([UInt32]$offset)
    $offset += $images[$i].Length
}

foreach ($image in $images) {
    $writer.Write([byte[]]$image)
}

$writer.Flush()
$writer.Close()
$file.Close()

Write-Output "ICO: $icoPath"
Write-Output "PNG: $pngPath"
