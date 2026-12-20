<#
.SYNOPSIS
    轻量图片下采样工具（Windows 原生 System.Drawing，零外部依赖）。
    默认输出新文件不覆盖原图；如需原地覆盖请显式传入 -InPlace。
.EXAMPLE
    .\scripts\downsample-image.ps1 -InputPath .\cover.jpg -MaxDimension 512
    .\scripts\downsample-image.ps1 -InputPath .\cover.png -MaxDimension 256 -SquareCrop
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$InputPath,
    [string]$OutputPath = "",
    [ValidateRange(32, 4096)]
    [int]$MaxDimension = 512,
    [ValidateRange(50, 100)]
    [int]$Quality = 90,
    [switch]$SquareCrop,
    [switch]$InPlace
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

if (-not (Test-Path -LiteralPath $InputPath)) {
    throw "找不到输入图片：$InputPath"
}

$resolvedIn = (Resolve-Path -LiteralPath $InputPath).Path
$ext = [System.IO.Path]::GetExtension($resolvedIn).ToLowerInvariant()
if ($ext -eq ".webp") {
    throw "Windows 原生 System.Drawing 不支持直接编码 .webp，请先转为 .png 或 .jpg 后再下采样。"
}
if (@(".png", ".jpg", ".jpeg", ".bmp", ".gif") -notcontains $ext) {
    throw "不支持的图片格式：$ext（支持 .png / .jpg / .jpeg / .bmp / .gif）"
}

$origBytes = [System.IO.File]::ReadAllBytes($resolvedIn)
$origKB = [Math]::Round($origBytes.Length / 1KB, 1)

$inStream = New-Object System.IO.MemoryStream(,$origBytes)
$src = [System.Drawing.Image]::FromStream($inStream)
try {
    $srcW = $src.Width
    $srcH = $src.Height

    $cropX = 0
    $cropY = 0
    $cropW = $srcW
    $cropH = $srcH
    if ($SquareCrop -and $srcW -ne $srcH) {
        $side = [Math]::Min($srcW, $srcH)
        $cropX = [int][Math]::Floor(($srcW - $side) / 2.0)
        $cropY = [int][Math]::Floor(($srcH - $side) / 2.0)
        $cropW = $side
        $cropH = $side
    }

    $maxSide = [Math]::Max($cropW, $cropH)
    if ($maxSide -gt $MaxDimension) {
        $scale = [double]$MaxDimension / [double]$maxSide
        $dstW = [Math]::Max(1, [int][Math]::Round($cropW * $scale))
        $dstH = [Math]::Max(1, [int][Math]::Round($cropH * $scale))
    } else {
        $dstW = $cropW
        $dstH = $cropH
    }

    if ([string]::IsNullOrWhiteSpace($OutputPath)) {
        if ($InPlace) {
            $OutputPath = $resolvedIn
        } else {
            $dir = [System.IO.Path]::GetDirectoryName($resolvedIn)
            $base = [System.IO.Path]::GetFileNameWithoutExtension($resolvedIn)
            $OutputPath = Join-Path $dir ("{0}_{1}x{2}{3}" -f $base, $dstW, $dstH, $ext)
        }
    }

    $outExt = [System.IO.Path]::GetExtension($OutputPath).ToLowerInvariant()
    $pixelFormat = if ($outExt -eq ".jpg" -or $outExt -eq ".jpeg") {
        [System.Drawing.Imaging.PixelFormat]::Format24bppRgb
    } else {
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb
    }

    $bmp = New-Object System.Drawing.Bitmap($dstW, $dstH, $pixelFormat)
    try {
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try {
            $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
            $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

            if ($outExt -eq ".jpg" -or $outExt -eq ".jpeg") {
                $g.Clear([System.Drawing.Color]::White)
                $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceOver
            }

            $srcRect = New-Object System.Drawing.Rectangle($cropX, $cropY, $cropW, $cropH)
            $dstRect = New-Object System.Drawing.Rectangle(0, 0, $dstW, $dstH)
            $g.DrawImage($src, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
        } finally {
            $g.Dispose()
        }

        $outStream = New-Object System.IO.MemoryStream
        try {
            if ($outExt -eq ".jpg" -or $outExt -eq ".jpeg") {
                $codec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq "image/jpeg" } | Select-Object -First 1
                $ep = New-Object System.Drawing.Imaging.EncoderParameters(1)
                $ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter([System.Drawing.Imaging.Encoder]::Quality, [long]$Quality)
                $bmp.Save($outStream, $codec, $ep)
                $ep.Dispose()
            } elseif ($outExt -eq ".bmp") {
                $bmp.Save($outStream, [System.Drawing.Imaging.ImageFormat]::Bmp)
            } elseif ($outExt -eq ".gif") {
                $bmp.Save($outStream, [System.Drawing.Imaging.ImageFormat]::Gif)
            } else {
                $bmp.Save($outStream, [System.Drawing.Imaging.ImageFormat]::Png)
            }

            $outDir = [System.IO.Path]::GetDirectoryName([System.IO.Path]::GetFullPath($OutputPath))
            if (-not [string]::IsNullOrWhiteSpace($outDir)) {
                New-Item -ItemType Directory -Force -Path $outDir | Out-Null
            }
            [System.IO.File]::WriteAllBytes($OutputPath, $outStream.ToArray())
        } finally {
            $outStream.Dispose()
        }
    } finally {
        $bmp.Dispose()
    }

    $outKB = [Math]::Round((Get-Item -LiteralPath $OutputPath).Length / 1KB, 1)
    Write-Host ("[OK] 下采样完成：{0}x{1} ({2} KB) -> {3}x{4} ({5} KB)" -f $srcW, $srcH, $origKB, $dstW, $dstH, $outKB) -ForegroundColor Green
    Write-Host ("     输出文件：{0}" -f $OutputPath)
} finally {
    $src.Dispose()
    $inStream.Dispose()
}
