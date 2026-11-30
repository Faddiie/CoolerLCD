# Draws the app icon (a round screen with a temperature arc and a snowflake)
# and writes assets\coolerlcd.ico. Run again after changing the drawing:
#   powershell -File tools\make-icon.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase

function New-Brush([string]$Color) {
    New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($Color))
}

function New-Pen([string]$Color, [double]$Width) {
    $pen = New-Object Windows.Media.Pen (New-Brush $Color), $Width
    $pen.StartLineCap = $pen.EndLineCap = [Windows.Media.PenLineCap]::Round
    $pen
}

function Get-Point([double]$Radius, [double]$Degrees) {
    $a = $Degrees * [Math]::PI / 180
    New-Object Windows.Point (128 + $Radius * [Math]::Cos($a)), (128 + $Radius * [Math]::Sin($a))
}

function New-Arc([double]$Radius, [double]$From, [double]$To) {
    $figure = New-Object Windows.Media.PathFigure
    $figure.StartPoint = Get-Point $Radius $From
    $arc = New-Object Windows.Media.ArcSegment
    $arc.Point = Get-Point $Radius $To
    $arc.Size = New-Object Windows.Size $Radius, $Radius
    $arc.IsLargeArc = ($To - $From) -gt 180
    $arc.SweepDirection = [Windows.Media.SweepDirection]::Clockwise
    $figure.Segments.Add($arc)
    $path = New-Object Windows.Media.PathGeometry
    $path.Figures.Add($figure)
    $path
}

# Drawn on a 256 x 256 canvas and scaled down; small sizes get bolder, simpler shapes.
function New-IconBitmap([int]$Size) {
    $small = $Size -le 24
    $visual = New-Object Windows.Media.DrawingVisual
    $canvas = $visual.RenderOpen()
    $canvas.PushTransform((New-Object Windows.Media.ScaleTransform ($Size / 256.0), ($Size / 256.0)))
    $centre = New-Object Windows.Point 128, 128
    $canvas.DrawEllipse((New-Brush '#0B101C'), (New-Pen '#4A5470' 8), $centre, 122, 122)

    $width = if ($small) { 34 } else { 24 }
    $radius = if ($small) { 92 } else { 94 }
    $canvas.DrawGeometry($null, (New-Pen '#263048' $width), (New-Arc $radius 135 405))
    $canvas.DrawGeometry($null, (New-Pen '#3CC8FF' $width), (New-Arc $radius 135 322))
    $canvas.DrawGeometry($null, (New-Pen '#FFB41E' $width), (New-Arc $radius 340 405))

    $arm = if ($small) { 46 } else { 56 }
    $line = New-Pen '#FFFFFF' $(if ($small) { 20 } else { 11 })
    foreach ($angle in 90, 150, 210, 270, 330, 30) {
        $canvas.DrawLine($line, $centre, (Get-Point $arm $angle))
        if (-not $small) {
            $joint = Get-Point ($arm * 0.58) $angle
            foreach ($side in -42, 42) {
                $a = ($angle + $side) * [Math]::PI / 180
                $tip = New-Object Windows.Point ($joint.X + 20 * [Math]::Cos($a)), ($joint.Y + 20 * [Math]::Sin($a))
                $canvas.DrawLine($line, $joint, $tip)
            }
        }
    }
    $canvas.Pop()
    $canvas.Close()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $Size, $Size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $bitmap
}

function ConvertTo-Png($Bitmap) {
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($Bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    , $stream.ToArray()
}

# The classic icon bitmap format, which every part of Windows understands.
function ConvertTo-IconDib($Bitmap) {
    $size = $Bitmap.PixelWidth
    $straight = New-Object Windows.Media.Imaging.FormatConvertedBitmap $Bitmap, ([Windows.Media.PixelFormats]::Bgra32), $null, 0
    $stride = $size * 4
    $pixels = New-Object byte[] ($stride * $size)
    $straight.CopyPixels($pixels, $stride, 0)
    $stream = New-Object IO.MemoryStream
    $writer = New-Object IO.BinaryWriter $stream
    $writer.Write([int]40); $writer.Write([int]$size); $writer.Write([int]($size * 2))
    $writer.Write([int16]1); $writer.Write([int16]32)
    foreach ($i in 1..6) { $writer.Write([int]0) }
    for ($y = $size - 1; $y -ge 0; $y--) { $writer.Write($pixels, $y * $stride, $stride) }
    $mask = [int][Math]::Floor(($size + 31) / 32) * 4
    $writer.Write((New-Object byte[] ($mask * $size)))
    $writer.Flush()
    , $stream.ToArray()
}

$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root 'assets'
New-Item -ItemType Directory -Force -Path $assets | Out-Null

$images = foreach ($size in 16, 20, 24, 32, 40, 48, 64, 128, 256) {
    $bitmap = New-IconBitmap $size
    $data = if ($size -ge 128) { ConvertTo-Png $bitmap } else { ConvertTo-IconDib $bitmap }
    [pscustomobject]@{ Size = $size; Data = [byte[]]$data }
}

$stream = New-Object IO.MemoryStream
$writer = New-Object IO.BinaryWriter $stream
$writer.Write([int16]0); $writer.Write([int16]1); $writer.Write([int16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $side = [byte]($image.Size % 256)
    $writer.Write($side); $writer.Write($side); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([int16]1); $writer.Write([int16]32)
    $writer.Write([int]$image.Data.Length); $writer.Write([int]$offset)
    $offset += $image.Data.Length
}
foreach ($image in $images) { $writer.Write($image.Data) }
$writer.Flush()
[IO.File]::WriteAllBytes((Join-Path $assets 'coolerlcd.ico'), $stream.ToArray())
[IO.File]::WriteAllBytes((Join-Path $assets 'icon.png'), (ConvertTo-Png (New-IconBitmap 256)))
Write-Host "Wrote $assets\coolerlcd.ico and icon.png"
