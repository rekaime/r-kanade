<#
.SYNOPSIS
    审查模组打包产物（逻辑与依赖收束 + 禁入文件拦截 + 图片分辨率告警）。
    会被 scripts/build-mod.ps1 和 pre-push 自动调用。
.EXAMPLE
    .\scripts\checks\check-package.ps1 -ModId RoomSettingMemoryMod -ZipPath dist\RoomSettingMemoryMod-1.0.2.zip
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$ModId,
    [Parameter(Mandatory = $true)]
    [string]$ZipPath,
    [string]$StageDir = "",
    [switch]$AllowDebugSymbols,
    [int]$MaxImageDimension = 512,
    [int]$MaxImageSizeKB = 256
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

Add-Type -AssemblyName System.IO.Compression.FileSystem

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$errors = New-Object System.Collections.Generic.List[string]
$warnings = New-Object System.Collections.Generic.List[string]

if (-not (Test-Path -LiteralPath $ZipPath)) {
    throw "找不到待审查的分发包：$ZipPath"
}

$resolvedZip = (Resolve-Path -LiteralPath $ZipPath).Path
$zipFileInfo = Get-Item -LiteralPath $resolvedZip
$zipSizeKB = [Math]::Round($zipFileInfo.Length / 1KB, 1)

# 1. 检查 .csproj 逻辑与依赖收束（<Private>false</Private>）
$csprojPath = Join-Path $repoRoot ("mods\{0}\{0}.csproj" -f $ModId)
if (Test-Path -LiteralPath $csprojPath) {
    try {
        [xml]$projXml = Get-Content -LiteralPath $csprojPath -Raw -Encoding UTF8
        $refs = $projXml.SelectNodes("//Reference")
        foreach ($ref in $refs) {
            $inc = $ref.GetAttribute("Include")
            $privNode = $ref.SelectSingleNode("Private")
            $privVal = if ($null -ne $privNode) { $privNode.InnerText.Trim().ToLowerInvariant() } else { "" }
            if ($privVal -ne "false") {
                $errors.Add("项目引用 '$inc' 缺少 <Private>false</Private>（位于 $csprojPath），会导致依赖 DLL 被打入分发包。")
            }
        }
    } catch {
        $warnings.Add("解析 $csprojPath 失败：$($_.Exception.Message)")
    }
}

# 2. 检查 ZIP 内目录结构与禁入文件
$forbiddenExts = @(".exe", ".bat", ".cmd", ".ps1", ".sh", ".vbs", ".msi", ".log")
$forbiddenNames = @("state.json", "session.json", "account.json", "account.auth", "account.key", "local.props", "thumbs.db", ".ds_store", "desktop.ini")
$forbiddenDllPatterns = @(
    "^AstralParty\.Runtime\.dll$",
    "^CesiumLoader\.SDK\.dll$",
    "^CesiumLoader\.Analyzers\.dll$",
    "^UnityEngine(\..+)?\.dll$",
    "^Google\.Protobuf(\..+)?\.dll$",
    "^UniTask(\..+)?\.dll$",
    "^mscorlib\.dll$",
    "^System(\..+)?\.dll$"
)
$imageExts = @(".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp")

$entries = New-Object System.Collections.Generic.List[object]
$localPathPattern = '(?i)([A-Z]:\\Users\\(?!<|your|user\b|username\b|example\b|\$|%)[A-Za-z0-9._-]+|/(?:Users|home)/(?!<|your|user\b|username\b|example\b)[A-Za-z0-9._-]+)'
$badPermEntries = New-Object System.Collections.Generic.List[string]
$za = [System.IO.Compression.ZipFile]::OpenRead($resolvedZip)
try {
    foreach ($e in $za.Entries) {
        if ($e.FullName.EndsWith("/") -or $e.FullName.EndsWith("\")) { continue }
        if ($e.FullName.Contains("\")) {
            $errors.Add("包内条目包含非标准反斜杠路径分隔符：$($e.FullName)（请使用标准 '/'，避免 Linux/Android 解压异常）")
        }
        $norm = $e.FullName -replace "\\", "/"
        $fileName = [System.IO.Path]::GetFileName($norm)
        $ext = [System.IO.Path]::GetExtension($fileName).ToLowerInvariant()
        $unixMode = ($e.ExternalAttributes -shr 16) -band 0xFFFF
        if ($unixMode -ne 0x81A4) {
            $badPermEntries.Add($norm)
        }
        if ($ext -in @(".dll", ".json", ".md", ".txt")) {
            $ms = New-Object System.IO.MemoryStream
            $es = $e.Open()
            try { $es.CopyTo($ms) } finally { $es.Dispose() }
            $rawText = [System.Text.Encoding]::UTF8.GetString($ms.ToArray())
            $ms.Dispose()
            $pm = [regex]::Match($rawText, $localPathPattern)
            if ($pm.Success) {
                $errors.Add("包内文件残留本机用户路径（$($pm.Value)）：$norm（请检查 Directory.Build.props 的 <PathMap> 与脱敏配置）")
            }
        }
        $entries.Add([PSCustomObject]@{
            Path = $norm
            Name = $fileName
            Ext  = $ext
            Size = $e.Length
            Compressed = $e.CompressedLength
        })
    }
} finally {
    $za.Dispose()
}

if ($badPermEntries.Count -gt 0) {
    $sample = ($badPermEntries | Select-Object -First 3) -join ", "
    $errors.Add("包内有 $($badPermEntries.Count) 个文件权限非标准 Unix 0644（示例：$sample），请使用 scripts/build-mod.ps1 打包。")
}

$normPaths = @($entries | ForEach-Object { $_.Path.ToLowerInvariant() })
$required = @(
    ("$ModId/$ModId.dll").ToLowerInvariant(),
    ("$ModId/$ModId.json").ToLowerInvariant(),
    ("$ModId/readme.md").ToLowerInvariant(),
    ("$ModId/license").ToLowerInvariant()
)
foreach ($req in $required) {
    if ($normPaths -notcontains $req) {
        $errors.Add("分发包缺少必备文件：$req")
    }
}

$codeBytes = [long]0
$imageBytes = [long]0
$otherBytes = [long]0
$imageCount = 0

foreach ($e in $entries) {
    $lowerName = $e.Name.ToLowerInvariant()

    if ($e.Path -notlike "$ModId/*") {
        $errors.Add("包内文件路径未位于顶层目录 '$ModId/' 下：$($e.Path)")
    }
    if ($forbiddenExts -contains $e.Ext) {
        $errors.Add("包内禁止包含可执行脚本或日志文件：$($e.Path)")
    }
    if (-not $AllowDebugSymbols -and $e.Ext -eq ".pdb") {
        $errors.Add("正式分发包禁止包含调试符号文件（.pdb）：$($e.Path)")
    }
    if ($forbiddenNames -contains $lowerName) {
        $errors.Add("包内禁止包含运行态或系统垃圾文件：$($e.Path)")
    }
    if ($e.Ext -eq ".dll" -and $lowerName -ne ("$ModId.dll").ToLowerInvariant()) {
        foreach ($pat in $forbiddenDllPatterns) {
            if ($e.Name -match $pat) {
                $errors.Add("包内夹带了游戏或 SDK 引用程序集：$($e.Path)（请检查 .csproj 的 <Private>false</Private>）")
                break
            }
        }
    }

    if ($e.Ext -eq ".dll" -or $e.Ext -eq ".pdb") {
        $codeBytes += $e.Size
    } elseif ($imageExts -contains $e.Ext) {
        $imageBytes += $e.Size
        $imageCount++
    } else {
        $otherBytes += $e.Size
    }
}

# 3. 逻辑体积异常提示（非图片代码负载过大时提醒收束依赖）
if ($codeBytes -gt (512 * 1KB)) {
    $warnings.Add(("代码产物（DLL+PDB）未压缩体积为 {0} KB（> 512 KB），请确认未引入冗余依赖或调试资源。" -f [Math]::Round($codeBytes / 1KB, 1)))
}

# 4. 检查包内图片分辨率与体积（复用 check-image.ps1，仅告警不修改原图）
$imageChecker = Join-Path $PSScriptRoot "check-image.ps1"
if ($imageCount -gt 0 -and (Test-Path -LiteralPath $imageChecker)) {
    $imgScanDir = $StageDir
    if ([string]::IsNullOrWhiteSpace($imgScanDir) -or -not (Test-Path -LiteralPath $imgScanDir)) {
        $candidate = Join-Path $repoRoot ("dist\_stage\{0}\{0}" -f $ModId)
        if (Test-Path -LiteralPath $candidate) { $imgScanDir = $candidate }
    }
    if (-not [string]::IsNullOrWhiteSpace($imgScanDir) -and (Test-Path -LiteralPath $imgScanDir)) {
        & $imageChecker -Paths $imgScanDir -MaxDimension $MaxImageDimension -MaxSizeKB $MaxImageSizeKB
    } else {
        $warnings.Add("检测到包内含 $imageCount 张图片，但未提供暂存目录，跳过分辨率详检。")
    }
}

Write-Host ("=== 包审查摘要：{0} ===" -f $zipFileInfo.Name) -ForegroundColor Cyan
Write-Host ("  总压缩体积：{0} KB | 文件数：{1} | 代码(未压)：{2} KB | 图片(未压)：{3} KB ({4} 张) | 其他：{5} KB" -f `
    $zipSizeKB, $entries.Count, [Math]::Round($codeBytes / 1KB, 1), [Math]::Round($imageBytes / 1KB, 1), $imageCount, [Math]::Round($otherBytes / 1KB, 1))

# 5. 输出包内 config.json 默认值摘要，防止把本地测试值（如 threshold=1）误带进正式包
$cfgSummary = $null
$zaCfg = [System.IO.Compression.ZipFile]::OpenRead($resolvedZip)
try {
    $cfgEntry = $zaCfg.Entries | Where-Object { ($_.FullName -replace "\\", "/").ToLowerInvariant() -eq ("$ModId/config.json").ToLowerInvariant() } | Select-Object -First 1
    if ($null -ne $cfgEntry) {
        $sr = New-Object System.IO.StreamReader($cfgEntry.Open(), [System.Text.Encoding]::UTF8)
        try {
            $cfgObj = $sr.ReadToEnd() | ConvertFrom-Json
            $pairs = New-Object System.Collections.Generic.List[string]
            foreach ($prop in $cfgObj.PSObject.Properties) {
                if ($prop.Name -eq "_comments") { continue }
                $valStr = if ($null -eq $prop.Value) { "null" } elseif ($prop.Value -is [string]) { "`"$($prop.Value)`"" } else { "$($prop.Value)" }
                $pairs.Add(("{0}={1}" -f $prop.Name, $valStr))
            }
            if ($pairs.Count -gt 0) { $cfgSummary = $pairs -join ", " }
        } finally {
            $sr.Close()
        }
    }
} catch {
    $warnings.Add("解析包内 config.json 失败：$($_.Exception.Message)")
} finally {
    $zaCfg.Dispose()
}
if (-not [string]::IsNullOrEmpty($cfgSummary)) {
    Write-Host ("  默认配置：{0}" -f $cfgSummary) -ForegroundColor DarkGray
}

foreach ($w in $warnings) {
    Write-Host ("[WARN][Package] $w") -ForegroundColor Yellow
}
foreach ($err in $errors) {
    Write-Host ("[FAIL][Package] $err") -ForegroundColor Red
}

if ($errors.Count -gt 0) {
    Write-Host ("[FAIL] 包审查未通过（{0} 项阻断）。" -f $errors.Count) -ForegroundColor Red
    exit 1
}

Write-Host ("[OK] 包审查通过：{0}" -f $zipFileInfo.Name) -ForegroundColor Green
exit 0
