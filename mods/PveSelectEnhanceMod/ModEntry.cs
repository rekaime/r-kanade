using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using CesiumLoader.SDK;
using CesiumLoader.SDK.Assets;
using CesiumLoader.SDK.IO;
using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Mods;
using Core.Scene;
using FairyGUI;
using GameLogic;
using Google.Protobuf.Collections;
using party.model;
using Tools;
using UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using SdkPath = CesiumLoader.SDK.IO.Path;

namespace PveSelectEnhanceMod
{
    public static class ModEntry
    {
        public static void Main()
        {
            SdkManifest.ExportSidecar();
            ModBase.Run(new PveSelectEnhanceController(), tag: "PveSelectEnhance");
        }
    }

    /// <summary>
    /// PVE 对局选择增强 v1.2.1（选框行动序排列 + 顶部怪物种类筛选条 + 棋盘直点选怪与原版同款轮廓高亮 + 同格怪物按挑战序排列）：
    /// 1) 候选目标 >= 2 且包含怪物时，默认展示全部目标并按怪物真实行动顺序 (ActionWeight 升序, 入场序升序) 排列，非怪物槽位保持原位；
    /// 2) 选框上方同排展示 [返回 | 地图所有存活怪物种类按行动序]，候选内没有的种类置灰变暗禁用，筛选态下其他可选种类变暗并支持 hover 橙色高亮与点击直接切换，点「返回」或再次点当前种类恢复全部；
    /// 3) 棋盘直点选怪复用 CharacterOutlineController 与 "Character" 射线；筛选态下棋盘点选另一类怪或非怪物目标时自动切回全部并定位该目标；
    /// 4) 同格怪物排序纯事件驱动（零轮询），按 (ActionWeight 升序, SpawnSeq 升序) 对齐踩格挑战序，离场/关开关/卸载精确回滚；
    /// 5) 订阅 Core.Scene.SceneManager.currentType 实时感知战斗场景切换（大厅零轮询开销），并缓存窗口实例消除局内空闲每帧反射。
    /// </summary>
    public sealed class PveSelectEnhanceController : ModBase
    {
        private const string ModId = "PveSelectEnhanceMod";
        private const float ResizeEpsilon = 0.5f;

        // 筛选条紧凑排版常量
        private const float DefaultSlotSize = 78f;
        private const float MinSlotSize = 56f;
        private const float DefaultSlotGap = 10f;
        private const float CompactSlotGap = 6f;
        private const float BarPaddingX = 12f;
        private const float BarPaddingY = 8f;
        private const float DividerWidth = 2f;
        private const float DividerGap = 10f;
        private const float BarCornerRadius = 16f;
        private const float SlotCornerRadius = 13f;
        private const float MinBarTopY = 74f;
        private const float BarGapAboveList = 6f;

        // 筛选条与槽位配色（Hover 橙色与棋盘点选高亮保持视觉统一）
        private static readonly Color BarBgFillColor = new Color(0.035f, 0.055f, 0.105f, 0.80f);
        private static readonly Color BarBgBorderColor = new Color(0.84f, 0.90f, 1.00f, 0.24f);
        private static readonly Color DividerColor = new Color(1.00f, 1.00f, 1.00f, 0.22f);

        private static readonly Color SlotDisabledFillColor = new Color(0.08f, 0.09f, 0.13f, 0.56f);
        private static readonly Color SlotDisabledBorderColor = new Color(0.55f, 0.60f, 0.68f, 0.26f);

        private static readonly Color SlotNormalFillColor = new Color(0.07f, 0.11f, 0.19f, 0.82f);
        private static readonly Color SlotNormalBorderColor = new Color(0.84f, 0.90f, 0.98f, 0.58f);

        private static readonly Color SlotDimmedFillColor = new Color(0.05f, 0.07f, 0.13f, 0.68f);
        private static readonly Color SlotDimmedBorderColor = new Color(0.62f, 0.68f, 0.78f, 0.30f);

        private static readonly Color SlotActiveFillColor = new Color(0.22f, 0.15f, 0.05f, 0.92f);
        private static readonly Color SlotActiveBorderColor = new Color(1.00f, 0.78f, 0.22f, 1.00f);

        private static readonly Color SlotHoverFillColor = new Color(0.31f, 0.16f, 0.05f, 0.94f);
        private static readonly Color SlotHoverBorderColor = new Color(1.00f, 0.57f, 0.08f, 1.00f);

        private static readonly Color SelectedBadgeFillColor = new Color(0.13f, 0.78f, 0.38f, 0.98f);
        private static readonly Color SelectedBadgeBorderColor = new Color(1.00f, 1.00f, 1.00f, 0.95f);

        private static readonly Color TipBgFillColor = new Color(0.04f, 0.06f, 0.12f, 0.92f);
        private static readonly Color TipBgBorderColor = new Color(1.00f, 0.57f, 0.08f, 0.95f);
        private static readonly Color DarkOutlineColor = new Color(0.05f, 0.08f, 0.16f, 0.96f);

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly FieldInfo FieldCachedSelectMonsterWindow =
            typeof(UIManager).GetField("_cachedBattleSelectMonsterWindow", PrivateInstance);
        private static readonly FieldInfo FieldSelectedButtons =
            typeof(BattleMonsterWindow).GetField("selectedButtons", PrivateInstance);
        private static readonly MethodInfo MethodOnScrollItem =
            typeof(BattleSelectMonsterWindow).GetMethod("onScrollItem", PrivateInstance);
        private static readonly MethodInfo MethodCheckGearController =
            typeof(GObject).GetMethod("CheckGearController", PrivateInstance);

        public override string Name => "PVE 对局选择增强";
        public override string Version => "1.2.1";
        public override string Author => "rekaime";
        public override string Description =>
            "突击门、ex 技能、效果牌等可能触发怪物选框的场景，可以直接点选地图怪物，同一格怪物按挑战顺序排序（园林偶现怪海找不到怪物于是做了这个 mod）";

        private sealed class BackSlotWidget
        {
            public GComponent Root;
            public GGraph Bg;
            public GLoader ArrowIcon;
            public GTextField ArrowFallback;
            public GTextField Label;
            public int LastVisualState = -1; // 0=Disabled(全部态), 1=Enabled(筛选态), 2=Hovered
        }

        private sealed class SpeciesSlotWidget
        {
            public MonsterFilterEngine.FilterSpeciesEntry Entry;
            public GComponent Root;
            public GGraph Bg;
            public GLoader Icon;
            public GTextField FallbackInitial;
            public GTextField CountLabel;
            public GGraph SelectedBadgeBg;
            public GTextField SelectedBadgeCheck;
            public int LastVisualState = -1;
        }

        private sealed class FilterBarWidget
        {
            public GComponent Root;
            public GGraph BarBg;
            public BackSlotWidget BackSlot;
            public GGraph Divider;
            public List<SpeciesSlotWidget> SpeciesSlots = new List<SpeciesSlotWidget>();
            public float SlotSize = DefaultSlotSize;
            public float SlotGap = DefaultSlotGap;
            public float BarScale = 1f;
        }

        private sealed class HoverTipWidget
        {
            public GComponent Root;
            public GGraph Bg;
            public GTextField Label;
        }

        private sealed class ActiveSession
        {
            public BattleSelectMonsterWindow Window;
            public UIBattleSelectMonsterWindow View;
            public GList NativeList;
            public GComponent OverlayHost;
            public GList DisplayList;
            public FilterBarWidget FilterBar;
            public HoverTipWidget HoverTip;
            public ListItemRenderer SourceRenderer;
            public MonsterFilterEngine.FilterPlan Plan;
            public List<UIButton_MonsterItem> OriginalButtons = new List<UIButton_MonsterItem>();
            public Dictionary<int, UIButton_MonsterItem> ButtonByOriginalIndex = new Dictionary<int, UIButton_MonsterItem>();
            public float BaseListX;
            public float BaseListY;
            public float BaseListWidth;
            public float BaseListHeight;
            public int? ActiveFilterHeroId;
            public float SavedAllScrollX;
            public bool HoveredBack;
            public int? HoveredSpeciesHeroId;
        }

        private readonly GroupConfig _cfg = new GroupConfig();
        private readonly HashSet<long> _selectedIdsScratch = new HashSet<long>();
        private readonly EventCallback0 _onWindowRemovedCallback;
        private readonly EventCallback0 _onRealButtonPostClickCallback;
        private readonly EventCallback0 _onHideControllerChangedCallback;
        private readonly EventCallback0 _onDisplayScrollCallback;
        private readonly Action<SceneType> _onSceneTypeChangedCallback;

        private Core.Scene.SceneManager _subscribedSceneManager;
        private MonsterTileOrderController _tileOrderController;
        private BattleSelectMonsterWindow _hookedWindow;
        private BattleSelectMonsterWindow _activeWindow;
        private UIBattleSelectMonsterWindow _activeView;
        private GList _activeNativeList;
        private List<BoardClickSelector.CandidateItem> _activeCandidates;
        private BoardClickSelector _boardSelector;
        private ListItemRenderer _lastSeenRenderer;
        private ActiveSession _session;
        private NTexture _backArrowTexture;
        private bool _backArrowLoadAttempted;
        private bool _inBattleScene;
        private bool _updateErrorLogged;
        private bool _hadRollback;
        private bool _focusProbeUnsupported;

        public PveSelectEnhanceController()
        {
            _onWindowRemovedCallback = OnTargetWindowRemovedFromStage;
            _onRealButtonPostClickCallback = OnRealButtonPostClick;
            _onHideControllerChangedCallback = OnHideControllerChanged;
            _onDisplayScrollCallback = OnDisplayListScrolled;
            _onSceneTypeChangedCallback = OnSceneTypeChanged;
        }

        public override void OnInitialize()
        {
            if (Config != null)
            {
                GroupConfig.PopulateDefaults(Config);
                Config.SaveIfDirty();
                _cfg.LoadFrom(Config);
            }
            _updateErrorLogged = false;
            _hadRollback = false;
            _boardSelector = new BoardClickSelector(
                Log,
                OnBoardCandidateClicked,
                () => ReadSelectedPlayerIds(_activeWindow),
                IsAliveMapMonsterForBoardHover);
            _tileOrderController = new MonsterTileOrderController(Log);

            Context?.RegisterCleanup(CleanupRegistrations);

            bool subscribed = false;
            if (_cfg.Enabled)
            {
                subscribed = EnsureSceneTypeSubscribed();
                if (!subscribed)
                {
                    _inBattleScene = IsBattleScene();
                }
                _tileOrderController.SetActive(_cfg.EnableMonsterTileOrder);
            }

            Log.Info(string.Format(
                "PVE 对局选择增强 v{0} 已就绪（enabled={1}，怪物点选={2}[仅隐藏态={3}]，同格排序={4}，种类筛选={5}，场景订阅={6}）。",
                Version,
                _cfg.Enabled,
                _cfg.EnableBoardClickSelect,
                _cfg.BoardSelectOnlyWhenHidden,
                _cfg.EnableMonsterTileOrder,
                _cfg.EnableMonsterFilter,
                subscribed));
        }

        public override void OnConfigChanged()
        {
            try
            {
                bool prevEnableFilter = _cfg.EnableMonsterFilter;
                if (Config != null)
                {
                    GroupConfig.PopulateDefaults(Config);
                    Config.SaveIfDirty();
                    _cfg.LoadFrom(Config);
                }

                _updateErrorLogged = false;
                _boardSelector?.ResetErrorState();

                if (!_cfg.Enabled)
                {
                    UnsubscribeSceneType();
                    _tileOrderController?.SetActive(false);
                    if (_session != null)
                    {
                        CleanupSession(restoreOriginalToNativeList: true);
                        Log.Info("配置已关闭模组，当前选择列表已立即恢复为原版平铺视图。");
                    }
                    CleanupBoardSelector();
                    DetachWindowHook();
                    _lastSeenRenderer = null;
                    _hadRollback = false;
                    _inBattleScene = false;
                    UnloadBackArrowTexture();
                    return;
                }

                if (_subscribedSceneManager == null)
                {
                    bool subscribed = EnsureSceneTypeSubscribed();
                    if (!subscribed)
                    {
                        _inBattleScene = IsBattleScene();
                    }
                }

                // 同格怪物排序子开关热重载
                _tileOrderController?.SetActive(_cfg.EnableMonsterTileOrder);

                // 棋盘点选子开关热重载
                if (!_cfg.EnableBoardClickSelect)
                {
                    _boardSelector?.Detach();
                }
                else if (_boardSelector != null && !_boardSelector.HasSession &&
                         IsAllowedFilterBattleScope() &&
                         _activeWindow != null && !_activeWindow.isDisposed && _activeWindow.isShowing &&
                         _activeView != null && _activeNativeList != null && !_activeNativeList.isDisposed && _activeNativeList.touchable &&
                         _activeCandidates != null && _activeCandidates.Count > 0)
                {
                    _boardSelector.Attach(_activeWindow, _activeView, _activeCandidates, _cfg.BoardSelectOnlyWhenHidden);
                    _boardSelector.Tick(_cfg.BoardSelectOnlyWhenHidden, _activeNativeList.touchable);
                }

                // 种类筛选子开关热重载
                if (!_cfg.EnableMonsterFilter)
                {
                    if (_session != null)
                    {
                        ListItemRenderer keepRenderer = _session.SourceRenderer;
                        CleanupSession(restoreOriginalToNativeList: true);
                        _lastSeenRenderer = keepRenderer;
                        Log.Info("已关闭「种类筛选」子开关，当前选择列表已即时恢复原版平铺。");
                    }
                    UnloadBackArrowTexture();
                    return;
                }

                if (((!prevEnableFilter && _cfg.EnableMonsterFilter) || _hadRollback) && _session == null)
                {
                    // 仅当「种类筛选」由关切开、或此前因异常触发过回退时清空缓存以重新挂载，避免改无关子开关触发棋盘轮廓闪烁
                    _hadRollback = false;
                    _lastSeenRenderer = null;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("热重载配置失败，将回退原版列表：" + ex.Message);
                SafeRollbackSession();
            }
        }

        public override void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, LoadSceneMode mode)
        {
            if (!_cfg.Enabled)
                return;

            EnsureSceneTypeSubscribed();
            if (mode == LoadSceneMode.Single)
            {
                CleanupSession(restoreOriginalToNativeList: false);
                CleanupBoardSelector();
                _boardSelector?.ResetBattleCache();
                DetachWindowHook();
                _lastSeenRenderer = null;
                _updateErrorLogged = false;
                _hadRollback = false;
            }
            if (_subscribedSceneManager == null)
            {
                bool isBattle = IsBattleScene();
                bool changed = isBattle != _inBattleScene;
                _inBattleScene = isBattle;
                if (changed || mode == LoadSceneMode.Single)
                {
                    _tileOrderController?.OnBattleSceneChanged(isBattle);
                }
            }
        }

        public override void OnUnload()
        {
            CleanupRegistrations();
            CleanupSession(restoreOriginalToNativeList: true);
            CleanupBoardSelector();
            DetachWindowHook();
            _lastSeenRenderer = null;
            _hadRollback = false;
            UnloadBackArrowTexture();
        }

        public override void OnUpdate()
        {
            if (!_cfg.Enabled)
                return;

            // 若初始化时尚未创建 SceneManager 单例，仅补挂一次事件订阅；订阅完成后非战斗场景零轮询开销
            if (_subscribedSceneManager == null && !EnsureSceneTypeSubscribed())
                return;

            if (!_inBattleScene)
                return;

            try
            {
                TickBattleSelectWindow();
            }
            catch (Exception ex)
            {
                if (!_updateErrorLogged)
                {
                    _updateErrorLogged = true;
                    Log.Warn("监测选怪弹窗时发生异常，已安全回退原版视图：" + ex.Message);
                }
                SafeRollbackSession();
            }
        }

        private void CleanupRegistrations()
        {
            UnsubscribeSceneType();
            _tileOrderController?.Dispose();
        }

        private void OnSceneTypeChanged(SceneType sceneType)
        {
            try
            {
                bool isBattle = sceneType == SceneType.Battle;
                bool wasBattle = _inBattleScene;
                _inBattleScene = isBattle;

                if (!isBattle && wasBattle)
                {
                    CleanupSession(restoreOriginalToNativeList: false);
                    CleanupBoardSelector();
                    _boardSelector?.ResetBattleCache();
                    DetachWindowHook();
                    _lastSeenRenderer = null;
                    _tileOrderController?.OnBattleSceneChanged(false);
                }
                else if (isBattle && !wasBattle)
                {
                    _updateErrorLogged = false;
                    _tileOrderController?.OnBattleSceneChanged(true);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("处理场景切换事件时发生异常：" + ex.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool EnsureSceneTypeSubscribed()
        {
            if (!SimpleSingletonProvider<Core.Scene.SceneManager>.hasInstance)
                return false;

            Core.Scene.SceneManager mgr = SimpleSingletonProvider<Core.Scene.SceneManager>.inst;
            if (mgr == null || mgr.currentType == null)
                return false;

            if (ReferenceEquals(_subscribedSceneManager, mgr))
                return true;

            UnsubscribeSceneType();
            mgr.currentType.AddListener(_onSceneTypeChangedCallback, false);
            _subscribedSceneManager = mgr;
            OnSceneTypeChanged(mgr.currentType.Value);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void UnsubscribeSceneType()
        {
            if (_subscribedSceneManager != null && _subscribedSceneManager.currentType != null)
            {
                _subscribedSceneManager.currentType.RemoveListener(_onSceneTypeChangedCallback);
            }
            _subscribedSceneManager = null;
        }

        private void TickBattleSelectWindow()
        {
            // 窗口挂钩后直接复用实例引用，避免局内空闲时每帧反射 UIManager 私有字段
            BattleSelectMonsterWindow window = (_hookedWindow != null && !_hookedWindow.isDisposed)
                ? _hookedWindow
                : TryGetCachedSelectWindow();

            if (window == null || window.isDisposed)
            {
                if (_session != null)
                    CleanupSession(restoreOriginalToNativeList: false);
                CleanupBoardSelector();
                DetachWindowHook();
                _lastSeenRenderer = null;
                return;
            }

            EnsureWindowHooked(window);

            // 窗口进入关闭/淡出流程（isShowing=false）时不等 onRemovedFromStage 立即清理还原，杜绝淡出期重开冲突
            if (!window.isShowing)
            {
                if (_session != null)
                {
                    CleanupSession(restoreOriginalToNativeList: true);
                    _lastSeenRenderer = null;
                }
                else if (_activeCandidates != null)
                {
                    _lastSeenRenderer = null;
                }
                CleanupBoardSelector();
                return;
            }

            // 观战与回放模式下不介入交互选框
            if (IsSpectatingOrReplay())
            {
                if (_session != null)
                    CleanupSession(restoreOriginalToNativeList: true);
                CleanupBoardSelector();
                return;
            }

            UIBattleSelectMonsterWindow view = window.contentPane as UIBattleSelectMonsterWindow;
            GList nativeList = view != null ? view.list_Monster : null;
            if (nativeList == null || nativeList.isDisposed)
                return;

            // 弹窗存活期间若玩家切换全屏/改分辨率导致原版 list_Monster 坐标或宽高变化，自动同步覆盖层布局与可交互锁
            if (_session != null && ReferenceEquals(_session.NativeList, nativeList))
            {
                SyncLayoutIfResized(_session);
                bool allowInteract = nativeList.touchable;
                if (_session.DisplayList != null && !_session.DisplayList.isDisposed && _session.DisplayList.touchable != allowInteract)
                {
                    _session.DisplayList.touchable = allowInteract;
                }
                if (_session.FilterBar != null && _session.FilterBar.Root != null && !_session.FilterBar.Root.isDisposed &&
                    _session.FilterBar.Root.touchable != allowInteract)
                {
                    _session.FilterBar.Root.touchable = allowInteract;
                    if (!allowInteract)
                    {
                        ClearHoverState(_session);
                    }
                }
                if (!TryCheckAppFocused())
                {
                    ClearHoverState(_session);
                }
            }

            if (_cfg.EnableBoardClickSelect && _boardSelector != null && _boardSelector.HasSession)
            {
                // 突击门 RPC 期间 list_Monster.touchable 会短暂置为 false；仅暂停交互与清轮廓，不永久 Detach
                _boardSelector.Tick(_cfg.BoardSelectOnlyWhenHidden, nativeList.touchable);
            }

            ListItemRenderer renderer = nativeList.itemRenderer;
            if (renderer == null || ReferenceEquals(renderer, _lastSeenRenderer))
                return;

            if (nativeList.numChildren <= 0)
            {
                if (_session != null)
                {
                    CleanupSession(restoreOriginalToNativeList: false);
                }
                CleanupBoardSelector();
                _lastSeenRenderer = renderer;
                return;
            }

            _lastSeenRenderer = renderer;
            TryActivateFilterForCurrentList(window, view, nativeList, renderer);
        }

        private void EnsureWindowHooked(BattleSelectMonsterWindow window)
        {
            if (ReferenceEquals(_hookedWindow, window))
                return;

            DetachWindowHook();
            _hookedWindow = window;
            if (_hookedWindow != null && !_hookedWindow.isDisposed)
            {
                _hookedWindow.onRemovedFromStage.Add(_onWindowRemovedCallback);
            }
        }

        private void DetachWindowHook()
        {
            if (_hookedWindow != null && !_hookedWindow.isDisposed)
            {
                _hookedWindow.onRemovedFromStage.Remove(_onWindowRemovedCallback);
            }
            _hookedWindow = null;
        }

        private void OnTargetWindowRemovedFromStage()
        {
            try
            {
                CleanupSession(restoreOriginalToNativeList: true);
                CleanupBoardSelector();
                _lastSeenRenderer = null;
            }
            catch (Exception ex)
            {
                Log.Warn("关闭选怪弹窗清理覆盖层失败：" + ex.Message);
            }
        }

        private void CleanupBoardSelector()
        {
            _boardSelector?.Detach();
            _activeCandidates = null;
            _activeWindow = null;
            _activeView = null;
            _activeNativeList = null;
        }

        private void OnBoardCandidateClicked(BoardClickSelector.CandidateItem candidate)
        {
            if (candidate == null || candidate.Button == null || candidate.Button.isDisposed || !candidate.Button.touchable)
                return;
            if (_activeWindow == null || _activeWindow.isDisposed || !_activeWindow.isShowing)
                return;
            if (_activeNativeList == null || _activeNativeList.isDisposed || !_activeNativeList.touchable)
                return;

            try
            {
                bool wasSelected = ReadSelectedPlayerIds(_activeWindow).Contains(candidate.PlayerId);
                bool wasHidden = IsHiddenByController(_activeView);
                BoardClickAction clickAction = BoardOutlinePolicy.DecideBoardClickAction(
                    wasSelected,
                    wasHidden,
                    autoShowWindow: true);

                // 1) 隐藏选框时，点到已选目标保留选中并重新聚焦镜头（绝不悄悄反选取消）；其余场景复用原版 onClick
                if (clickAction == BoardClickAction.KeepSelectedAndRestore)
                {
                    try
                    {
                        FocusCharacterCameraSafe(candidate.CharacterInst);
                    }
                    catch (Exception camEx)
                    {
                        Log.Warn("棋盘点选聚焦目标镜头失败，将继续恢复选框：" + camEx.Message);
                    }
                }
                else
                {
                    candidate.Button.onClick.Call();
                }

                HashSet<long> selectedAfter = ReadSelectedPlayerIds(_activeWindow);
                bool isNowSelected = selectedAfter.Contains(candidate.PlayerId);
                int selectedCountAfter = selectedAfter.Count;

                // 2) 若处于隐藏态且点选后目标为已选态，先自动恢复显示选怪框，确保后续切回全部态与滚动定位在可见态完成
                bool restoredWindow = false;
                if (BoardOutlinePolicy.ShouldRestoreHiddenWindow(wasHidden, autoShowWindow: true, isNowSelected)
                    && _activeView != null && _activeView.Hide != null && _activeView.Hide.selectedIndex != 0)
                {
                    _activeView.Hide.selectedIndex = 0;
                    if (_session == null && _activeNativeList != null && !_activeNativeList.isDisposed)
                    {
                        _activeNativeList.visible = true;
                    }
                    restoredWindow = true;
                }

                // 3) 若当前处于筛选会话：棋盘选择了另一类怪（或非怪物）时自动切回全部态，再定位该目标并刷新已选指示
                bool clearedFilter = false;
                if (_session != null && _session.DisplayList != null && !_session.DisplayList.isDisposed)
                {
                    if (MonsterFilterEngine.ShouldClearFilterOnBoardClick(
                        _session.ActiveFilterHeroId,
                        candidate.IsMonster,
                        candidate.HeroId))
                    {
                        ApplyFilterSelection(null, restoreScrollOnReturn: false);
                        clearedFilter = true;
                    }
                    else
                    {
                        RefreshFilterBarSelectionBadges(_session);
                    }

                    int childIdx = _session.DisplayList.GetChildIndex(candidate.Button);
                    if (childIdx >= 0)
                    {
                        _session.DisplayList.ScrollToView(childIdx, false);
                    }
                    UpdateNativeScrollArrows(_session);
                }
                else if (_activeNativeList != null && !_activeNativeList.isDisposed)
                {
                    int childIdx = _activeNativeList.GetChildIndex(candidate.Button);
                    if (childIdx >= 0)
                    {
                        _activeNativeList.ScrollToView(childIdx, false);
                    }
                    InvokeOnScrollItem(_activeWindow);
                }

                string label = string.IsNullOrWhiteSpace(candidate.OrdinText)
                    ? candidate.DisplayName
                    : (candidate.DisplayName + " " + candidate.OrdinText);

                if (clickAction == BoardClickAction.KeepSelectedAndRestore)
                {
                    Log.Info(string.Format(
                        "棋盘直点保持已选目标并恢复选框：{0}（恢复显示={1}，切回全部={2}，已选={3}）。",
                        label,
                        restoredWindow,
                        clearedFilter,
                        selectedCountAfter));
                }
                else if (isNowSelected)
                {
                    Log.Info(string.Format(
                        "棋盘直点选中目标：{0}（隐藏恢复={1}，切回全部={2}，已选={3}）。",
                        label,
                        restoredWindow,
                        clearedFilter,
                        selectedCountAfter));
                }
                else if (!wasSelected)
                {
                    Log.Warn(string.Format(
                        "棋盘直点触发原版回调后目标仍未进入已选列表：{0}（隐藏态={1}，已选={2}）。",
                        label,
                        wasHidden,
                        selectedCountAfter));
                }
                else
                {
                    Log.Info(string.Format(
                        "棋盘直点取消选中目标：{0}（隐藏态={1}，切回全部={2}，已选={3}）。",
                        label,
                        wasHidden,
                        clearedFilter,
                        selectedCountAfter));
                }
            }
            catch (Exception ex)
            {
                Log.Warn("棋盘点选同步目标状态失败：" + ex.Message);
            }
        }

        private void OnRealButtonPostClick()
        {
            try
            {
                if (_session != null)
                {
                    RefreshFilterBarSelectionBadges(_session);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("刷新种类已选标记失败：" + ex.Message);
            }
        }

        private void OnHideControllerChanged()
        {
            try
            {
                SyncOverlayVisibilityWithHideController(_session);
            }
            catch (Exception ex)
            {
                Log.Warn("同步隐藏状态失败：" + ex.Message);
            }
        }

        private void OnDisplayListScrolled()
        {
            try
            {
                UpdateNativeScrollArrows(_session);
            }
            catch (Exception ex)
            {
                Log.Warn("更新滚动箭头状态失败：" + ex.Message);
            }
        }

        private void TryActivateFilterForCurrentList(
            BattleSelectMonsterWindow window,
            UIBattleSelectMonsterWindow view,
            GList nativeList,
            ListItemRenderer renderer)
        {
            if (IsSpectatingOrReplay())
                return;

            if (_session != null)
            {
                CleanupSession(restoreOriginalToNativeList: false);
            }
            CleanupBoardSelector();

            if (!IsAllowedFilterBattleScope())
            {
                nativeList.visible = true;
                Log.Info(string.Format("当前非常规 PVE 运行对局，选框点选与种类筛选均保持原版平铺（共 {0} 项）。", nativeList.numChildren));
                return;
            }

            BattleLogic battle = TryGetBattleLogic();
            if (battle == null)
                return;

            Dictionary<long, int> spawnOrderMap = BuildMonsterSpawnOrderMap(battle);

            int childCount = nativeList.numChildren;
            var originalButtons = new List<UIButton_MonsterItem>(childCount);
            var descriptors = new List<MonsterFilterEngine.MonsterTargetDescriptor>(childCount);
            var candidates = new List<BoardClickSelector.CandidateItem>(childCount);

            for (int i = 0; i < childCount; i++)
            {
                UIButton_MonsterItem btn = nativeList.GetChildAt(i) as UIButton_MonsterItem;
                if (btn == null || !(btn.data is long))
                    return;

                long playerId = (long)btn.data;
                BattlePlayerData targetData = battle.GetPlayerDataById(playerId);
                if (targetData == null || targetData.player == null || targetData.player.Hero == null)
                {
                    // 技能选地块召唤物（LandBuffData.UniqueId）查不到 BattlePlayerData，原样放行
                    Log.Info(string.Format("本次选目标为非角色/召唤物列表（共 {0} 项），保持原版平铺。", childCount));
                    return;
                }

                Hero hero = targetData.player.Hero;
                int heroId = hero.HeroId;
                bool isMonster = targetData.characterType == CharacterType.Monster;
                string displayName = ResolveDisplayName(heroId, targetData.characterType, btn);
                string iconUrl = ResolveMonsterIconUrl(targetData, btn);
                string ordinText = (btn.txt_Ordin != null && btn.txt_Ordin.visible && !string.IsNullOrWhiteSpace(btn.txt_Ordin.text))
                    ? btn.txt_Ordin.text.Trim()
                    : string.Empty;

                int spawnSeq = ResolveSpawnOrder(playerId, spawnOrderMap, fallbackIndex: i);

                originalButtons.Add(btn);
                descriptors.Add(new MonsterFilterEngine.MonsterTargetDescriptor(
                    i,
                    playerId,
                    heroId,
                    displayName,
                    iconUrl,
                    isMonster,
                    hero.ActionWeight,
                    spawnSeq,
                    hero.MonsterIndex));
                candidates.Add(new BoardClickSelector.CandidateItem
                {
                    Index = i,
                    PlayerId = playerId,
                    HeroId = heroId,
                    DisplayName = displayName,
                    OrdinText = ordinText,
                    IsMonster = isMonster,
                    Button = btn,
                    CharacterInst = targetData.CharacterInst
                });
            }

            // 共享同一份合法候选源：仅当原生列表允许选目标（nativeList.touchable，排除 targetCount<=0 只读预览）时挂载棋盘直点选怪
            _activeWindow = window;
            _activeView = view;
            _activeNativeList = nativeList;
            _activeCandidates = candidates;

            if (_cfg.EnableBoardClickSelect && _boardSelector != null && nativeList.touchable && originalButtons.Count > 0)
            {
                _boardSelector.Attach(window, view, candidates, _cfg.BoardSelectOnlyWhenHidden);
                _boardSelector.Tick(_cfg.BoardSelectOnlyWhenHidden, nativeList.touchable);
            }

            if (!_cfg.EnableMonsterFilter)
            {
                nativeList.visible = true;
                Log.Info(string.Format("「种类筛选」子开关已关闭，保持原版平铺（共 {0} 项）。", childCount));
                return;
            }

            List<MonsterFilterEngine.MapMonsterSpeciesInfo> mapMonsters = CollectAliveMapMonsters(battle, spawnOrderMap);
            MonsterFilterEngine.FilterPlan plan = MonsterFilterEngine.BuildPlan(descriptors, mapMonsters);

            if (!plan.ShouldActivate)
            {
                nativeList.visible = true;
                string skipReason = childCount <= 1
                    ? "候选数量<=1"
                    : (plan.SelectableSpeciesCount == 0 ? "无怪物候选" : "选框内仅单一怪物种类");
                Log.Info(string.Format("本次选目标保持原版平铺（共 {0} 项，原因={1}）。", childCount, skipReason));
                return;
            }

            GList clonedDisplayList = null;
            FilterBarWidget filterBar = null;
            HoverTipWidget hoverTip = null;
            GComponent overlayHost = null;

            try
            {
                clonedDisplayList = CreateNativeStyledScrollList(nativeList);
                if (clonedDisplayList == null)
                    return;

                NTexture arrowTex = EnsureBackArrowTexture();
                filterBar = CreateFilterBarWidget(plan, arrowTex, nativeList.width, nativeList.touchable);
                if (filterBar == null)
                {
                    clonedDisplayList.Dispose();
                    return;
                }

                hoverTip = CreateHoverTipWidget();

                overlayHost = new GComponent();
                overlayHost.name = "cesium-pve-select-overlay";
                overlayHost.opaque = false;
                overlayHost.SetXY(0f, 0f);
                overlayHost.SetSize(view.width, view.height);

                int insertIndex = view.GetChildIndex(nativeList);
                if (insertIndex >= 0)
                    view.AddChildAt(overlayHost, insertIndex + 1);
                else
                    view.AddChild(overlayHost);

                overlayHost.AddChild(clonedDisplayList);
                overlayHost.AddChild(filterBar.Root);
                overlayHost.AddChild(hoverTip.Root);

                var session = new ActiveSession
                {
                    Window = window,
                    View = view,
                    NativeList = nativeList,
                    OverlayHost = overlayHost,
                    DisplayList = clonedDisplayList,
                    FilterBar = filterBar,
                    HoverTip = hoverTip,
                    SourceRenderer = renderer,
                    Plan = plan,
                    BaseListX = nativeList.x,
                    BaseListY = nativeList.y,
                    BaseListWidth = nativeList.width,
                    BaseListHeight = nativeList.height
                };

                for (int i = 0; i < originalButtons.Count; i++)
                {
                    UIButton_MonsterItem btn = originalButtons[i];
                    session.OriginalButtons.Add(btn);
                    session.ButtonByOriginalIndex[i] = btn;
                    btn.onClick.Add(_onRealButtonPostClickCallback);
                }

                BindFilterBarEvents(session);
                LayoutFilterBar(session);

                if (clonedDisplayList.scrollPane != null)
                {
                    clonedDisplayList.scrollPane.onScroll.Add(_onDisplayScrollCallback);
                }

                if (view.Hide != null)
                {
                    view.Hide.onChanged.Add(_onHideControllerChangedCallback);
                }

                DetachAllChildrenWithoutDispose(nativeList);
                nativeList.visible = false;

                _session = session;
                _hadRollback = false;
                RenderCurrentFilterList(_session, restoreScroll: false);
                RefreshFilterBarVisuals(_session);
                SyncOverlayVisibilityWithHideController(_session);

                int selectableSpecies = 0;
                int disabledSpecies = 0;
                for (int i = 0; i < plan.Species.Count; i++)
                {
                    if (plan.Species[i].HasSelectableCandidate) selectableSpecies++;
                    else disabledSpecies++;
                }

                string titleDiag = view.txt_Title != null
                    ? string.Format("({0:F0},{1:F0},{2:F0}x{3:F0},vis={4})", view.txt_Title.x, view.txt_Title.y, view.txt_Title.width, view.txt_Title.height, view.txt_Title.visible)
                    : "null";
                Log.Info(string.Format(
                    "已启用怪物种类筛选条（候选={0}，地图怪种={1}[可选={2}，禁用={3}]，list=({4:F0},{5:F0},{6:F0}x{7:F0})，title={8}，bar=({9:F0},{10:F0},{11:F0}x{12:F0},scale={13:F2})）。",
                    childCount,
                    plan.Species.Count,
                    selectableSpecies,
                    disabledSpecies,
                    nativeList.x,
                    nativeList.y,
                    nativeList.width,
                    nativeList.height,
                    titleDiag,
                    filterBar.Root.x,
                    filterBar.Root.y,
                    filterBar.Root.width * filterBar.BarScale,
                    filterBar.Root.height * filterBar.BarScale,
                    filterBar.BarScale));
            }
            catch (Exception ex)
            {
                Log.Warn("初始化怪物种类筛选覆盖层失败，已自动回退原版列表：" + ex.Message);

                if (_session != null)
                {
                    SafeRollbackSession();
                }
                else
                {
                    DisposeFilterBarSafe(filterBar);
                    DisposeHoverTipSafe(hoverTip);
                    if (overlayHost != null && !overlayHost.isDisposed)
                    {
                        overlayHost.RemoveFromParent();
                        overlayHost.Dispose();
                    }
                    else if (clonedDisplayList != null && !clonedDisplayList.isDisposed)
                    {
                        clonedDisplayList.Dispose();
                    }

                    RestoreOriginalButtons(nativeList, originalButtons);
                    nativeList.visible = true;
                }
            }
        }

        private Dictionary<long, int> BuildMonsterSpawnOrderMap(BattleLogic battle)
        {
            var map = new Dictionary<long, int>();

            // 1) 优先取服务端下发的 RoomInfo.Monsters 顺序（不依赖同格排序开关）
            RoomInfo roomInfo = TryGetCurrentRoomInfo();
            if (roomInfo != null && roomInfo.Monsters != null)
            {
                for (int i = 0; i < roomInfo.Monsters.Count; i++)
                {
                    RoomPlayer rp = roomInfo.Monsters[i];
                    if (rp != null && rp.Id > 0 && !map.ContainsKey(rp.Id))
                    {
                        map[rp.Id] = i + 1;
                    }
                }
            }

            // 2) 若同格排序开启且已实时追踪了刷怪序号（含中途 MonsterRefreshS2C），覆盖为实时序号
            // 3) 否则以 BattleLogic.PlayerDatas 的追加下标作为次级兜底（新刷怪总追加在尾部）
            if (battle != null && battle.PlayerDatas != null)
            {
                for (int i = 0; i < battle.PlayerDatas.Count; i++)
                {
                    BattlePlayerData pd = battle.PlayerDatas[i];
                    if (pd == null || pd.characterType != CharacterType.Monster || pd.player == null || pd.player.Id <= 0)
                        continue;

                    long id = pd.player.Id;
                    int hint = _tileOrderController != null ? _tileOrderController.GetSpawnOrderHint(id) : int.MaxValue;
                    if (hint != int.MaxValue)
                    {
                        map[id] = hint;
                    }
                    else if (!map.ContainsKey(id))
                    {
                        map[id] = 100000 + i;
                    }
                }
            }

            return map;
        }

        private static int ResolveSpawnOrder(long playerId, Dictionary<long, int> spawnOrderMap, int fallbackIndex)
        {
            if (spawnOrderMap != null && spawnOrderMap.TryGetValue(playerId, out int seq))
                return seq;
            return 200000 + fallbackIndex;
        }

        private static List<MonsterFilterEngine.MapMonsterSpeciesInfo> CollectAliveMapMonsters(
            BattleLogic battle,
            Dictionary<long, int> spawnOrderMap)
        {
            var result = new List<MonsterFilterEngine.MapMonsterSpeciesInfo>();
            if (battle == null || battle.PlayerDatas == null)
                return result;

            BattlePlayerData selfData = battle.GetSelfPlayerData();
            int? selfTeamId = (selfData != null && selfData.player != null)
                ? (int?)selfData.player.TeamId
                : null;

            List<BattlePlayerData> all = battle.PlayerDatas;
            for (int i = 0; i < all.Count; i++)
            {
                BattlePlayerData pd = all[i];
                if (pd == null || pd.characterType != CharacterType.Monster || pd.player == null || pd.player.Hero == null)
                    continue;

                if (pd.Property == null || pd.Property.HP == null || pd.Property.HP.Value <= 0)
                    continue;

                if (!IsCharacterAliveAndVisibleSafe(pd.CharacterInst))
                    continue;

                // 排除同队友方怪（若某效果牌本身允许选友方怪，会通过候选列表自动并入）
                if (selfTeamId.HasValue && pd.player.TeamId == selfTeamId.Value)
                    continue;

                Hero hero = pd.player.Hero;
                int heroId = hero.HeroId;
                long playerId = pd.player.Id;
                string displayName = ResolveDisplayName(heroId, CharacterType.Monster, null);
                string iconUrl = ResolveMonsterIconUrl(pd, null);
                int spawnSeq = ResolveSpawnOrder(playerId, spawnOrderMap, fallbackIndex: i);

                result.Add(new MonsterFilterEngine.MapMonsterSpeciesInfo(
                    playerId,
                    heroId,
                    displayName,
                    iconUrl,
                    hero.ActionWeight,
                    spawnSeq,
                    hero.MonsterIndex));
            }

            return result;
        }

        private void BindFilterBarEvents(ActiveSession session)
        {
            if (session == null || session.FilterBar == null)
                return;

            BackSlotWidget back = session.FilterBar.BackSlot;
            if (back != null && back.Root != null)
            {
                back.Root.onClick.Set(() => OnBackSlotClicked());
                back.Root.onRollOver.Add(() => OnBackSlotHoverChanged(true));
                back.Root.onRollOut.Add(() => OnBackSlotHoverChanged(false));
            }

            List<SpeciesSlotWidget> slots = session.FilterBar.SpeciesSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                SpeciesSlotWidget slot = slots[i];
                if (slot == null || slot.Root == null || !slot.Entry.HasSelectableCandidate)
                    continue;

                int targetHeroId = slot.Entry.HeroId;
                slot.Root.onClick.Set(() => OnSpeciesSlotClicked(targetHeroId));
                slot.Root.onRollOver.Add(() => OnSpeciesSlotHoverChanged(targetHeroId, true));
                slot.Root.onRollOut.Add(() => OnSpeciesSlotHoverChanged(targetHeroId, false));
            }
        }

        private static bool CanInteractWithSession(ActiveSession session)
        {
            return session != null
                && session.Window != null
                && !session.Window.isDisposed
                && session.Window.isShowing
                && session.NativeList != null
                && !session.NativeList.isDisposed
                && session.NativeList.touchable
                && !IsHiddenByController(session.View);
        }

        private void OnBackSlotClicked()
        {
            if (!CanInteractWithSession(_session) || !_session.ActiveFilterHeroId.HasValue)
                return;

            try
            {
                ApplyFilterSelection(null, restoreScrollOnReturn: true);
            }
            catch (Exception ex)
            {
                Log.Warn("点击筛选返回按钮失败，已回退原版列表：" + ex.Message);
                SafeRollbackSession();
            }
        }

        private void OnSpeciesSlotClicked(int heroId)
        {
            if (!CanInteractWithSession(_session) || _session.Plan == null)
                return;

            try
            {
                MonsterFilterEngine.FilterSpeciesEntry entry = _session.Plan.FindSpecies(heroId);
                if (entry == null || !entry.HasSelectableCandidate)
                    return;

                int? nextFilter = MonsterFilterEngine.ResolveNextFilterHeroId(
                    _session.ActiveFilterHeroId,
                    heroId,
                    entry.HasSelectableCandidate);

                if (nextFilter == _session.ActiveFilterHeroId)
                    return;

                bool returningToAll = _session.ActiveFilterHeroId.HasValue && !nextFilter.HasValue;
                ApplyFilterSelection(nextFilter, restoreScrollOnReturn: returningToAll);
            }
            catch (Exception ex)
            {
                Log.Warn("切换怪物种类筛选失败，已回退原版列表：" + ex.Message);
                SafeRollbackSession();
            }
        }

        private void OnBackSlotHoverChanged(bool hovered)
        {
            if (_session == null || _session.FilterBar == null || IsTouchScreenSafe())
                return;

            if (hovered && (!CanInteractWithSession(_session) || !_session.ActiveFilterHeroId.HasValue))
                return;

            if (_session.HoveredBack == hovered)
                return;

            _session.HoveredBack = hovered;
            bool clearedSpeciesHover = false;
            if (hovered && _session.HoveredSpeciesHeroId.HasValue)
            {
                _session.HoveredSpeciesHeroId = null;
                clearedSpeciesHover = true;
                HideHoverTip(_session);
            }

            if (clearedSpeciesHover)
            {
                RefreshFilterBarVisuals(_session);
            }
            else
            {
                RefreshBackSlotVisual(_session);
            }
        }

        private void OnSpeciesSlotHoverChanged(int heroId, bool hovered)
        {
            if (_session == null || _session.FilterBar == null || _session.Plan == null || IsTouchScreenSafe())
                return;

            if (hovered && !CanInteractWithSession(_session))
                return;

            if (hovered)
            {
                MonsterFilterEngine.FilterSpeciesEntry entry = _session.Plan.FindSpecies(heroId);
                if (entry == null || !entry.HasSelectableCandidate)
                    return;

                if (_session.HoveredSpeciesHeroId.HasValue && _session.HoveredSpeciesHeroId.Value == heroId)
                    return;

                _session.HoveredBack = false;
                _session.HoveredSpeciesHeroId = heroId;
                RefreshFilterBarVisuals(_session);
                ShowHoverTipForSpecies(_session, heroId);
            }
            else
            {
                if (!_session.HoveredSpeciesHeroId.HasValue || _session.HoveredSpeciesHeroId.Value != heroId)
                    return;

                _session.HoveredSpeciesHeroId = null;
                RefreshFilterBarVisuals(_session);
                HideHoverTip(_session);
            }
        }

        private void ApplyFilterSelection(int? nextFilterHeroId, bool restoreScrollOnReturn)
        {
            if (_session == null || _session.DisplayList == null || _session.DisplayList.isDisposed)
                return;

            GList displayList = _session.DisplayList;

            // 从全部态进入筛选态前记录滚动位置，返回全部态时还原
            if (!_session.ActiveFilterHeroId.HasValue && nextFilterHeroId.HasValue && displayList.scrollPane != null)
            {
                _session.SavedAllScrollX = displayList.scrollPane.posX;
            }

            _session.ActiveFilterHeroId = nextFilterHeroId;
            _session.HoveredBack = false;
            _session.HoveredSpeciesHeroId = null;
            HideHoverTip(_session);

            RenderCurrentFilterList(_session, restoreScroll: restoreScrollOnReturn && !nextFilterHeroId.HasValue);
            RefreshFilterBarVisuals(_session);
        }

        private void RenderCurrentFilterList(ActiveSession session, bool restoreScroll)
        {
            if (session == null || session.DisplayList == null || session.DisplayList.isDisposed)
                return;

            GList displayList = session.DisplayList;
            DetachAllChildrenWithoutDispose(displayList);

            IList<int> visibleIndices = session.Plan.GetVisibleOriginalIndices(session.ActiveFilterHeroId);
            for (int i = 0; i < visibleIndices.Count; i++)
            {
                int origIdx = visibleIndices[i];
                if (session.ButtonByOriginalIndex.TryGetValue(origIdx, out UIButton_MonsterItem realBtn) &&
                    realBtn != null && !realBtn.isDisposed)
                {
                    displayList.AddChild(realBtn);
                }
            }

            displayList.EnsureBoundsCorrect();
            if (displayList.scrollPane != null)
            {
                float targetX = restoreScroll ? session.SavedAllScrollX : 0f;
                displayList.scrollPane.SetPosX(targetX, false);
            }

            UpdateNativeScrollArrows(session);
        }

        private void ClearHoverState(ActiveSession session)
        {
            if (session == null)
                return;

            bool hadHover = session.HoveredBack || session.HoveredSpeciesHeroId.HasValue;
            session.HoveredBack = false;
            session.HoveredSpeciesHeroId = null;
            HideHoverTip(session);
            if (hadHover)
            {
                RefreshFilterBarVisuals(session);
            }
        }

        private void RefreshFilterBarVisuals(ActiveSession session)
        {
            if (session == null || session.FilterBar == null)
                return;

            RefreshBackSlotVisual(session);
            RefreshSpeciesSlotsVisual(session);
            RefreshFilterBarSelectionBadges(session);
        }

        private static void RefreshBackSlotVisual(ActiveSession session)
        {
            if (session == null || session.FilterBar == null || session.FilterBar.BackSlot == null)
                return;

            BackSlotWidget back = session.FilterBar.BackSlot;
            if (back.Root == null || back.Root.isDisposed)
                return;

            bool isFiltered = session.ActiveFilterHeroId.HasValue;
            int targetState = !isFiltered ? 0 : (session.HoveredBack ? 2 : 1);

            back.Root.touchable = isFiltered;

            if (back.LastVisualState == targetState)
                return;
            back.LastVisualState = targetState;

            float slotSize = session.FilterBar.SlotSize;
            if (targetState == 0)
            {
                back.Bg.shape.DrawRoundRect(1.5f, SlotDisabledBorderColor, SlotDisabledFillColor, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius);
                back.Root.alpha = 0.40f;
                TweenSlotScaleSafe(back.Root, 1.0f);
            }
            else if (targetState == 1)
            {
                back.Bg.shape.DrawRoundRect(1.8f, SlotNormalBorderColor, SlotNormalFillColor, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius);
                back.Root.alpha = 1.0f;
                TweenSlotScaleSafe(back.Root, 1.0f);
            }
            else
            {
                back.Bg.shape.DrawRoundRect(2.6f, SlotHoverBorderColor, SlotHoverFillColor, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius);
                back.Root.alpha = 1.0f;
                TweenSlotScaleSafe(back.Root, 1.07f);
            }

            back.Bg.SetSize(slotSize, slotSize);
        }

        private static void RefreshSpeciesSlotsVisual(ActiveSession session)
        {
            if (session == null || session.FilterBar == null)
                return;

            float slotSize = session.FilterBar.SlotSize;
            List<SpeciesSlotWidget> slots = session.FilterBar.SpeciesSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                SpeciesSlotWidget slot = slots[i];
                if (slot == null || slot.Root == null || slot.Root.isDisposed)
                    continue;

                bool isHovered = session.HoveredSpeciesHeroId.HasValue
                    && session.HoveredSpeciesHeroId.Value == slot.Entry.HeroId;

                FilterSlotVisualState state = MonsterFilterEngine.ResolveSlotVisualState(
                    slot.Entry.HasSelectableCandidate,
                    session.ActiveFilterHeroId,
                    slot.Entry.HeroId,
                    isHovered);

                int stateCode = (int)state;
                if (slot.LastVisualState == stateCode)
                    continue;
                slot.LastVisualState = stateCode;

                slot.Bg.SetSize(slotSize, slotSize);

                switch (state)
                {
                    case FilterSlotVisualState.Disabled:
                        slot.Bg.shape.DrawRoundRect(1.5f, SlotDisabledBorderColor, SlotDisabledFillColor, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius);
                        slot.Icon.grayed = true;
                        slot.Icon.alpha = 0.34f;
                        slot.Root.alpha = 0.85f;
                        TweenSlotScaleSafe(slot.Root, 1.0f);
                        break;

                    case FilterSlotVisualState.Normal:
                        slot.Bg.shape.DrawRoundRect(1.8f, SlotNormalBorderColor, SlotNormalFillColor, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius);
                        slot.Icon.grayed = false;
                        slot.Icon.alpha = 0.96f;
                        slot.Root.alpha = 1.0f;
                        if (slot.CountLabel != null) slot.CountLabel.alpha = 0.95f;
                        TweenSlotScaleSafe(slot.Root, 1.0f);
                        break;

                    case FilterSlotVisualState.Dimmed:
                        slot.Bg.shape.DrawRoundRect(1.5f, SlotDimmedBorderColor, SlotDimmedFillColor, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius);
                        slot.Icon.grayed = false;
                        slot.Icon.alpha = 0.40f;
                        slot.Root.alpha = 0.90f;
                        if (slot.CountLabel != null) slot.CountLabel.alpha = 0.55f;
                        TweenSlotScaleSafe(slot.Root, 1.0f);
                        break;

                    case FilterSlotVisualState.Active:
                        slot.Bg.shape.DrawRoundRect(2.6f, SlotActiveBorderColor, SlotActiveFillColor, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius);
                        slot.Icon.grayed = false;
                        slot.Icon.alpha = 1.0f;
                        slot.Root.alpha = 1.0f;
                        if (slot.CountLabel != null) slot.CountLabel.alpha = 1.0f;
                        TweenSlotScaleSafe(slot.Root, 1.05f);
                        break;

                    case FilterSlotVisualState.Hovered:
                        slot.Bg.shape.DrawRoundRect(2.8f, SlotHoverBorderColor, SlotHoverFillColor, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius, SlotCornerRadius);
                        slot.Icon.grayed = false;
                        slot.Icon.alpha = 1.0f;
                        slot.Root.alpha = 1.0f;
                        if (slot.CountLabel != null) slot.CountLabel.alpha = 1.0f;
                        TweenSlotScaleSafe(slot.Root, 1.09f);
                        break;
                }
            }
        }

        private void RefreshFilterBarSelectionBadges(ActiveSession session)
        {
            if (session == null || session.Window == null || session.FilterBar == null)
                return;

            HashSet<long> selectedIds = ReadSelectedPlayerIds(session.Window);
            List<SpeciesSlotWidget> slots = session.FilterBar.SpeciesSlots;

            for (int i = 0; i < slots.Count; i++)
            {
                SpeciesSlotWidget slot = slots[i];
                if (slot == null || slot.SelectedBadgeBg == null || slot.SelectedBadgeBg.isDisposed)
                    continue;

                bool hasSelected = slot.Entry.HasSelectableCandidate
                    && MonsterFilterEngine.CountSelectedInSpecies(slot.Entry, selectedIds) > 0;

                slot.SelectedBadgeBg.visible = hasSelected;
                if (slot.SelectedBadgeCheck != null && !slot.SelectedBadgeCheck.isDisposed)
                {
                    slot.SelectedBadgeCheck.visible = hasSelected;
                }
            }
        }

        private static void ShowHoverTipForSpecies(ActiveSession session, int heroId)
        {
            if (session == null || session.HoverTip == null || session.FilterBar == null || session.OverlayHost == null)
                return;

            SpeciesSlotWidget targetSlot = null;
            List<SpeciesSlotWidget> slots = session.FilterBar.SpeciesSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].Entry.HeroId == heroId)
                {
                    targetSlot = slots[i];
                    break;
                }
            }

            if (targetSlot == null || targetSlot.Root == null || targetSlot.Root.isDisposed)
            {
                HideHoverTip(session);
                return;
            }

            HoverTipWidget tip = session.HoverTip;
            tip.Label.text = string.Format("{0} ×{1}", targetSlot.Entry.DisplayName, targetSlot.Entry.SelectableCount);
            float padX = 10f;
            float padY = 4f;
            float tipW = Math.Max(60f, tip.Label.width + padX * 2f);
            float tipH = Math.Max(26f, tip.Label.height + padY * 2f);

            tip.Root.SetSize(tipW, tipH);
            tip.Bg.SetSize(tipW, tipH);
            tip.Bg.shape.DrawRoundRect(1.6f, TipBgBorderColor, TipBgFillColor, 8f, 8f, 8f, 8f);
            tip.Label.SetXY((tipW - tip.Label.width) * 0.5f, (tipH - tip.Label.height) * 0.5f);

            float barScale = session.FilterBar.BarScale;
            float renderedBarH = session.FilterBar.Root.height * barScale;
            float slotCenterX = session.FilterBar.Root.x + (targetSlot.Root.x + targetSlot.Root.width * 0.5f) * barScale;
            float tipX = slotCenterX - tipW * 0.5f;
            float maxX = Math.Max(8f, session.OverlayHost.width - tipW - 8f);
            if (tipX < 8f) tipX = 8f;
            if (tipX > maxX) tipX = maxX;

            float tipY = session.FilterBar.Root.y - tipH - 6f;
            bool overlapsTitle = false;
            GTextField titleField = session.View != null ? session.View.txt_Title : null;
            if (titleField != null && !titleField.isDisposed && titleField.visible && titleField.width > 1f && titleField.height > 1f)
            {
                bool hOverlap = tipX < titleField.x + titleField.width + 4f && tipX + tipW > titleField.x - 4f;
                bool vOverlap = tipY < titleField.y + titleField.height + 2f && tipY + tipH > titleField.y - 2f;
                overlapsTitle = hOverlap && vOverlap;
            }

            if (tipY < 8f || overlapsTitle)
            {
                tipY = session.FilterBar.Root.y + renderedBarH + 4f;
            }

            tip.Root.SetXY(tipX, tipY);
            tip.Root.visible = true;
        }

        private static void HideHoverTip(ActiveSession session)
        {
            if (session != null && session.HoverTip != null && session.HoverTip.Root != null && !session.HoverTip.Root.isDisposed)
            {
                session.HoverTip.Root.visible = false;
            }
        }

        private static FilterBarWidget CreateFilterBarWidget(
            MonsterFilterEngine.FilterPlan plan,
            NTexture arrowTexture,
            float maxBarWidth,
            bool initialTouchable)
        {
            int speciesCount = plan.Species.Count;
            ComputeSlotMetrics(speciesCount, maxBarWidth, out float slotSize, out float slotGap);

            GComponent root = new GComponent();
            root.name = "cesium-pve-select-filter-bar";
            root.opaque = true; // 拦截条内所有点击，防止点到禁用变暗图标或空隙时穿透误点棋盘怪物
            root.touchable = initialTouchable;

            GGraph barBg = new GGraph();
            barBg.touchable = false;
            root.AddChild(barBg);

            BackSlotWidget backSlot = CreateBackSlotWidget(slotSize, arrowTexture);
            root.AddChild(backSlot.Root);

            GGraph divider = new GGraph();
            divider.touchable = false;
            root.AddChild(divider);

            var widget = new FilterBarWidget
            {
                Root = root,
                BarBg = barBg,
                BackSlot = backSlot,
                Divider = divider,
                SlotSize = slotSize,
                SlotGap = slotGap
            };

            for (int i = 0; i < speciesCount; i++)
            {
                SpeciesSlotWidget slot = CreateSpeciesSlotWidget(plan.Species[i], slotSize);
                root.AddChild(slot.Root);
                widget.SpeciesSlots.Add(slot);
            }

            ApplyFilterBarInternalLayout(widget, maxBarWidth);
            return widget;
        }

        private static void ComputeSlotMetrics(int speciesCount, float maxBarWidth, out float slotSize, out float slotGap)
        {
            slotSize = DefaultSlotSize;
            slotGap = DefaultSlotGap;

            if (maxBarWidth <= 120f || speciesCount <= 0)
                return;

            float fixedOverhead = BarPaddingX * 2f + DividerGap * 2f + DividerWidth;
            int totalSlots = 1 + speciesCount; // Back + Species
            int gapCount = Math.Max(0, speciesCount - 1);

            float defaultWidth = fixedOverhead + totalSlots * DefaultSlotSize + gapCount * DefaultSlotGap;
            if (defaultWidth <= maxBarWidth)
                return;

            slotGap = CompactSlotGap;
            float availForSlots = maxBarWidth - fixedOverhead - gapCount * CompactSlotGap;
            float fitted = availForSlots / totalSlots;
            slotSize = fitted < MinSlotSize ? MinSlotSize : (fitted > DefaultSlotSize ? DefaultSlotSize : fitted);
        }

        private static void ApplyFilterBarInternalLayout(FilterBarWidget bar, float maxBarWidth)
        {
            if (bar == null || bar.Root == null || bar.Root.isDisposed)
                return;

            float slotSize = bar.SlotSize;
            float slotGap = bar.SlotGap;
            float barH = slotSize + BarPaddingY * 2f;

            float curX = BarPaddingX;
            if (bar.BackSlot != null && bar.BackSlot.Root != null)
            {
                ResizeBackSlot(bar.BackSlot, slotSize);
                bar.BackSlot.Root.SetXY(curX, BarPaddingY);
                curX += slotSize;
            }

            curX += DividerGap;
            if (bar.Divider != null)
            {
                float divH = Math.Max(24f, slotSize * 0.58f);
                bar.Divider.SetXY(curX, (barH - divH) * 0.5f);
                bar.Divider.SetSize(DividerWidth, divH);
                bar.Divider.DrawRect(DividerWidth, divH, 0, Color.clear, DividerColor);
            }
            curX += DividerWidth + DividerGap;

            for (int i = 0; i < bar.SpeciesSlots.Count; i++)
            {
                SpeciesSlotWidget slot = bar.SpeciesSlots[i];
                if (slot != null && slot.Root != null)
                {
                    ResizeSpeciesSlot(slot, slotSize);
                    slot.Root.SetXY(curX, BarPaddingY);
                }
                curX += slotSize;
                if (i + 1 < bar.SpeciesSlots.Count)
                {
                    curX += slotGap;
                }
            }

            float barW = curX + BarPaddingX;
            bar.Root.SetSize(barW, barH, ignorePivot: true);
            bar.BarBg.SetXY(0f, 0f);
            bar.BarBg.SetSize(barW, barH);
            bar.BarBg.shape.DrawRoundRect(1.5f, BarBgBorderColor, BarBgFillColor, BarCornerRadius, BarCornerRadius, BarCornerRadius, BarCornerRadius);

            // 若怪种极多导致最小槽宽下仍超出列表宽度，对筛选条整体做等比缩放兜底防止右溢出
            float scale = 1f;
            if (maxBarWidth > 120f && barW > maxBarWidth)
            {
                scale = Math.Max(0.55f, maxBarWidth / barW);
            }
            bar.BarScale = scale;
            bar.Root.SetScale(scale, scale);
        }

        private static void ResizeBackSlot(BackSlotWidget back, float slotSize)
        {
            if (back == null || back.Root == null || back.Root.isDisposed)
                return;

            back.Root.SetSize(slotSize, slotSize, ignorePivot: true);
            back.Bg.SetXY(0f, 0f);
            back.Bg.SetSize(slotSize, slotSize);
            back.LastVisualState = -1;

            float arrowDim = slotSize * 0.52f;
            float arrowX = (slotSize - arrowDim) * 0.5f;
            float arrowY = slotSize * 0.08f;

            if (back.ArrowIcon != null && !back.ArrowIcon.isDisposed)
            {
                back.ArrowIcon.SetXY(arrowX, arrowY);
                back.ArrowIcon.SetSize(arrowDim, arrowDim);
            }
            if (back.ArrowFallback != null && !back.ArrowFallback.isDisposed)
            {
                back.ArrowFallback.SetXY(arrowX, arrowY);
                back.ArrowFallback.SetSize(arrowDim, arrowDim);
                TextFormat fbFmt = back.ArrowFallback.textFormat;
                fbFmt.size = ClampInt((int)(slotSize * 0.44f), 22, 36);
                back.ArrowFallback.textFormat = fbFmt;
            }
            if (back.Label != null && !back.Label.isDisposed)
            {
                TextFormat lblFmt = back.Label.textFormat;
                lblFmt.size = ClampInt((int)(slotSize * 0.23f), 13, 18);
                back.Label.textFormat = lblFmt;
                float lblH = lblFmt.size + 6f;
                back.Label.SetXY(2f, slotSize - lblH - 3f);
                back.Label.SetSize(slotSize - 4f, lblH);
            }
        }

        private static void ResizeSpeciesSlot(SpeciesSlotWidget slot, float slotSize)
        {
            if (slot == null || slot.Root == null || slot.Root.isDisposed)
                return;

            slot.Root.SetSize(slotSize, slotSize, ignorePivot: true);
            slot.Bg.SetXY(0f, 0f);
            slot.Bg.SetSize(slotSize, slotSize);
            slot.LastVisualState = -1;

            float iconDim = slotSize - 10f;
            if (slot.Icon != null && !slot.Icon.isDisposed)
            {
                slot.Icon.SetSize(iconDim, iconDim, ignorePivot: true);
                slot.Icon.SetXY(slotSize * 0.5f, slotSize * 0.5f);
            }

            if (slot.FallbackInitial != null && !slot.FallbackInitial.isDisposed)
            {
                TextFormat initFmt = slot.FallbackInitial.textFormat;
                initFmt.size = ClampInt((int)(slotSize * 0.42f), 20, 34);
                slot.FallbackInitial.textFormat = initFmt;
                slot.FallbackInitial.SetXY(2f, 2f);
                slot.FallbackInitial.SetSize(slotSize - 4f, slotSize - 4f);
            }

            if (slot.CountLabel != null && !slot.CountLabel.isDisposed)
            {
                TextFormat cntFmt = slot.CountLabel.textFormat;
                cntFmt.size = ClampInt((int)(slotSize * 0.24f), 13, 19);
                slot.CountLabel.textFormat = cntFmt;
                slot.CountLabel.SetXY(slotSize - slot.CountLabel.width - 4f, slotSize - slot.CountLabel.height - 2f);
            }

            float badgeSize = slotSize >= 72f ? 20f : (slotSize < 58f ? 16f : 18f);
            if (slot.SelectedBadgeBg != null && !slot.SelectedBadgeBg.isDisposed)
            {
                slot.SelectedBadgeBg.SetXY(slotSize - badgeSize - 2f, 2f);
                slot.SelectedBadgeBg.SetSize(badgeSize, badgeSize);
                slot.SelectedBadgeBg.shape.DrawRoundRect(1.5f, SelectedBadgeBorderColor, SelectedBadgeFillColor, badgeSize * 0.5f, badgeSize * 0.5f, badgeSize * 0.5f, badgeSize * 0.5f);
            }
            if (slot.SelectedBadgeCheck != null && !slot.SelectedBadgeCheck.isDisposed)
            {
                TextFormat chkFmt = slot.SelectedBadgeCheck.textFormat;
                chkFmt.size = badgeSize >= 20f ? 14 : 13;
                slot.SelectedBadgeCheck.textFormat = chkFmt;
                slot.SelectedBadgeCheck.SetXY(slotSize - badgeSize - 2f, 1f);
                slot.SelectedBadgeCheck.SetSize(badgeSize, badgeSize);
            }
        }

        private static BackSlotWidget CreateBackSlotWidget(float slotSize, NTexture arrowTexture)
        {
            GComponent root = new GComponent();
            root.name = "cesium-pve-filter-back";
            root.SetSize(slotSize, slotSize);
            root.SetPivot(0.5f, 0.5f, false);
            root.opaque = true;
            root.touchable = false; // 初始全部态下不可点

            GGraph bg = new GGraph();
            bg.touchable = false;
            bg.SetXY(0f, 0f);
            bg.SetSize(slotSize, slotSize);
            root.AddChild(bg);

            float arrowDim = slotSize * 0.52f;
            float arrowX = (slotSize - arrowDim) * 0.5f;
            float arrowY = slotSize * 0.08f;

            GLoader arrowIcon = null;
            GTextField arrowFallback = null;
            if (arrowTexture != null)
            {
                // 模组自有 NTexture 使用基础 GLoader，避免 UI.TextureLoader.FreeExternal 干预共享纹理
                arrowIcon = new GLoader();
                arrowIcon.SetXY(arrowX, arrowY);
                arrowIcon.SetSize(arrowDim, arrowDim);
                arrowIcon.fill = FillType.Scale;
                arrowIcon.align = AlignType.Center;
                arrowIcon.verticalAlign = VertAlignType.Middle;
                arrowIcon.touchable = false;
                arrowIcon.texture = arrowTexture;
                root.AddChild(arrowIcon);
            }
            else
            {
                arrowFallback = new GTextField();
                arrowFallback.SetXY(arrowX, arrowY);
                arrowFallback.SetSize(arrowDim, arrowDim);
                arrowFallback.singleLine = true;
                arrowFallback.align = AlignType.Center;
                arrowFallback.verticalAlign = VertAlignType.Middle;
                arrowFallback.touchable = false;
                TextFormat fbFmt = new TextFormat();
                fbFmt.size = ClampInt((int)(slotSize * 0.44f), 22, 36);
                fbFmt.bold = true;
                fbFmt.color = Color.white;
                fbFmt.outline = 1.8f;
                fbFmt.outlineColor = DarkOutlineColor;
                arrowFallback.textFormat = fbFmt;
                arrowFallback.text = "↩";
                root.AddChild(arrowFallback);
            }

            GTextField label = new GTextField();
            label.touchable = false;
            label.singleLine = true;
            label.autoSize = AutoSizeType.None;
            label.align = AlignType.Center;
            label.verticalAlign = VertAlignType.Middle;
            TextFormat lblFmt = new TextFormat();
            lblFmt.size = ClampInt((int)(slotSize * 0.23f), 13, 18);
            lblFmt.bold = true;
            lblFmt.align = AlignType.Center;
            lblFmt.color = Color.white;
            lblFmt.outline = 1.8f;
            lblFmt.outlineColor = DarkOutlineColor;
            label.textFormat = lblFmt;
            label.text = "返回";
            float lblH = lblFmt.size + 6f;
            label.SetXY(2f, slotSize - lblH - 3f);
            label.SetSize(slotSize - 4f, lblH);
            root.AddChild(label);

            return new BackSlotWidget
            {
                Root = root,
                Bg = bg,
                ArrowIcon = arrowIcon,
                ArrowFallback = arrowFallback,
                Label = label
            };
        }

        private static SpeciesSlotWidget CreateSpeciesSlotWidget(
            MonsterFilterEngine.FilterSpeciesEntry entry,
            float slotSize)
        {
            GComponent root = new GComponent();
            root.name = "cesium-pve-filter-species-" + entry.HeroId;
            root.SetSize(slotSize, slotSize);
            root.SetPivot(0.5f, 0.5f, false);
            root.opaque = true;
            root.touchable = entry.HasSelectableCandidate;

            GGraph bg = new GGraph();
            bg.touchable = false;
            bg.SetXY(0f, 0f);
            bg.SetSize(slotSize, slotSize);
            root.AddChild(bg);

            // 固定 FillType.Scale 居中自适应，杜绝原版卡片 loader_Icon 为 None/ScaleNoBorder 时撑爆小槽位
            float iconDim = slotSize - 10f;
            GLoader icon = CreateGameTextureLoaderSafe();
            icon.SetSize(iconDim, iconDim);
            icon.SetPivot(0.5f, 0.5f, true);
            icon.SetXY(slotSize * 0.5f, slotSize * 0.5f);
            icon.touchable = false;
            icon.fill = FillType.Scale;
            icon.shrinkOnly = false;
            icon.align = AlignType.Center;
            icon.verticalAlign = VertAlignType.Middle;
            if (!string.IsNullOrEmpty(entry.IconUrl))
            {
                icon.url = entry.IconUrl;
            }
            root.AddChild(icon);

            // 若极少数怪物缺少头像 URL，回退显示怪物名称首字，避免纯空白灰框
            GTextField fallbackInitial = null;
            if (string.IsNullOrEmpty(entry.IconUrl))
            {
                fallbackInitial = new GTextField();
                fallbackInitial.touchable = false;
                fallbackInitial.singleLine = true;
                fallbackInitial.autoSize = AutoSizeType.None;
                fallbackInitial.align = AlignType.Center;
                fallbackInitial.verticalAlign = VertAlignType.Middle;
                TextFormat initFmt = new TextFormat();
                initFmt.size = ClampInt((int)(slotSize * 0.42f), 20, 34);
                initFmt.bold = true;
                initFmt.align = AlignType.Center;
                initFmt.color = Color.white;
                initFmt.outline = 1.8f;
                initFmt.outlineColor = DarkOutlineColor;
                fallbackInitial.textFormat = initFmt;
                fallbackInitial.text = !string.IsNullOrEmpty(entry.DisplayName) ? entry.DisplayName.Substring(0, 1) : "怪";
                fallbackInitial.SetXY(2f, 2f);
                fallbackInitial.SetSize(slotSize - 4f, slotSize - 4f);
                root.AddChild(fallbackInitial);
            }

            GTextField countLabel = null;
            if (entry.HasSelectableCandidate)
            {
                countLabel = new GTextField();
                countLabel.touchable = false;
                countLabel.singleLine = true;
                countLabel.autoSize = AutoSizeType.Both;
                countLabel.align = AlignType.Right;
                countLabel.verticalAlign = VertAlignType.Bottom;
                TextFormat cntFmt = new TextFormat();
                cntFmt.size = ClampInt((int)(slotSize * 0.24f), 13, 19);
                cntFmt.bold = true;
                cntFmt.color = Color.white;
                cntFmt.outline = 2f;
                cntFmt.outlineColor = DarkOutlineColor;
                countLabel.textFormat = cntFmt;
                countLabel.text = "×" + entry.SelectableCount;
                countLabel.SetXY(slotSize - countLabel.width - 4f, slotSize - countLabel.height - 2f);
                root.AddChild(countLabel);
            }

            // 右上角已选指示小绿点（仅当该种类内有目标在 selectedButtons 中时显示）
            float badgeSize = slotSize >= 72f ? 20f : (slotSize < 58f ? 16f : 18f);
            GGraph badgeBg = new GGraph();
            badgeBg.touchable = false;
            badgeBg.SetXY(slotSize - badgeSize - 2f, 2f);
            badgeBg.SetSize(badgeSize, badgeSize);
            badgeBg.shape.DrawRoundRect(1.5f, SelectedBadgeBorderColor, SelectedBadgeFillColor, badgeSize * 0.5f, badgeSize * 0.5f, badgeSize * 0.5f, badgeSize * 0.5f);
            badgeBg.visible = false;
            root.AddChild(badgeBg);

            GTextField badgeCheck = new GTextField();
            badgeCheck.touchable = false;
            badgeCheck.singleLine = true;
            badgeCheck.autoSize = AutoSizeType.None;
            badgeCheck.align = AlignType.Center;
            badgeCheck.verticalAlign = VertAlignType.Middle;
            TextFormat chkFmt = new TextFormat();
            chkFmt.size = badgeSize >= 20f ? 14 : 13;
            chkFmt.bold = true;
            chkFmt.align = AlignType.Center;
            chkFmt.color = Color.white;
            badgeCheck.textFormat = chkFmt;
            badgeCheck.text = "✓";
            badgeCheck.SetXY(badgeBg.x, badgeBg.y - 1f);
            badgeCheck.SetSize(badgeSize, badgeSize);
            badgeCheck.visible = false;
            root.AddChild(badgeCheck);

            return new SpeciesSlotWidget
            {
                Entry = entry,
                Root = root,
                Bg = bg,
                Icon = icon,
                FallbackInitial = fallbackInitial,
                CountLabel = countLabel,
                SelectedBadgeBg = badgeBg,
                SelectedBadgeCheck = badgeCheck
            };
        }

        private static HoverTipWidget CreateHoverTipWidget()
        {
            GComponent root = new GComponent();
            root.name = "cesium-pve-filter-tip";
            root.opaque = false;
            root.touchable = false;
            root.visible = false;

            GGraph bg = new GGraph();
            bg.touchable = false;
            root.AddChild(bg);

            GTextField label = new GTextField();
            label.touchable = false;
            label.singleLine = true;
            label.autoSize = AutoSizeType.Both;
            label.align = AlignType.Center;
            label.verticalAlign = VertAlignType.Middle;
            TextFormat fmt = new TextFormat();
            fmt.size = 18;
            fmt.bold = true;
            fmt.color = Color.white;
            fmt.outline = 1.8f;
            fmt.outlineColor = DarkOutlineColor;
            label.textFormat = fmt;
            root.AddChild(label);

            return new HoverTipWidget
            {
                Root = root,
                Bg = bg,
                Label = label
            };
        }

        private static void LayoutFilterBar(ActiveSession session)
        {
            if (session == null || session.FilterBar == null || session.FilterBar.Root == null || session.FilterBar.Root.isDisposed)
                return;

            FilterBarWidget bar = session.FilterBar;
            float renderedW = bar.Root.width * bar.BarScale;
            float renderedH = bar.Root.height * bar.BarScale;

            float barX = session.BaseListX;
            if (session.OverlayHost != null && barX + renderedW > session.OverlayHost.width - 12f)
            {
                barX = Math.Max(12f, session.OverlayHost.width - renderedW - 12f);
            }

            // 严格不压盖下方 list_Monster 上沿：优先留 6px 间距，空间紧凑时允许压低顶部下限也不向下遮挡怪物卡片
            float maxNonOverlapY = Math.Max(8f, session.BaseListY - renderedH - 2f);
            float idealY = session.BaseListY - renderedH - BarGapAboveList;
            float barY = idealY >= MinBarTopY ? idealY : Math.Min(MinBarTopY, maxNonOverlapY);

            // 若与可见 txt_Title 垂直重叠且标题下方到列表上方仍有空间，下移至标题下方且仍不压盖列表
            GTextField titleField = session.View != null ? session.View.txt_Title : null;
            if (titleField != null && !titleField.isDisposed && titleField.visible && titleField.width > 1f && titleField.height > 1f)
            {
                bool hOverlap = barX < titleField.x + titleField.width + 4f && barX + renderedW > titleField.x - 4f;
                bool vOverlap = barY < titleField.y + titleField.height + 2f && barY + renderedH > titleField.y - 2f;
                if (hOverlap && vOverlap)
                {
                    float belowTitleY = titleField.y + titleField.height + 4f;
                    if (belowTitleY <= maxNonOverlapY)
                    {
                        barY = belowTitleY;
                    }
                }
            }

            bar.Root.SetXY(barX, barY);
        }

        private void SyncLayoutIfResized(ActiveSession session)
        {
            if (session == null || session.NativeList == null || session.NativeList.isDisposed || session.View == null)
                return;

            GList nl = session.NativeList;
            bool overlayResized = session.OverlayHost != null && !session.OverlayHost.isDisposed
                && (Math.Abs(session.OverlayHost.width - session.View.width) > ResizeEpsilon
                    || Math.Abs(session.OverlayHost.height - session.View.height) > ResizeEpsilon);
            bool listWidthChanged = Math.Abs(nl.width - session.BaseListWidth) > ResizeEpsilon;
            bool changed =
                overlayResized ||
                listWidthChanged ||
                Math.Abs(nl.x - session.BaseListX) > ResizeEpsilon ||
                Math.Abs(nl.y - session.BaseListY) > ResizeEpsilon ||
                Math.Abs(nl.height - session.BaseListHeight) > ResizeEpsilon;

            if (!changed)
                return;

            session.BaseListX = nl.x;
            session.BaseListY = nl.y;
            session.BaseListWidth = nl.width;
            session.BaseListHeight = nl.height;

            if (session.OverlayHost != null && !session.OverlayHost.isDisposed)
            {
                session.OverlayHost.SetSize(session.View.width, session.View.height);
            }

            if (session.DisplayList != null && !session.DisplayList.isDisposed)
            {
                session.DisplayList.SetXY(session.BaseListX, session.BaseListY);
                session.DisplayList.SetSize(session.BaseListWidth, session.BaseListHeight);
                session.DisplayList.EnsureBoundsCorrect();
            }

            if (listWidthChanged && session.FilterBar != null && session.FilterBar.Root != null && !session.FilterBar.Root.isDisposed)
            {
                ComputeSlotMetrics(session.FilterBar.SpeciesSlots.Count, session.BaseListWidth, out float newSlotSize, out float newSlotGap);
                session.FilterBar.SlotSize = newSlotSize;
                session.FilterBar.SlotGap = newSlotGap;
                ApplyFilterBarInternalLayout(session.FilterBar, session.BaseListWidth);
                RefreshFilterBarVisuals(session);
            }

            LayoutFilterBar(session);
            ClearHoverState(session);
            UpdateNativeScrollArrows(session);
        }

        private void SafeRollbackSession()
        {
            _hadRollback = true;
            try
            {
                CleanupSession(restoreOriginalToNativeList: true);
                CleanupBoardSelector();
            }
            catch (Exception ex)
            {
                Log.Warn("回滚原版列表时发生异常：" + ex.Message);
            }
        }

        private void SyncOverlayVisibilityWithHideController(ActiveSession session)
        {
            if (session == null || session.View == null)
                return;

            bool hidden = IsHiddenByController(session.View);
            if (session.OverlayHost != null && !session.OverlayHost.isDisposed)
            {
                session.OverlayHost.visible = !hidden;
            }

            if (session.NativeList != null && !session.NativeList.isDisposed)
            {
                session.NativeList.visible = false;
            }

            if (hidden)
            {
                ClearHoverState(session);
            }
            else
            {
                UpdateNativeScrollArrows(session);
            }
        }

        private static bool IsHiddenByController(UIBattleSelectMonsterWindow view)
        {
            return view != null && view.Hide != null && view.Hide.selectedIndex != 0;
        }

        private static void UpdateNativeScrollArrows(ActiveSession session)
        {
            if (session == null || session.View == null || session.DisplayList == null || session.DisplayList.isDisposed)
                return;

            bool hidden = IsHiddenByController(session.View);
            ScrollPane pane = session.DisplayList.scrollPane;
            bool scrollable = !hidden && pane != null && pane.contentWidth > pane.viewWidth + 1f;

            UIBattleMonster_Com_Arrow leftArrow = session.View.com_LeftArrow;
            UIBattleMonster_Com_Arrow rightArrow = session.View.com_RightArrow;
            bool leftOk = leftArrow != null && !leftArrow.isDisposed;
            bool rightOk = rightArrow != null && !rightArrow.isDisposed;
            if (!leftOk && !rightOk)
                return;

            bool canScrollLeft = scrollable && pane.percX > 0.01f;
            bool canScrollRight = scrollable && pane.percX < 0.99f;

            // 宿主 UIBattleSelectMonsterWindow 的 com_LeftArrow / com_RightArrow 在原版 onScrollItem 中存在极性反转，
            // 按实际屏幕横坐标自适应绑定：物理左箭头对应向左可滚(percX>0)，物理右箭头对应向右可滚(percX<1)
            if (leftOk && rightOk && leftArrow.x > rightArrow.x)
            {
                rightArrow.visible = canScrollLeft;
                leftArrow.visible = canScrollRight;
            }
            else
            {
                if (leftOk) leftArrow.visible = canScrollLeft;
                if (rightOk) rightArrow.visible = canScrollRight;
            }
        }

        private void CleanupSession(bool restoreOriginalToNativeList)
        {
            ActiveSession session = _session;
            _session = null;
            if (session == null)
                return;

            if (session.View != null && session.View.Hide != null)
            {
                session.View.Hide.onChanged.Remove(_onHideControllerChangedCallback);
            }

            if (session.DisplayList != null && !session.DisplayList.isDisposed && session.DisplayList.scrollPane != null)
            {
                session.DisplayList.scrollPane.onScroll.Remove(_onDisplayScrollCallback);
            }

            for (int i = 0; i < session.OriginalButtons.Count; i++)
            {
                UIButton_MonsterItem btn = session.OriginalButtons[i];
                if (btn != null && !btn.isDisposed)
                {
                    btn.onClick.Remove(_onRealButtonPostClickCallback);
                }
            }

            if (session.DisplayList != null && !session.DisplayList.isDisposed)
            {
                DetachAllChildrenWithoutDispose(session.DisplayList);
            }

            DisposeFilterBarSafe(session.FilterBar);
            session.FilterBar = null;
            DisposeHoverTipSafe(session.HoverTip);
            session.HoverTip = null;

            if (session.OverlayHost != null && !session.OverlayHost.isDisposed)
            {
                session.OverlayHost.RemoveFromParent();
                session.OverlayHost.Dispose();
            }
            session.OverlayHost = null;
            session.DisplayList = null;

            GList nativeList = session.NativeList;
            if (nativeList != null && !nativeList.isDisposed)
            {
                if (restoreOriginalToNativeList)
                {
                    RestoreOriginalButtons(nativeList, session.OriginalButtons);
                    nativeList.EnsureBoundsCorrect();
                    if (nativeList.scrollPane != null)
                        nativeList.scrollPane.SetPosX(0f, false);
                    nativeList.visible = true;
                    if (!IsHiddenByController(session.View))
                    {
                        InvokeOnScrollItem(session.Window);
                    }
                    else if (session.View != null)
                    {
                        UIBattleMonster_Com_Arrow leftArrow = session.View.com_LeftArrow;
                        UIBattleMonster_Com_Arrow rightArrow = session.View.com_RightArrow;
                        bool leftOk = leftArrow != null && !leftArrow.isDisposed;
                        bool rightOk = rightArrow != null && !rightArrow.isDisposed;
                        // 若双箭头已由宿主 Hide 控制器的 GearDisplay(0)/GearDisplay2(8) 管控，恢复原版 _visible 状态
                        // 可保证取消隐藏时箭头自动恢复且隐藏态不漏显；未受托管时则显式置 false 防残留
                        Controller hideCtrl = session.View.Hide;
                        bool leftManaged = !leftOk || IsManagedByHideGear(leftArrow, hideCtrl);
                        bool rightManaged = !rightOk || IsManagedByHideGear(rightArrow, hideCtrl);
                        if (leftManaged && rightManaged)
                        {
                            InvokeOnScrollItem(session.Window);
                        }
                        else
                        {
                            if (leftOk) leftArrow.visible = false;
                            if (rightOk) rightArrow.visible = false;
                        }
                    }
                }
                else
                {
                    var liveInNative = new HashSet<UIButton_MonsterItem>();
                    for (int i = 0; i < nativeList.numChildren; i++)
                    {
                        UIButton_MonsterItem cur = nativeList.GetChildAt(i) as UIButton_MonsterItem;
                        if (cur != null) liveInNative.Add(cur);
                    }

                    for (int i = 0; i < session.OriginalButtons.Count; i++)
                    {
                        UIButton_MonsterItem oldBtn = session.OriginalButtons[i];
                        if (oldBtn != null && !oldBtn.isDisposed && !liveInNative.Contains(oldBtn))
                        {
                            oldBtn.RemoveFromParent();
                            oldBtn.Dispose();
                        }
                    }

                    nativeList.visible = true;
                }
            }
        }

        private static void DisposeFilterBarSafe(FilterBarWidget bar)
        {
            if (bar == null)
                return;

            if (bar.BackSlot != null)
            {
                KillGObjectTweensSafe(bar.BackSlot.Root);
                // 先显式解绑共享 _backArrowTexture，防止 GLoader.Dispose() 误触发纹理释放
                if (bar.BackSlot.ArrowIcon != null && !bar.BackSlot.ArrowIcon.isDisposed)
                {
                    bar.BackSlot.ArrowIcon.texture = null;
                }
            }

            for (int i = 0; i < bar.SpeciesSlots.Count; i++)
            {
                SpeciesSlotWidget slot = bar.SpeciesSlots[i];
                if (slot != null)
                {
                    KillGObjectTweensSafe(slot.Root);
                }
            }
            bar.SpeciesSlots.Clear();

            if (bar.Root != null && !bar.Root.isDisposed)
            {
                bar.Root.RemoveFromParent();
                bar.Root.Dispose();
            }
        }

        private static void DisposeHoverTipSafe(HoverTipWidget tip)
        {
            if (tip == null)
                return;

            if (tip.Root != null && !tip.Root.isDisposed)
            {
                tip.Root.RemoveFromParent();
                tip.Root.Dispose();
            }
        }

        private NTexture EnsureBackArrowTexture()
        {
            if (_backArrowTexture != null)
                return _backArrowTexture;

            if (_backArrowLoadAttempted)
                return null;

            _backArrowLoadAttempted = true;
            try
            {
                string modDir = !string.IsNullOrEmpty(Context != null ? Context.Directory : null)
                    ? Context.Directory
                    : SdkPath.GetModDirectory(ModId);
                string iconPath = SdkPath.Combine(modDir, "data", "back_arrow.png");
                if (!File.Exists(iconPath))
                    return null;

                byte[] bytes = File.ReadAllBytes(iconPath);
                if (bytes == null || bytes.Length == 0)
                    return null;

                _backArrowTexture = CreateNTextureSafe(bytes);
            }
            catch (Exception ex)
            {
                Log.Warn("加载返回图标 data/back_arrow.png 失败，将回退字符图标：" + ex.Message);
            }

            return _backArrowTexture;
        }

        private void UnloadBackArrowTexture()
        {
            if (_backArrowTexture != null)
            {
                UnloadNTextureSafe(_backArrowTexture);
                _backArrowTexture = null;
            }
            _backArrowLoadAttempted = false;
        }

        private static GList CreateNativeStyledScrollList(GList templateList)
        {
            UIBattleSelectMonsterWindow donor = CreateSelectWindowDonorSafe();
            if (donor == null)
                return null;

            GList cloned = donor.list_Monster;
            if (cloned == null || cloned.isDisposed)
            {
                donor.Dispose();
                return null;
            }

            cloned.RemoveFromParent();
            donor.Dispose();

            cloned.name = "cesium-pve-select-list";
            cloned.itemRenderer = null;
            cloned.numItems = 0;
            cloned.layout = templateList.layout;
            cloned.columnGap = templateList.columnGap;
            cloned.lineGap = templateList.lineGap;
            cloned.align = templateList.align;
            cloned.verticalAlign = templateList.verticalAlign;
            cloned.SetXY(templateList.x, templateList.y);
            cloned.SetSize(templateList.width, templateList.height);
            cloned.visible = true;
            cloned.touchable = templateList.touchable;
            return cloned;
        }

        private static string ResolveDisplayName(int heroId, CharacterType characterType, UIButton_MonsterItem btn)
        {
            string name = CharacterHandle.GetCharacterName(heroId, characterType);
            if (!string.IsNullOrWhiteSpace(name))
                return name.Trim();

            if (btn != null && btn.txt_Name != null && !string.IsNullOrWhiteSpace(btn.txt_Name.text))
                return btn.txt_Name.text.Trim();

            return "怪物 #" + heroId;
        }

        private static string ResolveMonsterIconUrl(BattlePlayerData targetData, UIButton_MonsterItem btn)
        {
            if (btn != null && btn.loader_Icon != null && !string.IsNullOrEmpty(btn.loader_Icon.url))
                return btn.loader_Icon.url;

            if (targetData != null && targetData.player != null && targetData.player.standingPainting != null)
            {
                string photo = targetData.player.standingPainting.ProfilePhoto;
                if (!string.IsNullOrEmpty(photo))
                    return photo;
            }

            return string.Empty;
        }

        private static void DetachAllChildrenWithoutDispose(GList list)
        {
            if (list == null || list.isDisposed)
                return;

            while (list.numChildren > 0)
            {
                list.RemoveChildAt(list.numChildren - 1, false);
            }
        }

        private static void RestoreOriginalButtons(GList list, List<UIButton_MonsterItem> originalButtons)
        {
            if (list == null || list.isDisposed || originalButtons == null)
                return;

            for (int i = 0; i < originalButtons.Count; i++)
            {
                UIButton_MonsterItem btn = originalButtons[i];
                if (btn != null && !btn.isDisposed && !ReferenceEquals(btn.parent, list))
                {
                    list.AddChild(btn);
                }
            }
        }

        private HashSet<long> ReadSelectedPlayerIds(BattleSelectMonsterWindow window)
        {
            _selectedIdsScratch.Clear();
            if (window == null || FieldSelectedButtons == null)
                return _selectedIdsScratch;

            RepeatedField<UIButton_MonsterItem> selected =
                FieldSelectedButtons.GetValue(window) as RepeatedField<UIButton_MonsterItem>;
            if (selected == null)
                return _selectedIdsScratch;

            for (int i = 0; i < selected.Count; i++)
            {
                UIButton_MonsterItem btn = selected[i];
                if (btn != null && btn.data is long)
                {
                    _selectedIdsScratch.Add((long)btn.data);
                }
            }

            return _selectedIdsScratch;
        }

        private static bool IsManagedByHideGear(GObject obj, Controller hideCtrl)
        {
            if (obj == null || obj.isDisposed || hideCtrl == null || MethodCheckGearController == null)
                return false;

            object r0 = MethodCheckGearController.Invoke(obj, new object[] { 0, hideCtrl });
            if (r0 is bool && (bool)r0)
                return true;

            object r8 = MethodCheckGearController.Invoke(obj, new object[] { 8, hideCtrl });
            return r8 is bool && (bool)r8;
        }

        private static void InvokeOnScrollItem(BattleSelectMonsterWindow window)
        {
            if (window == null || window.isDisposed || MethodOnScrollItem == null)
                return;

            MethodOnScrollItem.Invoke(window, null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void KillGObjectTweensSafe(GObject obj)
        {
            if (obj != null && !obj.isDisposed)
            {
                GTween.Kill(obj, false);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TweenSlotScaleSafe(GObject obj, float targetScale)
        {
            if (obj == null || obj.isDisposed)
                return;

            GTween.Kill(obj, false);
            obj.TweenScale(new Vector2(targetScale, targetScale), 0.12f).SetEase(EaseType.QuadOut);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsCharacterAliveAndVisibleSafe(Core.Unit.Character ch)
        {
            if (ch == null)
                return false;

            if (ch.characterAnimator != null && ch.characterAnimator.IsHide())
                return false;

            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsAliveMapMonsterForBoardHover(Core.Unit.Character ch)
        {
            if (ch == null || ch.player == null || ch.player.Id <= 0 || ch.player.characterType != CharacterType.Monster)
                return false;

            BattleLogic battle = TryGetBattleLogic();
            if (battle == null || battle.PlayerDatas == null)
                return false;

            long targetId = ch.player.Id;
            List<BattlePlayerData> all = battle.PlayerDatas;
            for (int i = 0; i < all.Count; i++)
            {
                BattlePlayerData pd = all[i];
                if (pd == null || pd.player == null || pd.player.Id != targetId)
                    continue;

                if (pd.characterType != CharacterType.Monster)
                    return false;

                if (pd.Property == null || pd.Property.HP == null || pd.Property.HP.Value <= 0)
                    return false;

                if (!ReferenceEquals(pd.CharacterInst, ch))
                    return false;

                return IsCharacterAliveAndVisibleSafe(ch);
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void FocusCharacterCameraSafe(Core.Unit.Character target)
        {
            if (target == null || target.vCamera == null)
                return;

            Cysharp.Threading.Tasks.UniTaskExtensions.Forget(target.SwitchCamera());
        }

        private static int ClampInt(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GLoader CreateGameTextureLoaderSafe()
        {
            GLoader loader = UIObjectFactory.NewObject(ObjectType.Loader) as GLoader;
            return loader ?? new UI.TextureLoader();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static NTexture CreateNTextureSafe(byte[] bytes)
        {
            return AssetGateway.CreateNTexture(bytes, "PveSelectEnhance_BackArrow", false);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UnloadNTextureSafe(NTexture tex)
        {
            if (tex == null)
                return;

            Texture nativeTex = tex.nativeTexture;
            Texture alphaTex = tex.alphaTexture;
            tex.Dispose();

            if (nativeTex != null)
            {
                UnityEngine.Object.Destroy(nativeTex);
            }
            if (alphaTex != null && !ReferenceEquals(alphaTex, nativeTex))
            {
                UnityEngine.Object.Destroy(alphaTex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static UIBattleSelectMonsterWindow CreateSelectWindowDonorSafe()
        {
            return UIBattleSelectMonsterWindow.CreateInstance();
        }

        private bool TryCheckAppFocused()
        {
            if (_focusProbeUnsupported)
                return true;

            try
            {
                return ReadAppFocusedSafe();
            }
            catch
            {
                _focusProbeUnsupported = true;
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadAppFocusedSafe()
        {
            return Application.isFocused;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsTouchScreenSafe()
        {
            return Stage.touchScreen;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsAllowedFilterBattleScope()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance)
                return false;

            GameLogicManager glm = SimpleSingletonProvider<GameLogicManager>.inst;
            if (glm == null || glm.room == null)
                return false;

            if (glm.room.roomController == null || glm.room.roomController.roomStateType != RoomStateType.RUNNING)
                return false;

            RoomInfo curRoom = glm.room.curRoomInfo;
            if (curRoom == null || !MonsterOrderTracker.IsAllowedPveMapMode(curRoom.MapType))
                return false;

            return UIHelper.GetGameModeInfoConfigure(curRoom.MapType) != null && curRoom.IsPVE();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsBattleScene()
        {
            if (!SimpleSingletonProvider<Core.Scene.SceneManager>.hasInstance)
                return false;

            Core.Scene.SceneManager mgr = SimpleSingletonProvider<Core.Scene.SceneManager>.inst;
            return mgr != null && mgr.currentType != null && mgr.currentType.Value == SceneType.Battle;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsSpectatingOrReplay()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance)
                return false;

            GameLogicManager glm = SimpleSingletonProvider<GameLogicManager>.inst;
            if (glm == null)
                return false;

            if (glm.watch != null && glm.watch.PlayerIsWatcher())
                return true;
            if (glm.replay != null && glm.replay.Session != null && glm.replay.Session.IsReplay)
                return true;
            return false;
        }

        private static BattleSelectMonsterWindow TryGetCachedSelectWindow()
        {
            if (FieldCachedSelectMonsterWindow == null || !SimpleSingletonProvider<UIManager>.hasInstance)
                return null;

            UIManager uiMgr = SimpleSingletonProvider<UIManager>.inst;
            if (uiMgr == null)
                return null;

            return FieldCachedSelectMonsterWindow.GetValue(uiMgr) as BattleSelectMonsterWindow;
        }

        private static BattleLogic TryGetBattleLogic()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance)
                return null;

            GameLogicManager gm = SimpleSingletonProvider<GameLogicManager>.inst;
            return gm != null ? gm.battle : null;
        }

        private static RoomInfo TryGetCurrentRoomInfo()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance)
                return null;

            GameLogicManager gm = SimpleSingletonProvider<GameLogicManager>.inst;
            return gm != null && gm.room != null ? gm.room.curRoomInfo : null;
        }
    }
}
