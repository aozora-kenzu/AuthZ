<#
.SYNOPSIS
    Generates custom AuthZ application icons (appicon.png and multi-size icon.ico)
    featuring a geometric GitHub Dark shield-and-keyhole emblem with OTP accent ring.
#>
param(
    [string]$OutputDir = (Join-Path $PSScriptRoot '..\src\AuthZ.App\Assets')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]($Radius * 2.0)
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc([float]($X + $Width - $d), $Y, $d, $d, 270, 90)
    $path.AddArc([float]($X + $Width - $d), [float]($Y + $Height - $d), $d, $d, 0, 90)
    $path.AddArc($X, [float]($Y + $Height - $d), $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-AuthZBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]$Size
    $pad = $s * 0.04
    $w = $s - ($pad * 2.0)
    $radius = $s * 0.22

    # Base GitHub Dark rounded square (#161b22 -> #0d1117)
    $bgPath = New-RoundedRectPath -X $pad -Y $pad -Width $w -Height $w -Radius $radius
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new(0, 0),
        [System.Drawing.PointF]::new(0, $s),
        [System.Drawing.Color]::FromArgb(255, 22, 27, 34),
        [System.Drawing.Color]::FromArgb(255, 13, 17, 23)
    )
    $g.FillPath($bgBrush, $bgPath)

    # Subtle GitHub Blue radial ambient glow
    $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glowRect = [System.Drawing.RectangleF]::new($s * 0.12, $s * 0.12, $s * 0.76, $s * 0.76)
    $glowPath.AddEllipse($glowRect)
    $glowBrush = New-Object System.Drawing.Drawing2D.PathGradientBrush($glowPath)
    $glowBrush.CenterColor = [System.Drawing.Color]::FromArgb(58, 88, 166, 255)
    $glowBrush.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 88, 166, 255))
    $g.FillPath($glowBrush, $glowPath)

    # Outer border (#30363d)
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 48, 54, 61), [Math]::Max(1.0, $s * 0.022))
    $g.DrawPath($borderPen, $bgPath)

    # Shield silhouette centered in canvas
    $shield = New-Object System.Drawing.Drawing2D.GraphicsPath
    $shield.AddPolygon(@(
        [System.Drawing.PointF]::new($s * 0.50, $s * 0.16),
        [System.Drawing.PointF]::new($s * 0.79, $s * 0.26),
        [System.Drawing.PointF]::new($s * 0.76, $s * 0.56),
        [System.Drawing.PointF]::new($s * 0.50, $s * 0.84),
        [System.Drawing.PointF]::new($s * 0.24, $s * 0.56),
        [System.Drawing.PointF]::new($s * 0.21, $s * 0.26)
    ))
    $shieldFill = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new($s * 0.21, $s * 0.16),
        [System.Drawing.PointF]::new($s * 0.79, $s * 0.84),
        [System.Drawing.Color]::FromArgb(255, 33, 38, 45),
        [System.Drawing.Color]::FromArgb(255, 13, 17, 23)
    )
    $g.FillPath($shieldFill, $shield)

    $shieldStrokeBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        [System.Drawing.PointF]::new($s * 0.20, $s * 0.16),
        [System.Drawing.PointF]::new($s * 0.80, $s * 0.84),
        [System.Drawing.Color]::FromArgb(255, 88, 166, 255),
        [System.Drawing.Color]::FromArgb(255, 63, 185, 80)
    )
    $shieldPen = New-Object System.Drawing.Pen($shieldStrokeBrush, [Math]::Max(1.5, $s * 0.042))
    $shieldPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPath($shieldPen, $shield)

    # OTP timer arc inside shield (green #3fb950 + blue #58a6ff)
    $ringSize = $s * 0.30
    $ringRect = [System.Drawing.RectangleF]::new(($s - $ringSize) / 2.0, $s * 0.33, $ringSize, $ringSize)
    $ringTrackPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(95, 48, 54, 61), [Math]::Max(1.2, $s * 0.036))
    $g.DrawEllipse($ringTrackPen, $ringRect)

    $ringActivePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 63, 185, 80), [Math]::Max(1.2, $s * 0.038))
    $ringActivePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $ringActivePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($ringActivePen, $ringRect, -90, 255)

    # Center keyhole dot + stem (#e6edf3)
    $dotSize = $s * 0.105
    $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 230, 237, 243))
    $g.FillEllipse($dotBrush, ($s - $dotSize) / 2.0, $s * 0.425, $dotSize, $dotSize)

    $stemPath = New-RoundedRectPath -X ($s * 0.468) -Y ($s * 0.50) -Width ($s * 0.064) -Height ($s * 0.14) -Radius ($s * 0.025)
    $stemBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 88, 166, 255))
    $g.FillPath($stemBrush, $stemPath)

    $stemBrush.Dispose()
    $stemPath.Dispose()
    $dotBrush.Dispose()
    $ringActivePen.Dispose()
    $ringTrackPen.Dispose()
    $shieldPen.Dispose()
    $shieldStrokeBrush.Dispose()
    $shieldFill.Dispose()
    $shield.Dispose()
    $borderPen.Dispose()
    $glowBrush.Dispose()
    $glowPath.Dispose()
    $bgBrush.Dispose()
    $bgPath.Dispose()
    $g.Dispose()
    return $bmp
}

function Write-MultiSizeIco {
    param(
        [string]$Path,
        [int[]]$Sizes
    )

    $pngStreams = New-Object System.Collections.Generic.List[byte[]]
    foreach ($sz in $Sizes) {
        $bmp = New-AuthZBitmap -Size $sz
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngStreams.Add($ms.ToArray())
        $ms.Dispose()
        $bmp.Dispose()
    }

    $fs = [System.IO.File]::Create($Path)
    $bw = New-Object System.IO.BinaryWriter($fs)

    # ICONDIR header
    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$Sizes.Count)

    $offset = 6 + (16 * $Sizes.Count)
    for ($i = 0; $i -lt $Sizes.Count; $i++) {
        $sz = $Sizes[$i]
        $data = $pngStreams[$i]
        $wByte = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
        $hByte = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
        $bw.Write($wByte)
        $bw.Write($hByte)
        $bw.Write([byte]0)
        $bw.Write([byte]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]32)
        $bw.Write([UInt32]$data.Length)
        $bw.Write([UInt32]$offset)
        $offset += $data.Length
    }

    foreach ($data in $pngStreams) {
        $bw.Write($data)
    }

    $bw.Dispose()
    $fs.Dispose()
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$pngPath = Join-Path $OutputDir 'appicon.png'
$icoPath = Join-Path $OutputDir 'icon.ico'

$pngBmp = New-AuthZBitmap -Size 512
$pngBmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$pngBmp.Dispose()

Write-MultiSizeIco -Path $icoPath -Sizes @(16, 24, 32, 48, 64, 128, 256)

Write-Host "Generated: $pngPath"
Write-Host "Generated: $icoPath"
