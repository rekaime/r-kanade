using System;

namespace DyingMessageMod
{
    /// <summary>
    /// 纯数学有向距离场（SDF）圆角分层阴影荧光红框纹理生成器（零 Unity 依赖，便于跨端一致与单测验证）：
    /// 参考前端 3 层叠影（outline + 双层外向 box-shadow）模型，避免整片过曝“光污染”并给出清晰边界：
    /// - Layer 0（d &lt; 0）：克制通透的内层深红遮罩（不糊边，保卡面字迹清晰）；
    /// - Layer 1（d ≈ 0）：约 0.82 透明度的锐利高亮细 outline（~2.1px），建立明确卡片边界线；
    /// - Layer 2（紧贴外侧 d &gt; 0）：扩散小、颜色深的暗绯红近场 shadow，强化边界对比度；
    /// - Layer 3（仅向外扩散 d &gt; 0）：范围略大、更暗更淡的外层环境 shadow，最外沿严格归 0 无硬切边。
    /// </summary>
    public static class RedGlowTextureMath
    {
        public const int TextureSize = 128;
        public const int OuterGlowPad = 26;          // 纹理四周外阴影留白像素（保持九宫格尺寸兼容）
        public const float CornerRadius = 14f;       // 圆角半径（对齐卡牌圆角）
        public const int Scale9Margin = 42;          // 26(外留白) + 14(圆角) + 2(过渡) = 42px 九宫格边距

        public const float DefaultStrokeHalfWidth = 1.05f;   // ~2.1px 明确边界细 outline
        public const float DefaultInnerFillAlpha = 0.22f;    // 内层克制红色半透明遮罩
        public const float DefaultOuterGlowStrength = 1.00f; // 外层分层 shadow 总强度倍率

        /// <summary>
        /// 生成 TextureSize × TextureSize 的 RGBA32 原始字节数组（Unity SetPixels32 兼容，上下对称）。
        /// </summary>
        public static byte[] GenerateRgba32Bytes(
            float strokeHalfWidth = DefaultStrokeHalfWidth,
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
                        strokeHalfWidth,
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
            float strokeHalfWidth,
            float innerFillAlpha,
            float outerGlowStrength,
            out byte r,
            out byte g,
            out byte b,
            out byte a)
        {
            float center = (TextureSize - 1) * 0.5f;
            float halfRect = center - OuterGlowPad; // ~37.5f

            float px = Math.Abs(x - center);
            float py = Math.Abs(y - center);
            float d = SignedDistanceRoundRect(px, py, halfRect, halfRect, CornerRadius);

            // Layer 0：卡面内部深红半透明遮罩（仅作用于 d < 0，边缘略收以突出边界线）
            float inMask = SmoothStep(0.35f, -0.85f, d);
            float innerDepth = d < 0f ? (float)Math.Exp(-Math.Pow(-d / 3.2, 1.50)) : 0f;
            float innerAlpha = Clamp01((innerFillAlpha + 0.08f * innerDepth) * inMask);

            // Layer 3（最底层外扩散）：仅向外部扩散、范围略大、更暗更淡的暗酒红环境 shadow
            // 严格从轮廓外侧起算，不回渗卡面内部，在 d = OuterGlowPad - 4 前完全归 0
            float farShadowAlpha = 0f;
            if (d > 0.25f)
            {
                float distOut = d - 0.25f;
                float farGate = SmoothStep(0.25f, 2.0f, d);
                float edgeFade = SmoothStep(OuterGlowPad - 3.5f, OuterGlowPad - 11.5f, distOut);
                float farDecay = (float)Math.Exp(-Math.Pow(distOut / 10.0, 1.48));
                farShadowAlpha = Clamp01(0.32f * farDecay * farGate * edgeFade * outerGlowStrength);
            }

            // Layer 2（紧贴边界外侧）：扩散小、颜色深的深绯红紧实 shadow，负责把边界托出来而不产生光污染
            float nearShadowAlpha = 0f;
            if (d > -0.15f)
            {
                float distOut = d > 0.4f ? (d - 0.4f) : 0f;
                float nearGate = SmoothStep(-0.15f, 0.95f, d);
                float nearDecay = (float)Math.Exp(-Math.Pow(distOut / 3.6, 1.60));
                nearShadowAlpha = Clamp01(0.68f * nearDecay * nearGate * outerGlowStrength);
            }

            // Layer 1（最上层明确边界线）：约 0.82 透明度的锐利高亮细 outline（抗锯齿窄过渡，无糊边）
            float absD = Math.Abs(d);
            float outlineMask = SmoothStep(strokeHalfWidth + 0.50f, Math.Max(0.15f, strokeHalfWidth - 0.35f), absD);
            float outlineAlpha = outlineMask * 0.82f;

            // 自底向上按 Porter-Duff Source-Over 合成：
            // 内罩 -> Layer 3（暗淡大外晕）-> Layer 2（深色小紧实影）-> Layer 1（0.82 锐利边界 outline）
            float curR = 0.86f, curG = 0.04f, curB = 0.08f, curA = innerAlpha;
            BlendOver(ref curR, ref curG, ref curB, ref curA, 0.50f, 0.02f, 0.06f, farShadowAlpha);
            BlendOver(ref curR, ref curG, ref curB, ref curA, 0.72f, 0.02f, 0.06f, nearShadowAlpha);
            BlendOver(ref curR, ref curG, ref curB, ref curA, 1.00f, 0.25f, 0.23f, outlineAlpha);

            r = ToByte(curR);
            g = ToByte(curG);
            b = ToByte(curB);
            a = ToByte(curA);
        }

        private static float SignedDistanceRoundRect(float px, float py, float bx, float by, float radius)
        {
            float qx = px - (bx - radius);
            float qy = py - (by - radius);
            float outX = qx > 0f ? qx : 0f;
            float outY = qy > 0f ? qy : 0f;
            float outside = (float)Math.Sqrt(outX * outX + outY * outY);
            float inside = Math.Min(Math.Max(qx, qy), 0f);
            return outside + inside - radius;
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
