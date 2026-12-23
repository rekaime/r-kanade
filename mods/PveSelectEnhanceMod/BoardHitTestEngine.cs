using System;
using System.Collections.Generic;

namespace PveSelectEnhanceMod
{
    /// <summary>
    /// 纯托管棋盘投影命中与防拖镜头判定内核（零 Unity / FairyGUI 依赖）：
    /// 1) 区分轻点选怪与拖拽视角（位移阈值）；
    /// 2) 对投影后的 2D 候选外包框做命中检测，多怪重叠时优先命中离镜头最近的目标（深度接近时取框中心最近者）；
    /// 3) 统一约束外包框尺寸，避免过小点不中或受特效影响框体过大。
    /// </summary>
    internal static class BoardHitTestEngine
    {
        public struct ProjectedTargetRect
        {
            public int CandidateIndex;
            public float X;
            public float Y;
            public float Width;
            public float Height;
            public float CameraDepth;

            public ProjectedTargetRect(int candidateIndex, float x, float y, float width, float height, float cameraDepth)
            {
                CandidateIndex = candidateIndex;
                X = x;
                Y = y;
                Width = width;
                Height = height;
                CameraDepth = cameraDepth;
            }
        }

        public static bool IsClickNotDrag(float downX, float downY, float upX, float upY, float maxDragPixels = 8f)
        {
            if (maxDragPixels < 0f) maxDragPixels = 0f;
            float dx = upX - downX;
            float dy = upY - downY;
            return (dx * dx + dy * dy) <= (maxDragPixels * maxDragPixels);
        }

        public static void ComputeClampedBox(
            float minX,
            float minY,
            float maxX,
            float maxY,
            float pad,
            float minW,
            float minH,
            float maxW,
            float maxH,
            out float outX,
            out float outY,
            out float outW,
            out float outH)
        {
            float cx = (minX + maxX) * 0.5f;
            float cy = (minY + maxY) * 0.5f;
            float w = (maxX - minX) + pad * 2f;
            float h = (maxY - minY) + pad * 2f;

            if (w < minW) w = minW;
            if (w > maxW) w = maxW;
            if (h < minH) h = minH;
            if (h > maxH) h = maxH;

            outW = w;
            outH = h;
            outX = cx - w * 0.5f;
            outY = cy - h * 0.5f;
        }

        public static int PickCandidateAt(float pointX, float pointY, IList<ProjectedTargetRect> targets)
        {
            if (targets == null || targets.Count == 0)
                return -1;

            int bestCandidate = -1;
            float bestDepth = float.MaxValue;
            float bestCenterDistSq = float.MaxValue;

            for (int i = 0; i < targets.Count; i++)
            {
                ProjectedTargetRect r = targets[i];
                if (r.Width <= 0f || r.Height <= 0f || r.CameraDepth <= 0f)
                    continue;

                if (pointX < r.X || pointX > r.X + r.Width || pointY < r.Y || pointY > r.Y + r.Height)
                    continue;

                float cx = r.X + r.Width * 0.5f;
                float cy = r.Y + r.Height * 0.5f;
                float dx = pointX - cx;
                float dy = pointY - cy;
                float distSq = dx * dx + dy * dy;

                if (bestCandidate < 0)
                {
                    bestCandidate = r.CandidateIndex;
                    bestDepth = r.CameraDepth;
                    bestCenterDistSq = distSq;
                    continue;
                }

                float depthDiff = r.CameraDepth - bestDepth;
                if (depthDiff < -0.15f || (Math.Abs(depthDiff) <= 0.15f && distSq < bestCenterDistSq))
                {
                    bestCandidate = r.CandidateIndex;
                    bestDepth = r.CameraDepth;
                    bestCenterDistSq = distSq;
                }
            }

            return bestCandidate;
        }
    }
}
