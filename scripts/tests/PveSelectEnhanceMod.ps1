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
