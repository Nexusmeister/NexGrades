<#
.SYNOPSIS
Prints all screenshots of a folder as one small JPEG overview, base64 encoded, into the log.

.DESCRIPTION
For reading the screenshots of a CI run where artifacts cannot be downloaded (docs/domain/ui-tests.md). It needs no
token and no permission. Decode the lines between the BEGIN and END markers to get the image. Windows only.

.PARAMETER Path
The folder with the PNG files.

.PARAMETER Columns
Thumbnails per row.

.PARAMETER ThumbnailWidth
Width of one thumbnail in pixels.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Path,

    [ValidateRange(1, 12)]
    [int] $Columns = 4,

    [ValidateRange(100, 1000)]
    [int] $ThumbnailWidth = 400
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$files = @(Get-ChildItem -LiteralPath $Path -Filter '*.png' -ErrorAction SilentlyContinue | Sort-Object Name)
if ($files.Count -eq 0)
{
    Write-Host "No screenshots in $Path."
    return
}

$imageHeight = [int]($ThumbnailWidth * 0.7)
$labelHeight = 18
$cellHeight = $imageHeight + $labelHeight
$rows = [int][Math]::Ceiling($files.Count / $Columns)

$sheet = [Drawing.Bitmap]::new($Columns * $ThumbnailWidth, $rows * $cellHeight)
$graphics = [Drawing.Graphics]::FromImage($sheet)
$font = [Drawing.Font]::new('Segoe UI', 9)
$stream = [IO.MemoryStream]::new()
try
{
    $graphics.Clear([Drawing.Color]::Magenta)
    $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    for ($i = 0; $i -lt $files.Count; $i++)
    {
        $x = ($i % $Columns) * $ThumbnailWidth
        $y = [int][Math]::Floor($i / $Columns) * $cellHeight
        $image = [Drawing.Image]::FromFile($files[$i].FullName)
        try
        {
            $graphics.FillRectangle([Drawing.Brushes]::White, $x, $y, $ThumbnailWidth, $labelHeight)
            $graphics.DrawString($files[$i].BaseName, $font, [Drawing.Brushes]::Black, $x + 2, $y)
            $graphics.DrawImage($image, $x, $y + $labelHeight, $ThumbnailWidth - 4, $imageHeight - 4)
        }
        finally
        {
            $image.Dispose()
        }
    }

    $codec = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
    $parameters = [Drawing.Imaging.EncoderParameters]::new(1)
    $parameters.Param[0] = [Drawing.Imaging.EncoderParameter]::new([Drawing.Imaging.Encoder]::Quality, 60L)
    $sheet.Save($stream, $codec, $parameters)

    $base64 = [Convert]::ToBase64String($stream.ToArray())
    Write-Host '::group::Screenshot overview (base64 JPEG)'
    Write-Host '-----BEGIN SCREENSHOT SHEET-----'
    for ($i = 0; $i -lt $base64.Length; $i += 4000)
    {
        Write-Host $base64.Substring($i, [Math]::Min(4000, $base64.Length - $i))
    }
    Write-Host '-----END SCREENSHOT SHEET-----'
    Write-Host '::endgroup::'
}
finally
{
    $stream.Dispose()
    $font.Dispose()
    $graphics.Dispose()
    $sheet.Dispose()
}
