using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CesiumLoader.SDK.Gameplay;
using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Mods;
using CesiumLoader.SDK.Networking;
using Core.Scene;
using GameLogic;
using Tools;
using UI;

namespace DyingMessageMod
{
    public static class ModEntry
    {
        public static void Main()
        {
            SdkManifest.ExportSidecar();
            ModBase.Run(new DyingMessageController(), tag: "DyingMessage");
        }
    }

    /// <summary>
    /// 死亡讯息 v1.2.0：
    /// 通用触发源双级（扣血橙 Warning / 致死红 Error）纯色彩预警，红优先于橙；
    /// 覆盖手牌效果牌/自伤牌、棋盘存活队友、自伤主动技能、侦探随机事件斩杀线与二选一弹窗、动态地格陷阱及独立危险 Buff 横排栏，
    /// 自动结算畸变组件、筹码、狂暴/标记/易伤、各类持续与一次性减伤护盾、陷阱免疫、锁血与安全气囊。
    /// </summary>
    public sealed class DyingMessageController : ModBase
    {
        private const double ReconcileIntervalMs = 250.0;
        private const int MaxConsecutiveErrors = 3;

        private readonly DyingMessageConfig _cfg = new DyingMessageConfig();
        private readonly HandCardRedPresenter _cardPresenter = new HandCardRedPresenter();
        private DangerBuffBarPresenter _dangerBuffPresenter;
        private BoardTeammateRedPresenter _teammatePresenter;
        private BoardTrapLandRedPresenter _trapLandPresenter;

        private readonly Action<SceneType> _onSceneTypeChanged;
        private readonly Action _onRecycleCard;
        private readonly Action _onMarkSignalChanged;
        private readonly Action<bool, UIPanelType> _onReadyFight;
        private readonly Action<party.protocol.LandBuffsS2C, int, bool> _onLandBuffsS2C;
        private readonly Action<long, int, int> _onHeroHpChanged;
        private readonly Action<party.protocol.UpdateHeroAttrS2C> _onHeroAttrUpdated;
        private readonly Action<long, IReadOnlyList<party.model.CardInfo>> _onHandChanged;
        private readonly Action<long, int, int> _onEffectCardUsed;
        private readonly Action<long, int> _onSkillUsed;
        private readonly Action<long, int, int> _onQuickCardUsed;
        private readonly Action<long, int, int> _onDiceResult;
        private readonly Action<long, int, bool> _onMove;
        private readonly Action<long, int> _onRelicSelected;
        private readonly Action<long, IReadOnlyList<int>> _onRelicsSynced;
        private readonly Action<party.model.Battle, BattlePhase> _onBattlePhaseChanged;
        private readonly Action<RawActionEvent> _onRawAction;

        private Core.Scene.SceneManager _subscribedSceneManager;
        private CardSignal _subscribedCardSignal;
        private FightSignal _subscribedFightSignal;
        private Core.Mark.MarkSignal _subscribedMarkSignal;
        private IDisposable _landBuffsRpcSub;
        private bool _gameEventsHooked;
        private volatile bool _runtimeEnabled;
        private volatile bool _inBattleScene;
        private volatile bool _dirty;
        private DateTime _lastSyncUtc = DateTime.MinValue;
        private int _consecutiveErrors;
        private bool _circuitBroken;

        public override string Name => "死亡讯息";
        public override string Version => "1.2.0";
        public override string Author => "rekaime";
        public override string Description =>
            "隔壁家哥哥一滴血的时候吃汉堡，触发了畸变组件的效果牌扣血倒下了，你可千万别学他。";

        public DyingMessageController()
        {
            _onSceneTypeChanged = OnSceneTypeChanged;
            _onRecycleCard = OnRecycleCard;
            _onMarkSignalChanged = MarkDirty;
            _onReadyFight = OnReadyFight;
            _onLandBuffsS2C = OnLandBuffsS2C;
            _onHeroHpChanged = OnHeroHpChanged;
            _onHeroAttrUpdated = OnHeroAttrUpdated;
            _onHandChanged = OnHandChanged;
            _onEffectCardUsed = OnEffectCardUsed;
            _onSkillUsed = OnSkillUsed;
            _onQuickCardUsed = OnQuickCardUsed;
            _onDiceResult = OnDiceResult;
            _onMove = OnMove;
            _onRelicSelected = OnRelicSelected;
            _onRelicsSynced = OnRelicsSynced;
            _onBattlePhaseChanged = OnBattlePhaseChanged;
            _onRawAction = OnRawAction;
        }

        public override void OnInitialize()
        {
            if (Config != null)
            {
                DyingMessageConfig.PopulateDefaults(Config);
                Config.SaveIfDirty();
                _cfg.LoadFrom(Config);
            }
            _runtimeEnabled = _cfg.Enabled;

            _dangerBuffPresenter = new DangerBuffBarPresenter(_cardPresenter);
            _teammatePresenter = new BoardTeammateRedPresenter(Log);
            _trapLandPresenter = new BoardTrapLandRedPresenter(Log);
            ResetErrorCircuit();
            Context?.RegisterCleanup(CleanupAll);

            if (_cfg.Enabled)
            {
                ActivateRuntimeHooks();
            }

            Log.Info(string.Format(
                "死亡讯息 v{0} 已就绪（enabled={1}，致死红={2}，扣血橙={3}，手牌={4}，友伤={5}，主动技能={6}，地块={7}，状态={8}）。",
                Version,
                _cfg.Enabled,
                _cfg.EnableLethalAlert,
                _cfg.EnableDamageWarning,
                _cfg.EnableCardAlert,
                _cfg.EnableTeammateAlert,
                _cfg.EnableSkillAlert,
                _cfg.EnableTrapLandAlert,
                _cfg.EnableBuffAlert));
        }

        public override void OnConfigChanged()
        {
            try
            {
                if (Config != null)
                {
                    DyingMessageConfig.PopulateDefaults(Config);
                    Config.SaveIfDirty();
                    _cfg.LoadFrom(Config);
                }

                _runtimeEnabled = _cfg.Enabled;
                ResetErrorCircuit();

                if (!_cfg.Enabled)
                {
                    // 停用总开关时完整释放自建 Texture2D / NTexture / Material / Mesh 与全部事件钩子（重开时无损懒重建）
                    CleanupAll();
                    return;
                }

                ActivateRuntimeHooks();
                _dirty = true;
            }
            catch (Exception ex)
            {
                Log.Warn("重载配置失败：" + ex.Message);
            }
        }

        public override void OnUnload()
        {
            CleanupAll();
        }

        public override void OnUpdate()
        {
            // 大厅、停用或熔断态零开销门控
            if (!_runtimeEnabled || _circuitBroken)
                return;

            // 若初始化时尚未创建 SceneManager 单例，则在首次进战前延迟挂载
            if (_subscribedSceneManager == null)
            {
                TrySubscribeSceneManager();
                if (_subscribedSceneManager == null)
                {
                    if (!MatchRiskSnapshotReader.IsInBattleSceneSafe())
                        return;
                    _inBattleScene = true;
                    _dirty = true;
                }
            }

            if (!_inBattleScene)
                return;

            if (_subscribedCardSignal == null || _subscribedFightSignal == null || _subscribedMarkSignal == null)
            {
                TrySubscribeCardAndFightSignals();
            }

            try
            {
                DateTime nowUtc = DateTime.UtcNow;
                double elapsedMs = (nowUtc - _lastSyncUtc).TotalMilliseconds;
                // 兼容系统时钟回拨：elapsedMs < 0 时立即重同步并复位基准时间
                bool dueReconcile = _lastSyncUtc == DateTime.MinValue || elapsedMs < 0.0 || elapsedMs >= ReconcileIntervalMs;

                if (_dirty || dueReconcile)
                {
                    _dirty = false;
                    _lastSyncUtc = nowUtc;
                    EvaluateAndPresent();
                    _consecutiveErrors = 0;
                }
                else
                {
                    if (_teammatePresenter != null && _teammatePresenter.HasAnyFallbackActive)
                    {
                        _teammatePresenter.RefreshFallbackProjection();
                    }
                    if (_trapLandPresenter != null && _trapLandPresenter.HasAnyFallbackActive)
                    {
                        _trapLandPresenter.RefreshFallbackProjection();
                    }
                }
            }
            catch (Exception ex)
            {
                _consecutiveErrors++;
                ClearVisuals();
                if (_consecutiveErrors == 1)
                {
                    Log.Warn("局内风险刷新异常：" + ex.Message);
                }
                if (_consecutiveErrors >= MaxConsecutiveErrors)
                {
                    _circuitBroken = true;
                    Log.Warn(string.Format("连续发生 {0} 次刷新异常，已熔断本场监测（切场景或热重载配置后自动恢复）：{1}", _consecutiveErrors, ex.Message));
                }
            }
        }

        private void EvaluateAndPresent()
        {
            LiveMatchRiskFrame frame = MatchRiskSnapshotReader.TryCapture();
            if (!frame.InEligibleMatch || frame.Snapshot == null)
            {
                if (!MatchRiskSnapshotReader.IsInBattleSceneSafe())
                {
                    _inBattleScene = false;
                    DisposeSceneVisualResources();
                }
                else
                {
                    ClearVisuals();
                }
                return;
            }

            EvaluationOptions opt = new EvaluationOptions
            {
                EnableLethalRed = _cfg.EnableLethalAlert,
                EnableDamageWarning = _cfg.EnableDamageWarning,
                EnableCardRed = _cfg.EnableCardAlert,
                EnableTeammateRed = _cfg.EnableTeammateAlert,
                EnableSkillRed = _cfg.EnableSkillAlert,
                EnableTrapLandRed = _cfg.EnableTrapLandAlert,
                EnableBuffAlert = _cfg.EnableBuffAlert,
                TeammateRedOnlyOnMyTurn = true,
                TrapLandRedOnlyOnMyTurn = true,
                HandCardOnlyWhenUsable = true,
            };

            LethalEvaluationResult result = LethalSimulationEngine.Evaluate(frame.Snapshot, opt);

            _cardPresenter.Sync(
                frame.CardButtons,
                result,
                frame.SkillCom,
                frame.EventChoiceButtons);

            _dangerBuffPresenter?.Sync(
                frame.BattleInfoUi,
                frame.LiveSelfBuffsById,
                result);

            _teammatePresenter?.Sync(
                frame.TeammateCharacters,
                result);

            _trapLandPresenter?.Sync(
                frame.TrapLandUnits,
                result);
        }

        private void ActivateRuntimeHooks()
        {
            _runtimeEnabled = _cfg.Enabled;
            TrySubscribeSceneManager();
            _inBattleScene = MatchRiskSnapshotReader.IsInBattleSceneSafe();
            SubscribeGameEvents();
            TrySubscribeCardAndFightSignals();
            if (_inBattleScene)
            {
                _dirty = true;
            }
        }

        private void DeactivateRuntimeHooks()
        {
            _runtimeEnabled = false;
            UnsubscribeSceneManager();
            UnsubscribeCardAndFightSignals();
            UnsubscribeGameEvents();
            _inBattleScene = false;
            _dirty = false;
        }

        private void ResetErrorCircuit()
        {
            _consecutiveErrors = 0;
            _circuitBroken = false;
            _lastSyncUtc = DateTime.MinValue;
        }

        private void CleanupAll()
        {
            DeactivateRuntimeHooks();
            DisposeSceneVisualResources();
        }

        private void DisposeSceneVisualResources()
        {
            // 先解绑独立危险 Buff 栏对共享九宫格纹理的引用，再释放底层 Texture2D
            _dangerBuffPresenter?.ClearAll();
            _cardPresenter.DisposeSharedResources();
            _teammatePresenter?.ClearAll();
            _trapLandPresenter?.DisposeSharedResources();
        }

        private void ClearVisuals()
        {
            _dangerBuffPresenter?.ClearAll();
            _cardPresenter.ClearAll();
            _teammatePresenter?.ClearAll();
            _trapLandPresenter?.ClearAll();
        }

        private void TrySubscribeSceneManager()
        {
            if (_subscribedSceneManager != null)
                return;

            Core.Scene.SceneManager sm = TryGetSceneManagerSafe();
            if (sm == null || sm.currentType == null)
                return;

            sm.currentType.AddListener(_onSceneTypeChanged, false);
            _subscribedSceneManager = sm;
            _inBattleScene = sm.currentType.Value == SceneType.Battle;
        }

        private void UnsubscribeSceneManager()
        {
            if (_subscribedSceneManager == null)
                return;

            try
            {
                if (_subscribedSceneManager.currentType != null)
                {
                    _subscribedSceneManager.currentType.RemoveListener(_onSceneTypeChanged);
                }
            }
            catch
            {
                // 卸载期间容忍宿主单例已销毁
            }
            _subscribedSceneManager = null;
        }

        private void TrySubscribeCardAndFightSignals()
        {
            GameLogicManager glm = TryGetGameLogicManagerSafe();
            if (glm == null)
                return;

            if (glm.card != null && glm.card.signal != null)
            {
                CardSignal cs = glm.card.signal;
                if (!ReferenceEquals(_subscribedCardSignal, cs))
                {
                    if (_subscribedCardSignal != null)
                    {
                        try { _subscribedCardSignal.recycleCard?.RemoveListener(_onRecycleCard); } catch { }
                        _subscribedCardSignal = null;
                    }
                    if (cs.recycleCard != null)
                    {
                        cs.recycleCard.AddListener(_onRecycleCard);
                        _subscribedCardSignal = cs;
                    }
                }
            }

            if (glm.fight != null && glm.fight.signal != null)
            {
                FightSignal fs = glm.fight.signal;
                if (!ReferenceEquals(_subscribedFightSignal, fs))
                {
                    if (_subscribedFightSignal != null)
                    {
                        try { _subscribedFightSignal.readyFight?.RemoveListener(_onReadyFight); } catch { }
                        _subscribedFightSignal = null;
                    }
                    if (fs.readyFight != null)
                    {
                        fs.readyFight.AddListener(_onReadyFight);
                        _subscribedFightSignal = fs;
                    }
                }
            }

            if (glm.communicate != null && glm.communicate.MarkSignal != null)
            {
                Core.Mark.MarkSignal ms = glm.communicate.MarkSignal;
                if (!ReferenceEquals(_subscribedMarkSignal, ms))
                {
                    UnsubscribeMarkSignalOnly();
                    ms.MarkEnter?.AddListener(_onMarkSignalChanged);
                    ms.MarkExit?.AddListener(_onMarkSignalChanged);
                    ms.MarkHoverEnter?.AddListener(_onMarkSignalChanged);
                    ms.MarkHoverExit?.AddListener(_onMarkSignalChanged);
                    _subscribedMarkSignal = ms;
                }
            }
        }

        private void UnsubscribeMarkSignalOnly()
        {
            if (_subscribedMarkSignal == null)
                return;

            try { _subscribedMarkSignal.MarkEnter?.RemoveListener(_onMarkSignalChanged); } catch { }
            try { _subscribedMarkSignal.MarkExit?.RemoveListener(_onMarkSignalChanged); } catch { }
            try { _subscribedMarkSignal.MarkHoverEnter?.RemoveListener(_onMarkSignalChanged); } catch { }
            try { _subscribedMarkSignal.MarkHoverExit?.RemoveListener(_onMarkSignalChanged); } catch { }
            _subscribedMarkSignal = null;
        }

        private void UnsubscribeCardAndFightSignals()
        {
            UnsubscribeMarkSignalOnly();
            if (_subscribedCardSignal != null)
            {
                try
                {
                    _subscribedCardSignal.recycleCard?.RemoveListener(_onRecycleCard);
                }
                catch
                {
                }
                _subscribedCardSignal = null;
            }

            if (_subscribedFightSignal != null)
            {
                try
                {
                    _subscribedFightSignal.readyFight?.RemoveListener(_onReadyFight);
                }
                catch
                {
                }
                _subscribedFightSignal = null;
            }
        }

        private void SubscribeGameEvents()
        {
            if (_gameEventsHooked)
                return;

            // 显式启动 SDK 自动挂钩循环，确保所有 GameEvents 回调在独立启用本模组时实时派发
            GameEvents.StartAutoHook();
            GameEvents.HeroHpChanged += _onHeroHpChanged;
            GameEvents.HeroAttrUpdated += _onHeroAttrUpdated;
            GameEvents.HandChanged += _onHandChanged;
            GameEvents.EffectCardUsed += _onEffectCardUsed;
            GameEvents.SkillUsed += _onSkillUsed;
            GameEvents.QuickCardUsed += _onQuickCardUsed;
            GameEvents.DiceResult += _onDiceResult;
            GameEvents.Move += _onMove;
            GameEvents.RelicSelected += _onRelicSelected;
            GameEvents.RelicsSynced += _onRelicsSynced;
            GameEvents.BattlePhaseChanged += _onBattlePhaseChanged;
            GameEvents.RawAction += _onRawAction;
            TrySubscribeLandBuffsRpc();
            _gameEventsHooked = true;
        }

        private void UnsubscribeGameEvents()
        {
            DisposeLandBuffsRpcSub();
            if (!_gameEventsHooked)
                return;

            GameEvents.HeroHpChanged -= _onHeroHpChanged;
            GameEvents.HeroAttrUpdated -= _onHeroAttrUpdated;
            GameEvents.HandChanged -= _onHandChanged;
            GameEvents.EffectCardUsed -= _onEffectCardUsed;
            GameEvents.SkillUsed -= _onSkillUsed;
            GameEvents.QuickCardUsed -= _onQuickCardUsed;
            GameEvents.DiceResult -= _onDiceResult;
            GameEvents.Move -= _onMove;
            GameEvents.RelicSelected -= _onRelicSelected;
            GameEvents.RelicsSynced -= _onRelicsSynced;
            GameEvents.BattlePhaseChanged -= _onBattlePhaseChanged;
            GameEvents.RawAction -= _onRawAction;
            _gameEventsHooked = false;
        }

        private void TrySubscribeLandBuffsRpc()
        {
            if (_landBuffsRpcSub != null)
                return;

            try
            {
                _landBuffsRpcSub = RpcCallbackHub.Subscribe<Core.Net.LandBuffsS2CRPC, party.protocol.LandBuffsS2C>(
                    _onLandBuffsS2C,
                    "DyingMessage.LandBuffs");
            }
            catch
            {
                // 失败时仍由 250ms 周期巡检兜底同步 SummonLogic._landSummonDict
            }
        }

        private void DisposeLandBuffsRpcSub()
        {
            if (_landBuffsRpcSub == null)
                return;

            try
            {
                _landBuffsRpcSub.Dispose();
            }
            catch
            {
            }
            _landBuffsRpcSub = null;
        }

        private void OnSceneTypeChanged(SceneType sceneType)
        {
            bool enteringBattle = sceneType == SceneType.Battle;
            _inBattleScene = enteringBattle;
            ResetErrorCircuit();

            if (!enteringBattle)
            {
                _dirty = false;
                UnsubscribeCardAndFightSignals();
                DisposeSceneVisualResources();
            }
            else if (_runtimeEnabled)
            {
                TrySubscribeCardAndFightSignals();
                _dirty = true;
            }
        }

        private void OnRecycleCard()
        {
            // 手牌即将或刚归还 CardPool，同步剥离红罩防止 FightWindow 共池复用串红
            _cardPresenter.ClearAll();
            MarkDirty();
        }

        private void OnReadyFight(bool hideHandCard, UIPanelType panelType)
        {
            // 对齐宿主 HandCardPanel(203) / BattleInfoPanel(201) ReadyFight：仅在进入/退出 PK 战斗面板时按面板范围清理，避免无关单面板事件导致闪烁
            if (panelType != (UIPanelType)0 && panelType != (UIPanelType)201 && panelType != (UIPanelType)203)
                return;

            if (hideHandCard)
            {
                if (panelType == (UIPanelType)201)
                {
                    _dangerBuffPresenter?.ClearAll();
                }
                else if (panelType == (UIPanelType)203)
                {
                    _cardPresenter.ClearAll();
                    _teammatePresenter?.ClearAll();
                    _trapLandPresenter?.ClearAll();
                }
                else
                {
                    ClearVisuals();
                }
            }
            else
            {
                MarkDirty();
            }
        }

        private void MarkDirty()
        {
            if (_runtimeEnabled && _inBattleScene)
            {
                _dirty = true;
            }
        }

        private void OnHeroHpChanged(long playerId, int oldHp, int newHp) => MarkDirty();
        private void OnHeroAttrUpdated(party.protocol.UpdateHeroAttrS2C msg) => MarkDirty();
        private void OnHandChanged(long playerId, IReadOnlyList<party.model.CardInfo> cards) => MarkDirty();
        private void OnEffectCardUsed(long playerId, int cardId, int targetCount) => MarkDirty();
        private void OnSkillUsed(long playerId, int skillId) => MarkDirty();
        private void OnQuickCardUsed(long playerId, int cardId, int originalCardId) => MarkDirty();
        private void OnDiceResult(long playerId, int total, int move) => MarkDirty();
        private void OnMove(long playerId, int nodeId, bool forceDir) => MarkDirty();
        private void OnRelicSelected(long playerId, int relicId) => MarkDirty();
        private void OnRelicsSynced(long playerId, IReadOnlyList<int> relicIds) => MarkDirty();
        private void OnBattlePhaseChanged(party.model.Battle battle, BattlePhase phase) => MarkDirty();
        private void OnRawAction(RawActionEvent ev) => MarkDirty();
        private void OnLandBuffsS2C(party.protocol.LandBuffsS2C msg, int errId, bool isDispatch) => MarkDirty();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Core.Scene.SceneManager TryGetSceneManagerSafe()
        {
            return SimpleSingletonProvider<Core.Scene.SceneManager>.hasInstance
                ? SimpleSingletonProvider<Core.Scene.SceneManager>.inst
                : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GameLogicManager TryGetGameLogicManagerSafe()
        {
            return SimpleSingletonProvider<GameLogicManager>.hasInstance
                ? SimpleSingletonProvider<GameLogicManager>.inst
                : null;
        }
    }
}
