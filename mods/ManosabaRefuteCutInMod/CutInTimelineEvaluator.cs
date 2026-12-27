using System;

namespace ManosabaRefuteCutInMod
{
    public enum StainedGlassStage
    {
        None = 0,
        Intact001 = 1,
        Cracked002 = 2,
        Shattered003 = 3
    }

    public readonly struct LayerPose
    {
        public readonly bool Visible;
        public readonly float CenterX;
        public readonly float CenterY;
        public readonly float Width;
        public readonly float Height;
        public readonly float Alpha;
        public readonly float RotationDeg;

        public LayerPose(
            bool visible,
            float centerX,
            float centerY,
            float width,
            float height,
            float alpha,
            float rotationDeg)
        {
            Visible = visible;
            CenterX = centerX;
            CenterY = centerY;
            Width = width;
            Height = height;
            Alpha = alpha;
            RotationDeg = rotationDeg;
        }
    }

    public readonly struct SparklePose
    {
        public readonly bool Visible;
        public readonly float CenterX;
        public readonly float CenterY;
        public readonly float Size;
        public readonly float Alpha;

        public SparklePose(bool visible, float centerX, float centerY, float size, float alpha)
        {
            Visible = visible;
            CenterX = centerX;
            CenterY = centerY;
            Size = size;
            Alpha = alpha;
        }
    }

    public readonly struct WitchParticlePose
    {
        public readonly bool Visible;
        public readonly float CenterX;
        public readonly float CenterY;
        public readonly float Width;
        public readonly float Height;
        public readonly float RotationDeg;
        public readonly float R;
        public readonly float G;
        public readonly float B;
        public readonly float Alpha;
        public readonly int FrameIndex;

        public WitchParticlePose(
            bool visible,
            float centerX,
            float centerY,
            float width,
            float height,
            float rotationDeg,
            float r,
            float g,
            float b,
            float alpha,
            int frameIndex)
        {
            Visible = visible;
            CenterX = centerX;
            CenterY = centerY;
            Width = width;
            Height = height;
            RotationDeg = rotationDeg;
            R = r;
            G = g;
            B = b;
            Alpha = alpha;
            FrameIndex = frameIndex;
        }
    }

    public struct CutInFrameState
    {
        public float TimelineSec;
        public float BgAlpha;
        public LayerPose CharLum;
        public LayerPose GlassLum;
        public StainedGlassStage GlassStage;
        public LayerPose GlassBanner;
        public LayerPose GlassKira;
        public LayerPose CharShadow;
        public float WhiteFlashAlpha;
        public LayerPose CharPortrait;
        public LayerPose Frag001;
        public LayerPose Frag002;
    }

    /// <summary>
    /// 精确复刻《魔法少女的魔女审判》Unity 6 Timeline（Ema_CutIn_Timeline / Hiro_CutIn_Timeline）的纯逻辑动画求值器：
    /// - 直接采用从原版 StreamedClip 解出的三次多项式系数与 16:9 相机视口标定值（25.44 × 14.315）；
    /// - 零 Unity API 依赖、零每帧堆分配，输出可直接驱动 Unity Canvas RectTransform（中心原点，+X 向右，+Y 向上，+Z 逆时针）。
    /// </summary>
    public static class CutInTimelineEvaluator
    {
        public const float DurationSec = 2.200f;
        private const float TimelineAxisEndSec = 3.333f;
        public const float Crack1TimelineSec = 0.750f;
        public const float Crack2TimelineSec = 1.250f;
        public const int SparklePoolSize = 24;
        public const int WitchFirePoolSize = 40;
        public const int WitchGlowPoolSize = 8;
        public const int WitchButterflyPoolSize = 14;

        public const float ViewCenterX = 0.000f;
        public const float ViewCenterY = 0.000f;
        public const float ViewWidth = 25.440f;
        public const float ViewHeight = 14.315f;

        private readonly struct CubicSegment
        {
            public readonly float T0;
            public readonly float C0;
            public readonly float C1;
            public readonly float C2;
            public readonly float C3;

            public CubicSegment(float t0, float c0, float c1, float c2, float c3)
            {
                T0 = t0;
                C0 = c0;
                C1 = c1;
                C2 = c2;
                C3 = c3;
            }
        }

        private readonly struct CharacterGeometryProfile
        {
            public readonly float PortraitOffsetX;
            public readonly float PortraitOffsetY;
            public readonly float PortraitW;
            public readonly float PortraitH;
            public readonly float LumOffsetX;
            public readonly float LumOffsetY;
            public readonly float LumW;
            public readonly float LumH;
            public readonly float ShadowOffsetX;
            public readonly float ShadowOffsetY;
            public readonly float ShadowW;
            public readonly float ShadowH;
            public readonly float ShadowAlphaScale;
            public readonly float FragX;
            public readonly float FragY;
            public readonly float FragBaseW;
            public readonly float FragBaseH;

            public CharacterGeometryProfile(
                float portraitOffsetX, float portraitOffsetY, float portraitW, float portraitH,
                float lumOffsetX, float lumOffsetY, float lumW, float lumH,
                float shadowOffsetX, float shadowOffsetY, float shadowW, float shadowH, float shadowAlphaScale,
                float fragX, float fragY, float fragBaseW, float fragBaseH)
            {
                PortraitOffsetX = portraitOffsetX;
                PortraitOffsetY = portraitOffsetY;
                PortraitW = portraitW;
                PortraitH = portraitH;
                LumOffsetX = lumOffsetX;
                LumOffsetY = lumOffsetY;
                LumW = lumW;
                LumH = lumH;
                ShadowOffsetX = shadowOffsetX;
                ShadowOffsetY = shadowOffsetY;
                ShadowW = shadowW;
                ShadowH = shadowH;
                ShadowAlphaScale = shadowAlphaScale;
                FragX = fragX;
                FragY = fragY;
                FragBaseW = fragBaseW;
                FragBaseH = fragBaseH;
            }
        }

        // 四角色前景/紧光晕/投影/碎片几何标定表（零每帧分配）：
        // - Ema / Hiro：直接还原原版 Unity 6 Prefab 实测坐标与尺寸；
        // - Hanna (305) / Sherry (306)：对齐已验收实景图与 build-lum-shadow.ps1（contentH=472/504，含 4px DXT5 透明补边缩放修正）。
        private static readonly CharacterGeometryProfile EmaGeometry = new CharacterGeometryProfile(
            0f, 0f, 12.535f, 17.440f,
            0f, 0f, 14.629f, 19.531f,
            -0.490f * 0.7f, 0f, 12.756f, 17.569f, 0.50f,
            -1.800f, -1.140f, 42.040f, 21.020f);

        private static readonly CharacterGeometryProfile HiroGeometry = new CharacterGeometryProfile(
            2.620f * 0.7f, 0.920f * 0.7f, 14.921f, 19.638f,
            2.620f * 0.7f, 0.920f * 0.7f, 17.027f, 21.754f,
            1.130f * 0.7f, 0.330f * 0.7f, 15.007f, 18.913f, 0.48f,
            -0.240f, -0.200f, 25.970f, 12.900f);

        // 魔女化希罗官方 Prefab（ObjectionCutIn_CreatureHiro）实测标定：
        // 头顶双黑角需 y 下移（0.92->0.57）、x 微右移（2.62->3.07）防顶出屏幕上沿。
        private static readonly CharacterGeometryProfile HiroWitchGeometry = new CharacterGeometryProfile(
            3.070f * 0.7f, 0.570f * 0.7f, 14.924f, 19.334f,
            3.070f * 0.7f, 0.570f * 0.7f, 17.029f, 21.435f,
            1.580f * 0.7f, -0.020f * 0.7f, 15.063f, 20.203f, 0.48f,
            -0.240f, -0.200f, 25.970f, 12.900f);

        private static readonly float[] WitchButterflySpawnTimes =
        {
            0.00f, 0.02f, 0.50f, 0.52f,
            0.08f, 0.28f, 0.48f, 0.68f,
            0.88f, 1.08f, 1.28f, 1.48f,
            1.68f, 1.88f
        };

        private static readonly int[] WitchButterflySeeds =
        {
            101, 102, 103, 104,
            200, 201, 202, 203,
            204, 205, 206, 207,
            208, 209
        };

        private static readonly CharacterGeometryProfile HannaGeometry = new CharacterGeometryProfile(
            3.151f, 0.318f, 14.131f, 16.928f,
            3.151f, 0.318f, 15.586f, 18.303f,
            2.501f, 0.158f, 14.463f, 17.141f, 0.50f,
            -1.800f, -1.140f, 42.040f, 21.020f);

        private static readonly CharacterGeometryProfile SherryGeometry = new CharacterGeometryProfile(
            -0.078f, 0.299f, 16.370f, 16.370f,
            -0.078f, 0.299f, 17.738f, 17.738f,
            -0.728f, 0.139f, 16.612f, 16.612f, 0.50f,
            -1.800f, -1.140f, 42.040f, 21.020f);

        private static bool TryGetGeometryProfile(
            CutInCharacter character,
            bool useWitchForm,
            out CharacterGeometryProfile profile)
        {
            switch (character)
            {
                case CutInCharacter.Ema:
                    profile = EmaGeometry;
                    return true;
                case CutInCharacter.Hiro:
                    profile = useWitchForm ? HiroWitchGeometry : HiroGeometry;
                    return true;
                case CutInCharacter.Hanna:
                    profile = HannaGeometry;
                    return true;
                case CutInCharacter.Sherry:
                    profile = SherryGeometry;
                    return true;
                default:
                    profile = default;
                    return false;
            }
        }

        private static readonly CubicSegment[] CutInXSegs =
        {
            new CubicSegment(0.3333f, -10.2412f, 26.1491f, -18.4682f, 3.9770f),
            new CubicSegment(0.8333f, 0f, 0f, 0f, 0f)
        };

        private static readonly CubicSegment[] CharXSegs =
        {
            new CubicSegment(0.0833f, 8.9967f, 66.0022f, -47.0004f, 8.0000f),
            new CubicSegment(0.4167f, 0f, 0f, 0f, 0f),
            new CubicSegment(2.8333f, -97.2258f, -39.5913f, 0f, 0f),
            new CubicSegment(3.1667f, 0f, 0f, 0f, -8.0000f)
        };

        private static readonly CubicSegment[] CharAlphaSegs =
        {
            new CubicSegment(0.0833f, -432.0001f, 108.0000f, 0f, 0f),
            new CubicSegment(0.2500f, 0f, 0f, 0f, 1f),
            new CubicSegment(3.0000f, 431.9994f, -107.9999f, 0f, 1f),
            new CubicSegment(3.1667f, 0f, 0f, 0f, 0f)
        };

        private static readonly CubicSegment[] WhiteAlphaSegs =
        {
            new CubicSegment(0.0000f, -6823.3613f, 282.3362f, 22.9416f, 0f),
            new CubicSegment(0.0500f, -312.7487f, 37.5497f, 0f, 1f),
            new CubicSegment(0.2500f, 0f, 0f, 0f, 0f),
            new CubicSegment(1.2833f, 8598.1846f, -1259.8185f, 61.4955f, 0f),
            new CubicSegment(1.3333f, 232.5650f, -72.8873f, 0.2749f, 1f),
            new CubicSegment(1.5333f, 0f, 0f, 0f, 0f)
        };

        private static readonly float[] FragScaleKeys =
        {
            0.000f, 0.266f, 0.514f, 0.729f, 0.896f, 1.000f, 1.069f, 1.137f,
            1.204f, 1.267f, 1.325f, 1.376f, 1.420f, 1.453f, 1.474f, 1.482f
        };

        /// <summary>
        /// 将 2.20s 战斗紧凑播放时间映射至原版 Unity 6 三次多项式曲线采样轴（0 ~ 3.333s）：
        /// 前 1.68s 完整保留白闪①、滑入、初裂、白闪②与爆碎峰值；
        /// 仅将 1.68s ~ 2.833s 的静态停顿段平滑压缩至 0.24s，再完整衔接 2.833s ~ 3.333s 退场曲线。
        /// </summary>
        public static float MapDisplayTimeToTimeline(float playTimeSec)
        {
            if (float.IsNaN(playTimeSec) || float.IsInfinity(playTimeSec) || playTimeSec <= 0f)
                return 0f;

            if (playTimeSec <= 1.680f)
                return playTimeSec;

            if (playTimeSec <= 1.920f)
                return 1.680f + ((playTimeSec - 1.680f) / 0.240f) * (2.833f - 1.680f);

            float mapped = 2.833f + ((playTimeSec - 1.920f) / 0.280f) * (TimelineAxisEndSec - 2.833f);
            return mapped >= TimelineAxisEndSec ? TimelineAxisEndSec : mapped;
        }

        public static bool CrossedThreshold(float prevTimelineSec, float curTimelineSec, float thresholdSec)
        {
            return prevTimelineSec < thresholdSec && curTimelineSec >= thresholdSec;
        }

        public static float ComputePixelsPerWorldUnit(float canvasWidth, float canvasHeight)
        {
            if (float.IsNaN(canvasWidth) || float.IsInfinity(canvasWidth)
                || float.IsNaN(canvasHeight) || float.IsInfinity(canvasHeight)
                || canvasWidth <= 1f || canvasHeight <= 1f)
                return 1f;

            float byHeight = canvasHeight / ViewHeight;
            float aspect = canvasWidth / canvasHeight;

            // 16:9 与 21:9 超宽屏按高度对齐（彩绘玻璃横幅自带 1.49x 宽度自然铺满）；
            // 极窄方屏（< 4:3）适当收缩防立绘左右裁切。
            if (aspect < 1.33f)
            {
                float byNarrowWidth = canvasWidth / (ViewWidth * 0.75f);
                return byNarrowWidth < byHeight ? byNarrowWidth : byHeight;
            }

            return byHeight;
        }

        public static CutInFrameState EvaluateFrame(
            CutInCharacter character,
            float timelineSec,
            float canvasWidth,
            float canvasHeight,
            SparklePose[] sparkleOut,
            bool useWitchForm = false)
        {
            if (!TryGetGeometryProfile(character, useWitchForm, out CharacterGeometryProfile geo))
            {
                if (sparkleOut != null)
                {
                    int clearCount = sparkleOut.Length < SparklePoolSize ? sparkleOut.Length : SparklePoolSize;
                    for (int i = 0; i < clearCount; i++)
                    {
                        sparkleOut[i] = default;
                    }
                }
                return default;
            }

            float t = (float.IsNaN(timelineSec) || float.IsInfinity(timelineSec) || timelineSec < 0f)
                ? 0f
                : (timelineSec > TimelineAxisEndSec ? TimelineAxisEndSec : timelineSec);
            float safeWidth = (float.IsNaN(canvasWidth) || float.IsInfinity(canvasWidth) || canvasWidth <= 1f)
                ? 0f
                : canvasWidth;
            float safeHeight = (float.IsNaN(canvasHeight) || float.IsInfinity(canvasHeight) || canvasHeight <= 1f)
                ? 0f
                : canvasHeight;
            float ppw = ComputePixelsPerWorldUnit(safeWidth, safeHeight);

            CutInFrameState state = default;
            state.TimelineSec = t;

            // 1. BackGround vignette (-200): 0.000..3.333s
            if (t >= 0f && t <= TimelineAxisEndSec)
            {
                if (t < 0.333f) state.BgAlpha = SmoothStep(0f, 0.333f, t) * 0.78f;
                else if (t <= 3.167f) state.BgAlpha = 0.78f;
                else state.BgAlpha = (1f - SmoothStep(3.167f, TimelineAxisEndSec, t)) * 0.78f;
            }

            float charDx = (t >= 0.0833f && t <= 3.1667f) ? EvalCubic(t, CharXSegs) : 8.0f;
            float charAlpha = (t >= 0.0833f && t <= 3.1667f) ? Clamp01(EvalCubic(t, CharAlphaSegs)) : 0f;
            float rootX = -1.043f + charDx;
            float rootY = -2.051f;

            // 2. Character Luminescence (-100) — soft zero-plateau optical glow (peak 0.55 avoids chalky cutout border over bright battle board)
            if (charAlpha > 0.002f)
            {
                state.CharLum = MakePose(
                    rootX + geo.LumOffsetX,
                    rootY + geo.LumOffsetY,
                    geo.LumW,
                    geo.LumH,
                    charAlpha * 0.55f,
                    0f,
                    ppw);
            }

            // 3. Stained Glass Banner (200): active 0.167..3.167s
            if (t >= 0.167f && t <= 3.167f)
            {
                float gDx = EvalCubic(t, CutInXSegs);
                float gx = 32.010f + (-48.060f + gDx) * 0.70f;
                float gy = 8.680f - 14.940f * 0.70f;
                float gIn = SmoothStep(0.167f, 0.500f, t);
                float gOut = t >= 2.667f ? (1f - SmoothStep(2.667f, 3.167f, t)) : 1f;
                float gAlpha = gIn * gOut;

                float lumAlpha = SmoothStep(0.167f, 0.667f, t) * gOut;
                // 32:9 等超宽带鱼屏保底：若原版横幅宽度不足视口 1.15 倍则按比例扩展，避免左右悬空露边
                float glassScale = 1f;
                float minBannerPx = safeWidth * 1.15f;
                float rawBannerPx = 37.926f * ppw;
                if (rawBannerPx > 1f && rawBannerPx < minBannerPx)
                {
                    glassScale = minBannerPx / rawBannerPx;
                }

                state.GlassLum = MakePose(gx, gy, 38.600f * glassScale, 16.900f * glassScale, lumAlpha * 0.80f, 0f, ppw);

                state.GlassStage = t < 0.917f
                    ? StainedGlassStage.Intact001
                    : (t < 1.667f ? StainedGlassStage.Cracked002 : StainedGlassStage.Shattered003);
                state.GlassBanner = MakePose(gx, gy, 37.926f * glassScale, 16.352f * glassScale, gAlpha, 0f, ppw);

                float shimmer = 0f;
                if (t >= 0.667f && t <= 0.960f)
                {
                    shimmer = 0.58f * Math.Abs((float)Math.Sin((t - 0.667f) * 32.0));
                }
                else if (t >= 1.250f && t <= 1.750f)
                {
                    shimmer = 0.70f * (1f - Math.Abs(t - 1.450f) / 0.300f);
                }
                if (shimmer > 0.02f)
                {
                    state.GlassKira = MakePose(gx, gy, 37.926f * glassScale, 16.352f * glassScale, Clamp01(shimmer) * gAlpha, 0f, ppw);
                }
            }

            // 4. Character Shadow (290)
            if (charAlpha > 0.002f)
            {
                state.CharShadow = MakePose(
                    rootX + geo.ShadowOffsetX,
                    rootY + geo.ShadowOffsetY,
                    geo.ShadowW,
                    geo.ShadowH,
                    charAlpha * geo.ShadowAlphaScale,
                    0f,
                    ppw);
            }

            // 5. Double White Flash (295 — behind foreground character, matching original prefab SortingOrder)
            if (t >= 0f && t <= 1.5333f)
            {
                state.WhiteFlashAlpha = Clamp01(EvalCubic(t, WhiteAlphaSegs));
            }

            // 6. Character Foreground (300)
            if (charAlpha > 0.002f)
            {
                state.CharPortrait = MakePose(
                    rootX + geo.PortraitOffsetX,
                    rootY + geo.PortraitOffsetY,
                    geo.PortraitW,
                    geo.PortraitH,
                    charAlpha,
                    0f,
                    ppw);
            }

            // 7. Flying Glass Fragments (Glass2, Order 400): t >= 1.3333s (u in [0..1.5s])
            float uFrag = t - 1.3333f;
            if (uFrag >= 0f && uFrag <= 1.500f)
            {
                float sc = EvalFragScale(uFrag);
                float fx = geo.FragX;
                float fy = geo.FragY;
                float baseW = geo.FragBaseW;
                float baseH = geo.FragBaseH;

                if (uFrag <= 0.500f && sc > 0.005f)
                {
                    float a1 = uFrag <= 0.333f ? 1f : Clamp01(1f - (uFrag - 0.333f) / 0.167f);
                    float rot1 = 20f * (uFrag / 0.500f);
                    state.Frag001 = MakePose(fx, fy, baseW * sc, baseH * sc, a1, rot1, ppw);
                }

                if (uFrag >= 0.333f && sc > 0.005f)
                {
                    float a2 = uFrag <= 1.000f ? 1f : Clamp01(1f - (uFrag - 1.000f) / 0.500f);
                    float rot2 = 10f * ((uFrag - 0.333f) / 1.167f);
                    state.Frag002 = MakePose(fx, fy, baseW * sc, baseH * sc, a2, rot2, ppw);
                }
            }

            // 8. Sparkle Particles (Glass, Order 1100): deterministic burst from t=1.333..3.333s
            if (sparkleOut != null)
            {
                int count = sparkleOut.Length < SparklePoolSize ? sparkleOut.Length : SparklePoolSize;
                bool activeWindow = t >= 1.333f && t <= TimelineAxisEndSec;
                for (int i = 0; i < count; i++)
                {
                    if (!activeWindow)
                    {
                        sparkleOut[i] = default;
                        continue;
                    }

                    float spawn = 1.333f + i * 0.075f;
                    float life = 0.65f + ((i * 37) % 10) * 0.035f;
                    float age = t - spawn;
                    if (age < 0f || age > life)
                    {
                        sparkleOut[i] = default;
                        continue;
                    }

                    float p = age / life;
                    double angle = ((i * 137.5) % 360.0) * (Math.PI / 180.0);
                    float r0 = 1.5f + ((i * 53) % 100) * 0.085f;
                    float speed = 3.2f + ((i * 29) % 10) * 0.3f;
                    float px = ViewCenterX + (float)Math.Cos(angle) * (r0 + speed * age);
                    float py = ViewCenterY + (float)Math.Sin(angle) * (r0 * 0.52f + speed * 0.65f * age);
                    float sz = (0.75f + ((i * 19) % 10) * 0.14f) * (1f - 0.35f * p);
                    float pa = (float)Math.Sin(p * Math.PI) * 0.95f;

                    sparkleOut[i] = new SparklePose(
                        pa > 0.01f && sz > 0.01f,
                        (px - ViewCenterX) * ppw,
                        (py - ViewCenterY) * ppw,
                        sz * ppw,
                        Clamp01(pa));
                }
            }

            return state;
        }

        /// <summary>
        /// 确定性零分配求值魔女化希罗（ObjectionCutIn_CreatureHiro）三组专属粒子：
        /// - fireOut（SortOrder 250）：全屏飞溅细碎火星（明黄->亮橙->炽橙红->暗烬红，沿速度微拉长旋转）；
        /// - glowOut（SortOrder 292）：人物背后呼吸暗红辉光（Grow）与全屏暗红氛围光斑（Grow2）；
        /// - butterflyOut（SortOrder 305）：前景黑红四帧扑翼蝴蝶（鲜红->暗血红->纯黑剪影向上盘旋飞升）。
        /// </summary>
        public static void EvaluateWitchParticles(
            float playTimeSec,
            float timelineSec,
            float canvasWidth,
            float canvasHeight,
            WitchParticlePose[] fireOut,
            WitchParticlePose[] glowOut,
            WitchParticlePose[] butterflyOut)
        {
            bool invalidInputs = float.IsNaN(playTimeSec) || float.IsInfinity(playTimeSec) || playTimeSec < 0f
                || float.IsNaN(timelineSec) || float.IsInfinity(timelineSec) || timelineSec < 0f
                || float.IsNaN(canvasWidth) || float.IsInfinity(canvasWidth) || canvasWidth <= 1f
                || float.IsNaN(canvasHeight) || float.IsInfinity(canvasHeight) || canvasHeight <= 1f;

            if (invalidInputs)
            {
                ClearWitchBuffer(fireOut);
                ClearWitchBuffer(glowOut);
                ClearWitchBuffer(butterflyOut);
                return;
            }

            float pt = playTimeSec > DurationSec ? DurationSec : playTimeSec;
            float t = timelineSec > TimelineAxisEndSec ? TimelineAxisEndSec : timelineSec;
            float ppw = ComputePixelsPerWorldUnit(canvasWidth, canvasHeight);
            float fadeEnd = t >= 2.850f ? (1f - SmoothStep(2.850f, 3.250f, t)) : 1f;

            // 1. Fire sparks (SortOrder 250 — between stained glass 200 and character shadow 290)
            if (fireOut != null)
            {
                int fireCount = fireOut.Length < WitchFirePoolSize ? fireOut.Length : WitchFirePoolSize;
                for (int i = 0; i < fireOut.Length; i++)
                {
                    if (i >= fireCount || fadeEnd <= 0.005f)
                    {
                        fireOut[i] = default;
                        continue;
                    }

                    float life = 0.90f + Hash01(i, 1) * 0.55f;
                    float stride = life + 0.08f;
                    float t0 = (i / (float)WitchFirePoolSize) * 1.15f;
                    if (pt < t0)
                    {
                        fireOut[i] = default;
                        continue;
                    }

                    float rel = pt - t0;
                    int cycle = (int)(rel / stride);
                    float age = rel - cycle * stride;
                    if (age < 0f || age > life)
                    {
                        fireOut[i] = default;
                        continue;
                    }

                    int seed = i * 17 + cycle * 97;
                    float p = age / life;
                    float x0 = -1.17f + (Hash01(seed, 2) - 0.5f) * 25.0f;
                    float y0 = -0.04f + (Hash01(seed, 3) - 0.5f) * 19.0f;
                    float phase = Hash01(seed, 4) * 6.283185f;
                    float driftDir = (Hash01(seed, 5) - 0.5f) * 2.6f;

                    float vy = 1.6f + 3.2f * (1f - (float)Math.Exp(-age * 1.1f)) + (float)Math.Cos(age * 4.5f + phase) * 0.7f;
                    float vx = driftDir + (float)Math.Sin(age * 5.2f + phase) * 1.4f;
                    float px = x0 + driftDir * age + (float)Math.Sin(age * 3.8f + phase) * 0.65f;
                    float py = y0 + 1.4f * age + 0.8125f * age * age + (float)Math.Cos(age * 3.2f + phase) * 0.4f;

                    float szMul = p < 0.53f
                        ? (1f - (p / 0.53f) * 0.13f)
                        : (0.87f * (1f - (p - 0.53f) / 0.47f));
                    float worldDiam = (0.085f + Hash01(seed, 6) * 0.045f) * szMul;
                    float a = (p < 0.18f ? (p / 0.18f) : (p > 0.70f ? (1f - (p - 0.70f) / 0.30f) : 1f)) * fadeEnd;

                    if (worldDiam <= 0.015f || a <= 0.02f)
                    {
                        fireOut[i] = default;
                        continue;
                    }

                    float cr;
                    float cg;
                    float cb;
                    if (p < 0.19f)
                    {
                        float u = p / 0.19f;
                        cr = 1.00f;
                        cg = 0.97f + (0.71f - 0.97f) * u;
                        cb = 0.29f * u;
                    }
                    else if (p < 0.58f)
                    {
                        float u = (p - 0.19f) / 0.39f;
                        cr = 1.00f;
                        cg = 0.71f + (0.35f - 0.71f) * u;
                        cb = 0.29f * (1f - u);
                    }
                    else
                    {
                        float u = (p - 0.58f) / 0.42f;
                        cr = 1.00f + (0.91f - 1.00f) * u;
                        cg = 0.35f + (0.08f - 0.35f) * u;
                        cb = 0.00f;
                    }

                    // witch_spark.png 中心热核占比 0.34、外围羽化至 1.0，故 quad 宽取 2.2x 还原细碎核+柔和余辉
                    float speedMag = (float)Math.Sqrt(vx * vx + vy * vy);
                    float stretch = 1.55f + (speedMag * 0.14f > 1.10f ? 1.10f : speedMag * 0.14f);
                    float quadW = worldDiam * 2.2f * ppw;
                    float quadH = quadW * stretch;
                    if (quadW < 3.0f) quadW = 3.0f;
                    if (quadH < 4.8f) quadH = 4.8f;

                    // Unity RectTransform +Z 为逆时针，速度 (vx, vy) 相对 +Y 顺时针偏角需取负号
                    float rotDeg = -(float)(Math.Atan2(vx, vy) * (180.0 / Math.PI));

                    fireOut[i] = new WitchParticlePose(
                        true,
                        (px - ViewCenterX) * ppw,
                        (py - ViewCenterY) * ppw,
                        quadW,
                        quadH,
                        rotDeg,
                        cr,
                        cg,
                        cb,
                        Clamp01(a * 0.95f),
                        0);
                }
            }

            // 2. Crimson Atmospheric Glow (Grow + Grow2, SortOrder 292 — Canvas Alpha 混合下克制透明度防压暗彩绘玻璃)
            if (glowOut != null)
            {
                int glowCount = glowOut.Length < WitchGlowPoolSize ? glowOut.Length : WitchGlowPoolSize;
                float charDx = t < 0.0833f
                    ? 8.0f
                    : (t <= 3.1667f ? EvalCubic(t, CharXSegs) : -8.0f);
                float charAlpha = (t >= 0.0833f && t <= 3.1667f)
                    ? Clamp01(EvalCubic(t, CharAlphaSegs))
                    : 0f;
                float rootX = -1.043f + charDx;
                float rootY = -2.051f;

                for (int i = 0; i < glowOut.Length; i++)
                {
                    if (i >= glowCount || fadeEnd <= 0.005f)
                    {
                        glowOut[i] = default;
                        continue;
                    }

                    if (i < 2)
                    {
                        // Grow: 2 组交错短促呼吸深红辉光，严格随希罗躯干淡入淡出，防退场尾段横向瞬移
                        const float growLife = 0.45f;
                        float offset = i * 0.225f;
                        if (pt < offset || charAlpha <= 0.002f)
                        {
                            glowOut[i] = default;
                            continue;
                        }
                        float age = (pt - offset) % growLife;
                        float p = age / growLife;
                        float a = p < 0.15f ? (p / 0.15f) : (p > 0.80f ? (1f - (p - 0.80f) / 0.20f) : 1f);
                        float effA = Clamp01(a * 0.25f * charAlpha * fadeEnd);
                        float worldSz = 8.0f + 13.0f * p;
                        if (effA <= 0.005f)
                        {
                            glowOut[i] = default;
                            continue;
                        }

                        glowOut[i] = new WitchParticlePose(
                            true,
                            (rootX + 0.04f * 0.7f - ViewCenterX) * ppw,
                            (rootY - 1.24f * 0.7f + age * 0.45f - ViewCenterY) * ppw,
                            worldSz * ppw,
                            worldSz * ppw,
                            0f,
                            0.78f,
                            0.06f,
                            0.10f,
                            effA,
                            0);
                    }
                    else
                    {
                        // Grow2: 6 团全屏慢漂暗红柔和光斑
                        int gIdx = i - 2;
                        float startSec = gIdx * 0.08f;
                        float age = pt - startSec;
                        if (age < 0f || age > 2.6f)
                        {
                            glowOut[i] = default;
                            continue;
                        }
                        float p = age / 2.6f;
                        float a = p < 0.15f ? (p / 0.15f) : (p > 0.82f ? (1f - (p - 0.82f) / 0.18f) : 1f);
                        float effA = Clamp01(a * 0.16f * fadeEnd);
                        if (effA <= 0.005f)
                        {
                            glowOut[i] = default;
                            continue;
                        }

                        int seed = 310 + gIdx;
                        float gx = 0.11f + (Hash01(seed, 1) - 0.5f) * 20.0f;
                        float gy = -2.40f + (Hash01(seed, 2) - 0.5f) * 12.0f + (Hash01(seed, 3) - 0.5f) * 0.35f * age;
                        float worldSz = 7.0f + Hash01(seed, 4) * 8.0f;

                        glowOut[i] = new WitchParticlePose(
                            true,
                            (gx - ViewCenterX) * ppw,
                            (gy - ViewCenterY) * ppw,
                            worldSz * ppw,
                            worldSz * ppw,
                            45f,
                            0.74f,
                            0.05f,
                            0.09f,
                            effA,
                            0);
                    }
                }
            }

            // 3. Foregound Crimson-to-Black Flapping Butterflies (Butterfly_001, SortOrder 305)
            if (butterflyOut != null)
            {
                int bfCount = butterflyOut.Length < WitchButterflyPoolSize ? butterflyOut.Length : WitchButterflyPoolSize;
                for (int i = 0; i < butterflyOut.Length; i++)
                {
                    if (i >= bfCount || fadeEnd <= 0.005f)
                    {
                        butterflyOut[i] = default;
                        continue;
                    }

                    float age = pt - WitchButterflySpawnTimes[i];
                    if (age < 0f || age > 2.0f)
                    {
                        butterflyOut[i] = default;
                        continue;
                    }

                    int seed = WitchButterflySeeds[i];
                    float p = age / 2.0f;
                    float along = (Hash01(seed, 1) - 0.5f) * 20.0f;
                    float x0 = -3.85f + along * (-0.948f) + (Hash01(seed, 2) - 0.5f) * 1.2f;
                    float y0 = -5.37f + along * (-0.318f) + (Hash01(seed, 3) - 0.5f) * 1.0f;
                    float phase = Hash01(seed, 4) * 6.283185f;
                    float wx = x0 + 1.59f * age + (float)Math.Sin(age * 2.4f + phase) * 1.15f;
                    float wy = y0 - 4.74f * age + 0.5f * 9.81f * age * age + (float)Math.Cos(age * 2.1f + phase) * 0.55f;

                    float sz = (2.0f + Hash01(seed, 5) * 3.0f) * p;
                    float a = (p > 0.88f ? (1f - (p - 0.88f) / 0.12f) : 1f) * fadeEnd;
                    if (sz <= 0.08f || a <= 0.02f)
                    {
                        butterflyOut[i] = default;
                        continue;
                    }

                    // ColorOverLifetime: (1,0,0)@0 -> (0.37,0,0)@0.24 -> (0,0,0)@1.0
                    float cr = p < 0.24f
                        ? (1.00f + (0.37f - 1.00f) * (p / 0.24f))
                        : (0.37f * (1f - (p - 0.24f) / 0.76f));

                    // 4-frame wing flap (cycles=20 over 2.0s; FrameOverTime lingers open 0..0.20 then snaps across 0.20..0.89)
                    float cyc = (p * 20.0f + Hash01(seed, 6)) % 1.0f;
                    float fNorm = cyc < 0.20f ? 0f : Clamp01((cyc - 0.20f) / 0.69f);
                    int fIdx = (int)(fNorm * 4.0f);
                    if (fIdx < 0) fIdx = 0;
                    else if (fIdx > 3) fIdx = 3;

                    float tiltDeg = (Hash01(seed, 7) - 0.5f) * 24.0f + 10.0f;

                    butterflyOut[i] = new WitchParticlePose(
                        true,
                        (wx - ViewCenterX) * ppw,
                        (wy - ViewCenterY) * ppw,
                        sz * ppw,
                        sz * ppw,
                        tiltDeg,
                        Clamp01(cr),
                        0f,
                        0f,
                        Clamp01(a),
                        fIdx);
                }
            }
        }

        private static void ClearWitchBuffer(WitchParticlePose[] buffer)
        {
            if (buffer == null)
                return;
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = default;
            }
        }

        private static float Hash01(int seed, int salt)
        {
            unchecked
            {
                uint h = (uint)(seed * 374761393 + salt * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= (h >> 16);
                return (h & 0xFFFFFFu) / 16777216.0f;
            }
        }

        private static LayerPose MakePose(
            float wx,
            float wy,
            float worldW,
            float worldH,
            float alpha,
            float rotDeg,
            float ppw)
        {
            float a = Clamp01(alpha);
            if (a <= 0.002f || worldW <= 0.01f || worldH <= 0.01f)
                return default;

            return new LayerPose(
                true,
                (wx - ViewCenterX) * ppw,
                (wy - ViewCenterY) * ppw,
                worldW * ppw,
                worldH * ppw,
                a,
                rotDeg);
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v) || v <= 0f) return 0f;
            return v >= 1f ? 1f : v;
        }

        private static float SmoothStep(float a, float b, float x)
        {
            float u = Clamp01((x - a) / (b - a));
            return u * u * (3f - 2f * u);
        }

        private static float EvalCubic(float t, CubicSegment[] segs)
        {
            if (t <= segs[0].T0)
                return segs[0].C3;

            for (int i = 0; i < segs.Length; i++)
            {
                if (i == segs.Length - 1 || t < segs[i + 1].T0)
                {
                    float dt = t - segs[i].T0;
                    return ((segs[i].C0 * dt + segs[i].C1) * dt + segs[i].C2) * dt + segs[i].C3;
                }
            }

            return segs[segs.Length - 1].C3;
        }

        private static float EvalFragScale(float u)
        {
            if (u <= 0f) return 0f;
            if (u >= 1.5f) return 1.482f;
            float idx = u / 0.1f;
            int i0 = (int)idx;
            if (i0 < 0) i0 = 0;
            if (i0 > FragScaleKeys.Length - 2) i0 = FragScaleKeys.Length - 2;
            float frac = idx - i0;
            return FragScaleKeys[i0] + (FragScaleKeys[i0 + 1] - FragScaleKeys[i0]) * frac;
        }
    }
}
