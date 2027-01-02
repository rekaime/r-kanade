# DyingMessageMod 关键纯逻辑回归用例（由 scripts/test-logic.ps1 自动加载）

$engineType = $asm.GetType("DyingMessageMod.LethalSimulationEngine")
$snapshotType = $asm.GetType("DyingMessageMod.MatchRiskSnapshot")
$optionsType = $asm.GetType("DyingMessageMod.EvaluationOptions")
$buffType = $asm.GetType("DyingMessageMod.BuffInstanceSnapshot")
$cardType = $asm.GetType("DyingMessageMod.HandCardSnapshot")
$mateType = $asm.GetType("DyingMessageMod.TeammateUnitSnapshot")
$policyType = $asm.GetType("DyingMessageMod.TeammateOutlinePolicy")
$actionEnum = $asm.GetType("DyingMessageMod.OutlineSyncAction")
$severityEnum = $asm.GetType("DyingMessageMod.AlertSeverity")

$evalMethod = $engineType.GetMethod("Evaluate", [Type[]]@($snapshotType, $optionsType))

function New-EvalOptions {
    param(
        [bool]$LethalRed = $true,
        [bool]$DamageWarning = $true,
        [bool]$Card = $true,
        [bool]$Mate = $true,
        [bool]$Skill = $true,
        [bool]$TrapLand = $true,
        [bool]$Buff = $true,
        [bool]$MateMyTurn = $true,
        [bool]$TrapLandMyTurn = $true,
        [bool]$CardUsable = $true
    )
    $opt = [Activator]::CreateInstance($optionsType)
    $opt.EnableLethalRed = $LethalRed
    $opt.EnableDamageWarning = $DamageWarning
    $opt.EnableCardRed = $Card
    $opt.EnableTeammateRed = $Mate
    $opt.EnableSkillRed = $Skill
    $opt.EnableTrapLandRed = $TrapLand
    $opt.EnableBuffAlert = $Buff
    $opt.TeammateRedOnlyOnMyTurn = $MateMyTurn
    $opt.TrapLandRedOnlyOnMyTurn = $TrapLandMyTurn
    $opt.HandCardOnlyWhenUsable = $CardUsable
    return $opt
}

function New-Snapshot {
    param(
        [int]$Hp = 5,
        [int]$MaxHp = 10,
        [bool]$LockHp = $false,
        [int]$Mark = 0,
        [int]$Energy = 0,
        [int]$ActiveSkillId = 0,
        [bool]$ActiveSkillUsable = $false,
        [bool]$IsMyTurn = $true,
        [bool]$SherryHanna = $false
    )
    $s = [Activator]::CreateInstance($snapshotType)
    $s.SelfPlayerId = [long]1001
    $s.SelfHeroId = 101
    $s.SelfHp = $Hp
    $s.SelfMaxHp = $MaxHp
    $s.SelfIsLockHp = $LockHp
    $s.SelfMarkCount = $Mark
    $s.SelfEnergyNum = $Energy
    $s.SelfActiveSkillId = $ActiveSkillId
    $s.SelfActiveSkillUsable = $ActiveSkillUsable
    $s.IsMyTurn = $IsMyTurn
    $s.SherryHannaProtectionActive = $SherryHanna
    return $s
}

function Add-Card($snap, [int]$guid, [int]$cardId, [bool]$isEffect, [bool]$isUsable = $true) {
    $snap.HandCards.Add([Activator]::CreateInstance($cardType, @($guid, $cardId, $isEffect, $isUsable)))
}

function Add-Buff($snap, [int]$buffId, [int]$progress = 1, [int]$delayRound = 0) {
    $snap.SelfBuffs.Add([Activator]::CreateInstance($buffType, @($buffId, $progress, $delayRound)))
}

function Add-BuffFull($snap, [int]$buffId, [int]$progress = 1, [int]$delayRound = 0, [int]$keepRound = 0, [long]$uid = 0) {
    $snap.SelfBuffs.Add([Activator]::CreateInstance($buffType, @($buffId, $progress, $delayRound, $keepRound, $uid)))
}

function Add-Mate($snap, [long]$playerId, [int]$heroId = 102, [bool]$alive = $true) {
    $snap.Teammates.Add([Activator]::CreateInstance($mateType, @($playerId, $heroId, $alive)))
}

$defaultOpt = New-EvalOptions

# =====================================================================
# 基准场景 1：1 血 + 暴雨(60007)【使用效果牌 -1 血】→ 全部可用效果牌变红，战斗牌不变红
# =====================================================================
$s1 = New-Snapshot -Hp 1 -MaxHp 10
[void]$s1.ActiveMutatorIds.Add(60007)
Add-Card $s1 1 20002 $true  $true   # 巧克力蛋糕（效果牌，日志实证暴雨/御守先扣血）
Add-Card $s1 2 20005 $true  $true   # 遥控骰子（效果牌）
Add-Card $s1 3 10001 $false $true   # 攻击(中)（战斗牌）
Add-Card $s1 4 20014 $true  $false  # 不可用效果牌（默认仅标红可用）
$r1 = $evalMethod.Invoke($null, @($s1, $defaultOpt))
Assert-True ($r1.LethalCardGuids.Contains(1) -and $r1.LethalCardGuids.Contains(2) -and (-not $r1.LethalCardGuids.Contains(3)) -and (-not $r1.LethalCardGuids.Contains(4))) "基准1：1血+暴雨时全部可用效果牌泛红，战斗牌与不可用牌不泛红"

# 同时存在于 RoomTerms(60007) 与 Buff(6000701) 时去重，不误算成 -2 血（2 血应存活）
$s1Dedup = New-Snapshot -Hp 2 -MaxHp 10
[void]$s1Dedup.ActiveMutatorIds.Add(60007)
Add-Buff $s1Dedup 6000701 1
Add-Card $s1Dedup 1 20005 $true $true
$r1Dedup = $evalMethod.Invoke($null, @($s1Dedup, $defaultOpt))
Assert-True (-not $r1Dedup.LethalCardGuids.Contains(1)) "去重边界：暴雨同时出现在 RoomTerms 与 BuffContainer 时不重复扣血"

# =====================================================================
# 基准场景 2：1 血 + 抢断(60158)【经过队友 -1 血】→ 存活队友变红，阵亡队友不变红
# =====================================================================
$s2 = New-Snapshot -Hp 1 -MaxHp 10 -IsMyTurn $true
[void]$s2.ActiveMutatorIds.Add(60158)
Add-Mate $s2 2001 102 $true
Add-Mate $s2 2002 103 $false
$r2 = $evalMethod.Invoke($null, @($s2, $defaultOpt))
Assert-True ($r2.LethalTeammateIds.Contains([long]2001) -and (-not $r2.LethalTeammateIds.Contains([long]2002))) "基准2：1血+抢断时本机回合存活队友泛红，阵亡队友不泛红"

# 非本机回合时遵循 TeammateRedOnlyOnMyTurn 开关
$s2OtherTurn = New-Snapshot -Hp 1 -MaxHp 10 -IsMyTurn $false
[void]$s2OtherTurn.ActiveMutatorIds.Add(60158)
Add-Mate $s2OtherTurn 2001 102 $true
$r2Hidden = $evalMethod.Invoke($null, @($s2OtherTurn, (New-EvalOptions -MateMyTurn $true)))
$r2Shown = $evalMethod.Invoke($null, @($s2OtherTurn, (New-EvalOptions -MateMyTurn $false)))
Assert-True (($r2Hidden.LethalTeammateIds.Count -eq 0) -and $r2Shown.LethalTeammateIds.Contains([long]2001)) "队友泛红时机：支持仅本机回合显示或全对局持续显示"

# =====================================================================
# 基准场景 3：2 血 + 抢断(60158) + 狂暴(2000801)【受伤+1】→ 队友泛红（无狂暴则不红）
# =====================================================================
$s3NoBerserk = New-Snapshot -Hp 2 -MaxHp 10 -IsMyTurn $true
[void]$s3NoBerserk.ActiveMutatorIds.Add(60158)
Add-Mate $s3NoBerserk 2001 102 $true
$r3No = $evalMethod.Invoke($null, @($s3NoBerserk, $defaultOpt))

$s3Berserk = New-Snapshot -Hp 2 -MaxHp 10 -IsMyTurn $true
[void]$s3Berserk.ActiveMutatorIds.Add(60158)
Add-Buff $s3Berserk 2000801 1
Add-Mate $s3Berserk 2001 102 $true
$r3Yes = $evalMethod.Invoke($null, @($s3Berserk, $defaultOpt))
Assert-True ((-not $r3No.LethalTeammateIds.Contains([long]2001)) -and $r3Yes.LethalTeammateIds.Contains([long]2001)) "基准3：2血+抢断无狂暴不红，叠加狂暴(+1伤)后队友泛红"

# =====================================================================
# 基准场景 4：正常对局 王之力(21004, 4伤) 与减伤边界
# =====================================================================
$s4Raw = New-Snapshot -Hp 4 -MaxHp 10
Add-Card $s4Raw 10 21004 $true $true
$r4Raw = $evalMethod.Invoke($null, @($s4Raw, $defaultOpt))

$s4Reduced = New-Snapshot -Hp 4 -MaxHp 10
Add-Card $s4Reduced 10 21004 $true $true
Add-Buff $s4Reduced 5008202 1  # 磨刀石：受到伤害 -1 → 4-1=3 < 4
$r4Reduced = $evalMethod.Invoke($null, @($s4Reduced, $defaultOpt))

$s4StillDead = New-Snapshot -Hp 3 -MaxHp 10
Add-Card $s4StillDead 10 21004 $true $true
Add-Buff $s4StillDead 5008202 1  # 4-1=3 >= 3 仍致死
$r4StillDead = $evalMethod.Invoke($null, @($s4StillDead, $defaultOpt))
Assert-True ($r4Raw.LethalCardGuids.Contains(10) -and (-not $r4Reduced.LethalCardGuids.Contains(10)) -and $r4StillDead.LethalCardGuids.Contains(10)) "基准4：4血王之力无减伤变红、有-1减伤不变红、3血有-1减伤仍变红"

# =====================================================================
# 进阶边界 5：以毒攻毒(20006, 2伤) 同样吃狂暴(+1) 与减伤(-1)
# =====================================================================
$s5Berserk = New-Snapshot -Hp 3 -MaxHp 10
Add-Card $s5Berserk 20 20006 $true $true
Add-Buff $s5Berserk 2000801 1  # 2+1=3 >= 3 致死
$r5Berserk = $evalMethod.Invoke($null, @($s5Berserk, $defaultOpt))

$s5Reduced = New-Snapshot -Hp 2 -MaxHp 10
Add-Card $s5Reduced 20 20006 $true $true
Add-Buff $s5Reduced 5007002 1  # 大铜锣 -1 → 2-1=1 < 2 存活
$r5Reduced = $evalMethod.Invoke($null, @($s5Reduced, $defaultOpt))
Assert-True ($r5Berserk.LethalCardGuids.Contains(20) -and (-not $r5Reduced.LethalCardGuids.Contains(20))) "进阶5：以毒攻毒按用户确认同样吃狂暴与减伤"

# =====================================================================
# 进阶边界 6：减伤可将 1 伤减至 0（1 血存活）
# =====================================================================
$s6 = New-Snapshot -Hp 1 -MaxHp 10
[void]$s6.ActiveMutatorIds.Add(60007)
Add-Buff $s6 5007502 1  # 自适应核心 -1 → 1-1=0 存活
Add-Card $s6 30 20005 $true $true
$r6 = $evalMethod.Invoke($null, @($s6, $defaultOpt))
Assert-True (-not $r6.LethalCardGuids.Contains(30)) "进阶6：1血+暴雨叠加-1减伤可将伤害减至0并存活，不误报红"

# =====================================================================
# 进阶边界 7：多段伤害按先后序结算 + 一次性护盾消耗（惊涛御守骗盾 → 王之力致死！）
# =====================================================================
$s7 = New-Snapshot -Hp 4 -MaxHp 10
[void]$s7.SelfRelicIds.Add(50056)    # 惊涛御守（BeforeAction: 1 伤）
Add-Buff $s7 1071102 1               # 鼠鼠护盾 -3（一次性，ConsumeOnHit=True）
Add-Card $s7 40 21004 $true $true    # 王之力（OnAction: 4 伤）
# 第一段惊涛御守 1 伤吃掉一次性 -3 护盾（变为 0 伤，护盾消失）；第二段王之力 4 伤无盾直吃 → 4 >= 4 必死！
$r7 = $evalMethod.Invoke($null, @($s7, $defaultOpt))

$s7NoAmulet = New-Snapshot -Hp 4 -MaxHp 10
Add-Buff $s7NoAmulet 1071102 1       # 仅王之力：4 - 3 = 1 < 4 存活！
Add-Card $s7NoAmulet 40 21004 $true $true
$r7NoAmulet = $evalMethod.Invoke($null, @($s7NoAmulet, $defaultOpt))
Assert-True ($r7.LethalCardGuids.Contains(40) -and (-not $r7NoAmulet.LethalCardGuids.Contains(40))) "进阶7：多段先后结算正确模拟惊涛御守先消耗一次性护盾导致王之力致死"

# =====================================================================
# 进阶边界 8：叠层减伤（逆鳞每层 -2）、锁血、无敌、坚固封顶、安全气囊充能边界
# =====================================================================
$s8Scale = New-Snapshot -Hp 1 -MaxHp 10
Add-Card $s8Scale 50 21004 $true $true  # 王之力 4 伤
Add-Buff $s8Scale 5006001 2             # 2 层逆鳞 (-4) → 0 伤，1 血存活
$r8Scale = $evalMethod.Invoke($null, @($s8Scale, $defaultOpt))

$s8Lock = New-Snapshot -Hp 1 -MaxHp 10 -LockHp $true
Add-Card $s8Lock 50 21004 $true $true
$r8Lock = $evalMethod.Invoke($null, @($s8Lock, $defaultOpt))

$s8Sturdy = New-Snapshot -Hp 2 -MaxHp 10
Add-Card $s8Sturdy 50 21004 $true $true
Add-Buff $s8Sturdy 20002 1              # 坚固单次最多 1 伤 → 2 血存活
$r8Sturdy = $evalMethod.Invoke($null, @($s8Sturdy, $defaultOpt))

$s8AirbagExceed = New-Snapshot -Hp 3 -MaxHp 10 -Energy 6
[void]$s8AirbagExceed.SelfRelicIds.Add(50086)  # 4 > 3 致命伤触发安全气囊归 0（不亮红不亮橙）
Add-Card $s8AirbagExceed 50 21004 $true $true
$r8AirbagExceed = $evalMethod.Invoke($null, @($s8AirbagExceed, $defaultOpt))

$s8AirbagExact = New-Snapshot -Hp 4 -MaxHp 10 -Energy 6
[void]$s8AirbagExact.SelfRelicIds.Add(50086)   # 4 == 4 致命伤同样触发安全气囊归 0（不亮红不亮橙）
Add-Card $s8AirbagExact 50 21004 $true $true
$r8AirbagExact = $evalMethod.Invoke($null, @($s8AirbagExact, $defaultOpt))

$s8AirbagLowEnergy = New-Snapshot -Hp 4 -MaxHp 10 -Energy 5
[void]$s8AirbagLowEnergy.SelfRelicIds.Add(50086) # 4 == 4 但充能仅 5 < 6，无法触发气囊 → 致死亮红
Add-Card $s8AirbagLowEnergy 50 21004 $true $true
$r8AirbagLowEnergy = $evalMethod.Invoke($null, @($s8AirbagLowEnergy, $defaultOpt))

$s8AirbagNonLethal = New-Snapshot -Hp 5 -MaxHp 10 -Energy 6
[void]$s8AirbagNonLethal.SelfRelicIds.Add(50086) # 4 < 5 非致命伤不触发安全气囊，实扣 4 血 → 不亮红但亮橙
Add-Card $s8AirbagNonLethal 50 21004 $true $true
$r8AirbagNonLethal = $evalMethod.Invoke($null, @($s8AirbagNonLethal, $defaultOpt))

Assert-True ((-not $r8Scale.LethalCardGuids.Contains(50)) `
    -and (-not $r8Lock.LethalCardGuids.Contains(50)) `
    -and (-not $r8Sturdy.LethalCardGuids.Contains(50)) `
    -and (-not $r8AirbagExceed.LethalCardGuids.Contains(50)) -and (-not $r8AirbagExceed.WarningCardGuids.Contains(50)) `
    -and (-not $r8AirbagExact.LethalCardGuids.Contains(50)) -and (-not $r8AirbagExact.WarningCardGuids.Contains(50)) `
    -and $r8AirbagLowEnergy.LethalCardGuids.Contains(50) `
    -and (-not $r8AirbagNonLethal.LethalCardGuids.Contains(50)) -and $r8AirbagNonLethal.WarningCardGuids.Contains(50)) "进阶8：叠层减伤、锁血、坚固封顶与安全气囊(>=HP致命免伤/充能不足仍致死/<HP非致命不触发亮橙)边界正确"

# =====================================================================
# 进阶边界 9：主动技能「嘬你一口」(10601) 半血条件 + 隐藏被动「有好有坏」(11011) + DelayRound 过滤
# =====================================================================
$s9SkillDead = New-Snapshot -Hp 3 -MaxHp 4 -ActiveSkillId 10601 -ActiveSkillUsable $true
[void]$s9SkillDead.SelfPassiveSkillIds.Add(11011) # 有好有坏 +1 伤 → 3+1=4 >= 3 必死（且 3 > 2 满足 >50%）
$r9SkillDead = $evalMethod.Invoke($null, @($s9SkillDead, $defaultOpt))

$s9SkillHalf = New-Snapshot -Hp 2 -MaxHp 4 -ActiveSkillId 10601 -ActiveSkillUsable $true
[void]$s9SkillHalf.SelfPassiveSkillIds.Add(11011) # 2 == 50% 不触发扣血
$r9SkillHalf = $evalMethod.Invoke($null, @($s9SkillHalf, $defaultOpt))

$s9Delayed = New-Snapshot -Hp 2 -MaxHp 10
[void]$s9Delayed.ActiveMutatorIds.Add(60158)
Add-Buff $s9Delayed 2000801 1 1  # DelayRound=1 尚未生效的狂暴不应计入
Add-Mate $s9Delayed 2001 102 $true
$r9Delayed = $evalMethod.Invoke($null, @($s9Delayed, $defaultOpt))

Assert-True ($r9SkillDead.IsActiveSkillLethal -and (-not $r9SkillHalf.IsActiveSkillLethal) -and (-not $r9Delayed.LethalTeammateIds.Contains([long]2001))) "进阶9：主动技能半血条件、有好有坏隐藏被动及 DelayRound 未生效 Buff 过滤正确"

# =====================================================================
# 进阶边界 10：TeammateOutlinePolicy 3D 轮廓所有权仲裁与异步竞态收敛（区分 Mark 让权 vs 外部弹窗先清后让）
# =====================================================================
$decideSync = $policyType.GetMethod("DecideSyncAction", [Type[]]@([bool], [bool], [bool], [bool], [bool], [bool]))
$decideAsync = $policyType.GetMethod("DecideAsyncCompletionAction", [Type[]]@([int], [int], [bool], [bool], [bool], [bool], [bool], [int], [int]))

$aNone = [Enum]::Parse($actionEnum, "None")
$aApply = [Enum]::Parse($actionEnum, "ApplyRed")
$aClear = [Enum]::Parse($actionEnum, "ClearOutline")
$aRelease = [Enum]::Parse($actionEnum, "ReleaseOwnershipOnly")

# DecideSyncAction(wantRed, nativeMarked, externalModalYield, modOwnsOutline, outlineLoadInFlight, redCurrentlyApplied)
$p1 = $decideSync.Invoke($null, @($true, $false, $false, $false, $false, $false)) -eq $aApply
$p2 = $decideSync.Invoke($null, @($true, $false, $false, $true, $false, $true)) -eq $aNone
$p3 = $decideSync.Invoke($null, @($true, $false, $false, $false, $true, $false)) -eq $aNone       # 异步加载在途不重发
$p4 = $decideSync.Invoke($null, @($true, $true, $false, $true, $false, $true)) -eq $aRelease      # 原生 Mark 悬停接管时仅让权不误关橙色
$p5 = $decideSync.Invoke($null, @($true, $false, $true, $true, $false, $true)) -eq $aClear        # 选怪窗/Mark全局模式开启但未悬停该队友时，先清红边防泄漏
$p6 = $decideSync.Invoke($null, @($false, $false, $false, $true, $false, $true)) -eq $aClear      # 不再致死时精确清除
# DecideAsyncCompletionAction(expectedSession, currentSession, presenterActive, nativeMarked, externalModalYield, modOwnsOutline, wantRed, expectedOp, currentOp)
$p7 = $decideAsync.Invoke($null, @([int]1, [int]2, $true, $false, $false, $true, $true, [int]1, [int]1)) -eq $aClear   # 跨会话落地清除
$p8 = $decideAsync.Invoke($null, @([int]1, [int]1, $true, $true, $false, $true, $true, [int]1, [int]1)) -eq $aRelease  # 落地时已被原生 Mark 接管
$p9 = $decideAsync.Invoke($null, @([int]1, [int]1, $true, $false, $true, $true, $true, [int]1, [int]1)) -eq $aClear    # 落地时处于外部选怪弹窗态，必须清除防止红边残留

Assert-True ($p1 -and $p2 -and $p3 -and $p4 -and $p5 -and $p6 -and $p7 -and $p8 -and $p9) "进阶10：TeammateOutlinePolicy 区分 Mark 橙色让权与外部弹窗清边，防红轮廓永久泄漏"

# =====================================================================
# 进阶边界 11：IsShowIconProgressZero=true 的叠层 Buff(Progress=0 视为 1 层) vs 灰烬(Progress=0 不计层)
# =====================================================================
$s11SnakeZero = New-Snapshot -Hp 2 -MaxHp 10
Add-Card $s11SnakeZero 60 20009 $true $true   # 自爆 3 伤
Add-Buff $s11SnakeZero 5006001 0              # 小蛇玩偶·逆鳞 Progress=0 仍生效 1 层(-2) → 3-2=1 < 2 存活
$r11SnakeZero = $evalMethod.Invoke($null, @($s11SnakeZero, $defaultOpt))

$s11AshZero = New-Snapshot -Hp 2 -MaxHp 10
Add-Card $s11AshZero 60 20006 $true $true     # 以毒攻毒 2 伤
Add-Buff $s11AshZero 10531201 0               # 灰烬 IsShowIconProgressZero=false，Progress=0 不计层 → 2 >= 2 致死
$r11AshZero = $evalMethod.Invoke($null, @($s11AshZero, $defaultOpt))

Assert-True ((-not $r11SnakeZero.LethalCardGuids.Contains(60)) -and $r11AshZero.LethalCardGuids.Contains(60)) "进阶11：Progress=0 对小蛇玩偶/逆鳞按 1 层减伤生效，对灰烬不计层"

# =====================================================================
# 进阶边界 12：多段伤害受击派生充能（安全气囊 5→6 充能救命）与受击派生减伤（磨刀石/小蛇玩偶）
# =====================================================================
$s12AirbagGain = New-Snapshot -Hp 4 -MaxHp 10 -Energy 5
[void]$s12AirbagGain.SelfRelicIds.Add(50056)  # 惊涛御守 BeforeAction: 1 伤 → HP 4->3，安全气囊受击充能 5->6
[void]$s12AirbagGain.SelfRelicIds.Add(50086)  # 安全气囊：第二段王之力 4 > 3 且充能=6 → 归 0 存活！
Add-Card $s12AirbagGain 70 21004 $true $true
$r12AirbagGain = $evalMethod.Invoke($null, @($s12AirbagGain, $defaultOpt))

$s12WhetstoneDerive = New-Snapshot -Hp 5 -MaxHp 8
[void]$s12WhetstoneDerive.SelfRelicIds.Add(50056)  # 惊涛御守 1 伤 → HP 5->4（正好 <=50% MaxHp=8 触发磨刀石 -1 伤）
[void]$s12WhetstoneDerive.SelfRelicIds.Add(50082)  # 磨刀石：第二段王之力 4-1=3 < 4 存活！
Add-Card $s12WhetstoneDerive 71 21004 $true $true
$r12WhetstoneDerive = $evalMethod.Invoke($null, @($s12WhetstoneDerive, $defaultOpt))

Assert-True ((-not $r12AirbagGain.LethalCardGuids.Contains(70)) -and (-not $r12WhetstoneDerive.LethalCardGuids.Contains(71))) "进阶12：多段伤害首段非致命伤正确派生安全气囊 +1 充能与磨刀石半血减伤，避免误报红"

# =====================================================================
# 进阶边界 13：RedGlowTextureMath SDF 三层叠影红框纹理（外沿归零 / 暗淡远晕 / 深色近影 / ~0.82 明确边界 outline / 克制内罩）
# =====================================================================
$glowMathType = $asm.GetType("DyingMessageMod.RedGlowTextureMath")
$genRgba = $glowMathType.GetMethod("GenerateRgba32Bytes", [Type[]]@([single], [single], [single]))
$defStroke = [single]$glowMathType.GetField("DefaultStrokeHalfWidth").GetValue($null)
$defFill   = [single]$glowMathType.GetField("DefaultInnerFillAlpha").GetValue($null)
$defGlow   = [single]$glowMathType.GetField("DefaultOuterGlowStrength").GetValue($null)
$pad       = [int]$glowMathType.GetField("OuterGlowPad").GetValue($null)
$rgba = $genRgba.Invoke($null, @($defStroke, $defFill, $defGlow))
$sz = 128

function Get-Alpha($buf, [int]$x, [int]$y) {
    return [int]$buf[($y * $sz + $x) * 4 + 3]
}
function Get-Red($buf, [int]$x, [int]$y) {
    return [int]$buf[($y * $sz + $x) * 4 + 0]
}
function Get-Green($buf, [int]$x, [int]$y) {
    return [int]$buf[($y * $sz + $x) * 4 + 1]
}

$aCornerOuter = Get-Alpha $rgba 0 0                 # 纹理最外角必须归 0，避免硬切方框
$aOuterEdge   = Get-Alpha $rgba 64 0                # 纹理最外边中点必须归 0
$aFarShadow   = Get-Alpha $rgba 64 ($pad - 10)      # 第3层：卡面外 10px 处为暗淡克制的外扩散 shadow
$rFarShadow   = Get-Red   $rgba 64 ($pad - 10)
$aNearShadow  = Get-Alpha $rgba 64 ($pad - 2)       # 第2层：紧贴外侧 2px 处为深色紧实 shadow
$rNearShadow  = Get-Red   $rgba 64 ($pad - 2)
$aRimBorder   = Get-Alpha $rgba 64 $pad             # 第1层：卡面边界 d≈0 处为 ~0.82 透明度明确 outline
$rRimBorder   = Get-Red   $rgba 64 $pad
$gRimBorder   = Get-Green $rgba 64 $pad
$aInnerCenter = Get-Alpha $rgba 64 64               # 内层：卡面正中克制红色半透明罩 (~0.22 * 255 ≈ 56)

$glowOk = ($rgba.Length -eq ($sz * $sz * 4)) `
    -and ($aCornerOuter -eq 0) `
    -and ($aOuterEdge -eq 0) `
    -and ($aFarShadow -ge 15) -and ($aFarShadow -le 55) -and ($rFarShadow -lt $rNearShadow) `
    -and ($aNearShadow -gt $aFarShadow) -and ($aNearShadow -lt $aRimBorder) -and ($rNearShadow -lt $rRimBorder) `
    -and ($aRimBorder -ge 200) -and ($aRimBorder -le 235) -and ($rRimBorder -ge 245) -and ($gRimBorder -le 80) `
    -and ($aInnerCenter -ge 45) -and ($aInnerCenter -le 68)
Assert-True $glowOk "进阶13：RedGlowTextureMath 三层叠影纹理外沿归0、远暗近深不光污染、~0.82 明确边界 outline、内罩克制"

# =====================================================================
# v1.1 P0 关键边界 14~18：动态地格陷阱（排除原生地块）+ 阵营/免疫/多段 + 圆形 SDF 红圈纹理
# =====================================================================
$trapType = $asm.GetType("DyingMessageMod.LandTrapInstanceSnapshot")
function Add-LandTrap($snap, [long]$uid, [int]$landId, [int]$summonId, [int]$buffId, [int]$delay = 0, [bool]$enemy = $false) {
    $t = [Activator]::CreateInstance($trapType, @([long]$uid, [int]$landId, [int]$summonId, [int]$buffId, [int]$delay, [bool]$enemy))
    [void]$snap.LandTraps.Add($t)
}

# 边界 14：谜之物体(2005, 3伤)、爆破专家(2002, 3伤)、雷云(2401, 2伤)、毒雾(2400, 2伤)、通用陷阱(2004, 3伤) + 狂暴/磨刀石增减伤
$s14 = New-Snapshot -Hp 3 -MaxHp 10 -IsMyTurn $true
Add-LandTrap $s14 1001 11 2005 200501 0 $false   # 谜之物体 3 伤 -> 3血致死
Add-LandTrap $s14 1002 12 2002 200201 0 $false   # 爆破专家 3 伤 -> 3血致死
Add-LandTrap $s14 1003 13 2401 240101 0 $false   # 雷云 2 伤 -> 3血存活
Add-LandTrap $s14 1004 14 2400 240001 0 $false   # 毒雾 2 伤 -> 3血存活
Add-LandTrap $s14 1005 15 2004 200401 0 $false   # 通用陷阱 3 伤 -> 3血致死
$r14 = $evalMethod.Invoke($null, @($s14, $defaultOpt))

$s14Berserk = New-Snapshot -Hp 4 -MaxHp 10 -IsMyTurn $true
Add-Buff $s14Berserk 2000801 1 0                 # 狂暴 +1 伤 -> 谜之物体 3+1=4 致死
Add-LandTrap $s14Berserk 1006 21 2005 200501 0 $false
$r14Berserk = $evalMethod.Invoke($null, @($s14Berserk, $defaultOpt))

$s14Sub = New-Snapshot -Hp 3 -MaxHp 10 -IsMyTurn $true
Add-Buff $s14Sub 5008202 1 0                     # 磨刀石 -1 伤 -> 谜之物体 3-1=2 存活
Add-LandTrap $s14Sub 1007 22 2005 200501 0 $false
$r14Sub = $evalMethod.Invoke($null, @($s14Sub, $defaultOpt))

Assert-True ($r14.LethalLandIds.Contains(11) `
    -and $r14.LethalLandIds.Contains(12) `
    -and (-not $r14.LethalLandIds.Contains(13)) `
    -and (-not $r14.LethalLandIds.Contains(14)) `
    -and $r14.LethalLandIds.Contains(15) `
    -and $r14Berserk.LethalLandIds.Contains(21) `
    -and (-not $r14Sub.LethalLandIds.Contains(22))) "进阶14：谜之物体/爆破专家/雷云/毒雾/通用陷阱准确结算并吃狂暴与减伤"

# 边界 15：铁壁(1030101) / 飘浮(3050101) 陷阱免疫 + 仅本机回合门控（关闭后他人回合也亮）
$s15IronWall = New-Snapshot -Hp 1 -MaxHp 10 -IsMyTurn $true
Add-Buff $s15IronWall 1030101 1 0                # 铁壁免疫陷阱
Add-LandTrap $s15IronWall 2001 31 2005 200501 0 $false
$r15IronWall = $evalMethod.Invoke($null, @($s15IronWall, $defaultOpt))

$s15Float = New-Snapshot -Hp 1 -MaxHp 10 -IsMyTurn $true
Add-Buff $s15Float 3050101 1 0                   # 飘浮免疫陷阱
Add-LandTrap $s15Float 2002 32 2002 200201 0 $false
$r15Float = $evalMethod.Invoke($null, @($s15Float, $defaultOpt))

$s15OtherTurn = New-Snapshot -Hp 2 -MaxHp 10 -IsMyTurn $false
Add-LandTrap $s15OtherTurn 2003 33 2401 240101 0 $false
$r15OtherDefault = $evalMethod.Invoke($null, @($s15OtherTurn, $defaultOpt))
$optAlwaysTrap = New-EvalOptions -TrapLandMyTurn $false
$r15OtherAlways = $evalMethod.Invoke($null, @($s15OtherTurn, $optAlwaysTrap))

Assert-True ((-not $r15IronWall.LethalLandIds.Contains(31)) `
    -and (-not $r15Float.LethalLandIds.Contains(32)) `
    -and (-not $r15OtherDefault.LethalLandIds.Contains(33)) `
    -and $r15OtherAlways.LethalLandIds.Contains(33)) "进阶15：铁壁/飘浮免疫动态陷阱且 TrapLandRedOnlyOnMyTurn 回合门控生效"

# 边界 16：双生之影(11111)敌我阵营隔离 + DelayRound 延迟过滤 + UniqueId 去重（防同一陷阱重复扣血）
$s16 = New-Snapshot -Hp 1 -MaxHp 10 -IsMyTurn $true
Add-LandTrap $s16 3001 41 11111 1111103 0 $true  # 敌方影子 -> 1血致死
Add-LandTrap $s16 3002 42 11111 1111103 0 $false # 己方/队友影子 -> 不伤己方，绝不标红
Add-LandTrap $s16 3003 43 2005 200501 1 $false   # DelayRound=1 未生效 -> 不标红
$r16 = $evalMethod.Invoke($null, @($s16, $defaultOpt))

$s16Dup = New-Snapshot -Hp 4 -MaxHp 10 -IsMyTurn $true
Add-LandTrap $s16Dup 3099 44 2005 200501 0 $false
Add-LandTrap $s16Dup 3099 44 2005 200501 0 $false # 同 UniqueId 重复条目应去重，仅算 1 次 3 伤 -> 4血存活
$r16Dup = $evalMethod.Invoke($null, @($s16Dup, $defaultOpt))

Assert-True ($r16.LethalLandIds.Contains(41) `
    -and (-not $r16.LethalLandIds.Contains(42)) `
    -and (-not $r16.LethalLandIds.Contains(43)) `
    -and (-not $r16Dup.LethalLandIds.Contains(44))) "进阶16：双生之影敌我阵营隔离、DelayRound 过滤与同 UniqueId 去重正确"

# 边界 17：同格多陷阱多段结算（雷云2伤吃掉一次性鼠鼠护盾-3，次段谜之物体3伤击杀3血）+ 无动态陷阱时零原生格误报
$s17Stack = New-Snapshot -Hp 3 -MaxHp 10 -IsMyTurn $true
Add-Buff $s17Stack 1071102 1 0                   # 一次性鼠鼠护盾 -3
Add-LandTrap $s17Stack 4001 51 2401 240101 0 $false # 雷云 2 伤 -> 吃掉鼠鼠护盾 (0 伤)
Add-LandTrap $s17Stack 4002 51 2005 200501 0 $false # 谜之物体 3 伤 -> 无盾吃满 3 伤致死
$r17Stack = $evalMethod.Invoke($null, @($s17Stack, $defaultOpt))

$s17NoTraps = New-Snapshot -Hp 1 -MaxHp 10 -IsMyTurn $true
[void]$s17NoTraps.ActiveMutatorIds.Add(60003)    # 危机四伏（将恢复格转为天降横祸原生地块）：无动态陷阱时 LethalLandIds 必须为空
$r17NoTraps = $evalMethod.Invoke($null, @($s17NoTraps, $defaultOpt))

Assert-True ($r17Stack.LethalLandIds.Contains(51) -and ($r17NoTraps.LethalLandIds.Count -eq 0)) "进阶17：同格多陷阱多段骗盾结算正确且严格排除原生地块（天降横祸）"

# 边界 18：RadialGlowTextureMath 圆形 SDF 地格红圈 + 红色半透明罩纹理边界
$radialType = $asm.GetType("DyingMessageMod.RadialGlowTextureMath")
$genRadial = $radialType.GetMethod("GenerateRgba32Bytes", [Type[]]@([single], [single]))
$rFill = [single]$radialType.GetField("DefaultInnerFillAlpha").GetValue($null)
$rGlow = [single]$radialType.GetField("DefaultOuterGlowStrength").GetValue($null)
$radBuf = $genRadial.Invoke($null, @($rFill, $rGlow))

$raCorner   = Get-Alpha $radBuf 0 0              # 外角必须严格归 0
$raOuterMid = Get-Alpha $radBuf 64 0             # 纹理外沿必须严格归 0（防方形切边）
$raHalo     = Get-Alpha $radBuf 64 11            # 外荧光区 (r≈0.83) 应有柔和红晕
$raRing     = Get-Alpha $radBuf 64 20            # 外红圈中心 (r≈0.685) 应高亮度高饱和
$rrRing     = Get-Red   $radBuf 64 20
$raCenter   = Get-Alpha $radBuf 64 64            # 圆盘正中应为红色半透明层 (~0.30 * 255 ≈ 77)

$radialOk = ($radBuf.Length -eq ($sz * $sz * 4)) `
    -and ($raCorner -eq 0) `
    -and ($raOuterMid -eq 0) `
    -and ($raHalo -gt 25) -and ($raHalo -lt $raRing) `
    -and ($raRing -ge 225) -and ($rrRing -ge 245) `
    -and ($raCenter -ge 64) -and ($raCenter -le 92)
Assert-True $radialOk "进阶18：RadialGlowTextureMath 圆形 SDF 红圈外沿归0、外晕渐隐、红圈高亮、圆盘半透红罩通透"

# =====================================================================
# v1.2 Warning / Error 双级预警关键边界 19~23
# =====================================================================

# 边界 19：双开时红（致死）与橙（扣血）互斥且红严格优先（覆盖手牌、主动技、队友、动态陷阱格）
$s19 = New-Snapshot -Hp 3 -MaxHp 4 -ActiveSkillId 10601 -ActiveSkillUsable $true -IsMyTurn $true
[void]$s19.ActiveMutatorIds.Add(60007)           # 暴雨：效果牌 -1 伤
[void]$s19.ActiveMutatorIds.Add(60158)           # 抢断：过队友 -1 伤
Add-Card $s19 801 20002 $true  $true             # 普通效果牌：暴雨 1 伤 < 3血 -> 橙
Add-Card $s19 802 21004 $true  $true             # 王之力：暴雨1 + 王之力4 = 5伤 >= 3血 -> 红（且不得进入 Warning）
Add-Card $s19 803 10001 $false $true             # 普通攻击牌：0 伤 -> 无
Add-Mate $s19 3001 102 $true                     # 存活队友：抢断 1 伤 < 3血 -> 橙
Add-LandTrap $s19 5001 61 2401 240101 0 $false   # 雷云 2 伤 < 3血 -> 橙
Add-LandTrap $s19 5002 62 2005 200501 0 $false   # 谜之物体 3 伤 >= 3血 -> 红（且不得进入 Warning）
$r19 = $evalMethod.Invoke($null, @($s19, $defaultOpt))

$s19FullSkill = New-Snapshot -Hp 8 -MaxHp 10 -ActiveSkillId 10601 -ActiveSkillUsable $true -IsMyTurn $true
$r19FullSkill = $evalMethod.Invoke($null, @($s19FullSkill, $defaultOpt)) # 满血嘬你一口 3 伤 < 8 -> 橙

Assert-True ($r19.WarningCardGuids.Contains(801) -and (-not $r19.LethalCardGuids.Contains(801)) `
    -and $r19.LethalCardGuids.Contains(802) -and (-not $r19.WarningCardGuids.Contains(802)) `
    -and (-not $r19.LethalCardGuids.Contains(803)) -and (-not $r19.WarningCardGuids.Contains(803)) `
    -and $r19.IsActiveSkillLethal -and (-not $r19.IsActiveSkillWarning) `
    -and $r19FullSkill.IsActiveSkillWarning -and (-not $r19FullSkill.IsActiveSkillLethal) `
    -and $r19.WarningTeammateIds.Contains([long]3001) -and (-not $r19.LethalTeammateIds.Contains([long]3001)) `
    -and $r19.WarningLandIds.Contains(61) -and (-not $r19.LethalLandIds.Contains(61)) `
    -and $r19.LethalLandIds.Contains(62) -and (-not $r19.WarningLandIds.Contains(62))) "进阶19：双开时致死红与扣血橙严格互斥、红优先覆盖手牌/主动技/队友/陷阱格"

# 边界 20：两类总开关独立切换（仅开警告 / 仅开致死 / 双关）
$optWarnOnly   = New-EvalOptions -LethalRed $false -DamageWarning $true
$optLethalOnly = New-EvalOptions -LethalRed $true  -DamageWarning $false
$optBothOff    = New-EvalOptions -LethalRed $false -DamageWarning $false

$r20WarnOnly   = $evalMethod.Invoke($null, @($s19, $optWarnOnly))
$r20LethalOnly = $evalMethod.Invoke($null, @($s19, $optLethalOnly))
$r20BothOff    = $evalMethod.Invoke($null, @($s19, $optBothOff))

Assert-True (($r20WarnOnly.LethalCardGuids.Count -eq 0) -and $r20WarnOnly.WarningCardGuids.Contains(801) -and $r20WarnOnly.WarningCardGuids.Contains(802) `
    -and ($r20WarnOnly.LethalLandIds.Count -eq 0) -and $r20WarnOnly.WarningLandIds.Contains(61) -and $r20WarnOnly.WarningLandIds.Contains(62) `
    -and $r20WarnOnly.IsActiveSkillWarning -and (-not $r20WarnOnly.IsActiveSkillLethal) `
    -and $r20LethalOnly.LethalCardGuids.Contains(802) -and ($r20LethalOnly.WarningCardGuids.Count -eq 0) -and ($r20LethalOnly.WarningLandIds.Count -eq 0) `
    -and ($r20BothOff.LethalCardGuids.Count -eq 0) -and ($r20BothOff.WarningCardGuids.Count -eq 0) -and ($r20BothOff.WarningTeammateIds.Count -eq 0) -and ($r20BothOff.WarningLandIds.Count -eq 0)) "进阶20：enableLethalRed 与 enableDamageWarning 独立开关组合行为准确"

# 边界 21：实际净扣血边界（减伤归0/免疫/安全气囊归0/1血锁血不掉血均不报橙；5血锁血掉到1血报橙不报红；首段破盾次段掉血报橙）
$s21Zero = New-Snapshot -Hp 5 -MaxHp 10 -Energy 6 -IsMyTurn $true
[void]$s21Zero.ActiveMutatorIds.Add(60007)       # 暴雨 1 伤
Add-Buff $s21Zero 5008202 1 0                    # 磨刀石 -1 伤 -> 暴雨归 0
Add-Buff $s21Zero 1030101 1 0                    # 铁壁陷阱免疫 -> 谜之物体归 0
Add-Card $s21Zero 901 20002 $true $true          # 普通效果牌 0 伤 -> 不亮
Add-LandTrap $s21Zero 6001 71 2005 200501 0 $false
$r21Zero = $evalMethod.Invoke($null, @($s21Zero, $defaultOpt))

$s21AirbagZero = New-Snapshot -Hp 3 -MaxHp 10 -Energy 6
[void]$s21AirbagZero.SelfRelicIds.Add(50086)     # 安全气囊：王之力 4 > 3 且充能 6 -> 归 0 不掉血
Add-Card $s21AirbagZero 902 21004 $true $true
$r21AirbagZero = $evalMethod.Invoke($null, @($s21AirbagZero, $defaultOpt))

$s21Lock5 = New-Snapshot -Hp 5 -MaxHp 10 -LockHp $true
Add-Card $s21Lock5 903 21004 $true $true         # 5 血锁血打王之力 -> 5->1 实际掉 4 血且不死 -> 橙
$r21Lock5 = $evalMethod.Invoke($null, @($s21Lock5, $defaultOpt))

$s21Lock1 = New-Snapshot -Hp 1 -MaxHp 10 -LockHp $true
Add-Card $s21Lock1 904 21004 $true $true         # 1 血锁血打王之力 -> 1->1 实际掉 0 血 -> 不亮
$r21Lock1 = $evalMethod.Invoke($null, @($s21Lock1, $defaultOpt))

$s21BreakShield = New-Snapshot -Hp 5 -MaxHp 10
[void]$s21BreakShield.ActiveMutatorIds.Add(60007)
Add-Buff $s21BreakShield 1071102 1 0             # 一次性鼠鼠护盾 -3：暴雨破盾，王之力 4 伤掉 5->1 -> 橙
Add-Card $s21BreakShield 905 21004 $true $true
Add-Card $s21BreakShield 906 20002 $true $true   # 普通效果牌被鼠鼠护盾完全挡下 -> 不亮
$r21BreakShield = $evalMethod.Invoke($null, @($s21BreakShield, $defaultOpt))

Assert-True ((-not $r21Zero.WarningCardGuids.Contains(901)) -and (-not $r21Zero.WarningLandIds.Contains(71)) `
    -and (-not $r21AirbagZero.WarningCardGuids.Contains(902)) -and (-not $r21AirbagZero.LethalCardGuids.Contains(902)) `
    -and $r21Lock5.WarningCardGuids.Contains(903) -and (-not $r21Lock5.LethalCardGuids.Contains(903)) `
    -and (-not $r21Lock1.WarningCardGuids.Contains(904)) -and (-not $r21Lock1.LethalCardGuids.Contains(904)) `
    -and $r21BreakShield.WarningCardGuids.Contains(905) -and (-not $r21BreakShield.LethalCardGuids.Contains(905)) `
    -and (-not $r21BreakShield.WarningCardGuids.Contains(906))) "进阶21：减伤/免疫/安全气囊归0与1血锁血不误报橙，5血锁血掉血与多段破盾掉血准确亮橙"

# 边界 22：TeammateOutlinePolicy 三态（None / Warning / Lethal）切换与异步色值纠偏
$sevNone = [Enum]::Parse($severityEnum, "None")
$sevWarn = [Enum]::Parse($severityEnum, "Warning")
$sevLeth = [Enum]::Parse($severityEnum, "Lethal")
$aApplyWarn = [Enum]::Parse($actionEnum, "ApplyWarning")

$decideSyncSev  = $policyType.GetMethod("DecideSyncAction", [Type[]]@($severityEnum, [bool], [bool], [bool], [bool], $severityEnum))
$decideAsyncSev = $policyType.GetMethod("DecideAsyncCompletionAction", [Type[]]@([int], [int], [bool], [bool], [bool], [bool], $severityEnum, $severityEnum, [int], [int]))

$t1 = $decideSyncSev.Invoke($null, @($sevWarn, $false, $false, $false, $false, $sevNone)) -eq $aApplyWarn  # 无 -> 橙
$t2 = $decideSyncSev.Invoke($null, @($sevWarn, $false, $false, $true,  $false, $sevWarn)) -eq $aNone       # 橙 -> 橙 稳态不重发
$t3 = $decideSyncSev.Invoke($null, @($sevLeth, $false, $false, $true,  $false, $sevWarn)) -eq $aApply      # 橙 -> 红 升级换色
$t4 = $decideSyncSev.Invoke($null, @($sevWarn, $false, $false, $true,  $false, $sevLeth)) -eq $aApplyWarn  # 红 -> 橙 降级换色
$t5 = $decideSyncSev.Invoke($null, @($sevWarn, $true,  $false, $true,  $false, $sevWarn)) -eq $aRelease    # 原生 Mark 悬停只让权不误关
$t6 = $decideAsyncSev.Invoke($null, @([int]1, [int]1, $true, $false, $false, $true, $sevLeth, $sevWarn, [int]1, [int]1)) -eq $aApply     # 异步加载橙落地时已升致死 -> 补刷红
$t7 = $decideAsyncSev.Invoke($null, @([int]1, [int]1, $true, $false, $false, $true, $sevWarn, $sevWarn, [int]1, [int]1)) -eq $aNone      # 异步加载橙落地与目标一致 -> 保持

Assert-True ($t1 -and $t2 -and $t3 -and $t4 -and $t5 -and $t6 -and $t7) "进阶22：TeammateOutlinePolicy 三态橙↔红切换、Mark 让权及在途异步色值纠偏准确"

# 边界 23：橙色 Warning SDF 纹理（手牌三层叠影橙框 + 地格圆形橙环）
$genRgbaSev   = $glowMathType.GetMethod("GenerateRgba32Bytes", [Type[]]@($severityEnum, [single], [single], [single]))
$genRadialSev = $radialType.GetMethod("GenerateRgba32Bytes", [Type[]]@($severityEnum, [single], [single]))

$warnCardBuf = $genRgbaSev.Invoke($null, @($sevWarn, $defStroke, [single]-1.0, $defGlow))
$wcOuter = Get-Alpha $warnCardBuf 64 0
$wcFarA  = Get-Alpha $warnCardBuf 64 ($pad - 10)
$wcNearA = Get-Alpha $warnCardBuf 64 ($pad - 2)
$wcRimA  = Get-Alpha $warnCardBuf 64 $pad
$wcRimR  = Get-Red   $warnCardBuf 64 $pad
$wcRimG  = Get-Green $warnCardBuf 64 $pad
$wcInA   = Get-Alpha $warnCardBuf 64 64

$warnRadBuf = $genRadialSev.Invoke($null, @($sevWarn, [single]-1.0, [single]-1.0))
$wrOuter = Get-Alpha $warnRadBuf 64 0
$wrRingA = Get-Alpha $warnRadBuf 64 20
$wrRingR = Get-Red   $warnRadBuf 64 20
$wrRingG = Get-Green $warnRadBuf 64 20
$wrInA   = Get-Alpha $warnRadBuf 64 64

$warnTexOk = ($wcOuter -eq 0) -and ($wcFarA -ge 10) -and ($wcFarA -le 50) `
    -and ($wcNearA -gt $wcFarA) -and ($wcNearA -lt $wcRimA) `
    -and ($wcRimA -ge 195) -and ($wcRimA -le 230) -and ($wcRimR -ge 245) -and ($wcRimG -ge 135) -and ($wcRimG -le 185) `
    -and ($wcInA -ge 16) -and ($wcInA -le 32) `
    -and ($wrOuter -eq 0) -and ($wrRingA -ge 210) -and ($wrRingR -ge 245) -and ($wrRingG -ge 145) -and ($wrRingG -le 205) `
    -and ($wrInA -ge 30) -and ($wrInA -le 48)
Assert-True $warnTexOk "进阶23：橙色 Warning 三层叠影手牌框与地格圆形橙环 SDF 色值与外沿归零边界正确"

# =====================================================================
# v1.1 侦探主动技能（10201/10202）事件斩杀线与二选一弹窗关键边界 24~28
# =====================================================================
$allyType = $asm.GetType("DyingMessageMod.AllyCombatSnapshot")

function Add-Ally {
    param(
        $Snap,
        [long]$PlayerId,
        [int]$Hp,
        [int]$MaxHp = 10,
        [bool]$IsSelf = $false,
        [bool]$LockHp = $false,
        [int]$Mark = 0,
        [int]$Energy = 0,
        [int[]]$BuffIds = @()
    )
    $a = [Activator]::CreateInstance($allyType)
    $a.PlayerId = $PlayerId
    $a.HeroId = 102
    $a.IsSelf = $IsSelf
    $a.Hp = $Hp
    $a.MaxHp = $MaxHp
    $a.IsLockHp = $LockHp
    $a.MarkCount = $Mark
    $a.EnergyNum = $Energy
    foreach ($bid in $BuffIds) {
        $a.Buffs.Add([Activator]::CreateInstance($buffType, @([int]$bid, [int]1, [int]0)))
    }
    $Snap.AllyUnits.Add($a)
}

# 边界 24：侦探按钮（10201/10202）满血不误亮、己方落入事件斩杀线亮橙（不亮红）、减伤/护盾/锁血扛住不误亮
$s24Safe = New-Snapshot -Hp 10 -MaxHp 10 -ActiveSkillId 10202 -ActiveSkillUsable $true
$s24Safe.IsPveMatch = $true
Add-Ally -Snap $s24Safe -PlayerId 1001 -Hp 10 -IsSelf $true
Add-Ally -Snap $s24Safe -PlayerId 2001 -Hp 6
$r24Safe = $evalMethod.Invoke($null, @($s24Safe, $defaultOpt))

$s24MateLow = New-Snapshot -Hp 10 -MaxHp 10 -ActiveSkillId 10201 -ActiveSkillUsable $true
$s24MateLow.IsPveMatch = $true
Add-Ally -Snap $s24MateLow -PlayerId 1001 -Hp 10 -IsSelf $true
Add-Ally -Snap $s24MateLow -PlayerId 2001 -Hp 2   # 天崩地裂(30009) 2 伤斩杀队友
$r24MateLow = $evalMethod.Invoke($null, @($s24MateLow, $defaultOpt))

$s24Shielded = New-Snapshot -Hp 10 -MaxHp 10 -ActiveSkillId 10202 -ActiveSkillUsable $true
$s24Shielded.IsPveMatch = $true
Add-Ally -Snap $s24Shielded -PlayerId 1001 -Hp 10 -IsSelf $true
Add-Ally -Snap $s24Shielded -PlayerId 2001 -Hp 2 -BuffIds @(8000001) # 圣剑守护 -2 伤 -> 扛住天崩地裂与食品安全
$r24Shielded = $evalMethod.Invoke($null, @($s24Shielded, $defaultOpt))

Assert-True ((-not $r24Safe.IsActiveSkillWarning) -and (-not $r24Safe.IsActiveSkillLethal) `
    -and $r24MateLow.IsActiveSkillWarning -and (-not $r24MateLow.IsActiveSkillLethal) `
    -and (-not $r24Shielded.IsActiveSkillWarning) -and (-not $r24Shielded.IsActiveSkillLethal)) "进阶24：侦探技能按钮满血不误亮、队友进事件斩杀线亮橙不亮红、减伤护盾扛住不误亮"

# 边界 25：取长补短(30206, 仅PVE最高血4伤)：PVE己方最高4血触发按钮橙与弹窗红；PVP不含30206不触发；敌方血更高不误伤己方
$s25PveBal = New-Snapshot -Hp 3 -MaxHp 10 -ActiveSkillId 10202 -ActiveSkillUsable $true
$s25PveBal.IsPveMatch = $true
Add-Ally -Snap $s25PveBal -PlayerId 1001 -Hp 3 -IsSelf $true
Add-Ally -Snap $s25PveBal -PlayerId 2001 -Hp 4     # 全场最高血 4 血 -> 取长补短 4 伤致死
[void]$s25PveBal.EventChoiceCandidateIds.Add(30206)
$r25PveBal = $evalMethod.Invoke($null, @($s25PveBal, $defaultOpt))

$s25PvpNoBal = New-Snapshot -Hp 4 -MaxHp 10 -ActiveSkillId 10201 -ActiveSkillUsable $true
$s25PvpNoBal.IsPveMatch = $false                   # PVP 池不含 30206，4 血吃 1/2 伤均存活
Add-Ally -Snap $s25PvpNoBal -PlayerId 1001 -Hp 4 -IsSelf $true
$r25PvpNoBal = $evalMethod.Invoke($null, @($s25PvpNoBal, $defaultOpt))

$s25EnemyHigher = New-Snapshot -Hp 4 -MaxHp 10 -ActiveSkillId 10202 -ActiveSkillUsable $true
$s25EnemyHigher.IsPveMatch = $true
$s25EnemyHigher.BoardMaxAliveHeroHp = 10           # 场上其他角色最高 10 血 -> 己方 4 血不是最高血
Add-Ally -Snap $s25EnemyHigher -PlayerId 1001 -Hp 4 -IsSelf $true
[void]$s25EnemyHigher.EventChoiceCandidateIds.Add(30206)
$r25EnemyHigher = $evalMethod.Invoke($null, @($s25EnemyHigher, $defaultOpt))

Assert-True ($r25PveBal.IsActiveSkillWarning -and ($r25PveBal.GetEventChoiceSeverity(0) -eq $sevLeth) `
    -and (-not $r25PvpNoBal.IsActiveSkillWarning) `
    -and (-not $r25EnemyHigher.IsActiveSkillWarning) -and ($r25EnemyHigher.GetEventChoiceSeverity(0) -eq $sevNone)) "进阶25：取长补短(30206) PVE 最高血致死、PVP 池隔离与全场最高血校验准确"

# 边界 26：事件二选一弹窗精准红/橙/无分级 + 本机锁血且关橙色警告时仍不漏报队友致死红
$s26Popup = New-Snapshot -Hp 10 -MaxHp 10 -ActiveSkillId 10202 -ActiveSkillUsable $false
$s26Popup.IsPveMatch = $true
Add-Ally -Snap $s26Popup -PlayerId 1001 -Hp 10 -IsSelf $true
Add-Ally -Snap $s26Popup -PlayerId 2001 -Hp 2      # 30009(2伤)致死队友，30006(1伤)非致死掉血，30008(回血)无害
[void]$s26Popup.EventChoiceCandidateIds.Add(30009)
[void]$s26Popup.EventChoiceCandidateIds.Add(30006)
[void]$s26Popup.EventChoiceCandidateIds.Add(30008)
$r26Popup = $evalMethod.Invoke($null, @($s26Popup, $defaultOpt))

$s26SelfLock = New-Snapshot -Hp 1 -MaxHp 10 -LockHp $true -ActiveSkillId 10202 -ActiveSkillUsable $false
$s26SelfLock.IsPveMatch = $true
Add-Ally -Snap $s26SelfLock -PlayerId 1001 -Hp 1 -IsSelf $true -LockHp $true
Add-Ally -Snap $s26SelfLock -PlayerId 2001 -Hp 2
[void]$s26SelfLock.EventChoiceCandidateIds.Add(30009)
$r26SelfLockLethalOnly = $evalMethod.Invoke($null, @($s26SelfLock, $optLethalOnly))

Assert-True (($r26Popup.GetEventChoiceSeverity(0) -eq $sevLeth) `
    -and ($r26Popup.GetEventChoiceSeverity(1) -eq $sevWarn) `
    -and ($r26Popup.GetEventChoiceSeverity(2) -eq $sevNone) `
    -and ($r26SelfLockLethalOnly.GetEventChoiceSeverity(0) -eq $sevLeth)) "进阶26：事件二选一弹窗红/橙/无精确分级，且本机锁血时仍准确为致死队友的选项亮红"

# 边界 27：人人平等(30020) 仅非致死掉血亮橙 + 主动技能开关与红/橙分级开关门控
$s27Eq = New-Snapshot -Hp 5 -MaxHp 10 -ActiveSkillId 10202 -ActiveSkillUsable $true
$s27Eq.IsPveMatch = $false
Add-Ally -Snap $s27Eq -PlayerId 1001 -Hp 5 -IsSelf $true
[void]$s27Eq.EventChoiceCandidateIds.Add(30020)
$r27Eq = $evalMethod.Invoke($null, @($s27Eq, $defaultOpt))

$s27Eq1Hp = New-Snapshot -Hp 1 -MaxHp 10 -ActiveSkillId 10202 -ActiveSkillUsable $false
$s27Eq1Hp.IsPveMatch = $false
Add-Ally -Snap $s27Eq1Hp -PlayerId 1001 -Hp 1 -IsSelf $true
[void]$s27Eq1Hp.EventChoiceCandidateIds.Add(30020)
$r27Eq1Hp = $evalMethod.Invoke($null, @($s27Eq1Hp, $defaultOpt))

$optSkillOff = New-EvalOptions -Skill $false
$r27SkillOff = $evalMethod.Invoke($null, @($s25PveBal, $optSkillOff))
$r27WarnOff  = $evalMethod.Invoke($null, @($s25PveBal, $optLethalOnly))

Assert-True ((-not $r27Eq.IsActiveSkillWarning) -and ($r27Eq.GetEventChoiceSeverity(0) -eq $sevWarn) `
    -and ($r27Eq1Hp.GetEventChoiceSeverity(0) -eq $sevNone) `
    -and (-not $r27SkillOff.IsActiveSkillWarning) -and (-not $r27SkillOff.HasAnyEventChoiceAlerts) `
    -and (-not $r27WarnOff.IsActiveSkillWarning) -and ($r27WarnOff.GetEventChoiceSeverity(0) -eq $sevLeth)) "进阶27：人人平等(30020)不触发致死红与按钮橙，且主动技能开关与分级开关门控准确"

# 边界 28：PVP 敌我阵营隔离（仅本机 10 血入 AllyUnits，敌方残血不误报按钮橙或弹窗红）
$s28PvpSolo = New-Snapshot -Hp 10 -MaxHp 10 -ActiveSkillId 10202 -ActiveSkillUsable $true
$s28PvpSolo.IsPveMatch = $false
Add-Ally -Snap $s28PvpSolo -PlayerId 1001 -Hp 10 -IsSelf $true
[void]$s28PvpSolo.EventChoiceCandidateIds.Add(30009)
$r28PvpSolo = $evalMethod.Invoke($null, @($s28PvpSolo, $defaultOpt))

Assert-True ((-not $r28PvpSolo.IsActiveSkillWarning) -and ($r28PvpSolo.GetEventChoiceSeverity(0) -eq $sevWarn)) "进阶28：PVP 仅评估己方阵营，满血时侦探按钮不误亮橙，天崩地裂弹窗按自身非致死掉血亮橙"

# 边界 29：TeammateOutlinePolicy 宿主轮廓状态漂移仲裁（防 Mark 快速悬停 <250ms 永久丢失与防覆写外部色）
$hostStateEnum = $asm.GetType("DyingMessageMod.HostOutlineState")
$hsInactive = [Enum]::Parse($hostStateEnum, "Inactive")
$hsModWarn  = [Enum]::Parse($hostStateEnum, "ModWarning")
$hsModLeth  = [Enum]::Parse($hostStateEnum, "ModLethal")
$hsForeign  = [Enum]::Parse($hostStateEnum, "ForeignColor")

$decideSyncHost = $policyType.GetMethod("DecideSyncAction", [Type[]]@($severityEnum, [bool], [bool], [bool], [bool], $hostStateEnum))

$h1 = $decideSyncHost.Invoke($null, @($sevLeth, $false, $false, $true, $false, $hsInactive)) -eq $aApply      # Mark快进快出清掉宿主轮廓 -> 立即重绘红
$h2 = $decideSyncHost.Invoke($null, @($sevWarn, $false, $false, $true, $false, $hsInactive)) -eq $aApplyWarn  # Mark快进快出清掉宿主轮廓 -> 立即重绘橙
$h3 = $decideSyncHost.Invoke($null, @($sevLeth, $false, $false, $true, $false, $hsForeign))  -eq $aRelease    # 宿主已被其他系统改写异色 -> 仅让权绝不抢写
$h4 = $decideSyncHost.Invoke($null, @($sevNone, $false, $false, $true, $false, $hsForeign))  -eq $aRelease    # 不再告警但宿主异色 -> 仅让权绝不误清
$h5 = $decideSyncHost.Invoke($null, @($sevNone, $false, $false, $true, $false, $hsInactive)) -eq $aRelease    # 宿主已无轮廓 -> 仅释放所有权不做冗余清除
$h6 = $decideSyncHost.Invoke($null, @($sevLeth, $false, $false, $true, $false, $hsModLeth))  -eq $aNone       # 宿主颜色与期望一致 -> 稳态不重发
$h7 = $decideSyncHost.Invoke($null, @($sevLeth, $false, $false, $true, $false, $hsModWarn))  -eq $aApply      # 宿主仍停留在橙色 -> 立即升级红
$h8 = $decideSyncHost.Invoke($null, @($sevLeth, $false, $false, $false, $false, $hsForeign)) -eq $aNone       # 放弃所有权后次帧宿主仍为异色 -> 持续让权绝不抢写

Assert-True ($h1 -and $h2 -and $h3 -and $h4 -and $h5 -and $h6 -and $h7 -and $h8) "进阶29：TeammateOutlinePolicy 捕获 Mark 快速悬停清边并恢复轮廓，同时对外部异色持续让权不抢写"

# 边界 30：取长补短(30206)多队友并列最高血（一人护盾存活、另一人致死）+ EventChoiceCandidateIds 含 0 占位与双致命项
$s30Tie = New-Snapshot -Hp 2 -MaxHp 10 -ActiveSkillId 10202 -ActiveSkillUsable $true
$s30Tie.IsPveMatch = $true
Add-Ally -Snap $s30Tie -PlayerId 1001 -Hp 2 -IsSelf $true
Add-Ally -Snap $s30Tie -PlayerId 2001 -Hp 4 -BuffIds @(1071101)  # 鼠鼠护盾 -99 存活
Add-Ally -Snap $s30Tie -PlayerId 2002 -Hp 4                      # 无盾并列最高 4 血 -> 30206 致死
[void]$s30Tie.EventChoiceCandidateIds.Add(0)                     # 无效占位索引（对应缺失项）
[void]$s30Tie.EventChoiceCandidateIds.Add(30206)                 # 致死 2002 -> 红
[void]$s30Tie.EventChoiceCandidateIds.Add(30009)                 # 2 伤致死 1001 -> 红
$r30Tie = $evalMethod.Invoke($null, @($s30Tie, $defaultOpt))

Assert-True ($r30Tie.IsActiveSkillWarning `
    -and ($r30Tie.GetEventChoiceSeverity(0) -eq $sevNone) `
    -and ($r30Tie.GetEventChoiceSeverity(1) -eq $sevLeth) `
    -and ($r30Tie.GetEventChoiceSeverity(2) -eq $sevLeth)) "进阶30：取长补短并列最高血不因单人有盾漏报他人致死，且 0 占位索引与双红选项解析准确"

# =====================================================================
# v1.2 独立危险 Buff 栏关键边界 31~33
# =====================================================================

# 边界 31：触发回合门控（金钱炸弹仅 KeepRound==1、KeepRound==0不误挂、改造仅 Progress==1、温焰/赤红之毒生效态即亮、非本机回合全局保持显示、不含下回合初类 Buff）
$s31Wait = New-Snapshot -Hp 2 -MaxHp 10 -IsMyTurn $false
Add-BuffFull $s31Wait 3020801 0 0 2 101   # 金钱炸弹剩 2 回合 -> 尚未到引爆回合，不挂载
Add-BuffFull $s31Wait 3020801 0 0 0 106   # 金钱炸弹 KeepRound=0（已过期/未初始化）-> 严格不挂载
Add-BuffFull $s31Wait 10009   2 0 99 102  # 改造剩 2 层 -> 尚未到最后 1 层，不挂载
Add-BuffFull $s31Wait 10490101 1 1 0 103  # 温焰 DelayRound=1 未生效 -> 不挂载
Add-BuffFull $s31Wait 3000601 0 0 2 104   # 致命病毒（下回合初）-> 本版暂不处理，不挂载
Add-BuffFull $s31Wait 2001901 0 0 1 105   # 过期便当（下回合初）-> 本版暂不处理，不挂载
$r31Wait = $evalMethod.Invoke($null, @($s31Wait, $defaultOpt))

$s31Trigger = New-Snapshot -Hp 5 -MaxHp 10 -IsMyTurn $false
Add-BuffFull $s31Trigger 3020801 0 0 1 201  # 金钱炸弹 KeepRound=1 -> 触发回合（3 伤）
Add-BuffFull $s31Trigger 10081102 0 0 3 202 # 赤红之毒生效态 -> 触发回合（1 伤）
$r31Trigger = $evalMethod.Invoke($null, @($s31Trigger, $defaultOpt))

Assert-True ((-not $r31Wait.HasAnyBuffAlerts) `
    -and ($r31Trigger.DangerBuffAlerts.Count -eq 2) `
    -and ($r31Trigger.GetBuffSeverity(3020801) -eq $sevWarn) `
    -and ($r31Trigger.GetBuffSeverity(10081102) -eq $sevWarn)) "进阶31：危险 Buff 栏触发回合门控准确（含 KeepRound==0 防误报），非本机回合全局显示且暂不纳入下回合初类 Buff"

# 边界 32：温焰固定 2 伤(4 层不误报 8 伤) + 同窗口多 Buff 升/降序双模拟最保守合算（防小伤充能气囊掩盖致死）+ 一次性破盾致死 + 持续减伤归0不挂载 + UniqueId 去重
$s32Warm4Stacks = New-Snapshot -Hp 3 -MaxHp 10
Add-BuffFull $s32Warm4Stacks 10490101 4 0 0 301 # 实机日志实证：4 层温焰回合末固定 2 伤 < 3 血 -> 亮橙不误报红
$r32Warm4Stacks = $evalMethod.Invoke($null, @($s32Warm4Stacks, $defaultOpt))

$s32Warm2Hp = New-Snapshot -Hp 2 -MaxHp 10
Add-BuffFull $s32Warm2Hp 10490101 4 0 0 308     # 2 血吃固定 2 伤 -> 致死亮红
$r32Warm2Hp = $evalMethod.Invoke($null, @($s32Warm2Hp, $defaultOpt))

$s32ComboLethal = New-Snapshot -Hp 4 -MaxHp 10
Add-BuffFull $s32ComboLethal 10490101 1 0 0 302 # 温焰(2 伤)
Add-BuffFull $s32ComboLethal 3020801  0 0 1 303 # 到期金钱炸弹(3 伤) -> 2+3=5 >= 4 叠加致死，双双升红
$r32ComboLethal = $evalMethod.Invoke($null, @($s32ComboLethal, $defaultOpt))

$s32AirbagOrderTrap = New-Snapshot -Hp 3 -MaxHp 10 -Energy 5
[void]$s32AirbagOrderTrap.SelfRelicIds.Add(50086) # 5⚡气囊 + 赤红之毒(1) + 金钱炸弹(3)：降序金钱炸弹先炸 3>=3 直接致死，绝不能因升序先充能 5->6 掩盖漏报！
Add-BuffFull $s32AirbagOrderTrap 10081102 0 0 3 309
Add-BuffFull $s32AirbagOrderTrap 3020801  0 0 1 310
$r32AirbagOrderTrap = $evalMethod.Invoke($null, @($s32AirbagOrderTrap, $defaultOpt))

$s32BreakShield = New-Snapshot -Hp 2 -MaxHp 10
Add-Buff $s32BreakShield 1071102 1 0           # 一次性鼠鼠护盾 -3
Add-BuffFull $s32BreakShield 10081102 0 0 3 304 # 赤红之毒 1 伤破盾
Add-BuffFull $s32BreakShield 10490101 1 0 0 305 # 温焰 2 伤直击 2 血致死 -> 双双升红
$r32BreakShield = $evalMethod.Invoke($null, @($s32BreakShield, $defaultOpt))

$s32SubZero = New-Snapshot -Hp 5 -MaxHp 10
Add-Buff $s32SubZero 5008202 1 0               # 磨刀石 -1 持续减伤
Add-BuffFull $s32SubZero 10081102 0 0 3 306    # 赤红之毒 1-1=0 不掉血不破盾 -> 不挂载
Add-BuffFull $s32SubZero 10490101 1 0 0 307    # 温焰 2-1=1 掉血 -> 仅温焰亮橙
Add-BuffFull $s32SubZero 10490101 1 0 0 307    # 相同 UniqueId 去重，不重复结算
$r32SubZero = $evalMethod.Invoke($null, @($s32SubZero, $defaultOpt))

Assert-True (($r32Warm4Stacks.GetBuffSeverity(10490101) -eq $sevWarn) `
    -and ($r32Warm2Hp.GetBuffSeverity(10490101) -eq $sevLeth) `
    -and ($r32ComboLethal.GetBuffSeverity(10490101) -eq $sevLeth) `
    -and ($r32ComboLethal.GetBuffSeverity(3020801) -eq $sevLeth) `
    -and ($r32AirbagOrderTrap.GetBuffSeverity(3020801) -eq $sevLeth) `
    -and ($r32AirbagOrderTrap.GetBuffSeverity(10081102) -eq $sevLeth) `
    -and ($r32BreakShield.GetBuffSeverity(10081102) -eq $sevLeth) `
    -and ($r32BreakShield.GetBuffSeverity(10490101) -eq $sevLeth) `
    -and ($r32SubZero.DangerBuffAlerts.Count -eq 1) `
    -and ($r32SubZero.GetBuffSeverity(10081102) -eq $sevNone) `
    -and ($r32SubZero.GetBuffSeverity(10490101) -eq $sevWarn)) "进阶32：温焰固定2伤、升降双序合算防充能掩盖致死、一次性破盾致死、减伤归0不挂载与 UniqueId 去重正确"

# 边界 33：改造(10009, Progress=1) 全修正链路与动态当前血量结算（防冻结满血误判双改造/气囊）+ 开关门控
$s33RemodelDead = New-Snapshot -Hp 5 -MaxHp 10
Add-BuffFull $s33RemodelDead 10009 1 0 99 401
$r33RemodelDead = $evalMethod.Invoke($null, @($s33RemodelDead, $defaultOpt))

$s33RemodelSub = New-Snapshot -Hp 5 -MaxHp 10
Add-Buff $s33RemodelSub 5008202 1 0             # 磨刀石 -1 -> 5-1=4 < 5 存活亮橙
Add-BuffFull $s33RemodelSub 10009 1 0 99 402
$r33RemodelSub = $evalMethod.Invoke($null, @($s33RemodelSub, $defaultOpt))

$s33RemodelDoubleSub = New-Snapshot -Hp 5 -MaxHp 10
Add-Buff $s33RemodelDoubleSub 5008202 1 0       # 双改造(1层) + 磨刀石(-1)：首段 5->1，次段动态当前血量 1-1=0 恒存活 -> 亮橙不误报红
Add-BuffFull $s33RemodelDoubleSub 10009 1 0 99 406
Add-BuffFull $s33RemodelDoubleSub 10009 1 0 99 407
$r33RemodelDoubleSub = $evalMethod.Invoke($null, @($s33RemodelDoubleSub, $defaultOpt))

$s33RemodelWarmAirbag = New-Snapshot -Hp 5 -MaxHp 10 -Energy 6
[void]$s33RemodelWarmAirbag.SelfRelicIds.Add(50086)
Add-Buff $s33RemodelWarmAirbag 5008202 1 0      # 磨刀石(-1) + 6⚡气囊 + 温焰(2) + 改造(1层)：升序 5->4 后改造按动态 4-1=3<4 实掉 3 血至 1 -> 改造不可被虚假气囊隐藏，双双亮橙
Add-BuffFull $s33RemodelWarmAirbag 10490101 1 0 0 408
Add-BuffFull $s33RemodelWarmAirbag 10009    1 0 99 409
$r33RemodelWarmAirbag = $evalMethod.Invoke($null, @($s33RemodelWarmAirbag, $defaultOpt))

$s33RemodelAirbag = New-Snapshot -Hp 5 -MaxHp 10 -Energy 6
[void]$s33RemodelAirbag.SelfRelicIds.Add(50086) # 安全气囊 6⚡，5 >= 5 归 0 -> 不挂载
Add-BuffFull $s33RemodelAirbag 10009 1 0 99 403
$r33RemodelAirbag = $evalMethod.Invoke($null, @($s33RemodelAirbag, $defaultOpt))

$s33RemodelLock5 = New-Snapshot -Hp 5 -MaxHp 10 -LockHp $true
Add-BuffFull $s33RemodelLock5 10009 1 0 99 404  # 5 血锁血掉到 1 血 -> 亮橙
$r33RemodelLock5 = $evalMethod.Invoke($null, @($s33RemodelLock5, $defaultOpt))

$s33RemodelLock1 = New-Snapshot -Hp 1 -MaxHp 10 -LockHp $true
Add-BuffFull $s33RemodelLock1 10009 1 0 99 405  # 1 血锁血 0 净掉血 -> 不挂载
$r33RemodelLock1 = $evalMethod.Invoke($null, @($s33RemodelLock1, $defaultOpt))

$optBuffOff = New-EvalOptions -Buff $false
$r33BuffOff = $evalMethod.Invoke($null, @($s33RemodelDead, $optBuffOff))
$r33WarnOnly = $evalMethod.Invoke($null, @($s33RemodelDead, $optWarnOnly))

Assert-True (($r33RemodelDead.GetBuffSeverity(10009) -eq $sevLeth) `
    -and ($r33RemodelSub.GetBuffSeverity(10009) -eq $sevWarn) `
    -and ($r33RemodelDoubleSub.GetBuffSeverity(10009) -eq $sevWarn) `
    -and ($r33RemodelWarmAirbag.GetBuffSeverity(10009) -eq $sevWarn) `
    -and ($r33RemodelWarmAirbag.GetBuffSeverity(10490101) -eq $sevWarn) `
    -and (-not $r33RemodelAirbag.HasAnyBuffAlerts) `
    -and ($r33RemodelLock5.GetBuffSeverity(10009) -eq $sevWarn) `
    -and (-not $r33RemodelLock1.HasAnyBuffAlerts) `
    -and (-not $r33BuffOff.HasAnyBuffAlerts) `
    -and ($r33WarnOnly.GetBuffSeverity(10009) -eq $sevWarn)) "进阶33：改造(10009)动态当前血量结算、全承伤修正链路及 enableBuffAlert/双总开关门控准确"
