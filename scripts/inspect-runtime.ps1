<#
.SYNOPSIS
    开发者只读辅助脚本：借助 AstralParty.Toys 自带的 Mono.Cecil 速查游戏 Runtime / SDK / Toys 程序集的类型成员、方法 IL 与全仓调用方。
    用于设计与 CR 阶段核验宿主真实实现（不进入任何分发包，也不作为 Git 门禁强依赖）。
.EXAMPLE
    .\scripts\inspect-runtime.ps1 -Type UI.UICom_RoomSetting
    .\scripts\inspect-runtime.ps1 -Type UI.UICom_RoomSetting -Method TouchableStatus
    .\scripts\inspect-runtime.ps1 -Callers get_IsMatch
    .\scripts\inspect-runtime.ps1 -Assembly SDK -Type SdkManifest -Method ExportSidecar
#>
param(
    [string]$Type = "",
    [string]$Method = "",
    [string]$Callers = "",
    [string]$Assembly = "Runtime",
    [string]$ToysDir = "",
    [string]$GameDir = "",
    [int]$MaxResults = 120
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

if ([string]::IsNullOrWhiteSpace($Type) -and [string]::IsNullOrWhiteSpace($Callers)) {
    Write-Host "用法示例：" -ForegroundColor Cyan
    Write-Host "  .\scripts\inspect-runtime.ps1 -Type UI.UICom_RoomSetting"
    Write-Host "  .\scripts\inspect-runtime.ps1 -Type UI.UICom_RoomSetting -Method TouchableStatus"
    Write-Host "  .\scripts\inspect-runtime.ps1 -Callers get_IsMatch"
    Write-Host "  .\scripts\inspect-runtime.ps1 -Assembly SDK -Type SdkManifest -Method ExportSidecar"
    exit 1
}

$repoRoot = Split-Path -Parent $PSScriptRoot

function Read-LocalPropsDirs {
    param([string]$RootDir)
    $result = @{ ToysDir = ""; GameDir = "" }
    $candidates = New-Object System.Collections.Generic.List[string]
    $candidates.Add((Join-Path $RootDir "local.props"))

    # 兼容 git worktree：local.props 被 .gitignore 忽略，通常位于主工作区根目录
    $gitCmd = (Get-Command git -ErrorAction SilentlyContinue).Source
    if ($gitCmd) {
        $prevEap = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        try {
            $commonGitDir = (& $gitCmd -C $RootDir rev-parse --git-common-dir 2>$null)
            if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($commonGitDir)) {
                $resolvedGitDir = if ([System.IO.Path]::IsPathRooted($commonGitDir.Trim())) {
                    $commonGitDir.Trim()
                } else {
                    [System.IO.Path]::GetFullPath((Join-Path $RootDir $commonGitDir.Trim()))
                }
                $mainRoot = Split-Path -Parent $resolvedGitDir
                if (-not [string]::IsNullOrWhiteSpace($mainRoot)) {
                    $candidates.Add((Join-Path $mainRoot "local.props"))
                }
            }
        } catch {}
        finally { $ErrorActionPreference = $prevEap }
    }

    foreach ($lpPath in $candidates) {
        if (-not (Test-Path -LiteralPath $lpPath)) { continue }
        try {
            [xml]$doc = Get-Content -LiteralPath $lpPath -Raw -Encoding UTF8
            $tNode = $doc.SelectSingleNode("//PropertyGroup/AstralPartyToysDir")
            if ($tNode -and [string]::IsNullOrWhiteSpace($result.ToysDir)) {
                $result.ToysDir = $tNode.InnerText.Trim()
            }
            $gNode = $doc.SelectSingleNode("//PropertyGroup/AstralPartyGameDir")
            if ($gNode -and [string]::IsNullOrWhiteSpace($result.GameDir)) {
                $result.GameDir = $gNode.InnerText.Trim()
            }
            if (-not [string]::IsNullOrWhiteSpace($result.ToysDir) -and -not [string]::IsNullOrWhiteSpace($result.GameDir)) {
                break
            }
        } catch {}
    }
    return $result
}

$lpDirs = Read-LocalPropsDirs -RootDir $repoRoot
if ([string]::IsNullOrWhiteSpace($ToysDir)) { $ToysDir = $env:ASTRAL_PARTY_TOYS_DIR }
if ([string]::IsNullOrWhiteSpace($ToysDir)) { $ToysDir = $lpDirs.ToysDir }
if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = $env:ASTRAL_PARTY_GAME_DIR }
if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = $lpDirs.GameDir }

$cecilPath = if (-not [string]::IsNullOrWhiteSpace($ToysDir)) { Join-Path $ToysDir "Mono.Cecil.dll" } else { "" }
if ([string]::IsNullOrWhiteSpace($cecilPath) -or -not (Test-Path -LiteralPath $cecilPath)) {
    throw "未找到 Mono.Cecil.dll。请通过 -ToysDir、环境变量 ASTRAL_PARTY_TOYS_DIR 或参考 local.props.example 配置 AstralPartyToysDir。"
}

function Resolve-TargetAssembly {
    param([string]$Selector)
    if (Test-Path -LiteralPath $Selector) { return (Resolve-Path -LiteralPath $Selector).Path }

    $probe = New-Object System.Collections.Generic.List[string]
    switch -Regex ($Selector.Trim()) {
        "^Runtime$" {
            if (-not [string]::IsNullOrWhiteSpace($ToysDir)) { $probe.Add((Join-Path $ToysDir "Protocol\AstralParty.Runtime.dll")) }
            $probe.Add((Join-Path $repoRoot "refs\game\AstralParty.Runtime.dll"))
            if (-not [string]::IsNullOrWhiteSpace($GameDir)) { $probe.Add((Join-Path $GameDir "AstralParty_ModLoader\deps\AstralParty.Runtime.dll")) }
        }
        "^SDK$" {
            if (-not [string]::IsNullOrWhiteSpace($GameDir)) { $probe.Add((Join-Path $GameDir "AstralParty_ModLoader\sdk\CesiumLoader.SDK.dll")) }
            $probe.Add((Join-Path $repoRoot "refs\sdk\CesiumLoader.SDK.dll"))
        }
        "^Toys$" {
            if (-not [string]::IsNullOrWhiteSpace($ToysDir)) { $probe.Add((Join-Path $ToysDir "AstralParty.Toys.dll")) }
        }
        "^Bootstrap$" {
            if (-not [string]::IsNullOrWhiteSpace($GameDir)) { $probe.Add((Join-Path $GameDir "AstralParty_ModLoader\bootstrap\CesiumLoader.Bootstrap.dll")) }
        }
        default {
            throw "不支持的 -Assembly 值 '$Selector'。可选：Runtime、SDK、Toys、Bootstrap，或直接传入 .dll 文件路径。"
        }
    }

    foreach ($cand in $probe) {
        if (-not [string]::IsNullOrWhiteSpace($cand) -and (Test-Path -LiteralPath $cand)) {
            return (Resolve-Path -LiteralPath $cand).Path
        }
    }
    throw "无法定位目标程序集 '$Selector'（已探测：$($probe -join '; ')）。请检查 local.props 或传入 -ToysDir/-GameDir。"
}

$targetDll = Resolve-TargetAssembly -Selector $Assembly
[void][System.Reflection.Assembly]::LoadFrom($cecilPath)

function Collect-AllTypes {
    param([Mono.Cecil.ModuleDefinition]$Module)
    $list = New-Object System.Collections.Generic.List[Mono.Cecil.TypeDefinition]
    $stack = New-Object System.Collections.Generic.Stack[Mono.Cecil.TypeDefinition]
    foreach ($t in $Module.Types) { $stack.Push($t) }
    while ($stack.Count -gt 0) {
        $cur = $stack.Pop()
        $list.Add($cur)
        foreach ($n in $cur.NestedTypes) { $stack.Push($n) }
    }
    return $list
}

function Dump-MethodIL {
    param([Mono.Cecil.MethodDefinition]$MethodDef)
    $ps = ($MethodDef.Parameters | ForEach-Object { "$($_.ParameterType.Name) $($_.Name)" }) -join ", "
    Write-Host ("--- {0}.{1}({2}) -> {3} ---" -f $MethodDef.DeclaringType.FullName, $MethodDef.Name, $ps, $MethodDef.ReturnType.Name) -ForegroundColor Cyan
    if (-not $MethodDef.HasBody) {
        Write-Host "  (no body)" -ForegroundColor DarkGray
        return
    }
    foreach ($ins in $MethodDef.Body.Instructions) {
        $op = ""
        if ($null -ne $ins.Operand) {
            if ($ins.Operand -is [Mono.Cecil.Cil.Instruction]) {
                $op = "IL_" + $ins.Operand.Offset.ToString("X4")
            } elseif ($ins.Operand -is [Mono.Cecil.MemberReference]) {
                $dt = if ($ins.Operand.DeclaringType) { $ins.Operand.DeclaringType.Name + "." } else { "" }
                $op = $dt + $ins.Operand.Name
            } elseif ($ins.Operand -is [string]) {
                $op = '"' + $ins.Operand + '"'
            } else {
                $op = $ins.Operand.ToString()
            }
        }
        Write-Output ("  IL_{0:X4}: {1,-14} {2}" -f $ins.Offset, $ins.OpCode.Name, $op)
    }
}

$mod = [Mono.Cecil.ModuleDefinition]::ReadModule($targetDll)
try {
    Write-Host ("[inspect-runtime] {0}" -f [System.IO.Path]::GetFileName($targetDll)) -ForegroundColor DarkGray
    $allTypes = Collect-AllTypes -Module $mod

    if (-not [string]::IsNullOrWhiteSpace($Callers)) {
        $hits = New-Object System.Collections.Generic.List[string]
        foreach ($ct in $allTypes) {
            if (-not [string]::IsNullOrWhiteSpace($Type) -and $ct.FullName -notmatch $Type) { continue }
            foreach ($m in $ct.Methods) {
                if (-not $m.HasBody) { continue }
                $matched = New-Object System.Collections.Generic.HashSet[string]
                foreach ($ins in $m.Body.Instructions) {
                    $mr = $ins.Operand -as [Mono.Cecil.MemberReference]
                    if (-not $mr) { continue }
                    $dt = if ($mr.DeclaringType) { $mr.DeclaringType.Name + "." } else { "" }
                    $fullRef = $dt + $mr.Name
                    if ($mr.Name -match $Callers -or $fullRef -match $Callers) {
                        [void]$matched.Add($fullRef)
                    }
                }
                if ($matched.Count -gt 0) {
                    $hits.Add(("{0}.{1} => {2}" -f $ct.FullName, $m.Name, (($matched | Sort-Object) -join ", ")))
                }
            }
        }

        $sorted = @($hits | Sort-Object)
        Write-Host ("=== Callers matching '{0}' (共 {1} 处) ===" -f $Callers, $sorted.Count) -ForegroundColor Green
        $sorted | Select-Object -First $MaxResults | ForEach-Object { Write-Output $_ }
        if ($sorted.Count -gt $MaxResults) {
            Write-Host ("... 已截断显示前 {0} 条，可用 -MaxResults 调大或加 -Type 缩小范围。" -f $MaxResults) -ForegroundColor Yellow
        }
        exit 0
    }

    # 按类型精确匹配优先，否则正则匹配
    $exact = @($allTypes | Where-Object { $_.FullName -eq $Type -or $_.Name -eq $Type })
    $matchedTypes = if ($exact.Count -gt 0) {
        $exact
    } else {
        @($allTypes | Where-Object { $_.FullName -match $Type } | Sort-Object FullName)
    }

    if ($matchedTypes.Count -eq 0) {
        Write-Host ("未找到匹配 '{0}' 的类型。" -f $Type) -ForegroundColor Yellow
        exit 0
    }

    if (-not [string]::IsNullOrWhiteSpace($Method)) {
        $dumped = 0
        foreach ($t in $matchedTypes) {
            # 若目标类型是外层类且方法在异步状态机/闭包嵌套类内，也可通过 -Type 正则匹配一并命中
            foreach ($m in ($t.Methods | Where-Object { $_.Name -match $Method })) {
                Dump-MethodIL -MethodDef $m
                $dumped++
                if ($dumped -ge $MaxResults) { break }
            }
            if ($dumped -ge $MaxResults) { break }
        }
        if ($dumped -eq 0) {
            Write-Host ("在匹配类型中未找到匹配方法 '{0}'。" -f $Method) -ForegroundColor Yellow
        }
        exit 0
    }

    if ($matchedTypes.Count -gt 5) {
        Write-Host ("=== 匹配到 {0} 个类型（显示前 {1} 个，指定更精确的 -Type 查看成员）===" -f $matchedTypes.Count, $MaxResults) -ForegroundColor Green
        $matchedTypes | Select-Object -First $MaxResults | ForEach-Object { Write-Output $_.FullName }
        exit 0
    }

    foreach ($t in $matchedTypes) {
        Write-Host ("================ {0} ================" -f $t.FullName) -ForegroundColor Green
        if ($t.IsEnum) {
            $t.Fields | Where-Object { $_.IsStatic } | ForEach-Object { Write-Output ("  {0} = {1}" -f $_.Constant, $_.Name) }
            continue
        }
        foreach ($f in $t.Fields) {
            $modTag = if ($f.IsStatic) { "static " } else { "" }
            Write-Output ("  F: {0}{1} {2}" -f $modTag, $f.FieldType.Name, $f.Name)
        }
        foreach ($p in $t.Properties) {
            Write-Output ("  P: {0} {1}" -f $p.PropertyType.Name, $p.Name)
        }
        foreach ($m in ($t.Methods | Where-Object { -not $_.IsSpecialName })) {
            $ps = ($m.Parameters | ForEach-Object { "$($_.ParameterType.Name) $($_.Name)" }) -join ", "
            Write-Output ("  M: {0} {1}({2})" -f $m.ReturnType.Name, $m.Name, $ps)
        }
    }
} finally {
    $mod.Dispose()
}
