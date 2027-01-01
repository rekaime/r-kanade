# DyingMessageMod 关键纯逻辑回归用例（由 scripts/test-logic.ps1 自动加载）

$engineType = $asm.GetType("DyingMessageMod.LethalSimulationEngine")
$snapshotType = $asm.GetType("DyingMessageMod.MatchRiskSnapshot")
$optionsType = $asm.GetType("DyingMessageMod.EvaluationOptions")
$buffType = $asm.GetType("DyingMessageMod.BuffInstanceSnapshot")
$cardType = $asm.GetType("DyingMessageMod.HandCardSnapshot")
$mateType = $asm.GetType("DyingMessageMod.TeammateUnitSnapshot")
$policyType = $asm.GetType("DyingMessageMod.TeammateOutlinePolicy")
$actionEnum = $asm.GetType("DyingMessageMod.OutlineSyncAction")

$evalMethod = $engineType.GetMethod("Evaluate", [Type[]]@($snapshotType, $optionsType))

function New-EvalOptions {
    param(
        [bool]$Card = $true,
        [bool]$Mate = $true,
        [bool]$Skill = $true,
        [bool]$MateMyTurn = $true,
        [bool]$CardUsable = $true
    )
    $opt = [Activator]::CreateInstance($optionsType)
    $opt.EnableCardRed = $Card
    $opt.EnableTeammateRed = $Mate
    $opt.EnableSkillRed = $Skill
    $opt.TeammateRedOnlyOnMyTurn = $MateMyTurn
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
[void]$s8AirbagExceed.SelfRelicIds.Add(50086)  # 4 > 3 触发安全气囊归 0
Add-Card $s8AirbagExceed 50 21004 $true $true
$r8AirbagExceed = $evalMethod.Invoke($null, @($s8AirbagExceed, $defaultOpt))

$s8AirbagExact = New-Snapshot -Hp 4 -MaxHp 10 -Energy 6
[void]$s8AirbagExact.SelfRelicIds.Add(50086)   # 4 == 4 未“超过”当前生命值，不触发安全气囊
Add-Card $s8AirbagExact 50 21004 $true $true
$r8AirbagExact = $evalMethod.Invoke($null, @($s8AirbagExact, $defaultOpt))

Assert-True ((-not $r8Scale.LethalCardGuids.Contains(50)) -and (-not $r8Lock.LethalCardGuids.Contains(50)) -and (-not $r8Sturdy.LethalCardGuids.Contains(50)) -and (-not $r8AirbagExceed.LethalCardGuids.Contains(50)) -and $r8AirbagExact.LethalCardGuids.Contains(50)) "进阶8：叠层减伤、锁血、坚固封顶与安全气囊(>HP触发/==HP不触发)边界正确"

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
$decideSync = $policyType.GetMethod("DecideSyncAction")
$decideAsync = $policyType.GetMethod("DecideAsyncCompletionAction")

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
# 进阶边界 13：RedGlowTextureMath SDF 九宫格荧光红框纹理（外沿归零无硬切边 / 高饱和细荧光主边 / Linear 补偿内红罩）
# =====================================================================
$glowMathType = $asm.GetType("DyingMessageMod.RedGlowTextureMath")
$genRgba = $glowMathType.GetMethod("GenerateRgba32Bytes")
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
$aMidHalo     = Get-Alpha $rgba 64 ($pad - 8)       # 卡面外 8px 处应有厚实柔和外发光漫射
$aRimBorder   = Get-Alpha $rgba 64 $pad             # 卡面边缘 d≈0 处应为高饱和细荧光主边
$aInnerCenter = Get-Alpha $rgba 64 64               # 卡面正中应为 Linear 补偿后的通透红罩 (~0.29 * 255 ≈ 74)
$rRimBorder   = Get-Red   $rgba 64 $pad
$gRimBorder   = Get-Green $rgba 64 $pad

$glowOk = ($rgba.Length -eq ($sz * $sz * 4)) `
    -and ($aCornerOuter -eq 0) `
    -and ($aOuterEdge -eq 0) `
    -and ($aMidHalo -gt 60) -and ($aMidHalo -lt $aRimBorder) `
    -and ($aRimBorder -ge 235) -and ($rRimBorder -ge 245) -and ($gRimBorder -le 75) `
    -and ($aInnerCenter -ge 62) -and ($aInnerCenter -le 88)
Assert-True $glowOk "进阶13：RedGlowTextureMath SDF 九宫格纹理外沿归0、外晕厚实渐隐、高饱和细红边、内罩通透"
