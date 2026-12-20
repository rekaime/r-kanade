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
    /// PVE 对局选择增强 v1.0.0（怪物选框原地折叠 + 扇形叠影类别卡 + 独立左侧固定返回按钮）：
    /// 1) 怪物贴图克隆与左倾 15° 小怪均使用游戏原生 UI.TextureLoader（Addressables 加载链），返回箭头使用独立基础 GLoader 并在销毁前显式解绑共享纹理；
    /// 2) 仅对 CharacterType.Monster 按 HeroId 折叠，非怪物条目（如友方角色）永不误折叠，观战/回放模式自动放行；
    /// 3) UI 切换全链路内置异常捕获与即时回滚还原 nativeList，绝不因异常导致选怪框留空卡死；
    /// 4) 订阅游戏 Core.Scene.SceneManager.currentType 实时感知战斗场景切换（解决预加载/启动重连时序差，同时保持大厅零轮询开销），并缓存窗口实例消除局内空闲每帧反射。
    /// </summary>
    public sealed class PveSelectEnhanceController : ModBase
    {
        private const string ModId = "PveSelectEnhanceMod";
        private const float MinBackGap = 10f;
        private const float FallbackOutlineWidth = 0.25f;
        private const float ResizeEpsilon = 0.5f;

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly FieldInfo FieldCachedSelectMonsterWindow =
            typeof(UIManager).GetField("_cachedBattleSelectMonsterWindow", PrivateInstance);
        private static readonly FieldInfo FieldSelectedButtons =
            typeof(BattleMonsterWindow).GetField("selectedButtons", PrivateInstance);
        private static readonly MethodInfo MethodOnScrollItem =
            typeof(BattleSelectMonsterWindow).GetMethod("onScrollItem", PrivateInstance);

        public override string Name => "PVE 对局选择增强";
        public override string Version => "1.0.1";
        public override string Author => "rekaime";
        public override string Description =>
            "突击门、EX 技能、效果牌等触发怪物选框时按怪物种类原地折叠；同类多只怪以扇形叠影与自定义颜色展示，单只怪不折叠。";

        private sealed class TitleStyleSnapshot
        {
            public Color Color;
            public float Stroke;
            public Color StrokeColor;
            public Color FormatColor;
            public float FormatOutline;
            public Color FormatOutlineColor;
            public bool UsesNameTemplate;
        }

        private sealed class CategoryCardHandle
        {
            public UIButton_MonsterItem Card;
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
            public float BaseColumnGap;
            public bool HasOrigLeftArrowX;
            public float OrigLeftArrowX;
            public int? CurrentCategoryHeroId;
            public float SavedOverviewScrollX;
            public bool IsInOverview => !CurrentCategoryHeroId.HasValue;
        }

        private readonly GroupConfig _cfg = new GroupConfig();
        private readonly EventCallback0 _onWindowRemovedCallback;
        private readonly EventCallback0 _onRealButtonPostClickCallback;
        private readonly EventCallback0 _onHideControllerChangedCallback;
        private readonly EventCallback0 _onDisplayScrollCallback;
        private readonly Action<SceneType> _onSceneTypeChangedCallback;

        private Core.Scene.SceneManager _subscribedSceneManager;
        private BattleSelectMonsterWindow _hookedWindow;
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
            GroupConfig.PopulateDefaults(Config);
            _cfg.LoadFrom(Config);
            _updateErrorLogged = false;

            bool subscribed = EnsureSceneTypeSubscribed();
            if (!subscribed)
            {
                _inBattleScene = IsBattleScene();
            }
            Context?.RegisterCleanup(UnsubscribeSceneType);

            Log.Info(string.Format(
                "PVE 对局选择增强 v{0} 已就绪（enabled={1}，阈值={2}，描边色={3}，字色={4}，场景订阅={5}）。",
                Version,
                _cfg.Enabled,
                _cfg.EffectiveThreshold,
                _cfg.HasCustomStrokeColor ? _cfg.EffectiveStrokeColorHex : "游戏默认",
                _cfg.HasCustomNameColor ? _cfg.EffectiveNameColorHex : "游戏默认",
                subscribed));
        }

        public override void OnConfigChanged()
        {
            try
            {
                _cfg.LoadFrom(Config);

                if (!_cfg.Enabled)
                {
                    if (_session != null)
                    {
                        CleanupSession(restoreOriginalToNativeList: true);
                        Log.Info("配置已关闭模组，当前选择列表已立即恢复为原版平铺视图。");
                    }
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
                    // 若当前弹窗正以未折叠态显示，且用户把阈值调低，清空缓存以在下一帧即时重算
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
            EnsureSceneTypeSubscribed();
            if (mode == LoadSceneMode.Single)
            {
                CleanupSession(restoreOriginalToNativeList: false);
                DetachWindowHook();
                _lastSeenRenderer = null;
                _updateErrorLogged = false;
            }
            if (_subscribedSceneManager == null)
            {
                _inBattleScene = IsBattleScene();
            }
        }

        public override void OnUnload()
        {
            UnsubscribeSceneType();
            CleanupSession(restoreOriginalToNativeList: true);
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
                    DetachWindowHook();
                    _lastSeenRenderer = null;
                }
                else if (isBattle && !wasBattle)
                {
                    _updateErrorLogged = false;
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
                return;
            }

            // 观战与回放模式下不介入交互选框
            if (IsSpectatingOrReplay())
            {
                if (_session != null)
                    CleanupSession(restoreOriginalToNativeList: true);
                return;
            }

            UIBattleSelectMonsterWindow view = window.contentPane as UIBattleSelectMonsterWindow;
            GList nativeList = view != null ? view.list_Monster : null;
            if (nativeList == null || nativeList.isDisposed)
                return;

            // 弹窗存活期间若玩家切换全屏/改分辨率导致原版 list_Monster 坐标或宽高变化，自动同步覆盖层布局
            if (_session != null && ReferenceEquals(_session.NativeList, nativeList))
            {
                SyncLayoutIfResized(_session);
            }

            ListItemRenderer renderer = nativeList.itemRenderer;
            if (renderer == null || ReferenceEquals(renderer, _lastSeenRenderer))
                return;

            if (nativeList.numChildren <= 0)
                return;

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
                _lastSeenRenderer = null;
            }
            catch (Exception ex)
            {
                Log.Warn("关闭选怪弹窗清理覆盖层失败：" + ex.Message);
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

            BattleLogic battle = TryGetBattleLogic();
            if (battle == null)
                return;

            int childCount = nativeList.numChildren;
            var originalButtons = new List<UIButton_MonsterItem>(childCount);
            var descriptors = new List<MonsterGroupingEngine.MonsterItemDescriptor>(childCount);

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

                originalButtons.Add(btn);
                descriptors.Add(new MonsterGroupingEngine.MonsterItemDescriptor(i, playerId, heroId, displayName, isMonster));
            }

            MonsterGroupingEngine.GroupingPlan plan =
                MonsterGroupingEngine.BuildPlan(descriptors, _cfg.EffectiveThreshold);

            if (!plan.ShouldGroup)
            {
                nativeList.visible = !IsHiddenByController(view);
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
                backWidget = CreateBackButtonWidget(originalButtons[0], nativeList.height, arrowTex);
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

                bool hasOrigLeftArrowX = view.com_LeftArrow != null && !view.com_LeftArrow.isDisposed;
                float origLeftArrowX = hasOrigLeftArrowX ? view.com_LeftArrow.x : 0f;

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
                    BaseListHeight = nativeList.height,
                    BaseColumnGap = nativeList.columnGap,
                    HasOrigLeftArrowX = hasOrigLeftArrowX,
                    OrigLeftArrowX = origLeftArrowX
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
                    nativeList.visible = !IsHiddenByController(view);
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
            session.BaseColumnGap = nl.columnGap;

            if (session.OverlayHost != null && !session.OverlayHost.isDisposed)
            {
                session.OverlayHost.SetSize(session.View.width, session.View.height);
            }

            if (session.IsInOverview)
            {
                if (session.View.com_LeftArrow != null && !session.View.com_LeftArrow.isDisposed)
                {
                    session.OrigLeftArrowX = session.View.com_LeftArrow.x;
                    session.HasOrigLeftArrowX = true;
                }
                RenderOverview(restoreScroll: true);
            }
            else if (session.CurrentCategoryHeroId.HasValue)
            {
                EnterCategory(session.CurrentCategoryHeroId.Value);
            }
        }

        private void RenderOverview(bool restoreScroll)
        {
            if (_session == null || _session.DisplayList == null || _session.DisplayList.isDisposed)
                return;

            GList displayList = _session.DisplayList;
            DetachAllChildrenWithoutDispose(displayList);
            _session.CurrentCategoryHeroId = null;

            if (_session.BackWidget != null && _session.BackWidget.Root != null && !_session.BackWidget.Root.isDisposed)
                _session.BackWidget.Root.visible = false;

            RestoreLeftArrowPosition(_session);

            displayList.SetXY(_session.BaseListX, _session.BaseListY);
            displayList.SetSize(_session.BaseListWidth, _session.BaseListHeight);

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

                float gap = _session.BaseColumnGap > 0f ? _session.BaseColumnGap : MinBackGap;
                int memberCount = 0;
                float contentWidth = 0f;

                for (int i = 0; i < targetGroup.Members.Count; i++)
                {
                    int origIdx = targetGroup.Members[i].OriginalIndex;
                    if (_session.ButtonByOriginalIndex.TryGetValue(origIdx, out UIButton_MonsterItem realBtn) &&
                        realBtn != null && !realBtn.isDisposed)
                    {
                        if (memberCount > 0) contentWidth += gap;
                        contentWidth += realBtn.width > 1f ? realBtn.width : 176f;
                        displayList.AddChild(realBtn);
                        memberCount++;
                    }
                }

                // 纯几何居中 Flex 行排版：
                // 一屏放得下时「返回按钮 + 右侧怪物」整体居中紧挨；超宽需滚动时自动贴左固定返回并启用横向滚动
                bool hasBack = _session.BackWidget != null && _session.BackWidget.Root != null && !_session.BackWidget.Root.isDisposed;
                float backW = hasBack ? _session.BackWidget.Root.width : 0f;
                float rightOffset = hasBack ? (backW + gap) : 0f;
                float maxListWidth = Math.Max(120f, _session.BaseListWidth - rightOffset);
                float totalNeeded = rightOffset + contentWidth;
                float startX = _session.BaseListX + Math.Max(0f, (_session.BaseListWidth - totalNeeded) * 0.5f);
                float listWidth = Math.Min(contentWidth + 2f, maxListWidth);

                if (hasBack)
                {
                    UIButton_MonsterItem sampleBtn = _session.ButtonByOriginalIndex[targetGroup.Members[0].OriginalIndex];
                    UpdateBackButtonMonsterIcon(_session.BackWidget, sampleBtn);

                    // 与原版列表顶部对齐，使左倾小怪与右侧怪物头像保持同一水平视觉带且完全避开底部黑条
                    _session.BackWidget.Root.SetXY(startX, _session.BaseListY);
                    _session.BackWidget.Root.visible = true;

                    // 左翻页箭头贴近固定返回按钮与滚动列表交界处
                    if (_session.View != null && _session.View.com_LeftArrow != null && !_session.View.com_LeftArrow.isDisposed)
                    {
                        _session.View.com_LeftArrow.x = startX + backW + 2f;
                    }
                }

                displayList.SetXY(startX + rightOffset, _session.BaseListY);
                displayList.SetSize(listWidth, _session.BaseListHeight);

                displayList.EnsureBoundsCorrect();
                if (displayList.scrollPane != null)
                {
                    displayList.scrollPane.SetPosX(0f, false);
                }

                UpdateNativeScrollArrows(_session);
            }
            catch (Exception ex)
            {
                Log.Warn("展开怪物类别视图失败，已回退原版列表：" + ex.Message);
                SafeRollbackSession();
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
            }
            catch (Exception ex)
            {
                Log.Warn("回滚原版列表时发生异常：" + ex.Message);
            }
        }

        private static void RestoreLeftArrowPosition(ActiveSession session)
        {
            if (session == null || !session.HasOrigLeftArrowX || session.View == null)
                return;

            if (session.View.com_LeftArrow != null && !session.View.com_LeftArrow.isDisposed)
            {
                session.View.com_LeftArrow.x = session.OrigLeftArrowX;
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
                    ApplyCategoryTitleStyle(handle.Card.txt_Name, group.FormatCategoryTitle(), handle.NativeTitleStyle);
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

            if (session.View.com_LeftArrow != null && !session.View.com_LeftArrow.isDisposed)
            {
                session.View.com_LeftArrow.visible = scrollable && pane.percX > 0.01f;
            }

            if (session.View.com_RightArrow != null && !session.View.com_RightArrow.isDisposed)
            {
                session.View.com_RightArrow.visible = scrollable && pane.percX < 0.99f;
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

            RestoreLeftArrowPosition(session);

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
                    nativeList.visible = !IsHiddenByController(session.View);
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

                    nativeList.visible = !IsHiddenByController(session.View);
                }
            }
        }

        private static void DisposeBackWidgetSafe(BackButtonWidget widget)
        {
            if (widget == null)
                return;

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
            }

            ApplyCategoryTitleStyle(card.txt_Name, group.FormatCategoryTitle(), nativeStyle);

            if (card.txt_Ordin != null)
                card.txt_Ordin.visible = false;

            card.data = null;
            return new CategoryCardHandle
            {
                Card = card,
                NativeTitleStyle = nativeStyle
            };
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
        /// 无框透明悬浮式「返回」控件（完全融入原版无框漂浮画风，并收束在底部黑条 Buff 区上方）：
        /// - 与右侧怪物立绘同水平高度的 0.8× 左倾 15° 小怪头像（UI.TextureLoader）；
        /// - 紧贴小怪左下角的白色弧形返回箭头 Icon；
        /// - 紧挨箭头右侧、沿用游戏原版字体与 SDF 描边粗细的清晰白色「返回」字样。
        /// </summary>
        private static BackButtonWidget CreateBackButtonWidget(
            UIButton_MonsterItem sampleBtn,
            float listHeight,
            NTexture arrowTexture)
        {
            float cardW = (sampleBtn != null && sampleBtn.width > 1f) ? sampleBtn.width : 176f;
            float cardH = (sampleBtn != null && sampleBtn.height > 1f) ? sampleBtn.height : (listHeight > 1f ? listHeight : 220f);

            // 将返回按钮高度收束在底部黑色 Buff 条上方，绝不侵入黑条
            float bodyBottomY = cardH * 0.74f;
            if (sampleBtn != null)
            {
                if (sampleBtn.list_buff != null && sampleBtn.list_buff.y > 40f)
                {
                    bodyBottomY = Math.Min(cardH, sampleBtn.list_buff.y - 6f);
                }
                else if (sampleBtn.txt_Name != null && sampleBtn.txt_Name.y > 20f)
                {
                    bodyBottomY = Math.Min(cardH, sampleBtn.txt_Name.y + sampleBtn.txt_Name.height + 28f);
                }
            }
            float widgetW = ClampFloat(cardW * 0.78f, 128f, 172f);
            float widgetH = Math.Max(120f, bodyBottomY);

            GComponent root = new GComponent();
            root.name = "cesium-pve-select-back-btn";
            root.SetSize(widgetW, widgetH);
            root.opaque = true; // 无可见底框，整个透明区域可点
            root.touchable = true;
            root.visible = false;

            float sampleIconW = (sampleBtn != null && sampleBtn.loader_Icon != null && sampleBtn.loader_Icon.width > 1f)
                ? sampleBtn.loader_Icon.width : 120f;
            float sampleIconH = (sampleBtn != null && sampleBtn.loader_Icon != null && sampleBtn.loader_Icon.height > 1f)
                ? sampleBtn.loader_Icon.height : 120f;
            float srcIconCenterY = widgetH * 0.38f;
            if (sampleBtn != null && sampleBtn.loader_Icon != null)
            {
                GLoader srcIcon = sampleBtn.loader_Icon;
                srcIconCenterY = srcIcon.y + sampleIconH * (0.5f - (srcIcon.pivotAsAnchor ? srcIcon.pivotY : 0f));
            }

            float maxIconDim = Math.Min(widgetW * 0.82f, widgetH * 0.68f);
            float fitScale = Math.Min(1f, maxIconDim / Math.Max(sampleIconW, sampleIconH));
            float iconBaseW = sampleIconW * fitScale;
            float iconBaseH = sampleIconH * fitScale;
            float visualIconH = iconBaseH * 0.80f;

            // 使用游戏原生 UI.TextureLoader 加载 Addressables 怪物头像（0.8×、左倾 15°、与右侧怪物齐平）
            GLoader monsterIcon = CreateGameTextureLoaderSafe();
            monsterIcon.SetSize(iconBaseW, iconBaseH);
            monsterIcon.SetPivot(0.5f, 0.5f, true);
            monsterIcon.SetScale(0.80f, 0.80f);
            monsterIcon.rotation = -15f;
            monsterIcon.SetXY(widgetW * 0.48f, srcIconCenterY);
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

            // 白色弧形返回箭头紧贴在小怪左下角，与「返回」文字组成紧凑整体且完全位于底部黑条上方
            float arrowSize = ClampFloat(Math.Min(widgetW, widgetH) * 0.38f, 44f, 62f);
            float arrowX = Math.Max(4f, widgetW * 0.08f);
            float arrowY = ClampFloat(srcIconCenterY + visualIconH * 0.24f, 20f, widgetH - arrowSize - 4f);

            GTextField srcName = sampleBtn != null ? sampleBtn.txt_Name : null;
            TextFormat srcFmt = srcName != null ? srcName.textFormat : null;
            float nativeStroke = ResolveSafeOutlineWidth(srcName);
            Color nativeStrokeColor = (srcName != null) ? srcName.strokeColor : new Color(0.06f, 0.09f, 0.18f, 1f);
            if (nativeStrokeColor.a < 0.05f)
            {
                nativeStrokeColor = (srcFmt != null && srcFmt.outlineColor.a > 0.05f)
                    ? srcFmt.outlineColor
                    : new Color(0.06f, 0.09f, 0.18f, 1f);
            }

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
                arrowFallback.align = AlignType.Center;
                arrowFallback.verticalAlign = VertAlignType.Middle;
                arrowFallback.touchable = false;
                TextFormat fbFmt = arrowFallback.textFormat;
                if (srcFmt != null && !string.IsNullOrEmpty(srcFmt.font))
                    fbFmt.font = srcFmt.font;
                fbFmt.size = 30;
                fbFmt.bold = true;
                fbFmt.color = Color.white;
                fbFmt.outline = nativeStroke;
                fbFmt.outlineColor = nativeStrokeColor;
                arrowFallback.textFormat = fbFmt;
                arrowFallback.color = Color.white;
                arrowFallback.stroke = nativeStroke;
                arrowFallback.strokeColor = nativeStrokeColor;
                arrowFallback.text = "↩";
                root.AddChild(arrowFallback);
            }

            // 「返回」标签通过 CopyFrom 完整复用原版 txt_Name 的 TMP SDF 字体/描边/阴影参数，确保清晰锐利无糊边
            GTextField label = new GTextField();
            label.touchable = false;
            label.autoSize = AutoSizeType.Both;
            label.align = AlignType.Left;
            label.verticalAlign = VertAlignType.Middle;

            TextFormat lblFmt = label.textFormat;
            if (srcFmt != null)
            {
                lblFmt.CopyFrom(srcFmt);
                lblFmt.size = srcFmt.size > 0 ? ClampInt(srcFmt.size, 18, 34) : 24;
            }
            else
            {
                lblFmt.size = 24;
                lblFmt.bold = true;
            }
            lblFmt.align = AlignType.Left;
            lblFmt.color = Color.white;
            lblFmt.outline = nativeStroke;
            lblFmt.outlineColor = nativeStrokeColor;
            label.textFormat = lblFmt;
            label.color = Color.white;
            label.stroke = nativeStroke;
            label.strokeColor = nativeStrokeColor;
            label.text = "返回";

            float labelX = arrowX + arrowSize - 4f;
            float labelY = arrowY + Math.Max(0f, (arrowSize - label.height) * 0.56f);
            label.SetXY(labelX, labelY);
            root.AddChild(label);

            // 若字号较大导致「返回」超出预设宽，自动撑宽返回区避免紧贴时碰到第一只怪
            float neededW = labelX + label.width + 6f;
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

        private static float ResolveSafeOutlineWidth(GTextField srcField)
        {
            if (srcField != null)
            {
                if (srcField.stroke > 0.001f)
                    return srcField.stroke;
                if (srcField.textFormat != null && srcField.textFormat.outline > 0.001f)
                    return srcField.textFormat.outline;
            }
            return FallbackOutlineWidth;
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
                snap.FormatColor = tf.color;
                snap.FormatOutline = tf.outline;
                snap.FormatOutlineColor = tf.outlineColor;
            }
            else
            {
                snap.FormatColor = src.color;
                snap.FormatOutline = src.stroke;
                snap.FormatOutlineColor = src.strokeColor;
            }

            string tplText = (templateField != null ? templateField.text : src.text) ?? string.Empty;
            snap.UsesNameTemplate = tplText.IndexOf("{name}", StringComparison.Ordinal) >= 0;
            return snap;
        }

        private void ApplyCategoryTitleStyle(GTextField field, string plainText, TitleStyleSnapshot nativeStyle)
        {
            if (field == null || nativeStyle == null)
                return;

            field.visible = true;

            Color targetColor = _cfg.HasCustomNameColor
                ? new Color(_cfg.NameColorR / 255f, _cfg.NameColorG / 255f, _cfg.NameColorB / 255f, 1f)
                : nativeStyle.Color;

            Color targetFormatColor = _cfg.HasCustomNameColor ? targetColor : nativeStyle.FormatColor;

            // 沿用原版 SDF 描边粗细（仅当原版完全无描边时使用安全小值 FallbackOutlineWidth），绝不强拉至 2f 吞噬白字芯
            float targetStroke = _cfg.HasCustomStrokeColor
                ? (nativeStyle.Stroke > 0.001f ? nativeStyle.Stroke : FallbackOutlineWidth)
                : nativeStyle.Stroke;
            Color targetStrokeColor = _cfg.HasCustomStrokeColor
                ? new Color(_cfg.StrokeColorR / 255f, _cfg.StrokeColorG / 255f, _cfg.StrokeColorB / 255f, 1f)
                : nativeStyle.StrokeColor;

            float targetFormatOutline = _cfg.HasCustomStrokeColor
                ? (nativeStyle.FormatOutline > 0.001f ? nativeStyle.FormatOutline : targetStroke)
                : nativeStyle.FormatOutline;
            Color targetFormatOutlineColor = _cfg.HasCustomStrokeColor
                ? targetStrokeColor
                : nativeStyle.FormatOutlineColor;

            TextFormat tf = field.textFormat;
            if (tf != null)
            {
                tf.color = targetFormatColor;
                tf.outline = targetFormatOutline;
                tf.outlineColor = targetFormatOutlineColor;
                field.textFormat = tf;
            }

            field.color = targetColor;
            field.stroke = targetStroke;
            field.strokeColor = targetStrokeColor;

            string content = (_cfg.HasCustomNameColor && field.UBBEnabled)
                ? ("[color=" + _cfg.EffectiveNameColorHex + "]" + plainText + "[/color]")
                : plainText;

            if (nativeStyle.UsesNameTemplate)
            {
                field.SetVar("name", content);
                field.FlushVars();
            }
            else
            {
                field.text = content;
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
            cloned.touchable = true;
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

        private static HashSet<long> ReadSelectedPlayerIds(BattleSelectMonsterWindow window)
        {
            var result = new HashSet<long>();
            if (window == null || FieldSelectedButtons == null)
                return result;

            RepeatedField<UIButton_MonsterItem> selected =
                FieldSelectedButtons.GetValue(window) as RepeatedField<UIButton_MonsterItem>;
            if (selected == null)
                return result;

            for (int i = 0; i < selected.Count; i++)
            {
                UIButton_MonsterItem btn = selected[i];
                if (btn != null && btn.data is long)
                {
                    result.Add((long)btn.data);
                }
            }

            return result;
        }

        private static void InvokeOnScrollItem(BattleSelectMonsterWindow window)
        {
            if (window == null || window.isDisposed || MethodOnScrollItem == null)
                return;

            MethodOnScrollItem.Invoke(window, null);
        }

        private static float ClampFloat(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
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
            tex.Unload(true);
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
