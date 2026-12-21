param(
    [string]$OutputPath
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$projectDir = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $projectDir 'assets\legend.ico'
}
$outputDir = Split-Path -Parent $OutputPath
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null

function New-RoundedRectPath {
    param([float]$X, [float]$Y, [float]$Width, [float]$Height, [float]$Radius)

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $diameter = $Radius * 2
    $path.AddArc($X, $Y, $diameter, $diameter, 180, 90)
    $path.AddArc($X + $Width - $diameter, $Y, $diameter, $diameter, 270, 90)
    $path.AddArc($X + $Width - $diameter, $Y + $Height - $diameter, $diameter, $diameter, 0, 90)
    $path.AddArc($X, $Y + $Height - $diameter, $diameter, $diameter, 90, 90)
    $path.CloseFigure()
    return $path
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = New-Object System.Collections.Generic.List[byte[]]

foreach ($size in $sizes) {
    $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.ScaleTransform([float]($size / 256.0), [float]($size / 256.0))

        $backgroundPath = New-RoundedRectPath -X 8 -Y 8 -Width 240 -Height 240 -Radius 50
        $rectangle = New-Object System.Drawing.RectangleF(0, 0, 256, 256)
        $backgroundBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $rectangle,
            [System.Drawing.Color]::FromArgb(255, 9, 39, 82),
            [System.Drawing.Color]::FromArgb(255, 34, 108, 214),
            45.0)
        $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 232, 177, 58), 7.0)
        $borderPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
        $goldBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 232, 177, 58))

        $graphics.FillPath($backgroundBrush, $backgroundPath)
        $graphics.DrawPath($borderPen, $backgroundPath)

        # White downward arrow (compression).
        $graphics.FillRectangle($whiteBrush, [float]104, [float]50, [float]48, [float]78)
        $arrowHead = [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF(66, 120)),
            (New-Object System.Drawing.PointF(190, 120)),
            (New-Object System.Drawing.PointF(128, 198))
        )
        $graphics.FillPolygon($whiteBrush, $arrowHead)

        # Gold tray under the arrow.
        $trayPath = New-RoundedRectPath -X 58 -Y 214 -Width 140 -Height 20 -Radius 10
        $graphics.FillPath($goldBrush, $trayPath)

        $trayPath.Dispose()
        $backgroundPath.Dispose()
        $rectangle = $null
        $backgroundBrush.Dispose()
        $borderPen.Dispose()
        $whiteBrush.Dispose()
        $goldBrush.Dispose()
    }
    finally {
        $graphics.Dispose()
    }

    $memory = New-Object System.IO.MemoryStream
    try {
        $bitmap.Save($memory, [System.Drawing.Imaging.ImageFormat]::Png)
        $images.Add($memory.ToArray())
    }
    finally {
        $memory.Dispose()
        $bitmap.Dispose()
    }
}

$stream = [System.IO.File]::Create($OutputPath)
$writer = New-Object System.IO.BinaryWriter($stream)
try {
    $writer.Write([uint16]0)             # reserved
    $writer.Write([uint16]1)             # type: icon
    $writer.Write([uint16]$sizes.Count)  # image count

    $offset = 6 + (16 * $sizes.Count)
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $size = $sizes[$i]
        $dimension = [byte]$(if ($size -ge 256) { 0 } else { $size })
        $writer.Write($dimension)        # width
        $writer.Write($dimension)        # height
        $writer.Write([byte]0)           # color count
        $writer.Write([byte]0)           # reserved
        $writer.Write([uint16]1)         # planes
        $writer.Write([uint16]32)        # bits per pixel
        $writer.Write([uint32]$images[$i].Length)
        $writer.Write([uint32]$offset)
        $offset += $images[$i].Length
    }

    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $writer.Write($images[$i])
    }
    $writer.Flush()
}
finally {
    $writer.Dispose()
    $stream.Dispose()
}

Write-Host ('Wrote icon: ' + $OutputPath + ' (' + (Get-Item -LiteralPath $OutputPath).Length + ' bytes)')
