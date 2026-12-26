<#
.SYNOPSIS
    零框架关键纯逻辑回归测试调度脚本（不引入 xUnit/Moq，直接加载 Release DLL 验证核心边界与序列化容错）。
    按模组自动发现 scripts/tests/<ModId>.ps1，彻底避免多模组并行开发时的单文件冲突。
.EXAMPLE
    .\scripts\test-logic.ps1
    .\scripts\test-logic.ps1 -Mods FemmeSouleMoveMod
#>
param(
    [string[]]$Mods = @(),
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

$repoRoot = Split-Path -Parent $PSScriptRoot
$testsDir = Join-Path $PSScriptRoot "tests"
$testFiles = if (Test-Path -LiteralPath $testsDir) {
    @(Get-ChildItem -LiteralPath $testsDir -Filter "*.ps1" -File | Sort-Object BaseName)
} else {
    @()
}

$testMap = [ordered]@{}
foreach ($tf in $testFiles) {
    $testMap[$tf.BaseName] = $tf.FullName
}
$supportedMods = @($testMap.Keys)

$targets = if ($Mods.Count -gt 0) {
    @($Mods | Where-Object { $supportedMods -contains $_ })
} else {
    $supportedMods
}

if ($targets.Count -eq 0) {
    Write-Host "[SKIP][test-logic] 指定模组无已登记的纯逻辑关键链路用例（无需为 UI/事件胶水代码强写单测）。" -ForegroundColor DarkGray
    exit 0
}

function Resolve-MainRepoRoot {
    param([string]$CurrentRoot)
    $gitCmd = (Get-Command git -ErrorAction SilentlyContinue).Source
    if (-not $gitCmd -and (Test-Path -LiteralPath "C:\Program Files\Git\cmd\git.exe")) {
        $gitCmd = "C:\Program Files\Git\cmd\git.exe"
    }
    if ([string]::IsNullOrWhiteSpace($gitCmd)) { return $null }
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $commonGitDir = (& $gitCmd -C $CurrentRoot rev-parse --git-common-dir 2>$null)
        if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($commonGitDir)) {
            $trimmed = $commonGitDir.Trim()
            $resolvedGitDir = if ([System.IO.Path]::IsPathRooted($trimmed)) {
                [System.IO.Path]::GetFullPath($trimmed)
            } else {
                [System.IO.Path]::GetFullPath((Join-Path $CurrentRoot $trimmed))
            }
            $mainRoot = Split-Path -Parent $resolvedGitDir
            if (-not [string]::IsNullOrWhiteSpace($mainRoot) -and ($mainRoot.TrimEnd('\', '/') -ne $CurrentRoot.TrimEnd('\', '/'))) {
                return $mainRoot
            }
        }
    } catch {}
    finally { $ErrorActionPreference = $prevEap }
    return $null
}

# 收集 SDK / 游戏程序集目录用于反射加载（仅加载托管元数据，不触碰 Unity 引擎调用；兼容 git worktree 自动回退主工作区）
$searchRoots = New-Object System.Collections.Generic.List[string]
$searchRoots.Add($repoRoot)
$mainRepoRoot = Resolve-MainRepoRoot -CurrentRoot $repoRoot
if (-not [string]::IsNullOrWhiteSpace($mainRepoRoot)) { $searchRoots.Add($mainRepoRoot) }

$probeDirs = New-Object System.Collections.Generic.List[string]
foreach ($root in $searchRoots) {
    foreach ($rel in @("refs\sdk", "refs\game")) {
        $cand = Join-Path $root $rel
        if ((Test-Path -LiteralPath $cand) -and -not $probeDirs.Contains($cand)) { $probeDirs.Add($cand) }
    }
    $localProps = Join-Path $root "local.props"
    if (Test-Path -LiteralPath $localProps) {
        try {
            [xml]$lp = Get-Content -LiteralPath $localProps -Raw -Encoding UTF8
            $gNode = $lp.SelectSingleNode("//PropertyGroup/AstralPartyGameDir")
            if ($gNode) {
                $gDir = $gNode.InnerText.Trim()
                foreach ($sub in @("AstralParty_ModLoader\sdk", "AstralParty_ModLoader\deps")) {
                    $cand = Join-Path $gDir $sub
                    if ((Test-Path -LiteralPath $cand) -and -not $probeDirs.Contains($cand)) { $probeDirs.Add($cand) }
                }
            }
            $tNode = $lp.SelectSingleNode("//PropertyGroup/AstralPartyToysDir")
            if ($tNode) {
                $pCand = Join-Path $tNode.InnerText.Trim() "Protocol"
                if ((Test-Path -LiteralPath $pCand) -and -not $probeDirs.Contains($pCand)) { $probeDirs.Add($pCand) }
            }
        } catch {}
    }
}

foreach ($dir in $probeDirs) {
    $sdkCand = Join-Path $dir "CesiumLoader.SDK.dll"
    if (Test-Path -LiteralPath $sdkCand) {
        [void][System.Reflection.Assembly]::LoadFrom($sdkCand)
        break
    }
}

$script:probeDirArray = $probeDirs.ToArray()
$resolver = [System.ResolveEventHandler]{
    param($sender, $args)
    $dllName = ($args.Name -split ',')[0].Trim() + ".dll"
    foreach ($dir in $script:probeDirArray) {
        $full = Join-Path $dir $dllName
        if (Test-Path -LiteralPath $full) {
            return [System.Reflection.Assembly]::LoadFrom($full)
        }
    }
    return $null
}
[System.AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)

$script:passed = 0
$script:failed = 0

function Assert-True {
    param([bool]$Condition, [string]$CaseName, [string]$Detail = "")
    if ($Condition) {
        $script:passed++
        Write-Host ("  [PASS] {0}" -f $CaseName) -ForegroundColor Green
    } else {
        $script:failed++
        $msg = if ([string]::IsNullOrEmpty($Detail)) { $CaseName } else { "$CaseName — $Detail" }
        Write-Host ("  [FAIL] {0}" -f $msg) -ForegroundColor Red
    }
}

function Load-ModAssembly {
    param([string]$ModId)
    $csproj = Join-Path $repoRoot ("mods\{0}\{0}.csproj" -f $ModId)
    $dll = Join-Path $repoRoot ("mods\{0}\bin\Release\netstandard2.0\{0}.dll" -f $ModId)
    if (-not $SkipBuild -or -not (Test-Path -LiteralPath $dll)) {
        dotnet build $csproj -c Release -v quiet --nologo | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "编译 $ModId 失败，无法运行纯逻辑回归。"
        }
    }
    return [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($dll))
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ap_mod_logic_test_" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

try {
    foreach ($modId in $targets) {
        Write-Host ("=== 关键纯逻辑回归：{0} ===" -f $modId) -ForegroundColor Cyan
        $asm = Load-ModAssembly -ModId $modId
        . $testMap[$modId]
    }
} finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host ("=== 纯逻辑回归结果：{0} 通过 / {1} 失败 ===" -f $script:passed, $script:failed) -ForegroundColor $(if ($script:failed -eq 0) { "Green" } else { "Red" })
if ($script:failed -gt 0) { exit 1 }
exit 0
