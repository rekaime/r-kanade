<#
.SYNOPSIS
    检查图片分辨率与体积，对超出图标/贴图合理规格的高分原图发出告警（不修改原图、不阻断）。
.EXAMPLE
    .\scripts\checks\check-image.ps1 -Paths .\mods\MyMod\data
    .\scripts\checks\check-image.ps1 -Paths .\icon.png -MaxDimension 512 -MaxSizeKB 256
#>
param(
    [Parameter(Mandatory = $true)]
    [string[]]$Paths,
    [int]$MaxDimension = 512,
    [int]$MaxSizeKB = 256,
    [int]$MaxDetailCount = 5
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$imageExts = @(".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp")

function Get-WebpDimensions {
    param([byte[]]$Bytes)
    if ($null -eq $Bytes -or $Bytes.Length -lt 30) { return $null }
    $riff = [System.Text.Encoding]::ASCII.GetString($Bytes, 0, 4)
    $webp = [System.Text.Encoding]::ASCII.GetString($Bytes, 8, 4)
    if ($riff -ne "RIFF" -or $webp -ne "WEBP") { return $null }

    $chunk = [System.Text.Encoding]::ASCII.GetString($Bytes, 12, 4)
    if ($chunk -eq "VP8X" -and $Bytes.Length -ge 30) {
        $w = 1 + ($Bytes[24] -bor ($Bytes[25] -shl 8) -bor ($Bytes[26] -shl 16))
        $h = 1 + ($Bytes[27] -bor ($Bytes[28] -shl 8) -bor ($Bytes[29] -shl 16))
        return @{ Width = $w; Height = $h }
    }
    if ($chunk -eq "VP8L" -and $Bytes.Length -ge 25 -and $Bytes[20] -eq 0x2F) {
        $bits = [uint32]$Bytes[21] -bor ([uint32]$Bytes[22] -shl 8) -bor ([uint32]$Bytes[23] -shl 16) -bor ([uint32]$Bytes[24] -shl 24)
        $w = 1 + [int]($bits -band 0x3FFF)
        $h = 1 + [int](($bits -shr 14) -band 0x3FFF)
        return @{ Width = $w; Height = $h }
    }
    if ($chunk -eq "VP8 " -and $Bytes.Length -ge 30) {
        $w = ([int]$Bytes[26] -bor ([int]$Bytes[27] -shl 8)) -band 0x3FFF
        $h = ([int]$Bytes[28] -bor ([int]$Bytes[29] -shl 8)) -band 0x3FFF
        return @{ Width = $w; Height = $h }
    }
    return $null
}

function Get-ImageDimensions {
    param([string]$FilePath)
    $ext = [System.IO.Path]::GetExtension($FilePath).ToLowerInvariant()
    $bytes = [System.IO.File]::ReadAllBytes($FilePath)

    if ($ext -eq ".webp") {
        return Get-WebpDimensions -Bytes $bytes
    }

    $ms = New-Object System.IO.MemoryStream(,$bytes)
    try {
        $img = [System.Drawing.Image]::FromStream($ms, $false, $false)
        try {
            return @{ Width = $img.Width; Height = $img.Height }
        } finally {
            $img.Dispose()
        }
    } finally {
        $ms.Dispose()
    }
}

$targetFiles = New-Object System.Collections.Generic.List[string]
foreach ($p in $Paths) {
    if ([string]::IsNullOrWhiteSpace($p) -or -not (Test-Path -LiteralPath $p)) { continue }
    $item = Get-Item -LiteralPath $p
    if ($item.PSIsContainer) {
        Get-ChildItem -LiteralPath $item.FullName -Recurse -File | ForEach-Object {
            if ($imageExts -contains $_.Extension.ToLowerInvariant()) {
                $targetFiles.Add($_.FullName)
            }
        }
    } else {
        if ($imageExts -contains $item.Extension.ToLowerInvariant()) {
            $targetFiles.Add($item.FullName)
        }
    }
}

$oversized = New-Object System.Collections.Generic.List[object]
$parseWarnCount = 0
foreach ($file in ($targetFiles | Sort-Object -Unique)) {
    $fi = Get-Item -LiteralPath $file
    $sizeKB = [Math]::Round($fi.Length / 1KB, 1)
    $dims = $null
    try {
        $dims = Get-ImageDimensions -FilePath $file
    } catch {
        Write-Host ("[WARN][Image] 无法解析图片尺寸：{0} ({1} KB) — {2}" -f $file, $sizeKB, $_.Exception.Message) -ForegroundColor Yellow
        $parseWarnCount++
        continue
    }

    $overDim = ($null -ne $dims) -and ($dims.Width -gt $MaxDimension -or $dims.Height -gt $MaxDimension)
    $overSize = $fi.Length -gt ($MaxSizeKB * 1KB)
    if ($overDim -or $overSize) {
        $dimText = if ($null -ne $dims) { "$($dims.Width)x$($dims.Height)" } else { "未知分辨率" }
        $oversized.Add([PSCustomObject]@{
            Path    = $file
            Name    = $fi.Name
            DimText = $dimText
            SizeKB  = $sizeKB
            Bytes   = $fi.Length
        })
    }
}

if ($oversized.Count -gt 0) {
    if ($oversized.Count -le $MaxDetailCount) {
        foreach ($item in $oversized) {
            Write-Host ("[WARN][Image] 图片偏大：{0} ({1}, {2} KB；建议 <= {3}px 且 <= {4} KB)" -f $item.Path, $item.DimText, $item.SizeKB, $MaxDimension, $MaxSizeKB) -ForegroundColor Yellow
            Write-Host ("              建议：先截图裁剪局部，或运行 .\scripts\downsample-image.ps1 -InputPath `"{0}`" -MaxDimension {1}" -f $item.Path, $MaxDimension) -ForegroundColor DarkYellow
        }
        Write-Host ("[INFO][Image] 共检出 {0} 张高分/偏大图片（仅提示，不阻断，未修改原图）。" -f $oversized.Count) -ForegroundColor Yellow
    } else {
        $topList = @($oversized | Sort-Object Bytes -Descending | Select-Object -First 3)
        Write-Host ("[INFO][Image] 共检出 {0} 张高分/偏大图片（> {1}px 或 > {2} KB，仅列体积前 3，已折叠其余 {3} 张；仅提示，不阻断，未修改原图）：" -f $oversized.Count, $MaxDimension, $MaxSizeKB, ($oversized.Count - $topList.Count)) -ForegroundColor Yellow
        foreach ($item in $topList) {
            Write-Host ("              - {0} ({1}, {2} KB)" -f $item.Name, $item.DimText, $item.SizeKB) -ForegroundColor DarkYellow
        }
    }
} elseif ($parseWarnCount -gt 0) {
    Write-Host ("[INFO][Image] 共 {0} 张图片未能解析尺寸（仅提示，不阻断）。" -f $parseWarnCount) -ForegroundColor Yellow
}

exit 0
