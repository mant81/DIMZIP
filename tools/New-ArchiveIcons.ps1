$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$iconDirectory = Join-Path (Split-Path $PSScriptRoot -Parent) 'installer/icons'
New-Item -ItemType Directory -Force -Path $iconDirectory | Out-Null

$assets = Join-Path (Split-Path $PSScriptRoot -Parent) 'src/Dimzip.Desktop/Assets'

$formats = [ordered]@{
    App = '#095DE0'
    ZIP = '#037FD9'
    '7Z' = '#18AC62'
    DIMZ = '#009BB2'
    RAR = '#8051D7'
    TAR = '#E17A11'
    TGZ = '#E34F38'
    GZ = '#00A191'
    BZ2 = '#DB377D'
    XZ = '#5558DC'
    ZST = '#85A41E'
    ZSTD = '#439B36'
}
# Three pixels per glyph, with a narrow I, for 16px Explorer list views.
$glyphs = @{
    '7'='111 001 001 010 010 100 100'; '2'='111 001 001 111 100 100 111'
    A='010 101 101 111 101 101 101'; B='110 101 101 110 101 101 110'
    D='110 101 101 101 101 101 110'; G='111 100 100 101 101 101 111'
    I='1111111'; M='101 111 111 101 101 101 101'; P='110 101 101 110 100 100 100'
    R='110 101 101 110 101 101 101'; S='111 100 100 111 001 001 111'
    T='111 010 010 010 010 010 010'; X='101 101 101 010 101 101 101'
    Z='111 001 001 010 100 100 111'
}
function New-IconPng([int]$size) {
    $bitmap = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $stream = [System.IO.MemoryStream]::new()
    try {
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $scale = $size / 100.0
        $graphics.ScaleTransform($scale, $scale)
        # Two flat layers with a transparent gap, legible on any background.
        $state=$graphics.Save()
        if ($label -ne 'App') {
            $graphics.TranslateTransform(-1,-3)
            $graphics.ScaleTransform(0.94,$(if ($size -eq 16) { 0.60 } else { 0.72 }))
        }
        $base=[Drawing.ColorTranslator]::FromHtml($formats[$label])
        $top=if ($label -eq 'App' -or $label -eq 'ZIP') {
            [Drawing.ColorTranslator]::FromHtml('#15ADF2')
        } else {
            [Drawing.Color]::FromArgb([int](62+$base.R*0.75),[int](62+$base.G*0.75),[int](62+$base.B*0.75))
        }
        $brush=[Drawing.SolidBrush]::new($base)
        $path=[Drawing.Drawing2D.GraphicsPath]::new()
        try {
            $path.AddLine(5,61,16,55)
            $path.AddLine(16,55,46,71)
            $path.AddBezier(46,71,49,73,51,73,54,71)
            $path.AddLine(54,71,84,55)
            $path.AddLine(84,55,95,61)
            $path.AddBezier(95,61,99,63,99,67,95,69)
            $path.AddLine(95,69,54,91)
            $path.AddBezier(54,91,51,93,49,93,46,91)
            $path.AddLine(46,91,5,69)
            $path.AddBezier(5,69,1,67,1,63,5,61)
            $graphics.FillPath($brush,$path)
            $path.Reset()
            $brush.Color=$top
            $path.AddBezier(46,8,49,6,51,6,54,8)
            $path.AddLine(54,8,95,30)
            $path.AddBezier(95,30,99,32,99,36,95,38)
            $path.AddLine(95,38,54,60)
            $path.AddBezier(54,60,51,62,49,62,46,60)
            $path.AddLine(46,60,5,38)
            $path.AddBezier(5,38,1,36,1,32,5,30)
            $path.CloseFigure()
            $graphics.FillPath($brush,$path)
        }
        finally { $path.Dispose(); $brush.Dispose(); $graphics.Restore($state) }
        if ($label -ne 'App') {
            $badge=[Drawing.Drawing2D.GraphicsPath]::new()
            $fill=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#202631'))
            $rim=[Drawing.Pen]::new([Drawing.Color]::White,2)
            try {
                if ($size -eq 16) {
                    $graphics.FillRectangle($fill,0,56,100,44)
                } else {
                    $left=if ($label.Length -eq 4) { 10 } elseif ($label.Length -eq 2) { 36 } else { 26 }
                    $badge.AddArc($left,67,27,27,180,90)
                    $badge.AddLine(($left+14),67,99,67)
                    $badge.AddArc(72,72,27,27,0,90)
                    $badge.AddLine(85,99,$left,99)
                    $badge.CloseFigure()
                    $graphics.FillPath($fill,$badge)
                    $graphics.DrawPath($rim,$badge)
                }
            }
            finally { $rim.Dispose(); $fill.Dispose(); $badge.Dispose() }
            if ($size -eq 16) {
                $graphics.ResetTransform()
                $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::None
                $width = 4*$label.Length - 1
                if ($label.Contains('I')) { $width -= 2 }
                $x = [int][Math]::Floor((16-$width)/2)
                foreach ($letter in $label.ToCharArray()) {
                    $pattern = $glyphs[[string]$letter].Replace(" ","")
                    $columns = [int]($pattern.Length/7)
                    for ($row=0; $row -lt 5; $row++) {
                        for ($col=0; $col -lt $columns; $col++) {
                            if ($pattern[@(0,1,3,5,6)[$row]*$columns+$col] -eq '1') {
                                $bitmap.SetPixel(($x+$col),(10+$row),[Drawing.Color]::White)
                            }
                        }
                    }
                    $x += $columns+1
                }
                $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
                return ,$stream.ToArray()
            }
            $letters = [Drawing.Drawing2D.GraphicsPath]::new()
            $font = [Drawing.FontFamily]::new('Segoe UI')
            $matrix = [Drawing.Drawing2D.Matrix]::new()
            try {
                $letters.AddString($label,$font,1,40,[Drawing.PointF]::Empty,[Drawing.StringFormat]::GenericTypographic)
                $bounds = $letters.GetBounds()
                $height = 21
                $sy = $height / $bounds.Height
                $sx = [Math]::Min($sy, (86-$left) / $bounds.Width)
                $matrix.Translate((99+$left)/2,83)
                $matrix.Scale($sx,$sy)
                $matrix.Translate(-$bounds.X-$bounds.Width/2,-$bounds.Y-$bounds.Height/2)
                $letters.Transform($matrix)
                $graphics.FillPath([Drawing.Brushes]::White,$letters)
            }
            finally { $matrix.Dispose(); $font.Dispose(); $letters.Dispose() }
        }
        $stream.Position = 0
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        return ,$stream.ToArray()
    }
    finally { $stream.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
foreach ($label in $formats.Keys) {

    $iconPath = Join-Path $iconDirectory ($label.ToLowerInvariant() + '.ico')
    if ($label -eq 'App') { $iconPath = Join-Path $assets 'Dimzip.ico' }
    $images = @($sizes | ForEach-Object { New-IconPng $_ })
    if ($label -eq 'App') {
        [IO.File]::WriteAllBytes((Join-Path $assets 'MainMark.png'),$images[-1])
    }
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
}
