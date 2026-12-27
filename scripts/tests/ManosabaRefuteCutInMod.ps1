# ManosabaRefuteCutInMod 关键纯逻辑回归用例（由 scripts/test-logic.ps1 自动加载）

$engineType = $asm.GetType("ManosabaRefuteCutInMod.CutInDecisionEngine")
$charEnum = $asm.GetType("ManosabaRefuteCutInMod.CutInCharacter")
$triggerEnum = $asm.GetType("ManosabaRefuteCutInMod.CutInTriggerKind")
$variantEnum = $asm.GetType("ManosabaRefuteCutInMod.CutInPoseVariant")
$resSnapType = $asm.GetType("ManosabaRefuteCutInMod.BattleResolutionSnapshot")
$evalType = $asm.GetType("ManosabaRefuteCutInMod.CutInTimelineEvaluator")
$glassStageEnum = $asm.GetType("ManosabaRefuteCutInMod.StainedGlassStage")
$sparkleType = $asm.GetType("ManosabaRefuteCutInMod.SparklePose")
$witchPartType = $asm.GetType("ManosabaRefuteCutInMod.WitchParticlePose")
$cfgType = $asm.GetType("ManosabaRefuteCutInMod.ModConfigModel")

$charNone = [Enum]::Parse($charEnum, "None")
$charEma = [Enum]::Parse($charEnum, "Ema")
$charHiro = [Enum]::Parse($charEnum, "Hiro")
$charHanna = [Enum]::Parse($charEnum, "Hanna")
$charSherry = [Enum]::Parse($charEnum, "Sherry")

$trigNone = [Enum]::Parse($triggerEnum, "None")
$trigKill = [Enum]::Parse($triggerEnum, "Kill")
$trigDodge = [Enum]::Parse($triggerEnum, "Dodge")
$trigCounter = [Enum]::Parse($triggerEnum, "DodgeCounter")

$varPrimary = [Enum]::Parse($variantEnum, "Primary")
$varIntense = [Enum]::Parse($variantEnum, "Intense")

# 1) 闪避成功与直接战斗击杀公式全边界（对齐 BattleShowDirector.DefendDiceSuccess / VictimDead IL）
$isDodgeOkFn = $engineType.GetMethod("IsDefendDiceSuccess")
$dodgeFormulaOk = ([bool]$isDodgeOkFn.Invoke($null, @([int]6, [int]6))) `
    -and (-not [bool]$isDodgeOkFn.Invoke($null, @([int]6, [int]5))) `
    -and ([bool]$isDodgeOkFn.Invoke($null, @([int]5, [int]6))) `
    -and (-not [bool]$isDodgeOkFn.Invoke($null, @([int]4, [int]4))) `
    -and ([bool]$isDodgeOkFn.Invoke($null, @([int]1, [int]2))) `
    -and ([bool]$isDodgeOkFn.Invoke($null, @([int]0, [int]6))) `
    -and (-not [bool]$isDodgeOkFn.Invoke($null, @([int]-1, [int]6))) `
    -and (-not [bool]$isDodgeOkFn.Invoke($null, @([int]3, [int]0))) `
    -and (-not [bool]$isDodgeOkFn.Invoke($null, @([int]0, [int]0)))

$isKillOkFn = $engineType.GetMethod("IsBattleKill")
$isChainKillOkFn = $engineType.GetMethod("IsBattleChainKill")
$killFormulaOk = ([bool]$isKillOkFn.Invoke($null, @([int]5, [int]-5))) `
    -and ([bool]$isKillOkFn.Invoke($null, @([int]5, [int]-8))) `
    -and ([bool]$isKillOkFn.Invoke($null, @([int]1, [int]-1))) `
    -and ([bool]$isKillOkFn.Invoke($null, @([int]5, [int]::MinValue))) `
    -and (-not [bool]$isKillOkFn.Invoke($null, @([int]5, [int]-4))) `
    -and (-not [bool]$isKillOkFn.Invoke($null, @([int]5, [int]0))) `
    -and (-not [bool]$isKillOkFn.Invoke($null, @([int]5, [int]2))) `
    -and (-not [bool]$isKillOkFn.Invoke($null, @([int]0, [int]-3))) `
    -and (-not [bool]$isKillOkFn.Invoke($null, @([int]-1, [int]-2))) `
    -and ([bool]$isChainKillOkFn.Invoke($null, @([int]5, [int]-3, [int]-2))) `
    -and ([bool]$isChainKillOkFn.Invoke($null, @([int]5, [int]-1, [int]::MinValue))) `
    -and (-not [bool]$isChainKillOkFn.Invoke($null, @([int]5, [int]-3, [int]-1))) `
    -and (-not [bool]$isChainKillOkFn.Invoke($null, @([int]5, [int]-5, [int]-2))) `
    -and (-not [bool]$isChainKillOkFn.Invoke($null, @([int]5, [int]-2, [int]0))) `
    -and (-not [bool]$isChainKillOkFn.Invoke($null, @([int]0, [int]0, [int]-3)))
Assert-True ($dodgeFormulaOk -and $killFormulaOk) "CutInDecisionEngine 闪避、直接击杀与联携补刀击杀公式全边界（含 6v6、锁血存活、0伤害与防溢出）"

# 2) 四角色与场景无关双姿态（<char>_primary / <char>_intense）键映射 + 60张运行态贴图存在性 + 白名单作用域
$resolveCharFn = $engineType.GetMethod("ResolveCharacter")
$resolveNameFn = $engineType.GetMethod("ResolveDisplayName")
$resolveTrigNameFn = $engineType.GetMethod("ResolveTriggerName")
$resolveVariantFn = $engineType.GetMethod("ResolvePoseVariant")
$resolvePortraitFn = $engineType.GetMethod("ResolvePortraitKey")
$resolveLumFn = $engineType.GetMethod("ResolveLumKey")
$resolveShadowFn = $engineType.GetMethod("ResolveShadowKey")
$isScopeFn = $engineType.GetMethod("IsScopeEligible")

$mapOk = ($resolveCharFn.Invoke($null, @([int]308)) -eq $charEma) `
    -and ($resolveCharFn.Invoke($null, @([int]307)) -eq $charHiro) `
    -and ($resolveCharFn.Invoke($null, @([int]305)) -eq $charHanna) `
    -and ($resolveCharFn.Invoke($null, @([int]306)) -eq $charSherry) `
    -and ($resolveCharFn.Invoke($null, @([int]304)) -eq $charNone) `
    -and ($resolveNameFn.Invoke($null, @($charEma)) -eq "樱羽艾玛") `
    -and ($resolveNameFn.Invoke($null, @($charHiro)) -eq "二阶堂希罗") `
    -and ($resolveNameFn.Invoke($null, @($charHanna)) -eq "远野汉娜") `
    -and ($resolveNameFn.Invoke($null, @($charSherry)) -eq "橘雪莉") `
    -and ($resolveTrigNameFn.Invoke($null, @($trigKill)) -eq "战斗击杀") `
    -and ($resolveTrigNameFn.Invoke($null, @($trigDodge)) -eq "普通闪避") `
    -and ($resolveTrigNameFn.Invoke($null, @($trigCounter)) -eq "闪避反击") `
    -and ($resolveVariantFn.Invoke($null, @($trigKill)) -eq $varIntense) `
    -and ($resolveVariantFn.Invoke($null, @($trigDodge)) -eq $varPrimary) `
    -and ($resolveVariantFn.Invoke($null, @($trigCounter)) -eq $varIntense) `
    -and ($resolvePortraitFn.Invoke($null, @($charEma, $varPrimary, $false)) -eq "ema_primary") `
    -and ($resolvePortraitFn.Invoke($null, @($charEma, $varIntense, $false)) -eq "ema_intense") `
    -and ($resolvePortraitFn.Invoke($null, @($charEma, $varPrimary, $true)) -eq "ema_primary") `
    -and ($resolvePortraitFn.Invoke($null, @($charHiro, $varPrimary, $false)) -eq "hiro_primary") `
    -and ($resolvePortraitFn.Invoke($null, @($charHiro, $varIntense, $false)) -eq "hiro_intense") `
    -and ($resolvePortraitFn.Invoke($null, @($charHiro, $varPrimary, $true)) -eq "hiro_witch_primary") `
    -and ($resolvePortraitFn.Invoke($null, @($charHiro, $varIntense, $true)) -eq "hiro_witch_intense") `
    -and ($resolvePortraitFn.Invoke($null, @($charHanna, $varPrimary, $false)) -eq "hanna_primary") `
    -and ($resolvePortraitFn.Invoke($null, @($charHanna, $varIntense, $true)) -eq "hanna_intense") `
    -and ($resolvePortraitFn.Invoke($null, @($charSherry, $varPrimary, $false)) -eq "sherry_primary") `
    -and ($resolvePortraitFn.Invoke($null, @($charSherry, $varIntense, $true)) -eq "sherry_intense") `
    -and ($resolveLumFn.Invoke($null, @($charEma, $varPrimary, $true)) -eq "ema_lum") `
    -and ($resolveLumFn.Invoke($null, @($charHiro, $varIntense, $false)) -eq "hiro_lum") `
    -and ($resolveLumFn.Invoke($null, @($charHiro, $varPrimary, $true)) -eq "hiro_witch_lum") `
    -and ($resolveLumFn.Invoke($null, @($charHiro, $varIntense, $true)) -eq "hiro_witch_lum") `
    -and ($resolveLumFn.Invoke($null, @($charHanna, $varPrimary, $false)) -eq "hanna_primary_lum") `
    -and ($resolveLumFn.Invoke($null, @($charHanna, $varIntense, $false)) -eq "hanna_intense_lum") `
    -and ($resolveLumFn.Invoke($null, @($charSherry, $varPrimary, $false)) -eq "sherry_primary_lum") `
    -and ($resolveLumFn.Invoke($null, @($charSherry, $varIntense, $false)) -eq "sherry_intense_lum") `
    -and ($resolveShadowFn.Invoke($null, @($charEma, $varPrimary, $true)) -eq "ema_shadow") `
    -and ($resolveShadowFn.Invoke($null, @($charHiro, $varIntense, $false)) -eq "hiro_shadow") `
    -and ($resolveShadowFn.Invoke($null, @($charHiro, $varPrimary, $true)) -eq "hiro_witch_shadow") `
    -and ($resolveShadowFn.Invoke($null, @($charHiro, $varIntense, $true)) -eq "hiro_witch_shadow") `
    -and ($resolveShadowFn.Invoke($null, @($charHanna, $varPrimary, $false)) -eq "hanna_primary_shadow") `
    -and ($resolveShadowFn.Invoke($null, @($charHanna, $varIntense, $false)) -eq "hanna_intense_shadow") `
    -and ($resolveShadowFn.Invoke($null, @($charSherry, $varPrimary, $false)) -eq "sherry_primary_shadow") `
    -and ($resolveShadowFn.Invoke($null, @($charSherry, $varIntense, $false)) -eq "sherry_intense_shadow")

$dataDir = Join-Path $repoRoot "mods\ManosabaRefuteCutInMod\data"
$assetsOk = (Test-Path -LiteralPath (Join-Path $dataDir "white.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "kirakira.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "shared_glass_lum.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "shared_glass_kira.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "hiro_glass_lum.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "ema_glass_kira.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "witch_butterfly_0.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "witch_butterfly_1.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "witch_butterfly_2.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "witch_butterfly_3.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "witch_spark.png")) `
    -and (Test-Path -LiteralPath (Join-Path $dataDir "witch_glow.png"))
foreach ($pair in @(@($charEma, "ema_"), @($charHiro, "hiro_"), @($charHanna, "hanna_"), @($charSherry, "sherry_"))) {
    $cVal = $pair[0]; $pfx = $pair[1]
    foreach ($suf in @("bg", "glass_001", "glass_002", "glass_003", "frag_001", "frag_002")) {
        if (-not (Test-Path -LiteralPath (Join-Path $dataDir ($pfx + $suf + ".png")))) { $assetsOk = $false }
    }
    foreach ($v in @($varPrimary, $varIntense)) {
        foreach ($wf in @($false, $true)) {
            foreach ($fn in @($resolvePortraitFn, $resolveLumFn, $resolveShadowFn)) {
                $k = [string]$fn.Invoke($null, @($cVal, $v, $wf))
                if ([string]::IsNullOrEmpty($k) -or -not (Test-Path -LiteralPath (Join-Path $dataDir ($k + ".png")))) { $assetsOk = $false }
            }
        }
    }
}

$scopeOk = ([bool]$isScopeFn.Invoke($null, @($true, $true, $true, $false, $false))) `
    -and (-not [bool]$isScopeFn.Invoke($null, @($false, $true, $true, $false, $false))) `
    -and (-not [bool]$isScopeFn.Invoke($null, @($true, $false, $true, $false, $false))) `
    -and (-not [bool]$isScopeFn.Invoke($null, @($true, $true, $false, $false, $false))) `
    -and (-not [bool]$isScopeFn.Invoke($null, @($true, $true, $true, $true, $false))) `
    -and (-not [bool]$isScopeFn.Invoke($null, @($true, $true, $true, $false, $true)))
Assert-True ($mapOk -and $assetsOk -and $scopeOk) "四角色(305~308)/希罗魔女化双态贴图键映射、60张运行态贴图存在性与白名单作用域隔离"

# 3) 单一收口三场景裁决：闪避、闪避反击、战斗击杀、反击后接击杀（含复用 BattleId）及全部非法边界拦截
$eng = [Activator]::CreateInstance($engineType)
$tryEval = $engineType.GetMethod("TryEvaluateResolution")
$obsSync = $engineType.GetMethod("ObserveReconnectSync")

function New-Snap([long]$bid, [long]$aid, [int]$ahero, [int]$apt, [long]$did, [int]$dhero, [bool]$dodge, [int]$preHp, [int]$incHp, [bool]$isEnd, [int]$diceRes, [bool]$cnt, [long]$chainAtkId = 0, [int]$chainDmg = 0) {
    return [Activator]::CreateInstance($resSnapType, @($bid, $aid, $ahero, $apt, $did, $dhero, $dodge, $preHp, $incHp, $chainAtkId, $chainDmg, $isEnd, $diceRes, $cnt))
}

# 非结算包 IsEnd=false -> 拦截
$sNotEnd = New-Snap 1001 900 101 4 100 308 $true 10 0 $false 5 $false
$fNotEnd = [bool]$tryEval.Invoke($eng, [object[]]@($sNotEnd, $false, [int]0, $true, [int]308, $false, [int]0, $null))

# Battle 1001: Ema 普通闪避成功 (Primary) + 同回合重包去重
$s1001 = New-Snap 1001 900 101 4 100 308 $true 10 0 $true 5 $false
$a1001 = [object[]]@($s1001, $false, [int]0, $true, [int]308, $false, [int]0, $null)
$f1001 = [bool]$tryEval.Invoke($eng, $a1001)
$t1001 = $a1001[7]
$f1001Dup = [bool]$tryEval.Invoke($eng, [object[]]@($s1001, $false, [int]0, $true, [int]308, $false, [int]0, $null))

# Battle 1002: Hiro 闪避反击成功 (Intense, 6 vs 6)
$s1002 = New-Snap 1002 900 101 6 100 307 $true 10 0 $true 6 $true
$a1002 = [object[]]@($s1002, $false, [int]0, $true, [int]307, $false, [int]0, $null)
$f1002 = [bool]$tryEval.Invoke($eng, $a1002)
$t1002 = $a1002[7]

# Battle 1007: Hanna(305) 普通闪避成功；Battle 1008: Sherry(306) 闪避反击成功
$s1007 = New-Snap 1007 900 101 3 100 305 $true 10 0 $true 5 $false
$a1007 = [object[]]@($s1007, $false, [int]0, $true, [int]305, $false, [int]0, $null)
$f1007 = [bool]$tryEval.Invoke($eng, $a1007)
$t1007 = $a1007[7]

$s1008 = New-Snap 1008 900 101 4 100 306 $true 10 0 $true 6 $true
$a1008 = [object[]]@($s1008, $false, [int]0, $true, [int]306, $false, [int]0, $null)
$f1008 = [bool]$tryEval.Invoke($eng, $a1008)
$t1008 = $a1008[7]

# Battle 1010: Ema 战斗击杀（对方选防御，战前 HP=4，IncHp=-6）-> Kill / Intense
$sKillEma = New-Snap 1010 100 308 6 900 101 $false 4 -6 $true 0 $false
$aKillEma = [object[]]@($sKillEma, $true, [int]308, $false, [int]0, $false, [int]0, $null)
$fKillEma = [bool]$tryEval.Invoke($eng, $aKillEma)
$tKillEma = $aKillEma[7]

# Battle 1011: Hanna 战斗击杀（对方闪避失败，Dodge=true 但 IncHp=-5 致死；primaryAtkHeroId=0 回退到 snap.AttackerHeroId）-> Kill / Intense
$sKillHanna = New-Snap 1011 100 305 5 901 201 $true 5 -5 $true 0 $false
$aKillHanna = [object[]]@($sKillHanna, $true, [int]0, $false, [int]0, $false, [int]0, $null)
$fKillHanna = [bool]$tryEval.Invoke($eng, $aKillHanna)
$tKillHanna = $aKillHanna[7]

# Battle 1012: 队友主攻打残(5 -> -3 残2)，本机 Sherry(306) 联携追击补刀致死(-2) -> Kill / Intense
$sChainKill = New-Snap 1012 200 305 4 902 501 $false 5 -3 $true 0 $false 100 -2
$aChainKill = [object[]]@($sChainKill, $false, [int]0, $false, [int]0, $true, [int]306, $null)
$fChainKill = [bool]$tryEval.Invoke($eng, $aChainKill)
$tChainKill = $aChainKill[7]
$fChainKillDup = [bool]$tryEval.Invoke($eng, [object[]]@($sChainKill, $false, [int]0, $false, [int]0, $true, [int]306, $null))

# Battle 1013: 本机主攻未击杀(5 -> -3)，队友联携补刀(-3) -> 本机不抢队友联携击杀
$sTeammateChain = New-Snap 1013 100 308 4 902 501 $false 5 -3 $true 0 $false 200 -3
$fTeammateChain = [bool]$tryEval.Invoke($eng, [object[]]@($sTeammateChain, $true, [int]308, $false, [int]0, $false, [int]0, $null))

# 闪避反击后接反击击杀：
# 场景 A（新 BattleId 2001 -> 2002）
$sR1A = New-Snap 2001 900 101 4 100 306 $true 10 0 $true 6 $true
$aR1A = [object[]]@($sR1A, $false, [int]0, $true, [int]306, $false, [int]0, $null)
$fR1A = [bool]$tryEval.Invoke($eng, $aR1A)
$sR2A = New-Snap 2002 100 306 5 900 101 $false 3 -5 $true 0 $false
$aR2A = [object[]]@($sR2A, $true, [int]306, $false, [int]0, $false, [int]0, $null)
$fR2A = [bool]$tryEval.Invoke($eng, $aR2A)

# 场景 B（服务端复用同一 BattleId 2003，第二回合攻防互换仍正常触发击杀，重复派发同回合仍拦截）
$sR1B = New-Snap 2003 900 101 4 100 307 $true 10 0 $true 6 $true
$aR1B = [object[]]@($sR1B, $false, [int]0, $true, [int]307, $false, [int]0, $null)
$fR1B = [bool]$tryEval.Invoke($eng, $aR1B)
$sR2B = New-Snap 2003 100 307 6 900 101 $false 4 -4 $true 0 $false
$aR2B = [object[]]@($sR2B, $true, [int]307, $false, [int]0, $false, [int]0, $null)
$fR2B = [bool]$tryEval.Invoke($eng, $aR2B)
$fR2BDup = [bool]$tryEval.Invoke($eng, [object[]]@($sR2B, $true, [int]307, $false, [int]0, $false, [int]0, $null))

# 各类拦截边界：非致死伤害 / 锁血残1 / 闪避免伤0伤害 / 自伤(atk==def) / 对手互打 / 非联动角色 / 清零 defendDiceResult
$fNonLethal = [bool]$tryEval.Invoke($eng, [object[]]@((New-Snap 1020 100 308 5 900 101 $false 5 -4 $true 0 $false), $true, [int]308, $false, [int]0, $false, [int]0, $null))
$fZeroDmg = [bool]$tryEval.Invoke($eng, [object[]]@((New-Snap 1021 100 308 5 900 101 $true 5 0 $true 0 $false), $true, [int]308, $false, [int]0, $false, [int]0, $null))
$fSelfKill = [bool]$tryEval.Invoke($eng, [object[]]@((New-Snap 1022 100 308 5 100 308 $false 3 -5 $true 0 $false), $true, [int]308, $false, [int]0, $false, [int]0, $null))
$fOtherBattle = [bool]$tryEval.Invoke($eng, [object[]]@((New-Snap 1023 900 308 5 901 307 $false 3 -5 $true 0 $false), $false, [int]308, $false, [int]307, $false, [int]0, $null))
$fNonCollabKill = [bool]$tryEval.Invoke($eng, [object[]]@((New-Snap 1024 100 101 5 900 102 $false 3 -5 $true 0 $false), $true, [int]101, $false, [int]0, $false, [int]0, $null))
$fDefendNoDodge = [bool]$tryEval.Invoke($eng, [object[]]@((New-Snap 1025 900 101 2 100 308 $false 10 0 $true 6 $true), $false, [int]0, $true, [int]308, $false, [int]0, $null))
$fZeroDice = [bool]$tryEval.Invoke($eng, [object[]]@((New-Snap 1026 900 101 2 100 308 $true 10 0 $true 0 $true), $false, [int]0, $true, [int]308, $false, [int]0, $null))

$fsmOk = (-not $fNotEnd) `
    -and $f1001 -and ($t1001.Character -eq $charEma) -and ($t1001.Kind -eq $trigDodge) -and ($t1001.Variant -eq $varPrimary) -and (-not $f1001Dup) `
    -and $f1002 -and ($t1002.Character -eq $charHiro) -and ($t1002.Kind -eq $trigCounter) -and ($t1002.Variant -eq $varIntense) `
    -and $f1007 -and ($t1007.Character -eq $charHanna) -and ($t1007.Kind -eq $trigDodge) -and ($t1007.Variant -eq $varPrimary) `
    -and $f1008 -and ($t1008.Character -eq $charSherry) -and ($t1008.Kind -eq $trigCounter) -and ($t1008.Variant -eq $varIntense) `
    -and $fKillEma -and ($tKillEma.Character -eq $charEma) -and ($tKillEma.Kind -eq $trigKill) -and ($tKillEma.Variant -eq $varIntense) `
    -and $fKillHanna -and ($tKillHanna.Character -eq $charHanna) -and ($tKillHanna.Kind -eq $trigKill) -and ($tKillHanna.Variant -eq $varIntense) `
    -and $fChainKill -and ($tChainKill.Character -eq $charSherry) -and ($tChainKill.Kind -eq $trigKill) -and ($tChainKill.Variant -eq $varIntense) -and (-not $fChainKillDup) `
    -and (-not $fTeammateChain) `
    -and $fR1A -and ($aR1A[7].Kind -eq $trigCounter) -and ($aR1A[7].Variant -eq $varIntense) -and $fR2A -and ($aR2A[7].Kind -eq $trigKill) -and ($aR2A[7].Variant -eq $varIntense) `
    -and $fR1B -and ($aR1B[7].Kind -eq $trigCounter) -and ($aR1B[7].Variant -eq $varIntense) -and $fR2B -and ($aR2B[7].Kind -eq $trigKill) -and ($aR2B[7].Variant -eq $varIntense) -and (-not $fR2BDup) `
    -and (-not $fNonLethal) -and (-not $fZeroDmg) -and (-not $fSelfKill) -and (-not $fOtherBattle) -and (-not $fNonCollabKill) -and (-not $fDefendNoDodge) -and (-not $fZeroDice)
Assert-True $fsmOk "CutInDecisionEngine 四角色三场景单点收口、联携补刀击杀、反击接击杀（新/复用 BattleId）与全非法边界拦截"

# 4) SyncRoomS2C 重连同步：已结束战斗抑制回放（精确回合、联携回合及全 BattleId 兜底），进行中战斗放行后续正常结算
$eng2 = [Activator]::CreateInstance($engineType)
[void]$obsSync.Invoke($eng2, @([long]3001, $true, [long]900, [long]100))
$s3001 = New-Snap 3001 900 101 3 100 308 $true 10 0 $true 6 $false
$fRecEnded = [bool]$tryEval.Invoke($eng2, [object[]]@($s3001, $false, [int]0, $true, [int]308, $false, [int]0, $null))

[void]$obsSync.Invoke($eng2, @([long]3006, $true, [long]200, [long]902))
$s3006 = New-Snap 3006 200 305 4 902 501 $false 5 -3 $true 0 $false 100 -2
$fRecChainEnded = [bool]$tryEval.Invoke($eng2, [object[]]@($s3006, $false, [int]0, $false, [int]0, $true, [int]306, $null))

[void]$obsSync.Invoke($eng2, @([long]3005, $true, [long]0, [long]0))
$s3005 = New-Snap 3005 100 308 6 900 101 $false 4 -6 $true 0 $false
$fRecWhole = [bool]$tryEval.Invoke($eng2, [object[]]@($s3005, $true, [int]308, $false, [int]0, $false, [int]0, $null))

[void]$obsSync.Invoke($eng2, @([long]3002, $false, [long]900, [long]100))
$s3002 = New-Snap 3002 900 101 4 100 307 $true 10 0 $true 5 $false
$a3002 = [object[]]@($s3002, $false, [int]0, $true, [int]307, $false, [int]0, $null)
$fRecLive = [bool]$tryEval.Invoke($eng2, $a3002)
Assert-True ((-not $fRecEnded) -and (-not $fRecChainEnded) -and (-not $fRecWhole) -and $fRecLive -and ($a3002[7].Character -eq $charHiro) -and ($a3002[7].Kind -eq $trigDodge)) "SyncRoomS2C 重连已结束战斗（含联携回合）抑制与进行中战斗正常触发"

# 5) Timeline 求值器：仅保留 2.20s 战斗紧凑版、双白闪、玻璃三态、碎片星光、退场归零与 32:9 超宽屏铺满
$pacingRemoved = ($asm.GetType("ManosabaRefuteCutInMod.CutInPacingMode") -eq $null)
$durVal = [single]$evalType.GetField("DurationSec").GetRawConstantValue()
$mapTimeFn = $evalType.GetMethod("MapDisplayTimeToTimeline")
$evalFrameFn = $evalType.GetMethod("EvaluateFrame")
$tMap0 = [single]$mapTimeFn.Invoke($null, @([single]0.0))
$tMapMid = [single]$mapTimeFn.Invoke($null, @([single]1.68))
$tMapEnd = [single]$mapTimeFn.Invoke($null, @([single]2.20))
$tMapNan = [single]$mapTimeFn.Invoke($null, @([single]::NaN))

$spArr = [Array]::CreateInstance($sparkleType, 24)
$frFlash1 = $evalFrameFn.Invoke($null, @($charEma, [single]0.05, [single]1920, [single]1080, $spArr, $false))
$frIntact = $evalFrameFn.Invoke($null, @($charEma, [single]0.55, [single]1920, [single]1080, $spArr, $false))
$frCrack = $evalFrameFn.Invoke($null, @($charHiro, [single]1.10, [single]1920, [single]1080, $spArr, $false))
$frFlash2 = $evalFrameFn.Invoke($null, @($charHiro, [single]1.3333, [single]1920, [single]1080, $spArr, $false))
$frPeak = $evalFrameFn.Invoke($null, @($charHiro, [single]1.85, [single]1920, [single]1080, $spArr, $false))
$frHiroWitch = $evalFrameFn.Invoke($null, @($charHiro, [single]1.85, [single]1920, [single]1080, $spArr, $true))
$frEmaWitchIgnored = $evalFrameFn.Invoke($null, @($charEma, [single]0.55, [single]1920, [single]1080, $spArr, $true))
$frHanna = $evalFrameFn.Invoke($null, @($charHanna, [single]1.56, [single]1920, [single]1080, $spArr, $false))
$frSherry = $evalFrameFn.Invoke($null, @($charSherry, [single]1.56, [single]1920, [single]1080, $spArr, $false))
$activeSparkles = 0
for ($si = 0; $si -lt $spArr.Length; $si++) { if ($spArr[$si].Visible) { $activeSparkles++ } }
$frEnd = $evalFrameFn.Invoke($null, @($charEma, [single]3.333, [single]1920, [single]1080, $spArr, $false))
$frUltrawide = $evalFrameFn.Invoke($null, @($charEma, [single]1.85, [single]3840, [single]1080, $spArr, $false))
$ppwFn = $evalType.GetMethod("ComputePixelsPerWorldUnit")
$ppwNan = [single]$ppwFn.Invoke($null, @([single]::NaN, [single]1080))
$ppwInf = [single]$ppwFn.Invoke($null, @([single]1920, [single]::PositiveInfinity))
$frNan = $evalFrameFn.Invoke($null, @($charEma, [single]::NaN, [single]::PositiveInfinity, [single]::NaN, $spArr, $false))
$frNone = $evalFrameFn.Invoke($null, @($charNone, [single]1.56, [single]1920, [single]1080, $spArr, $false))
$noneSparklesCleared = $true
for ($si = 0; $si -lt $spArr.Length; $si++) { if ($spArr[$si].Visible) { $noneSparklesCleared = $false } }

$stIntact = [Enum]::Parse($glassStageEnum, "Intact001")
$stCrack = [Enum]::Parse($glassStageEnum, "Cracked002")
$stShatter = [Enum]::Parse($glassStageEnum, "Shattered003")

$witchGeoOk = $frHiroWitch.CharPortrait.Visible -and $frHiroWitch.CharLum.Visible -and $frHiroWitch.CharShadow.Visible `
    -and ($frHiroWitch.CharPortrait.CenterY -lt $frPeak.CharPortrait.CenterY) `
    -and ($frHiroWitch.CharPortrait.CenterX -gt $frPeak.CharPortrait.CenterX) `
    -and ($frHiroWitch.CharLum.Height -gt $frHiroWitch.CharPortrait.Height) `
    -and ([Math]::Abs($frEmaWitchIgnored.CharPortrait.CenterX - $frIntact.CharPortrait.CenterX) -lt 0.001) `
    -and ([Math]::Abs($frEmaWitchIgnored.CharPortrait.CenterY - $frIntact.CharPortrait.CenterY) -lt 0.001)

$customGeoOk = $frHanna.CharPortrait.Visible -and $frHanna.CharLum.Visible -and $frHanna.CharShadow.Visible -and $frHanna.Frag001.Visible `
    -and ($frHanna.CharLum.Height -gt $frHanna.CharPortrait.Height) `
    -and ($frHanna.CharLum.Alpha -gt 0.40) -and ($frHanna.CharLum.Alpha -le 0.56) `
    -and ($frHanna.CharShadow.CenterX -lt $frHanna.CharPortrait.CenterX) `
    -and $frSherry.CharPortrait.Visible -and $frSherry.CharLum.Visible -and $frSherry.CharShadow.Visible -and $frSherry.Frag001.Visible `
    -and ($frSherry.CharLum.Height -gt $frSherry.CharPortrait.Height) `
    -and ($frSherry.CharLum.Alpha -gt 0.40) -and ($frSherry.CharLum.Alpha -le 0.56) `
    -and ($frSherry.CharShadow.CenterX -lt $frSherry.CharPortrait.CenterX) `
    -and ([Math]::Abs($frSherry.CharPortrait.Width - $frSherry.CharPortrait.Height) -lt 1.0) `
    -and $witchGeoOk `
    -and (-not $frNone.CharPortrait.Visible) -and ($frNone.BgAlpha -eq 0.0) -and $noneSparklesCleared

$tlOk = $pacingRemoved -and ([Math]::Abs($durVal - 2.200) -lt 0.001) `
    -and ($tMap0 -eq 0.0) -and ([Math]::Abs($tMapMid - 1.68) -lt 0.001) -and ([Math]::Abs($tMapEnd - 3.333) -lt 0.001) -and ($tMapNan -eq 0.0) `
    -and ($frFlash1.WhiteFlashAlpha -ge 0.99) -and ($frFlash2.WhiteFlashAlpha -ge 0.99) `
    -and ($frIntact.GlassStage -eq $stIntact) -and ($frCrack.GlassStage -eq $stCrack) -and ($frPeak.GlassStage -eq $stShatter) `
    -and $frPeak.CharPortrait.Visible -and $frPeak.Frag002.Visible -and ($activeSparkles -gt 0) `
    -and $customGeoOk `
    -and (-not $frEnd.CharPortrait.Visible) -and ($frEnd.BgAlpha -le 0.001) `
    -and ($frUltrawide.GlassBanner.Width -ge 3840.0) `
    -and ($ppwNan -eq 1.0) -and ($ppwInf -eq 1.0) `
    -and (-not [single]::IsNaN($frNan.TimelineSec)) -and (-not [single]::IsNaN($frNan.BgAlpha)) -and (-not [single]::IsNaN($frNan.GlassBanner.Width))
Assert-True $tlOk ("CutInTimelineEvaluator 紧凑独占时间轴(2.20s)、四角色+希罗魔女化防顶角几何、双白闪、玻璃三态、星光({0}颗)、32:9 铺满与 NaN 防呆" -f $activeSparkles)

# 5.5) 魔女化希罗三组专属粒子（火星 / 暗红氛围光晕 / 黑红振翅蝴蝶）确定性求值、退场连续性、全槽激活与异常防呆
$evalWitchFn = $evalType.GetMethod("EvaluateWitchParticles")
$wfArr = [Array]::CreateInstance($witchPartType, 40)
$wgArr = [Array]::CreateInstance($witchPartType, 8)
$wbArr = [Array]::CreateInstance($witchPartType, 14)
[void]$evalWitchFn.Invoke($null, @([single]1.65, [single]1.65, [single]1920, [single]1080, $wfArr, $wgArr, $wbArr))

$activeFire = 0; $activeGlow = 0; $activeBf = 0; $partRangeOk = $true
for ($i = 0; $i -lt $wfArr.Length; $i++) {
    if ($wfArr[$i].Visible) {
        $activeFire++
        if ($wfArr[$i].Width -le 0 -or $wfArr[$i].Height -le 0 -or $wfArr[$i].Alpha -le 0 -or $wfArr[$i].Alpha -gt 1) { $partRangeOk = $false }
    }
}
for ($i = 0; $i -lt $wgArr.Length; $i++) {
    if ($wgArr[$i].Visible) {
        $activeGlow++
        if ($wgArr[$i].Alpha -le 0 -or $wgArr[$i].Alpha -gt 0.30 -or $wgArr[$i].R -le $wgArr[$i].G) { $partRangeOk = $false }
    }
}
for ($i = 0; $i -lt $wbArr.Length; $i++) {
    if ($wbArr[$i].Visible) {
        $activeBf++
        if ($wbArr[$i].FrameIndex -lt 0 -or $wbArr[$i].FrameIndex -gt 3 -or $wbArr[$i].G -ne 0 -or $wbArr[$i].B -ne 0) { $partRangeOk = $false }
    }
}

# 验证全部 14 个蝴蝶槽在 [0..2.20s] 内均至少激活一次（无死槽），且 Grow[0..1] 在入场前(t<0.0833)与退场后(t>3.1667)均不可见（防横向瞬移）
$bfEverVis = New-Object bool[] 14
for ($ms = 0; $ms -le 220; $ms += 2) {
    $ptScan = [single]($ms / 100.0)
    $tlScan = [single]$mapTimeFn.Invoke($null, @($ptScan))
    [void]$evalWitchFn.Invoke($null, @($ptScan, $tlScan, [single]1920, [single]1080, $wfArr, $wgArr, $wbArr))
    for ($bi = 0; $bi -lt 14; $bi++) { if ($wbArr[$bi].Visible) { $bfEverVis[$bi] = $true } }
}
$allBfSlotsUsed = ($bfEverVis -notcontains $false)

[void]$evalWitchFn.Invoke($null, @([single]0.05, [single]0.05, [single]1920, [single]1080, $wfArr, $wgArr, $wbArr))
$growPreEntryOff = (-not $wgArr[0].Visible) -and (-not $wgArr[1].Visible)
[void]$evalWitchFn.Invoke($null, @([single]2.11, [single]3.1723, [single]1920, [single]1080, $wfArr, $wgArr, $wbArr))
$growPostExitOff = (-not $wgArr[0].Visible) -and (-not $wgArr[1].Visible)

# 退场末端 (timeline=3.333) 与各类非法输入（NaN/Inf/小画布/null缓冲）必须安全清零不抛异常
[void]$evalWitchFn.Invoke($null, @([single]2.20, [single]3.333, [single]1920, [single]1080, $wfArr, $wgArr, $wbArr))
$endCleared = $true
foreach ($arr in @($wfArr, $wgArr, $wbArr)) { for ($i = 0; $i -lt $arr.Length; $i++) { if ($arr[$i].Visible) { $endCleared = $false } } }

$badInputsCleared = $true
foreach ($bad in @(
    @([single]::NaN, [single]1.65, [single]1920, [single]1080),
    @([single]1.65, [single]::NaN, [single]1920, [single]1080),
    @([single]1.65, [single]::PositiveInfinity, [single]1920, [single]1080),
    @([single]1.65, [single]1.65, [single]1, [single]1080)
)) {
    [void]$evalWitchFn.Invoke($null, @([single]1.65, [single]1.65, [single]1920, [single]1080, $wfArr, $wgArr, $wbArr))
    [void]$evalWitchFn.Invoke($null, @($bad[0], $bad[1], $bad[2], $bad[3], $wfArr, $wgArr, $wbArr))
    foreach ($arr in @($wfArr, $wgArr, $wbArr)) { for ($i = 0; $i -lt $arr.Length; $i++) { if ($arr[$i].Visible) { $badInputsCleared = $false } } }
}
[void]$evalWitchFn.Invoke($null, @([single]1.65, [single]1.65, [single]1920, [single]1080, $null, $null, $null))

Assert-True ($activeFire -gt 0 -and $activeGlow -gt 0 -and $activeBf -gt 0 -and $partRangeOk -and $allBfSlotsUsed -and $growPreEntryOff -and $growPostExitOff -and $endCleared -and $badInputsCleared) ("EvaluateWitchParticles 火星({0})/暗红光晕({1})/黑红蝴蝶({2})求值、14槽全激活、Grow入退场防瞬移与全异常防呆" -f $activeFire, $activeGlow, $activeBf)

# 6) ModConfigModel：精简旧键验证、12 项分角色分触发开关路由、总开关覆盖与浮点钳位
$cfg = [Activator]::CreateInstance($cfgType)
$isTrigFn = $cfgType.GetMethod("IsTriggerEnabled")
$shouldWitchFn = $cfgType.GetMethod("ShouldUseWitchForm")
$clampFn = $cfgType.GetMethod("ClampFloat", [System.Reflection.BindingFlags]"NonPublic,Static")
$removedOldProps = ($cfgType.GetProperty("PacingMode") -eq $null) `
    -and ($cfgType.GetProperty("ResolvedPacingMode") -eq $null) `
    -and ($cfgType.GetProperty("EnableAudio") -eq $null) `
    -and ($cfgType.GetMethod("ParsePacingMode") -eq $null)

$witchDefaultOff = (-not [bool]$cfgType.GetProperty("HiroWitchPortraitEnabled").GetValue($cfg)) `
    -and (-not [bool]$shouldWitchFn.Invoke($cfg, @($charHiro))) `
    -and (-not [bool]$shouldWitchFn.Invoke($cfg, @($charEma)))
$cfgType.GetProperty("HiroWitchPortraitEnabled").SetValue($cfg, $true)
$witchToggleScoped = ([bool]$shouldWitchFn.Invoke($cfg, @($charHiro))) `
    -and (-not [bool]$shouldWitchFn.Invoke($cfg, @($charEma))) `
    -and (-not [bool]$shouldWitchFn.Invoke($cfg, @($charHanna))) `
    -and (-not [bool]$shouldWitchFn.Invoke($cfg, @($charSherry))) `
    -and (-not [bool]$shouldWitchFn.Invoke($cfg, @($charNone)))
$cfgType.GetProperty("HiroWitchPortraitEnabled").SetValue($cfg, $false)

$allDefaultOn = $true
foreach ($c in @($charEma, $charHiro, $charSherry, $charHanna)) {
    foreach ($k in @($trigKill, $trigDodge, $trigCounter)) {
        if (-not [bool]$isTrigFn.Invoke($cfg, @($c, $k))) { $allDefaultOn = $false }
    }
}
$noneBlocked = (-not [bool]$isTrigFn.Invoke($cfg, @($charNone, $trigKill))) -and (-not [bool]$isTrigFn.Invoke($cfg, @($charEma, $trigNone)))

# 单独关闭每项子开关并确认精确隔离
$perSwitchOk = $true
$switchMatrix = @(
    @("EmaKillEnabled", $charEma, $trigKill),
    @("EmaDodgeEnabled", $charEma, $trigDodge),
    @("EmaCounterEnabled", $charEma, $trigCounter),
    @("HiroKillEnabled", $charHiro, $trigKill),
    @("HiroDodgeEnabled", $charHiro, $trigDodge),
    @("HiroCounterEnabled", $charHiro, $trigCounter),
    @("SherryKillEnabled", $charSherry, $trigKill),
    @("SherryDodgeEnabled", $charSherry, $trigDodge),
    @("SherryCounterEnabled", $charSherry, $trigCounter),
    @("HannaKillEnabled", $charHanna, $trigKill),
    @("HannaDodgeEnabled", $charHanna, $trigDodge),
    @("HannaCounterEnabled", $charHanna, $trigCounter)
)
foreach ($row in $switchMatrix) {
    $prop = $cfgType.GetProperty($row[0])
    $prop.SetValue($cfg, $false)
    if ([bool]$isTrigFn.Invoke($cfg, @($row[1], $row[2]))) { $perSwitchOk = $false }
    $prop.SetValue($cfg, $true)
    if (-not [bool]$isTrigFn.Invoke($cfg, @($row[1], $row[2]))) { $perSwitchOk = $false }
}

# 总开关关闭时所有子项必须返回 false
$cfgType.GetProperty("Enabled").SetValue($cfg, $false)
$masterOffBlocksAll = (-not [bool]$isTrigFn.Invoke($cfg, @($charEma, $trigKill))) `
    -and (-not [bool]$isTrigFn.Invoke($cfg, @($charHiro, $trigDodge))) `
    -and (-not [bool]$isTrigFn.Invoke($cfg, @($charSherry, $trigCounter))) `
    -and (-not [bool]$isTrigFn.Invoke($cfg, @($charHanna, $trigKill)))

$clampOk = ($clampFn.Invoke($null, @([single]::NaN, [single]0.0, [single]1.0, [single]0.4)) -eq [single]0.4) `
    -and ($clampFn.Invoke($null, @([single]0.0, [single]0.0, [single]1.0, [single]0.4)) -eq [single]0.0) `
    -and ($clampFn.Invoke($null, @([single]9.9, [single]0.5, [single]2.0, [single]1.0)) -eq [single]2.0)

Assert-True ($removedOldProps -and $witchDefaultOff -and $witchToggleScoped -and $allDefaultOn -and $noneBlocked -and $perSwitchOk -and $masterOffBlocksAll -and $clampOk) "ModConfigModel 移除旧键、希罗魔女化默认关闭与仅限希罗隔离、12 项分角色分触发开关路由、总开关阻断与浮点钳位"
