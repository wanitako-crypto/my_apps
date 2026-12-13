# アプリのアイコン (src\app.ico) を作る。見た目を変えたいときだけ実行する。
#   powershell -ExecutionPolicy Bypass -File tools\make_icon.ps1
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$outPath = Join-Path $root "src\app.ico"

function New-IconBitmap([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    # 角の丸い暗い四角
    [single]$r = $s * 0.22; [single]$d = $r * 2; [single]$m = [Math]::Max(0.5, $s * 0.02)
    [single]$w = $s - $m * 2; [single]$x2 = $m + $w - $d
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc([single]$m, [single]$m, [single]$d, [single]$d, [single]180, [single]90)
    $path.AddArc([single]$x2, [single]$m, [single]$d, [single]$d, [single]270, [single]90)
    $path.AddArc([single]$x2, [single]$x2, [single]$d, [single]$d, [single]0, [single]90)
    $path.AddArc([single]$m, [single]$x2, [single]$d, [single]$d, [single]90, [single]90)
    $path.CloseFigure()
    $bg = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 30, 33, 40))
    $g.FillPath($bg, $path)

    # 輪: 青緑 (タイマー1) と琥珀 (タイマー2)
    $th = [single]([Math]::Max(2, $s * 0.13))
    $rad = [single]($s * 0.30)
    $c = [single]($s / 2)
    $rect = New-Object System.Drawing.RectangleF ($c - $rad), ($c - $rad), ($rad * 2), ($rad * 2)
    $track = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 52, 57, 68)), $th
    $teal = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 79, 209, 197)), $th
    $amber = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 246, 173, 85)), $th
    foreach ($p in @($teal, $amber)) { $p.StartCap = 'Round'; $p.EndCap = 'Round' }
    $g.DrawEllipse($track, $rect)
    $g.DrawArc($teal, $rect, -90, 215)
    $g.DrawArc($amber, $rect, 160, 90)
    $g.Dispose()
    return $bmp
}

# 32bpp の DIB (小さいサイズ用)
function Get-DibBytes($bmp) {
    $s = $bmp.Width
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([int]40); $bw.Write([int]$s); $bw.Write([int]($s * 2))
    $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]0); $bw.Write([int]0)
    $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
    for ($y = $s - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $s; $x++) {
            $px = $bmp.GetPixel($x, $y)
            $bw.Write([byte]$px.B); $bw.Write([byte]$px.G); $bw.Write([byte]$px.R); $bw.Write([byte]$px.A)
        }
    }
    $maskRow = [int]([Math]::Ceiling($s / 32.0) * 4)
    $bw.Write((New-Object byte[] ($maskRow * $s)))
    $bw.Flush()
    return , ([byte[]]$ms.ToArray())
}

$sizes = @(16, 24, 32, 48, 64, 256)
$images = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    if ($s -ge 256) {
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $images += , ([byte[]]$ms.ToArray())
    } else {
        $images += , (Get-DibBytes $bmp)
    }
    $bmp.Dispose()
}

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]$images[$i].Length); $w.Write([int]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write([byte[]]$img) }
$w.Flush()
[System.IO.File]::WriteAllBytes($outPath, $out.ToArray())
"wrote $outPath ($($out.Length) bytes)"
