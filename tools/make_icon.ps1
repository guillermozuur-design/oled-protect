# Tekent het app-icoon (schild met vier pixels) en schrijft een .ico met PNG-lagen in meerdere formaten.
# Gebruik (vanuit de projectroot):  powershell -NoProfile -File tools\make_icon.ps1 OledProtect\Assets\icon.ico
param([Parameter(Mandatory = $true)][string]$OutFile)

Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 48, 64, 128, 256

function New-IconPng([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    # Schild (donker, blauwe rand) met vier pixels: wit, twee blauw en een die "uit" staat.
    function P([double]$x, [double]$y) { New-Object System.Drawing.PointF ($x * $s / 100), ($y * $s / 100) }
    $shield = New-Object System.Drawing.Drawing2D.GraphicsPath
    $shield.AddLine((P 50 4), (P 88 17)); $shield.AddLine((P 88 17), (P 88 47))
    $shield.AddBezier((P 88 47), (P 88 72), (P 72 88), (P 50 96))
    $shield.AddBezier((P 50 96), (P 28 88), (P 12 72), (P 12 47))
    $shield.AddLine((P 12 47), (P 12 17)); $shield.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 14, 19, 34))), $shield)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 95, 168, 255)), ([Math]::Max(1.0, $s * 0.05))
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPath($pen, $shield)

    function Pixel([double]$x, [double]$y, $color) {
        $r = $s * 0.03; $px = $x * $s / 100; $py = $y * $s / 100; $w = 17 * $s / 100
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        if ($s -lt 32) { $path.AddRectangle((New-Object System.Drawing.RectangleF $px, $py, $w, $w)) }
        else {
            $d = 2 * $r
            $path.AddArc($px, $py, $d, $d, 180, 90); $path.AddArc($px + $w - $d, $py, $d, $d, 270, 90)
            $path.AddArc($px + $w - $d, $py + $w - $d, $d, $d, 0, 90); $path.AddArc($px, $py + $w - $d, $d, $d, 90, 90)
            $path.CloseFigure()
        }
        $g.FillPath((New-Object System.Drawing.SolidBrush $color), $path)
    }
    Pixel 31 30 ([System.Drawing.Color]::FromArgb(255, 232, 238, 248))
    Pixel 52 30 ([System.Drawing.Color]::FromArgb(255, 95, 168, 255))
    Pixel 31 51 ([System.Drawing.Color]::FromArgb(255, 95, 168, 255))
    Pixel 52 51 ([System.Drawing.Color]::FromArgb(255, 42, 51, 80))

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    if ($s -ge 256) {
        # Large size as PNG (what Windows expects for 256 px).
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    } else {
        # Smaller sizes as a classic 32-bit DIB, which every reader (also System.Drawing) understands.
        $bw = New-Object System.IO.BinaryWriter $ms
        $bw.Write([UInt32]40); $bw.Write([Int32]$s); $bw.Write([Int32]($s * 2))
        $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]0)
        $bw.Write([UInt32]($s * $s * 4)); $bw.Write([Int32]0); $bw.Write([Int32]0); $bw.Write([UInt32]0); $bw.Write([UInt32]0)
        for ($y = $s - 1; $y -ge 0; $y--) {            # bottom-up rows, BGRA
            for ($x = 0; $x -lt $s; $x++) {
                $c = $bmp.GetPixel($x, $y)
                $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
            }
        }
        $maskRow = [Math]::Ceiling($s / 32) * 4        # AND mask: all zero (alpha does the work)
        $bw.Write((New-Object byte[] ($maskRow * $s)))
        $bw.Flush()
    }
    $bmp.Dispose()
    return , $ms.ToArray()
}

$images = foreach ($s in $sizes) { , (New-IconPng $s) }

# ICO-bestand: header + directory + PNG-data.
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $images[$i].Length
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($img in $images) { $w.Write($img) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Resolve-Path -LiteralPath (Split-Path $OutFile -Parent)).Path + "\" + (Split-Path $OutFile -Leaf), $out.ToArray())
"geschreven: $OutFile ($($out.Length) bytes, formaten: $($sizes -join ', '))"
