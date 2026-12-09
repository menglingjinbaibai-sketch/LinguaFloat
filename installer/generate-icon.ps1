$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing

$outDir = Join-Path $PSScriptRoot "..\assets"
if (-not (Test-Path $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}
$icoPath = [System.IO.Path]::GetFullPath((Join-Path $outDir "LinguaFloat.ico"))

function New-SealPngBytes([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $g.Clear([System.Drawing.Color]::Transparent)

        $pad = [Math]::Max(1.0, [float]$size * 0.05)
        $w = [float]$size - ($pad * 2.0)
        $r = [Math]::Max(3.0, $w * 0.24)
        $d = $r * 2.0

        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddArc($pad, $pad, $d, $d, 180, 90)
        $path.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
        $path.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90)
        $path.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90)
        $path.CloseFigure()

        # Warm cinnabar seal gradient (#EA5E47 -> #C8402C)
        $rect = New-Object System.Drawing.RectangleF($pad, $pad, $w, $w)
        $cTop = [System.Drawing.Color]::FromArgb(255, 234, 94, 71)
        $cBot = [System.Drawing.Color]::FromArgb(255, 200, 64, 44)
        $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $cTop, $cBot, 90.0)
        $g.FillPath($grad, $path)
        $grad.Dispose()

        # Subtle inner warm highlight border
        $penWidth = [Math]::Max(1.0, [float]$size * 0.03)
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(72, 255, 245, 238), $penWidth)
        $g.DrawPath($pen, $path)
        $pen.Dispose()
        $path.Dispose()

        # Crisp ivory "译" glyph
        $fontSize = [float]$size * 0.56
        $font = New-Object System.Drawing.Font("Microsoft YaHei UI", $fontSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $sf = New-Object System.Drawing.StringFormat([System.Drawing.StringFormat]::GenericTypographic)
        $sf.Alignment = [System.Drawing.StringAlignment]::Center
        $sf.LineAlignment = [System.Drawing.StringAlignment]::Center

        $textBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 250, 248, 245))
        $textRect = New-Object System.Drawing.RectangleF(0, ([float]$size * 0.02), [float]$size, [float]$size)
        $g.DrawString([char]0x8BD1, $font, $textBrush, $textRect, $sf)

        $textBrush.Dispose()
        $sf.Dispose()
        $font.Dispose()

        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $arr = $ms.ToArray()
        $ms.Dispose()
        return ,$arr
    }
    finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = New-Object 'System.Collections.Generic.List[byte[]]'
foreach ($s in $sizes) {
    [byte[]]$pngBytes = New-SealPngBytes -size $s
    $frames.Add($pngBytes)
}

$fs = [System.IO.File]::Open($icoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
$bw = New-Object System.IO.BinaryWriter($fs)
try {
    # ICONDIR header
    $bw.Write([uint16]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]$sizes.Count)

    $offset = 6 + (16 * $sizes.Count)
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]
        $bytes = $frames[$i]
        $dimByte = if ($s -ge 256) { [byte]0 } else { [byte]$s }
        $bw.Write($dimByte)            # bWidth
        $bw.Write($dimByte)            # bHeight
        $bw.Write([byte]0)             # bColorCount
        $bw.Write([byte]0)             # bReserved
        $bw.Write([uint16]1)           # wPlanes
        $bw.Write([uint16]32)          # wBitCount
        $bw.Write([uint32]$bytes.Length)
        $bw.Write([uint32]$offset)
        $offset += $bytes.Length
    }

    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $bw.Write($frames[$i])
    }
}
finally {
    $bw.Dispose()
    $fs.Dispose()
}

Write-Host "Generated multi-size ICO: $icoPath ($((Get-Item $icoPath).Length) bytes)"
