using System;

namespace DyingMessageMod
{
    /// <summary>
    /// 纯数学圆形有向距离场（SDF）地格光环 + 半透明罩纹理生成器（零 Unity 依赖，支持红 Lethal 与橙 Warning 双色板）：
    /// - 对齐游戏原生棋盘地块 hover 表现（不含竖直光柱）：
    ///   1) 内盘（r &lt; DiscRadius）：半透明色罩 + 贴边内回光，透出底层地块图案与召唤物模型；
    ///   2) 外环（r ∈ [DiscRadius, RingOuterRadius]）：紧包圆盘外沿的高饱和贴地光环；
    ///   3) 外晕（r &gt; RingOuterRadius）：向棋盘外柔和衰减的双层荧光 shadow，最外沿严格归 0 无方形切边。
    /// </summary>
    public static class RadialGlowTextureMath
    {
        public const int TextureSize = 128;

        /// <summary>
        /// 地块圆盘外沿在归一化半径 [0..1] 中的位置（用于按 StampRenderer.bounds 精确反推 Quad 缩放）。
        /// </summary>
        public const float DiscRadius = 0.62f;
        public const float RingOuterRadius = 0.74f;
        public const float RingCenterRadius = 0.68f;
        public const float RingHalfWidth = 0.056f;

        public const float DefaultInnerFillAlpha = 0.30f;        // 致死红：圆盘内部红色半透明层
        public const float DefaultWarningInnerFillAlpha = 0.15f; // 扣血橙：圆盘内部轻透琥珀橙半透明层
        public const float DefaultOuterGlowStrength = 1.05f;     // 致死红：外侧柔和荧光强度
        public const float DefaultWarningOuterGlowStrength = 0.88f;

        private readonly struct RadialPalette
        {
            public readonly float InnerR, InnerG, InnerB, InnerRimBoost;
            public readonly float OuterR, OuterG, OuterB;
            public readonly float RingR, RingGBase, RingGCore, RingBBase, RingBCore, RingAlpha;

            public RadialPalette(
                float innerR, float innerG, float innerB, float innerRimBoost,
                float outerR, float outerG, float outerB,
                float ringR, float ringGBase, float ringGCore, float ringBBase, float ringBCore, float ringAlpha)
            {
                InnerR = innerR; InnerG = innerG; InnerB = innerB; InnerRimBoost = innerRimBoost;
                OuterR = outerR; OuterG = outerG; OuterB = outerB;
                RingR = ringR; RingGBase = ringGBase; RingGCore = ringGCore;
                RingBBase = ringBBase; RingBCore = ringBCore; RingAlpha = ringAlpha;
            }
        }

        private static readonly RadialPalette LethalRedPalette = new RadialPalette(
            innerR: 0.94f, innerG: 0.05f, innerB: 0.08f, innerRimBoost: 0.24f,
            outerR: 1.00f, outerG: 0.10f, outerB: 0.12f,
            ringR: 1.00f, ringGBase: 0.18f, ringGCore: 0.20f, ringBBase: 0.16f, ringBCore: 0.18f, ringAlpha: 0.96f);

        private static readonly RadialPalette WarningOrangePalette = new RadialPalette(
            innerR: 0.94f, innerG: 0.46f, innerB: 0.05f, innerRimBoost: 0.10f,
            outerR: 0.92f, outerG: 0.42f, outerB: 0.04f,
            ringR: 1.00f, ringGBase: 0.58f, ringGCore: 0.18f, ringBBase: 0.10f, ringBCore: 0.14f, ringAlpha: 0.92f);

        public static byte[] GenerateRgba32Bytes(
            float innerFillAlpha = DefaultInnerFillAlpha,
            float outerGlowStrength = DefaultOuterGlowStrength)
        {
            return GenerateRgba32Bytes(AlertSeverity.Lethal, innerFillAlpha, outerGlowStrength);
        }

        public static byte[] GenerateRgba32Bytes(
            AlertSeverity severity,
            float innerFillAlpha = -1f,
            float outerGlowStrength = -1f)
        {
            bool isWarning = severity == AlertSeverity.Warning;
            RadialPalette palette = isWarning ? WarningOrangePalette : LethalRedPalette;
            float resolvedFill = innerFillAlpha >= 0f
                ? innerFillAlpha
                : (isWarning ? DefaultWarningInnerFillAlpha : DefaultInnerFillAlpha);
            float resolvedGlow = outerGlowStrength >= 0f
                ? outerGlowStrength
                : (isWarning ? DefaultWarningOuterGlowStrength : DefaultOuterGlowStrength);

            byte[] rgba = new byte[TextureSize * TextureSize * 4];
            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    ComputePixel(
                        x, y,
                        resolvedFill,
                        resolvedGlow,
                        palette,
                        out byte r, out byte g, out byte b, out byte a);

                    int offset = (y * TextureSize + x) * 4;
                    rgba[offset + 0] = r;
                    rgba[offset + 1] = g;
                    rgba[offset + 2] = b;
                    rgba[offset + 3] = a;
                }
            }
            return rgba;
        }

        public static void ComputePixel(
            int x,
            int y,
            float innerFillAlpha,
            float outerGlowStrength,
            out byte r,
            out byte g,
            out byte b,
            out byte a)
        {
            ComputePixel(x, y, innerFillAlpha, outerGlowStrength, LethalRedPalette, out r, out g, out b, out a);
        }

        private static void ComputePixel(
            int x,
            int y,
            float innerFillAlpha,
            float outerGlowStrength,
            RadialPalette p,
            out byte r,
            out byte g,
            out byte b,
            out byte a)
        {
            float half = (TextureSize - 1) * 0.5f;
            float nx = (x - half) / half;
            float ny = (y - half) / half;
            float dist = (float)Math.Sqrt(nx * nx + ny * ny);

            // 1) 圆盘内部半透明层（r < DiscRadius）+ 贴着圆盘内沿的柔和内回光
            float innerMask = SmoothStep(DiscRadius + 0.025f, DiscRadius - 0.025f, dist);
            float distToInnerEdge = DiscRadius - dist;
            float innerRim = distToInnerEdge > 0f
                ? (float)Math.Exp(-Math.Pow(distToInnerEdge / 0.11, 1.35))
                : 0f;
            float innerAlpha = Clamp01((innerFillAlpha + p.InnerRimBoost * innerRim) * innerMask);

            // 2) 外侧荧光 shadow（从外环外沿向 r=0.975 柔和衰减归 0，杜绝方框硬边）
            float outAlpha = 0f;
            if (dist > RingCenterRadius)
            {
                float distOut = dist > RingOuterRadius ? (dist - RingOuterRadius) : 0f;
                float edgeFade = SmoothStep(0.975f, 0.875f, dist);
                float nearGlow = (float)Math.Exp(-Math.Pow(distOut / 0.072, 1.35));
                float farGlow = (float)Math.Exp(-Math.Pow(distOut / 0.165, 1.25));
                outAlpha = Clamp01((0.86f * nearGlow + 0.42f * farGlow) * outerGlowStrength * edgeFade);
            }

            // 3) 包覆圆盘外沿的高饱和贴地光环（带亮核心过渡）
            float ringDist = Math.Abs(dist - RingCenterRadius);
            float ringAlpha = SmoothStep(RingHalfWidth + 0.022f, Math.Max(0.01f, RingHalfWidth - 0.018f), ringDist);
            float ringCore = SmoothStep(RingHalfWidth * 0.55f, 0.0f, ringDist);

            // Porter-Duff Source-Over 合成：内盘罩 -> 外侧荧光 -> 高饱和光环
            float curR = p.InnerR, curG = p.InnerG, curB = p.InnerB, curA = innerAlpha;

            float outerWeight = outAlpha * (1f - innerMask * 0.90f);
            BlendOver(ref curR, ref curG, ref curB, ref curA, p.OuterR, p.OuterG, p.OuterB, outerWeight);

            float ringR = p.RingR;
            float ringG = p.RingGBase + p.RingGCore * ringCore;
            float ringB = p.RingBBase + p.RingBCore * ringCore;
            BlendOver(ref curR, ref curG, ref curB, ref curA, ringR, ringG, ringB, ringAlpha * p.RingAlpha);

            r = ToByte(curR);
            g = ToByte(curG);
            b = ToByte(curB);
            a = ToByte(curA);
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            if (Math.Abs(edge1 - edge0) < 1e-5f)
                return x >= edge1 ? 1f : 0f;
            float t = Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static void BlendOver(
            ref float dstR, ref float dstG, ref float dstB, ref float dstA,
            float srcR, float srcG, float srcB, float srcA)
        {
            if (srcA <= 1e-5f)
                return;

            float outA = srcA + dstA * (1f - srcA);
            if (outA <= 1e-5f)
            {
                dstR = dstG = dstB = dstA = 0f;
                return;
            }

            dstR = (srcR * srcA + dstR * dstA * (1f - srcA)) / outA;
            dstG = (srcG * srcA + dstG * dstA * (1f - srcA)) / outA;
            dstB = (srcB * srcA + dstB * dstA * (1f - srcA)) / outA;
            dstA = outA;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static byte ToByte(float v)
        {
            int iv = (int)Math.Round(Clamp01(v) * 255f);
            if (iv < 0) return 0;
            if (iv > 255) return 255;
            return (byte)iv;
        }
    }
}
