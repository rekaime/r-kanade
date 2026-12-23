<#
.SYNOPSIS
    Git pre-push 完整构建与包审查脚本（仅针对本次推送涉及的模组执行）。
    执行链路：build-mod.ps1（Release 编译 + 打包 + check-package.ps1）-> apcsm check -> apcsm verify。
.EXAMPLE
    .\scripts\checks\pre-push.ps1 -All
    .\scripts\checks\pre-push.ps1 -Mods RoomSettingMemoryMod
#>
param(
    [string[]]$Mods = @(),
    [switch]$All
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

$git = (Get-Command git -ErrorAction SilentlyContinue).Source
if (-not $git) { $git = "C:\Program Files\Git\cmd\git.exe" }

$repoRoot = (& $git rev-parse --show-toplevel).Trim() -replace "/", "\"
$modsRoot = Join-Path $repoRoot "mods"

function Get-AllModIds {
    if (-not (Test-Path -LiteralPath $modsRoot)) { return @() }
    return @(Get-ChildItem -LiteralPath $modsRoot -Directory | Where-Object {
        Test-Path -LiteralPath (Join-Path $_.FullName ("{0}.csproj" -f $_.Name))
    } | ForEach-Object { $_.Name })
}

function Get-CommittedModIds {
    param([string]$CommitRef)
    $list = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    if ([string]::IsNullOrWhiteSpace($CommitRef)) { return @() }
    $treeEntries = @(& $git -c core.quotepath=false ls-tree -r --name-only $CommitRef -- mods 2>$null)
    if ($LASTEXITCODE -ne 0) { return @() }
    foreach ($entry in $treeEntries) {
        $norm = $entry -replace "\\", "/"
        if ($norm -match "^mods/([^/]+)/([^/]+)\.csproj$" -and $Matches[1] -eq $Matches[2]) {
            if (Test-Path -LiteralPath (Join-Path $modsRoot ("{0}\{0}.csproj" -f $Matches[1]))) {
                [void]$list.Add($Matches[1])
            }
        }
    }
    return @($list)
}

$targetMods = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
$pushedRefs = New-Object System.Collections.Generic.List[string]
$zeroSha = "0000000000000000000000000000000000000000"

if ($All) {
    foreach ($id in (Get-AllModIds)) { [void]$targetMods.Add($id) }
} elseif ($Mods.Count -gt 0) {
    foreach ($id in $Mods) { [void]$targetMods.Add($id) }
} else {
    $changedFiles = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    $stdinLines = @()
    if ([Console]::IsInputRedirected) {
        $raw = [Console]::In.ReadToEnd()
        if (-not [string]::IsNullOrWhiteSpace($raw)) {
            $stdinLines = @($raw -split "`r?`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        }
    }

    foreach ($line in $stdinLines) {
        $parts = $line.Trim() -split "\s+"
        if ($parts.Count -lt 4) { continue }
        $localSha = $parts[1]
        $remoteSha = $parts[3]
        if ($localSha -eq $zeroSha) { continue } # 删除分支/标签，跳过
        $pushedRefs.Add($localSha)

        $files = @()
        if ($remoteSha -eq $zeroSha) {
            # 新分支：尝试对比 origin/main，否则检查该提交树的全部文件
            $baseExists = $false
            & $git rev-parse --verify origin/main 2>$null | Out-Null
            if ($LASTEXITCODE -eq 0) { $baseExists = $true }
            if ($baseExists) {
                $files = @(& $git -c core.quotepath=false diff --name-only "origin/main..$localSha")
            } else {
                $files = @(& $git -c core.quotepath=false ls-tree -r --name-only $localSha)
            }
        } else {
            $files = @(& $git -c core.quotepath=false diff --name-only "$remoteSha..$localSha")
        }

        foreach ($f in $files) {
            if (-not [string]::IsNullOrWhiteSpace($f)) {
                $normFile = $f -replace "\\", "/"
                [void]$changedFiles.Add($normFile)
            }
        }
    }

    $globalBuildTouched = $false
    foreach ($f in $changedFiles) {
        if ($f -eq "Directory.Build.props" -or $f -eq "scripts/build-mod.ps1" -or $f -eq "scripts/checks/check-package.ps1") {
            $globalBuildTouched = $true
        } elseif ($f -match "^mods/([^/]+)/") {
            $candidate = $Matches[1]
            if (Test-Path -LiteralPath (Join-Path $modsRoot ("{0}\{0}.csproj" -f $candidate))) {
                [void]$targetMods.Add($candidate)
            }
        }
    }

    if ($globalBuildTouched) {
        # 仅检查本次推送提交树中已入库的模组，避免本地未跟踪的草稿模组干扰基建推送
        if ($pushedRefs.Count -gt 0) {
            foreach ($refSha in $pushedRefs) {
                foreach ($id in (Get-CommittedModIds -CommitRef $refSha)) {
                    [void]$targetMods.Add($id)
                }
            }
        } else {
            foreach ($id in (Get-CommittedModIds -CommitRef "HEAD")) {
                [void]$targetMods.Add($id)
            }
        }
    }
}

if ($targetMods.Count -eq 0) {
    Write-Host "[OK][pre-push] 本次推送未涉及模组代码或构建配置，跳过模组编译与包审查。" -ForegroundColor Green
    exit 0
}

$buildScript = Join-Path $repoRoot "scripts\build-mod.ps1"
$hasApcsm = $null -ne (Get-Command apcsm -ErrorAction SilentlyContinue)

Write-Host ("=== pre-push 自动审查目标模组：{0} ===" -f (($targetMods | Sort-Object) -join ", ")) -ForegroundColor Cyan

foreach ($modId in ($targetMods | Sort-Object)) {
    Write-Host ("--- [1/3] 构建与包审查：$modId ---") -ForegroundColor Cyan
    & $buildScript -ModId $modId
    if ($LASTEXITCODE -ne 0) {
        Write-Host ("[FAIL][pre-push] $modId 构建或包审查失败。" ) -ForegroundColor Red
        exit $LASTEXITCODE
    }

    if ($hasApcsm) {
        Write-Host ("--- [2/3] 官方静态预检 (apcsm check)：$modId ---") -ForegroundColor Cyan
        & apcsm check (Join-Path $modsRoot $modId)
        if ($LASTEXITCODE -ne 0) {
            Write-Host ("[FAIL][pre-push] $modId 未通过 apcsm check。" ) -ForegroundColor Red
            exit $LASTEXITCODE
        }

        $stageModDir = Join-Path $repoRoot ("dist\_stage\{0}\{0}" -f $modId)
        if (Test-Path -LiteralPath $stageModDir) {
            Write-Host ("--- [3/3] 依赖与 SDK 兼容性校验 (apcsm verify)：$modId ---") -ForegroundColor Cyan
            & apcsm verify $stageModDir
            if ($LASTEXITCODE -ne 0) {
                Write-Host ("[FAIL][pre-push] $modId 未通过 apcsm verify。" ) -ForegroundColor Red
                exit $LASTEXITCODE
            }
        }
    } else {
        Write-Host "[WARN][pre-push] 未检测到 apcsm CLI，跳过 apcsm check / verify（建议执行 dotnet tool install -g apcsm）。" -ForegroundColor Yellow
    }
}

Write-Host "[OK][pre-push] 全部涉及模组构建、静态预检与包审查通过。" -ForegroundColor Green
exit 0
