# Render the same vector mark for the window, Explorer and setup.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$root = Split-Path -Parent $PSScriptRoot
$xaml = [IO.File]::OpenRead("$root\src\Main.xaml")
try { $window = [Windows.Markup.XamlReader]::Load($xaml) }
finally { $xaml.Dispose() }
$images = foreach ($size in 16, 24, 32, 48, 64, 128, 256) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $context = $visual.RenderOpen()
    $context.DrawImage($window.Resources['Mark'], [Windows.Rect]::new(0,0,$size,$size))
    $context.Close()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $buffer = [IO.MemoryStream]::new()
    $png.Save($buffer)
    [PSCustomObject]@{ Width = $size % 256; Data = $buffer.ToArray() }
    $buffer.Dispose()
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create("$root\build\Arcane.ico"))
try {
    $writer.Write([byte[]]@(0,0,1,0,$images.Count,0))
    $offset = 6 + 16 * $images.Count
    foreach ($icon in $images) {
        $writer.Write([byte[]]@($icon.Width,$icon.Width,0,0,1,0,32,0))
        $writer.Write([int]$icon.Data.Length)
        $writer.Write([int]$offset)
        $offset += $icon.Data.Length
    }
    foreach ($icon in $images) { $writer.Write($icon.Data) }
} finally { $writer.Dispose() }
