# Generates DeskInfo/Assets/DeskInfo.ico: a terracotta rounded square with two usage bars and a pace marker,
# the same motif as the app's window. Each size is drawn separately (pixel-snapped) rather than downscaled,
# so 16/20/24 px stay crisp. Entries are PNG-compressed (supported by Windows Vista and later).
#
#   pwsh -File tools/make-icon.ps1
param([string]$Out = (Join-Path $PSScriptRoot '..\DeskInfo\Assets\DeskInfo.ico'))

Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $d = [Math]::Min([Math]::Min($r * 2, $w), $h)
    if ($d -le 0) { $p.AddRectangle([System.Drawing.RectangleF]::new($x, $y, $w, $h)); return $p }
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconPng([int]$s) {
    $bmp = [System.Drawing.Bitmap]::new($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Background tile
    $inset = if ($s -ge 48) { [Math]::Round($s * 0.04) } else { 0 }
    $tile = $s - 2 * $inset
    $bg = New-RoundedPath $inset $inset $tile $tile ([Math]::Max(2, $tile * 0.2))
    $grad = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        [System.Drawing.PointF]::new(0, $inset), [System.Drawing.PointF]::new(0, $inset + $tile),
        [System.Drawing.Color]::FromArgb(255, 222, 140, 110), [System.Drawing.Color]::FromArgb(255, 178, 92, 60))
    $g.FillPath($grad, $bg)

    # Two usage bars (session / week) with a pace marker, pixel-snapped
    $barX = [Math]::Round($inset + $tile * 0.17)
    $barW = [Math]::Round($inset + $tile * 0.83) - $barX
    $barH = [Math]::Max(2, [Math]::Round($tile * 0.14))
    $rows = @(
        @{ Y = [Math]::Round($inset + $tile * 0.27); Fill = 0.78 },
        @{ Y = [Math]::Round($inset + $tile * 0.59); Fill = 0.42 }
    )
    $track = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(110, 255, 255, 255))
    $fill  = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
    $mark  = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 60, 36, 28))
    $markW = [Math]::Max(1, [Math]::Round($tile * 0.045))
    $markOver = if ($s -ge 32) { [Math]::Round($tile * 0.05) } else { 1 }
    $markX = $barX + [Math]::Round($barW * 0.58)
    foreach ($row in $rows) {
        $r = $barH / 2
        $p = New-RoundedPath $barX $row.Y $barW $barH $r; $g.FillPath($track, $p); $p.Dispose()
        $fw = [Math]::Max($barH, [Math]::Round($barW * $row.Fill))
        $p = New-RoundedPath $barX $row.Y $fw $barH $r; $g.FillPath($fill, $p); $p.Dispose()
        $g.SmoothingMode = 'None'
        $g.FillRectangle($mark, $markX, $row.Y - $markOver, $markW, $barH + 2 * $markOver)
        $g.SmoothingMode = 'AntiAlias'
    }

    $g.Dispose()
    $ms = [System.IO.MemoryStream]::new()
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($s in $sizes) { , (New-IconPng $s) }

New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$fs = [System.IO.File]::Create($Out)
$w = [System.IO.BinaryWriter]::new($fs)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)   # ICONDIR
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {                                    # ICONDIRENTRY
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$images[$i].Length); $w.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Dispose()
"Wrote $Out ($((Get-Item $Out).Length) bytes, sizes: $($sizes -join ', '))"
