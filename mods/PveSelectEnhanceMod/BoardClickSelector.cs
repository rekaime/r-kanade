using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using CesiumLoader.SDK.Logging;
using CesiumLoader.SDK.Runtime;
using Core.Mark;
using Core.Scene;
using Core.Unit;
using Cysharp.Threading.Tasks;
using FairyGUI;
using GameLogic;
using Tools;
using UI;
using UnityEngine;

namespace PveSelectEnhanceMod
{
    /// <summary>
    /// 棋盘直点选怪子模块（路线 B：Hover/已选原生轮廓描边 CharacterOutlineController + 惰性旁路 FairyGUI 名称浮标）：
    /// - 普通待选态（Eligible）不常驻 3D 轮廓与 2D 浮标，将怪海同时活跃轮廓硬封顶在 O(1)（Hover 1 只 + 已选 1~3 只）；
    /// - 鼠标 Hover 可选候选怪切为原版同款 HDR 橙色轮廓高亮 + 顶部名称浮标，已选态切换为翠绿轮廓 + ✓ 浮标（带相机视口外滞回裁剪）；
    /// - 鼠标 Hover 不在选框内的存活地图怪时，仅按需经 3D 射线单槽显示暗淡低透明橙色轮廓（不弹浮标、零额外每帧投影），点击不触发操作；
    /// - 静帧 8 角点投影节流 + 2D 浮标惰性创建，大幅削减怪海 CPU 投影与开窗 FairyGUI 分配；
    /// - 缺少 CharacterOutlineController 或材质加载异常的目标自动降级为旁路 FairyGUI 圆角框，不修改怪物 Prefab 或原生材质；
    /// - 严格追踪轮廓所有权、在途异步加载去重与版本戳：开启原生标记光标、离场、失焦、多指/系统手势中断、热重载关闭或卸载时即时精确还原，绝不残留轮廓或污染原生高亮。
    /// </summary>
    internal sealed class BoardClickSelector
    {
        private const float BoxPadding = 10f;
        private const float MinBoxWidth = 76f;
        private const float MinBoxHeight = 84f;
        private const float MaxBoxWidth = 250f;
        private const float MaxBoxHeight = 260f;
        private const float RedrawSizeEpsilon = 1.5f;
        private const float PositionMoveEpsilon = 0.5f;
        private const float CornerRadius = 14f;
        private const float RaycastMaxDistance = 999f;
        private const int HoverRaycastRefreshFrames = 10;
        private const int ProjectionRefreshFrames = 12;
        private const int MaxColliderCacheEntries = 256;
        private const int MaxNonCandidateOutlineSlots = 64;
        private const int UnityTouchPhaseCanceled = 4;

        // 3D 轮廓描边配色（Hover 橙色与游戏原生 CharacterAnimator.set_Marked 完全一致；不可选暗橙同时压低 RGB 避开 Bloom 并降低 Alpha）
        private static readonly Color OutlineHoverOrangeColor = new Color(1.741101f, 0.6051623f, 0.0f, 1.0f);
        private static readonly Color OutlineUnavailableDimOrangeColor = new Color(0.55f, 0.24f, 0.06f, 0.42f);
        private static readonly Color OutlineSelectedGreenColor = new Color(0.20f, 1.45f, 0.65f, 1.0f);

        // 2D 名称浮标与兜底圆角框配色
        private static readonly Color BadgeHoverOrangeColor = new Color(1.00f, 0.57f, 0.08f, 1.00f);
        private static readonly Color FallbackHoverFillColor = new Color(1.00f, 0.57f, 0.08f, 0.16f);
        private static readonly Color BadgeSelectedGreenColor = new Color(0.16f, 0.84f, 0.45f, 0.98f);
        private static readonly Color FallbackSelectedFillColor = new Color(0.16f, 0.84f, 0.45f, 0.11f);
        private static readonly Color LabelBgColor = new Color(0.05f, 0.08f, 0.15f, 0.84f);

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly FieldInfo FieldOutlineBlurMat = typeof(CharacterOutlineController).GetField("blurMaterial", PrivateInstance);
        private static readonly FieldInfo FieldOutlineStepMat = typeof(CharacterOutlineController).GetField("stepMaterail", PrivateInstance);
        private static readonly FieldInfo FieldOutlineDrawMat = typeof(CharacterOutlineController).GetField("drawMaterial", PrivateInstance);
        private static readonly FieldInfo FieldOutlineIsActive = typeof(CharacterOutlineController).GetField("isOutline", PrivateInstance);
        private static readonly FieldInfo FieldOutlineChildRenderer = typeof(CharacterOutlineController).GetField("childRenderer", PrivateInstance);
        private static readonly MethodInfo MethodOutlineClearAllAsset = typeof(CharacterOutlineController).GetMethod("ClearAllAsset", PrivateInstance);

        private static bool s_reflectionInitialized;
        private static FieldInfo s_stageInstField;
        private static Func<Vector3> s_getMousePosDelegate;
        private static PropertyInfo s_inputMousePosProp;
        private static Func<int> s_getTouchCountDelegate;
        private static PropertyInfo s_inputTouchCountProp;
        private static MethodInfo s_inputGetTouchMethod;
        private static PropertyInfo s_touchFingerIdProp;
        private static PropertyInfo s_touchPhaseProp;
        private static MethodInfo s_physicsRaycastAllMethod;
        private static MethodInfo s_physicsRaycastSingleMethod;
        private static Type s_colliderType;
        private static Type s_raycastHitType;
        private static PropertyInfo s_hitColliderProp;
        private static PropertyInfo s_hitDistanceProp;
        private static bool s_focusProbeUnsupported;

        internal sealed class CandidateItem
        {
            public int Index;
            public long PlayerId;
            public int HeroId;
            public string DisplayName;
            public string OrdinText;
            public bool IsMonster;
            public UIButton_MonsterItem Button;
            public Character CharacterInst;
        }

        private sealed class BoardTargetWrapper
        {
            public CandidateItem Candidate;
            public CharacterAnimator Animator;
            public CharacterOutlineController OutlineController;
            public bool HasNativeOutline;
            public bool ModOwnsOutline;
            public bool OutlineLoadInFlight;
            public int OutlineOpVersion;
            public BoardTargetVisualState DesiredOutlineState;
            public BoardTargetVisualState AppliedOutlineState;
            public List<Renderer> CachedRenderers;
            public GComponent Root;
            public GGraph Frame;
            public GGraph LabelBg;
            public GTextField Label;
            public BoardTargetVisualState LastUiState;
            public float LastW;
            public float LastH;
            public bool HasLastPos;
            public float LastX;
            public float LastY;
            public bool IsActiveInScene;
            public bool HasProjectionCache;
            public int ProjectionCacheFramesReused;
            public Vector3 CachedWorldPos;
            public bool RawAnyInFront;
            public float RawMinX;
            public float RawMinY;
            public float RawMaxX;
            public float RawMaxY;
            public bool InOutlineViewport;
            public int OffscreenGraceFrames;
            public bool HasValidRect;
            public BoardHitTestEngine.ProjectedTargetRect Rect;
        }

        private sealed class NonCandidateOutlineSlot
        {
            public int ControllerInstanceId;
            public Character CharacterInst;
            public CharacterAnimator Animator;
            public CharacterOutlineController OutlineController;
            public bool ModOwnsOutline;
            public bool OutlineLoadInFlight;
            public bool OutlineFailed;
            public int OutlineOpVersion;
            public BoardTargetVisualState DesiredOutlineState;
            public BoardTargetVisualState AppliedOutlineState;
        }

        private readonly ModLogger _log;
        private readonly Action<CandidateItem> _onCandidateClicked;
        private readonly Func<HashSet<long>> _readSelectedIds;
        private readonly Func<Character, bool> _isAliveMonsterCharacter;
        private readonly EventCallback1 _onStageTouchBegin;
        private readonly EventCallback1 _onStageTouchEnd;
        private readonly Action _onPostLateRenderTick;

        private readonly List<BoardTargetWrapper> _wrappers = new List<BoardTargetWrapper>();
        private readonly List<BoardHitTestEngine.ProjectedTargetRect> _visibleRects = new List<BoardHitTestEngine.ProjectedTargetRect>();
        private readonly Dictionary<int, int> _colliderIdToWrapperIndex = new Dictionary<int, int>();
        private readonly Dictionary<int, Character> _colliderIdToNonCandidate = new Dictionary<int, Character>();
        private readonly Dictionary<int, NonCandidateOutlineSlot> _nonCandidateSlots = new Dictionary<int, NonCandidateOutlineSlot>();
        private readonly object[] _raycastAllArgs = new object[3];
        private readonly object[] _raycastSingleArgs = new object[4];
        private readonly object[] _getTouchArgs = new object[1];

        private BattleSelectMonsterWindow _window;
        private UIBattleSelectMonsterWindow _view;
        private GComponent _hostLayer;
        private NonCandidateOutlineSlot _activeNonCandidateSlot;

        private int _sessionVersion;
        private int _characterLayerMask = -1;
        private bool _stageHooked;
        private bool _isActiveVisible;
        private bool _lastOnlyWhenHidden;
        private bool _lastAllowInteract;
        private bool _postLatePending;
        private bool _hasPendingClick;
        private int _pendingClickSessionVersion;
        private Vector2 _pendingClickStagePos;
        private bool _trackingPointer;
        private int _trackingTouchId = -1;
        private Vector2 _pointerDownStagePos;
        private int _hoveredCandidateIndex = -1;
        private bool _hasHoverCache;
        private int _hoverCacheSessionVersion;
        private int _hoverCacheFramesReused;
        private int _hoverCacheVisibleCount;
        private Vector3 _hoverCacheScreenPos;
        private Camera _hoverCacheCamera;
        private Vector3 _hoverCacheCamPos;
        private Quaternion _hoverCacheCamRot;
        private float _hoverCacheCamFov;
        private int _hoverCacheResult = -1;
        private Character _hoverCacheNonCandidate;
        private bool _hasProjCameraAnchor;
        private Camera _projAnchorCamera;
        private Vector3 _projAnchorCamPos;
        private Quaternion _projAnchorCamRot;
        private float _projAnchorCamFov;
        private float _projAnchorRootW;
        private float _projAnchorRootH;
        private bool _tickDisabled;
        private bool _tickErrorLogged;
        private bool _raycastErrorLogged;
        private bool _raycastDisabled;
        private bool _outlineFallbackLogged;
        private bool _postLateDisabled;
        private bool _postLateFallbackLogged;

        public bool HasSession => _hostLayer != null && !_hostLayer.isDisposed && _wrappers.Count > 0;

        public BoardClickSelector(
            ModLogger log,
            Action<CandidateItem> onCandidateClicked,
            Func<HashSet<long>> readSelectedIds,
            Func<Character, bool> isAliveMonsterCharacter = null)
        {
            _log = log;
            _onCandidateClicked = onCandidateClicked;
            _readSelectedIds = readSelectedIds;
            _isAliveMonsterCharacter = isAliveMonsterCharacter;
            _onStageTouchBegin = HandleStageTouchBegin;
            _onStageTouchEnd = HandleStageTouchEnd;
            _onPostLateRenderTick = HandlePostLateRenderTick;
        }

        public void ResetBattleCache()
        {
            _characterLayerMask = -1;
            ResetErrorState();
        }

        public void ResetErrorState()
        {
            _tickDisabled = false;
            _tickErrorLogged = false;
            _raycastDisabled = false;
            _raycastErrorLogged = false;
            _outlineFallbackLogged = false;
            _postLateDisabled = false;
            _postLateFallbackLogged = false;
        }

        public void Attach(
            BattleSelectMonsterWindow window,
            UIBattleSelectMonsterWindow view,
            IList<CandidateItem> candidates,
            bool onlyWhenHidden)
        {
            Detach();

            if (window == null || window.isDisposed || view == null || candidates == null || candidates.Count == 0)
                return;

            EnsureReflectionInitialized();

            GRoot root = GRoot.inst;
            if (root == null || root.isDisposed)
                return;

            GComponent host = new GComponent();
            host.name = "cesium-pve-select-board-host";
            host.opaque = false;
            host.touchable = false;
            host.SetXY(0f, 0f);
            host.SetSize(root.width, root.height);
            host.sortingOrder = Math.Max(0, window.sortingOrder - 1);
            host.visible = false;

            int winIdx = root.GetChildIndex(window);
            if (winIdx >= 0)
                root.AddChildAt(host, winIdx);
            else
                root.AddChild(host);

            int outlineControllerCount = 0;
            int characterLayerMask = ResolveCharacterLayerMaskSafe();

            for (int i = 0; i < candidates.Count; i++)
            {
                CandidateItem item = candidates[i];
                if (item == null || item.Button == null || item.Button.isDisposed || !item.Button.touchable)
                    continue;
                if (!IsUnityObjectAliveSafe(item.CharacterInst))
                    continue;

                CharacterAnimator anim = ResolveCharacterAnimatorSafe(item.CharacterInst);
                CharacterOutlineController outlineCtrl = ResolveOutlineControllerSafe(item.CharacterInst, anim);
                bool hasNativeOutline = IsUnityObjectAliveSafe(outlineCtrl);
                if (hasNativeOutline)
                    outlineControllerCount++;

                BoardTargetWrapper wrapper = CreateWrapper(item, anim, outlineCtrl, hasNativeOutline);
                int wrapperIdx = _wrappers.Count;
                _wrappers.Add(wrapper);
                CacheCandidateCollidersSafe(item.CharacterInst, wrapperIdx, characterLayerMask, _colliderIdToWrapperIndex);
            }

            if (_wrappers.Count == 0)
            {
                _colliderIdToWrapperIndex.Clear();
                _colliderIdToNonCandidate.Clear();
                host.RemoveFromParent();
                host.Dispose();
                return;
            }

            _sessionVersion++;
            _window = window;
            _view = view;
            _hostLayer = host;
            _hoveredCandidateIndex = -1;
            InvalidateHoverCache();
            _hasProjCameraAnchor = false;
            _projAnchorCamera = null;
            _activeNonCandidateSlot = null;
            _trackingPointer = false;
            _trackingTouchId = -1;
            _hasPendingClick = false;
            _isActiveVisible = false;
            _lastOnlyWhenHidden = onlyWhenHidden;
            _lastAllowInteract = true;
            _tickDisabled = false;

            HookStageEventsSafe();

            _log?.Info(string.Format(
                "棋盘直点选怪已挂载（候选={0}，原生轮廓描边={1}/{0}，仅隐藏态={2}）。",
                _wrappers.Count,
                outlineControllerCount,
                onlyWhenHidden));
        }

        public void Detach()
        {
            _sessionVersion++;
            UnhookStageEventsSafe();
            _trackingPointer = false;
            _trackingTouchId = -1;
            _hasPendingClick = false;
            _hoveredCandidateIndex = -1;
            InvalidateHoverCache();
            _hasProjCameraAnchor = false;
            _projAnchorCamera = null;
            _isActiveVisible = false;

            ClearAllModOutlines();

            for (int i = 0; i < _wrappers.Count; i++)
            {
                BoardTargetWrapper w = _wrappers[i];
                if (w != null && w.Root != null && !w.Root.isDisposed)
                {
                    w.Root.RemoveFromParent();
                    w.Root.Dispose();
                }
            }
            _wrappers.Clear();
            _visibleRects.Clear();
            _colliderIdToWrapperIndex.Clear();
            _colliderIdToNonCandidate.Clear();
            _nonCandidateSlots.Clear();
            _activeNonCandidateSlot = null;

            if (_hostLayer != null && !_hostLayer.isDisposed)
            {
                _hostLayer.RemoveFromParent();
                _hostLayer.Dispose();
            }
            _hostLayer = null;
            _window = null;
            _view = null;
        }

        private void TripCircuitBreaker(string context, Exception ex)
        {
            _tickDisabled = true;
            if (!_tickErrorLogged)
            {
                _tickErrorLogged = true;
                _log?.Warn(context + "，已熔断本场点选（热重载配置可恢复）：" + ex.Message);
            }
            DeactivateVisualSession();
        }

        private void DeactivateVisualSession()
        {
            bool hadVisuals = _isActiveVisible;
            _isActiveVisible = false;
            _hoveredCandidateIndex = -1;
            InvalidateHoverCache();
            _hasProjCameraAnchor = false;
            _projAnchorCamera = null;
            _trackingPointer = false;
            _trackingTouchId = -1;
            _hasPendingClick = false;
            if (hadVisuals || _hostLayer != null)
            {
                ClearAllModOutlines();
                for (int i = 0; i < _wrappers.Count; i++)
                {
                    BoardTargetWrapper w = _wrappers[i];
                    if (w == null) continue;
                    w.HasProjectionCache = false;
                    w.HasValidRect = false;
                    w.InOutlineViewport = false;
                    w.OffscreenGraceFrames = 0;
                    if (w.Root != null && !w.Root.isDisposed && w.Root.visible)
                    {
                        w.Root.visible = false;
                    }
                }
                if (_hostLayer != null && !_hostLayer.isDisposed)
                {
                    _hostLayer.visible = false;
                }
            }
        }

        private void InvalidateHoverCache()
        {
            _hasHoverCache = false;
            _hoverCacheFramesReused = 0;
            _hoverCacheVisibleCount = 0;
            _hoverCacheCamera = null;
            _hoverCacheResult = -1;
            _hoverCacheNonCandidate = null;
        }

        public void Tick(bool onlyWhenHidden, bool allowInteract = true)
        {
            if (_tickDisabled || _hostLayer == null || _hostLayer.isDisposed || _window == null || _window.isDisposed || _view == null)
                return;

            try
            {
                TickCore(onlyWhenHidden, allowInteract);
            }
            catch (Exception ex)
            {
                TripCircuitBreaker("棋盘点选更新异常", ex);
            }
        }

        private void TickCore(bool onlyWhenHidden, bool allowInteract)
        {
            _lastOnlyWhenHidden = onlyWhenHidden;
            _lastAllowInteract = allowInteract;

            bool windowHidden = _view.Hide != null && _view.Hide.selectedIndex != 0;
            bool markActive = IsNativeMarkModeActiveSafe();
            bool shouldShow = allowInteract && _window.isShowing && !markActive && (!onlyWhenHidden || windowHidden);

            if (!shouldShow)
            {
                if (_isActiveVisible || _hasPendingClick)
                {
                    DeactivateVisualSession();
                }
                return;
            }

            Camera cam = ResolveBattleCameraSafe();
            if (!IsUnityObjectAliveSafe(cam))
            {
                if (_isActiveVisible || _hasPendingClick)
                {
                    DeactivateVisualSession();
                }
                return;
            }

            GRoot root = GRoot.inst;
            if (root == null || root.isDisposed)
                return;

            if (Math.Abs(_hostLayer.width - root.width) > 0.5f || Math.Abs(_hostLayer.height - root.height) > 0.5f)
            {
                _hostLayer.SetSize(root.width, root.height);
            }

            int desiredOrder = Math.Max(0, _window.sortingOrder - 1);
            if (_hostLayer.sortingOrder != desiredOrder)
            {
                _hostLayer.sortingOrder = desiredOrder;
            }

            _hostLayer.visible = true;
            _isActiveVisible = true;

            // 触屏多指缩放/手势期间立即取消点击追踪，防止松手误点选怪
            if (Stage.touchScreen)
            {
                Stage curStage = TryGetStageSafe();
                if (curStage != null && ReadTouchCountSafe(curStage) > 1)
                {
                    _trackingPointer = false;
                    _trackingTouchId = -1;
                    _hasPendingClick = false;
                }
            }

            // 将相机投影、悬停判定与延迟点击结算统一对齐到 PlayerLoopTiming.LastPostLateUpdate（晚于 CinemachineBrain.LateUpdate 与所有 PostLateUpdate 相机 Mod，如 FreeCameraMod）
            if (!SchedulePostLateRenderTick())
            {
                SyncCameraDrivenStateCore(cam, root);
            }
        }

        private bool SchedulePostLateRenderTick()
        {
            if (_postLateDisabled)
                return false;

            if (_postLatePending)
                return true;

            _postLatePending = true;
            try
            {
                PostLastPostLateUpdateSafe(_onPostLateRenderTick);
                return true;
            }
            catch (Exception ex)
            {
                _postLatePending = false;
                _postLateDisabled = true;
                if (!_postLateFallbackLogged)
                {
                    _postLateFallbackLogged = true;
                    _log?.Warn("后置渲染相机同步调度不可用，已熔断并退回常规帧更新（热重载配置可恢复）：" + ex.Message);
                }
                return false;
            }
        }

        private void HandlePostLateRenderTick()
        {
            _postLatePending = false;

            if (_tickDisabled || !_isActiveVisible || _hostLayer == null || _hostLayer.isDisposed || _window == null || _window.isDisposed || _view == null)
            {
                _hasPendingClick = false;
                return;
            }

            try
            {
                bool listTouchable = _view.list_Monster != null && !_view.list_Monster.isDisposed && _view.list_Monster.touchable;
                bool windowHidden = _view.Hide != null && _view.Hide.selectedIndex != 0;
                bool markActive = IsNativeMarkModeActiveSafe();
                bool stillShouldShow = _lastAllowInteract
                    && listTouchable
                    && _window.isShowing
                    && !markActive
                    && (!_lastOnlyWhenHidden || windowHidden);

                if (!stillShouldShow)
                {
                    DeactivateVisualSession();
                    return;
                }

                Camera cam = ResolveBattleCameraSafe();
                if (!IsUnityObjectAliveSafe(cam))
                {
                    DeactivateVisualSession();
                    return;
                }

                GRoot root = GRoot.inst;
                if (root == null || root.isDisposed)
                {
                    _hasPendingClick = false;
                    return;
                }

                SyncCameraDrivenStateCore(cam, root);
            }
            catch (Exception ex)
            {
                TripCircuitBreaker("棋盘点选后置相机同步异常", ex);
            }
        }

        private void SyncCameraDrivenStateCore(Camera cam, GRoot root)
        {
            _visibleRects.Clear();

            float stageH = GetStageHeightSafe();
            ReadCameraPoseSafe(cam, out Vector3 camPos, out Quaternion camRot, out float camFov);

            bool projCameraUnchanged = _hasProjCameraAnchor
                && ReferenceEquals(_projAnchorCamera, cam)
                && (camPos - _projAnchorCamPos).sqrMagnitude <= 1e-6f
                && Math.Abs(Quaternion.Dot(camRot, _projAnchorCamRot)) >= 0.999999f
                && Math.Abs(camFov - _projAnchorCamFov) <= 0.01f;
            bool projRootUnchanged = _hasProjCameraAnchor
                && Math.Abs(root.width - _projAnchorRootW) <= 0.5f
                && Math.Abs(root.height - _projAnchorRootH) <= 0.5f;

            if (!projCameraUnchanged || !projRootUnchanged)
            {
                _hasProjCameraAnchor = true;
                _projAnchorCamera = cam;
                _projAnchorCamPos = camPos;
                _projAnchorCamRot = camRot;
                _projAnchorCamFov = camFov;
                _projAnchorRootW = root.width;
                _projAnchorRootH = root.height;
            }

            bool forceProjectionRefresh = _hasPendingClick;
            for (int i = 0; i < _wrappers.Count; i++)
            {
                BoardTargetWrapper w = _wrappers[i];
                bool btnSelectable = w.Candidate.Button != null && !w.Candidate.Button.isDisposed && w.Candidate.Button.touchable;
                if (btnSelectable && TryReadCandidateWorldPosSafe(w.Candidate.CharacterInst, out Vector3 worldPos))
                {
                    w.IsActiveInScene = true;
                    bool targetPosUnchanged = w.HasProjectionCache
                        && (worldPos - w.CachedWorldPos).sqrMagnitude <= 1e-4f;

                    bool reuseProjection = BoardHitTestEngine.ShouldReuseCachedProjection(
                        w.HasProjectionCache,
                        w.ProjectionCacheFramesReused,
                        ProjectionRefreshFrames,
                        projCameraUnchanged,
                        projRootUnchanged,
                        targetPosUnchanged,
                        forceProjectionRefresh);

                    if (reuseProjection)
                    {
                        w.ProjectionCacheFramesReused++;
                    }
                    else
                    {
                        bool hadPrevCache = w.HasProjectionCache;
                        TryProjectCandidateSafe(
                            cam,
                            root,
                            stageH,
                            w,
                            out BoardHitTestEngine.ProjectedTargetRect rect,
                            out bool hasValidRect,
                            out bool anyInFront,
                            out float rawMinX,
                            out float rawMinY,
                            out float rawMaxX,
                            out float rawMaxY);

                        bool globalRefresh = !hadPrevCache
                            || !projCameraUnchanged
                            || !projRootUnchanged
                            || forceProjectionRefresh;
                        w.HasValidRect = hasValidRect;
                        w.Rect = rect;
                        w.RawAnyInFront = anyInFront;
                        w.RawMinX = rawMinX;
                        w.RawMinY = rawMinY;
                        w.RawMaxX = rawMaxX;
                        w.RawMaxY = rawMaxY;
                        w.CachedWorldPos = worldPos;
                        w.HasProjectionCache = true;
                        w.ProjectionCacheFramesReused = globalRefresh ? (i % ProjectionRefreshFrames) : 0;
                    }

                    // 无论是否复用投影缓存，每帧推进视口裁剪滞回与离屏宽限计数，保证镜头停下后屏外已选怪能如期释放 RT
                    int offscreenFrames = w.OffscreenGraceFrames;
                    w.InOutlineViewport = BoardHitTestEngine.UpdateViewportOutlineState(
                        w.InOutlineViewport,
                        ref offscreenFrames,
                        w.RawAnyInFront,
                        w.RawMinX,
                        w.RawMinY,
                        w.RawMaxX,
                        w.RawMaxY,
                        root.width,
                        root.height,
                        BoardHitTestEngine.OutlineViewportEnterMargin,
                        BoardHitTestEngine.OutlineViewportExitMargin,
                        BoardHitTestEngine.OutlineOffscreenGraceFrames);
                    w.OffscreenGraceFrames = offscreenFrames;

                    if (w.HasValidRect)
                    {
                        _visibleRects.Add(w.Rect);
                    }
                }
                else
                {
                    w.IsActiveInScene = false;
                    w.HasProjectionCache = false;
                    w.HasValidRect = false;
                    w.InOutlineViewport = false;
                    w.OffscreenGraceFrames = 0;
                    if (w.Root != null && !w.Root.isDisposed && w.Root.visible)
                    {
                        w.Root.visible = false;
                    }
                }
            }

            Character hoveredNonCandidate = null;
            bool appFocused = TryCheckAppFocused();
            if (!appFocused)
            {
                _trackingPointer = false;
                _trackingTouchId = -1;
                _hasPendingClick = false;
                _hoveredCandidateIndex = -1;
                InvalidateHoverCache();
            }
            else
            {
                _hoveredCandidateIndex = ResolveHoveredTarget(
                    cam,
                    root,
                    stageH,
                    camPos,
                    camRot,
                    camFov,
                    out hoveredNonCandidate);
            }

            HashSet<long> selectedIds = _readSelectedIds != null ? _readSelectedIds() : null;

            for (int i = 0; i < _wrappers.Count; i++)
            {
                BoardTargetWrapper w = _wrappers[i];
                if (!w.IsActiveInScene)
                {
                    if (w.HasNativeOutline)
                    {
                        SyncWrapperNativeOutline(w, shouldShow: false, BoardTargetVisualState.None);
                    }
                    if (w.Root != null && !w.Root.isDisposed && w.Root.visible)
                    {
                        w.Root.visible = false;
                    }
                    continue;
                }

                bool isSelected = selectedIds != null && selectedIds.Contains(w.Candidate.PlayerId);
                bool isHovered = w.Candidate.Index == _hoveredCandidateIndex;
                BoardTargetVisualState targetState = BoardOutlinePolicy.ResolveVisualState(isHovered, isSelected);
                bool showVisual = BoardOutlinePolicy.ShouldShowOutlineForState(targetState);

                if (w.HasNativeOutline)
                {
                    bool allowOutlineByViewport = isHovered || w.InOutlineViewport;
                    SyncWrapperNativeOutline(w, shouldShow: showVisual && allowOutlineByViewport, targetState);
                }

                if (showVisual && w.HasValidRect)
                {
                    EnsureWrapperOverlayCreated(w);
                    if (w.Root != null && !w.Root.isDisposed)
                    {
                        if (!w.HasLastPos
                            || Math.Abs(w.Rect.X - w.LastX) > PositionMoveEpsilon
                            || Math.Abs(w.Rect.Y - w.LastY) > PositionMoveEpsilon)
                        {
                            w.Root.SetXY(w.Rect.X, w.Rect.Y);
                            w.LastX = w.Rect.X;
                            w.LastY = w.Rect.Y;
                            w.HasLastPos = true;
                        }
                        if (!w.Root.visible)
                        {
                            w.Root.visible = true;
                        }
                        ApplyWrapperOverlayUi(w, targetState);
                    }
                }
                else if (w.Root != null && !w.Root.isDisposed && w.Root.visible)
                {
                    w.Root.visible = false;
                }
            }

            SyncNonCandidateHoverOutline(hoveredNonCandidate);

            if (_hasPendingClick)
            {
                int pendingSession = _pendingClickSessionVersion;
                Vector2 clickStagePos = _pendingClickStagePos;
                _hasPendingClick = false;

                if (BoardOutlinePolicy.ShouldConsumeDeferredClick(
                    hasPendingClick: true,
                    pendingSessionVersion: pendingSession,
                    currentSessionVersion: _sessionVersion,
                    sessionActiveVisible: _isActiveVisible,
                    appFocused: appFocused,
                    markActive: IsNativeMarkModeActiveSafe(),
                    markInputConsumed: IsMarkInputConsumedSafe()))
                {
                    ResolveAndDispatchClick(cam, root, stageH, clickStagePos);
                }
            }
        }

        private void ResolveAndDispatchClick(Camera cam, GRoot root, float stageH, Vector2 upStagePos)
        {
            int hitCandidateIndex = -1;

            if (IsUnityObjectAliveSafe(cam) && stageH > 1f)
            {
                Vector3 unityScreenPos = new Vector3(upStagePos.x, stageH - upStagePos.y, 0f);
                hitCandidateIndex = TryRaycastTarget(cam, unityScreenPos, allowNonCandidate: false, out _);
            }

            if (hitCandidateIndex < 0)
            {
                Vector2 localPos = root.GlobalToLocal(upStagePos);
                hitCandidateIndex = BoardHitTestEngine.PickCandidateAt(localPos.x, localPos.y, _visibleRects);
            }

            if (hitCandidateIndex < 0)
                return;

            for (int i = 0; i < _wrappers.Count; i++)
            {
                BoardTargetWrapper w = _wrappers[i];
                if (w.Candidate.Index == hitCandidateIndex)
                {
                    if (w.Candidate.Button != null && !w.Candidate.Button.isDisposed && w.Candidate.Button.touchable
                        && IsCandidateActiveInSceneSafe(w.Candidate.CharacterInst))
                    {
                        _onCandidateClicked?.Invoke(w.Candidate);
                    }
                    break;
                }
            }
        }

        private int ResolveHoveredTarget(
            Camera cam,
            GRoot root,
            float stageH,
            Vector3 camPos,
            Quaternion camRot,
            float camFov,
            out Character nonCandidateMonster)
        {
            nonCandidateMonster = null;

            if (IsPointerOnBlockingUi(overrideTarget: null))
            {
                InvalidateHoverCache();
                return -1;
            }

            if (!TrySamplePointerPositions(stageH, out Vector3 unityScreenPos, out Vector2 stagePos))
            {
                InvalidateHoverCache();
                return -1;
            }

            bool cameraPoseUnchanged = _hasHoverCache
                && ReferenceEquals(_hoverCacheCamera, cam)
                && (camPos - _hoverCacheCamPos).sqrMagnitude <= 1e-6f
                && Math.Abs(Quaternion.Dot(camRot, _hoverCacheCamRot)) >= 0.999999f
                && Math.Abs(camFov - _hoverCacheCamFov) <= 0.01f;
            bool cachedTargetValid = IsCachedHoverTargetStillValid(_hoverCacheResult, _hoverCacheNonCandidate);

            if (BoardHitTestEngine.ShouldReuseCachedHover(
                _hasHoverCache,
                _hoverCacheSessionVersion,
                _sessionVersion,
                _hoverCacheVisibleCount,
                _visibleRects.Count,
                _hoverCacheFramesReused,
                HoverRaycastRefreshFrames,
                _hoverCacheScreenPos.x,
                _hoverCacheScreenPos.y,
                unityScreenPos.x,
                unityScreenPos.y,
                cameraPoseUnchanged,
                cachedTargetValid))
            {
                _hoverCacheFramesReused++;
                nonCandidateMonster = _hoverCacheResult < 0 ? _hoverCacheNonCandidate : null;
                return _hoverCacheResult;
            }

            int result = TryRaycastTarget(cam, unityScreenPos, allowNonCandidate: true, out Character rayNonCandidate);
            if (result < 0)
            {
                Vector2 localPos = root.GlobalToLocal(stagePos);
                result = BoardHitTestEngine.PickCandidateAt(localPos.x, localPos.y, _visibleRects);
            }

            // 合法候选怪绝对优先：命中候选时丢弃同射线上的非候选怪
            nonCandidateMonster = result < 0 ? rayNonCandidate : null;

            _hasHoverCache = true;
            _hoverCacheSessionVersion = _sessionVersion;
            _hoverCacheFramesReused = 0;
            _hoverCacheVisibleCount = _visibleRects.Count;
            _hoverCacheScreenPos = unityScreenPos;
            _hoverCacheCamera = cam;
            _hoverCacheCamPos = camPos;
            _hoverCacheCamRot = camRot;
            _hoverCacheCamFov = camFov;
            _hoverCacheResult = result;
            _hoverCacheNonCandidate = nonCandidateMonster;
            return result;
        }

        private bool IsCachedHoverTargetStillValid(int candidateIndex, Character nonCandidate)
        {
            if (candidateIndex >= 0)
            {
                for (int i = 0; i < _wrappers.Count; i++)
                {
                    BoardTargetWrapper w = _wrappers[i];
                    if (w.Candidate.Index != candidateIndex)
                        continue;

                    return w.Candidate.Button != null
                        && !w.Candidate.Button.isDisposed
                        && w.Candidate.Button.touchable
                        && IsCandidateActiveInSceneSafe(w.Candidate.CharacterInst);
                }

                return false;
            }

            if (!ReferenceEquals(nonCandidate, null))
            {
                return IsNonCandidateMonsterHoverableSafe(nonCandidate);
            }

            return true;
        }

        private void HandleStageTouchBegin(EventContext ctx)
        {
            if (!_isActiveVisible || ctx == null)
                return;

            try
            {
                if (!TryCheckAppFocused() || !IsLeftMouseOrTouchSafe(ctx))
                {
                    _trackingPointer = false;
                    _trackingTouchId = -1;
                    return;
                }

                if (Stage.touchScreen)
                {
                    Stage stage = TryGetStageSafe();
                    if (stage != null && ReadTouchCountSafe(stage) > 1)
                    {
                        _trackingPointer = false;
                        _trackingTouchId = -1;
                        return;
                    }
                }

                DisplayObject initiatorTarget = GetContextInitiatorSafe(ctx);
                if (IsPointerOnBlockingUi(initiatorTarget) || IsNativeMarkModeActiveSafe() || IsMarkInputConsumedSafe())
                {
                    _trackingPointer = false;
                    _trackingTouchId = -1;
                    return;
                }

                _pointerDownStagePos = GetContextPositionSafe(ctx);
                _trackingTouchId = GetContextTouchIdSafe(ctx);
                _trackingPointer = true;
            }
            catch (Exception ex)
            {
                _trackingPointer = false;
                _trackingTouchId = -1;
                _log?.Warn("棋盘点选按下事件异常：" + ex.Message);
            }
        }

        private void HandleStageTouchEnd(EventContext ctx)
        {
            if (!_trackingPointer || ctx == null)
                return;

            try
            {
                int touchId = GetContextTouchIdSafe(ctx);
                if (touchId != _trackingTouchId)
                {
                    // 非当前追踪手指抬起（多指干扰），安全取消本次点选追踪
                    _trackingPointer = false;
                    _trackingTouchId = -1;
                    return;
                }

                _trackingPointer = false;
                _trackingTouchId = -1;

                if (!_isActiveVisible)
                    return;

                if (!TryCheckAppFocused() || !IsLeftMouseOrTouchSafe(ctx))
                    return;

                if (Stage.touchScreen && IsTouchCanceledSafe(touchId))
                    return;

                DisplayObject initiatorTarget = GetContextInitiatorSafe(ctx);
                if (IsPointerOnBlockingUi(initiatorTarget) || IsNativeMarkModeActiveSafe() || IsMarkInputConsumedSafe())
                    return;

                Vector2 upStagePos = GetContextPositionSafe(ctx);
                float maxDragPixels = BoardHitTestEngine.ResolveClickDragThreshold(Stage.touchScreen);
                if (!BoardHitTestEngine.IsClickNotDrag(
                    _pointerDownStagePos.x, _pointerDownStagePos.y,
                    upStagePos.x, upStagePos.y,
                    maxDragPixels))
                {
                    return;
                }

                // FairyGUI StageEngine.LateUpdate 早于 PostLateUpdate 相机 Mod（如 FreeCameraMod）运行；
                // 将本次合法轻点投递至同帧 LastPostLateUpdate，在最终渲染相机位姿下完成 3D 射线与 2D 投影框命中
                _pendingClickStagePos = upStagePos;
                _pendingClickSessionVersion = _sessionVersion;
                _hasPendingClick = true;

                if (!SchedulePostLateRenderTick())
                {
                    _hasPendingClick = false;
                    GRoot root = GRoot.inst;
                    if (root == null || root.isDisposed)
                        return;

                    Camera cam = ResolveBattleCameraSafe();
                    float stageH = GetStageHeightSafe();
                    ResolveAndDispatchClick(cam, root, stageH, upStagePos);
                }
            }
            catch (Exception ex)
            {
                _trackingPointer = false;
                _trackingTouchId = -1;
                _hasPendingClick = false;
                _log?.Warn("棋盘点选抬起命中异常：" + ex.Message);
            }
        }

        // =====================================================================
        // 原生轮廓描边驱动与异步加载竞态/反风暴保护
        // =====================================================================

        private void SyncWrapperNativeOutline(
            BoardTargetWrapper w,
            bool shouldShow,
            BoardTargetVisualState desiredState)
        {
            if (w == null || !w.HasNativeOutline || !IsUnityObjectAliveSafe(w.OutlineController))
                return;

            bool nativeMarked = IsNativeMarkedSafe(w.Animator);

            // 材质首次异步加载在途期间，若目标重新变为需要展示（A→B→A 划回）或状态变化，即时恢复所有权与版本戳，绝不重发 SetOutline/GetMaterial
            if (BoardOutlinePolicy.ShouldUpdateInFlightIntent(
                w.OutlineLoadInFlight,
                shouldShow,
                nativeMarked,
                w.ModOwnsOutline,
                w.DesiredOutlineState,
                desiredState))
            {
                w.ModOwnsOutline = true;
                w.DesiredOutlineState = desiredState;
                w.OutlineOpVersion++;
            }

            OutlineSyncAction action = BoardOutlinePolicy.DecideSyncAction(
                shouldShow,
                nativeMarked,
                w.ModOwnsOutline,
                w.OutlineLoadInFlight,
                w.AppliedOutlineState,
                desiredState);

            switch (action)
            {
                case OutlineSyncAction.ReleaseOwnershipOnly:
                    w.ModOwnsOutline = false;
                    w.DesiredOutlineState = BoardTargetVisualState.None;
                    w.AppliedOutlineState = BoardTargetVisualState.None;
                    w.OutlineOpVersion++;
                    break;

                case OutlineSyncAction.ClearOutline:
                    ClearWrapperOutline(w);
                    break;

                case OutlineSyncAction.ApplyState:
                    ApplyWrapperOutline(w, desiredState);
                    break;
            }
        }

        private void ApplyWrapperOutline(BoardTargetWrapper w, BoardTargetVisualState desiredState)
        {
            CharacterOutlineController ctrl = w.OutlineController;
            if (!IsUnityObjectAliveSafe(ctrl))
                return;

            Color targetColor = ResolveOutlineColor(desiredState);
            w.DesiredOutlineState = desiredState;
            w.ModOwnsOutline = true;
            w.OutlineOpVersion++;

            int expectedSession = _sessionVersion;
            int expectedOp = w.OutlineOpVersion;

            try
            {
                UniTask.Awaiter awaiter = StartSetOutlineSafe(ctrl, true, targetColor);
                if (awaiter.IsCompleted)
                {
                    CompleteAwaiterSafe(awaiter);
                    if (!AreOutlineMaterialsReadySafe(ctrl))
                    {
                        TrySafeClearOutlineBeforeDegrade(ctrl, w.Animator);
                        DegradeWrapperToFallback(w, "原生轮廓材质未就绪");
                        return;
                    }
                    w.OutlineLoadInFlight = false;
                    w.AppliedOutlineState = desiredState;
                    return;
                }

                // 首次加载 Outline 材质是异步 UniTask：标记在途防重入风暴，落地回调按版本戳二次校验
                w.OutlineLoadInFlight = true;
                w.AppliedOutlineState = BoardTargetVisualState.None;
                awaiter.OnCompleted(() => OnOutlineAsyncCompleted(ctrl, w.Animator, w, expectedSession, expectedOp, awaiter));
            }
            catch (Exception ex)
            {
                TrySafeClearOutlineBeforeDegrade(ctrl, w.Animator);
                DegradeWrapperToFallback(w, ex.Message);
            }
        }

        private void OnOutlineAsyncCompleted(
            CharacterOutlineController ctrl,
            CharacterAnimator anim,
            BoardTargetWrapper w,
            int expectedSession,
            int expectedOp,
            UniTask.Awaiter awaiter)
        {
            w.OutlineLoadInFlight = false;

            try
            {
                CompleteAwaiterSafe(awaiter);
            }
            catch (Exception ex)
            {
                TrySafeClearOutlineBeforeDegrade(ctrl, anim);
                DegradeWrapperToFallback(w, ex.Message);
                return;
            }

            if (!IsUnityObjectAliveSafe(ctrl))
                return;

            if (!AreOutlineMaterialsReadySafe(ctrl))
            {
                TrySafeClearOutlineBeforeDegrade(ctrl, anim);
                DegradeWrapperToFallback(w, "原生轮廓材质加载返回空");
                return;
            }

            bool nativeMarked = IsNativeMarkedSafe(anim);
            OutlineSyncAction action = BoardOutlinePolicy.DecideAsyncCompletionAction(
                expectedSession,
                _sessionVersion,
                _isActiveVisible,
                nativeMarked,
                w.ModOwnsOutline,
                w.DesiredOutlineState,
                expectedOp,
                w.OutlineOpVersion);

            try
            {
                switch (action)
                {
                    case OutlineSyncAction.ReleaseOwnershipOnly:
                        // 本次在途加载刚落地可能覆写了 outlineColor，若原生 MarkManager 已接管则立即恢复原版 HDR 橙色
                        w.ModOwnsOutline = false;
                        w.DesiredOutlineState = BoardTargetVisualState.None;
                        w.AppliedOutlineState = BoardTargetVisualState.None;
                        UniTask.Awaiter restoreAwaiter = StartSetOutlineSafe(ctrl, true, OutlineHoverOrangeColor);
                        if (restoreAwaiter.IsCompleted)
                        {
                            CompleteAwaiterSafe(restoreAwaiter);
                        }
                        break;

                    case OutlineSyncAction.ClearOutline:
                        if (expectedSession != _sessionVersion
                            && TryResolveCurrentSessionOwnerForController(ctrl, out BoardTargetVisualState activeOwnerState, out bool activeOwnerInFlight))
                        {
                            w.ModOwnsOutline = false;
                            w.DesiredOutlineState = BoardTargetVisualState.None;
                            w.AppliedOutlineState = BoardTargetVisualState.None;
                            if (!activeOwnerInFlight && BoardOutlinePolicy.ShouldShowOutlineForState(activeOwnerState))
                            {
                                UniTask.Awaiter ownerRestore = StartSetOutlineSafe(ctrl, true, ResolveOutlineColor(activeOwnerState));
                                if (ownerRestore.IsCompleted)
                                {
                                    CompleteAwaiterSafe(ownerRestore);
                                }
                            }
                            break;
                        }
                        ForceClearOutlineSyncSafe(ctrl);
                        w.ModOwnsOutline = false;
                        w.DesiredOutlineState = BoardTargetVisualState.None;
                        w.AppliedOutlineState = BoardTargetVisualState.None;
                        break;

                    case OutlineSyncAction.ApplyState:
                        UniTask.Awaiter syncAwaiter = StartSetOutlineSafe(ctrl, true, ResolveOutlineColor(w.DesiredOutlineState));
                        if (syncAwaiter.IsCompleted)
                        {
                            CompleteAwaiterSafe(syncAwaiter);
                            w.AppliedOutlineState = w.DesiredOutlineState;
                        }
                        break;

                    default:
                        w.AppliedOutlineState = w.DesiredOutlineState;
                        break;
                }
            }
            catch (Exception ex)
            {
                TrySafeClearOutlineBeforeDegrade(ctrl, anim);
                DegradeWrapperToFallback(w, ex.Message);
            }
        }

        private static void TrySafeClearOutlineBeforeDegrade(
            CharacterOutlineController ctrl,
            CharacterAnimator anim)
        {
            try
            {
                if (IsUnityObjectAliveSafe(ctrl) && !IsNativeMarkedSafe(anim))
                {
                    ForceClearOutlineSyncSafe(ctrl);
                }
            }
            catch
            {
                // 异常降级清理失败时静默吞并，避免阻断旁路圆角框兜底
            }
        }

        private void DegradeWrapperToFallback(BoardTargetWrapper w, string reason)
        {
            if (w == null)
                return;

            w.HasNativeOutline = false;
            w.ModOwnsOutline = false;
            w.OutlineLoadInFlight = false;
            w.DesiredOutlineState = BoardTargetVisualState.None;
            w.AppliedOutlineState = BoardTargetVisualState.None;
            w.LastUiState = BoardTargetVisualState.None;

            if (!_outlineFallbackLogged)
            {
                _outlineFallbackLogged = true;
                _log?.Warn("原生轮廓描边不可用，已自动降级为旁路圆角框：" + reason);
            }
        }

        private void ClearWrapperOutline(BoardTargetWrapper w)
        {
            if (w == null)
                return;

            bool owned = w.ModOwnsOutline;
            w.ModOwnsOutline = false;
            w.DesiredOutlineState = BoardTargetVisualState.None;
            w.AppliedOutlineState = BoardTargetVisualState.None;
            w.OutlineOpVersion++;

            if (!owned || !IsUnityObjectAliveSafe(w.OutlineController))
                return;

            if (IsNativeMarkedSafe(w.Animator))
                return;

            try
            {
                // 若材质尚未加载完，绝不再发一次异步 SetOutline(false) 触发多余加载，由在途回调 OnOutlineAsyncCompleted 兜底清零
                if (AreOutlineMaterialsReadySafe(w.OutlineController) || ReadOutlineActiveFlagSafe(w.OutlineController))
                {
                    ForceClearOutlineSyncSafe(w.OutlineController);
                }
            }
            catch (Exception ex)
            {
                _log?.Warn("清除原生怪物轮廓失败：" + ex.Message);
            }
        }

        private bool TryResolveCurrentSessionOwnerForController(
            CharacterOutlineController ctrl,
            out BoardTargetVisualState desiredState,
            out bool loadInFlight)
        {
            for (int i = 0; i < _wrappers.Count; i++)
            {
                BoardTargetWrapper w = _wrappers[i];
                if (w != null && w.HasNativeOutline && w.ModOwnsOutline && ReferenceEquals(w.OutlineController, ctrl))
                {
                    desiredState = w.DesiredOutlineState;
                    loadInFlight = w.OutlineLoadInFlight;
                    return true;
                }
            }

            foreach (KeyValuePair<int, NonCandidateOutlineSlot> kv in _nonCandidateSlots)
            {
                NonCandidateOutlineSlot s = kv.Value;
                if (s != null && s.ModOwnsOutline && ReferenceEquals(s.OutlineController, ctrl))
                {
                    desiredState = s.DesiredOutlineState;
                    loadInFlight = s.OutlineLoadInFlight;
                    return true;
                }
            }

            desiredState = BoardTargetVisualState.None;
            loadInFlight = false;
            return false;
        }

        private void SyncNonCandidateHoverOutline(Character hoveredNonCandidate)
        {
            NonCandidateOutlineSlot targetSlot = null;

            // hoveredNonCandidate 已在同帧 ResolveHoveredTarget 中通过存活与可见校验，避免同帧重复扫表
            if (IsUnityObjectAliveSafe(hoveredNonCandidate))
            {
                if (_activeNonCandidateSlot != null
                    && ReferenceEquals(_activeNonCandidateSlot.CharacterInst, hoveredNonCandidate)
                    && IsUnityObjectAliveSafe(_activeNonCandidateSlot.OutlineController))
                {
                    targetSlot = _activeNonCandidateSlot;
                }
                else
                {
                    CharacterAnimator anim = ResolveCharacterAnimatorSafe(hoveredNonCandidate);
                    CharacterOutlineController ctrl = ResolveOutlineControllerSafe(hoveredNonCandidate, anim);
                    if (IsUnityObjectAliveSafe(ctrl))
                    {
                        int ctrlId = GetUnityObjectInstanceIdSafe(ctrl);
                        if (_nonCandidateSlots.TryGetValue(ctrlId, out NonCandidateOutlineSlot existing))
                        {
                            existing.CharacterInst = hoveredNonCandidate;
                            existing.Animator = anim;
                            existing.OutlineController = ctrl;
                            targetSlot = existing;
                        }
                        else
                        {
                            if (_nonCandidateSlots.Count >= MaxNonCandidateOutlineSlots)
                            {
                                PruneIdleNonCandidateSlots();
                            }

                            if (_nonCandidateSlots.Count < MaxNonCandidateOutlineSlots)
                            {
                                targetSlot = new NonCandidateOutlineSlot
                                {
                                    ControllerInstanceId = ctrlId,
                                    CharacterInst = hoveredNonCandidate,
                                    Animator = anim,
                                    OutlineController = ctrl
                                };
                                _nonCandidateSlots[ctrlId] = targetSlot;
                            }
                        }
                    }
                }
            }

            if (_activeNonCandidateSlot != null && !ReferenceEquals(_activeNonCandidateSlot, targetSlot))
            {
                SyncNonCandidateSlotOutline(_activeNonCandidateSlot, shouldShow: false, BoardTargetVisualState.None);
                _activeNonCandidateSlot = null;
            }

            if (targetSlot != null)
            {
                _activeNonCandidateSlot = targetSlot;
                if (!targetSlot.OutlineFailed)
                {
                    SyncNonCandidateSlotOutline(targetSlot, shouldShow: true, BoardTargetVisualState.UnavailableHovered);
                }
            }
        }

        private void PruneIdleNonCandidateSlots()
        {
            List<int> removeKeys = null;
            foreach (KeyValuePair<int, NonCandidateOutlineSlot> kv in _nonCandidateSlots)
            {
                NonCandidateOutlineSlot s = kv.Value;
                bool deadCtrl = s != null && !IsUnityObjectAliveSafe(s.OutlineController);
                if (s == null
                    || deadCtrl
                    || (!s.ModOwnsOutline && !s.OutlineLoadInFlight && !ReferenceEquals(s, _activeNonCandidateSlot)))
                {
                    if (removeKeys == null) removeKeys = new List<int>();
                    removeKeys.Add(kv.Key);
                }
            }

            if (removeKeys == null)
                return;

            for (int i = 0; i < removeKeys.Count; i++)
            {
                _nonCandidateSlots.Remove(removeKeys[i]);
            }
        }

        private void SyncNonCandidateSlotOutline(
            NonCandidateOutlineSlot slot,
            bool shouldShow,
            BoardTargetVisualState desiredState)
        {
            if (slot == null)
                return;

            if (!IsUnityObjectAliveSafe(slot.OutlineController))
            {
                slot.ModOwnsOutline = false;
                slot.OutlineLoadInFlight = false;
                slot.DesiredOutlineState = BoardTargetVisualState.None;
                slot.AppliedOutlineState = BoardTargetVisualState.None;
                return;
            }

            bool nativeMarked = IsNativeMarkedSafe(slot.Animator);

            if (BoardOutlinePolicy.ShouldUpdateInFlightIntent(
                slot.OutlineLoadInFlight,
                shouldShow,
                nativeMarked,
                slot.ModOwnsOutline,
                slot.DesiredOutlineState,
                desiredState))
            {
                slot.ModOwnsOutline = true;
                slot.DesiredOutlineState = desiredState;
                slot.OutlineOpVersion++;
            }

            OutlineSyncAction action = BoardOutlinePolicy.DecideSyncAction(
                shouldShow,
                nativeMarked,
                slot.ModOwnsOutline,
                slot.OutlineLoadInFlight,
                slot.AppliedOutlineState,
                desiredState);

            switch (action)
            {
                case OutlineSyncAction.ReleaseOwnershipOnly:
                    slot.ModOwnsOutline = false;
                    slot.DesiredOutlineState = BoardTargetVisualState.None;
                    slot.AppliedOutlineState = BoardTargetVisualState.None;
                    slot.OutlineOpVersion++;
                    break;

                case OutlineSyncAction.ClearOutline:
                    ClearNonCandidateSlotOutline(slot);
                    break;

                case OutlineSyncAction.ApplyState:
                    ApplyNonCandidateSlotOutline(slot, desiredState);
                    break;
            }
        }

        private void ApplyNonCandidateSlotOutline(NonCandidateOutlineSlot slot, BoardTargetVisualState desiredState)
        {
            CharacterOutlineController ctrl = slot.OutlineController;
            if (!IsUnityObjectAliveSafe(ctrl))
                return;

            Color targetColor = ResolveOutlineColor(desiredState);
            slot.DesiredOutlineState = desiredState;
            slot.ModOwnsOutline = true;
            slot.OutlineOpVersion++;

            int expectedSession = _sessionVersion;
            int expectedOp = slot.OutlineOpVersion;

            try
            {
                UniTask.Awaiter awaiter = StartSetOutlineSafe(ctrl, true, targetColor);
                if (awaiter.IsCompleted)
                {
                    CompleteAwaiterSafe(awaiter);
                    if (!AreOutlineMaterialsReadySafe(ctrl))
                    {
                        TrySafeClearOutlineBeforeDegrade(ctrl, slot.Animator);
                        MarkNonCandidateSlotFailed(slot);
                        return;
                    }
                    slot.OutlineLoadInFlight = false;
                    slot.AppliedOutlineState = desiredState;
                    return;
                }

                slot.OutlineLoadInFlight = true;
                slot.AppliedOutlineState = BoardTargetVisualState.None;
                awaiter.OnCompleted(() => OnNonCandidateOutlineAsyncCompleted(ctrl, slot.Animator, slot, expectedSession, expectedOp, awaiter));
            }
            catch
            {
                TrySafeClearOutlineBeforeDegrade(ctrl, slot.Animator);
                MarkNonCandidateSlotFailed(slot);
            }
        }

        private void OnNonCandidateOutlineAsyncCompleted(
            CharacterOutlineController ctrl,
            CharacterAnimator anim,
            NonCandidateOutlineSlot slot,
            int expectedSession,
            int expectedOp,
            UniTask.Awaiter awaiter)
        {
            slot.OutlineLoadInFlight = false;

            try
            {
                CompleteAwaiterSafe(awaiter);
            }
            catch
            {
                TrySafeClearOutlineBeforeDegrade(ctrl, anim);
                MarkNonCandidateSlotFailed(slot);
                return;
            }

            if (!IsUnityObjectAliveSafe(ctrl))
                return;

            if (!AreOutlineMaterialsReadySafe(ctrl))
            {
                TrySafeClearOutlineBeforeDegrade(ctrl, anim);
                MarkNonCandidateSlotFailed(slot);
                return;
            }

            bool nativeMarked = IsNativeMarkedSafe(anim);
            OutlineSyncAction action = BoardOutlinePolicy.DecideAsyncCompletionAction(
                expectedSession,
                _sessionVersion,
                _isActiveVisible,
                nativeMarked,
                slot.ModOwnsOutline,
                slot.DesiredOutlineState,
                expectedOp,
                slot.OutlineOpVersion);

            try
            {
                switch (action)
                {
                    case OutlineSyncAction.ReleaseOwnershipOnly:
                        slot.ModOwnsOutline = false;
                        slot.DesiredOutlineState = BoardTargetVisualState.None;
                        slot.AppliedOutlineState = BoardTargetVisualState.None;
                        UniTask.Awaiter restoreAwaiter = StartSetOutlineSafe(ctrl, true, OutlineHoverOrangeColor);
                        if (restoreAwaiter.IsCompleted)
                        {
                            CompleteAwaiterSafe(restoreAwaiter);
                        }
                        break;

                    case OutlineSyncAction.ClearOutline:
                        if (expectedSession != _sessionVersion
                            && TryResolveCurrentSessionOwnerForController(ctrl, out BoardTargetVisualState activeOwnerState, out bool activeOwnerInFlight))
                        {
                            slot.ModOwnsOutline = false;
                            slot.DesiredOutlineState = BoardTargetVisualState.None;
                            slot.AppliedOutlineState = BoardTargetVisualState.None;
                            if (!activeOwnerInFlight && BoardOutlinePolicy.ShouldShowOutlineForState(activeOwnerState))
                            {
                                UniTask.Awaiter ownerRestore = StartSetOutlineSafe(ctrl, true, ResolveOutlineColor(activeOwnerState));
                                if (ownerRestore.IsCompleted)
                                {
                                    CompleteAwaiterSafe(ownerRestore);
                                }
                            }
                            break;
                        }
                        ForceClearOutlineSyncSafe(ctrl);
                        slot.ModOwnsOutline = false;
                        slot.DesiredOutlineState = BoardTargetVisualState.None;
                        slot.AppliedOutlineState = BoardTargetVisualState.None;
                        break;

                    case OutlineSyncAction.ApplyState:
                        UniTask.Awaiter syncAwaiter = StartSetOutlineSafe(ctrl, true, ResolveOutlineColor(slot.DesiredOutlineState));
                        if (syncAwaiter.IsCompleted)
                        {
                            CompleteAwaiterSafe(syncAwaiter);
                            slot.AppliedOutlineState = slot.DesiredOutlineState;
                        }
                        break;

                    default:
                        slot.AppliedOutlineState = slot.DesiredOutlineState;
                        break;
                }
            }
            catch
            {
                TrySafeClearOutlineBeforeDegrade(ctrl, anim);
                MarkNonCandidateSlotFailed(slot);
            }
        }

        private static void MarkNonCandidateSlotFailed(NonCandidateOutlineSlot slot)
        {
            if (slot == null)
                return;

            slot.OutlineFailed = true;
            slot.ModOwnsOutline = false;
            slot.OutlineLoadInFlight = false;
            slot.DesiredOutlineState = BoardTargetVisualState.None;
            slot.AppliedOutlineState = BoardTargetVisualState.None;
        }

        private void ClearNonCandidateSlotOutline(NonCandidateOutlineSlot slot)
        {
            if (slot == null)
                return;

            bool owned = slot.ModOwnsOutline;
            slot.ModOwnsOutline = false;
            slot.DesiredOutlineState = BoardTargetVisualState.None;
            slot.AppliedOutlineState = BoardTargetVisualState.None;
            slot.OutlineOpVersion++;

            if (!owned || !IsUnityObjectAliveSafe(slot.OutlineController))
                return;

            if (IsNativeMarkedSafe(slot.Animator))
                return;

            try
            {
                if (AreOutlineMaterialsReadySafe(slot.OutlineController) || ReadOutlineActiveFlagSafe(slot.OutlineController))
                {
                    ForceClearOutlineSyncSafe(slot.OutlineController);
                }
            }
            catch (Exception ex)
            {
                _log?.Warn("清除不可选怪物悬停轮廓失败：" + ex.Message);
            }
        }

        private void ClearAllModOutlines()
        {
            for (int i = 0; i < _wrappers.Count; i++)
            {
                ClearWrapperOutline(_wrappers[i]);
            }

            foreach (KeyValuePair<int, NonCandidateOutlineSlot> kv in _nonCandidateSlots)
            {
                ClearNonCandidateSlotOutline(kv.Value);
            }
            _activeNonCandidateSlot = null;
        }

        private static Color ResolveOutlineColor(BoardTargetVisualState state)
        {
            switch (state)
            {
                case BoardTargetVisualState.Hovered:
                case BoardTargetVisualState.HoveredSelected:
                    return OutlineHoverOrangeColor;
                case BoardTargetVisualState.Selected:
                    return OutlineSelectedGreenColor;
                case BoardTargetVisualState.UnavailableHovered:
                    return OutlineUnavailableDimOrangeColor;
                default:
                    return OutlineHoverOrangeColor;
            }
        }

        // =====================================================================
        // 旁路 2D 浮标（名称提示牌）与无原生轮廓目标的圆角框兜底（惰性按需创建）
        // =====================================================================

        private static BoardTargetWrapper CreateWrapper(
            CandidateItem item,
            CharacterAnimator anim,
            CharacterOutlineController outlineCtrl,
            bool hasNativeOutline)
        {
            return new BoardTargetWrapper
            {
                Candidate = item,
                Animator = anim,
                OutlineController = outlineCtrl,
                HasNativeOutline = hasNativeOutline,
                CachedRenderers = CollectCandidateRenderersSafe(item.CharacterInst, outlineCtrl),
                LastUiState = BoardTargetVisualState.None
            };
        }

        private void EnsureWrapperOverlayCreated(BoardTargetWrapper w)
        {
            if (w == null || w.Root != null || _hostLayer == null || _hostLayer.isDisposed)
                return;

            GComponent root = new GComponent();
            root.name = "cesium-board-target-" + w.Candidate.PlayerId;
            root.opaque = false;
            root.touchable = false;
            root.visible = false;

            GGraph labelBg = new GGraph();
            labelBg.touchable = false;
            labelBg.visible = false;
            root.AddChild(labelBg);

            GTextField label = new GTextField();
            label.touchable = false;
            label.autoSize = AutoSizeType.Both;
            label.align = AlignType.Center;
            label.verticalAlign = VertAlignType.Middle;
            label.visible = false;

            TextFormat tf = new TextFormat();
            tf.size = 20;
            tf.bold = true;
            tf.align = AlignType.Center;
            tf.color = Color.white;
            tf.outline = 2f;
            tf.outlineColor = new Color(0.05f, 0.08f, 0.15f, 0.96f);
            label.textFormat = tf;
            root.AddChild(label);

            _hostLayer.AddChild(root);
            w.Root = root;
            w.LabelBg = labelBg;
            w.Label = label;
            w.LastUiState = BoardTargetVisualState.None;
            w.HasLastPos = false;
        }

        private static void EnsureWrapperFallbackFrameCreated(BoardTargetWrapper w)
        {
            if (w == null || w.Frame != null || w.Root == null || w.Root.isDisposed)
                return;

            GGraph frame = new GGraph();
            frame.touchable = false;
            frame.visible = false;
            frame.SetXY(0f, 0f);
            w.Root.AddChildAt(frame, 0);
            w.Frame = frame;
        }

        private static void ApplyWrapperOverlayUi(BoardTargetWrapper w, BoardTargetVisualState state)
        {
            if (w == null || w.Root == null || w.Root.isDisposed)
                return;

            float width = w.Rect.Width;
            float height = w.Rect.Height;
            bool sizeChanged = Math.Abs(width - w.LastW) > RedrawSizeEpsilon || Math.Abs(height - w.LastH) > RedrawSizeEpsilon;
            bool stateChanged = state != w.LastUiState;

            if (!sizeChanged && !stateChanged)
                return;

            w.LastW = width;
            w.LastH = height;
            w.LastUiState = state;
            w.Root.SetSize(width, height);

            bool showActiveVisual = BoardOutlinePolicy.ShouldShowOutlineForState(state);
            if (!showActiveVisual)
            {
                if (w.Frame != null && w.Frame.visible) w.Frame.visible = false;
                if (w.Label != null) w.Label.visible = false;
                if (w.LabelBg != null) w.LabelBg.visible = false;
                return;
            }

            Color accentColor;
            Color fillColor;
            float lineWidth;

            switch (state)
            {
                case BoardTargetVisualState.Hovered:
                case BoardTargetVisualState.HoveredSelected:
                    lineWidth = 4.5f;
                    accentColor = BadgeHoverOrangeColor;
                    fillColor = FallbackHoverFillColor;
                    break;
                default:
                    lineWidth = 4.0f;
                    accentColor = BadgeSelectedGreenColor;
                    fillColor = FallbackSelectedFillColor;
                    break;
            }

            // 原生轮廓描边正常可用时零 2D 框体；无原生轮廓组件时仅在 Hover/Selected 态按需创建并绘制圆角框
            if (!w.HasNativeOutline)
            {
                EnsureWrapperFallbackFrameCreated(w);
                if (w.Frame != null)
                {
                    w.Frame.visible = true;
                    w.Frame.SetSize(width, height);
                    w.Frame.shape.DrawRoundRect(
                        lineWidth,
                        accentColor,
                        fillColor,
                        CornerRadius,
                        CornerRadius,
                        CornerRadius,
                        CornerRadius);
                }
            }
            else if (w.Frame != null && w.Frame.visible)
            {
                w.Frame.visible = false;
            }

            string baseTitle = string.IsNullOrWhiteSpace(w.Candidate.OrdinText)
                ? w.Candidate.DisplayName
                : (w.Candidate.DisplayName + " " + w.Candidate.OrdinText);
            string tagText = (state == BoardTargetVisualState.Selected || state == BoardTargetVisualState.HoveredSelected)
                ? (baseTitle + " ✓")
                : baseTitle;

            w.Label.text = tagText;
            w.Label.color = (state == BoardTargetVisualState.Hovered || state == BoardTargetVisualState.HoveredSelected)
                ? new Color(1.0f, 0.94f, 0.82f, 1f)
                : Color.white;
            w.Label.visible = true;

            float padX = 10f;
            float padY = 3f;
            float bgW = w.Label.width + padX * 2f;
            float bgH = w.Label.height + padY * 2f;
            float bgX = (width - bgW) * 0.5f;
            float bgY = -bgH - 4f;

            w.LabelBg.SetXY(bgX, bgY);
            w.LabelBg.SetSize(bgW, bgH);
            w.LabelBg.shape.DrawRoundRect(
                1.8f,
                accentColor,
                LabelBgColor,
                8f, 8f, 8f, 8f);
            w.LabelBg.visible = true;

            w.Label.SetXY(bgX + padX, bgY + padY);
        }

        // =====================================================================
        // 3D "Character" 射线命中 + UI 阻挡放行 + 安全指针采样
        // =====================================================================

        private int TryRaycastTarget(
            Camera cam,
            Vector3 unityScreenPos,
            bool allowNonCandidate,
            out Character nonCandidateMonster)
        {
            nonCandidateMonster = null;

            if (_raycastDisabled || _wrappers.Count == 0)
                return -1;

            if (s_physicsRaycastAllMethod == null && s_physicsRaycastSingleMethod == null)
                return -1;

            try
            {
                int mask = ResolveCharacterLayerMaskSafe();
                if (mask == 0)
                    return -1;

                return ExecuteCharacterRaycastSafe(cam, unityScreenPos, mask, allowNonCandidate, out nonCandidateMonster);
            }
            catch (Exception ex)
            {
                _raycastDisabled = true;
                if (!_raycastErrorLogged)
                {
                    _raycastErrorLogged = true;
                    _log?.Warn("3D 角色射线检测不可用，已自动降级为 2D 投影框命中：" + ex.Message);
                }
                return -1;
            }
        }

        private bool IsPointerOnBlockingUi(DisplayObject overrideTarget)
        {
            Stage stage = TryGetStageSafe();
            if (stage == null)
                return false;

            DisplayObject rawTarget = overrideTarget ?? stage.touchTarget;
            if (rawTarget == null || ReferenceEquals(rawTarget, stage))
                return false;

            GRoot root = GRoot.inst;
            if (root == null || root.isDisposed)
                return false;

            GObject gTarget = root.DisplayObjectToGObject(rawTarget);
            if (gTarget == null || ReferenceEquals(gTarget, root))
                return false;

            // 1) 对齐 FreeCameraObject.HandleControlCamera：不可交互控件不视作阻挡
            if (!gTarget.touchable)
                return false;

            // 2) 对齐 FreeCameraObject.RaycastLand.TouchOnAttrUI：
            //    仅放行 com_AttrInfos 中纯展示血条/名牌，严格拦截可点击的 Buff 详情触发区（graph_ShowBuff / list_Buff）
            if (TryGetBattleAttrContainerSafe(rawTarget, out GComponent attrContainer))
            {
                return IsInteractiveControlInsideAttrContainer(gTarget, attrContainer, root);
            }

            // 3) 选怪窗口容器本身或其全屏透明底遮罩（非按钮、非选怪列表）不阻挡棋盘点选
            if (_view != null && ReferenceEquals(gTarget, _view))
                return false;
            if (_window != null && ReferenceEquals(gTarget, _window))
                return false;

            if (_view != null && IsSelectWindowFullscreenBackdrop(gTarget, _view, root))
                return false;

            return true;
        }

        private static bool IsInteractiveControlInsideAttrContainer(GObject target, GComponent attrContainer, GRoot root)
        {
            GObject cur = target;
            while (cur != null && !ReferenceEquals(cur, attrContainer) && !ReferenceEquals(cur, root))
            {
                UICom_AttrInfo parentAttr = cur.parent as UICom_AttrInfo;
                if (parentAttr != null && ReferenceEquals(cur, parentAttr.graph_ShowBuff))
                {
                    // 对齐 UICom_AttrInfo.OpenBuffInfo：怪物无任何可展开 Buff 时点击 graph_ShowBuff 为静默空操作，不误吞棋盘选怪
                    if (HasOpenableAttrBuffsSafe(parentAttr))
                        return true;
                    cur = cur.parent;
                    continue;
                }

                if (parentAttr != null && ReferenceEquals(cur, parentAttr.list_Buff))
                {
                    // list_Buff 本身无 onClick，且其 numItems 含 9 项默认 propertyBuff（零值仅隐藏）；仅当 Buff 详情区可见且确有生效 Buff 时才拦截
                    if (parentAttr.graph_ShowBuff != null
                        && parentAttr.graph_ShowBuff.visible
                        && HasOpenableAttrBuffsSafe(parentAttr))
                    {
                        return true;
                    }
                    cur = cur.parent;
                    continue;
                }

                if (!cur.onClick.isEmpty || (cur is GButton) || (cur is GList))
                    return true;

                cur = cur.parent;
            }

            return false;
        }

        private static bool HasOpenableAttrBuffsSafe(UICom_AttrInfo attr)
        {
            if (attr == null)
                return false;

            try
            {
                if (!SimpleSingletonProvider<GameLogicManager>.hasInstance)
                    return HasAnyVisibleListChild(attr.list_Buff);

                BattlePlayerData data = attr.PlayerData;
                if (data == null)
                    return false;

                // 零堆分配早退遍历，语义与 BuffContainer.GetShowBuffs(data, isRegister: false) 严格 1:1 对齐
                if (data.buffContainer != null && data.buffContainer._buffDict != null)
                {
                    foreach (KeyValuePair<long, party.model.Buff> kv in data.buffContainer._buffDict)
                    {
                        party.model.Buff buff = kv.Value;
                        if (buff == null) continue;
                        var cfg = UIHelper.GetBuffConfigure(buff.BuffId);
                        if (cfg != null && cfg.IsShow && (buff.Progress != 0 || cfg.IsShowIconProgressZero))
                            return true;
                    }
                }

                BattleProperty prop = data.Property;
                if (prop != null && prop.propertyBuffDataList != null)
                {
                    for (int i = 0; i < prop.propertyBuffDataList.Count; i++)
                    {
                        var pb = prop.propertyBuffDataList[i];
                        if (pb == null || pb.property == null || pb.property.Value <= 0)
                            continue;
                        var cfg = UIHelper.GetBuffConfigure(pb.buffId);
                        if (cfg != null && cfg.IsShow)
                            return true;
                    }
                }

                return false;
            }
            catch
            {
                return HasAnyVisibleListChild(attr.list_Buff);
            }
        }

        private static bool HasAnyVisibleListChild(GList list)
        {
            if (list == null || list.isDisposed)
                return false;

            int count = list.numChildren;
            for (int i = 0; i < count; i++)
            {
                GObject child = list.GetChildAt(i);
                if (child != null && child.visible)
                    return true;
            }
            return false;
        }

        private static bool IsSelectWindowFullscreenBackdrop(GObject target, UIBattleSelectMonsterWindow view, GRoot root)
        {
            bool isDirectChild = ReferenceEquals(target.parent, view);
            bool isPureGraphic = (target is GGraph) || (target is GImage);
            bool isInteractive = !target.onClick.isEmpty
                || (target is GButton)
                || (target is GList)
                || ReferenceEquals(target, view.list_Monster)
                || ReferenceEquals(target, view.btn_Cancel)
                || ReferenceEquals(target, view.btn_Sure)
                || ReferenceEquals(target, view.com_LeftArrow)
                || ReferenceEquals(target, view.com_RightArrow);

            return BoardOutlinePolicy.IsFullscreenNonInteractiveBackdrop(
                isDirectChild,
                isPureGraphic,
                isInteractive,
                target.width,
                target.height,
                root.width,
                root.height);
        }

        private bool TrySamplePointerPositions(float stageH, out Vector3 unityScreenPos, out Vector2 stagePos)
        {
            unityScreenPos = Vector3.zero;
            stagePos = Vector2.zero;

            Stage stage = TryGetStageSafe();
            if (stage == null)
                return false;

            float stageW = stage.width;
            if (stageW <= 1f || stageH <= 1f)
                return false;

            if (Stage.touchScreen)
            {
                int touchCount = ReadTouchCountSafe(stage);
                if (touchCount <= 0 || touchCount > 1)
                    return false;

                Vector2 pos = stage.touchPosition;
                if (float.IsNaN(pos.x) || float.IsNaN(pos.y)
                    || pos.x < 0f || pos.x > stageW
                    || pos.y < 0f || pos.y > stageH)
                {
                    return false;
                }

                stagePos = pos;
                unityScreenPos = new Vector3(pos.x, stageH - pos.y, 0f);
                return true;
            }

            // 桌面端优先直读 UnityEngine.Input.mousePosition（左下原点 Y 向上），避免 Stage.touchPosition 负坐标冻结
            if (TryReadRawMousePositionSafe(out Vector3 raw))
            {
                if (float.IsNaN(raw.x) || float.IsNaN(raw.y)
                    || raw.x < 0f || raw.x > stageW
                    || raw.y < 0f || raw.y > stageH)
                {
                    return false;
                }

                unityScreenPos = raw;
                stagePos = new Vector2(raw.x, stageH - raw.y);
                return true;
            }

            Vector2 fallback = stage.touchPosition;
            if (float.IsNaN(fallback.x) || float.IsNaN(fallback.y)
                || fallback.x < 0f || fallback.x > stageW
                || fallback.y < 0f || fallback.y > stageH)
            {
                return false;
            }

            stagePos = fallback;
            unityScreenPos = new Vector3(fallback.x, stageH - fallback.y, 0f);
            return true;
        }

        private bool TryCheckAppFocused()
        {
            if (s_focusProbeUnsupported)
                return true;

            try
            {
                return ReadAppFocusedSafe();
            }
            catch (Exception ex)
            {
                s_focusProbeUnsupported = true;
                _log?.Warn("窗口焦点检测不可用，将忽略失焦门控：" + ex.Message);
                return true;
            }
        }

        private static void EnsureReflectionInitialized()
        {
            if (s_reflectionInitialized)
                return;

            s_reflectionInitialized = true;
            s_stageInstField = RuntimeAssemblyService.FindField(typeof(Stage), "_inst");

            Type inputType = RuntimeAssemblyService.FindType("UnityEngine.Input");
            if (inputType != null)
            {
                s_inputMousePosProp = RuntimeAssemblyService.FindProperty(inputType, "mousePosition");
                if (s_inputMousePosProp != null)
                {
                    MethodInfo getter = s_inputMousePosProp.GetGetMethod(true);
                    if (getter != null)
                    {
                        try { s_getMousePosDelegate = (Func<Vector3>)Delegate.CreateDelegate(typeof(Func<Vector3>), getter); }
                        catch { s_getMousePosDelegate = null; }
                    }
                }

                s_inputTouchCountProp = RuntimeAssemblyService.FindProperty(inputType, "touchCount");
                if (s_inputTouchCountProp != null)
                {
                    MethodInfo getter = s_inputTouchCountProp.GetGetMethod(true);
                    if (getter != null)
                    {
                        try { s_getTouchCountDelegate = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), getter); }
                        catch { s_getTouchCountDelegate = null; }
                    }
                }

                try
                {
                    s_inputGetTouchMethod = inputType.GetMethod(
                        "GetTouch",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(int) },
                        null);
                }
                catch { s_inputGetTouchMethod = null; }
            }

            Type touchType = RuntimeAssemblyService.FindType("UnityEngine.Touch");
            if (touchType != null)
            {
                s_touchFingerIdProp = RuntimeAssemblyService.FindProperty(touchType, "fingerId");
                s_touchPhaseProp = RuntimeAssemblyService.FindProperty(touchType, "phase");
            }

            Type physicsType = RuntimeAssemblyService.FindType("UnityEngine.Physics");
            s_colliderType = RuntimeAssemblyService.FindType("UnityEngine.Collider");
            s_raycastHitType = RuntimeAssemblyService.FindType("UnityEngine.RaycastHit");
            if (physicsType != null && s_raycastHitType != null)
            {
                s_hitColliderProp = RuntimeAssemblyService.FindProperty(s_raycastHitType, "collider");
                s_hitDistanceProp = RuntimeAssemblyService.FindProperty(s_raycastHitType, "distance");

                try
                {
                    s_physicsRaycastAllMethod = physicsType.GetMethod(
                        "RaycastAll",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(Ray), typeof(float), typeof(int) },
                        null);
                }
                catch { s_physicsRaycastAllMethod = null; }

                try
                {
                    s_physicsRaycastSingleMethod = physicsType.GetMethod(
                        "Raycast",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[] { typeof(Ray), s_raycastHitType.MakeByRefType(), typeof(float), typeof(int) },
                        null);
                }
                catch { s_physicsRaycastSingleMethod = null; }
            }
        }

        // =====================================================================
        // NoInlining 隔离区（全部 Unity ECall 与 UnityEngine.Object 判空禁止与 try/catch 同方法）
        // =====================================================================

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsUnityObjectAliveSafe(UnityEngine.Object obj)
        {
            return obj != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int GetUnityObjectInstanceIdSafe(UnityEngine.Object obj)
        {
            return obj != null ? obj.GetInstanceID() : 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsCandidateActiveInSceneSafe(Character ch)
        {
            if (ch == null || ch.cachedTrans == null)
                return false;
            if (ch.cachedGo != null && !ch.cachedGo.activeInHierarchy)
                return false;
            if (ch.characterObject != null && !ch.characterObject.gameObject.activeInHierarchy)
                return false;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadCandidateWorldPosSafe(Character ch, out Vector3 worldPos)
        {
            if (!IsCandidateActiveInSceneSafe(ch))
            {
                worldPos = Vector3.zero;
                return false;
            }

            worldPos = ch.cachedTrans.position;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool IsNonCandidateMonsterHoverableSafe(Character ch)
        {
            if (!IsCandidateActiveInSceneSafe(ch))
                return false;
            return _isAliveMonsterCharacter != null && _isAliveMonsterCharacter(ch);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadAppFocusedSafe()
        {
            return Application.isFocused;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Stage TryGetStageSafe()
        {
            if (s_stageInstField != null)
            {
                return s_stageInstField.GetValue(null) as Stage;
            }
            return Stage.inst;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float GetStageHeightSafe()
        {
            Stage stage = TryGetStageSafe();
            if (stage != null && stage.height > 1f)
                return stage.height;
            return Screen.height;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void HookStageEventsSafe()
        {
            if (_stageHooked)
                return;

            Stage stage = TryGetStageSafe();
            if (stage == null)
                return;

            stage.onTouchBegin.Add(_onStageTouchBegin);
            stage.onTouchEnd.Add(_onStageTouchEnd);
            _stageHooked = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void UnhookStageEventsSafe()
        {
            if (!_stageHooked)
                return;

            Stage stage = TryGetStageSafe();
            if (stage != null)
            {
                stage.onTouchBegin.Remove(_onStageTouchBegin);
                stage.onTouchEnd.Remove(_onStageTouchEnd);
            }
            _stageHooked = false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadRawMousePositionSafe(out Vector3 pos)
        {
            if (s_getMousePosDelegate != null)
            {
                pos = s_getMousePosDelegate();
                return true;
            }
            if (s_inputMousePosProp != null)
            {
                pos = (Vector3)s_inputMousePosProp.GetValue(null, null);
                return true;
            }
            pos = Vector3.zero;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadTouchCountSafe(Stage stage)
        {
            if (s_getTouchCountDelegate != null)
                return s_getTouchCountDelegate();
            if (s_inputTouchCountProp != null)
                return (int)s_inputTouchCountProp.GetValue(null, null);
            return stage != null ? stage.touchCount : 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool IsTouchCanceledSafe(int fingerId)
        {
            if (s_inputGetTouchMethod == null || s_touchFingerIdProp == null || s_touchPhaseProp == null)
                return false;

            int count = ReadTouchCountSafe(TryGetStageSafe());
            for (int i = 0; i < count; i++)
            {
                _getTouchArgs[0] = i;
                object touchObj = s_inputGetTouchMethod.Invoke(null, _getTouchArgs);
                if (touchObj == null) continue;

                int fid = (int)s_touchFingerIdProp.GetValue(touchObj, null);
                if (fid == fingerId)
                {
                    int phase = Convert.ToInt32(s_touchPhaseProp.GetValue(touchObj, null));
                    return phase == UnityTouchPhaseCanceled;
                }
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Camera ResolveBattleCameraSafe()
        {
            BattleSceneController bsc = BattleSceneController.inst;
            if (bsc != null && bsc.mainCamera != null)
                return bsc.mainCamera;
            return Camera.main;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsNativeMarkModeActiveSafe()
        {
            BattleSceneController bsc = BattleSceneController.inst;
            if (bsc == null || bsc.MarkManager == null)
                return false;
            return bsc.MarkManager.IsActive;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsMarkInputConsumedSafe()
        {
            return MarkInputConsume.IsConsumed();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryGetBattleAttrContainerSafe(DisplayObject rawTarget, out GComponent attrContainer)
        {
            attrContainer = null;
            if (rawTarget == null || !SimpleSingletonProvider<GameLogicManager>.hasInstance)
                return false;

            GameLogicManager glm = SimpleSingletonProvider<GameLogicManager>.inst;
            BattleInfoPanel battleInfo = glm != null && glm.battle != null ? glm.battle.battleInfo : null;
            UIBattleInfoPanel battleInfoUi = battleInfo != null ? battleInfo.UIObject : null;
            GComponent container = battleInfoUi != null ? battleInfoUi.com_AttrInfos : null;
            if (container != null && container.container != null && container.container.IsAncestorOf(rawTarget))
            {
                attrContainer = container;
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ResolveCharacterLayerMaskSafe()
        {
            if (_characterLayerMask < 0)
            {
                _characterLayerMask = LayerMask.GetMask("Character");
            }
            return _characterLayerMask;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostLastPostLateUpdateSafe(Action callback)
        {
            UniTask.Post(callback, PlayerLoopTiming.LastPostLateUpdate);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ExecuteCharacterRaycastSafe(
            Camera cam,
            Vector3 unityScreenPos,
            int layerMask,
            bool allowNonCandidate,
            out Character nonCandidateMonster)
        {
            nonCandidateMonster = null;
            if (cam == null || s_hitColliderProp == null)
                return -1;

            Ray ray = cam.ScreenPointToRay(unityScreenPos);
            float rayDistance = BoardHitTestEngine.ComputeRaycastDistance(RaycastMaxDistance, cam.farClipPlane);

            if (s_physicsRaycastAllMethod != null)
            {
                _raycastAllArgs[0] = ray;
                _raycastAllArgs[1] = rayDistance;
                _raycastAllArgs[2] = layerMask;
                Array hits = s_physicsRaycastAllMethod.Invoke(null, _raycastAllArgs) as Array;
                if (hits == null || hits.Length == 0)
                    return -1;

                int bestCandidateIndex = -1;
                float bestCandidateDist = float.MaxValue;
                Character bestNonCandidate = null;
                float bestNonCandidateDist = float.MaxValue;

                for (int i = 0; i < hits.Length; i++)
                {
                    object hitObj = hits.GetValue(i);
                    if (hitObj == null) continue;

                    int matched = MatchColliderToTargetSafe(
                        s_hitColliderProp.GetValue(hitObj, null) as Component,
                        allowNonCandidate,
                        out Character hitNonCandidate);

                    if (matched >= 0)
                    {
                        float dist = s_hitDistanceProp != null ? (float)s_hitDistanceProp.GetValue(hitObj, null) : i;
                        if (dist < bestCandidateDist)
                        {
                            bestCandidateDist = dist;
                            bestCandidateIndex = matched;
                        }
                    }
                    else if (allowNonCandidate && hitNonCandidate != null)
                    {
                        float dist = s_hitDistanceProp != null ? (float)s_hitDistanceProp.GetValue(hitObj, null) : i;
                        if (dist < bestNonCandidateDist)
                        {
                            bestNonCandidateDist = dist;
                            bestNonCandidate = hitNonCandidate;
                        }
                    }
                }

                if (bestCandidateIndex >= 0)
                    return bestCandidateIndex;

                nonCandidateMonster = bestNonCandidate;
                return -1;
            }

            if (s_physicsRaycastSingleMethod != null && s_raycastHitType != null)
            {
                _raycastSingleArgs[0] = ray;
                _raycastSingleArgs[1] = Activator.CreateInstance(s_raycastHitType);
                _raycastSingleArgs[2] = rayDistance;
                _raycastSingleArgs[3] = layerMask;
                bool didHit = (bool)s_physicsRaycastSingleMethod.Invoke(null, _raycastSingleArgs);
                if (didHit && _raycastSingleArgs[1] != null)
                {
                    return MatchColliderToTargetSafe(
                        s_hitColliderProp.GetValue(_raycastSingleArgs[1], null) as Component,
                        allowNonCandidate,
                        out nonCandidateMonster);
                }
            }

            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadCameraPoseSafe(Camera cam, out Vector3 pos, out Quaternion rot, out float fov)
        {
            if (cam == null)
            {
                pos = Vector3.zero;
                rot = Quaternion.identity;
                fov = 0f;
                return;
            }

            Transform tr = cam.transform;
            pos = tr.position;
            rot = tr.rotation;
            fov = cam.orthographic ? cam.orthographicSize : cam.fieldOfView;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CacheCandidateCollidersSafe(
            Character ch,
            int wrapperIndex,
            int characterLayerMask,
            Dictionary<int, int> cache)
        {
            if (ch == null || s_colliderType == null || cache == null)
                return;

            GameObject goA = ch.cachedGo;
            if (goA != null)
            {
                Component[] cols = goA.GetComponentsInChildren(s_colliderType, true);
                if (cols != null)
                {
                    for (int i = 0; i < cols.Length; i++)
                    {
                        Component col = cols[i];
                        if (col == null || cache.Count >= MaxColliderCacheEntries)
                            continue;
                        if (characterLayerMask != 0 && ((1 << col.gameObject.layer) & characterLayerMask) == 0)
                            continue;
                        cache[col.GetInstanceID()] = wrapperIndex;
                    }
                }
            }

            GameObject goB = ch.characterObject != null ? ch.characterObject.gameObject : null;
            if (goB != null && !ReferenceEquals(goB, goA))
            {
                Component[] cols = goB.GetComponentsInChildren(s_colliderType, true);
                if (cols != null)
                {
                    for (int i = 0; i < cols.Length; i++)
                    {
                        Component col = cols[i];
                        if (col == null || cache.Count >= MaxColliderCacheEntries)
                            continue;
                        if (characterLayerMask != 0 && ((1 << col.gameObject.layer) & characterLayerMask) == 0)
                            continue;
                        cache[col.GetInstanceID()] = wrapperIndex;
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int MatchColliderToTargetSafe(
            Component colliderComp,
            bool allowNonCandidate,
            out Character nonCandidateMonster)
        {
            nonCandidateMonster = null;
            if (colliderComp == null)
                return -1;

            int colliderId = colliderComp.GetInstanceID();
            if (_colliderIdToWrapperIndex.TryGetValue(colliderId, out int cachedWrapperIdx))
            {
                if (cachedWrapperIdx >= 0 && cachedWrapperIdx < _wrappers.Count)
                {
                    CandidateItem cached = _wrappers[cachedWrapperIdx].Candidate;
                    if (cached.Button == null
                        || cached.Button.isDisposed
                        || !cached.Button.touchable
                        || !IsCandidateActiveInSceneSafe(cached.CharacterInst))
                    {
                        return -1;
                    }

                    return cached.Index;
                }

                if (allowNonCandidate
                    && _colliderIdToNonCandidate.TryGetValue(colliderId, out Character cachedNonCand)
                    && cachedNonCand != null
                    && IsNonCandidateMonsterHoverableSafe(cachedNonCand))
                {
                    nonCandidateMonster = cachedNonCand;
                }

                return -1;
            }

            CharacterAnimator anim = colliderComp.GetComponentInChildren<CharacterAnimator>()
                ?? colliderComp.GetComponentInParent<CharacterAnimator>();
            Character owner = anim != null ? anim.owner : colliderComp.GetComponentInParent<Character>();
            int foundWrapperIdx = -1;
            if (owner != null)
            {
                long ownerId = owner.player != null ? owner.player.Id : 0L;
                for (int i = 0; i < _wrappers.Count; i++)
                {
                    CandidateItem c = _wrappers[i].Candidate;
                    if (ReferenceEquals(c.CharacterInst, owner) || (ownerId > 0L && c.PlayerId == ownerId))
                    {
                        foundWrapperIdx = i;
                        break;
                    }
                }
            }

            bool cachedWrapperEntry = false;
            if (_colliderIdToWrapperIndex.Count < MaxColliderCacheEntries)
            {
                _colliderIdToWrapperIndex[colliderId] = foundWrapperIdx;
                cachedWrapperEntry = true;
            }

            if (foundWrapperIdx >= 0)
            {
                CandidateItem matched = _wrappers[foundWrapperIdx].Candidate;
                if (matched.Button == null
                    || matched.Button.isDisposed
                    || !matched.Button.touchable
                    || !IsCandidateActiveInSceneSafe(matched.CharacterInst))
                {
                    return -1;
                }

                return matched.Index;
            }

            // 缓存值仅按静态 Monster 类型过滤，不固化瞬态存活/缩放隐藏态，防传送/出生动画瞬间命中永久污染缓存
            Character staticMonsterOwner = (owner != null && owner.player != null && owner.player.characterType == CharacterType.Monster)
                ? owner
                : null;
            if (cachedWrapperEntry && _colliderIdToNonCandidate.Count < MaxColliderCacheEntries)
            {
                _colliderIdToNonCandidate[colliderId] = staticMonsterOwner;
            }

            if (allowNonCandidate && staticMonsterOwner != null && IsNonCandidateMonsterHoverableSafe(staticMonsterOwner))
            {
                nonCandidateMonster = staticMonsterOwner;
            }

            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CharacterAnimator ResolveCharacterAnimatorSafe(Character ch)
        {
            if (ch == null)
                return null;
            if (ch.characterAnimator != null)
                return ch.characterAnimator;
            GameObject searchRoot = ch.characterObject != null ? ch.characterObject.gameObject : ch.cachedGo;
            return searchRoot != null ? searchRoot.GetComponentInChildren<CharacterAnimator>(true) : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CharacterOutlineController ResolveOutlineControllerSafe(Character ch, CharacterAnimator anim)
        {
            if (anim != null)
            {
                CharacterOutlineController onAnim = anim.GetComponent<CharacterOutlineController>()
                    ?? anim.GetComponentInChildren<CharacterOutlineController>(true);
                if (onAnim != null)
                    return onAnim;
            }
            if (ch == null)
                return null;
            GameObject searchRoot = ch.characterObject != null ? ch.characterObject.gameObject : ch.cachedGo;
            return searchRoot != null ? searchRoot.GetComponentInChildren<CharacterOutlineController>(true) : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsNativeMarkedSafe(CharacterAnimator anim)
        {
            return anim != null && anim.Marked;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool AreOutlineMaterialsReadySafe(CharacterOutlineController ctrl)
        {
            if (ctrl == null || FieldOutlineBlurMat == null || FieldOutlineStepMat == null || FieldOutlineDrawMat == null)
                return false;

            Material blur = FieldOutlineBlurMat.GetValue(ctrl) as Material;
            Material step = FieldOutlineStepMat.GetValue(ctrl) as Material;
            Material draw = FieldOutlineDrawMat.GetValue(ctrl) as Material;
            return blur != null && step != null && draw != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadOutlineActiveFlagSafe(CharacterOutlineController ctrl)
        {
            if (ctrl == null || FieldOutlineIsActive == null)
                return false;
            return (bool)FieldOutlineIsActive.GetValue(ctrl);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static UniTask.Awaiter StartSetOutlineSafe(CharacterOutlineController ctrl, bool active, Color color)
        {
            return ctrl.SetOutline(active, color).GetAwaiter();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CompleteAwaiterSafe(UniTask.Awaiter awaiter)
        {
            awaiter.GetResult();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ForceClearOutlineSyncSafe(CharacterOutlineController ctrl)
        {
            if (ctrl == null)
                return;

            if (FieldOutlineIsActive != null)
            {
                FieldOutlineIsActive.SetValue(ctrl, false);
            }
            MethodOutlineClearAllAsset?.Invoke(ctrl, null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Renderer> CollectCandidateRenderersSafe(Character ch, CharacterOutlineController outlineCtrl)
        {
            var result = new List<Renderer>();
            if (ch == null)
                return result;

            // 优先收录 CharacterOutlineController 同节点上的主体 SpriteRenderer（不再误剔除挂着 Outline 的本体！）
            SpriteRenderer mainSprite = outlineCtrl != null ? outlineCtrl.GetComponent<SpriteRenderer>() : null;
            if (mainSprite != null)
            {
                result.Add(mainSprite);
            }

            Renderer outlineChild = (outlineCtrl != null && FieldOutlineChildRenderer != null)
                ? (FieldOutlineChildRenderer.GetValue(outlineCtrl) as Renderer)
                : null;

            GameObject searchRoot = ch.characterObject != null ? ch.characterObject.gameObject : ch.cachedGo;
            if (searchRoot == null)
                return result;

            Renderer[] all = searchRoot.GetComponentsInChildren<Renderer>(true);
            if (all == null)
                return result;

            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r == null) continue;
                if (ReferenceEquals(r, mainSprite)) continue;
                if (outlineChild != null && ReferenceEquals(r, outlineChild)) continue;

                // 排除粒子特效、拖尾、画线与轮廓子 MeshRenderer，仅保留实体立绘/Spine 网格
                string typeName = r.GetType().Name;
                if (typeName == "ParticleSystemRenderer" || typeName == "TrailRenderer" || typeName == "LineRenderer")
                    continue;

                if (r is MeshRenderer && r.gameObject.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                result.Add(r);
            }

            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryProjectCandidateSafe(
            Camera cam,
            GRoot root,
            float stageH,
            BoardTargetWrapper wrapper,
            out BoardHitTestEngine.ProjectedTargetRect rect,
            out bool hasValidRect,
            out bool anyInFront,
            out float rawMinX,
            out float rawMinY,
            out float rawMaxX,
            out float rawMaxY)
        {
            rect = default(BoardHitTestEngine.ProjectedTargetRect);
            hasValidRect = false;
            anyInFront = false;
            rawMinX = 0f;
            rawMinY = 0f;
            rawMaxX = 0f;
            rawMaxY = 0f;

            Character ch = wrapper.Candidate.CharacterInst;
            if (!IsCandidateActiveInSceneSafe(ch))
                return;

            bool hasBounds = false;
            Bounds combined = default(Bounds);
            List<Renderer> renderers = wrapper.CachedRenderers;
            if (renderers != null)
            {
                for (int i = 0; i < renderers.Count; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy)
                        continue;

                    Bounds b = r.bounds;
                    if (b.size.sqrMagnitude <= 0.0001f)
                        continue;

                    if (!hasBounds)
                    {
                        combined = b;
                        hasBounds = true;
                    }
                    else
                    {
                        combined.Encapsulate(b);
                    }
                }
            }

            if (!hasBounds)
            {
                Vector3 pos = ch.cachedTrans.position;
                combined = new Bounds(pos + new Vector3(0f, 0.75f, 0f), new Vector3(1.0f, 1.4f, 1.0f));
            }

            Vector3 bMin = combined.min;
            Vector3 bMax = combined.max;
            float minX = float.MaxValue;
            float minY = float.MaxValue;
            float maxX = float.MinValue;
            float maxY = float.MinValue;
            float minDepth = float.MaxValue;

            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 worldCorner = new Vector3(
                    (corner & 1) == 0 ? bMin.x : bMax.x,
                    (corner & 2) == 0 ? bMin.y : bMax.y,
                    (corner & 4) == 0 ? bMin.z : bMax.z);

                Vector3 sp = cam.WorldToScreenPoint(worldCorner);
                if (sp.z <= 0.01f)
                    continue;

                anyInFront = true;
                if (sp.z < minDepth) minDepth = sp.z;

                Vector2 stagePt = new Vector2(sp.x, stageH - sp.y);
                Vector2 localPt = root.GlobalToLocal(stagePt);
                if (localPt.x < minX) minX = localPt.x;
                if (localPt.x > maxX) maxX = localPt.x;
                if (localPt.y < minY) minY = localPt.y;
                if (localPt.y > maxY) maxY = localPt.y;
            }

            if (!anyInFront)
                return;

            rawMinX = minX;
            rawMinY = minY;
            rawMaxX = maxX;
            rawMaxY = maxY;

            BoardHitTestEngine.ComputeClampedBox(
                minX, minY, maxX, maxY,
                BoxPadding,
                MinBoxWidth, MinBoxHeight,
                MaxBoxWidth, MaxBoxHeight,
                out float bx, out float by, out float bw, out float bh);

            if (bx + bw < 0f || bx > root.width || by + bh < 0f || by > root.height)
                return;

            rect = new BoardHitTestEngine.ProjectedTargetRect(wrapper.Candidate.Index, bx, by, bw, bh, minDepth);
            hasValidRect = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsLeftMouseOrTouchSafe(EventContext ctx)
        {
            InputEvent ie = ctx.inputEvent;
            return ie != null && ie.button <= 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int GetContextTouchIdSafe(EventContext ctx)
        {
            InputEvent ie = ctx.inputEvent;
            return ie != null ? ie.touchId : -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector2 GetContextPositionSafe(EventContext ctx)
        {
            InputEvent ie = ctx.inputEvent;
            return ie != null ? ie.position : Vector2.zero;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static DisplayObject GetContextInitiatorSafe(EventContext ctx)
        {
            return ctx != null ? (ctx.initiator as DisplayObject) : null;
        }
    }
}
