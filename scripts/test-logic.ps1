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
$supportedMods = @("PveSelectEnhanceMod", "RoomSettingMemoryMod", "ReconnectReturnTeamMod", "FemmeSouleMoveMod")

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

            # 4) 场景白名单与单人模式过滤（含历史 state.json 自动清洗）
            $policyType = $asm.GetType("RoomSettingMemoryMod.ModePolicy")
            $scopeEnum = $asm.GetType("RoomSettingMemoryMod.MemoryScope")
            $isSingleFn = $policyType.GetMethod("IsSinglePlayerMode")
            $isMpPveFn = $policyType.GetMethod("IsMultiplayerPveMode")
            $isMatchModeFn = $policyType.GetMethod("IsSupportedMatchMode")
            $resolveScopeFn = $policyType.GetMethod("ResolveScopeForPanelType")

            $singleOk = $isSingleFn.Invoke($null, @([int]2)) `
                -and $isSingleFn.Invoke($null, @([int]5)) `
                -and $isSingleFn.Invoke($null, @([int]6)) `
                -and $isSingleFn.Invoke($null, @([int]8)) `
                -and $isSingleFn.Invoke($null, @([int]9)) `
                -and $isSingleFn.Invoke($null, @([int]10)) `
                -and $isSingleFn.Invoke($null, @([int]13)) `
                -and (-not $isSingleFn.Invoke($null, @([int]1))) `
                -and (-not $isSingleFn.Invoke($null, @([int]4))) `
                -and (-not $isSingleFn.Invoke($null, @([int]12)))
            $pveOk = $isMpPveFn.Invoke($null, @([int]4)) `
                -and $isMpPveFn.Invoke($null, @([int]12)) `
                -and (-not $isMpPveFn.Invoke($null, @([int]9))) `
                -and (-not $isMpPveFn.Invoke($null, @([int]6))) `
                -and (-not $isMpPveFn.Invoke($null, @([int]10)))
            $scopeRoom = [int]$resolveScopeFn.Invoke($null, @([int]15))
            $scopeMatchEnt = [int]$resolveScopeFn.Invoke($null, @([int]30))
            $scopeMatch = [int]$resolveScopeFn.Invoke($null, @([int]31))
            $scopeTraining = [int]$resolveScopeFn.Invoke($null, @([int]34))
            $scopeSolo = [int]$resolveScopeFn.Invoke($null, @([int]33))
            $scopeWait = [int]$resolveScopeFn.Invoke($null, @([int]16))
            $scopeUnknown = [int]$resolveScopeFn.Invoke($null, @([int]999))
            $scopeOk = ($scopeRoom -eq 1) -and ($scopeMatchEnt -eq 2) -and ($scopeMatch -eq 2) `
                -and ($scopeTraining -eq 0) -and ($scopeSolo -eq 0) -and ($scopeWait -eq 0) -and ($scopeUnknown -eq 0)
            $matchModeOk = $isMatchModeFn.Invoke($null, @([int]1)) `
                -and $isMatchModeFn.Invoke($null, @([int]3)) `
                -and $isMatchModeFn.Invoke($null, @([int]4)) `
                -and $isMatchModeFn.Invoke($null, @([int]7)) `
                -and $isMatchModeFn.Invoke($null, @([int]11)) `
                -and $isMatchModeFn.Invoke($null, @([int]12)) `
                -and (-not $isMatchModeFn.Invoke($null, @([int]8))) `
                -and (-not $isMatchModeFn.Invoke($null, @([int]9))) `
                -and (-not $isMatchModeFn.Invoke($null, @([int]6)))
            Assert-True ($singleOk -and $pveOk -and $matchModeOk -and $scopeOk) "ModePolicy 场景白名单隔离、匹配白名单与单人/练习模式全排除"

            $dirtyFile = Join-Path $tempDir "room_dirty_single.json"
            [System.IO.File]::WriteAllText($dirtyFile, '{"schemaVersion":2,"roomModes":{"4":{"difficulty":3},"9":{"difficulty":2},"8":{"difficulty":0}},"matchModes":{"4":{"difficulty":3},"9":{"difficulty":2}},"lastPveMatchMode":9,"lastPvpMatchMode":8,"lastRoomDifficulty":3,"lastMatchDifficulty":3}')
            $cleaned = $stateType.GetMethod("Load").Invoke($null, [object[]]@([string]$dirtyFile, $null))
            $pruneOk = $cleaned.PrunedStaleEntries `
                -and $cleaned.RoomModes.ContainsKey(4) -and (-not $cleaned.RoomModes.ContainsKey(9)) -and (-not $cleaned.RoomModes.ContainsKey(8)) `
                -and $cleaned.MatchModes.ContainsKey(4) -and (-not $cleaned.MatchModes.ContainsKey(9)) `
                -and (-not $cleaned.HasLastPveMatchMode) -and (-not $cleaned.HasLastPvpMatchMode) `
                -and $cleaned.HasLastRoomDifficulty -and $cleaned.HasLastMatchDifficulty

            # 仅含单人脏记录的旧 state.json 清洗后，一并清除孤立的跨模式兜底难度
            $onlySingleFile = Join-Path $tempDir "room_only_single.json"
            [System.IO.File]::WriteAllText($onlySingleFile, '{"schemaVersion":2,"roomModes":{"9":{"difficulty":2}},"matchModes":{"9":{"difficulty":2}},"lastPveMatchMode":9,"lastRoomDifficulty":2,"lastMatchDifficulty":2}')
            $cleanedEmpty = $stateType.GetMethod("Load").Invoke($null, [object[]]@([string]$onlySingleFile, $null))
            $pruneOnlySingleOk = $cleanedEmpty.PrunedStaleEntries `
                -and ($cleanedEmpty.RoomModes.Count -eq 0) -and ($cleanedEmpty.MatchModes.Count -eq 0) `
                -and (-not $cleanedEmpty.HasLastRoomDifficulty) -and (-not $cleanedEmpty.HasLastMatchDifficulty)
            Assert-True ($pruneOk -and $pruneOnlySingleOk) "MemoryState.Load 自动清洗历史单人脏记录（仅剩单人时同步清兜底难度）"

            # 5) InjectionTracker 精确所有权回滚 + 不误伤手改 + 配置单子项关闭与不可编辑选框掩码
            $trackerType = $asm.GetType("RoomSettingMemoryMod.InjectionTracker")
            $fieldEnum = $asm.GetType("RoomSettingMemoryMod.InjectedSettingField")
            $capsType = $asm.GetType("RoomSettingMemoryMod.RoomSettingCapabilities")
            $cfgType = $asm.GetType("RoomSettingMemoryMod.MemoryConfig")

            $fRoomDiff = [Enum]::Parse($fieldEnum, "RoomDifficulty")
            $fRoomMap = [Enum]::Parse($fieldEnum, "RoomMapId")
            $fRoomPwd = [Enum]::Parse($fieldEnum, "RoomPassword")
            $fMatchMode = [Enum]::Parse($fieldEnum, "MatchGameMode")
            $fMatchMap = [Enum]::Parse($fieldEnum, "MatchMap")
            $fAllRoom = [Enum]::Parse($fieldEnum, "AllRoom")
            $fAll = [Enum]::Parse($fieldEnum, "All")

            $tr = [Activator]::CreateInstance($trackerType)
            $tr.MarkRoomDifficulty(3)
            $tr.MarkRoomMapId(82016)
            $tr.MarkRoomPassword("secret")
            $tr.MarkMatchGameMode(1)
            $tr.MarkMatchMap(82016, $true)

            # 模拟玩家手改了地图(99999)和密码("userpwd")，但未改难度(3)和匹配模式(1)
            $revDiff = $tr.ConsumeShouldRevertInt($fRoomDiff, $fAllRoom, 3)
            $revMap = $tr.ConsumeShouldRevertInt($fRoomMap, $fAllRoom, 99999)
            $revPwd = $tr.ConsumeShouldRevertPassword($fAllRoom, "userpwd")
            # 房间退出后 Match 标志仍保持追踪；随后关闭总开关回滚 Match 标志
            $stillHasMatch = (([int]$tr.ActiveMask) -band ([int]$fMatchMode)) -ne 0
            $revMatchMode = $tr.ConsumeShouldRevertInt($fMatchMode, $fAll, 1)
            $revMatchMap = $tr.ConsumeShouldRevertMatchMap($fAll, 82016, $true)
            $allCleared = ([int]$tr.ActiveMask) -eq 0
            Assert-True ($revDiff -and (-not $revMap) -and (-not $revPwd) -and $stillHasMatch -and $revMatchMode -and $revMatchMap -and $allCleared) "InjectionTracker 按所有权回滚模组注入值，保留玩家手改项且涵盖 MatchGameMode"

            $memCfg = [Activator]::CreateInstance($cfgType)
            $memCfg.Enabled = $true
            $memCfg.RememberRoomDifficulty = $false
            $disabledMask = [int]$policyType.GetMethod("ComputeDisabledFieldsMask").Invoke($null, @($memCfg))
            $memCfg.Enabled = $false
            $allDisabledMask = [int]$policyType.GetMethod("ComputeDisabledFieldsMask").Invoke($null, @($memCfg))
            $nonEditCaps = $capsType.GetProperty("NonEditable").GetValue($null)
            $unsupNonEdit = [int]$policyType.GetMethod("ComputeUnsupportedRoomFieldsMask").Invoke($null, @($nonEditCaps))
            $maskOk = (($disabledMask -band ([int]$fRoomDiff)) -ne 0) `
                -and ($allDisabledMask -eq ([int]$fAll)) `
                -and ($unsupNonEdit -eq ([int]$fAllRoom))
            Assert-True $maskOk "ModePolicy 单子项关闭掩码与不可编辑选框兜底全阻断"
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
        elseif ($modId -eq "FemmeSouleMoveMod") {
            $orbitType = $asm.GetType("FemmeSouleMoveMod.ViewportEdgeOrbit")
            $specType = $asm.GetType("FemmeSouleMoveMod.ViewportEdgeOrbit+OrbitSpec")
            $computeMetrics = $orbitType.GetMethod("ComputeMetrics")
            $computeBottomCenter = $orbitType.GetMethod("ComputeBottomCenterProgress")
            $advanceProgress = $orbitType.GetMethod("AdvanceProgress")
            $evaluate = $orbitType.GetMethod("Evaluate")
            $computeEndpoints = $orbitType.GetMethod("ComputeEffectiveBaseEndpoints")
            $sampleWobble = $orbitType.GetMethod("SampleWobble")

            function New-OrbitSpec($vw, $vh, $sw, $sh, $r, $baseRatio, $skirtRatio, $wobbleStrength = 1.0) {
                return [Activator]::CreateInstance($specType, @([single]$vw, [single]$vh, [single]$sw, [single]$sh, [single]$r, [single]$baseRatio, [single]$skirtRatio, [single]$wobbleStrength))
            }

            # 1) 全步态相位（0 / π/2 / π / 3π/2 / 最大强度）下四角零空缺，且直边+圆角底边两端绝不浮入视口内部
            $spec1 = New-OrbitSpec 1920 1080 160 140 60 0.879 0.0 1.0
            $m1 = $computeMetrics.Invoke($null, @($spec1))
            $cornerGapOk = $true
            $cornerFailDetail = ""
            $cornerCoords = @{
                1 = @(1920.0, 1080.0) # 右上
                3 = @(1920.0, 0.0)    # 右下
                5 = @(0.0, 0.0)       # 左下
                7 = @(0.0, 1080.0)    # 左上
            }
            $testPhases = @(0.0, ([Math]::PI * 0.5), [Math]::PI, ([Math]::PI * 1.5))
            foreach ($phase in $testPhases) {
                if (-not $cornerGapOk) { break }
                for ($i = 0; $i -lt 1000; $i++) {
                    $u = [single]($i / 1000.0)
                    $pose = $evaluate.Invoke($null, @($spec1, $u, [single]$phase, $true))
                    $seg = [int]$pose.SegmentIndex
                    if ($cornerCoords.ContainsKey($seg)) {
                        $cx = $cornerCoords[$seg][0]; $cy = $cornerCoords[$seg][1]
                        # 视口角点 C 相对贴图底边沿头顶法向的有向高度：(C - P) · n 必须 >= EdgeEmbedPx (1.5) - eps
                        $embedDepth = ($cx - $pose.X) * $pose.NormalX + ($cy - $pose.Y) * $pose.NormalY
                        if ($embedDepth -lt 1.4) {
                            $cornerGapOk = $false
                            $cornerFailDetail = "phase=$phase seg=$seg u=$u embedDepth=$embedDepth"
                            break
                        }
                    }
                    # 无论直边还是圆角，贴图有效底边两端点都必须落在视口边界外侧（<= 0 或 >= W/H），绝不浮入视口内产生空缺
                    $epArgs = [object[]]@($pose, [single]$m1.EffectiveBaseHalfWidth, [single]0, [single]0, [single]0, [single]0)
                    [void]$computeEndpoints.Invoke($null, $epArgs)
                    $lx = [double]$epArgs[2]; $ly = [double]$epArgs[3]
                    $rx = [double]$epArgs[4]; $ry = [double]$epArgs[5]
                    $leftOut = ($lx -le 0.01) -or ($lx -ge 1919.99) -or ($ly -le 0.01) -or ($ly -ge 1079.99)
                    $rightOut = ($rx -le 0.01) -or ($rx -ge 1919.99) -or ($ry -le 0.01) -or ($ry -ge 1079.99)
                    if (-not ($leftOut -and $rightOut)) {
                        $cornerGapOk = $false
                        $cornerFailDetail = "phase=$phase seg=$seg u=$u L=($lx,$ly) R=($rx,$ry)"
                        break
                    }
                }
            }
            Assert-True $cornerGapOk "ViewportEdgeOrbit 四相位×1000点全采样：直边与四角严格零空缺、底边两端绝不浮空" $cornerFailDetail

            # 2) 果冻步态采样：整周期平均速度严格 = 1.0，宽高反向弹性，强度=0 时退化为恒等值
            $wZero = $sampleWobble.Invoke($null, @([single]1.2, [single]0.0, $true))
            $wPeak = $sampleWobble.Invoke($null, @([single]([Math]::PI * 0.5), [single]1.0, $true))
            $wSquish = $sampleWobble.Invoke($null, @([single]([Math]::PI * 1.5), [single]1.0, $true))
            $speedSum = 0.0
            for ($k = 0; $k -lt 360; $k++) {
                $ph = [single](2.0 * [Math]::PI * $k / 360.0)
                $ws = $sampleWobble.Invoke($null, @($ph, [single]1.0, $true))
                $speedSum += [double]$ws.SpeedMultiplier
            }
            $avgSpeedMul = $speedSum / 360.0
            $wobbleOk = ($wZero.ScaleX -eq 1.0) -and ($wZero.ScaleY -eq 1.0) -and ($wZero.SwayDeg -eq 0.0) -and ($wZero.SpeedMultiplier -eq 1.0) -and ($wPeak.ScaleY -gt 1.08) -and ($wPeak.ScaleX -lt 0.96) -and ($wSquish.ScaleY -lt 0.92) -and ($wSquish.ScaleX -gt 1.04) -and ([Math]::Abs($avgSpeedMul - 1.0) -lt 0.005)
            Assert-True $wobbleOk ("ViewportEdgeOrbit 果冻挤压拉伸与速度脉冲验证（avgSpeedMul={0:F4}）" -f $avgSpeedMul)

            # 3) 超大圆角半径与极窄视口按最窄挤压底宽安全钳位，无 NaN/Infinity
            $specExtreme = New-OrbitSpec 220 120 160 140 999 0.879 0.0 2.0
            $mExt = $computeMetrics.Invoke($null, @($specExtreme))
            $clampOk = ($mExt.EffectiveCornerRadius -le ($mExt.MinBaseHalfWidth - 1.49)) -and ($mExt.EffectiveCornerRadius -le 30.01)
            for ($i = 0; $i -lt 200; $i++) {
                $p = $evaluate.Invoke($null, @($specExtreme, [single]($i / 200.0), [single]($i * 0.1), $true))
                if ([single]::IsNaN($p.X) -or [single]::IsNaN($p.Y) -or [single]::IsNaN($p.RotationDeg) -or [single]::IsNaN($p.ScaleX) -or [single]::IsNaN($p.ScaleY)) {
                    $clampOk = $false; break
                }
            }
            Assert-True $clampOk "ViewportEdgeOrbit 超大圆角(999px)与窄视口按最窄挤压底宽安全钳位且零 NaN"

            # 4) 整圈 8 段衔接连续（含晃头满载相位与首尾闭合，无直边↔圆角跳变）
            $contOk = $true
            $maxJump = 0.0
            $stepCount = 1000
            $expectedStep = $m1.TotalPerimeter / $stepCount
            foreach ($phase in @(0.0, [Math]::PI)) {
                $prevP = $evaluate.Invoke($null, @($spec1, [single]0.0, [single]$phase, $true))
                for ($i = 1; $i -le $stepCount; $i++) {
                    $u = if ($i -eq $stepCount) { [single]0.0 } else { [single]($i / [double]$stepCount) }
                    $curP = $evaluate.Invoke($null, @($spec1, $u, [single]$phase, $true))
                    $dist = [Math]::Sqrt([Math]::Pow($curP.X - $prevP.X, 2) + [Math]::Pow($curP.Y - $prevP.Y, 2))
                    if ($dist -gt $maxJump) { $maxJump = $dist }
                    if ($dist -gt ($expectedStep * 2.6)) { $contOk = $false; break }
                    $prevP = $curP
                }
            }
            Assert-True $contOk ("ViewportEdgeOrbit 整圈 8 段衔接连续与首尾闭合（含满载晃头 maxJump={0:F2}px）" -f $maxJump)

            # 5) 默认出场位于底边中点，顺时针先向左(-X)，逆时针先向右(+X)
            $specStill = New-OrbitSpec 1920 1080 160 140 60 0.879 0.0 0.0
            $u0 = [single]$computeBottomCenter.Invoke($null, @($specStill))
            $p0 = $evaluate.Invoke($null, @($specStill, $u0, [single]0.0, $true))
            $uCw = [single]$advanceProgress.Invoke($null, @($u0, [single]55, [single]0.1, $true, $specStill, [single]0.0))
            $uCcw = [single]$advanceProgress.Invoke($null, @($u0, [single]55, [single]0.1, $false, $specStill, [single]0.0))
            $pCw = $evaluate.Invoke($null, @($specStill, $uCw, [single]0.0, $true))
            $pCcw = $evaluate.Invoke($null, @($specStill, $uCcw, [single]0.0, $false))
            $dirOk = ([Math]::Abs($p0.X - 960.0) -lt 0.5) -and ($p0.RotationDeg -eq 0) -and ($pCw.X -lt $p0.X) -and ($pCcw.X -gt $p0.X)
            Assert-True $dirOk "ViewportEdgeOrbit 默认底边中点出场，顺时针向左(-X) / 逆时针向右(+X)"

            # 6) ModConfigModel 浮点钳位与 NaN/Infinity 回退默认值
            $cfgType = $asm.GetType("FemmeSouleMoveMod.ModConfigModel")
            $flags = [System.Reflection.BindingFlags]"NonPublic,Static"
            $clampFn = $cfgType.GetMethod("ClampFloat", $flags)
            $sOk = ($clampFn.Invoke($null, @([single]::NaN, [single]0.05, [single]1.0, [single]1.0)) -eq 1.0) `
                -and ($clampFn.Invoke($null, @([single]::PositiveInfinity, [single]5.0, [single]600.0, [single]55.0)) -eq 55.0) `
                -and ($clampFn.Invoke($null, @([single]-10.0, [single]0.0, [single]300.0, [single]60.0)) -eq 0.0) `
                -and ($clampFn.Invoke($null, @([single]999.0, [single]0.0, [single]300.0, [single]60.0)) -eq 300.0)
            Assert-True $sOk "ModConfigModel 浮点边界钳位与 NaN/Infinity 回退默认值"

            # 7) 鼠标躲避纯逻辑：平滑距离衰减、步频亚线性封顶防频闪、关闭倍率=1 恒等与外缘幽灵光标识别
            $computeCenter = $orbitType.GetMethod("ComputeVisualCenter")
            $computeTarget = $orbitType.GetMethod("ComputeDodgeTargetIntensity")
            $stepDodge = $orbitType.GetMethod("StepDodgeIntensity")
            $evalDodge = $orbitType.GetMethod("EvaluateDodgeMultipliers")
            $isRim = $orbitType.GetMethod("IsPointerNearOuterRim")
            $centerArgs = [object[]]@($p0, [single]140.0, [single]0, [single]0)
            [void]$computeCenter.Invoke($null, $centerArgs)
            $vcx = [double]$centerArgs[2]; $vcy = [double]$centerArgs[3]
            $tNear = [single]$computeTarget.Invoke($null, @([single]$vcx, [single]$vcy, [single]$vcx, [single]$vcy, [single]160.0, [single]1080.0))
            $tMid = [single]$computeTarget.Invoke($null, @([single]($vcx + 176.0), [single]$vcy, [single]$vcx, [single]$vcy, [single]160.0, [single]1080.0))
            $tFar = [single]$computeTarget.Invoke($null, @([single]($vcx + 400.0), [single]$vcy, [single]$vcx, [single]$vcy, [single]160.0, [single]1080.0))
            $tBigScaleFar = [single]$computeTarget.Invoke($null, @([single]$vcx, [single]($vcy + 450.0), [single]$vcx, [single]$vcy, [single]480.0, [single]1080.0))
            $tNaN = [single]$computeTarget.Invoke($null, @([single]::NaN, [single]$vcy, [single]$vcx, [single]$vcy, [single]160.0, [single]1080.0))
            $kUp = [single]$stepDodge.Invoke($null, @([single]0.0, [single]1.0, [single]0.1))
            $kDown = [single]$stepDodge.Invoke($null, @([single]1.0, [single]0.0, [single]0.1))
            $dOff = $evalDodge.Invoke($null, @([single]1.0, [single]1.0))
            $dDef = $evalDodge.Invoke($null, @([single]1.0, [single]4.5))
            $dMax = $evalDodge.Invoke($null, @([single]1.0, [single]8.0))
            $rimEdge = [bool]$isRim.Invoke($null, @([single]2.0, [single]500.0, [single]1920.0, [single]1080.0))
            $rimInside = [bool]$isRim.Invoke($null, @([single]120.0, [single]80.0, [single]1920.0, [single]1080.0))
            $dodgeOk = ($tNear -eq 1.0) -and ($tMid -gt 0.1) -and ($tMid -lt 0.9) -and ($tFar -eq 0.0) -and ($tBigScaleFar -eq 0.0) -and ($tNaN -eq 0.0) `
                -and ($kUp -gt (1.0 - $kDown)) `
                -and ($dOff.SpeedMultiplier -eq 1.0) -and ($dOff.CadenceMultiplier -eq 1.0) `
                -and ([Math]::Abs($dDef.SpeedMultiplier - 4.5) -lt 0.001) -and ($dDef.CadenceMultiplier -gt 1.9) -and ($dDef.CadenceMultiplier -lt 2.2) `
                -and ([Math]::Abs($dMax.SpeedMultiplier - 8.0) -lt 0.001) -and ($dMax.CadenceMultiplier -le 2.401) `
                -and $rimEdge -and (-not $rimInside)
            Assert-True $dodgeOk "ViewportEdgeOrbit 鼠标躲避距离平滑、大倍率半径封顶、快起慢落、步频封顶与外缘幽灵光标识别"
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
