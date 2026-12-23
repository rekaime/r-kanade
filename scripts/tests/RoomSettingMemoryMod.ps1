# RoomSettingMemoryMod 关键纯逻辑回归用例（由 scripts/test-logic.ps1 自动加载）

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
