$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$iconPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'src/Dimzip.Desktop/Assets/Dimzip.ico'
$iconDirectory = Split-Path $iconPath -Parent
New-Item -ItemType Directory -Force -Path $iconDirectory | Out-Null

function New-PolygonPath([single[]]$coordinates) {
    $points = [System.Drawing.PointF[]]::new($coordinates.Length / 2)
    for ($i = 0; $i -lt $points.Length; $i++) {
        $points[$i] = [System.Drawing.PointF]::new($coordinates[$i * 2], $coordinates[$i * 2 + 1])
    }
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddPolygon($points)
    return $path
}

function Draw-Polygon($graphics, [string]$color, [single[]]$coordinates) {
    $brush = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml($color))
    $path = New-PolygonPath $coordinates
    try { $graphics.FillPath($brush, $path) }
    finally { $path.Dispose(); $brush.Dispose() }
}

function New-IconPng([int]$size) {
    $bitmap = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $stream = [System.IO.MemoryStream]::new()
    try {
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $scale = $size / 40.0
        $graphics.TranslateTransform([single](2 * $scale), [single](0.5 * $scale))
        $graphics.ScaleTransform([single]$scale, [single]$scale)

        # Match the app's blue isometric archive cube and white zipper mark.
        Draw-Polygon $graphics '#087BFF' ([single[]](2,9,18,17,18,37,2,29))
        Draw-Polygon $graphics '#0061D8' ([single[]](18,17,34,9,34,29,18,37))
        Draw-Polygon $graphics '#43B7FF' ([single[]](2,9,18,2,34,9,18,17))
        Draw-Polygon $graphics '#C4EEFF' ([single[]](9,6,25,13,25,20,21,22,21,15,6,8))
        Draw-Polygon $graphics '#FFFFFF' ([single[]](16,18,20,18,20,24,24,24,24,27,20,27,20,33,16,33,16,27,11,27,11,24,16,24))
        $stream.Position = 0
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        return ,$stream.ToArray()
    }
    finally { $stream.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = @($sizes | ForEach-Object { New-IconPng $_ })
$file = [System.IO.File]::Open($iconPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
$writer = [System.IO.BinaryWriter]::new($file)
try {
    $writer.Write([UInt16]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $size = $sizes[$i]
        $writer.Write([byte]$(if ($size -eq 256) { 0 } else { $size }))
        $writer.Write([byte]$(if ($size -eq 256) { 0 } else { $size }))
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([UInt16]1)
        $writer.Write([UInt16]32)
        $writer.Write([UInt32]$images[$i].Length)
        $writer.Write([UInt32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write([byte[]]$image) }
}
finally { $writer.Dispose(); $file.Dispose() }

Write-Host "Created $iconPath"
