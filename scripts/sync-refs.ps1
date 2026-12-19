<#
.SYNOPSIS
    只读复制本机已安装的 CesiumLoader SDK、官方 Roslyn 分析器与 AstralParty.Toys Protocol 程序集到工作区 refs/。
    优先读取命令行参数，其次读取环境变量 ASTRAL_PARTY_GAME_DIR / ASTRAL_PARTY_TOYS_DIR 与根目录 local.props。
#>
param(
    [string]$GameDir = "",
    [string]$ToysDir = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$localPropsPath = Join-Path $repoRoot "local.props"

function Read-LocalProp([string]$name) {
    if (-not (Test-Path $localPropsPath)) { return "" }
    try {
        [xml]$doc = Get-Content $localPropsPath -Raw -Encoding UTF8
        $node = $doc.SelectSingleNode("//PropertyGroup/$name")
        if ($node) { return $node.InnerText.Trim() }
    } catch {}
    return ""
}

if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = $env:ASTRAL_PARTY_GAME_DIR }
if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = Read-LocalProp "AstralPartyGameDir" }
if ([string]::IsNullOrWhiteSpace($GameDir)) {
    $defaultSteam = "C:\Program Files (x86)\Steam\steamapps\common\Astral Party\8vJXn6CN"
    if (Test-Path $defaultSteam) { $GameDir = $defaultSteam }
}

if ([string]::IsNullOrWhiteSpace($ToysDir)) { $ToysDir = $env:ASTRAL_PARTY_TOYS_DIR }
if ([string]::IsNullOrWhiteSpace($ToysDir)) { $ToysDir = Read-LocalProp "AstralPartyToysDir" }

$sdkTarget = Join-Path $repoRoot "refs\sdk"
$gameTarget = Join-Path $repoRoot "refs\game"
New-Item -ItemType Directory -Force -Path $sdkTarget, $gameTarget | Out-Null

if (-not [string]::IsNullOrWhiteSpace($GameDir)) {
    $sdkSource = Join-Path $GameDir "AstralParty_ModLoader\sdk"
    if (Test-Path $sdkSource) {
        Copy-Item -Path (Join-Path $sdkSource "CesiumLoader.SDK.*") -Destination $sdkTarget -Force
        Write-Host "[OK] 已同步 CesiumLoader.SDK -> $sdkTarget"
    } else {
        Write-Warning "未找到 SDK 目录：$sdkSource"
    }
} else {
    Write-Warning "未指定 GameDir。请传 -GameDir、设置环境变量 ASTRAL_PARTY_GAME_DIR 或配置 local.props。"
}

if (-not [string]::IsNullOrWhiteSpace($ToysDir)) {
    $protoSource = Join-Path $ToysDir "Protocol"
    if (Test-Path $protoSource) {
        Copy-Item -Path (Join-Path $protoSource "*.dll") -Destination $gameTarget -Force
        Write-Host "[OK] 已同步游戏热更与 Unity 引用程序集 -> $gameTarget"
    } else {
        Write-Warning "未找到 Protocol 目录：$protoSource"
    }
} else {
    Write-Warning "未指定 ToysDir。请传 -ToysDir、设置环境变量 ASTRAL_PARTY_TOYS_DIR 或配置 local.props。"
}

$apcsmStore = Join-Path $env:USERPROFILE ".dotnet\tools\.store\apcsm"
if (Test-Path $apcsmStore) {
    $analyzer = Get-ChildItem -Path $apcsmStore -Recurse -Filter "CesiumLoader.Analyzers.dll" -File |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if ($analyzer) {
        Copy-Item -Path $analyzer.FullName -Destination (Join-Path $sdkTarget "CesiumLoader.Analyzers.dll") -Force
        Write-Host "[OK] 已同步官方 Roslyn 分析器 -> $sdkTarget\CesiumLoader.Analyzers.dll"
    }
} else {
    Write-Host "提示：安装 apcsm CLI（dotnet tool install -g apcsm）后再次运行本脚本，可自动同步官方分析器 CesiumLoader.Analyzers.dll。"
}
