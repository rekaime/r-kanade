using System;

namespace DyingMessageMod
{
    /// <summary>
    /// 纯数学有向距离场（SDF）圆角荧光红框纹理生成器（零 Unity 依赖，便于跨端一致与单测验证）：
    /// - 针对 Unity Linear 色彩空间混合衰减与亮色地图背景做了对比度补偿；
    /// - 外层（d &gt; 0）：向卡面外厚实柔和衰减的双层绯红荧光 shadow，最外沿严格归 0 无硬切边；
    /// - 轮廓（d ≈ 0）：高饱和亮绯红细主描边（约 2.7px），精致锐利不生硬；
    /// - 内层（d &lt; 0）：通透深红遮罩 + 贴边内红晕回光，不遮挡白字卡面信息。
    /// </summary>
    public static class RedGlowTextureMath
    {
        public const int TextureSize = 128;
        public const int OuterGlowPad = 26;          // 纹理四周外发光留白像素
        public const float CornerRadius = 14f;       // 圆角半径（对齐卡牌圆角）
        public const int Scale9Margin = 42;          // 26(外晕) + 14(圆角) + 2(过渡) = 42px 九宫格边距

        public const float DefaultStrokeHalfWidth = 1.35f;   // ~2.7px 高饱和细荧光主边
        public const float DefaultInnerFillAlpha = 0.29f;    // Linear 空间补偿后的内层红色透明遮罩
        public const float DefaultOuterGlowStrength = 1.12f; // 面向亮色背景增强的外层荧光强度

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

            // 1) 外层绯红荧光 shadow（d > 0 厚实近场光晕 + 柔滑远场漫射，边缘在 OuterGlowPad-0.8 处平滑归 0）
            float outAlpha = 0f;
            if (d > -1.0f)
            {
                float distOut = d > 0f ? d : 0f;
                float edgeFade = SmoothStep(OuterGlowPad - 0.8f, OuterGlowPad - 7.5f, distOut);
                float nearGlow = (float)Math.Exp(-Math.Pow(distOut / 6.8, 1.42));
                float farGlow = (float)Math.Exp(-Math.Pow(distOut / 15.0, 1.32));
                outAlpha = Clamp01((0.88f * nearGlow + 0.46f * farGlow) * outerGlowStrength * edgeFade);
            }

            // 2) 高饱和细荧光主描边（抗锯齿软边，亮绯红芯不发粉不发白）
            float absD = Math.Abs(d);
            float strokeAlpha = SmoothStep(strokeHalfWidth + 0.95f, Math.Max(0.15f, strokeHalfWidth - 0.35f), absD);

            // 3) 内层深红透明遮罩（d < 0）+ 贴边明显内回光（补偿 Unity Linear 混合衰减）
            float inMask = SmoothStep(0.75f, -0.75f, d);
            float innerRim = d < 0f ? (float)Math.Exp(-Math.Pow(-d / 5.5, 1.30)) : 0f;
            float innerAlpha = Clamp01((innerFillAlpha + 0.28f * innerRim) * inMask);

            // 自底向上按 Porter-Duff Source-Over 合成：内层深红罩 -> 外层绯红荧光 -> 高饱和细主边
            float curR = 0.92f, curG = 0.04f, curB = 0.07f, curA = innerAlpha;

            // 外层荧光仅叠加在轮廓外侧与边缘
            float outerWeight = outAlpha * (1f - inMask * 0.85f);
            BlendOver(ref curR, ref curG, ref curB, ref curA, 1.00f, 0.10f, 0.12f, outerWeight);

            // 细荧光芯主轮廓（高饱和亮绯红，在亮色卡框与粉色棋盘上依然醒目）
            BlendOver(ref curR, ref curG, ref curB, ref curA, 1.00f, 0.22f, 0.18f, strokeAlpha * 0.98f);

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
