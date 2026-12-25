<#
Regenerates DXVKManager.Desktop\Resources\DXVKManager.ico from the square source
PNG. The ICO carries 32-bit BMP entries (with the required AND mask) for every
size, which every Windows shell version renders, unlike PNG-compressed entries.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$SourcePng,
    [Parameter(Mandatory=$true)][string]$DestinationIco,
    [int[]]$Sizes = @(16, 32, 48, 64, 128, 256)
)

Add-Type -AssemblyName System.Drawing

function New-IcoEntry {
    param([System.Drawing.Bitmap]$Bitmap)

    $width = $Bitmap.Width
    $height = $Bitmap.Height
    $format = [System.Drawing.Imaging.PixelFormat]::Format32bppArgb
    $data = $Bitmap.LockBits(
        (New-Object System.Drawing.Rectangle 0, 0, $width, $height),
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        $format)

    try {
        $pixels = New-Object byte[] ($width * $height * 4)
        [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    }
    finally {
        $Bitmap.UnlockBits($data)
    }

    # LockBits yields top-down rows; a BMP wants bottom-up.
    $xor = New-Object byte[] $pixels.Length
    for ($row = 0; $row -lt $height; $row++) {
        $source = ($height - 1 - $row) * $width * 4
        [Array]::Copy($pixels, $source, $xor, $row * $width * 4, $width * 4)
    }

    $stride = [int][Math]::Ceiling($width / 32.0) * 4
    $mask = New-Object byte[] ($stride * $height)
    for ($row = 0; $row -lt $height; $row++) {
        for ($x = 0; $x -lt $width; $x++) {
            # A set AND-mask bit means fully transparent.
            $alpha = $xor[(($height - 1 - $row) * $width + $x) * 4 + 3]
            if ($alpha -eq 0) {
                $index = $row * $stride + [int][Math]::Floor($x / 8)
                $mask[$index] = $mask[$index] -bor [byte][Math]::Pow(2, $x % 8)
            }
        }
    }

    $header = New-Object byte[] 40
    [Array]::Copy([BitConverter]::GetBytes([int]40), 0, $header, 0, 4)
    [Array]::Copy([BitConverter]::GetBytes($width), 0, $header, 4, 4)
    [Array]::Copy([BitConverter]::GetBytes($height * 2), 0, $header, 8, 4)
    [Array]::Copy([BitConverter]::GetBytes([int16]1), 0, $header, 12, 2)
    [Array]::Copy([BitConverter]::GetBytes([int16]32), 0, $header, 14, 2)

    $image = New-Object byte[] ($header.Length + $xor.Length + $mask.Length)
    [Array]::Copy($header, 0, $image, 0, $header.Length)
    [Array]::Copy($xor, 0, $image, $header.Length, $xor.Length)
    [Array]::Copy($mask, 0, $image, $header.Length + $xor.Length, $mask.Length)
    return ,$image
}

$source = [System.Drawing.Bitmap]::FromFile((Resolve-Path $SourcePng).Path)
try {
    $images = foreach ($size in $Sizes) {
        $bitmap = New-Object System.Drawing.Bitmap $size, $size
        try {
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
                $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
                $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
                $graphics.DrawImage($source, 0, 0, $size, $size)
            }
            finally { $graphics.Dispose() }
            New-IcoEntry -Bitmap $bitmap
        }
        finally { $bitmap.Dispose() }
    }
}
finally {
    $source.Dispose()
}

$images = @($images)
$stream = [System.IO.File]::Create($DestinationIco)
$writer = New-Object System.IO.BinaryWriter $stream
try {
    $writer.Write([UInt16]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]$images.Count)

    $offset = 6 + 16 * $images.Count
    for ($i = 0; $i -lt $images.Count; $i++) {
        $image = $images[$i]
        # The directory stores 256 as 0.
        $side = if ($Sizes[$i] -ge 256) { 0 } else { $Sizes[$i] }
        $writer.Write([byte]$side)
        $writer.Write([byte]$side)
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([UInt16]1)
        $writer.Write([UInt16]32)
        $writer.Write([UInt32]$image.Length)
        $writer.Write([UInt32]$offset)
        $offset += $image.Length
    }
    foreach ($image in $images) { $writer.Write([byte[]]$image) }
}
finally {
    $writer.Dispose()
    $stream.Dispose()
}

Write-Host "Wrote $DestinationIco with $($images.Count) sizes ($($Sizes -join ', '))."