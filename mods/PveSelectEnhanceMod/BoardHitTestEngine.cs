using System;
using System.Collections.Generic;

namespace PveSelectEnhanceMod
{
    /// <summary>
    /// 棋盘候选怪物的视觉状态（零 Unity 依赖，便于纯逻辑回归测试）。
    /// </summary>
    internal enum BoardTargetVisualState
    {
        None = 0,
        Eligible = 1,
        Selected = 2,
        Hovered = 3,
        HoveredSelected = 4
    }

    /// <summary>
    /// 原生轮廓控制器（CharacterOutlineController）的所有权同步动作。
    /// </summary>
    internal enum OutlineSyncAction
    {
        None = 0,
        ApplyState = 1,
        ClearOutline = 2,
        ReleaseOwnershipOnly = 3
    }

    /// <summary>
    /// 棋盘点选目标时的动作决策（零 Unity 依赖，便于纯逻辑回归测试）：
    /// - 选框隐藏且开启「点选自动弹回」时，若目标原本已处于选中状态，保留选中并聚焦镜头+弹回选框，
    ///   绝不盲目调用原版 onClick 把目标悄悄取消选中并继续隐藏选框；
    /// - 选框展开态或关闭自动弹回时，完整沿用原版点击切换语义（选中/取消选中）。
    /// </summary>
    internal enum BoardClickAction
    {
        InvokeNativeToggle = 0,
        KeepSelectedAndRestore = 1
    }

    /// <summary>
    /// 轮廓所有权与异步加载竞态纯决策策略（零 Unity 依赖）：
    /// - 当原生 MarkManager 已标记目标（nativeMarked == true）时，模组主动让权，绝不覆写或清除原生高亮；
    /// - 当 SetOutline(true, ...) 首次异步加载材质期间发生离场、隐藏、开启原生标记或关闭开关时，
    ///   回调落地立刻判定为 ClearOutline 同步清零，彻底封死异步残留轮廓；
    /// - 当加载期间目标状态已变更（如 Eligible -> Hovered / Selected），回调落地立即补刷最新状态。
    /// </summary>
    internal static class BoardOutlinePolicy
    {
        public static BoardClickAction DecideBoardClickAction(
            bool wasSelected,
            bool windowHidden,
            bool autoShowWindow)
        {
            if (windowHidden && autoShowWindow && wasSelected)
                return BoardClickAction.KeepSelectedAndRestore;

            return BoardClickAction.InvokeNativeToggle;
        }

        public static bool ShouldRestoreHiddenWindow(
            bool windowHidden,
            bool autoShowWindow,
            bool isNowSelected)
        {
            return windowHidden && autoShowWindow && isNowSelected;
        }

        public static bool ShouldConsumeDeferredClick(
            bool hasPendingClick,
            int pendingSessionVersion,
            int currentSessionVersion,
            bool sessionActiveVisible,
            bool appFocused,
            bool markActive,
            bool markInputConsumed)
        {
            return hasPendingClick
                && pendingSessionVersion == currentSessionVersion
                && sessionActiveVisible
                && appFocused
                && !markActive
                && !markInputConsumed;
        }

        public static BoardTargetVisualState ResolveVisualState(bool isHovered, bool isSelected)
        {
            if (isHovered)
                return isSelected ? BoardTargetVisualState.HoveredSelected : BoardTargetVisualState.Hovered;
            return isSelected ? BoardTargetVisualState.Selected : BoardTargetVisualState.Eligible;
        }

        public static OutlineSyncAction DecideSyncAction(
            bool shouldShow,
            bool nativeMarked,
            bool modOwnsOutline,
            bool loadInFlight,
            BoardTargetVisualState appliedState,
            BoardTargetVisualState desiredState)
        {
            if (nativeMarked)
                return modOwnsOutline ? OutlineSyncAction.ReleaseOwnershipOnly : OutlineSyncAction.None;

            if (!shouldShow || desiredState == BoardTargetVisualState.None)
                return modOwnsOutline ? OutlineSyncAction.ClearOutline : OutlineSyncAction.None;

            if (loadInFlight)
                return OutlineSyncAction.None;

            if (modOwnsOutline && appliedState == desiredState)
                return OutlineSyncAction.None;

            return OutlineSyncAction.ApplyState;
        }

        public static OutlineSyncAction DecideAsyncCompletionAction(
            int expectedSessionVersion,
            int currentSessionVersion,
            bool sessionActiveVisible,
            bool nativeMarked,
            bool modOwnsOutline,
            BoardTargetVisualState desiredState,
            int expectedOpVersion,
            int currentOpVersion)
        {
            if (nativeMarked)
                return OutlineSyncAction.ReleaseOwnershipOnly;

            if (expectedSessionVersion != currentSessionVersion
                || !sessionActiveVisible
                || !modOwnsOutline
                || desiredState == BoardTargetVisualState.None)
            {
                return OutlineSyncAction.ClearOutline;
            }

            if (expectedOpVersion != currentOpVersion)
                return OutlineSyncAction.ApplyState;

            return OutlineSyncAction.None;
        }

        public static bool IsFullscreenNonInteractiveBackdrop(
            bool isDirectChildOfView,
            bool isPureGraphic,
            bool isInteractiveControl,
            float elemWidth,
            float elemHeight,
            float rootWidth,
            float rootHeight)
        {
            if (!isDirectChildOfView || !isPureGraphic || isInteractiveControl)
                return false;
            if (rootWidth <= 1f || rootHeight <= 1f)
                return false;

            return elemWidth >= rootWidth * 0.8f && elemHeight >= rootHeight * 0.8f;
        }
    }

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

        public static float ComputeRaycastDistance(float minDistance, float cameraFarClip, float maxDistanceCap = 10000f)
        {
            float floor = (float.IsNaN(minDistance) || float.IsInfinity(minDistance) || minDistance <= 0f)
                ? 999f
                : minDistance;
            float cap = (float.IsNaN(maxDistanceCap) || float.IsInfinity(maxDistanceCap) || maxDistanceCap < floor)
                ? floor
                : maxDistanceCap;

            if (float.IsNaN(cameraFarClip) || float.IsInfinity(cameraFarClip) || cameraFarClip <= floor)
                return floor;

            return cameraFarClip > cap ? cap : cameraFarClip;
        }

        public const float DesktopClickDragPixels = 8f;
        public const float TouchClickDragPixels = 20f;

        public static float ResolveClickDragThreshold(bool isTouchScreen)
        {
            return isTouchScreen ? TouchClickDragPixels : DesktopClickDragPixels;
        }

        public static bool ShouldReuseCachedHover(
            bool hasCache,
            int cachedSessionVersion,
            int currentSessionVersion,
            int cachedVisibleCount,
            int currentVisibleCount,
            int framesSinceLastSample,
            int maxReuseFrames,
            float lastScreenX,
            float lastScreenY,
            float curScreenX,
            float curScreenY,
            bool cameraPoseUnchanged,
            bool cachedTargetStillValid)
        {
            if (!hasCache
                || cachedSessionVersion != currentSessionVersion
                || cachedVisibleCount != currentVisibleCount
                || !cameraPoseUnchanged
                || !cachedTargetStillValid)
            {
                return false;
            }

            if (maxReuseFrames <= 0 || framesSinceLastSample < 0 || framesSinceLastSample >= maxReuseFrames)
                return false;

            if (float.IsNaN(lastScreenX) || float.IsNaN(lastScreenY)
                || float.IsNaN(curScreenX) || float.IsNaN(curScreenY))
            {
                return false;
            }

            float dx = curScreenX - lastScreenX;
            float dy = curScreenY - lastScreenY;
            return (dx * dx + dy * dy) <= 0.25f;
        }

        public static bool IsClickNotDrag(float downX, float downY, float upX, float upY, float maxDragPixels = 8f)
        {
            if (float.IsNaN(downX) || float.IsNaN(downY) || float.IsNaN(upX) || float.IsNaN(upY))
                return false;
            if (maxDragPixels < 0f || float.IsNaN(maxDragPixels)) maxDragPixels = 0f;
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
            if (targets == null || targets.Count == 0 || float.IsNaN(pointX) || float.IsNaN(pointY))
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
