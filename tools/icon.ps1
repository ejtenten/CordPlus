# Package the original transparent artwork at each Windows icon size.
Add-Type -AssemblyName System.Drawing

# Classic ICO readers expect small frames to be 32-bit DIBs with a 1-bit AND mask.
function Write-CordPlusIconFrame([Drawing.Bitmap]$Bitmap, [IO.Stream]$Stream) {
    $width = $Bitmap.Width
    $maskStride = [int]([Math]::Ceiling($width / 32.0) * 4)
    $pixels = [byte[]]::new(4 * $width * $width)
    $mask = [byte[]]::new($maskStride * $width)
    $rect = [Drawing.Rectangle]::new(0, 0, $width, $width)
    $bits = $Bitmap.LockBits($rect, [Drawing.Imaging.ImageLockMode]::ReadOnly, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        for ($y = 0; $y -lt $width; $y++) {
            $row = [IntPtr]::Add($bits.Scan0, ($width - $y - 1) * $bits.Stride)
            [Runtime.InteropServices.Marshal]::Copy($row, $pixels, $y * $width * 4, $width * 4)
            for ($x = 0; $x -lt $width; $x++) {
                if ($pixels[4 * ($y * $width + $x) + 3] -eq 0) {
                    $i = $y * $maskStride + ($x -shr 3)
                    $mask[$i] = $mask[$i] -bor (128 -shr ($x % 8))
                }
            }
        }
    } finally { $Bitmap.UnlockBits($bits) }
    $writer = [IO.BinaryWriter]::new($Stream, [Text.Encoding]::UTF8, $true)
    try {
        # BITMAPINFOHEADER includes both the color image and the mask in its height.
        foreach ($word in @(40, $width, (2 * $width), 0x00200001, 0, $pixels.Length, 0, 0, 0, 0)) {
            $writer.Write([int]$word)
        }
        $writer.Write($pixels)
        $writer.Write($mask)
    } finally { $writer.Dispose() }
}
$source = [Drawing.Bitmap]::new((Join-Path $PSScriptRoot '..\assets\CordPlusPhoenix.png'))
$sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
$output = Join-Path $PSScriptRoot '..\build'
$ico = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $output 'CordPlus.ico')))
try {
    $ico.Write([uint16]0)
    $ico.Write([uint16]1)
    $ico.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    foreach ($size in $sizes) {
        $bitmap = [Drawing.Bitmap]::new($size, $size)
        $g = [Drawing.Graphics]::FromImage($bitmap)
        $data = [IO.MemoryStream]::new()
        try {
            $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $g.DrawImage($source, 0, 0, $size, $size)
            if ($size -le 64) { Write-CordPlusIconFrame $bitmap $data }
            else { $bitmap.Save($data, [Drawing.Imaging.ImageFormat]::Png) }
            if ($size -eq 256) {
                [IO.File]::WriteAllBytes((Join-Path $output 'Logo.png'), $data.ToArray())
            }
            # ICO uses 0 to represent 256px. The directory precedes the frames.
            $ico.Write([byte]($size % 256))
            $ico.Write([byte]($size % 256))
            $ico.Write([uint16]0)
            $ico.Write([uint16]1)
            $ico.Write([uint16]32)
            $ico.Write([uint32]$data.Length)
            $ico.Write([uint32]$offset)
            $next = $ico.BaseStream.Position
            $ico.BaseStream.Position = $offset
            $ico.Write($data.ToArray())
            $offset = $ico.BaseStream.Position
            $ico.BaseStream.Position = $next
        }
        finally {
            $data.Dispose()
            $g.Dispose()
            $bitmap.Dispose()
        }
    }
}
finally {
    $ico.Dispose()
    $source.Dispose()
}
