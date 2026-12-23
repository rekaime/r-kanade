using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CesiumLoader.SDK.Logging;
using Core.Mark;
using Core.Unit;
using FairyGUI;
using UI;
using UnityEngine;

namespace PveSelectEnhanceMod
{
    /// <summary>
    /// 棋盘直点选怪子模块（外包轻量 FairyGUI 组件方案，与怪物 3D Prefab / 原生描边材质解耦）：
    /// - 为每个合法候选怪在屏幕空间外包一层独立圆角描线组件（touchable=false 绝不挡镜头拖拽）；
    /// - 待选态显示柔和外描线、已选态显示绿描线、鼠标 Hover 切换为游戏默认橙色高亮并浮现名称提示；
    /// - 左键轻点（位移 <= 8px、未命中真实 UI 控件、且右侧原生标记光标未激活）时通知宿主执行原版选中并可自动恢复显示选怪框。
    /// </summary>
    internal sealed class BoardClickSelector
    {
        private const float MaxClickDragPixels = 8f;
        private const float BoxPadding = 10f;
        private const float MinBoxWidth = 76f;
        private const float MinBoxHeight = 84f;
        private const float MaxBoxWidth = 250f;
        private const float MaxBoxHeight = 260f;
        private const float RedrawSizeEpsilon = 1.5f;
        private const float CornerRadius = 14f;

        private static readonly Color EligibleLineColor = new Color(0.88f, 0.95f, 1.00f, 0.86f);
        private static readonly Color EligibleFillColor = new Color(0.88f, 0.95f, 1.00f, 0.04f);
        private static readonly Color HoverOrangeLineColor = new Color(1.00f, 0.57f, 0.08f, 1.00f);
        private static readonly Color HoverOrangeFillColor = new Color(1.00f, 0.57f, 0.08f, 0.17f);
        private static readonly Color SelectedGreenLineColor = new Color(0.16f, 0.84f, 0.45f, 0.96f);
        private static readonly Color SelectedGreenFillColor = new Color(0.16f, 0.84f, 0.45f, 0.11f);
        private static readonly Color LabelBgColor = new Color(0.05f, 0.08f, 0.15f, 0.78f);

        private enum VisualState
        {
            None = 0,
            Eligible = 1,
            Selected = 2,
            Hovered = 3,
            HoveredSelected = 4
        }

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
            public List<Renderer> CachedRenderers;
            public GComponent Root;
            public GGraph Frame;
            public GGraph LabelBg;
            public GTextField Label;
            public VisualState LastState;
            public float LastW;
            public float LastH;
            public bool HasValidRect;
            public BoardHitTestEngine.ProjectedTargetRect Rect;
        }

        private readonly ModLogger _log;
        private readonly Action<CandidateItem> _onCandidateClicked;
        private readonly Func<HashSet<long>> _readSelectedIds;
        private readonly EventCallback1 _onStageTouchBegin;
        private readonly EventCallback1 _onStageTouchEnd;

        private BattleSelectMonsterWindow _window;
        private UIBattleSelectMonsterWindow _view;
        private GComponent _hostLayer;
        private readonly List<BoardTargetWrapper> _wrappers = new List<BoardTargetWrapper>();
        private readonly List<BoardHitTestEngine.ProjectedTargetRect> _visibleRects = new List<BoardHitTestEngine.ProjectedTargetRect>();

        private MarkManager _cachedMarkManager;
        private bool _markManagerSearched;
        private bool _stageHooked;
        private bool _isActiveVisible;
        private bool _trackingPointer;
        private Vector2 _pointerDownStagePos;
        private int _hoveredCandidateIndex = -1;

        public bool HasSession => _hostLayer != null && !_hostLayer.isDisposed && _wrappers.Count > 0;

        public BoardClickSelector(
            ModLogger log,
            Action<CandidateItem> onCandidateClicked,
            Func<HashSet<long>> readSelectedIds)
        {
            _log = log;
            _onCandidateClicked = onCandidateClicked;
            _readSelectedIds = readSelectedIds;
            _onStageTouchBegin = HandleStageTouchBegin;
            _onStageTouchEnd = HandleStageTouchEnd;
        }

        public void ResetBattleCache()
        {
            _cachedMarkManager = null;
            _markManagerSearched = false;
        }

        public void Attach(
            BattleSelectMonsterWindow window,
            UIBattleSelectMonsterWindow view,
            IList<CandidateItem> candidates,
            UIButton_MonsterItem styleSampleBtn,
            bool onlyWhenHidden)
        {
            Detach();

            if (window == null || view == null || candidates == null || candidates.Count == 0)
                return;

            GRoot root = GRoot.inst;
            if (root == null || root.isDisposed)
                return;

            GComponent host = new GComponent();
            host.name = "cesium-pve-select-board-host";
            host.opaque = false;
            host.touchable = false;
            host.SetXY(0f, 0f);
            host.SetSize(root.width, root.height);
            host.visible = false;

            // 插在 BattleSelectMonsterWindow 下方，确保选怪框与游戏系统按钮始终盖在棋盘外包层之上
            int winIdx = root.GetChildIndex(window);
            if (winIdx >= 0)
                root.AddChildAt(host, winIdx);
            else
                root.AddChildAt(host, 0);

            GTextField srcName = (styleSampleBtn != null) ? styleSampleBtn.txt_Name : null;
            int outlineControllerCount = 0;

            for (int i = 0; i < candidates.Count; i++)
            {
                CandidateItem item = candidates[i];
                if (item == null || item.CharacterInst == null)
                    continue;

                if (HasNativeOutlineControllerSafe(item.CharacterInst))
                    outlineControllerCount++;

                BoardTargetWrapper wrapper = CreateWrapper(item, srcName);
                host.AddChild(wrapper.Root);
                _wrappers.Add(wrapper);
            }

            if (_wrappers.Count == 0)
            {
                host.RemoveFromParent();
                host.Dispose();
                return;
            }

            _window = window;
            _view = view;
            _hostLayer = host;
            _hoveredCandidateIndex = -1;
            _trackingPointer = false;

            HookStageEvents();

            _log?.Info(string.Format(
                "棋盘直点选怪已挂载（候选={0}，检测到原生描边组件={1}/{0}，仅隐藏态显示={2}）。",
                _wrappers.Count,
                outlineControllerCount,
                onlyWhenHidden));
        }

        public void Detach()
        {
            UnhookStageEvents();
            _trackingPointer = false;
            _hoveredCandidateIndex = -1;
            _isActiveVisible = false;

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

            if (_hostLayer != null && !_hostLayer.isDisposed)
            {
                _hostLayer.RemoveFromParent();
                _hostLayer.Dispose();
            }
            _hostLayer = null;
            _window = null;
            _view = null;
        }

        public void Tick(bool onlyWhenHidden)
        {
            if (_hostLayer == null || _hostLayer.isDisposed || _window == null || _window.isDisposed || _view == null)
                return;

            bool windowHidden = _view.Hide != null && _view.Hide.selectedIndex != 0;
            bool markActive = IsNativeMarkModeActive();
            bool shouldShow = _window.isShowing && !markActive && (!onlyWhenHidden || windowHidden);

            if (!shouldShow)
            {
                if (_isActiveVisible)
                {
                    _isActiveVisible = false;
                    _hostLayer.visible = false;
                    _hoveredCandidateIndex = -1;
                    _trackingPointer = false;
                }
                return;
            }

            Camera cam = GetMainCameraSafe();
            if (cam == null)
            {
                _hostLayer.visible = false;
                _isActiveVisible = false;
                return;
            }

            GRoot root = GRoot.inst;
            if (root == null || root.isDisposed)
                return;

            if (Math.Abs(_hostLayer.width - root.width) > 0.5f || Math.Abs(_hostLayer.height - root.height) > 0.5f)
            {
                _hostLayer.SetSize(root.width, root.height);
            }

            _hostLayer.visible = true;
            _isActiveVisible = true;
            _visibleRects.Clear();

            float screenH = GetScreenHeightSafe();
            for (int i = 0; i < _wrappers.Count; i++)
            {
                BoardTargetWrapper w = _wrappers[i];
                if (TryProjectCandidate(cam, root, screenH, w, out BoardHitTestEngine.ProjectedTargetRect rect))
                {
                    w.HasValidRect = true;
                    w.Rect = rect;
                    w.Root.visible = true;
                    w.Root.SetXY(rect.X, rect.Y);
                    _visibleRects.Add(rect);
                }
                else
                {
                    w.HasValidRect = false;
                    w.Root.visible = false;
                }
            }

            // 用当前鼠标在 GRoot 下的坐标计算 Hover（若光标停在真实 UI 控件上则不触发棋盘 Hover）
            int newHover = -1;
            if (!IsPointerOnBlockingUi())
            {
                Vector2 mouseLocal = root.GlobalToLocal(GetStageTouchPositionSafe());
                newHover = BoardHitTestEngine.PickCandidateAt(mouseLocal.x, mouseLocal.y, _visibleRects);
            }
            _hoveredCandidateIndex = newHover;

            HashSet<long> selectedIds = _readSelectedIds != null ? _readSelectedIds() : null;

            for (int i = 0; i < _wrappers.Count; i++)
            {
                BoardTargetWrapper w = _wrappers[i];
                if (!w.HasValidRect)
                    continue;

                bool isSelected = selectedIds != null && selectedIds.Contains(w.Candidate.PlayerId);
                bool isHovered = w.Candidate.Index == _hoveredCandidateIndex;
                VisualState targetState = isHovered
                    ? (isSelected ? VisualState.HoveredSelected : VisualState.Hovered)
                    : (isSelected ? VisualState.Selected : VisualState.Eligible);

                ApplyWrapperVisual(w, targetState);
            }
        }

        private void HandleStageTouchBegin(EventContext ctx)
        {
            if (!_isActiveVisible || ctx == null)
                return;

            try
            {
                if (!IsLeftMouseOrTouchSafe(ctx))
                    return;

                if (IsPointerOnBlockingUi() || IsNativeMarkModeActive())
                {
                    _trackingPointer = false;
                    return;
                }

                _pointerDownStagePos = GetContextPositionSafe(ctx);
                _trackingPointer = true;
            }
            catch (Exception ex)
            {
                _trackingPointer = false;
                _log?.Warn("棋盘点选按下事件异常：" + ex.Message);
            }
        }

        private void HandleStageTouchEnd(EventContext ctx)
        {
            if (!_trackingPointer)
                return;

            _trackingPointer = false;
            if (!_isActiveVisible || ctx == null)
                return;

            try
            {
                if (IsPointerOnBlockingUi() || IsNativeMarkModeActive())
                    return;

                Vector2 upStagePos = GetContextPositionSafe(ctx);
                if (!BoardHitTestEngine.IsClickNotDrag(
                    _pointerDownStagePos.x, _pointerDownStagePos.y,
                    upStagePos.x, upStagePos.y,
                    MaxClickDragPixels))
                {
                    // 位移超过阈值判定为拖动镜头，不触发选怪
                    return;
                }

                GRoot root = GRoot.inst;
                if (root == null || root.isDisposed)
                    return;

                Vector2 localPos = root.GlobalToLocal(upStagePos);
                int hitCandidateIndex = BoardHitTestEngine.PickCandidateAt(localPos.x, localPos.y, _visibleRects);
                if (hitCandidateIndex < 0)
                    return;

                for (int i = 0; i < _wrappers.Count; i++)
                {
                    if (_wrappers[i].Candidate.Index == hitCandidateIndex)
                    {
                        _onCandidateClicked?.Invoke(_wrappers[i].Candidate);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                _log?.Warn("棋盘点选抬起命中异常：" + ex.Message);
            }
        }

        private static BoardTargetWrapper CreateWrapper(CandidateItem item, GTextField srcName)
        {
            GComponent root = new GComponent();
            root.name = "cesium-board-target-" + item.PlayerId;
            root.opaque = false;
            root.touchable = false;
            root.visible = false;

            GGraph frame = new GGraph();
            frame.touchable = false;
            frame.SetXY(0f, 0f);
            root.AddChild(frame);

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

            // 对齐已实测清晰锐利的 FairyGUI 默认字体 + 2f 像素描边样式，避免拷贝原版 TMP 字体导致描边失真
            TextFormat tf = new TextFormat();
            tf.size = 20;
            tf.bold = true;
            tf.align = AlignType.Center;
            tf.color = Color.white;
            tf.outline = 2f;
            tf.outlineColor = new Color(0.05f, 0.08f, 0.15f, 0.96f);
            label.textFormat = tf;
            root.AddChild(label);

            return new BoardTargetWrapper
            {
                Candidate = item,
                CachedRenderers = CollectCandidateRenderersSafe(item.CharacterInst),
                Root = root,
                Frame = frame,
                LabelBg = labelBg,
                Label = label,
                LastState = VisualState.None
            };
        }

        private static void ApplyWrapperVisual(BoardTargetWrapper w, VisualState state)
        {
            float width = w.Rect.Width;
            float height = w.Rect.Height;
            bool sizeChanged = Math.Abs(width - w.LastW) > RedrawSizeEpsilon || Math.Abs(height - w.LastH) > RedrawSizeEpsilon;
            bool stateChanged = state != w.LastState;

            if (!sizeChanged && !stateChanged)
                return;

            w.LastW = width;
            w.LastH = height;
            w.LastState = state;
            w.Root.SetSize(width, height);

            float lineWidth;
            Color lineColor;
            Color fillColor;

            switch (state)
            {
                case VisualState.Hovered:
                case VisualState.HoveredSelected:
                    lineWidth = 4.5f;
                    lineColor = HoverOrangeLineColor;
                    fillColor = HoverOrangeFillColor;
                    break;
                case VisualState.Selected:
                    lineWidth = 4.0f;
                    lineColor = SelectedGreenLineColor;
                    fillColor = SelectedGreenFillColor;
                    break;
                default:
                    lineWidth = 2.5f;
                    lineColor = EligibleLineColor;
                    fillColor = EligibleFillColor;
                    break;
            }

            w.Frame.SetSize(width, height);
            w.Frame.shape.DrawRoundRect(
                lineWidth,
                lineColor,
                fillColor,
                CornerRadius,
                CornerRadius,
                CornerRadius,
                CornerRadius);

            bool showLabel = state == VisualState.Hovered || state == VisualState.HoveredSelected || state == VisualState.Selected;
            if (showLabel)
            {
                string baseTitle = string.IsNullOrWhiteSpace(w.Candidate.OrdinText)
                    ? w.Candidate.DisplayName
                    : (w.Candidate.DisplayName + " " + w.Candidate.OrdinText);
                string tagText = (state == VisualState.Selected || state == VisualState.HoveredSelected)
                    ? (baseTitle + " ✓")
                    : baseTitle;

                w.Label.text = tagText;
                w.Label.color = (state == VisualState.Hovered || state == VisualState.HoveredSelected)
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
                    1.5f,
                    lineColor,
                    LabelBgColor,
                    8f, 8f, 8f, 8f);
                w.LabelBg.visible = true;

                w.Label.SetXY(bgX + padX, bgY + padY);
            }
            else
            {
                w.Label.visible = false;
                w.LabelBg.visible = false;
            }
        }

        private bool IsPointerOnBlockingUi()
        {
            if (!IsStageTouchOnUiSafe())
                return false;

            GRoot root = GRoot.inst;
            GObject target = root != null ? root.touchTarget : null;
            if (target == null || ReferenceEquals(target, root))
                return false;

            // 若弹窗展开态下命中了透明窗口容器背景本身，不视作阻挡控件；命中任何真实按钮/列表/其他 Mod 面板则阻挡
            if (_view != null && ReferenceEquals(target, _view))
                return false;
            if (_window != null && ReferenceEquals(target, _window))
                return false;

            return true;
        }

        private bool IsNativeMarkModeActive()
        {
            if (!_markManagerSearched)
            {
                _markManagerSearched = true;
                _cachedMarkManager = FindMarkManagerSafe();
            }

            if (_cachedMarkManager == null)
                return false;

            return ReadMarkManagerActiveSafe(_cachedMarkManager);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void HookStageEvents()
        {
            if (_stageHooked || Stage.inst == null)
                return;

            Stage.inst.onTouchBegin.Add(_onStageTouchBegin);
            Stage.inst.onTouchEnd.Add(_onStageTouchEnd);
            _stageHooked = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void UnhookStageEvents()
        {
            if (!_stageHooked)
                return;

            if (Stage.inst != null)
            {
                Stage.inst.onTouchBegin.Remove(_onStageTouchBegin);
                Stage.inst.onTouchEnd.Remove(_onStageTouchEnd);
            }
            _stageHooked = false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryProjectCandidate(
            Camera cam,
            GRoot root,
            float screenH,
            BoardTargetWrapper wrapper,
            out BoardHitTestEngine.ProjectedTargetRect rect)
        {
            rect = default(BoardHitTestEngine.ProjectedTargetRect);
            Character ch = wrapper.Candidate.CharacterInst;
            if (ch == null || ch.cachedTrans == null)
                return false;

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
            bool anyInFront = false;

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

                Vector2 stagePt = new Vector2(sp.x, screenH - sp.y);
                Vector2 localPt = root.GlobalToLocal(stagePt);
                if (localPt.x < minX) minX = localPt.x;
                if (localPt.x > maxX) maxX = localPt.x;
                if (localPt.y < minY) minY = localPt.y;
                if (localPt.y > maxY) maxY = localPt.y;
            }

            if (!anyInFront)
                return false;

            BoardHitTestEngine.ComputeClampedBox(
                minX, minY, maxX, maxY,
                BoxPadding,
                MinBoxWidth, MinBoxHeight,
                MaxBoxWidth, MaxBoxHeight,
                out float bx, out float by, out float bw, out float bh);

            // 完全在屏幕外时隐藏
            if (bx + bw < 0f || bx > root.width || by + bh < 0f || by > root.height)
                return false;

            rect = new BoardHitTestEngine.ProjectedTargetRect(wrapper.Candidate.Index, bx, by, bw, bh, minDepth);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Renderer> CollectCandidateRenderersSafe(Character ch)
        {
            var result = new List<Renderer>();
            if (ch == null)
                return result;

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

                // 排除粒子特效、拖尾与画线，只保留实体立绘/Spine 网格
                string typeName = r.GetType().Name;
                if (typeName == "ParticleSystemRenderer" || typeName == "TrailRenderer" || typeName == "LineRenderer")
                    continue;

                if (r.GetComponent<CharacterOutlineController>() != null)
                    continue;

                result.Add(r);
            }

            return result;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasNativeOutlineControllerSafe(Character ch)
        {
            if (ch == null || ch.cachedGo == null)
                return false;
            return ch.cachedGo.GetComponentInChildren<CharacterOutlineController>(true) != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Camera GetMainCameraSafe()
        {
            return Camera.main;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float GetScreenHeightSafe()
        {
            return Screen.height;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsStageTouchOnUiSafe()
        {
            return Stage.isTouchOnUI;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector2 GetStageTouchPositionSafe()
        {
            return Stage.inst != null ? Stage.inst.touchPosition : Vector2.zero;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsLeftMouseOrTouchSafe(EventContext ctx)
        {
            InputEvent ie = ctx.inputEvent;
            return ie != null && ie.button <= 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector2 GetContextPositionSafe(EventContext ctx)
        {
            InputEvent ie = ctx.inputEvent;
            return ie != null ? ie.position : Vector2.zero;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static MarkManager FindMarkManagerSafe()
        {
            return UnityEngine.Object.FindObjectOfType<MarkManager>();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadMarkManagerActiveSafe(MarkManager mgr)
        {
            return mgr != null && mgr.IsActive;
        }
    }
}
