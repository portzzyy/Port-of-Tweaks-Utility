# Draws the app icon (the word "Port" with a smokestack on the "o") into every file the app uses.
# Run from anywhere: powershell -File assets\icon\make-icon.ps1
Add-Type -AssemblyName System.Drawing
$root = Split-Path (Split-Path $PSScriptRoot)
$ink = [System.Drawing.Color]::FromArgb(242, 243, 247)
$back = [System.Drawing.Color]::FromArgb(21, 23, 27)

# Only the path commands used below: M, H, V and C, all absolute.
function New-PathFrom([string]$d, [float]$dx = 0) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $x = 0.0; $y = 0.0
    foreach ($part in [regex]::Matches($d, '([MHVC])([^MHVC]*)')) {
        $n = @($part.Groups[2].Value -split '[ ,]+' | Where-Object { $_ } | ForEach-Object { [float]$_ })
        switch ($part.Groups[1].Value) {
            'M' { $path.StartFigure(); $x = $n[0] + $dx; $y = $n[1] }
            'H' { $path.AddLine($x, $y, $n[0] + $dx, $y); $x = $n[0] + $dx }
            'V' { $path.AddLine($x, $y, $x, $n[0]); $y = $n[0] }
            'C' {
                for ($i = 0; $i -lt $n.Count; $i += 6) {
                    $path.AddBezier($x, $y, $n[$i] + $dx, $n[$i + 1], $n[$i + 2] + $dx, $n[$i + 3], $n[$i + 4] + $dx, $n[$i + 5])
                    $x = $n[$i + 4] + $dx; $y = $n[$i + 5]
                }
            }
        }
    }
    , $path
}

function Draw-Art($g, [float]$weight) {
    $pen = New-Object System.Drawing.Pen $ink, (27 * $weight)
    $pen.LineJoin = 'Miter'
    $g.DrawPath($pen, (New-PathFrom 'M722,668V474H775C812,474 825,496 825,526C825,558 806,578 770,578H722'))
    $g.DrawEllipse($pen, 863, 531, 124, 128)
    foreach ($d in 'M1049,668V521', 'M1049,560C1060,528 1086,517 1113,531', 'M1160,482V632C1160,660 1180,666 1208,657', 'M1123,532H1210') {
        $g.DrawPath($pen, (New-PathFrom $d))
    }
    # The smokestack sits centred on the "o".
    $stack = New-Object System.Drawing.Drawing2D.GraphicsPath
    $stack.AddArc(883, 494, 12, 12, 180, 90); $stack.AddArc(955, 494, 12, 12, 270, 90)
    $stack.AddArc(955, 516, 12, 12, 0, 90); $stack.AddArc(883, 516, 12, 12, 90, 90); $stack.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush $ink), $stack)

    $smoke = New-Object System.Drawing.Pen $ink, (15 * $weight)
    $smoke.StartCap = $smoke.EndCap = 'Round'
    $smoke.LineJoin = 'Round'
    $g.DrawPath($smoke, (New-PathFrom 'M961,500V392C961,362 942,346 920,352C912,320 888,307 866,309C858,309 853,311 849,313C839,301 826,297 814,298C793,300 781,313 779,330C756,332 741,348 742,368C742,377 745,383 749,388C740,405 749,425 770,430C792,437 822,432 840,420H878C898,420 909,434 909,500' -12))
    $g.DrawPath($smoke, (New-PathFrom 'M935,500V393C935,372 918,360 899,366C896,349 882,340 866,340C858,340 851,343 846,347C826,338 806,349 806,366C806,372 808,377 811,381' -12))
}

# $view is the part of the drawing shown, as x, y, width, height.
function New-Picture([int]$w, [int]$h, $view, [float]$weight, [bool]$tile) {
    $big = New-Object System.Drawing.Bitmap ($w * 4), ($h * 4)
    $g = [System.Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'
    if ($tile) {
        $s = $w * 4; $r = [int]($s * 0.32)
        $square = New-Object System.Drawing.Drawing2D.GraphicsPath
        $square.AddArc(0, 0, $r, $r, 180, 90); $square.AddArc($s - $r, 0, $r, $r, 270, 90)
        $square.AddArc($s - $r, $s - $r, $r, $r, 0, 90); $square.AddArc(0, $s - $r, $r, $r, 90, 90); $square.CloseFigure()
        $g.FillPath((New-Object System.Drawing.SolidBrush $back), $square)
    }
    $g.ScaleTransform($w * 4 / $view[2], $h * 4 / $view[3])
    $g.TranslateTransform(-$view[0], -$view[1])
    Draw-Art $g $weight
    $g.Dispose()
    $small = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($small)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.DrawImage($big, 0, 0, $w, $h)
    $g.Dispose(); $big.Dispose()
    , $small
}

$png = [System.Drawing.Imaging.ImageFormat]::Png
$sizes = 16, 24, 32, 48, 64, 128, 256
$data = foreach ($size in $sizes) {
    # Heavier lines on the small ones, or they fade away.
    $weight = if ($size -le 24) { 1.9 } elseif ($size -le 48) { 1.45 } else { 1.0 }
    $picture = New-Picture $size $size @(680, 205, 564, 564) $weight $true
    $picture.Save("$PSScriptRoot\PortOfTweaksUtil-icon-$size.png", $png)
    $stream = New-Object System.IO.MemoryStream
    $picture.Save($stream, $png)
    $picture.Dispose()
    , $stream.ToArray()
}

$ico = New-Object System.IO.BinaryWriter ([System.IO.File]::Create("$root\src\Tweaker.WinUI\app.ico"))
$ico.Write([int16]0); $ico.Write([int16]1); $ico.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = [byte]($sizes[$i] % 256)
    $ico.Write($side); $ico.Write($side); $ico.Write([byte]0); $ico.Write([byte]0)
    $ico.Write([int16]1); $ico.Write([int16]32); $ico.Write([int]$data[$i].Length); $ico.Write([int]$offset)
    $offset += $data[$i].Length
}
foreach ($bytes in $data) { $ico.Write([byte[]]$bytes) }
$ico.Close()

# The same line art with no tile, shown faintly behind the pages.
$art = New-Picture 560 430 @(682, 270, 560, 430) 1.0 $false
$art.Save("$root\src\Tweaker.WinUI\art.png", $png)
$art.Dispose()
"icon files written"
