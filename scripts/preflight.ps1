<#
.SYNOPSIS
    模组发版/投稿前一键轻体检脚本：
    版本一致性 -> Release 构建与包审查 -> apcsm check/verify -> 关键纯逻辑回归 -> 可选封面图检查与游戏日志抽查 -> 输出 SHA-256 交付清单。
.EXAMPLE
    .\scripts\preflight.ps1 -ModId PveSelectEnhanceMod
    .\scripts\preflight.ps1 -ModId PveSelectEnhanceMod -CoverPath path\to\cover.png -CheckLogs
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$ModId,
    [string]$CoverPath = "",
    [switch]$CheckLogs,
    [string]$GameDir = ""
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

$repoRoot = Split-Path -Parent $PSScriptRoot
$modDir = Join-Path $repoRoot ("mods\{0}" -f $ModId)
if (-not (Test-Path -LiteralPath $modDir)) {
    throw "找不到模组目录：$modDir"
}

$warnings = New-Object System.Collections.Generic.List[string]

function Strip-CSharpComments {
    param([string]$Code)
    if ([string]::IsNullOrEmpty($Code)) { return "" }
    $noBlock = [regex]::Replace($Code, "/\*[\s\S]*?\*/", " ")
    return [regex]::Replace($noBlock, "//[^\r\n]*", "")
}

function Read-SharedText {
    param([string]$FilePath)
    $fs = [System.IO.File]::Open($FilePath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    try {
        $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8)
        try { return $sr.ReadToEnd() } finally { $sr.Close() }
    } finally {
        $fs.Close()
    }
}

Write-Host ("================ Preflight 发版体检：{0} ================" -f $ModId) -ForegroundColor Cyan

# 1. 元数据与四处版本号一致性检查
Write-Host "[1/6] 检查元数据与版本号一致性..." -ForegroundColor Cyan
$asmPath = Join-Path $modDir "AssemblyInfo.cs"
$sidecarPath = Join-Path $modDir ("{0}.json" -f $ModId)
$csprojPath = Join-Path $modDir ("{0}.csproj" -f $ModId)
$entryPath = Join-Path $modDir "ModEntry.cs"

if (-not (Test-Path -LiteralPath $asmPath)) { throw "缺少 AssemblyInfo.cs" }
if (-not (Test-Path -LiteralPath $sidecarPath)) { throw "缺少 $ModId.json，请先运行 apcsm sync mods\$ModId" }

$asmNoComments = Strip-CSharpComments (Get-Content -LiteralPath $asmPath -Raw -Encoding UTF8)
$manifestMatch = [regex]::Match($asmNoComments, "\[\s*assembly\s*:\s*ModManifest\s*\(([\s\S]*?)\)\s*\]")
if (-not $manifestMatch.Success) { throw "未在 AssemblyInfo.cs 解析到 [assembly: ModManifest(...)]" }

$posStrings = [regex]::Matches($manifestMatch.Groups[1].Value, '"([^"\\]*(?:\\.[^"\\]*)*)"')
$asmName = if ($posStrings.Count -ge 1) { $posStrings[0].Groups[1].Value } else { "" }
$asmVer = if ($posStrings.Count -ge 2) { $posStrings[1].Groups[1].Value } else { "" }

$sidecar = Get-Content -LiteralPath $sidecarPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($sidecar.version -ne $asmVer) { throw "sidecar version($($sidecar.version)) != AssemblyInfo($asmVer)，请运行 apcsm sync mods\$ModId" }
if ($sidecar.name -ne $asmName) { throw "sidecar name 与 AssemblyInfo 不一致，请运行 apcsm sync mods\$ModId" }

[xml]$projXml = Get-Content -LiteralPath $csprojPath -Raw -Encoding UTF8
$verNode = $projXml.SelectSingleNode("//PropertyGroup/Version")
if ($null -ne $verNode -and $verNode.InnerText.Trim() -ne $asmVer) {
    throw "$ModId.csproj <Version>($($verNode.InnerText.Trim())) != AssemblyInfo($asmVer)"
}

if (Test-Path -LiteralPath $entryPath) {
    $entryNoComments = Strip-CSharpComments (Get-Content -LiteralPath $entryPath -Raw -Encoding UTF8)
    $ev = [regex]::Match($entryNoComments, 'override\s+string\s+Version\s*=>\s*"([^"]+)"')
    if ($ev.Success -and $ev.Groups[1].Value -ne $asmVer) {
        throw "ModEntry.cs Version($($ev.Groups[1].Value)) != AssemblyInfo($asmVer)"
    }
}

$rootReadme = Join-Path $repoRoot "README.md"
if (Test-Path -LiteralPath $rootReadme) {
    $rootReadmeText = Get-Content -LiteralPath $rootReadme -Raw -Encoding UTF8
    if ($rootReadmeText -notmatch [regex]::Escape($ModId)) {
        $warnings.Add("根目录 README.md 尚未列出 $ModId/，提交前可顺手补入目录树。")
    }
}
Write-Host ("  [OK] 版本一致：{0} v{1}（permissions={2}, sdk={3}）" -f $sidecar.name, $asmVer, $sidecar.permissions, $sidecar.sdkVersion) -ForegroundColor Green

# 2. Release 构建 + 打包 + check-package（含默认配置摘要与图片规格）
Write-Host "[2/6] 执行 Release 构建与包审查..." -ForegroundColor Cyan
& (Join-Path $PSScriptRoot "build-mod.ps1") -ModId $ModId
if ($LASTEXITCODE -ne 0) { throw "build-mod.ps1 失败" }

$zipPath = Join-Path $repoRoot ("dist\{0}-{1}.zip" -f $ModId, $asmVer)
if (-not (Test-Path -LiteralPath $zipPath)) { throw "未找到生成的安装包：$zipPath" }

# 3. apcsm check + apcsm verify
Write-Host "[3/6] 执行 apcsm check 与 apcsm verify..." -ForegroundColor Cyan
$hasApcsm = $null -ne (Get-Command apcsm -ErrorAction SilentlyContinue)
if ($hasApcsm) {
    $checkJsonRaw = (& apcsm check $modDir --json) -join "`n"
    if ($LASTEXITCODE -ne 0) {
        Write-Host $checkJsonRaw -ForegroundColor Red
        throw "apcsm check 未通过"
    }
    $checkRes = $checkJsonRaw | ConvertFrom-Json
    if (-not $checkRes.ok -or $checkRes.errors -gt 0 -or $checkRes.warnings -gt 0) {
        Write-Host $checkJsonRaw -ForegroundColor Yellow
        throw ("apcsm check 存在告警或错误（errors={0}, warnings={1}）" -f $checkRes.errors, $checkRes.warnings)
    }
    Write-Host "  [OK] apcsm check: 0 errors, 0 warnings" -ForegroundColor Green

    $stageModDir = Join-Path $repoRoot ("dist\_stage\{0}\{0}" -f $ModId)
    & apcsm verify $stageModDir
    if ($LASTEXITCODE -ne 0) { throw "apcsm verify 未通过" }
} else {
    $warnings.Add("未检测到 apcsm CLI，跳过 apcsm check / verify。")
}

# 4. 关键纯逻辑回归
Write-Host "[4/6] 执行关键纯逻辑回归..." -ForegroundColor Cyan
$logicScript = Join-Path $PSScriptRoot "test-logic.ps1"
if (Test-Path -LiteralPath $logicScript) {
    & $logicScript -Mods $ModId -SkipBuild
    if ($LASTEXITCODE -ne 0) { throw "关键纯逻辑回归失败" }
}

# 5. 封面图核检（可选）
Write-Host "[5/6] 封面图规格检查..." -ForegroundColor Cyan
if (-not [string]::IsNullOrWhiteSpace($CoverPath)) {
    if (-not (Test-Path -LiteralPath $CoverPath)) {
        throw "找不到指定的封面图：$CoverPath"
    }
    & (Join-Path $PSScriptRoot "checks\check-image.ps1") -Paths @($CoverPath)
    Add-Type -AssemblyName System.Drawing
    $img = [System.Drawing.Image]::FromFile((Resolve-Path -LiteralPath $CoverPath).Path)
    try {
        $sizeKB = [Math]::Round((Get-Item -LiteralPath $CoverPath).Length / 1KB, 1)
        Write-Host ("  封面图：{0}x{1}, {2} KB" -f $img.Width, $img.Height, $sizeKB) -ForegroundColor Green
        if ($img.Width -ne $img.Height) {
            $warnings.Add(("封面图非 1:1 正方形（{0}x{1}），工坊可能会居中裁切边缘。" -f $img.Width, $img.Height))
        }
    } finally {
        $img.Dispose()
    }
} else {
    Write-Host "  [SKIP] 未传入 -CoverPath，跳过封面图检查。" -ForegroundColor DarkGray
}

# 6. 游戏日志抽查（可选）
Write-Host "[6/6] 最近一次游戏日志抽查..." -ForegroundColor Cyan
if ($CheckLogs) {
    if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = $env:ASTRAL_PARTY_GAME_DIR }
    if ([string]::IsNullOrWhiteSpace($GameDir)) {
        $lpPath = Join-Path $repoRoot "local.props"
        if (Test-Path -LiteralPath $lpPath) {
            try {
                [xml]$lpDoc = Get-Content -LiteralPath $lpPath -Raw -Encoding UTF8
                $gNode = $lpDoc.SelectSingleNode("//PropertyGroup/AstralPartyGameDir")
                if ($gNode) { $GameDir = $gNode.InnerText.Trim() }
            } catch {}
        }
    }
    $logDir = if (-not [string]::IsNullOrWhiteSpace($GameDir)) { Join-Path $GameDir "AstralParty_ModLoader\logs" } else { "" }
    if ([string]::IsNullOrWhiteSpace($logDir) -or -not (Test-Path -LiteralPath $logDir)) {
        $warnings.Add("未定位到游戏日志目录，跳过 -CheckLogs。")
    } else {
        $latestLoader = Get-ChildItem -LiteralPath $logDir -Filter "cesium-loader-*.log" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($null -ne $latestLoader) {
            $loaderText = Read-SharedText $latestLoader.FullName
            $hit = ($loaderText -split "`r?`n") | Where-Object { $_ -match ("\b" + [regex]::Escape($ModId) + "\b") } | Select-Object -Last 1
            if ($null -ne $hit) {
                Write-Host ("  最近加载记录 ({0})：{1}" -f $latestLoader.Name, $hit.Trim()) -ForegroundColor Green
                if ($hit -notmatch ("\b" + [regex]::Escape($asmVer) + "\b")) {
                    $warnings.Add("最近一次游戏日志中加载的 $ModId 版本与当前源码 v$asmVer 不一致，请注意是否已完成本版本实机验证。")
                }
            } else {
                $warnings.Add("最近一次加载日志 ($($latestLoader.Name)) 中未发现 $ModId（尚未在游戏内实机加载）。")
            }
        }
        $recentErrs = @(Get-ChildItem -LiteralPath $logDir -Filter "mod-errors-*.log" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 3)
        foreach ($ef in $recentErrs) {
            $eText = Read-SharedText $ef.FullName
            if ($eText -match [regex]::Escape($ModId)) {
                $warnings.Add("在错误日志 $($ef.Name) 中检测到 $ModId 相关异常记录，发版前请先排查！")
            }
        }
    }
} else {
    Write-Host "  [SKIP] 未传入 -CheckLogs，跳过实机日志抽查。" -ForegroundColor DarkGray
}

# 交付摘要
$zipInfo = Get-Item -LiteralPath $zipPath
$sha256 = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()

Write-Host "`n================ 交付摘要 ================" -ForegroundColor Cyan
Write-Host ("  模组名称：{0} ({1} v{2})" -f $sidecar.name, $ModId, $asmVer)
Write-Host ("  权限掩码：{0} | SDK：{1}" -f $sidecar.permissions, $sidecar.sdkVersion)
Write-Host ("  分发包路径：{0}" -f $zipPath)
Write-Host ("  分发包体积：{0} KB ({1} bytes)" -f [Math]::Round($zipInfo.Length / 1KB, 1), $zipInfo.Length)
Write-Host ("  SHA-256  ：{0}" -f $sha256)

foreach ($w in $warnings) {
    Write-Host ("[WARN][Preflight] {0}" -f $w) -ForegroundColor Yellow
}
Write-Host ("[OK][Preflight] {0} v{1} 体检通过（{2} 条提醒）。" -f $ModId, $asmVer, $warnings.Count) -ForegroundColor Green
exit 0
