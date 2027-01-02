# PveSelectEnhanceMod 关键纯逻辑回归用例（由 scripts/test-logic.ps1 自动加载）

$filterType = $asm.GetType("PveSelectEnhanceMod.MonsterFilterEngine")
$targetDescType = $asm.GetType("PveSelectEnhanceMod.MonsterFilterEngine+MonsterTargetDescriptor")
$mapInfoType = $asm.GetType("PveSelectEnhanceMod.MonsterFilterEngine+MapMonsterSpeciesInfo")
$slotStateEnum = $asm.GetType("PveSelectEnhanceMod.FilterSlotVisualState")
$targetListType = [System.Collections.Generic.List``1].MakeGenericType($targetDescType)
$mapListType = [System.Collections.Generic.List``1].MakeGenericType($mapInfoType)

$buildFilterPlan = $filterType.GetMethod("BuildPlan")
$resolveNextFilter = $filterType.GetMethod("ResolveNextFilterHeroId")
$shouldClearOnBoard = $filterType.GetMethod("ShouldClearFilterOnBoardClick")
$resolveSlotVisual = $filterType.GetMethod("ResolveSlotVisualState")
$countSelectedInSpecies = $filterType.GetMethod("CountSelectedInSpecies")

function New-TargetDesc($origIdx, $entityId, $heroId, $name, $iconUrl, $isMonster, $aw, $spawnSeq, $mi) {
    return [Activator]::CreateInstance($targetDescType, @([int]$origIdx, [long]$entityId, [int]$heroId, [string]$name, [string]$iconUrl, [bool]$isMonster, [int]$aw, [int]$spawnSeq, [int]$mi))
}

function New-MapMonster($entityId, $heroId, $name, $iconUrl, $aw, $spawnSeq, $mi) {
    return [Activator]::CreateInstance($mapInfoType, @([long]$entityId, [int]$heroId, [string]$name, [string]$iconUrl, [int]$aw, [int]$spawnSeq, [int]$mi))
}

# 1) 候选数量为 0 或 1 时不展示类别选择列表（即使地图上有多类存活怪）
$mapMany = [Activator]::CreateInstance($mapListType)
$mapMany.Add((New-MapMonster 201 9001 "罪恶茶壶" "ui://m1" 10 1 1))
$mapMany.Add((New-MapMonster 301 9999 "典狱长" "ui://boss" 60 2 1))

$emptyTargets = [Activator]::CreateInstance($targetListType)
$plan0 = $buildFilterPlan.Invoke($null, @($emptyTargets, $mapMany))

$singleTarget = [Activator]::CreateInstance($targetListType)
$singleTarget.Add((New-TargetDesc 0 201 9001 "罪恶茶壶" "ui://m1" $true 10 1 1))
$plan1 = $buildFilterPlan.Invoke($null, @($singleTarget, $mapMany))
Assert-True ((-not $plan0.ShouldActivate) -and (-not $plan1.ShouldActivate)) "MonsterFilterEngine：候选列表为 0 或 1 时不激活类别选择列表"

# 2) 纯非怪物候选、或选框内虽有多只怪但仅单一可选怪种（即使地图另有其他怪种），均不激活筛选条
$heroOnly = [Activator]::CreateInstance($targetListType)
$heroOnly.Add((New-TargetDesc 0 101 1001 "玩家A" "ui://p1" $false 0 1 0))
$heroOnly.Add((New-TargetDesc 1 102 1001 "玩家B" "ui://p2" $false 0 2 0))
$planHeroOnly = $buildFilterPlan.Invoke($null, @($heroOnly, $mapMany))

$sameSpeciesTwo = [Activator]::CreateInstance($targetListType)
$sameSpeciesTwo.Add((New-TargetDesc 0 201 9001 "罪恶茶壶" "ui://m1" $true 10 1 1))
$sameSpeciesTwo.Add((New-TargetDesc 1 202 9001 "罪恶茶壶" "ui://m1" $true 10 2 2))
$planSingleSpecies = $buildFilterPlan.Invoke($null, @($sameSpeciesTwo, $mapMany))
Assert-True ((-not $planHeroOnly.ShouldActivate) -and (-not $planSingleSpecies.ShouldActivate) -and ($planSingleSpecies.SelectableSpeciesCount -eq 1)) "MonsterFilterEngine：纯非怪物或选框内仅单一怪物种类（即便地图另有他种）时不展示无意义筛选条"

# 3) 混合列表 + 行动序排序 + 地图不可选怪种禁用并按行动序排列
$mixedTargets = [Activator]::CreateInstance($targetListType)
$mixedTargets.Add((New-TargetDesc 0 101 1001 "友方A" "ui://p1" $false 0 0 0))       # 非怪物槽位 0 应不动
$mixedTargets.Add((New-TargetDesc 1 301 9999 "典狱长" "ui://boss" $true 60 1 1))     # Boss (aw=60)
$mixedTargets.Add((New-TargetDesc 2 202 9001 "罪恶茶壶" "ui://m1" $true 10 4 2))     # 小怪晚刷 (aw=10, seq=4)
$mixedTargets.Add((New-TargetDesc 3 201 9001 "罪恶茶壶" "ui://m1" $true 10 2 1))     # 小怪早刷 (aw=10, seq=2)

$mapWithExtra = [Activator]::CreateInstance($mapListType)
$mapWithExtra.Add((New-MapMonster 301 9999 "典狱长" "ui://boss" 60 1 1))
$mapWithExtra.Add((New-MapMonster 250 9500 "精英守卫" "ui://elite" 50 3 1))          # 不在选框候选中，应禁用变暗且排在小怪与Boss之间
$mapWithExtra.Add((New-MapMonster 201 9001 "罪恶茶壶" "ui://m1" 10 2 1))
$mapWithExtra.Add((New-MapMonster 202 9001 "罪恶茶壶" "ui://m1" 10 4 2))

$planMixed = $buildFilterPlan.Invoke($null, @($mixedTargets, $mapWithExtra))
$orderedCsv = (@($planMixed.OrderedCandidateIndices) -join ",")
$speciesOrderCsv = (@($planMixed.Species | ForEach-Object { $_.HeroId }) -join ",")
$sp0 = $planMixed.Species[0]
$sp1 = $planMixed.Species[1]
$sp2 = $planMixed.Species[2]
$sp0MembersCsv = (@($sp0.MemberOriginalIndices) -join ",")
$mixedOk = $planMixed.ShouldActivate `
    -and ($orderedCsv -eq "0,3,2,1") `
    -and ($speciesOrderCsv -eq "9001,9500,9999") `
    -and $sp0.HasSelectableCandidate -and ($sp0.SelectableCount -eq 2) -and ($sp0MembersCsv -eq "3,2") `
    -and (-not $sp1.HasSelectableCandidate) -and ($sp1.SelectableCount -eq 0) -and ($sp1.IconUrl -eq "ui://elite") `
    -and $sp2.HasSelectableCandidate -and ($sp2.SelectableCount -eq 1)
Assert-True $mixedOk "MonsterFilterEngine：非怪物槽位不动、全表与种类栏均按行动序排序、选框外地图怪种禁用变暗"

# 4) 点击切换与还原状态机 + 过滤可见下标 + 已选统计
$nextDisabled = $resolveNextFilter.Invoke($null, @([Nullable[int]]$null, [int]9500, $false))
$nextEnterA = $resolveNextFilter.Invoke($null, @([Nullable[int]]$null, [int]9001, $true))
$nextSwitchB = $resolveNextFilter.Invoke($null, @([Nullable[int]]9001, [int]9999, $true))
$nextToggleOff = $resolveNextFilter.Invoke($null, @([Nullable[int]]9999, [int]9999, $true))
$visAll = (@($planMixed.GetVisibleOriginalIndices([Nullable[int]]$null)) -join ",")
$vis9001 = (@($planMixed.GetVisibleOriginalIndices([Nullable[int]]9001)) -join ",")
$vis9999 = (@($planMixed.GetVisibleOriginalIndices([Nullable[int]]9999)) -join ",")

$selSet = [long[]]@(202)
$cnt9001 = $countSelectedInSpecies.Invoke($null, [object[]]@($sp0, $selSet))
$cnt9999 = $countSelectedInSpecies.Invoke($null, [object[]]@($sp2, $selSet))

$clickStateOk = ($null -eq $nextDisabled) `
    -and ($nextEnterA -eq 9001) `
    -and ($nextSwitchB -eq 9999) `
    -and ($null -eq $nextToggleOff) `
    -and ($visAll -eq "0,3,2,1") `
    -and ($vis9001 -eq "3,2") `
    -and ($vis9999 -eq "1") `
    -and ($cnt9001 -eq 1) -and ($cnt9999 -eq 0)
Assert-True $clickStateOk "MonsterFilterEngine：点击不可选忽略、点击种类筛选/切换、再点自身还原全部及已选统计"

# 5) 棋盘点选联动 + 5 态视觉判定（禁用/普通/变暗/激活/悬停高亮）
$clrNone = -not $shouldClearOnBoard.Invoke($null, @([Nullable[int]]$null, $true, [int]9999))
$clrSame = -not $shouldClearOnBoard.Invoke($null, @([Nullable[int]]9001, $true, [int]9001))
$clrOtherMonster = $shouldClearOnBoard.Invoke($null, @([Nullable[int]]9001, $true, [int]9999))
$clrHero = $shouldClearOnBoard.Invoke($null, @([Nullable[int]]9001, $false, [int]1001))

$vsDisabled = [Enum]::Parse($slotStateEnum, "Disabled")
$vsNormal = [Enum]::Parse($slotStateEnum, "Normal")
$vsDimmed = [Enum]::Parse($slotStateEnum, "Dimmed")
$vsActive = [Enum]::Parse($slotStateEnum, "Active")
$vsHovered = [Enum]::Parse($slotStateEnum, "Hovered")

$stDis1 = $resolveSlotVisual.Invoke($null, @($false, [Nullable[int]]$null, [int]9500, $false)) -eq $vsDisabled
$stDisHover = $resolveSlotVisual.Invoke($null, @($false, [Nullable[int]]9001, [int]9500, $true)) -eq $vsDisabled
$stNorm = $resolveSlotVisual.Invoke($null, @($true, [Nullable[int]]$null, [int]9001, $false)) -eq $vsNormal
$stNormHover = $resolveSlotVisual.Invoke($null, @($true, [Nullable[int]]$null, [int]9001, $true)) -eq $vsHovered
$stAct = $resolveSlotVisual.Invoke($null, @($true, [Nullable[int]]9001, [int]9001, $false)) -eq $vsActive
$stDim = $resolveSlotVisual.Invoke($null, @($true, [Nullable[int]]9001, [int]9999, $false)) -eq $vsDimmed
$stDimHover = $resolveSlotVisual.Invoke($null, @($true, [Nullable[int]]9001, [int]9999, $true)) -eq $vsHovered

Assert-True ($clrNone -and $clrSame -and $clrOtherMonster -and $clrHero -and $stDis1 -and $stDisHover -and $stNorm -and $stNormHover -and $stAct -and $stDim -and $stDimHover) "MonsterFilterEngine：棋盘点选异类自动切回全部，以及 5 态视觉判定边界（禁用永不悬停高亮）"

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

$dragThresholdMethod = $hitType.GetMethod("ResolveClickDragThreshold")
$dtDesktop = $dragThresholdMethod.Invoke($null, [object[]]@($false))
$dtTouch = $dragThresholdMethod.Invoke($null, [object[]]@($true))
Assert-True (($dtDesktop -eq 8) -and ($dtTouch -eq 20)) "BoardHitTestEngine.ResolveClickDragThreshold 区分桌面 8px 与触屏 20px 拖拽阈值"

$reuseHoverMethod = $hitType.GetMethod("ShouldReuseCachedHover")
$hrOk = $reuseHoverMethod.Invoke($null, [object[]]@($true, [int]3, [int]3, [int]4, [int]4, [int]2, [int]10, [single]500, [single]300, [single]500.3, [single]300.2, $true, $true))
$hrMoved = -not $reuseHoverMethod.Invoke($null, [object[]]@($true, [int]3, [int]3, [int]4, [int]4, [int]2, [int]10, [single]500, [single]300, [single]501, [single]300, $true, $true))
$hrCamMoved = -not $reuseHoverMethod.Invoke($null, [object[]]@($true, [int]3, [int]3, [int]4, [int]4, [int]2, [int]10, [single]500, [single]300, [single]500, [single]300, $false, $true))
$hrVisChanged = -not $reuseHoverMethod.Invoke($null, [object[]]@($true, [int]3, [int]3, [int]4, [int]3, [int]2, [int]10, [single]500, [single]300, [single]500, [single]300, $true, $true))
$hrStaleTarget = -not $reuseHoverMethod.Invoke($null, [object[]]@($true, [int]3, [int]3, [int]4, [int]4, [int]2, [int]10, [single]500, [single]300, [single]500, [single]300, $true, $false))
$hrFrameCap = -not $reuseHoverMethod.Invoke($null, [object[]]@($true, [int]3, [int]3, [int]4, [int]4, [int]10, [int]10, [single]500, [single]300, [single]500, [single]300, $true, $true))
$hrStaleSession = -not $reuseHoverMethod.Invoke($null, [object[]]@($true, [int]2, [int]3, [int]4, [int]4, [int]0, [int]10, [single]500, [single]300, [single]500, [single]300, $true, $true))
$hrNaN = -not $reuseHoverMethod.Invoke($null, [object[]]@($true, [int]3, [int]3, [int]4, [int]4, [int]0, [int]10, [single]500, [single]300, [single]::NaN, [single]300, $true, $true))
Assert-True ($hrOk -and $hrMoved -and $hrCamMoved -and $hrVisChanged -and $hrStaleTarget -and $hrFrameCap -and $hrStaleSession -and $hrNaN) "BoardHitTestEngine.ShouldReuseCachedHover 覆盖静态复用、指针/相机/可见数/会话/目标/周期/NaN 失效边界"

# 7) BoardOutlinePolicy 路线 B 状态门控（Eligible 不开轮廓）、原生让权与异步材质加载竞态收敛
$policyType = $asm.GetType("PveSelectEnhanceMod.BoardOutlinePolicy")
$stateEnum = $asm.GetType("PveSelectEnhanceMod.BoardTargetVisualState")
$actionEnum = $asm.GetType("PveSelectEnhanceMod.OutlineSyncAction")
$resolveState = $policyType.GetMethod("ResolveVisualState")
$shouldShowForState = $policyType.GetMethod("ShouldShowOutlineForState")
$shouldUpdateInFlight = $policyType.GetMethod("ShouldUpdateInFlightIntent")
$decideSync = $policyType.GetMethod("DecideSyncAction")
$decideAsync = $policyType.GetMethod("DecideAsyncCompletionAction")
$isBackdrop = $policyType.GetMethod("IsFullscreenNonInteractiveBackdrop")

$stNone = [Enum]::Parse($stateEnum, "None")
$stEligible = [Enum]::Parse($stateEnum, "Eligible")
$stSelected = [Enum]::Parse($stateEnum, "Selected")
$stHovered = [Enum]::Parse($stateEnum, "Hovered")
$stHoveredSel = [Enum]::Parse($stateEnum, "HoveredSelected")
$stUnavailHover = [Enum]::Parse($stateEnum, "UnavailableHovered")

$actNone = [Enum]::Parse($actionEnum, "None")
$actApply = [Enum]::Parse($actionEnum, "ApplyState")
$actClear = [Enum]::Parse($actionEnum, "ClearOutline")
$actRelease = [Enum]::Parse($actionEnum, "ReleaseOwnershipOnly")

$vsOk = ($resolveState.Invoke($null, @($false, $false)) -eq $stEligible) `
    -and ($resolveState.Invoke($null, @($true, $false)) -eq $stHovered) `
    -and ($resolveState.Invoke($null, @($false, $true)) -eq $stSelected) `
    -and ($resolveState.Invoke($null, @($true, $true)) -eq $stHoveredSel)

$showStateOk = (-not $shouldShowForState.Invoke($null, @($stNone))) `
    -and (-not $shouldShowForState.Invoke($null, @($stEligible))) `
    -and $shouldShowForState.Invoke($null, @($stSelected)) `
    -and $shouldShowForState.Invoke($null, @($stHovered)) `
    -and $shouldShowForState.Invoke($null, @($stHoveredSel)) `
    -and $shouldShowForState.Invoke($null, @($stUnavailHover))

$syncEligibleNoop = $decideSync.Invoke($null, @($true, $false, $false, $false, $stNone, $stEligible)) -eq $actNone
$syncEligibleClearOwned = $decideSync.Invoke($null, @($true, $false, $true, $false, $stHovered, $stEligible)) -eq $actClear
$syncApplyHover = $decideSync.Invoke($null, @($true, $false, $false, $false, $stNone, $stHovered)) -eq $actApply
$syncApplySelected = $decideSync.Invoke($null, @($true, $false, $false, $false, $stNone, $stSelected)) -eq $actApply
$syncApplyUnavail = $decideSync.Invoke($null, @($true, $false, $false, $false, $stNone, $stUnavailHover)) -eq $actApply
$syncNoop = $decideSync.Invoke($null, @($true, $false, $true, $false, $stHovered, $stHovered)) -eq $actNone
$syncInFlightSuppress = $decideSync.Invoke($null, @($true, $false, $true, $true, $stNone, $stHovered)) -eq $actNone
$syncInFlightHoverSuppress = $decideSync.Invoke($null, @($true, $false, $true, $true, $stNone, $stUnavailHover)) -eq $actNone
$syncNativeHandoff = $decideSync.Invoke($null, @($true, $true, $true, $false, $stSelected, $stHovered)) -eq $actRelease
$syncNativeHandoffInFlight = $decideSync.Invoke($null, @($true, $true, $true, $true, $stNone, $stUnavailHover)) -eq $actRelease
$syncHideClear = $decideSync.Invoke($null, @($false, $false, $true, $false, $stSelected, $stSelected)) -eq $actClear
$syncHideClearInFlight = $decideSync.Invoke($null, @($false, $false, $true, $true, $stNone, $stHovered)) -eq $actClear
$syncHideUnowned = $decideSync.Invoke($null, @($false, $false, $false, $false, $stNone, $stNone)) -eq $actNone

$asyncStaleSession = $decideAsync.Invoke($null, @([int]1, [int]2, $true, $false, $true, $stHovered, [int]1, [int]1)) -eq $actClear
$asyncHidden = $decideAsync.Invoke($null, @([int]2, [int]2, $false, $false, $true, $stHovered, [int]1, [int]1)) -eq $actClear
$asyncDroppedToEligible = $decideAsync.Invoke($null, @([int]2, [int]2, $true, $false, $true, $stEligible, [int]1, [int]2)) -eq $actClear
$asyncUnavailLeft = $decideAsync.Invoke($null, @([int]2, [int]2, $true, $false, $false, $stNone, [int]1, [int]2)) -eq $actClear
$asyncNativeTookOver = $decideAsync.Invoke($null, @([int]2, [int]2, $true, $true, $true, $stUnavailHover, [int]1, [int]1)) -eq $actRelease
$asyncStateChanged = $decideAsync.Invoke($null, @([int]2, [int]2, $true, $false, $true, $stHoveredSel, [int]1, [int]2)) -eq $actApply
$asyncFreshOk = $decideAsync.Invoke($null, @([int]2, [int]2, $true, $false, $true, $stUnavailHover, [int]1, [int]1)) -eq $actNone

$bdFullOk = $isBackdrop.Invoke($null, @($true, $true, $false, [single]1920, [single]1080, [single]1920, [single]1080))
$bdBarBlocked = -not $isBackdrop.Invoke($null, @($true, $true, $false, [single]1600, [single]220, [single]1920, [single]1080))
$bdBtnBlocked = -not $isBackdrop.Invoke($null, @($true, $true, $true, [single]1920, [single]1080, [single]1920, [single]1080))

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

$inFlightReclaim = $shouldUpdateInFlight.Invoke($null, @($true, $true, $false, $false, $stNone, $stUnavailHover))
$inFlightStateChange = $shouldUpdateInFlight.Invoke($null, @($true, $true, $false, $true, $stHovered, $stHoveredSel))
$inFlightSameNoop = -not $shouldUpdateInFlight.Invoke($null, @($true, $true, $false, $true, $stUnavailHover, $stUnavailHover))
$inFlightEligibleSkip = -not $shouldUpdateInFlight.Invoke($null, @($true, $true, $false, $false, $stNone, $stEligible))
$inFlightNativeSkip = -not $shouldUpdateInFlight.Invoke($null, @($true, $true, $true, $false, $stNone, $stUnavailHover))
$inFlightNotLoadingSkip = -not $shouldUpdateInFlight.Invoke($null, @($false, $true, $false, $false, $stNone, $stUnavailHover))
# 完整 A->B->A 在途状态转移：恢复所有权并递增 opVersion 后，异步回调落地应 ApplyState 而非 ClearOutline
$asyncReclaimedApply = $decideAsync.Invoke($null, @([int]2, [int]2, $true, $false, $true, $stUnavailHover, [int]1, [int]3)) -eq $actApply

Assert-True ($vsOk -and $showStateOk -and $inFlightReclaim -and $inFlightStateChange -and $inFlightSameNoop -and $inFlightEligibleSkip -and $inFlightNativeSkip -and $inFlightNotLoadingSkip -and $asyncReclaimedApply -and $syncEligibleNoop -and $syncEligibleClearOwned -and $syncApplyHover -and $syncApplySelected -and $syncApplyUnavail -and $syncNoop -and $syncInFlightSuppress -and $syncInFlightHoverSuppress -and $syncNativeHandoff -and $syncNativeHandoffInFlight -and $syncHideClear -and $syncHideClearInFlight -and $syncHideUnowned -and $asyncStaleSession -and $asyncHidden -and $asyncDroppedToEligible -and $asyncUnavailLeft -and $asyncNativeTookOver -and $asyncStateChanged -and $asyncFreshOk -and $bdFullOk -and $bdBarBlocked -and $bdBtnBlocked -and $clickHiddenSelectedAuto -and $clickHiddenUnselectedAuto -and $clickHiddenSelectedNoAuto -and $clickVisibleSelectedAuto -and $restoreHiddenSelected -and $restoreHiddenUnselected -and $restoreVisibleSelected -and $restoreHiddenNoAuto -and $defOk -and $defNoPending -and $defStaleVer -and $defInactive -and $defUnfocused -and $defMarkActive -and $defMarkConsumed) "BoardOutlinePolicy 路线 B 状态门控（Eligible 不开轮廓）、A->B->A 在途恢复、不可选怪异步防残留、原生让权与延迟点击会话门控"

# 7b) 相机视口外轮廓裁剪滞回状态机（Enter/Exit 空间死区 + 离屏宽限帧 + 相机背面 + NaN 保护）
$updateViewport = $hitType.GetMethod("UpdateViewportOutlineState")

# 未开启态在 EnterMargin(90) 外不激活，进入 EnterMargin 内即提前开启
$vpArgs = [object[]]@($false, [int]0, $true, [single]-200, [single]100, [single]-120, [single]200, [single]1920, [single]1080, [single]90, [single]220, [int]3)
$vpOut0 = $updateViewport.Invoke($null, $vpArgs)
$vpArgs = [object[]]@($false, [int]0, $true, [single]-150, [single]100, [single]-80, [single]200, [single]1920, [single]1080, [single]90, [single]220, [int]3)
$vpEnter = $updateViewport.Invoke($null, $vpArgs)

# 已开启态退回到 (-90, -220) 死区仍保活且离屏计数归零，防止边缘微抖
$vpArgs = [object[]]@($true, [int]2, $true, [single]-240, [single]100, [single]-180, [single]200, [single]1920, [single]1080, [single]90, [single]220, [int]3)
$vpDeadzone = $updateViewport.Invoke($null, $vpArgs)
$vpDeadzoneCnt = [int]$vpArgs[1]

# 彻底超出 ExitMargin(-220) 后需连续 graceFrames(3) 帧才关闭；中途回屏立刻清零
$vpArgs = [object[]]@($true, [int]0, $true, [single]-350, [single]100, [single]-260, [single]200, [single]1920, [single]1080, [single]90, [single]220, [int]3)
$vpGrace1 = $updateViewport.Invoke($null, $vpArgs); $vpCnt1 = [int]$vpArgs[1]
$vpArgs = [object[]]@($true, $vpCnt1, $true, [single]-350, [single]100, [single]-260, [single]200, [single]1920, [single]1080, [single]90, [single]220, [int]3)
$vpGrace2 = $updateViewport.Invoke($null, $vpArgs); $vpCnt2 = [int]$vpArgs[1]
$vpArgs = [object[]]@($true, $vpCnt2, $true, [single]-350, [single]100, [single]-260, [single]200, [single]1920, [single]1080, [single]90, [single]220, [int]3)
$vpGrace3 = $updateViewport.Invoke($null, $vpArgs); $vpCnt3 = [int]$vpArgs[1]

# 相机背面 (anyInFront=false) 与 NaN 同样按宽限关闭且不可开启
$vpArgs = [object[]]@($false, [int]0, $false, [single]100, [single]100, [single]200, [single]200, [single]1920, [single]1080, [single]90, [single]220, [int]2)
$vpBehindOff = -not $updateViewport.Invoke($null, $vpArgs)
$vpArgs = [object[]]@($true, [int]1, $false, [single]100, [single]100, [single]200, [single]200, [single]1920, [single]1080, [single]90, [single]220, [int]2)
$vpBehindClose = -not $updateViewport.Invoke($null, $vpArgs)
$vpArgs = [object[]]@($false, [int]0, $true, [single]::NaN, [single]100, [single]200, [single]200, [single]1920, [single]1080, [single]90, [single]220, [int]2)
$vpNanOff = -not $updateViewport.Invoke($null, $vpArgs)

Assert-True ((-not $vpOut0) -and $vpEnter -and $vpDeadzone -and ($vpDeadzoneCnt -eq 0) -and $vpGrace1 -and ($vpCnt1 -eq 1) -and $vpGrace2 -and ($vpCnt2 -eq 2) -and (-not $vpGrace3) -and ($vpCnt3 -eq 0) -and $vpBehindOff -and $vpBehindClose -and $vpNanOff) "BoardHitTestEngine.UpdateViewportOutlineState 覆盖进出双滞回死区、离屏宽限帧、相机背面与 NaN 边界"

# 7c) 静帧 8 角点投影节流复用边界
$reuseProj = $hitType.GetMethod("ShouldReuseCachedProjection")
$prOk = $reuseProj.Invoke($null, @($true, [int]5, [int]12, $true, $true, $true, $false))
$prNoCache = -not $reuseProj.Invoke($null, @($false, [int]0, [int]12, $true, $true, $true, $false))
$prCamMoved = -not $reuseProj.Invoke($null, @($true, [int]1, [int]12, $false, $true, $true, $false))
$prRootResized = -not $reuseProj.Invoke($null, @($true, [int]1, [int]12, $true, $false, $true, $false))
$prTargetMoved = -not $reuseProj.Invoke($null, @($true, [int]1, [int]12, $true, $true, $false, $false))
$prForceClick = -not $reuseProj.Invoke($null, @($true, [int]1, [int]12, $true, $true, $true, $true))
$prCapHit = -not $reuseProj.Invoke($null, @($true, [int]12, [int]12, $true, $true, $true, $false))
Assert-True ($prOk -and $prNoCache -and $prCamMoved -and $prRootResized -and $prTargetMoved -and $prForceClick -and $prCapHit) "BoardHitTestEngine.ShouldReuseCachedProjection 覆盖静帧复用、相机/屏幕/目标移动、周期刷新与点击强刷"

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

# 13) 刷怪前 SeedSpawnOrder 再 RegisterSpawn + GetSpawnOrderHint 只读复用
$tSeq = [Activator]::CreateInstance($trackerType)
$existingSeed = [Activator]::CreateInstance($longListType)
$existingSeed.Add([long]2001)
$existingSeed.Add([long]2002)
$trackerType.GetMethod("SeedSpawnOrder").Invoke($tSeq, [object[]]@(,$existingSeed))
$regSpawn.Invoke($tSeq, @([long]2003))
$hint2001 = $trackerType.GetMethod("GetSpawnOrderHint").Invoke($tSeq, @([long]2001))
$hint2003 = $trackerType.GetMethod("GetSpawnOrderHint").Invoke($tSeq, @([long]2003))
$hintUnknown = $trackerType.GetMethod("GetSpawnOrderHint").Invoke($tSeq, @([long]999999))
$seqEntries = [Activator]::CreateInstance($entryListType)
$seqEntries.Add((New-OrderEntry 0 2003 $true 10 3))
$seqEntries.Add((New-OrderEntry 1 2002 $true 10 2))
$seqEntries.Add((New-OrderEntry 2 2001 $true 10 1))
$seqArgs = [object[]]@($seqEntries, $null)
$seqChanged = $trackerType.GetMethod("ComputeSortedPermutation").Invoke($tSeq, $seqArgs)
$seqPerm = [int[]]$seqArgs[1]
$seqOrderedIds = @($seqPerm | ForEach-Object { $seqEntries[$_].EntityId })
Assert-True ($seqChanged -and (($seqOrderedIds -join ",") -eq "2001,2002,2003") -and ($hint2001 -eq 1) -and ($hint2003 -eq 3) -and ($hintUnknown -eq [int]::MaxValue)) "MonsterOrderTracker：刷怪前先 Seed 既有老怪再 RegisterSpawn 新怪不反转同权重次序，且 GetSpawnOrderHint 返回准确序号"

# 14) GroupConfig 跨版本升级兼容：清洗 v1.1.1 废弃旧折叠键，补齐 enableMonsterFilter=true 且保留既有用户设置
$groupCfgType = $asm.GetType("PveSelectEnhanceMod.GroupConfig")
$tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) ("pve_select_cfg_migration_" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tmpDir | Out-Null
$tmpCfgPath = Join-Path $tmpDir "config.json"
try {
    $legacyJson = @'
{
  "enabled": true,
  "enableBoardClickSelect": true,
  "boardSelectOnlyWhenHidden": true,
  "enableMonsterTileOrder": false,
  "enableMonsterGrouping": false,
  "monsterCountThreshold": 5,
  "categoryNameStrokeColorHex": "#BE185D",
  "categoryNameColorHex": ""
}
'@
    [System.IO.File]::WriteAllText($tmpCfgPath, $legacyJson, [System.Text.UTF8Encoding]::new($false))
    $mc = [CesiumLoader.SDK.Configuration.ModConfig]::ForModId("PveSelectEnhanceMod_MigrationTest", $tmpDir)
    [void]$groupCfgType.GetMethod("PopulateDefaults").Invoke($null, [object[]]@($mc))
    [void]$mc.SaveIfDirty()
    $loadedCfg = [Activator]::CreateInstance($groupCfgType)
    [void]$groupCfgType.GetMethod("LoadFrom").Invoke($loadedCfg, [object[]]@($mc))
    $savedJson = (Get-Content -LiteralPath $tmpCfgPath -Raw -Encoding UTF8) | ConvertFrom-Json

    $topKeys = @($savedJson.PSObject.Properties | ForEach-Object { $_.Name })
    $deprecatedRemoved = (-not $mc.Has("enableMonsterGrouping")) `
        -and (-not $mc.Has("monsterCountThreshold")) `
        -and (-not $mc.Has("categoryNameStrokeColorHex")) `
        -and (-not $mc.Has("categoryNameColorHex")) `
        -and ($topKeys -notcontains "enableMonsterGrouping") `
        -and ($topKeys -notcontains "monsterCountThreshold") `
        -and ($topKeys -notcontains "categoryNameStrokeColorHex") `
        -and ($topKeys -notcontains "categoryNameColorHex")
    $preservedAndAdded = $loadedCfg.Enabled `
        -and $loadedCfg.EnableBoardClickSelect `
        -and $loadedCfg.BoardSelectOnlyWhenHidden `
        -and (-not $loadedCfg.EnableMonsterTileOrder) `
        -and $loadedCfg.EnableMonsterFilter `
        -and ($savedJson.boardSelectOnlyWhenHidden -eq $true) `
        -and ($savedJson.enableMonsterTileOrder -eq $false) `
        -and ($savedJson.enableMonsterFilter -eq $true)
    Assert-True ($deprecatedRemoved -and $preservedAndAdded) "GroupConfig 升级兼容：自动清洗 4 个旧折叠键并落盘，同时补齐 enableMonsterFilter 且保留既有用户开关"
} finally {
    [CesiumLoader.SDK.Configuration.ModConfig]::ClearCache()
    Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
}

# 15) 回归守卫：MonsterTileOrderController 优先使用零残留 DOTween.IsTweening 判移动态，严禁重新绑定会残留非空的 nextStandLand
$tileCtrlType = $asm.GetType("PveSelectEnhanceMod.MonsterTileOrderController")
$staticFields = @($tileCtrlType.GetFields([System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Static) | ForEach-Object { $_.Name })
Assert-True (($staticFields -contains "MethodDotweenIsTweening") -and ($staticFields -contains "FieldMovePathQueue") -and ($staticFields -notcontains "FieldMoveNextStandLand")) "MonsterTileOrderController：使用零残留 DOTween.IsTweening（带 pathQueue 降级兜底），禁止重新引入残留字段 nextStandLand"
