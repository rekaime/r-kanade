using System;

namespace FemmeSouleMoveMod
{
    /// <summary>
    /// 零 Unity 依赖的视口边缘圆角巡游 + 果冻蠕动运动学引擎（1:1 复刻原 GIF 移动动画效果）。
    ///
    /// 坐标系约定（与 uGUI 左下角锚点 Canvas 1:1 一致）：
    /// - 视口为 [0, W] × [0, H]，原点 (0, 0) 在左下角，+X 向右，+Y 向上；
    /// - 贴图以底边中点 (0.5, 0) 为枢轴（Pivot），0° 时头顶朝 +Y（向上）贴于底边；
    /// - RotationDeg 为逆时针旋转角度（度），头顶指向视口内部的单位法向为 n(θ) = (-sin θ, cos θ)。
    ///
    /// 动画与「贴图底部与视口角零空缺」硬保证：
    /// 1) 果冻挤压拉伸（scaleX / scaleY 反向弹性）+ 步态轻晃倾角 + 一拱一拱脉冲前进速度（整周期积分均值严格 = 1.0）；
    /// 2) 有效圆角半径 R_eff 自动按最窄挤压宽度（baseHalfW * minScaleX）钳位；
    /// 3) 直边处自动按 |sin(Δθ)| * b_cur 补偿歪头翘角，保证底边始终贴紧视口边；
    /// 4) 圆角处采用两步解析压深：先保证视口直角点 C 位于贴图底边内部至少 EdgeEmbedPx，再检验当前缩放与倾角下的
    ///    贴图底边两端点是否浮入视口内部并精确补压，确保全周期、全角度严格零空缺、零断口。
    /// </summary>
    public static class ViewportEdgeOrbit
    {
        public const float EdgeEmbedPx = 1.5f;
        public const float BaseWidthSafetyMarginPx = 1.5f;
        public const float SquashXAmplitude = 0.06f;
        public const float StretchYAmplitude = 0.11f;
        public const float SpeedPulseAmplitude = 0.35f;
        public const float HeadSwayDegAmplitude = 4.5f;
        public const float DodgeOuterRadiusFactor = 1.65f;
        public const float DodgeInnerRadiusFactor = 0.55f;
        public const float DodgeMaxOuterRadiusViewportRatio = 0.35f;
        public const float DodgeRiseRate = 14.0f;
        public const float DodgeFallRate = 3.2f;
        public const float DodgeMaxCadenceMultiplier = 2.4f;
        public const float PointerRimMarginPx = 6.0f;
        public const float PointerRimMoveThresholdPx = 1.5f;
        public const float PointerRimIdleTimeoutSec = 1.2f;

        private const float HalfPi = (float)(Math.PI * 0.5);
        private const float TwoPi = (float)(Math.PI * 2.0);
        private const float RadToDeg = (float)(180.0 / Math.PI);
        private const float DegToRad = (float)(Math.PI / 180.0);

        public readonly struct OrbitSpec
        {
            public readonly float ViewportWidth;
            public readonly float ViewportHeight;
            public readonly float SpriteWidth;
            public readonly float SpriteHeight;
            public readonly float RequestedCornerRadius;
            public readonly float BaseSpanRatio;
            public readonly float SkirtHeightRatio;
            public readonly float WobbleStrength;

            public OrbitSpec(
                float viewportWidth,
                float viewportHeight,
                float spriteWidth,
                float spriteHeight,
                float requestedCornerRadius,
                float baseSpanRatio,
                float skirtHeightRatio,
                float wobbleStrength = 1.0f)
            {
                ViewportWidth = viewportWidth;
                ViewportHeight = viewportHeight;
                SpriteWidth = spriteWidth;
                SpriteHeight = spriteHeight;
                RequestedCornerRadius = requestedCornerRadius;
                BaseSpanRatio = baseSpanRatio;
                SkirtHeightRatio = skirtHeightRatio;
                WobbleStrength = wobbleStrength;
            }
        }

        public readonly struct OrbitMetrics
        {
            public readonly float EffectiveCornerRadius;
            public readonly float EffectiveBaseHalfWidth;
            public readonly float MinBaseHalfWidth;
            public readonly float SkirtHeight;
            public readonly float TopBottomStraight;
            public readonly float LeftRightStraight;
            public readonly float CornerArcLength;
            public readonly float TotalPerimeter;

            public OrbitMetrics(
                float effectiveCornerRadius,
                float effectiveBaseHalfWidth,
                float minBaseHalfWidth,
                float skirtHeight,
                float topBottomStraight,
                float leftRightStraight,
                float cornerArcLength,
                float totalPerimeter)
            {
                EffectiveCornerRadius = effectiveCornerRadius;
                EffectiveBaseHalfWidth = effectiveBaseHalfWidth;
                MinBaseHalfWidth = minBaseHalfWidth;
                SkirtHeight = skirtHeight;
                TopBottomStraight = topBottomStraight;
                LeftRightStraight = leftRightStraight;
                CornerArcLength = cornerArcLength;
                TotalPerimeter = totalPerimeter;
            }
        }

        public readonly struct WobbleSample
        {
            public readonly float ScaleX;
            public readonly float ScaleY;
            public readonly float SwayDeg;
            public readonly float SpeedMultiplier;

            public WobbleSample(float scaleX, float scaleY, float swayDeg, float speedMultiplier)
            {
                ScaleX = scaleX;
                ScaleY = scaleY;
                SwayDeg = swayDeg;
                SpeedMultiplier = speedMultiplier;
            }
        }

        public readonly struct Pose
        {
            public readonly float X;
            public readonly float Y;
            public readonly float RotationDeg;
            public readonly float ScaleX;
            public readonly float ScaleY;
            public readonly bool FlipX;
            public readonly float NormalX;
            public readonly float NormalY;
            public readonly int SegmentIndex;

            public Pose(
                float x,
                float y,
                float rotationDeg,
                float scaleX,
                float scaleY,
                bool flipX,
                float normalX,
                float normalY,
                int segmentIndex)
            {
                X = x;
                Y = y;
                RotationDeg = rotationDeg;
                ScaleX = scaleX;
                ScaleY = scaleY;
                FlipX = flipX;
                NormalX = normalX;
                NormalY = normalY;
                SegmentIndex = segmentIndex;
            }
        }

        public static WobbleSample SampleWobble(float stridePhaseRad, float wobbleStrength, bool clockwise)
        {
            float strength = Clamp(SanitizeFinite(wobbleStrength, 1f), 0f, 2f);
            if (strength <= 1e-4f)
            {
                return new WobbleSample(1f, 1f, 0f, 1f);
            }

            float phase = SanitizeFinite(stridePhaseRad, 0f);
            float s = (float)Math.Sin(phase);
            float c = (float)Math.Cos(phase);

            // 还原 move.gif：拉高时微微收窄，压扁时横向鼓宽（面积近乎守恒的果冻弹性）
            float scaleX = Clamp(1f - SquashXAmplitude * strength * s, 0.80f, 1.25f);
            float scaleY = Clamp(1f + StretchYAmplitude * strength * s, 0.72f, 1.35f);

            // 往前扑出（cos < 0）时略向前进方向前倾，压扁蓄力（cos > 0）时略微后仰
            float dirSign = clockwise ? 1f : -1f;
            float swayDeg = Clamp(-dirSign * HeadSwayDegAmplitude * strength * c, -12f, 12f);

            // 脉冲前进速度：蓄力阶段减速、蹬起扑出阶段加速，整周期均值严格等于 1.0
            float speedPulse = SpeedPulseAmplitude * Math.Min(strength, 1.5f);
            float speedMul = Clamp(1f - speedPulse * c, 0.30f, 1.85f);

            return new WobbleSample(scaleX, scaleY, swayDeg, speedMul);
        }

        public static float AdvanceStridePhase(
            float currentPhaseRad,
            float deltaTimeSec,
            float stridePeriodSec,
            float cadenceMultiplier = 1f)
        {
            float dt = Clamp(SanitizeFinite(deltaTimeSec, 0f), 0f, 0.25f);
            float period = Clamp(SanitizeFinite(stridePeriodSec, 0.48f), 0.2f, 2.0f);
            float cadence = Clamp(SanitizeFinite(cadenceMultiplier, 1f), 1f, 3f);
            float next = SanitizeFinite(currentPhaseRad, 0f) + TwoPi * ((dt * cadence) / period);
            float wrapped = next % TwoPi;
            return wrapped < 0f ? (wrapped + TwoPi) : wrapped;
        }

        public readonly struct DodgeSample
        {
            public readonly float SpeedMultiplier;
            public readonly float CadenceMultiplier;

            public DodgeSample(float speedMultiplier, float cadenceMultiplier)
            {
                SpeedMultiplier = speedMultiplier;
                CadenceMultiplier = cadenceMultiplier;
            }
        }

        /// <summary>
        /// 计算贴图在视口内的视觉中心坐标（底边枢轴沿头顶法向偏移半个当前缩放高度）。
        /// </summary>
        public static void ComputeVisualCenter(
            Pose pose,
            float spriteHeight,
            out float centerX,
            out float centerY)
        {
            float halfH = 0.5f * Math.Max(0f, SanitizeFinite(spriteHeight, 0f)) * pose.ScaleY;
            centerX = pose.X + halfH * pose.NormalX;
            centerY = pose.Y + halfH * pose.NormalY;
        }

        /// <summary>
        /// 根据鼠标与贴图视觉中心的距离计算躲避目标强度 [0, 1]（smoothstep 平滑过渡，并对超大缩放下的外半径做视口比例封顶）。
        /// </summary>
        public static float ComputeDodgeTargetIntensity(
            float mouseX,
            float mouseY,
            float visualCenterX,
            float visualCenterY,
            float spriteWidth,
            float viewportShortSide = 1080f)
        {
            if (float.IsNaN(mouseX) || float.IsInfinity(mouseX)
                || float.IsNaN(mouseY) || float.IsInfinity(mouseY))
            {
                return 0f;
            }

            float sw = Math.Max(1f, SanitizeFinite(spriteWidth, 160f));
            float shortSide = Math.Max(1f, SanitizeFinite(viewportShortSide, 1080f));
            float maxOuterR = Math.Max(sw * 0.85f, shortSide * DodgeMaxOuterRadiusViewportRatio);
            float outerR = Math.Min(sw * DodgeOuterRadiusFactor, maxOuterR);
            float innerR = Math.Min(sw * DodgeInnerRadiusFactor, Math.Max(1f, outerR - 1f));

            float dx = mouseX - visualCenterX;
            float dy = mouseY - visualCenterY;
            float distSq = dx * dx + dy * dy;
            if (distSq >= outerR * outerR)
                return 0f;
            if (distSq <= innerR * innerR)
                return 1f;

            float dist = (float)Math.Sqrt(distSq);
            float t = Clamp((outerR - dist) / Math.Max(1e-3f, outerR - innerR), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// 非对称指数平滑（靠近时快起惊慌、远离后柔和回落），与帧率无关。
        /// </summary>
        public static float StepDodgeIntensity(float currentIntensity, float targetIntensity, float deltaTimeSec)
        {
            float cur = Clamp(SanitizeFinite(currentIntensity, 0f), 0f, 1f);
            float target = Clamp(SanitizeFinite(targetIntensity, 0f), 0f, 1f);
            float dt = Clamp(SanitizeFinite(deltaTimeSec, 0f), 0f, 0.25f);
            if (dt <= 0f)
                return cur;

            float rate = target > cur ? DodgeRiseRate : DodgeFallRate;
            float alpha = 1f - (float)Math.Exp(-rate * dt);
            float next = Clamp(cur + (target - cur) * alpha, 0f, 1f);
            if (target <= 1e-4f && next < 0.002f)
                return 0f;
            return next;
        }

        /// <summary>
        /// 按当前躲避强度与配置的最高加速倍率，换算移动速度倍率与同步步频倍率（亚线性封顶防鬼畜频闪）。
        /// </summary>
        public static DodgeSample EvaluateDodgeMultipliers(float intensity, float maxDodgeMultiplier)
        {
            float maxMul = Clamp(SanitizeFinite(maxDodgeMultiplier, 1f), 1f, 8f);
            if (maxMul <= 1.001f)
                return new DodgeSample(1f, 1f);

            float k = Clamp(SanitizeFinite(intensity, 0f), 0f, 1f);
            if (k <= 1e-4f)
                return new DodgeSample(1f, 1f);

            float speedMul = 1f + (maxMul - 1f) * k;
            float maxCadence = Math.Min(DodgeMaxCadenceMultiplier, 1f + 0.55f * (float)Math.Sqrt(maxMul - 1f));
            float cadenceMul = 1f + (maxCadence - 1f) * k;
            return new DodgeSample(speedMul, cadenceMul);
        }

        /// <summary>
        /// 过滤鼠标移出游戏窗口边缘后冻结在视口最外缘的幽灵光标（位于视口内部静止的鼠标仍保持有效，便于避让点击区）。
        /// </summary>
        public static bool IsPointerNearOuterRim(float pointerX, float pointerY, float viewportWidth, float viewportHeight)
        {
            float w = Math.Max(1f, SanitizeFinite(viewportWidth, 1920f));
            float h = Math.Max(1f, SanitizeFinite(viewportHeight, 1080f));
            return pointerX <= PointerRimMarginPx
                || pointerX >= w - PointerRimMarginPx
                || pointerY <= PointerRimMarginPx
                || pointerY >= h - PointerRimMarginPx;
        }

        public static OrbitMetrics ComputeMetrics(OrbitSpec spec)
        {
            float w = Math.Max(1f, SanitizeFinite(spec.ViewportWidth, 1920f));
            float h = Math.Max(1f, SanitizeFinite(spec.ViewportHeight, 1080f));
            float sw = Math.Max(1f, SanitizeFinite(spec.SpriteWidth, 160f));
            float sh = Math.Max(1f, SanitizeFinite(spec.SpriteHeight, 140f));

            float baseRatio = Clamp(SanitizeFinite(spec.BaseSpanRatio, 0.879f), 0.2f, 1f);
            float skirtRatio = Clamp(SanitizeFinite(spec.SkirtHeightRatio, 0f), 0f, 0.4f);
            float strength = Clamp(SanitizeFinite(spec.WobbleStrength, 1f), 0f, 2f);

            float baseHalfW = 0.5f * sw * baseRatio;
            float minScaleX = Clamp(1f - SquashXAmplitude * strength, 0.80f, 1f);
            float minBaseHalfW = baseHalfW * minScaleX;
            float skirtH = sh * skirtRatio;

            float reqR = Math.Max(0f, SanitizeFinite(spec.RequestedCornerRadius, 0f));
            float maxRByBase = Math.Max(0f, minBaseHalfW - BaseWidthSafetyMarginPx);
            float maxRByViewport = 0.25f * Math.Min(w, h);
            float effR = Math.Min(reqR, Math.Min(maxRByBase, maxRByViewport));

            float tb = Math.Max(0f, w - 2f * effR);
            float lr = Math.Max(0f, h - 2f * effR);
            float arc = HalfPi * effR;
            float total = 2f * tb + 2f * lr + 4f * arc;
            if (total < 1e-3f) total = 1f;

            return new OrbitMetrics(effR, baseHalfW, minBaseHalfW, skirtH, tb, lr, arc, total);
        }

        /// <summary>
        /// 返回底边中点在顺时针整圈中的归一化进度 [0, 1)，作为默认初始出场位置。
        /// </summary>
        public static float ComputeBottomCenterProgress(OrbitSpec spec)
        {
            OrbitMetrics m = ComputeMetrics(spec);
            float dist = m.TopBottomStraight + m.CornerArcLength + m.LeftRightStraight + m.CornerArcLength + 0.5f * m.TopBottomStraight;
            return Wrap01(dist / m.TotalPerimeter);
        }

        /// <summary>
        /// 按给定平均速度、时间步与步态脉冲倍率推进归一化进度 [0, 1)。
        /// clockwise=true 沿顺时针正向推进，false 沿逆时针反向推进。
        /// </summary>
        public static float AdvanceProgress(
            float currentProgress,
            float speedPxPerSec,
            float deltaTimeSec,
            bool clockwise,
            OrbitSpec spec,
            float stridePhaseRad = 0f)
        {
            OrbitMetrics m = ComputeMetrics(spec);
            float dt = Clamp(SanitizeFinite(deltaTimeSec, 0f), 0f, 0.25f);
            float spd = Math.Max(0f, SanitizeFinite(speedPxPerSec, 0f));
            WobbleSample wobble = SampleWobble(stridePhaseRad, spec.WobbleStrength, clockwise);
            float deltaProgress = (spd * wobble.SpeedMultiplier * dt) / m.TotalPerimeter;
            float next = clockwise ? (currentProgress + deltaProgress) : (currentProgress - deltaProgress);
            return Wrap01(next);
        }

        /// <summary>
        /// 根据顺时针归一化进度 u ∈ [0, 1) 与步态相位求解最终位姿（含果冻弹性缩放、晃头与零空缺贴角补偿）。
        /// </summary>
        public static Pose Evaluate(OrbitSpec spec, float normalizedProgress, float stridePhaseRad = 0f, bool clockwise = true)
        {
            float w = Math.Max(1f, SanitizeFinite(spec.ViewportWidth, 1920f));
            float h = Math.Max(1f, SanitizeFinite(spec.ViewportHeight, 1080f));
            OrbitMetrics m = ComputeMetrics(spec);
            WobbleSample wobble = SampleWobble(stridePhaseRad, spec.WobbleStrength, clockwise);

            float u = Wrap01(SanitizeFinite(normalizedProgress, 0f));
            float s = u * m.TotalPerimeter;
            float r = m.EffectiveCornerRadius;
            float tb = m.TopBottomStraight;
            float lr = m.LeftRightStraight;
            float arc = m.CornerArcLength;

            float curBaseHalfW = m.EffectiveBaseHalfWidth * wobble.ScaleX;
            float curSkirtH = m.SkirtHeight * wobble.ScaleY;
            float swayRad = wobble.SwayDeg * DegToRad;
            float straightTiltInset = curBaseHalfW * Math.Abs((float)Math.Sin(swayRad));
            float straightInset = curSkirtH + EdgeEmbedPx + straightTiltInset;

            bool flipX = !clockwise;

            // 0: 顶边 (x: r -> w-r, y = h, θ0 = 180°, n0 = (0, -1))
            if (s < tb)
            {
                float x = r + s;
                return MakeStraightPose(x, h + straightInset, 180f + wobble.SwayDeg, wobble, flipX, 0);
            }
            s -= tb;

            // 1: 右上圆角 (θ0: 180° -> 90°, center=(w-r, h-r), corner=(w, h), nA=(0,-1), nB=(-1,0))
            if (s < arc && arc > 1e-5f)
            {
                float t = Clamp(s / arc, 0f, 1f);
                float theta0Rad = (float)Math.PI - t * HalfPi;
                return EvaluateCorner(w - r, h - r, w, h, 0f, -1f, -1f, 0f, r, theta0Rad, t, curSkirtH, curBaseHalfW, wobble, flipX, 1);
            }
            s -= arc;

            // 2: 右边 (x = w, y: h-r -> r, θ0 = 90°, n0 = (-1, 0))
            if (s < lr)
            {
                float y = (h - r) - s;
                return MakeStraightPose(w + straightInset, y, 90f + wobble.SwayDeg, wobble, flipX, 2);
            }
            s -= lr;

            // 3: 右下圆角 (θ0: 90° -> 0°, center=(w-r, r), corner=(w, 0), nA=(-1,0), nB=(0,1))
            if (s < arc && arc > 1e-5f)
            {
                float t = Clamp(s / arc, 0f, 1f);
                float theta0Rad = HalfPi - t * HalfPi;
                return EvaluateCorner(w - r, r, w, 0f, -1f, 0f, 0f, 1f, r, theta0Rad, t, curSkirtH, curBaseHalfW, wobble, flipX, 3);
            }
            s -= arc;

            // 4: 底边 (x: w-r -> r, y = 0, θ0 = 0°, n0 = (0, 1))
            if (s < tb)
            {
                float x = (w - r) - s;
                return MakeStraightPose(x, -straightInset, wobble.SwayDeg, wobble, flipX, 4);
            }
            s -= tb;

            // 5: 左下圆角 (θ0: 0° -> -90°, center=(r, r), corner=(0, 0), nA=(0,1), nB=(1,0))
            if (s < arc && arc > 1e-5f)
            {
                float t = Clamp(s / arc, 0f, 1f);
                float theta0Rad = -t * HalfPi;
                return EvaluateCorner(r, r, 0f, 0f, 0f, 1f, 1f, 0f, r, theta0Rad, t, curSkirtH, curBaseHalfW, wobble, flipX, 5);
            }
            s -= arc;

            // 6: 左边 (x = 0, y: r -> h-r, θ0 = -90°, n0 = (1, 0))
            if (s < lr)
            {
                float y = r + s;
                return MakeStraightPose(-straightInset, y, -90f + wobble.SwayDeg, wobble, flipX, 6);
            }
            s -= lr;

            // 7: 左上圆角 (θ0: -90° -> -180°, center=(r, h-r), corner=(0, h), nA=(1,0), nB=(0,-1))
            if (arc > 1e-5f)
            {
                float t = Clamp(s / arc, 0f, 1f);
                float theta0Rad = -HalfPi - t * HalfPi;
                return EvaluateCorner(r, h - r, 0f, h, 1f, 0f, 0f, -1f, r, theta0Rad, t, curSkirtH, curBaseHalfW, wobble, flipX, 7);
            }

            return MakeStraightPose(r, h + straightInset, 180f + wobble.SwayDeg, wobble, flipX, 0);
        }

        /// <summary>
        /// 计算当前缩放与倾角下贴图有效底边左右两端点坐标（用于几何验证与测试断言）。
        /// </summary>
        public static void ComputeEffectiveBaseEndpoints(
            Pose pose,
            float unscaledBaseHalfWidth,
            out float leftX,
            out float leftY,
            out float rightX,
            out float rightY)
        {
            float halfW = unscaledBaseHalfWidth * pose.ScaleX;
            float rad = pose.RotationDeg * DegToRad;
            float tx = (float)Math.Cos(rad);
            float ty = (float)Math.Sin(rad);
            leftX = pose.X - halfW * tx;
            leftY = pose.Y - halfW * ty;
            rightX = pose.X + halfW * tx;
            rightY = pose.Y + halfW * ty;
        }

        private static Pose MakeStraightPose(float x, float y, float rotDeg, WobbleSample wobble, bool flipX, int seg)
        {
            float rad = rotDeg * DegToRad;
            float nx = -(float)Math.Sin(rad);
            float ny = (float)Math.Cos(rad);
            return new Pose(x, y, rotDeg, wobble.ScaleX, wobble.ScaleY, flipX, nx, ny, seg);
        }

        private static Pose EvaluateCorner(
            float centerX,
            float centerY,
            float cornerX,
            float cornerY,
            float nAx,
            float nAy,
            float nBx,
            float nBy,
            float radius,
            float theta0Rad,
            float cornerProgress01,
            float curSkirtH,
            float curBaseHalfW,
            WobbleSample wobble,
            bool flipX,
            int segmentIndex)
        {
            // 圆角中段柔和收敛晃头幅度（进出端点 t=0/1 时为 1.0，与直边无缝衔接）
            float cornerSwayDamp = 1f - 0.65f * (float)Math.Sin(Math.PI * cornerProgress01);
            float swayRad = wobble.SwayDeg * cornerSwayDamp * DegToRad;
            float thetaRad = theta0Rad + swayRad;

            // 圆弧位置与压深方向均沿基准法向 n0(θ0)，保证 t=0/1 处与直边 C0 精确无缝衔接
            float n0x = -(float)Math.Sin(theta0Rad);
            float n0y = (float)Math.Cos(theta0Rad);
            float arcX = centerX - radius * n0x;
            float arcY = centerY - radius * n0y;

            // 实际贴图朝向法向 n(θ) 与切向 t(θ)
            float nx = -(float)Math.Sin(thetaRad);
            float ny = (float)Math.Cos(thetaRad);
            float tx = (float)Math.Cos(thetaRad);
            float ty = (float)Math.Sin(thetaRad);

            // 第 1 步压深：保持与直边一致的歪头贴边基底，同时确保视口直角点 C 位于贴图底边内部至少 EdgeEmbedPx
            float cornerTiltInset = curBaseHalfW * Math.Abs((float)Math.Sin(swayRad));
            float baseInset = curSkirtH + cornerTiltInset + EdgeEmbedPx;
            float gapCorner = (arcX - cornerX) * nx + (arcY - cornerY) * ny;
            float cosSway = Math.Max(0.5f, (float)Math.Cos(swayRad));
            float cornerEmbedInset = (gapCorner + EdgeEmbedPx) / cosSway;
            float inset = Math.Max(baseInset, cornerEmbedInset);

            // 第 2 步压深：检验两底端点在当前缩放与晃头下是否浮入视口内部，若浮入则沿 -n0 精确补压至贴紧邻边外侧
            float p1x = arcX - inset * n0x;
            float p1y = arcY - inset * n0y;

            float extraLeft = ComputeEndpointPushInset(
                p1x - curBaseHalfW * tx, p1y - curBaseHalfW * ty,
                cornerX, cornerY, nAx, nAy, nBx, nBy, n0x, n0y);
            float extraRight = ComputeEndpointPushInset(
                p1x + curBaseHalfW * tx, p1y + curBaseHalfW * ty,
                cornerX, cornerY, nAx, nAy, nBx, nBy, n0x, n0y);

            float extra = Math.Max(0f, Math.Max(extraLeft, extraRight));
            inset += extra;

            float finalX = arcX - inset * n0x;
            float finalY = arcY - inset * n0y;
            return new Pose(finalX, finalY, thetaRad * RadToDeg, wobble.ScaleX, wobble.ScaleY, flipX, nx, ny, segmentIndex);
        }

        private static float ComputeEndpointPushInset(
            float qx,
            float qy,
            float cornerX,
            float cornerY,
            float nAx,
            float nAy,
            float nBx,
            float nBy,
            float pushDirX,
            float pushDirY)
        {
            float dx = qx - cornerX;
            float dy = qy - cornerY;
            float hA = dx * nAx + dy * nAy;
            float hB = dx * nBx + dy * nBy;

            // 只要端点已经压在两条邻边中任意一条的外侧（<= -1px），即被视口自然裁切无断头
            const float margin = 1.0f;
            if (hA <= -margin || hB <= -margin)
                return 0f;

            float dotA = pushDirX * nAx + pushDirY * nAy;
            float dotB = pushDirX * nBx + pushDirY * nBy;

            float needA = dotA > 0.1f ? ((hA + margin) / dotA) : float.MaxValue;
            float needB = dotB > 0.1f ? ((hB + margin) / dotB) : float.MaxValue;
            float need = Math.Min(needA, needB);
            return need < 1000f ? need : 0f;
        }

        private static float Wrap01(float v)
        {
            float r = v % 1f;
            return r < 0f ? (r + 1f) : r;
        }

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private static float SanitizeFinite(float v, float fallback)
        {
            return (float.IsNaN(v) || float.IsInfinity(v)) ? fallback : v;
        }
    }
}
