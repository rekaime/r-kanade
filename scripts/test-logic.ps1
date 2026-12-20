<#
.SYNOPSIS
    零框架关键纯逻辑回归测试脚本（不引入 xUnit/Moq，直接加载 Release DLL 验证核心边界与序列化容错）。
    严格遵循 AGENTS.md Test 约束：仅覆盖防闪退、防误折叠、64 位 ID 序列化与损坏 JSON 恢复等高价值纯逻辑。
.EXAMPLE
    .\scripts\test-logic.ps1
    .\scripts\test-logic.ps1 -Mods PveSelectEnhanceMod
#>
param(
    [string[]]$Mods = @(),
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

$repoRoot = Split-Path -Parent $PSScriptRoot
$supportedMods = @("PveSelectEnhanceMod", "RoomSettingMemoryMod", "ReconnectReturnTeamMod")

$targets = if ($Mods.Count -gt 0) {
    @($Mods | Where-Object { $supportedMods -contains $_ })
} else {
    $supportedMods
}

if ($targets.Count -eq 0) {
    Write-Host "[SKIP][test-logic] 指定模组无已登记的纯逻辑关键链路用例（无需为 UI/事件胶水代码强写单测）。" -ForegroundColor DarkGray
    exit 0
}

# 收集 SDK / 游戏程序集目录用于反射加载（仅加载托管元数据，不触碰 Unity 引擎调用）
$probeDirs = New-Object System.Collections.Generic.List[string]
foreach ($rel in @("refs\sdk", "refs\game")) {
    $cand = Join-Path $repoRoot $rel
    if (Test-Path -LiteralPath $cand) { $probeDirs.Add($cand) }
}
$localProps = Join-Path $repoRoot "local.props"
if (Test-Path -LiteralPath $localProps) {
    try {
        [xml]$lp = Get-Content -LiteralPath $localProps -Raw -Encoding UTF8
        $gNode = $lp.SelectSingleNode("//PropertyGroup/AstralPartyGameDir")
        if ($gNode) {
            $gDir = $gNode.InnerText.Trim()
            foreach ($sub in @("AstralParty_ModLoader\sdk", "AstralParty_ModLoader\deps")) {
                $cand = Join-Path $gDir $sub
                if (Test-Path -LiteralPath $cand) { $probeDirs.Add($cand) }
            }
        }
        $tNode = $lp.SelectSingleNode("//PropertyGroup/AstralPartyToysDir")
        if ($tNode) {
            $pCand = Join-Path $tNode.InnerText.Trim() "Protocol"
            if (Test-Path -LiteralPath $pCand) { $probeDirs.Add($pCand) }
        }
    } catch {}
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

        if ($modId -eq "PveSelectEnhanceMod") {
            $engineType = $asm.GetType("PveSelectEnhanceMod.MonsterGroupingEngine")
            $descType = $asm.GetType("PveSelectEnhanceMod.MonsterGroupingEngine+MonsterItemDescriptor")
            $listType = [System.Collections.Generic.List``1].MakeGenericType($descType)
            $buildPlan = $engineType.GetMethod("BuildPlan")

            function New-MonsterDesc($idx, $entityId, $heroId, $name, $isGroupable) {
                return [Activator]::CreateInstance($descType, @([int]$idx, [long]$entityId, [int]$heroId, [string]$name, [bool]$isGroupable))
            }

            # 1) 混合列表：2 名同 HeroId 友方 + 3 只史莱姆 + 1 Boss（阈值 5）-> 友方不合并，史莱姆合并
            $l1 = [Activator]::CreateInstance($listType)
            $l1.Add((New-MonsterDesc 0 101 1001 "友方A" $false))
            $l1.Add((New-MonsterDesc 1 102 1001 "友方A" $false))
            $l1.Add((New-MonsterDesc 2 201 9001 "史莱姆" $true))
            $l1.Add((New-MonsterDesc 3 202 9001 "史莱姆" $true))
            $l1.Add((New-MonsterDesc 4 203 9001 "史莱姆" $true))
            $l1.Add((New-MonsterDesc 5 301 9999 "Boss" $true))
            $p1 = $buildPlan.Invoke($null, @($l1, [int]5))
            $ok1 = $p1.ShouldGroup -and ($p1.Groups.Count -eq 4) -and (-not $p1.Groups[0].IsMulti) -and (-not $p1.Groups[1].IsMulti) -and $p1.Groups[2].IsMulti -and ($p1.Groups[2].Count -eq 3)
            Assert-True $ok1 "混合列表：友方同角色永不合并，多只同名怪物正确折叠"

            # 2) 仅 2 名同 HeroId 友方 + 1 Boss（阈值 1）-> 无多怪组，不折叠
            $l2 = [Activator]::CreateInstance($listType)
            $l2.Add((New-MonsterDesc 0 101 1001 "友方A" $false))
            $l2.Add((New-MonsterDesc 1 102 1001 "友方A" $false))
            $l2.Add((New-MonsterDesc 2 301 9999 "Boss" $true))
            $p2 = $buildPlan.Invoke($null, @($l2, [int]1))
            Assert-True (-not $p2.ShouldGroup) "仅同 HeroId 友方 + 单 Boss 时不误触发折叠"

            # 3) 阈值边界（4 只怪：阈值 5 不折叠、阈值 4 折叠、阈值 <=0 静默保底为 1）
            $l3 = [Activator]::CreateInstance($listType)
            $l3.Add((New-MonsterDesc 0 201 9001 "史莱姆" $true))
            $l3.Add((New-MonsterDesc 1 202 9001 "史莱姆" $true))
            $l3.Add((New-MonsterDesc 2 203 9001 "史莱姆" $true))
            $l3.Add((New-MonsterDesc 3 301 9999 "Boss" $true))
            $p3a = $buildPlan.Invoke($null, @($l3, [int]5))
            $p3b = $buildPlan.Invoke($null, @($l3, [int]4))
            $p3c = $buildPlan.Invoke($null, @($l3, [int]-3))
            Assert-True ((-not $p3a.ShouldGroup) -and $p3b.ShouldGroup -and $p3c.ShouldGroup) "阈值边界与非法阈值(<=0)静默保底为 1"

            # 4) 单一怪种（4 只同种怪，阈值 1）-> 折叠无意义，保持原版平铺
            $l4 = [Activator]::CreateInstance($listType)
            $l4.Add((New-MonsterDesc 0 201 9001 "史莱姆" $true))
            $l4.Add((New-MonsterDesc 1 202 9001 "史莱姆" $true))
            $l4.Add((New-MonsterDesc 2 203 9001 "史莱姆" $true))
            $l4.Add((New-MonsterDesc 3 204 9001 "史莱姆" $true))
            $p4 = $buildPlan.Invoke($null, @($l4, [int]1))
            Assert-True (-not $p4.ShouldGroup) "单一怪种列表不无意义折叠"

            # 5) GroupConfig.TryParseHex6 合法/非法颜色解析
            $cfgType = $asm.GetType("PveSelectEnhanceMod.GroupConfig")
            $parseHex = $cfgType.GetMethod("TryParseHex6")
            $aValid = [object[]]@("#be185d", $null, [byte]0, [byte]0, [byte]0)
            $rValid = $parseHex.Invoke($null, $aValid)
            $aBare = [object[]]@("39c5bb", $null, [byte]0, [byte]0, [byte]0)
            $rBare = $parseHex.Invoke($null, $aBare)
            $aBad1 = [object[]]@("", $null, [byte]0, [byte]0, [byte]0)
            $rBad1 = $parseHex.Invoke($null, $aBad1)
            $aBad2 = [object[]]@("#GGGGGG", $null, [byte]0, [byte]0, [byte]0)
            $rBad2 = $parseHex.Invoke($null, $aBad2)
            $hexOk = $rValid -and ($aValid[1] -eq "#BE185D") -and ($aValid[2] -eq 190) -and $rBare -and ($aBare[1] -eq "#39C5BB") -and (-not $rBad1) -and (-not $rBad2)
            Assert-True $hexOk "GroupConfig.TryParseHex6 规范化与非法值安全降级"
        }
        elseif ($modId -eq "RoomSettingMemoryMod") {
            $stateType = $asm.GetType("RoomSettingMemoryMod.MemoryState")
            $stateFile = Join-Path $tempDir "room_state.json"

            # 1) Save / Load 往返
            $st = [Activator]::CreateInstance($stateType)
            $rm = $st.GetOrCreateRoomMode(4)
            $rm.HasDifficulty = $true; $rm.Difficulty = 3
            $rm.HasMapId = $true; $rm.MapId = 82016
            $rm.HasPassword = $true; $rm.Password = "1234"
            $mm = $st.GetOrCreateMatchMode(4)
            $mm.HasDifficulty = $true; $mm.Difficulty = 4
            $mm.HasMap = $true; $mm.MapId = 82016; $mm.IsExtreme = $true
            $st.HasLastRoomDifficulty = $true; $st.LastRoomDifficulty = 3
            $saved = $st.Save($stateFile, $null)
            $loaded = $stateType.GetMethod("Load").Invoke($null, [object[]]@([string]$stateFile, $null))
            $rm2 = $loaded.RoomModes[4]
            $mm2 = $loaded.MatchModes[4]
            $rtOk = $saved -and ($rm2.Difficulty -eq 3) -and ($rm2.MapId -eq 82016) -and ($rm2.Password -eq "1234") -and $mm2.IsExtreme -and ($loaded.LastRoomDifficulty -eq 3)
            Assert-True $rtOk "MemoryState 房间/匹配模式配置落盘与读取往返一致"

            # 2) ClearAllPasswords
            $c1 = $loaded.ClearAllPasswords()
            $c2 = $loaded.ClearAllPasswords()
            Assert-True ($c1 -and (-not $c2) -and (-not $loaded.RoomModes[4].HasPassword)) "MemoryState.ClearAllPasswords 幂等清理房间密码"

            # 3) 损坏 JSON 安全降级不抛异常
            $badFile = Join-Path $tempDir "room_bad.json"
            [System.IO.File]::WriteAllText($badFile, "{corrupted_json:::")
            $fallback = $stateType.GetMethod("Load").Invoke($null, [object[]]@([string]$badFile, $null))
            Assert-True (($null -ne $fallback) -and ($fallback.RoomModes.Count -eq 0)) "MemoryState 损坏 JSON 安全回退空状态（零异常）"
        }
        elseif ($modId -eq "ReconnectReturnTeamMod") {
            $snapType = $asm.GetType("ReconnectReturnTeamMod.SessionSnapshot")
            $snapFile = Join-Path $tempDir "reconnect_session.json"

            # 1) 超出 IEEE-754 double 53 位精度的大 64 位雪花 ID 往返无损
            $snap = [Activator]::CreateInstance($snapType)
            $snap.PlayerId = [long]9007199254740993
            $snap.RoomId = [long]9007199254740997
            $snap.TeamId = [long]9007199254740999
            $snap.IsMatchRoom = $true
            $snap.TeamPlayerCount = 2
            $snap.RoomPwd = "abc"
            $snap.RoomServerId = 7
            $saved = $snap.Save($snapFile, $null)
            $loaded = $snapType.GetMethod("Load").Invoke($null, [object[]]@([string]$snapFile, $null))
            $idOk = $saved -and ($null -ne $loaded) -and ($loaded.PlayerId -eq 9007199254740993) -and ($loaded.RoomId -eq 9007199254740997) -and ($loaded.TeamId -eq 9007199254740999) -and ($loaded.TeamPlayerCount -eq 2)
            Assert-True $idOk "SessionSnapshot 64 位大雪花 ID 字符串序列化往返零截断"

            # 2) 损坏 JSON 安全降级返回 null
            $badFile = Join-Path $tempDir "reconnect_bad.json"
            [System.IO.File]::WriteAllText($badFile, "{{{not_json")
            $badLoaded = $snapType.GetMethod("Load").Invoke($null, [object[]]@([string]$badFile, $null))
            Assert-True ($null -eq $badLoaded) "SessionSnapshot 损坏 JSON 安全返回 null（零异常）"

            # 3) Clear 清理与幂等
            $clearMethod = $snapType.GetMethod("Clear")
            $clearMethod.Invoke($null, [object[]]@([string]$snapFile, $null))
            $clearMethod.Invoke($null, [object[]]@([string]$snapFile, $null))
            Assert-True (-not (Test-Path -LiteralPath $snapFile)) "SessionSnapshot.Clear 清理与重复调用安全"
        }
    }
} finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host ("=== 纯逻辑回归结果：{0} 通过 / {1} 失败 ===" -f $script:passed, $script:failed) -ForegroundColor $(if ($script:failed -eq 0) { "Green" } else { "Red" })
if ($script:failed -gt 0) { exit 1 }
exit 0
