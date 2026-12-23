# FemmeSouleMoveMod 关键纯逻辑回归用例（由 scripts/test-logic.ps1 自动加载）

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
            $embedDepth = ($cx - $pose.X) * $pose.NormalX + ($cy - $pose.Y) * $pose.NormalY
            if ($embedDepth -lt 1.4) {
                $cornerGapOk = $false
                $cornerFailDetail = "phase=$phase seg=$seg u=$u embedDepth=$embedDepth"
                break
            }
        }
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
