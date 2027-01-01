using System;

namespace DyingMessageMod
{
    /// <summary>
    /// 纯数学圆形有向距离场（SDF）地格红圈 + 红色半透明罩纹理生成器（零 Unity 依赖，便于单测验证）：
    /// - 对齐游戏原生棋盘地块 hover 表现（不含竖直光柱）：
    ///   1) 内盘（r &lt; DiscRadius）：红色半透明罩 + 贴边内回光，透出底层地块图案与召唤物模型；
    ///   2) 外环（r ∈ [DiscRadius, RingOuterRadius]）：紧包圆盘外沿的高饱和亮绯红贴地光环；
    ///   3) 外晕（r &gt; RingOuterRadius）：向棋盘外柔和衰减的双层红色荧光 shadow，最外沿严格归 0 无方形切边。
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

        public const float DefaultInnerFillAlpha = 0.30f;    // 圆盘内部红色半透明层（Linear 空间补偿）
        public const float DefaultOuterGlowStrength = 1.05f; // 红圈外侧柔和荧光强度

        public static byte[] GenerateRgba32Bytes(
            float innerFillAlpha = DefaultInnerFillAlpha,
            float outerGlowStrength = DefaultOuterGlowStrength)
        {
            byte[] rgba = new byte[TextureSize * TextureSize * 4];
            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    ComputePixel(
                        x, y,
                        innerFillAlpha,
                        outerGlowStrength,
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
            float half = (TextureSize - 1) * 0.5f;
            float nx = (x - half) / half;
            float ny = (y - half) / half;
            float dist = (float)Math.Sqrt(nx * nx + ny * ny);

            // 1) 圆盘内部红色半透明层（r < DiscRadius）+ 贴着圆盘内沿的柔和红晕
            float innerMask = SmoothStep(DiscRadius + 0.025f, DiscRadius - 0.025f, dist);
            float distToInnerEdge = DiscRadius - dist;
            float innerRim = distToInnerEdge > 0f
                ? (float)Math.Exp(-Math.Pow(distToInnerEdge / 0.11, 1.35))
                : 0f;
            float innerAlpha = Clamp01((innerFillAlpha + 0.24f * innerRim) * innerMask);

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

            // 3) 包覆圆盘外沿的高饱和荧光红圈（带亮红核心过渡）
            float ringDist = Math.Abs(dist - RingCenterRadius);
            float ringAlpha = SmoothStep(RingHalfWidth + 0.022f, Math.Max(0.01f, RingHalfWidth - 0.018f), ringDist);
            float ringCore = SmoothStep(RingHalfWidth * 0.55f, 0.0f, ringDist);

            // Porter-Duff Source-Over 合成：内盘红罩 -> 外侧荧光 -> 高饱和红圈
            float curR = 0.94f, curG = 0.05f, curB = 0.08f, curA = innerAlpha;

            float outerWeight = outAlpha * (1f - innerMask * 0.90f);
            BlendOver(ref curR, ref curG, ref curB, ref curA, 1.00f, 0.10f, 0.12f, outerWeight);

            // 红圈：外沿绯红、中心芯偏亮暖红，兼顾辨识度与精致发光感
            float ringR = 1.00f;
            float ringG = 0.18f + 0.20f * ringCore;
            float ringB = 0.16f + 0.18f * ringCore;
            BlendOver(ref curR, ref curG, ref curB, ref curA, ringR, ringG, ringB, ringAlpha * 0.96f);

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
