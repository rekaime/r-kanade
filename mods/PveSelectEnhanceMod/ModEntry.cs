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
    /// PVE 对局选择增强 v1.1.0（怪物选框原地折叠 + 扇形叠影类别卡 + 棋盘直点选怪与原版同款轮廓高亮 + 同格怪物按挑战序排列）：
    /// 1) 怪物贴图克隆与左倾 15° 小怪均使用游戏原生 UI.TextureLoader（Addressables 加载链），返回箭头使用独立基础 GLoader 并在销毁前显式解绑并销毁底层原生纹理；
    /// 2) 仅对 CharacterType.Monster 按 HeroId 折叠，非怪物条目（如友方角色）永不误折叠，观战/回放模式自动放行；
    /// 3) 不干预二级 DisplayList 的宽高、边距、对齐与原版滚动箭头，彻底沿用游戏原生居中与拖拽滚动；返回按钮以 absolute 定位在选框左上外沿并带向左上旋转缩放弹出动画；
    /// 4) 棋盘点选复用 CharacterOutlineController 与 "Character" 射线，仅在战斗选怪可交互态生效，开启原生标记光标/离场/关开关即时精确还原；
    /// 5) 同格怪物排序纯事件驱动（零轮询），按 (ActionWeight 升序, SpawnSeq 升序) 对齐踩格挑战序，离场/关开关/卸载精确回滚；
    /// 6) 订阅游戏 Core.Scene.SceneManager.currentType 实时感知战斗场景切换（大厅零轮询开销），并缓存窗口实例消除局内空闲每帧反射。
    /// </summary>
    public sealed class PveSelectEnhanceController : ModBase
    {
        private const string ModId = "PveSelectEnhanceMod";
        private const float BackIconTargetScale = 0.64f;
        private const float BackIconTargetRotation = -15f;
        private const float ResizeEpsilon = 0.5f;

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly FieldInfo FieldCachedSelectMonsterWindow =
            typeof(UIManager).GetField("_cachedBattleSelectMonsterWindow", PrivateInstance);
        private static readonly FieldInfo FieldSelectedButtons =
            typeof(BattleMonsterWindow).GetField("selectedButtons", PrivateInstance);
        private static readonly MethodInfo MethodOnScrollItem =
            typeof(BattleSelectMonsterWindow).GetMethod("onScrollItem", PrivateInstance);

        public override string Name => "PVE 对局选择增强";
        public override string Version => "1.1.0";
        public override string Author => "rekaime";
        public override string Description =>
            "突击门、EX 技能、效果牌等触发怪物选框时支持按怪物种类原地折叠与棋盘直点选怪，并可在 PVE 中按挑战顺序从左到右排列同格堆叠怪物。";

        private sealed class TitleStyleSnapshot
        {
            public TextFormat NativeFormat;
            public Color Color;
            public float Stroke;
            public Color StrokeColor;
            public int Size;
            public bool UsesNameTemplate;
        }

        private sealed class CategoryCardHandle
        {
            public UIButton_MonsterItem Card;
            public GTextField CustomTitleField;
            public TitleStyleSnapshot NativeTitleStyle;
        }

        private sealed class BackButtonWidget
        {
            public GComponent Root;
            public GLoader MonsterIcon;
            public GLoader ArrowIcon;
            public GTextField ArrowFallbackText;
            public GTextField ReturnLabel;
        }

        private sealed class ActiveSession
        {
            public BattleSelectMonsterWindow Window;
            public UIBattleSelectMonsterWindow View;
            public GList NativeList;
            public GComponent OverlayHost;
            public GList DisplayList;
            public BackButtonWidget BackWidget;
            public ListItemRenderer SourceRenderer;
            public MonsterGroupingEngine.GroupingPlan Plan;
            public List<UIButton_MonsterItem> OriginalButtons = new List<UIButton_MonsterItem>();
            public Dictionary<int, UIButton_MonsterItem> ButtonByOriginalIndex = new Dictionary<int, UIButton_MonsterItem>();
            public Dictionary<int, CategoryCardHandle> CategoryCards = new Dictionary<int, CategoryCardHandle>();
            public float BaseListX;
            public float BaseListY;
            public float BaseListWidth;
            public float BaseListHeight;
            public int? CurrentCategoryHeroId;
            public float SavedOverviewScrollX;
            public bool IsInOverview => !CurrentCategoryHeroId.HasValue;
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
            _boardSelector = new BoardClickSelector(Log, OnBoardCandidateClicked, () => ReadSelectedPlayerIds(_activeWindow));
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
                "PVE 对局选择增强 v{0} 已就绪（enabled={1}，怪物折叠={2}[阈值={3}，描边色={4}，字色={5}]，棋盘点选={6}[仅隐藏态={7}，点选自动弹回={8}]，同格排序={9}，场景订阅={10}）。",
                Version,
                _cfg.Enabled,
                _cfg.EnableMonsterGrouping,
                _cfg.EffectiveThreshold,
                _cfg.HasCustomStrokeColor ? _cfg.EffectiveStrokeColorHex : "游戏默认",
                _cfg.HasCustomNameColor ? _cfg.EffectiveNameColorHex : "游戏默认",
                _cfg.EnableBoardClickSelect,
                _cfg.BoardSelectOnlyWhenHidden,
                _cfg.BoardSelectAutoShowWindow,
                _cfg.EnableMonsterTileOrder,
                subscribed));
        }

        public override void OnConfigChanged()
        {
            try
            {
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
                         _activeWindow != null && !_activeWindow.isDisposed && _activeWindow.isShowing &&
                         _activeView != null && _activeNativeList != null && !_activeNativeList.isDisposed && _activeNativeList.touchable &&
                         _activeCandidates != null && _activeCandidates.Count > 0)
                {
                    _boardSelector.Attach(_activeWindow, _activeView, _activeCandidates, _cfg.BoardSelectOnlyWhenHidden);
                    _boardSelector.Tick(_cfg.BoardSelectOnlyWhenHidden, _activeNativeList.touchable);
                }

                // 怪物折叠子开关热重载
                if (!_cfg.EnableMonsterGrouping)
                {
                    if (_session != null)
                    {
                        ListItemRenderer keepRenderer = _session.SourceRenderer;
                        CleanupSession(restoreOriginalToNativeList: true);
                        _lastSeenRenderer = keepRenderer;
                        Log.Info("已关闭「怪物折叠」子开关，当前选择列表已即时恢复原版平铺。");
                    }
                    UnloadBackArrowTexture();
                    return;
                }

                if (_session != null)
                {
                    // 阈值调高导致当前已折叠弹窗不再满足分组条件时，即时还原原版平铺
                    if (_session.OriginalButtons.Count < _cfg.EffectiveThreshold)
                    {
                        ListItemRenderer keepRenderer = _session.SourceRenderer;
                        CleanupSession(restoreOriginalToNativeList: true);
                        _lastSeenRenderer = keepRenderer;
                        Log.Info("新阈值高于当前弹窗怪物数量，已即时还原为原版平铺列表。");
                        return;
                    }

                    RefreshActiveSessionTitleStyles();
                }
                else
                {
                    // 若当前弹窗正以未折叠态显示，且用户刚开启折叠或把阈值调低，清空缓存以在下一帧即时重算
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
                if (_session.BackWidget != null && _session.BackWidget.Root != null && !_session.BackWidget.Root.isDisposed && _session.BackWidget.Root.touchable != allowInteract)
                {
                    _session.BackWidget.Root.touchable = allowInteract;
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
            TryActivateGroupingForCurrentList(window, view, nativeList, renderer);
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
                    _cfg.BoardSelectAutoShowWindow);

                // 1) 隐藏选框且开启自动弹回时，点到已选目标保留选中并重新聚焦镜头（绝不悄悄反选取消）；其余场景复用原版 onClick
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

                // 2) 若处于隐藏态且点选后目标为已选态，先按配置恢复显示选怪框，确保后续展开二级列表/入场动画/滚动箭头在可见态完成
                bool restoredWindow = false;
                if (BoardOutlinePolicy.ShouldRestoreHiddenWindow(wasHidden, _cfg.BoardSelectAutoShowWindow, isNowSelected)
                    && _activeView != null && _activeView.Hide != null && _activeView.Hide.selectedIndex != 0)
                {
                    // Controller.set_selectedIndex(0) 会同步 ApplyController(GearDisplay) 并派发 onChanged 恢复覆盖层
                    _activeView.Hide.selectedIndex = 0;
                    if (_session == null && _activeNativeList != null && !_activeNativeList.isDisposed)
                    {
                        _activeNativeList.visible = true;
                    }
                    restoredWindow = true;
                }

                // 3) 若当前处于折叠会话，自动同步角标并定位到该怪所在视图（仅怪物多怪组展开二级列表并滚入视野高亮）
                if (_session != null && _session.DisplayList != null && !_session.DisplayList.isDisposed)
                {
                    RefreshCategorySelectionBadges(_session);

                    bool enteredMultiGroup = false;
                    if (candidate.IsMonster)
                    {
                        MonsterGroupingEngine.MonsterGroup group = FindGroup(_session.Plan, candidate.HeroId);
                        if (group != null && group.IsMulti)
                        {
                            enteredMultiGroup = true;
                            if (!_session.CurrentCategoryHeroId.HasValue || _session.CurrentCategoryHeroId.Value != candidate.HeroId)
                            {
                                EnterCategory(candidate.HeroId);
                            }
                        }
                    }

                    if (!enteredMultiGroup && !_session.IsInOverview)
                    {
                        ReturnToOverview();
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
                        "棋盘直点保持已选目标并恢复选框：{0}（恢复显示={1}，已选={2}）。",
                        label,
                        restoredWindow,
                        selectedCountAfter));
                }
                else if (isNowSelected)
                {
                    Log.Info(string.Format(
                        "棋盘直点选中目标：{0}（隐藏恢复={1}，已选={2}）。",
                        label,
                        restoredWindow,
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
                        "棋盘直点取消选中目标：{0}（隐藏态={1}，已选={2}）。",
                        label,
                        wasHidden,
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
                if (_session != null && _session.IsInOverview)
                {
                    RefreshCategorySelectionBadges(_session);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("刷新类别已选角标失败：" + ex.Message);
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

        private void TryActivateGroupingForCurrentList(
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

            BattleLogic battle = TryGetBattleLogic();
            if (battle == null)
                return;

            int childCount = nativeList.numChildren;
            var originalButtons = new List<UIButton_MonsterItem>(childCount);
            var descriptors = new List<MonsterGroupingEngine.MonsterItemDescriptor>(childCount);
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

                int heroId = targetData.player.Hero.HeroId;
                bool isMonster = targetData.characterType == CharacterType.Monster;
                string displayName = ResolveDisplayName(heroId, targetData.characterType, btn);
                string ordinText = (btn.txt_Ordin != null && btn.txt_Ordin.visible && !string.IsNullOrWhiteSpace(btn.txt_Ordin.text))
                    ? btn.txt_Ordin.text.Trim()
                    : string.Empty;

                originalButtons.Add(btn);
                descriptors.Add(new MonsterGroupingEngine.MonsterItemDescriptor(i, playerId, heroId, displayName, isMonster));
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

            if (!_cfg.EnableMonsterGrouping)
            {
                // 原生 Hide 控制器经由 GearDisplay._internalVisible 管控显隐，非折叠态保持 _visible=true 避免与控制器解耦
                nativeList.visible = true;
                Log.Info(string.Format("「怪物折叠」子开关已关闭，保持原版平铺（共 {0} 项）。", childCount));
                return;
            }

            MonsterGroupingEngine.GroupingPlan plan =
                MonsterGroupingEngine.BuildPlan(descriptors, _cfg.EffectiveThreshold);

            if (!plan.ShouldGroup)
            {
                nativeList.visible = true;
                string skipReason = childCount < _cfg.EffectiveThreshold
                    ? "未达阈值"
                    : (plan.Groups.Count <= 1 ? "仅单一怪种" : "无同类多怪组");
                Log.Info(string.Format(
                    "本次选目标保持原版平铺（共 {0} 项，分 {1} 组，原因={2}，阈值={3}）。",
                    childCount,
                    plan.Groups.Count,
                    skipReason,
                    _cfg.EffectiveThreshold));
                return;
            }

            GList clonedDisplayList = null;
            BackButtonWidget backWidget = null;
            var categoryCards = new Dictionary<int, CategoryCardHandle>();
            GComponent overlayHost = null;

            try
            {
                clonedDisplayList = CreateNativeStyledScrollList(nativeList);
                if (clonedDisplayList == null)
                    return;

                NTexture arrowTex = EnsureBackArrowTexture();
                backWidget = CreateBackButtonWidget(originalButtons[0], arrowTex);
                if (backWidget == null)
                {
                    clonedDisplayList.Dispose();
                    return;
                }

                int multiGroupCount = 0;
                for (int i = 0; i < plan.Groups.Count; i++)
                {
                    MonsterGroupingEngine.MonsterGroup group = plan.Groups[i];
                    if (!group.IsMulti)
                        continue;

                    UIButton_MonsterItem sampleBtn = originalButtons[group.Members[0].OriginalIndex];
                    CategoryCardHandle handle = CreateCategoryCard(group, sampleBtn);
                    if (handle == null)
                    {
                        DisposeCategoryCards(categoryCards);
                        DisposeBackWidgetSafe(backWidget);
                        clonedDisplayList.Dispose();
                        return;
                    }

                    categoryCards[group.HeroId] = handle;
                    multiGroupCount++;
                }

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
                overlayHost.AddChild(backWidget.Root);

                var session = new ActiveSession
                {
                    Window = window,
                    View = view,
                    NativeList = nativeList,
                    OverlayHost = overlayHost,
                    DisplayList = clonedDisplayList,
                    BackWidget = backWidget,
                    SourceRenderer = renderer,
                    Plan = plan,
                    CategoryCards = categoryCards,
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

                foreach (KeyValuePair<int, CategoryCardHandle> kv in session.CategoryCards)
                {
                    int targetHeroId = kv.Key;
                    kv.Value.Card.onClick.Set(() => EnterCategory(targetHeroId));
                }
                session.BackWidget.Root.onClick.Set(ReturnToOverview);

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
                RenderOverview(restoreScroll: false);
                SyncOverlayVisibilityWithHideController(_session);

                Log.Info(string.Format(
                    "已启用分类折叠（共 {0} 只目标 → {1} 个分组，其中 {2} 个多怪扇形折叠组，阈值={3}）。",
                    childCount,
                    plan.Groups.Count,
                    multiGroupCount,
                    _cfg.EffectiveThreshold));
            }
            catch (Exception ex)
            {
                Log.Warn("初始化怪物分类覆盖层失败，已自动回退原版列表：" + ex.Message);

                if (_session != null)
                {
                    SafeRollbackSession();
                }
                else
                {
                    // 在 _session 尚未赋值前失败，确保所有临时控件干净释放且原版按钮完整保留在 nativeList 中
                    DisposeCategoryCards(categoryCards);
                    DisposeBackWidgetSafe(backWidget);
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

        private void SyncLayoutIfResized(ActiveSession session)
        {
            if (session == null || session.NativeList == null || session.NativeList.isDisposed || session.View == null)
                return;

            GList nl = session.NativeList;
            bool changed =
                Math.Abs(nl.x - session.BaseListX) > ResizeEpsilon ||
                Math.Abs(nl.y - session.BaseListY) > ResizeEpsilon ||
                Math.Abs(nl.width - session.BaseListWidth) > ResizeEpsilon ||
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

            if (!session.IsInOverview && session.BackWidget != null && session.BackWidget.Root != null && !session.BackWidget.Root.isDisposed)
            {
                KillBackButtonTweensSafe(session.BackWidget);
                Vector2 pos = ComputeBackButtonTopLeftPos(session);
                session.BackWidget.Root.SetXY(pos.x, pos.y);
                session.BackWidget.Root.SetScale(1f, 1f);
                session.BackWidget.Root.alpha = 1f;
                if (session.BackWidget.MonsterIcon != null && !session.BackWidget.MonsterIcon.isDisposed)
                {
                    session.BackWidget.MonsterIcon.SetScale(BackIconTargetScale, BackIconTargetScale);
                    session.BackWidget.MonsterIcon.rotation = BackIconTargetRotation;
                }
            }

            UpdateNativeScrollArrows(session);
        }

        private void RenderOverview(bool restoreScroll)
        {
            if (_session == null || _session.DisplayList == null || _session.DisplayList.isDisposed)
                return;

            GList displayList = _session.DisplayList;
            DetachAllChildrenWithoutDispose(displayList);
            _session.CurrentCategoryHeroId = null;

            if (_session.BackWidget != null && _session.BackWidget.Root != null && !_session.BackWidget.Root.isDisposed)
            {
                KillBackButtonTweensSafe(_session.BackWidget);
                _session.BackWidget.Root.visible = false;
            }

            List<MonsterGroupingEngine.MonsterGroup> groups = _session.Plan.Groups;
            for (int i = 0; i < groups.Count; i++)
            {
                MonsterGroupingEngine.MonsterGroup group = groups[i];
                if (!group.IsMulti)
                {
                    if (_session.ButtonByOriginalIndex.TryGetValue(group.Members[0].OriginalIndex, out UIButton_MonsterItem singleBtn) &&
                        singleBtn != null && !singleBtn.isDisposed)
                    {
                        displayList.AddChild(singleBtn);
                    }
                }
                else if (_session.CategoryCards.TryGetValue(group.HeroId, out CategoryCardHandle handle) &&
                         handle.Card != null && !handle.Card.isDisposed)
                {
                    displayList.AddChild(handle.Card);
                }
            }

            RefreshCategorySelectionBadges(_session);
            displayList.EnsureBoundsCorrect();

            if (displayList.scrollPane != null)
            {
                float targetX = restoreScroll ? _session.SavedOverviewScrollX : 0f;
                displayList.scrollPane.SetPosX(targetX, false);
            }

            UpdateNativeScrollArrows(_session);
        }

        private void EnterCategory(int heroId)
        {
            if (_session == null || _session.DisplayList == null || _session.DisplayList.isDisposed)
                return;

            try
            {
                MonsterGroupingEngine.MonsterGroup targetGroup = FindGroup(_session.Plan, heroId);
                if (targetGroup == null || !targetGroup.IsMulti)
                    return;

                GList displayList = _session.DisplayList;
                if (_session.IsInOverview && displayList.scrollPane != null)
                {
                    _session.SavedOverviewScrollX = displayList.scrollPane.posX;
                }

                DetachAllChildrenWithoutDispose(displayList);
                _session.CurrentCategoryHeroId = heroId;

                // 完全不改动 DisplayList 宽高、边距、对齐与原版滚动箭头，100% 保留原版居中与拖拽滚动体验
                for (int i = 0; i < targetGroup.Members.Count; i++)
                {
                    int origIdx = targetGroup.Members[i].OriginalIndex;
                    if (_session.ButtonByOriginalIndex.TryGetValue(origIdx, out UIButton_MonsterItem realBtn) &&
                        realBtn != null && !realBtn.isDisposed)
                    {
                        displayList.AddChild(realBtn);
                    }
                }

                displayList.EnsureBoundsCorrect();
                if (displayList.scrollPane != null)
                {
                    displayList.scrollPane.SetPosX(0f, false);
                }

                UpdateNativeScrollArrows(_session);

                // 返回按钮以 absolute 定位在选框左上外沿，并播放向左上旋转+缩放弹出过渡动画
                if (_session.BackWidget != null && _session.BackWidget.Root != null && !_session.BackWidget.Root.isDisposed)
                {
                    UIButton_MonsterItem sampleBtn = _session.ButtonByOriginalIndex[targetGroup.Members[0].OriginalIndex];
                    UpdateBackButtonMonsterIcon(_session.BackWidget, sampleBtn);
                    Vector2 targetPos = ComputeBackButtonTopLeftPos(_session);
                    PlayBackButtonEnterAnimationSafe(_session.BackWidget, targetPos.x, targetPos.y);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("展开怪物类别视图失败，已回退原版列表：" + ex.Message);
                SafeRollbackSession();
            }
        }

        private static Vector2 ComputeBackButtonTopLeftPos(ActiveSession session)
        {
            float widgetH = (session != null && session.BackWidget != null && session.BackWidget.Root != null)
                ? session.BackWidget.Root.height
                : 82f;
            float x = session != null ? session.BaseListX : 348f;
            // 在原选框左上外沿基础上往下移自身高度的 60%，让图标自然骑在选框左上角边缘、一眼可见
            float baseTopY = session != null ? Math.Max(82f, session.BaseListY - widgetH - 4f) : 92f;
            float y = baseTopY + widgetH * 0.60f;
            return new Vector2(x, y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void KillBackButtonTweensSafe(BackButtonWidget widget)
        {
            if (widget == null)
                return;

            if (widget.Root != null && !widget.Root.isDisposed)
            {
                GTween.Kill(widget.Root, false);
            }
            if (widget.MonsterIcon != null && !widget.MonsterIcon.isDisposed)
            {
                GTween.Kill(widget.MonsterIcon, false);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PlayBackButtonEnterAnimationSafe(BackButtonWidget widget, float targetX, float targetY)
        {
            if (widget == null || widget.Root == null || widget.Root.isDisposed)
                return;

            KillBackButtonTweensSafe(widget);

            GComponent root = widget.Root;
            root.SetXY(targetX + 26f, targetY + 18f);
            root.SetScale(0.52f, 0.52f);
            root.alpha = 0f;
            root.visible = true;

            root.TweenMove(new Vector2(targetX, targetY), 0.24f).SetEase(EaseType.BackOut);
            root.TweenScale(new Vector2(1f, 1f), 0.24f).SetEase(EaseType.BackOut);
            root.TweenFade(1f, 0.16f).SetEase(EaseType.QuadOut);

            if (widget.MonsterIcon != null && !widget.MonsterIcon.isDisposed)
            {
                widget.MonsterIcon.rotation = 18f;
                widget.MonsterIcon.SetScale(0.30f, 0.30f);
                widget.MonsterIcon.TweenRotate(BackIconTargetRotation, 0.28f).SetEase(EaseType.BackOut);
                widget.MonsterIcon.TweenScale(new Vector2(BackIconTargetScale, BackIconTargetScale), 0.28f).SetEase(EaseType.BackOut);
            }
        }

        private void ReturnToOverview()
        {
            if (_session == null)
                return;

            try
            {
                RenderOverview(restoreScroll: true);
            }
            catch (Exception ex)
            {
                Log.Warn("返回类别总览失败，已回退原版列表：" + ex.Message);
                SafeRollbackSession();
            }
        }

        private void SafeRollbackSession()
        {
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

        private void RefreshActiveSessionTitleStyles()
        {
            if (_session == null)
                return;

            for (int i = 0; i < _session.Plan.Groups.Count; i++)
            {
                MonsterGroupingEngine.MonsterGroup group = _session.Plan.Groups[i];
                if (!group.IsMulti) continue;

                if (_session.CategoryCards.TryGetValue(group.HeroId, out CategoryCardHandle handle) &&
                    handle.Card != null && !handle.Card.isDisposed)
                {
                    ApplyCategoryTitleStyle(handle, group.FormatCategoryTitle());
                }
            }
        }

        private void RefreshCategorySelectionBadges(ActiveSession session)
        {
            if (session == null || session.Window == null)
                return;

            HashSet<long> selectedIds = ReadSelectedPlayerIds(session.Window);

            for (int i = 0; i < session.Plan.Groups.Count; i++)
            {
                MonsterGroupingEngine.MonsterGroup group = session.Plan.Groups[i];
                if (!group.IsMulti)
                    continue;

                if (!session.CategoryCards.TryGetValue(group.HeroId, out CategoryCardHandle handle) ||
                    handle.Card == null || handle.Card.isDisposed)
                {
                    continue;
                }

                UIButton_MonsterItem catCard = handle.Card;
                int selectedCount = MonsterGroupingEngine.CountSelectedInGroup(group, selectedIds);
                if (catCard.status != null)
                {
                    catCard.status.selectedIndex = selectedCount > 0 ? 1 : 0;
                }

                if (catCard.txt_Ordin != null)
                {
                    if (selectedCount > 0)
                    {
                        catCard.txt_Ordin.visible = true;
                        catCard.txt_Ordin.text = "已选" + selectedCount;
                    }
                    else
                    {
                        catCard.txt_Ordin.visible = false;
                    }
                }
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

            if (!hidden)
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

            DisposeCategoryCards(session.CategoryCards);
            DisposeBackWidgetSafe(session.BackWidget);
            session.BackWidget = null;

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
                    InvokeOnScrollItem(session.Window);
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

        private static void DisposeBackWidgetSafe(BackButtonWidget widget)
        {
            if (widget == null)
                return;

            KillBackButtonTweensSafe(widget);

            // 先显式解绑共享的 _backArrowTexture，防止 GLoader.Dispose() 误触发纹理释放
            if (widget.ArrowIcon != null && !widget.ArrowIcon.isDisposed)
            {
                widget.ArrowIcon.texture = null;
            }

            if (widget.Root != null && !widget.Root.isDisposed)
            {
                widget.Root.RemoveFromParent();
                widget.Root.Dispose();
            }
        }

        private CategoryCardHandle CreateCategoryCard(
            MonsterGroupingEngine.MonsterGroup group,
            UIButton_MonsterItem sampleBtn)
        {
            UIButton_MonsterItem card = CreateMonsterItemSafe();
            if (card == null)
                return null;

            ConfigureSummaryCardChrome(card, sampleBtn);

            // 方案 ②：左右对称扇形小队叠影（×2 双影，×3+ 三影），清晰露出多怪层次
            ApplySymmetricFanIconStack(card, sampleBtn, group.Count);

            // 从实机渲染后的 sampleBtn.txt_Name 采样原版字体、字号与 TMP SDF 描边参数，避免新实例默认值失真
            GTextField styleSource = (sampleBtn != null && sampleBtn.txt_Name != null) ? sampleBtn.txt_Name : card.txt_Name;
            if (card.txt_Name != null && sampleBtn != null && sampleBtn.txt_Name != null && sampleBtn.txt_Name.textFormat != null)
            {
                TextFormat copied = card.txt_Name.textFormat;
                copied.CopyFrom(sampleBtn.txt_Name.textFormat);
                card.txt_Name.textFormat = copied;
            }
            TitleStyleSnapshot nativeStyle = CaptureTitleStyle(styleSource, card.txt_Name);

            // 放宽类别名文本框宽度并居中对齐，防止「怪物名 ×N」触发原版 Shrink 自动缩字；微调 Y 轴填补隐藏血量后的留白
            GTextField customTitle = null;
            if (card.txt_Name != null)
            {
                if (card.width > 16f)
                {
                    card.txt_Name.x = 4f;
                    card.txt_Name.width = card.width - 8f;
                }
                card.txt_Name.align = AlignType.Center;
                if (card.txt_curLife != null && card.txt_curLife.y > 0f && card.txt_curLife.y < card.txt_Name.y)
                {
                    card.txt_Name.y = (card.txt_curLife.y + card.txt_Name.y) * 0.5f;
                }

                // 独立干净的 GTextField 用于自定义描边/字色，彻底与原生 TMP 字体及 status 控制器隔离，对齐已实测锐利的「返回」字体管线
                customTitle = new GTextField();
                customTitle.name = "cesium-pve-category-title";
                customTitle.touchable = false;
                customTitle.singleLine = true;
                customTitle.autoSize = AutoSizeType.Shrink;
                customTitle.align = AlignType.Center;
                customTitle.verticalAlign = VertAlignType.Middle;
                customTitle.SetXY(card.txt_Name.x, card.txt_Name.y);
                customTitle.SetSize(card.txt_Name.width, Math.Max(card.txt_Name.height, nativeStyle.Size + 14f));
                customTitle.visible = false;

                int nameIdx = card.GetChildIndex(card.txt_Name);
                if (nameIdx >= 0)
                    card.AddChildAt(customTitle, nameIdx + 1);
                else
                    card.AddChild(customTitle);
            }

            if (card.txt_Ordin != null)
                card.txt_Ordin.visible = false;

            card.data = null;
            var handle = new CategoryCardHandle
            {
                Card = card,
                CustomTitleField = customTitle,
                NativeTitleStyle = nativeStyle
            };
            ApplyCategoryTitleStyle(handle, group.FormatCategoryTitle());
            return handle;
        }

        private static void ApplySymmetricFanIconStack(
            UIButton_MonsterItem card,
            UIButton_MonsterItem sampleBtn,
            int monsterCount)
        {
            if (card == null || card.loader_Icon == null || sampleBtn == null || sampleBtn.loader_Icon == null)
                return;

            GLoader mainIcon = card.loader_Icon;
            string iconUrl = sampleBtn.loader_Icon.url;
            mainIcon.url = iconUrl;

            float baseW = mainIcon.width > 1f ? mainIcon.width : 64f;
            float baseH = mainIcon.height > 1f ? mainIcon.height : 64f;
            float cx = mainIcon.x + baseW * (0.5f - (mainIcon.pivotAsAnchor ? mainIcon.pivotX : 0f));
            float cy = mainIcon.y + baseH * (0.5f - (mainIcon.pivotAsAnchor ? mainIcon.pivotY : 0f));

            mainIcon.SetPivot(0.5f, 0.5f, true);
            int insertIdx = card.GetChildIndex(mainIcon);
            if (insertIdx < 0) insertIdx = 0;

            if (monsterCount == 2)
            {
                GLoader rightShadow = CreateClonedIconLoader(mainIcon, iconUrl, baseW, baseH);
                rightShadow.SetXY(cx + baseW * 0.24f, cy - baseH * 0.06f);
                rightShadow.SetScale(0.82f, 0.82f);
                rightShadow.rotation = 10f;
                rightShadow.alpha = 0.62f;
                card.AddChildAt(rightShadow, insertIdx);

                mainIcon.SetXY(cx - baseW * 0.10f, cy + baseH * 0.04f);
                mainIcon.SetScale(0.92f, 0.92f);
                mainIcon.rotation = -5f;
                mainIcon.alpha = 1f;
            }
            else
            {
                GLoader leftShadow = CreateClonedIconLoader(mainIcon, iconUrl, baseW, baseH);
                leftShadow.SetXY(cx - baseW * 0.26f, cy - baseH * 0.06f);
                leftShadow.SetScale(0.78f, 0.78f);
                leftShadow.rotation = -12f;
                leftShadow.alpha = 0.54f;
                card.AddChildAt(leftShadow, insertIdx);

                GLoader rightShadow = CreateClonedIconLoader(mainIcon, iconUrl, baseW, baseH);
                rightShadow.SetXY(cx + baseW * 0.26f, cy - baseH * 0.06f);
                rightShadow.SetScale(0.78f, 0.78f);
                rightShadow.rotation = 12f;
                rightShadow.alpha = 0.54f;
                card.AddChildAt(rightShadow, insertIdx + 1);

                mainIcon.SetXY(cx, cy + baseH * 0.05f);
                mainIcon.SetScale(0.92f, 0.92f);
                mainIcon.rotation = 0f;
                mainIcon.alpha = 1f;
            }
        }

        private static GLoader CreateClonedIconLoader(GLoader source, string url, float width, float height)
        {
            // 必须通过游戏自定义 UI.TextureLoader 创建，才能正常加载 Addressables 怪物立绘
            GLoader clone = CreateGameTextureLoaderSafe();
            clone.SetSize(width, height);
            clone.SetPivot(0.5f, 0.5f, true);
            clone.fill = source.fill;
            clone.align = source.align;
            clone.verticalAlign = source.verticalAlign;
            clone.touchable = false;
            clone.url = url;
            return clone;
        }

        /// <summary>
        /// 独立绝对定位在选框左上外沿的紧凑横向「返回」控件（绝不占怪物列表宽度、零遮挡）：
        /// - 左侧 0.64× 左倾 15° 当前类别怪物头像（UI.TextureLoader）；
        /// - 紧贴小怪左下角的大号白色弧形返回箭头 Icon；
        /// - 紧挨箭头右侧、已验证锐利的白色「返回」字样（FairyGUI 默认字体 + 2f 深色描边）。
        /// </summary>
        private static BackButtonWidget CreateBackButtonWidget(
            UIButton_MonsterItem sampleBtn,
            NTexture arrowTexture)
        {
            const float widgetH = 82f;
            float widgetW = 164f;

            GComponent root = new GComponent();
            root.name = "cesium-pve-select-back-btn";
            root.SetSize(widgetW, widgetH);
            root.SetPivot(0.5f, 0.5f, false); // 以中心为缩放支点，保持 (x, y) 仍为左上角坐标
            root.opaque = true; // 无可见底框，整个透明区域可点
            root.touchable = true;
            root.visible = false;

            // 左侧 0.64× 左倾 15° 小怪头像（高度适配 82px 紧凑导航条）
            const float iconBaseDim = 96f;
            GLoader monsterIcon = CreateGameTextureLoaderSafe();
            monsterIcon.SetSize(iconBaseDim, iconBaseDim);
            monsterIcon.SetPivot(0.5f, 0.5f, true);
            monsterIcon.SetScale(BackIconTargetScale, BackIconTargetScale);
            monsterIcon.rotation = BackIconTargetRotation;
            monsterIcon.SetXY(46f, 32f);
            monsterIcon.touchable = false;
            if (sampleBtn != null && sampleBtn.loader_Icon != null)
            {
                monsterIcon.fill = sampleBtn.loader_Icon.fill;
                monsterIcon.align = sampleBtn.loader_Icon.align;
                monsterIcon.verticalAlign = sampleBtn.loader_Icon.verticalAlign;
            }
            else
            {
                monsterIcon.fill = FillType.Scale;
                monsterIcon.align = AlignType.Center;
                monsterIcon.verticalAlign = VertAlignType.Middle;
            }
            root.AddChild(monsterIcon);

            // 放大后的白色弧形返回箭头紧贴 0.64× 小怪左下角
            const float arrowSize = 58f;
            const float arrowX = 6f;
            const float arrowY = 22f;

            GTextField srcName = sampleBtn != null ? sampleBtn.txt_Name : null;
            TextFormat srcFmt = srcName != null ? srcName.textFormat : null;
            Color darkOutline = new Color(0.06f, 0.09f, 0.18f, 0.95f);

            GLoader arrowIcon = null;
            GTextField arrowFallback = null;
            if (arrowTexture != null)
            {
                // 模组自有 NTexture 故意使用基础 GLoader，避免 UI.TextureLoader.FreeExternal 干预模组共享纹理
                arrowIcon = new GLoader();
                arrowIcon.SetXY(arrowX, arrowY);
                arrowIcon.SetSize(arrowSize, arrowSize);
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
                arrowFallback.SetSize(arrowSize, arrowSize);
                arrowFallback.singleLine = true;
                arrowFallback.align = AlignType.Center;
                arrowFallback.verticalAlign = VertAlignType.Middle;
                arrowFallback.touchable = false;
                TextFormat fbFmt = new TextFormat();
                fbFmt.size = 36;
                fbFmt.bold = true;
                fbFmt.color = Color.white;
                fbFmt.outline = 2f;
                fbFmt.outlineColor = darkOutline;
                arrowFallback.textFormat = fbFmt;
                arrowFallback.text = "↩";
                root.AddChild(arrowFallback);
            }

            // 「返回」标签保持实测清晰的 FairyGUI 默认字体 + 2f 深色描边样式
            GTextField label = new GTextField();
            label.touchable = false;
            label.singleLine = true;
            label.autoSize = AutoSizeType.Both;
            label.align = AlignType.Left;
            label.verticalAlign = VertAlignType.Middle;

            TextFormat lblFmt = new TextFormat();
            lblFmt.size = (srcFmt != null && srcFmt.size > 0) ? ClampInt(srcFmt.size, 28, 36) : 32;
            lblFmt.bold = true;
            lblFmt.color = Color.white;
            lblFmt.outline = 2f;
            lblFmt.outlineColor = darkOutline;
            label.textFormat = lblFmt;
            label.text = "返回";

            float labelX = arrowX + arrowSize + 4f;
            float labelY = arrowY + Math.Max(0f, (arrowSize - label.height) * 0.54f);
            label.SetXY(labelX, labelY);
            root.AddChild(label);

            float neededW = labelX + label.width + 10f;
            if (neededW > widgetW)
            {
                widgetW = neededW;
                root.SetSize(widgetW, widgetH);
            }

            return new BackButtonWidget
            {
                Root = root,
                MonsterIcon = monsterIcon,
                ArrowIcon = arrowIcon,
                ArrowFallbackText = arrowFallback,
                ReturnLabel = label
            };
        }

        private static void UpdateBackButtonMonsterIcon(BackButtonWidget widget, UIButton_MonsterItem sampleBtn)
        {
            if (widget == null || widget.MonsterIcon == null || sampleBtn == null || sampleBtn.loader_Icon == null)
                return;

            widget.MonsterIcon.url = sampleBtn.loader_Icon.url;
        }

        private static TitleStyleSnapshot CaptureTitleStyle(GTextField styleSource, GTextField templateField)
        {
            var snap = new TitleStyleSnapshot();
            GTextField src = styleSource ?? templateField;
            if (src == null)
                return snap;

            snap.Color = src.color;
            snap.Stroke = src.stroke;
            snap.StrokeColor = src.strokeColor;

            TextFormat tf = src.textFormat;
            if (tf != null)
            {
                snap.NativeFormat = new TextFormat();
                snap.NativeFormat.CopyFrom(tf);
                snap.Size = tf.size > 0 ? tf.size : 32;
            }
            else
            {
                snap.Size = 32;
            }

            string tplText = (templateField != null ? templateField.text : src.text) ?? string.Empty;
            snap.UsesNameTemplate = tplText.IndexOf("{name}", StringComparison.Ordinal) >= 0;
            return snap;
        }

        private void ApplyCategoryTitleStyle(CategoryCardHandle handle, string plainText)
        {
            if (handle == null || handle.Card == null || handle.Card.isDisposed || handle.NativeTitleStyle == null)
                return;

            GTextField nativeField = handle.Card.txt_Name;
            GTextField customField = handle.CustomTitleField;
            TitleStyleSnapshot nativeStyle = handle.NativeTitleStyle;

            if ((_cfg.HasCustomStrokeColor || _cfg.HasCustomNameColor) && customField != null && !customField.isDisposed)
            {
                // 对齐已实测清晰锐利的「返回」文案样式（全新 GTextField + FairyGUI 默认字体 + 2f 清晰像素描边）
                Color targetTextColor = _cfg.HasCustomNameColor
                    ? new Color(_cfg.NameColorR / 255f, _cfg.NameColorG / 255f, _cfg.NameColorB / 255f, 1f)
                    : Color.white;
                Color targetOutlineColor = _cfg.HasCustomStrokeColor
                    ? new Color(_cfg.StrokeColorR / 255f, _cfg.StrokeColorG / 255f, _cfg.StrokeColorB / 255f, 1f)
                    : new Color(0.06f, 0.09f, 0.18f, 0.95f);

                TextFormat customFmt = new TextFormat();
                customFmt.size = nativeStyle.Size > 0 ? nativeStyle.Size : 32;
                customFmt.bold = true;
                customFmt.align = AlignType.Center;
                customFmt.color = targetTextColor;
                customFmt.outline = 2f;
                customFmt.outlineColor = targetOutlineColor;
                customField.textFormat = customFmt;
                customField.text = plainText;
                customField.visible = true;

                if (nativeField != null && !nativeField.isDisposed)
                    nativeField.visible = false;
                return;
            }

            if (customField != null && !customField.isDisposed)
                customField.visible = false;

            if (nativeField == null || nativeField.isDisposed)
                return;

            nativeField.visible = true;
            if (nativeStyle.NativeFormat != null)
            {
                TextFormat restored = new TextFormat();
                restored.CopyFrom(nativeStyle.NativeFormat);
                restored.align = AlignType.Center;
                nativeField.textFormat = restored;
                nativeField.color = nativeStyle.Color;
                nativeField.stroke = nativeStyle.Stroke;
                nativeField.strokeColor = nativeStyle.StrokeColor;
            }

            if (nativeStyle.UsesNameTemplate)
            {
                nativeField.SetVar("name", plainText);
                nativeField.FlushVars();
            }
            else
            {
                nativeField.text = plainText;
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

        private static void ConfigureSummaryCardChrome(UIButton_MonsterItem card, UIButton_MonsterItem sampleBtn)
        {
            if (card.status != null) card.status.selectedIndex = 0;
            if (card.showCounter != null) card.showCounter.selectedIndex = 0;
            if (card.omit != null) card.omit.selectedIndex = 0;

            if (sampleBtn != null)
            {
                if (card.loader_Icon != null && sampleBtn.loader_Icon != null)
                    card.loader_Icon.url = sampleBtn.loader_Icon.url;
                if (card.monsterType != null && sampleBtn.monsterType != null)
                    card.monsterType.selectedIndex = sampleBtn.monsterType.selectedIndex;
            }

            if (card.attr != null) card.attr.visible = false;
            if (card.txt_curLife != null) card.txt_curLife.visible = false;
            if (card.txt_maxLife != null) card.txt_maxLife.visible = false;
            if (card.com_AtkIcon != null) card.com_AtkIcon.visible = false;
            if (card.txt_ATK != null) card.txt_ATK.visible = false;
            if (card.com_DefIcon != null) card.com_DefIcon.visible = false;
            if (card.txt_DEF != null) card.txt_DEF.visible = false;
            if (card.com_Counter != null) card.com_Counter.visible = false;

            if (card.list_buff != null)
            {
                card.list_buff.numItems = 0;
                card.list_buff.visible = false;
            }

            if (card.btn_showBuff != null)
            {
                card.btn_showBuff.visible = false;
                card.btn_showBuff.touchable = false;
            }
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

        private static MonsterGroupingEngine.MonsterGroup FindGroup(MonsterGroupingEngine.GroupingPlan plan, int heroId)
        {
            if (plan == null || plan.Groups == null)
                return null;

            for (int i = 0; i < plan.Groups.Count; i++)
            {
                if (plan.Groups[i].HeroId == heroId && plan.Groups[i].IsGroupable)
                    return plan.Groups[i];
            }

            return null;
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

        private static void DisposeCategoryCards(Dictionary<int, CategoryCardHandle> cards)
        {
            if (cards == null)
                return;

            foreach (KeyValuePair<int, CategoryCardHandle> kv in cards)
            {
                UIButton_MonsterItem card = kv.Value != null ? kv.Value.Card : null;
                if (card != null && !card.isDisposed)
                {
                    card.RemoveFromParent();
                    card.Dispose();
                }
            }
            cards.Clear();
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

        private static void InvokeOnScrollItem(BattleSelectMonsterWindow window)
        {
            if (window == null || window.isDisposed || MethodOnScrollItem == null)
                return;

            MethodOnScrollItem.Invoke(window, null);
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

            // AssetGateway.CreateNTexture 默认 DestroyMethod.None，先保存底层句柄再释放 FairyGUI 引用并显式 Destroy 防止显存泄漏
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
        private static UIButton_MonsterItem CreateMonsterItemSafe()
        {
            return UIButton_MonsterItem.CreateInstance();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static UIBattleSelectMonsterWindow CreateSelectWindowDonorSafe()
        {
            return UIBattleSelectMonsterWindow.CreateInstance();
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
    }
}
