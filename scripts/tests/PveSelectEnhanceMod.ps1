# PveSelectEnhanceMod 关键纯逻辑回归用例（由 scripts/test-logic.ps1 自动加载）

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

# 6) BoardHitTestEngine 棋盘投影命中与防拖镜头判定
$hitType = $asm.GetType("PveSelectEnhanceMod.BoardHitTestEngine")
$rectType = $asm.GetType("PveSelectEnhanceMod.BoardHitTestEngine+ProjectedTargetRect")
$rectListType = [System.Collections.Generic.List``1].MakeGenericType($rectType)
$isClickMethod = $hitType.GetMethod("IsClickNotDrag")
$pickMethod = $hitType.GetMethod("PickCandidateAt")
$clampMethod = $hitType.GetMethod("ComputeClampedBox")

$clickShort = $isClickMethod.Invoke($null, [object[]]@([single]100, [single]100, [single]105, [single]106, [single]8))
$clickDrag = $isClickMethod.Invoke($null, [object[]]@([single]100, [single]100, [single]112, [single]100, [single]8))
Assert-True ($clickShort -and (-not $clickDrag)) "BoardHitTestEngine.IsClickNotDrag 区分轻点与拖镜头"

$rl = [Activator]::CreateInstance($rectListType)
$rl.Add([Activator]::CreateInstance($rectType, @([int]1, [single]100, [single]100, [single]100, [single]100, [single]12.0)))
$rl.Add([Activator]::CreateInstance($rectType, @([int]2, [single]140, [single]120, [single]100, [single]100, [single]8.0)))
$hitMiss = $pickMethod.Invoke($null, [object[]]@([single]10, [single]10, $rl))
$hitSingle = $pickMethod.Invoke($null, [object[]]@([single]110, [single]110, $rl))
$hitOverlap = $pickMethod.Invoke($null, [object[]]@([single]160, [single]150, $rl))
Assert-True (($hitMiss -eq -1) -and ($hitSingle -eq 1) -and ($hitOverlap -eq 2)) "BoardHitTestEngine.PickCandidateAt 空点/单中/重叠优先近镜头"

$clampArgs = [object[]]@([single]100, [single]100, [single]110, [single]110, [single]10, [single]76, [single]84, [single]250, [single]260, [single]0, [single]0, [single]0, [single]0)
[void]$clampMethod.Invoke($null, $clampArgs)
Assert-True (($clampArgs[11] -eq 76) -and ($clampArgs[12] -eq 84)) "BoardHitTestEngine.ComputeClampedBox 过小目标保底可点尺寸"

$rayDistMethod = $hitType.GetMethod("ComputeRaycastDistance")
$rdDefault = $rayDistMethod.Invoke($null, [object[]]@([single]999, [single]500, [single]10000))
$rdFreeCam = $rayDistMethod.Invoke($null, [object[]]@([single]999, [single]2500, [single]10000))
$rdCap = $rayDistMethod.Invoke($null, [object[]]@([single]999, [single]50000, [single]10000))
$rdNaN = $rayDistMethod.Invoke($null, [object[]]@([single]999, [single]::NaN, [single]10000))
Assert-True (($rdDefault -eq 999) -and ($rdFreeCam -eq 2500) -and ($rdCap -eq 10000) -and ($rdNaN -eq 999)) "BoardHitTestEngine.ComputeRaycastDistance 支持拉远视角动态射程与上下限保护"

# 7) BoardOutlinePolicy 原生轮廓所有权让权与异步材质加载竞态收敛
$policyType = $asm.GetType("PveSelectEnhanceMod.BoardOutlinePolicy")
$stateEnum = $asm.GetType("PveSelectEnhanceMod.BoardTargetVisualState")
$actionEnum = $asm.GetType("PveSelectEnhanceMod.OutlineSyncAction")
$resolveState = $policyType.GetMethod("ResolveVisualState")
$decideSync = $policyType.GetMethod("DecideSyncAction")
$decideAsync = $policyType.GetMethod("DecideAsyncCompletionAction")
$isBackdrop = $policyType.GetMethod("IsFullscreenNonInteractiveBackdrop")

$stNone = [Enum]::Parse($stateEnum, "None")
$stEligible = [Enum]::Parse($stateEnum, "Eligible")
$stSelected = [Enum]::Parse($stateEnum, "Selected")
$stHovered = [Enum]::Parse($stateEnum, "Hovered")
$stHoveredSel = [Enum]::Parse($stateEnum, "HoveredSelected")

$actNone = [Enum]::Parse($actionEnum, "None")
$actApply = [Enum]::Parse($actionEnum, "ApplyState")
$actClear = [Enum]::Parse($actionEnum, "ClearOutline")
$actRelease = [Enum]::Parse($actionEnum, "ReleaseOwnershipOnly")

$vsOk = ($resolveState.Invoke($null, @($false, $false)) -eq $stEligible) `
    -and ($resolveState.Invoke($null, @($true, $false)) -eq $stHovered) `
    -and ($resolveState.Invoke($null, @($false, $true)) -eq $stSelected) `
    -and ($resolveState.Invoke($null, @($true, $true)) -eq $stHoveredSel)

# 原生 MarkManager 接管时仅释放所有权不覆写；在途加载期间绝不每帧重发；离场/隐藏时已拥有才清理；同态不重复调用
$syncApply = $decideSync.Invoke($null, @($true, $false, $false, $false, $stNone, $stEligible)) -eq $actApply
$syncNoop = $decideSync.Invoke($null, @($true, $false, $true, $false, $stHovered, $stHovered)) -eq $actNone
$syncInFlightSuppress = $decideSync.Invoke($null, @($true, $false, $true, $true, $stNone, $stEligible)) -eq $actNone
$syncInFlightHoverSuppress = $decideSync.Invoke($null, @($true, $false, $true, $true, $stNone, $stHovered)) -eq $actNone
$syncNativeHandoff = $decideSync.Invoke($null, @($true, $true, $true, $false, $stEligible, $stHovered)) -eq $actRelease
$syncNativeHandoffInFlight = $decideSync.Invoke($null, @($true, $true, $true, $true, $stNone, $stEligible)) -eq $actRelease
$syncHideClear = $decideSync.Invoke($null, @($false, $false, $true, $false, $stEligible, $stEligible)) -eq $actClear
$syncHideClearInFlight = $decideSync.Invoke($null, @($false, $false, $true, $true, $stNone, $stEligible)) -eq $actClear
$syncHideUnowned = $decideSync.Invoke($null, @($false, $false, $false, $false, $stNone, $stNone)) -eq $actNone

# 异步材质加载完成竞态：关闭/跨会话立即清零；中途原生接管让权；中途状态变化补刷最新色
$asyncStaleSession = $decideAsync.Invoke($null, @([int]1, [int]2, $true, $false, $true, $stEligible, [int]1, [int]1)) -eq $actClear
$asyncHidden = $decideAsync.Invoke($null, @([int]2, [int]2, $false, $false, $true, $stEligible, [int]1, [int]1)) -eq $actClear
$asyncNativeTookOver = $decideAsync.Invoke($null, @([int]2, [int]2, $true, $true, $true, $stEligible, [int]1, [int]1)) -eq $actRelease
$asyncStateChanged = $decideAsync.Invoke($null, @([int]2, [int]2, $true, $false, $true, $stHovered, [int]1, [int]2)) -eq $actApply
$asyncFreshOk = $decideAsync.Invoke($null, @([int]2, [int]2, $true, $false, $true, $stEligible, [int]1, [int]1)) -eq $actNone

# 全屏透明底放行但小面积选框黑条/按钮绝不放行
$bdFullOk = $isBackdrop.Invoke($null, @($true, $true, $false, [single]1920, [single]1080, [single]1920, [single]1080))
$bdBarBlocked = -not $isBackdrop.Invoke($null, @($true, $true, $false, [single]1600, [single]220, [single]1920, [single]1080))
$bdBtnBlocked = -not $isBackdrop.Invoke($null, @($true, $true, $true, [single]1920, [single]1080, [single]1920, [single]1080))

# 隐藏选框棋盘直点策略：隐藏+开启自动弹回且目标已选时保留选中并弹回选框（绝不静默反选）；展开态或关闭自动弹回时沿用原版切换
$clickActionEnum = $asm.GetType("PveSelectEnhanceMod.BoardClickAction")
$decideClick = $policyType.GetMethod("DecideBoardClickAction")
$shouldRestore = $policyType.GetMethod("ShouldRestoreHiddenWindow")
$clkToggle = [Enum]::Parse($clickActionEnum, "InvokeNativeToggle")
$clkKeepRestore = [Enum]::Parse($clickActionEnum, "KeepSelectedAndRestore")

$clickHiddenSelectedAuto = ($decideClick.Invoke($null, @($true, $true, $true)) -eq $clkKeepRestore)
$clickHiddenUnselectedAuto = ($decideClick.Invoke($null, @($false, $true, $true)) -eq $clkToggle)
$clickHiddenSelectedNoAuto = ($decideClick.Invoke($null, @($true, $true, $false)) -eq $clkToggle)
$clickVisibleSelectedAuto = ($decideClick.Invoke($null, @($true, $false, $true)) -eq $clkToggle)
$restoreHiddenSelected = $shouldRestore.Invoke($null, @($true, $true, $true))
$restoreHiddenUnselected = -not $shouldRestore.Invoke($null, @($true, $true, $false))
$restoreVisibleSelected = -not $shouldRestore.Invoke($null, @($false, $true, $true))
$restoreHiddenNoAuto = -not $shouldRestore.Invoke($null, @($true, $false, $true))

$shouldConsume = $policyType.GetMethod("ShouldConsumeDeferredClick")
$defOk = $shouldConsume.Invoke($null, @($true, [int]3, [int]3, $true, $true, $false, $false))
$defNoPending = -not $shouldConsume.Invoke($null, @($false, [int]3, [int]3, $true, $true, $false, $false))
$defStaleVer = -not $shouldConsume.Invoke($null, @($true, [int]2, [int]3, $true, $true, $false, $false))
$defInactive = -not $shouldConsume.Invoke($null, @($true, [int]3, [int]3, $false, $true, $false, $false))
$defUnfocused = -not $shouldConsume.Invoke($null, @($true, [int]3, [int]3, $true, $false, $false, $false))
$defMarkActive = -not $shouldConsume.Invoke($null, @($true, [int]3, [int]3, $true, $true, $true, $false))
$defMarkConsumed = -not $shouldConsume.Invoke($null, @($true, [int]3, [int]3, $true, $true, $false, $true))

Assert-True ($vsOk -and $syncApply -and $syncNoop -and $syncInFlightSuppress -and $syncInFlightHoverSuppress -and $syncNativeHandoff -and $syncNativeHandoffInFlight -and $syncHideClear -and $syncHideClearInFlight -and $syncHideUnowned -and $asyncStaleSession -and $asyncHidden -and $asyncNativeTookOver -and $asyncStateChanged -and $asyncFreshOk -and $bdFullOk -and $bdBarBlocked -and $bdBtnBlocked -and $clickHiddenSelectedAuto -and $clickHiddenUnselectedAuto -and $clickHiddenSelectedNoAuto -and $clickVisibleSelectedAuto -and $restoreHiddenSelected -and $restoreHiddenUnselected -and $restoreVisibleSelected -and $restoreHiddenNoAuto -and $defOk -and $defNoPending -and $defStaleVer -and $defInactive -and $defUnfocused -and $defMarkActive -and $defMarkConsumed) "BoardOutlinePolicy 原生让权、在途去重防风暴、异步加载竞态清零、全屏遮罩边界、隐藏态点选保留弹回与延迟点击会话门控"

# 8) MonsterOrderTracker：ActionWeight 主序 + SpawnSeq 次序（含 ID 回绕、跨怪种同权重交错、Hero 槽位绝对不变）
$entryType = $asm.GetType("PveSelectEnhanceMod.MonsterOrderSnapshotEntry")
$trackerType = $asm.GetType("PveSelectEnhanceMod.MonsterOrderTracker")
$entryListType = [System.Collections.Generic.List``1].MakeGenericType($entryType)
$longListType = [System.Collections.Generic.List``1].MakeGenericType([long])

function New-OrderEntry($origIdx, $entityId, $isMonster, $aw, $mi) {
    return [Activator]::CreateInstance($entryType, @([int]$origIdx, [long]$entityId, [bool]$isMonster, [int]$aw, [int]$mi))
}

$tracker = [Activator]::CreateInstance($trackerType)
$seed = [Activator]::CreateInstance($longListType)
$seed.Add([long]99970)
$seed.Add([long]99967)
$trackerType.GetMethod("SeedSpawnOrder").Invoke($tracker, [object[]]@(,$seed))
$regSpawn = $trackerType.GetMethod("RegisterSpawn")
$regSpawn.Invoke($tracker, @([long]5344))
$regSpawn.Invoke($tracker, @([long]5623))
$regSpawn.Invoke($tracker, @([long]6459))
$regSpawn.Invoke($tracker, @([long]11016))

$entries = [Activator]::CreateInstance($entryListType)
$entries.Add((New-OrderEntry 0 10001 $false 0 0))       # Hero 0
$entries.Add((New-OrderEntry 1 10002 $false 0 0))       # Hero 1
$entries.Add((New-OrderEntry 2 99967 $true 60 1))       # Boss (aw=60)
$entries.Add((New-OrderEntry 3 5344  $true 50 4))       # ID 回绕但晚于 99970 刷出 (aw=50)
$entries.Add((New-OrderEntry 4 99970 $true 50 2))       # 早于 5344 刷出 (aw=50)
$entries.Add((New-OrderEntry 5 11016 $true 10 2))       # 1070#2 (aw=10)
$entries.Add((New-OrderEntry 6 6459  $true 10 1))       # 小偷#1 (aw=10)
$entries.Add((New-OrderEntry 7 5623  $true 10 1))       # 1070#1 (aw=10)

$sortArgs = [object[]]@($entries, $null)
$changed = $trackerType.GetMethod("ComputeSortedPermutation").Invoke($tracker, $sortArgs)
$perm = [int[]]$sortArgs[1]
$sortedIds = @($perm | ForEach-Object { $entries[$_].EntityId })
$expectedSorted = @([long]10001, [long]10002, [long]5623, [long]6459, [long]11016, [long]99970, [long]5344, [long]99967)
$orderOk = $changed -and $tracker.HasMutated -and (($sortedIds -join ",") -eq ($expectedSorted -join ","))
Assert-True $orderOk "MonsterOrderTracker：Hero 槽位不动、按 ActionWeight+SpawnSeq 排序且抵御 ID 回绕与同权重跨怪种交错"

# 9) 已有序列表幂等（零改写）
$alreadySorted = [Activator]::CreateInstance($entryListType)
for ($i = 0; $i -lt $perm.Length; $i++) {
    $src = $entries[$perm[$i]]
    $alreadySorted.Add((New-OrderEntry $i $src.EntityId $src.IsMonster $src.ActionWeight $src.MonsterIndex))
}
$noopArgs = [object[]]@($alreadySorted, $null)
$changedAgain = $trackerType.GetMethod("ComputeSortedPermutation").Invoke($tracker, $noopArgs)
Assert-True (-not $changedAgain) "MonsterOrderTracker：已有序时返回 changed=false（幂等零写入）"

# 10) 可逆回滚：关闭开关时按原生基线精确还原，且二次还原为严格无操作
$restoreArgs = [object[]]@($alreadySorted, $null)
$restored = $trackerType.GetMethod("ComputeRestorePermutation").Invoke($tracker, $restoreArgs)
$restorePerm = [int[]]$restoreArgs[1]
$restoredIds = @($restorePerm | ForEach-Object { $alreadySorted[$_].EntityId })
$origIds = @($entries | ForEach-Object { $_.EntityId })
$restoreOk = $restored -and (-not $tracker.HasMutated) -and (($restoredIds -join ",") -eq ($origIds -join ","))
Assert-True $restoreOk "MonsterOrderTracker：关开关回滚精确还原原始怪物顺序并清除 HasMutated"

$restoreAgainArgs = [object[]]@($entries, $null)
$restoredTwice = $trackerType.GetMethod("ComputeRestorePermutation").Invoke($tracker, $restoreAgainArgs)
Assert-True (-not $restoredTwice) "MonsterOrderTracker：未改写状态下回滚为严格无操作"

# 11) 多怪同格重刷判定边界（仅 >= 2 只存活可见怪物时触发 DeployPlayers）
$shouldDeploy = $trackerType.GetMethod("ShouldDeployTile")
Assert-True ((-not $shouldDeploy.Invoke($null, @([int]0))) -and (-not $shouldDeploy.Invoke($null, @([int]1))) -and $shouldDeploy.Invoke($null, @([int]2))) "MonsterOrderTracker.ShouldDeployTile 边界：仅 >=2 只存活怪触发重刷"

# 12) PVE 模式显式白名单边界（允许 Pve=4/CampaignPve=6/PracticePve=9/MutatorPve=12，拒绝 None/PVP/Pvenovice=10/HeroTrial=13/未知值）
$isAllowedMode = $trackerType.GetMethod("IsAllowedPveMapMode")
$allowedModes = @(4, 6, 9, 12)
$deniedModes = @(0, 1, 2, 3, 5, 7, 8, 10, 11, 13, 99, -1)
$allowedOk = $true
foreach ($m in $allowedModes) {
    if (-not $isAllowedMode.Invoke($null, @([int]$m))) { $allowedOk = $false }
}
$deniedOk = $true
foreach ($m in $deniedModes) {
    if ($isAllowedMode.Invoke($null, @([int]$m))) { $deniedOk = $false }
}
Assert-True ($allowedOk -and $deniedOk) "MonsterOrderTracker.IsAllowedPveMapMode：仅放行常规 PVE 四模式，排除新手教学/英雄试炼/PVP/未知模式"

# 13) 刷怪前 SeedSpawnOrder 再 RegisterSpawn：确保既有老怪永不被首包新怪抢占 spawnSeq=1
$tSeq = [Activator]::CreateInstance($trackerType)
$existingSeed = [Activator]::CreateInstance($longListType)
$existingSeed.Add([long]2001)
$existingSeed.Add([long]2002)
$trackerType.GetMethod("SeedSpawnOrder").Invoke($tSeq, [object[]]@(,$existingSeed))
$regSpawn.Invoke($tSeq, @([long]2003))
$seqEntries = [Activator]::CreateInstance($entryListType)
$seqEntries.Add((New-OrderEntry 0 2003 $true 10 3))
$seqEntries.Add((New-OrderEntry 1 2002 $true 10 2))
$seqEntries.Add((New-OrderEntry 2 2001 $true 10 1))
$seqArgs = [object[]]@($seqEntries, $null)
$seqChanged = $trackerType.GetMethod("ComputeSortedPermutation").Invoke($tSeq, $seqArgs)
$seqPerm = [int[]]$seqArgs[1]
$seqOrderedIds = @($seqPerm | ForEach-Object { $seqEntries[$_].EntityId })
Assert-True ($seqChanged -and (($seqOrderedIds -join ",") -eq "2001,2002,2003")) "MonsterOrderTracker：刷怪前先 Seed 既有老怪再 RegisterSpawn 新怪不反转同权重次序"
