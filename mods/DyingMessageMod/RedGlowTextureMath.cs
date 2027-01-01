using System;

namespace DyingMessageMod
{
    /// <summary>
    /// 纯数学有向距离场（SDF）圆角分层阴影边框纹理生成器（零 Unity 依赖，支持红 Lethal 与橙 Warning 双色板）：
    /// 采用 3 层叠影（outline + 双层外向 box-shadow）模型，避免整片过曝“光污染”并给出清晰边界：
    /// - Layer 0（d &lt; 0）：克制通透的内层半透明遮罩（不糊边，保卡面字迹清晰）；
    /// - Layer 1（d ≈ 0）：约 0.80~0.82 透明度的锐利高亮细 outline（~2.1px），建立明确卡片边界线；
    /// - Layer 2（紧贴外侧 d &gt; 0）：扩散小、颜色深的紧实近场 shadow，强化边界对比度；
    /// - Layer 3（仅向外扩散 d &gt; 0）：范围略大、更暗更淡的外层环境 shadow，最外沿严格归 0 无硬切边。
    /// </summary>
    public static class RedGlowTextureMath
    {
        public const int TextureSize = 128;
        public const int OuterGlowPad = 26;          // 纹理四周外阴影留白像素（保持九宫格尺寸兼容）
        public const float CornerRadius = 14f;       // 圆角半径（对齐卡牌圆角）
        public const int Scale9Margin = 42;          // 26(外留白) + 14(圆角) + 2(过渡) = 42px 九宫格边距

        public const float DefaultStrokeHalfWidth = 1.05f;      // ~2.1px 明确边界细 outline
        public const float DefaultInnerFillAlpha = 0.22f;       // 红色致死级：内层克制半透明遮罩
        public const float DefaultWarningInnerFillAlpha = 0.09f;// 橙色警告级：内层轻透暖罩（补偿橙色高明度，突出外围三层橙框）
        public const float DefaultOuterGlowStrength = 1.00f;    // 外层分层 shadow 总强度倍率

        private readonly struct GlowPalette
        {
            public readonly float InnerR, InnerG, InnerB, InnerDepthBoost;
            public readonly float FarR, FarG, FarB, FarPeakAlpha;
            public readonly float NearR, NearG, NearB, NearPeakAlpha;
            public readonly float OutR, OutG, OutB, OutlineAlpha;

            public GlowPalette(
                float innerR, float innerG, float innerB, float innerDepthBoost,
                float farR, float farG, float farB, float farPeakAlpha,
                float nearR, float nearG, float nearB, float nearPeakAlpha,
                float outR, float outG, float outB, float outlineAlpha)
            {
                InnerR = innerR; InnerG = innerG; InnerB = innerB; InnerDepthBoost = innerDepthBoost;
                FarR = farR; FarG = farG; FarB = farB; FarPeakAlpha = farPeakAlpha;
                NearR = nearR; NearG = nearG; NearB = nearB; NearPeakAlpha = nearPeakAlpha;
                OutR = outR; OutG = outG; OutB = outB; OutlineAlpha = outlineAlpha;
            }
        }

        // Error / 致死红：保持实机验收通过的 beta.2 精确色板
        private static readonly GlowPalette LethalRedPalette = new GlowPalette(
            innerR: 0.86f, innerG: 0.04f, innerB: 0.08f, innerDepthBoost: 0.08f,
            farR: 0.50f, farG: 0.02f, farB: 0.06f, farPeakAlpha: 0.32f,
            nearR: 0.72f, nearG: 0.02f, nearB: 0.06f, nearPeakAlpha: 0.68f,
            outR: 1.00f, outG: 0.25f, outB: 0.23f, outlineAlpha: 0.82f);

        // Warning / 扣血橙：同结构三层叠影（0.80 亮琥珀橙 outline + 深焦橙近影 + 暗褐橙远晕，内罩更通透）
        private static readonly GlowPalette WarningOrangePalette = new GlowPalette(
            innerR: 0.90f, innerG: 0.42f, innerB: 0.04f, innerDepthBoost: 0.03f,
            farR: 0.48f, farG: 0.16f, farB: 0.02f, farPeakAlpha: 0.28f,
            nearR: 0.74f, nearG: 0.27f, nearB: 0.02f, nearPeakAlpha: 0.64f,
            outR: 1.00f, outG: 0.62f, outB: 0.14f, outlineAlpha: 0.80f);

        /// <summary>
        /// 生成默认红色（Lethal）RGBA32 原始字节数组（向后兼容旧签名）。
        /// </summary>
        public static byte[] GenerateRgba32Bytes(
            float strokeHalfWidth = DefaultStrokeHalfWidth,
            float innerFillAlpha = DefaultInnerFillAlpha,
            float outerGlowStrength = DefaultOuterGlowStrength)
        {
            return GenerateRgba32Bytes(AlertSeverity.Lethal, strokeHalfWidth, innerFillAlpha, outerGlowStrength);
        }

        /// <summary>
        /// 按指定告警级别生成 TextureSize × TextureSize 的 RGBA32 原始字节数组（Unity SetPixels32 兼容）。
        /// </summary>
        public static byte[] GenerateRgba32Bytes(
            AlertSeverity severity,
            float strokeHalfWidth = DefaultStrokeHalfWidth,
            float innerFillAlpha = -1f,
            float outerGlowStrength = DefaultOuterGlowStrength)
        {
            bool isWarning = severity == AlertSeverity.Warning;
            GlowPalette palette = isWarning ? WarningOrangePalette : LethalRedPalette;
            float resolvedInnerFill = innerFillAlpha >= 0f
                ? innerFillAlpha
                : (isWarning ? DefaultWarningInnerFillAlpha : DefaultInnerFillAlpha);

            byte[] rgba = new byte[TextureSize * TextureSize * 4];
            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    ComputePixel(
                        x, y,
                        strokeHalfWidth,
                        resolvedInnerFill,
                        outerGlowStrength,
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
            float strokeHalfWidth,
            float innerFillAlpha,
            float outerGlowStrength,
            out byte r,
            out byte g,
            out byte b,
            out byte a)
        {
            ComputePixel(x, y, strokeHalfWidth, innerFillAlpha, outerGlowStrength, LethalRedPalette, out r, out g, out b, out a);
        }

        private static void ComputePixel(
            int x,
            int y,
            float strokeHalfWidth,
            float innerFillAlpha,
            float outerGlowStrength,
            GlowPalette p,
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

            // Layer 0：卡面内部半透明遮罩（仅作用于 d < 0，边缘略收以突出边界线）
            float inMask = SmoothStep(0.35f, -0.85f, d);
            float innerDepth = d < 0f ? (float)Math.Exp(-Math.Pow(-d / 3.2, 1.50)) : 0f;
            float innerAlpha = Clamp01((innerFillAlpha + p.InnerDepthBoost * innerDepth) * inMask);

            // Layer 3（最底层外扩散）：仅向外部扩散、范围略大、更暗更淡的环境 shadow
            // 严格从轮廓外侧起算，不回渗卡面内部，在 d = OuterGlowPad - 4 前完全归 0
            float farShadowAlpha = 0f;
            if (d > 0.25f)
            {
                float distOut = d - 0.25f;
                float farGate = SmoothStep(0.25f, 2.0f, d);
                float edgeFade = SmoothStep(OuterGlowPad - 3.5f, OuterGlowPad - 11.5f, distOut);
                float farDecay = (float)Math.Exp(-Math.Pow(distOut / 10.0, 1.48));
                farShadowAlpha = Clamp01(p.FarPeakAlpha * farDecay * farGate * edgeFade * outerGlowStrength);
            }

            // Layer 2（紧贴边界外侧）：扩散小、颜色深的紧实 shadow，负责把边界托出来而不产生光污染
            float nearShadowAlpha = 0f;
            if (d > -0.15f)
            {
                float distOut = d > 0.4f ? (d - 0.4f) : 0f;
                float nearGate = SmoothStep(-0.15f, 0.95f, d);
                float nearDecay = (float)Math.Exp(-Math.Pow(distOut / 3.6, 1.60));
                nearShadowAlpha = Clamp01(p.NearPeakAlpha * nearDecay * nearGate * outerGlowStrength);
            }

            // Layer 1（最上层明确边界线）：约 0.80~0.82 透明度的锐利高亮细 outline（抗锯齿窄过渡，无糊边）
            float absD = Math.Abs(d);
            float outlineMask = SmoothStep(strokeHalfWidth + 0.50f, Math.Max(0.15f, strokeHalfWidth - 0.35f), absD);
            float outlineAlpha = outlineMask * p.OutlineAlpha;

            // 自底向上按 Porter-Duff Source-Over 合成：
            // 内罩 -> Layer 3（暗淡大外晕）-> Layer 2（深色小紧实影）-> Layer 1（锐利边界 outline）
            float curR = p.InnerR, curG = p.InnerG, curB = p.InnerB, curA = innerAlpha;
            BlendOver(ref curR, ref curG, ref curB, ref curA, p.FarR, p.FarG, p.FarB, farShadowAlpha);
            BlendOver(ref curR, ref curG, ref curB, ref curA, p.NearR, p.NearG, p.NearB, nearShadowAlpha);
            BlendOver(ref curR, ref curG, ref curB, ref curA, p.OutR, p.OutG, p.OutB, outlineAlpha);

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
