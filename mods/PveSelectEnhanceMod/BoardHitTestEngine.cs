using System;
using System.Collections.Generic;

namespace PveSelectEnhanceMod
{
    /// <summary>
    /// 棋盘候选/地图怪物的视觉状态（零 Unity 依赖，便于纯逻辑回归测试）：
    /// - Eligible：合法可选但未悬停/未选中，不常驻 3D 描边与 2D 浮标（彻底消除怪海 O(N) 离屏 RT 开销）；
    /// - Selected / Hovered / HoveredSelected：开启原版 3D 轮廓描边与 2D 浮标；
    /// - UnavailableHovered：不在选框内的存活地图怪悬停态，仅显示暗淡低透明橙色 3D 轮廓（无 2D 浮标）。
    /// </summary>
    internal enum BoardTargetVisualState
    {
        None = 0,
        Eligible = 1,
        Selected = 2,
        Hovered = 3,
        HoveredSelected = 4,
        UnavailableHovered = 5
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

        public static bool ShouldShowOutlineForState(BoardTargetVisualState state)
        {
            return state == BoardTargetVisualState.Selected
                || state == BoardTargetVisualState.Hovered
                || state == BoardTargetVisualState.HoveredSelected
                || state == BoardTargetVisualState.UnavailableHovered;
        }

        /// <summary>
        /// 在首次异步材质加载在途期间，若目标重新变为需要展示（如 A→B→A 划回）或目标视觉态变化，
        /// 需即时恢复所有权并推进版本戳，避免在途回调落地误清刚就绪的轮廓导致闪烁重建。
        /// </summary>
        public static bool ShouldUpdateInFlightIntent(
            bool loadInFlight,
            bool shouldShow,
            bool nativeMarked,
            bool modOwnsOutline,
            BoardTargetVisualState currentDesiredState,
            BoardTargetVisualState desiredState)
        {
            if (!loadInFlight || !shouldShow || nativeMarked || !ShouldShowOutlineForState(desiredState))
                return false;

            return !modOwnsOutline || currentDesiredState != desiredState;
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

            if (!shouldShow || !ShouldShowOutlineForState(desiredState))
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
                || !ShouldShowOutlineForState(desiredState))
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
        public const float OutlineViewportEnterMargin = 90f;
        public const float OutlineViewportExitMargin = 220f;
        public const int OutlineOffscreenGraceFrames = 10;

        public static float ResolveClickDragThreshold(bool isTouchScreen)
        {
            return isTouchScreen ? TouchClickDragPixels : DesktopClickDragPixels;
        }

        public static bool IsRectInsideMargin(
            float minX,
            float minY,
            float maxX,
            float maxY,
            float rootWidth,
            float rootHeight,
            float margin)
        {
            if (rootWidth <= 1f || rootHeight <= 1f)
                return false;

            if (float.IsNaN(minX) || float.IsNaN(minY) || float.IsNaN(maxX) || float.IsNaN(maxY) || float.IsNaN(margin))
                return false;

            if (margin < 0f)
                margin = 0f;

            return maxX >= -margin
                && minX <= rootWidth + margin
                && maxY >= -margin
                && minY <= rootHeight + margin;
        }

        /// <summary>
        /// 相机视口外轮廓裁剪状态机（空间双边距滞回 + 离屏宽限帧）：
        /// - 未开启态仅当原始投影框进入 [−enterMargin, root+enterMargin] 时开启，预热首次材质加载且避免边缘截断；
        /// - 已开启态只要仍在更宽的 [−exitMargin, root+exitMargin] 内即清零离屏计数并保活，消除镜头边缘微抖引发的反复销毁重建；
        /// - 连续超出退出边距或位于相机背面达 graceFrames 帧后再关闭释放临时 RT 与子网格。
        /// </summary>
        public static bool UpdateViewportOutlineState(
            bool currentlyInViewport,
            ref int offscreenFrames,
            bool anyInFront,
            float minX,
            float minY,
            float maxX,
            float maxY,
            float rootWidth,
            float rootHeight,
            float enterMargin,
            float exitMargin,
            int graceFrames)
        {
            if (graceFrames < 0)
                graceFrames = 0;
            if (exitMargin < enterMargin)
                exitMargin = enterMargin;

            if (!currentlyInViewport)
            {
                offscreenFrames = 0;
                if (!anyInFront)
                    return false;

                return IsRectInsideMargin(minX, minY, maxX, maxY, rootWidth, rootHeight, enterMargin);
            }

            if (anyInFront && IsRectInsideMargin(minX, minY, maxX, maxY, rootWidth, rootHeight, exitMargin))
            {
                offscreenFrames = 0;
                return true;
            }

            offscreenFrames++;
            if (offscreenFrames >= graceFrames)
            {
                offscreenFrames = 0;
                return false;
            }

            return true;
        }

        public static bool ShouldReuseCachedProjection(
            bool hasCache,
            int framesSinceLastSample,
            int maxReuseFrames,
            bool cameraPoseUnchanged,
            bool rootSizeUnchanged,
            bool targetPosUnchanged,
            bool forceRefresh)
        {
            if (forceRefresh
                || !hasCache
                || !cameraPoseUnchanged
                || !rootSizeUnchanged
                || !targetPosUnchanged)
            {
                return false;
            }

            if (maxReuseFrames <= 0 || framesSinceLastSample < 0 || framesSinceLastSample >= maxReuseFrames)
                return false;

            return true;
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
