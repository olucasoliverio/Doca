# Draws Doca's icon (three apps on the dock, white on violet: Logo and Accent of Look.cs) at every size
# Windows asks for and packs them into Assets\doca.ico (PNG entries). Run again after changing the design:
#   powershell -ExecutionPolicy Bypass -File Assets\make-icon.ps1
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$logo = [regex]::Match([IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\Look.cs')), 'Logo = "([^"]+)"').Groups[1].Value

function Render-Size([int]$px) {
    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    # Small sizes fill the square (every pixel counts); larger ones keep a little air, like other Windows 11 icons.
    $m = if ($px -le 24) { 0 } else { [math]::Round($px * 0.06) }
    $s = $px - 2 * $m
    $rect = New-Object System.Windows.Rect $m, $m, $s, $s
    $r = $s * 0.24
    $bg = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.Color]::FromRgb(0x7C, 0x6C, 0xF6))
    $dc.DrawRoundedRectangle($bg, $null, $rect, $r, $r)
    # The mark is 36 x 25, 64% of the tile wide (a bit more on the tiny ones), centered.
    $k = $s * $(if ($px -le 24) { 0.76 } else { 0.64 }) / 36
    $t = New-Object System.Windows.Media.MatrixTransform $k, 0, 0, $k, ($m + ($s - 36 * $k) / 2), ($m + ($s - 25 * $k) / 2)
    $dc.PushTransform($t)
    $dc.DrawGeometry([System.Windows.Media.Brushes]::White, $null, [System.Windows.Media.Geometry]::Parse($logo))
    $dc.Pop()
    $dc.Close()
    $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $px, $px, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($dv)
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object System.IO.MemoryStream
    $enc.Save($ms)
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($px in $sizes) { , (Render-Size $px) }

# ICO: header, one 16-byte entry per image, then the PNG data.
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($k = 0; $k -lt $sizes.Count; $k++) {
    $px = $sizes[$k]; $data = $pngs[$k]
    $w.Write([byte]($px % 256)); $w.Write([byte]($px % 256)) # 256 is written as 0
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$data.Length); $w.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($data in $pngs) { $w.Write($data) }
$w.Flush()
$path = Join-Path $PSScriptRoot 'doca.ico'
[System.IO.File]::WriteAllBytes($path, $out.ToArray())
"ok: $path ($($out.Length) bytes)"
