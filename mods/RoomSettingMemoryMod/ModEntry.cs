using System;
using System.Collections.Generic;
using System.Reflection;
using CesiumLoader.SDK;
using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Mods;
using CesiumLoader.SDK.Networking;
using Core.Net;
using GameLogic;
using party.model;
using party.protocol;
using Tools;
using UI;
using UnityEngine.SceneManagement;

namespace RoomSettingMemoryMod
{
    public static class ModEntry
    {
        public static void Main()
        {
            SdkManifest.ExportSidecar();
            ModBase.Run(new RoomSettingMemoryController(), tag: "RoomSettingMemory");
        }
    }

    /// <summary>
    /// 场景白名单隔离 + 选框能力前置校验 + 纯事件驱动（零轮询）的房间/匹配配置记忆器：
    /// 1) 开局记录：订阅 StartGameS2C / StartMatchS2C / MatchSuccessS2C，直接从权威服务端 Room / MatchData 按模式记录，
    ///    完全排除单人/练习/战役/新手/试玩模式，且不再依赖 RoomDefaultSetting；
    /// 2) 场景白名单隔离：Room* 字段仅在 RoomListPanel 存活期生效，Match* 字段仅在 MatchEntrancePanel / MatchPanel 存活期生效；
    ///    通过 UIManager.signal.showPanel + IBasePanel.onShown / onClose（覆盖 ReturnToLastPanel）离开即刻精确回滚；
    /// 3) 选框可编辑性与配置表前置校验：写入前逐项校验 BattleConfig.IsPractice / IsSingleGameModel、GameModeInfoConfigure
    ///    与 ChoosingTimeLimit.RoomsettingDict，不可编辑或缺失选框时 fail-closed 拒绝注入；
    /// 4) 热重载/卸载即时收束：关闭 enabled、关闭单个子项开关或卸载模组时立即按所有权回滚并注销事件。
    /// </summary>
    public sealed class RoomSettingMemoryController : ModBase
    {
        private const string ModId = "RoomSettingMemoryMod";
        private const int ExtremeDifficultyValue = 4;

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly FieldInfo FieldRoomDifficultyInit = typeof(RoomDefaultSetting).GetField("_roomDifficultyInitialized", PrivateInstance);
        private static readonly FieldInfo FieldRoomMapInit = typeof(RoomDefaultSetting).GetField("_roomMapInitialized", PrivateInstance);
        private static readonly FieldInfo FieldRoomThinkTimeInit = typeof(RoomDefaultSetting).GetField("_roomThinkTimeInitialized", PrivateInstance);
        private static readonly FieldInfo FieldRoomGameSpeedInit = typeof(RoomDefaultSetting).GetField("_roomGameSpeedInitialized", PrivateInstance);
        private static readonly FieldInfo FieldRoomUpgradeInit = typeof(RoomDefaultSetting).GetField("_roomUpgradeInitialized", PrivateInstance);
        private static readonly FieldInfo FieldRoomLabelInit = typeof(RoomDefaultSetting).GetField("_roomLabelInitialized", PrivateInstance);
        private static readonly FieldInfo FieldMatchDifficultyInit = typeof(RoomDefaultSetting).GetField("_matchDifficultyInitialized", PrivateInstance);
        private static readonly FieldInfo FieldMatchMapInit = typeof(RoomDefaultSetting).GetField("_matchMapInitialized", PrivateInstance);
        private static readonly FieldInfo FieldMatchGameModeInit = typeof(RoomDefaultSetting).GetField("_matchGameModeInitialized", PrivateInstance);

        private readonly MemoryConfig _cfg = new MemoryConfig();
        private readonly List<IDisposable> _rpcSubscriptions = new List<IDisposable>();
        private readonly InjectionTracker _tracker = new InjectionTracker();
        private MemoryState _state = new MemoryState();
        private string _stateFilePath = string.Empty;

        private bool _eventsSubscribed;
        private UIManager _subscribedUiManager;
        private IBasePanel _hookedRoomListPanel;
        private IBasePanel _hookedMatchEntrancePanel;
        private IBasePanel _hookedMatchPanel;

        private MemoryScope _activeScope = MemoryScope.None;
        private RoomDefaultSetting _trackedSetting;
        private int _lastAppliedRoomMode = -1;

        public override string Name => "记到起房间配置";
        public override string Version => "1.1.0";
        public override string Author => "rekaime";
        public override string Description => "记住你每个模式上次开局的难度、地图和房间规则，重启游戏也不用每次重选；不同模式分开记录互不打架，想自动填回哪些项全由你勾选。";

        public override void OnInitialize()
        {
            if (Config != null)
            {
                MemoryConfig.PopulateDefaults(Config);
                Config.SaveIfDirty();
                _cfg.LoadFrom(Config);
            }

            _stateFilePath = ResolveStateFilePath();
            _state = MemoryState.Load(_stateFilePath, Log);

            bool stateDirty = _state.PrunedStaleEntries;
            if (!_cfg.RememberRoomPassword && _state.ClearAllPasswords())
            {
                stateDirty = true;
            }
            if (stateDirty)
            {
                _state.Save(_stateFilePath, Log);
            }

            Context?.RegisterCleanup(CleanupAndTeardown);

            if (_cfg.Enabled)
            {
                SubscribeEvents();
                SyncScopeWithCurrentPanel(forceReapply: true);
            }

            Log.Info("记到起房间配置已就绪（enabled=" + _cfg.Enabled
                + "，房间模式记录 " + _state.RoomModes.Count
                + " 项，匹配模式记录 " + _state.MatchModes.Count + " 项）。");
        }

        public override void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!_cfg.Enabled) return;

            EnsureUiSignalHooked();
            SyncScopeWithCurrentPanel(forceReapply: false);
        }

        public override void OnConfigChanged()
        {
            if (Config == null) return;

            MemoryConfig.PopulateDefaults(Config);
            Config.SaveIfDirty();
            _cfg.LoadFrom(Config);

            if (!_cfg.RememberRoomPassword && _state.ClearAllPasswords())
            {
                _state.Save(_stateFilePath, Log);
            }

            if (!_cfg.Enabled)
            {
                ExitAllScopesAndRevert();
                UnsubscribeEvents();
                Log.Info("记到起房间配置已热重载关闭，已回滚当前会话注入并注销监听。");
                return;
            }

            // 仅关闭单个子项开关时，立即回滚对应已注入字段
            RoomDefaultSetting setting = TryGetRoomDefaultSetting();
            RevertTrackedFields(setting, ModePolicy.ComputeDisabledFieldsMask(_cfg));
            _lastAppliedRoomMode = -1;

            if (!_eventsSubscribed)
            {
                SubscribeEvents();
            }
            else
            {
                EnsureUiSignalHooked();
            }

            SyncScopeWithCurrentPanel(forceReapply: true);
            Log.Info("记到起房间配置已热重载（enabled=true）。");
        }

        public override void OnUnload()
        {
            CleanupAndTeardown();
        }

        private void CleanupAndTeardown()
        {
            ExitAllScopesAndRevert();
            UnsubscribeEvents();
        }

        // =====================================================================
        // 事件订阅、面板生命周期挂钩与清理
        // =====================================================================

        private void SubscribeEvents()
        {
            UnsubscribeEvents();
            EnsureUiSignalHooked();

            // 记录事件：仅在游戏真正开局 / 开始匹配时写入
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<StartGameS2CRPC, StartGameS2C>(OnStartGameS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<StartMatchS2CRPC, StartMatchS2C>(OnStartMatchS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<MatchSuccessS2CRPC, MatchSuccessS2C>(OnMatchSuccessS2C, ModId));

            // 恢复事件：仅在对应白名单面板存活期内按模式套用
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<QueryRoomS2CRPC, QueryRoomS2C>(OnQueryRoomS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<CreateMatchTeamS2CRPC, CreateMatchTeamS2C>(OnCreateMatchTeamS2C, ModId));

            _eventsSubscribed = true;
        }

        private void UnsubscribeEvents()
        {
            _eventsSubscribed = false;

            for (int i = 0; i < _rpcSubscriptions.Count; i++)
            {
                try { _rpcSubscriptions[i]?.Dispose(); }
                catch { }
            }
            _rpcSubscriptions.Clear();

            if (_subscribedUiManager != null)
            {
                try { _subscribedUiManager.signal?.showPanel?.RemoveListener(OnPanelShown); }
                catch { }
                _subscribedUiManager = null;
            }

            UnhookPanel(ref _hookedRoomListPanel, OnRoomListPanelShown, OnRoomListPanelClose);
            UnhookPanel(ref _hookedMatchEntrancePanel, OnMatchEntrancePanelShown, OnMatchEntrancePanelClose);
            UnhookPanel(ref _hookedMatchPanel, OnMatchPanelShown, OnMatchPanelClose);

            _activeScope = MemoryScope.None;
            _lastAppliedRoomMode = -1;
        }

        private void EnsureUiSignalHooked()
        {
            if (!_cfg.Enabled || !SimpleSingletonProvider<UIManager>.hasInstance) return;

            UIManager uiMgr = SimpleSingletonProvider<UIManager>.inst;
            if (uiMgr == null) return;

            if (!ReferenceEquals(uiMgr, _subscribedUiManager))
            {
                if (_subscribedUiManager != null)
                {
                    try { _subscribedUiManager.signal?.showPanel?.RemoveListener(OnPanelShown); }
                    catch { }
                }

                try
                {
                    uiMgr.signal?.showPanel?.AddListener(OnPanelShown);
                    _subscribedUiManager = uiMgr;
                }
                catch (Exception ex)
                {
                    Log.Warn("订阅 UIManager.signal.showPanel 失败：" + ex.Message);
                }
            }

            EnsurePanelHooked(uiMgr.currentPanel);
        }

        private void EnsurePanelHooked(IBasePanel panel)
        {
            if (panel == null) return;

            if (panel is RoomListPanel)
            {
                HookPanel(ref _hookedRoomListPanel, panel, OnRoomListPanelShown, OnRoomListPanelClose);
            }
            else if (panel is MatchEntrancePanel)
            {
                HookPanel(ref _hookedMatchEntrancePanel, panel, OnMatchEntrancePanelShown, OnMatchEntrancePanelClose);
            }
            else if (panel is MatchPanel)
            {
                HookPanel(ref _hookedMatchPanel, panel, OnMatchPanelShown, OnMatchPanelClose);
            }
        }

        private void HookPanel(ref IBasePanel slot, IBasePanel panel, System.Action onShown, System.Action onClose)
        {
            if (ReferenceEquals(slot, panel)) return;

            UnhookPanel(ref slot, onShown, onClose);
            try
            {
                panel.onShown?.AddListener(onShown);
                panel.onClose?.AddListener(onClose);
                slot = panel;
            }
            catch (Exception ex)
            {
                Log.Warn("订阅面板生命周期信号失败：" + ex.Message);
            }
        }

        private static void UnhookPanel(ref IBasePanel slot, System.Action onShown, System.Action onClose)
        {
            if (slot == null) return;

            try { slot.onShown?.RemoveListener(onShown); }
            catch { }
            try { slot.onClose?.RemoveListener(onClose); }
            catch { }
            slot = null;
        }

        // =====================================================================
        // 1. 白名单场景作用域状态机（进入注入，离开即刻回滚）
        // =====================================================================

        private void OnPanelShown(UIPanelType panelType)
        {
            if (!_cfg.Enabled) return;

            try
            {
                IBasePanel current = TryGetCurrentPanel();
                EnsurePanelHooked(current);

                MemoryScope targetScope = ModePolicy.ResolveScopeForPanelType((int)panelType);
                bool scopeChanged = _activeScope != targetScope;
                TransitionToScope(targetScope, panelType, forceReapply: scopeChanged);
            }
            catch (Exception ex)
            {
                Log.Warn("切换面板同步配置作用域失败：" + ex.Message);
            }
        }

        private void OnRoomListPanelShown()
        {
            if (!_cfg.Enabled) return;

            try
            {
                TransitionToScope(MemoryScope.CustomRoom, UIPanelType.RoomList, forceReapply: true);
            }
            catch (Exception ex)
            {
                Log.Warn("房间列表显示时同步配置失败：" + ex.Message);
            }
        }

        private void OnRoomListPanelClose()
        {
            try
            {
                ExitCustomRoomScope();
                if (_activeScope == MemoryScope.CustomRoom)
                {
                    _activeScope = MemoryScope.None;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("离开房间列表回滚配置失败：" + ex.Message);
            }
        }

        private void OnMatchEntrancePanelShown()
        {
            if (!_cfg.Enabled) return;

            try
            {
                TransitionToScope(MemoryScope.Match, UIPanelType.MatchEntrance, forceReapply: true);
            }
            catch (Exception ex)
            {
                Log.Warn("匹配入口显示时同步配置失败：" + ex.Message);
            }
        }

        private void OnMatchEntrancePanelClose()
        {
            try
            {
                ExitMatchScope();
                if (_activeScope == MemoryScope.Match)
                {
                    _activeScope = MemoryScope.None;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("离开匹配入口回滚配置失败：" + ex.Message);
            }
        }

        private void OnMatchPanelShown()
        {
            if (!_cfg.Enabled) return;

            try
            {
                TransitionToScope(MemoryScope.Match, UIPanelType.Match, forceReapply: true);
            }
            catch (Exception ex)
            {
                Log.Warn("匹配队伍面板显示时同步配置失败：" + ex.Message);
            }
        }

        private void OnMatchPanelClose()
        {
            try
            {
                ExitMatchScope();
                if (_activeScope == MemoryScope.Match)
                {
                    _activeScope = MemoryScope.None;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("离开匹配队伍面板回滚配置失败：" + ex.Message);
            }
        }

        private void SyncScopeWithCurrentPanel(bool forceReapply)
        {
            try
            {
                IBasePanel current = TryGetCurrentPanel();
                EnsurePanelHooked(current);

                if (current is RoomListPanel)
                {
                    TransitionToScope(MemoryScope.CustomRoom, UIPanelType.RoomList, forceReapply);
                }
                else if (current is MatchEntrancePanel)
                {
                    TransitionToScope(MemoryScope.Match, UIPanelType.MatchEntrance, forceReapply);
                }
                else if (current is MatchPanel)
                {
                    TransitionToScope(MemoryScope.Match, UIPanelType.Match, forceReapply);
                }
                else
                {
                    ExitAllScopesAndRevert();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("校验当前面板作用域失败：" + ex.Message);
            }
        }

        private void TransitionToScope(MemoryScope targetScope, UIPanelType panelType, bool forceReapply)
        {
            if (targetScope != MemoryScope.CustomRoom)
            {
                ExitCustomRoomScope();
            }
            if (targetScope != MemoryScope.Match)
            {
                ExitMatchScope();
            }

            _activeScope = targetScope;

            if (targetScope == MemoryScope.CustomRoom)
            {
                ApplyCurrentRoomListMode(forceReapply);
            }
            else if (targetScope == MemoryScope.Match)
            {
                if (panelType == UIPanelType.MatchEntrance)
                {
                    ApplyMatchEntranceDefaults();
                }
                else if (panelType == UIPanelType.Match)
                {
                    ApplyCurrentMatchPanelDefaults();
                }
            }
        }

        private void ExitCustomRoomScope()
        {
            RevertTrackedFields(TryGetRoomDefaultSetting(), InjectedSettingField.AllRoom);
            _lastAppliedRoomMode = -1;
        }

        private void ExitMatchScope()
        {
            RevertTrackedFields(TryGetRoomDefaultSetting(), InjectedSettingField.AllMatch);
        }

        private void ExitAllScopesAndRevert()
        {
            RevertTrackedFields(TryGetRoomDefaultSetting(), InjectedSettingField.All);
            _activeScope = MemoryScope.None;
            _lastAppliedRoomMode = -1;
        }

        // =====================================================================
        // 2. 开局记录（直接读权威服务端 Room / MatchData，排除一切单人/不可编辑模式）
        // =====================================================================

        private void OnStartGameS2C(StartGameS2C model, int errId, bool isDispatch)
        {
            if (!_cfg.Enabled || errId != 0) return;

            try
            {
                if (IsSpectatingOrReplay()) return;

                Room room = model?.Room ?? TryGetCurrentRoom();
                if (room == null || room.MapType <= 0) return;
                if (IsSingleOrPracticeMode(room.MapType)) return;

                // 匹配对局走 Match 记录，避免与自定义房间混记
                if (room.IsMatchRoom || (room.MatchTeamIds != null && room.MatchTeamIds.Count > 0))
                {
                    RecordMatchFromValues(room.MapType, room.MapId, room.Difficulty);
                    return;
                }

                if (_cfg.RecordOnlyAsHost)
                {
                    long myId = TryGetMyPlayerId();
                    if (myId <= 0 || room.MasterId != myId) return;
                }

                RecordRoomOnGameStart(room);
            }
            catch (Exception ex)
            {
                Log.Warn("记录自定义房间开局配置失败：" + ex.Message);
            }
        }

        private void OnStartMatchS2C(StartMatchS2C model, int errId, bool isDispatch)
        {
            if (!_cfg.Enabled || errId != 0) return;

            try
            {
                if (IsSpectatingOrReplay()) return;

                MatchData matchData = TryGetMatchData();
                if (matchData == null) return;

                int mode = (int)matchData.GetCurMapMode();
                if (mode <= 0 || IsSingleOrPracticeMode(mode)) return;

                RecordMatchFromValues(mode, matchData.MatchMapId, matchData.MatchDifficulty);
            }
            catch (Exception ex)
            {
                Log.Warn("记录开始匹配配置失败：" + ex.Message);
            }
        }

        private void OnMatchSuccessS2C(MatchSuccessS2C model, int errId, bool isDispatch)
        {
            if (!_cfg.Enabled || errId != 0) return;

            try
            {
                if (IsSpectatingOrReplay()) return;

                Room room = model?.Room;
                if (room != null && room.MapType > 0)
                {
                    if (IsSingleOrPracticeMode(room.MapType)) return;
                    RecordMatchFromValues(room.MapType, room.MapId, room.Difficulty);
                    return;
                }

                MatchData matchData = TryGetMatchData();
                if (matchData == null) return;

                int mode = (int)matchData.GetCurMapMode();
                if (mode > 0 && !IsSingleOrPracticeMode(mode))
                {
                    RecordMatchFromValues(mode, matchData.MatchMapId, matchData.MatchDifficulty);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("记录匹配成功配置失败：" + ex.Message);
            }
        }

        private void RecordRoomOnGameStart(Room room)
        {
            int mode = room.MapType;
            RoomSettingCapabilities caps = EvaluateRoomCapabilities(mode);
            if (!caps.IsEditable) return;

            RoomModeMemory mem = _state.GetOrCreateRoomMode(mode);
            bool dirty = false;

            if (_cfg.RememberRoomDifficulty && caps.HasDifficulty && room.Difficulty >= 0)
            {
                if (!mem.HasDifficulty || mem.Difficulty != room.Difficulty)
                {
                    mem.HasDifficulty = true;
                    mem.Difficulty = room.Difficulty;
                    dirty = true;
                }
                if (!_state.HasLastRoomDifficulty || _state.LastRoomDifficulty != room.Difficulty)
                {
                    _state.HasLastRoomDifficulty = true;
                    _state.LastRoomDifficulty = room.Difficulty;
                    dirty = true;
                }
            }

            if (_cfg.RememberRoomMap && caps.HasMap && room.MapId > 0)
            {
                if (!mem.HasMapId || mem.MapId != room.MapId)
                {
                    mem.HasMapId = true;
                    mem.MapId = room.MapId;
                    dirty = true;
                }
            }

            if (_cfg.RememberRoomThinkTime && caps.HasChoosingTime
                && TryResolveThinkTimeIndex(room.TimePlan, out int thinkTimeIdx))
            {
                if (!mem.HasThinkTimeIndex || mem.ThinkTimeIndex != thinkTimeIdx)
                {
                    mem.HasThinkTimeIndex = true;
                    mem.ThinkTimeIndex = thinkTimeIdx;
                    dirty = true;
                }
            }

            if (_cfg.RememberRoomGameSpeed && caps.HasGameSpeed
                && TryResolveGameSpeedIndex(room.SpeedType, out int gameSpeedIdx))
            {
                if (!mem.HasGameSpeedIndex || mem.GameSpeedIndex != gameSpeedIdx)
                {
                    mem.HasGameSpeedIndex = true;
                    mem.GameSpeedIndex = gameSpeedIdx;
                    dirty = true;
                }
            }

            if (_cfg.RememberRoomUpgrade && caps.HasUpgrade
                && TryResolveUpgradeIndex(mode, room.UpgradePlan, out int upgradeIdx))
            {
                if (!mem.HasUpgradeIndex || mem.UpgradeIndex != upgradeIdx)
                {
                    mem.HasUpgradeIndex = true;
                    mem.UpgradeIndex = upgradeIdx;
                    dirty = true;
                }
            }

            if (_cfg.RememberRoomLabel && caps.HasLabel && room.RoomLabel >= 0)
            {
                if (!mem.HasLabelIndex || mem.LabelIndex != room.RoomLabel)
                {
                    mem.HasLabelIndex = true;
                    mem.LabelIndex = room.RoomLabel;
                    dirty = true;
                }
            }

            if (_cfg.RememberRoomPassword && caps.HasPassword)
            {
                string pwd = room.Pwd ?? string.Empty;
                if (!mem.HasPassword || !string.Equals(mem.Password, pwd, StringComparison.Ordinal))
                {
                    mem.HasPassword = true;
                    mem.Password = pwd;
                    dirty = true;
                }
            }

            _lastAppliedRoomMode = -1;

            if (dirty)
            {
                _state.Save(_stateFilePath, Log);
                Log.Info("已记录自定义房间开局配置：模式=" + (MapModeType)mode + "，难度=" + room.Difficulty + "，地图=" + room.MapId);
            }
        }

        private void RecordMatchFromValues(int mode, int mapId, int difficulty)
        {
            if (!IsSupportedMatchModeForRecord(mode)) return;

            MatchModeMemory mem = _state.GetOrCreateMatchMode(mode);
            bool isPve = IsMultiplayerPveMode(mode);
            bool dirty = false;

            if (isPve)
            {
                if (!_state.HasLastPveMatchMode || _state.LastPveMatchMode != mode)
                {
                    _state.HasLastPveMatchMode = true;
                    _state.LastPveMatchMode = mode;
                    dirty = true;
                }

                if (_cfg.RememberMatchDifficulty && difficulty >= 0)
                {
                    if (!mem.HasDifficulty || mem.Difficulty != difficulty)
                    {
                        mem.HasDifficulty = true;
                        mem.Difficulty = difficulty;
                        dirty = true;
                    }
                    if (!_state.HasLastMatchDifficulty || _state.LastMatchDifficulty != difficulty)
                    {
                        _state.HasLastMatchDifficulty = true;
                        _state.LastMatchDifficulty = difficulty;
                        dirty = true;
                    }
                }
            }
            else if (_cfg.RememberMatchGameMode)
            {
                if (!_state.HasLastPvpMatchMode || _state.LastPvpMatchMode != mode)
                {
                    _state.HasLastPvpMatchMode = true;
                    _state.LastPvpMatchMode = mode;
                    dirty = true;
                }
            }

            if (_cfg.RememberMatchMap && mapId > 0)
            {
                bool isExtreme = isPve && difficulty == ExtremeDifficultyValue;
                if (!mem.HasMap || mem.MapId != mapId || mem.IsExtreme != isExtreme)
                {
                    mem.HasMap = true;
                    mem.MapId = mapId;
                    mem.IsExtreme = isExtreme;
                    dirty = true;
                }
            }

            if (dirty)
            {
                _state.Save(_stateFilePath, Log);
                Log.Info("已记录匹配开局配置：模式=" + (MapModeType)mode + "，难度=" + difficulty + "，地图=" + mapId);
            }
        }

        // =====================================================================
        // 3. 白名单场景内注入（RoomList / MatchEntrance / Match）
        // =====================================================================

        private void OnQueryRoomS2C(QueryRoomS2C model, int errId, bool isDispatch)
        {
            if (!_cfg.Enabled || errId != 0) return;

            try
            {
                EnsureUiSignalHooked();

                // 严格校验前台确实是 RoomListPanel，封死离页后延迟回包污染其他场景的竞态
                if (!IsCurrentPanelRoomList())
                {
                    ExitCustomRoomScope();
                    return;
                }

                _activeScope = MemoryScope.CustomRoom;
                ApplyCurrentRoomListMode(forceReapply: false);
            }
            catch (Exception ex)
            {
                Log.Warn("房间列表切换模式自动载入配置失败：" + ex.Message);
            }
        }

        private void OnCreateMatchTeamS2C(CreateMatchTeamS2C model, int errId, bool isDispatch)
        {
            if (!_cfg.Enabled || errId != 0) return;

            try
            {
                EnsureUiSignalHooked();
                if (!IsCurrentPanelMatchScope()) return;

                MatchTeamInfo team = model?.Team;
                if (team == null) return;

                int mode = (int)team.Mode;
                if (!IsSupportedMatchModeForRecord(mode)) return;

                _activeScope = MemoryScope.Match;

                bool isPve = IsMultiplayerPveMode(mode);
                bool hasModeMem = _state.MatchModes.TryGetValue(mode, out MatchModeMemory mem);
                bool hasFallbackDifficulty = !hasModeMem && isPve && _cfg.RememberMatchDifficulty
                    && _state.HasLastMatchDifficulty && _state.LastMatchDifficulty >= 0;

                RoomDefaultSetting setting = TryGetRoomDefaultSetting();
                if (!hasModeMem)
                {
                    if (setting != null)
                    {
                        EnsureTrackedSettingInstance(setting);
                        RevertTrackedFields(setting, InjectedSettingField.MatchMap);
                        if (hasFallbackDifficulty)
                        {
                            InjectMatchDifficulty(setting, _state.LastMatchDifficulty);
                        }
                        else
                        {
                            RevertTrackedFields(setting, InjectedSettingField.MatchDifficulty);
                        }
                    }
                    if (!hasFallbackDifficulty) return;
                }
                else if (setting != null)
                {
                    ApplyMatchModeToDefaultSetting(setting, mode, mem);
                }

                // 仅在确认自己是队长（fail-closed）、单人建队且队伍尚未进入匹配/对局态时，自动同步合法地图/难度。
                // 注意：RpcCallbackHub 先调模组 Observer 再调游戏原版回调，此时 matchData._matchStatus 尚未由 UpdateMatchInfo 更新，
                // 因此必须校验回包自身的 team.State（>=2 表示已匹配中/对局中），绝不可读尚未刷新的 matchData.IsVailOperate()。
                long myId = TryGetMyPlayerId();
                if (myId <= 0 || team.LeaderId != myId) return;
                if (team.Players != null && team.Players.Count > 1) return;
                if ((int)team.State >= 2) return;

                MatchLogic matchLogic = TryGetMatchLogic();
                MatchData matchData = matchLogic?.matchData;
                if (matchLogic == null || matchData == null) return;

                int targetMapId = team.MapId;
                int targetDifficulty = team.Difficulty;

                if (hasModeMem && _cfg.RememberMatchMap && mem.HasMap && mem.MapId > 0)
                {
                    ValueTuple<int, int> resolved = matchData.GetDefaultMapInfo(mode);
                    if (resolved.Item1 > 0 && resolved.Item1 == mem.MapId)
                    {
                        targetMapId = resolved.Item1;
                        if (isPve)
                        {
                            if (mem.IsExtreme)
                            {
                                targetDifficulty = resolved.Item2;
                            }
                            else if (_cfg.RememberMatchDifficulty && mem.HasDifficulty)
                            {
                                targetDifficulty = resolved.Item2;
                            }
                            else if (targetDifficulty == ExtremeDifficultyValue)
                            {
                                targetDifficulty = resolved.Item2;
                            }
                        }
                    }
                }
                else if (isPve && _cfg.RememberMatchDifficulty)
                {
                    int desiredDifficulty = (hasModeMem && mem.HasDifficulty && mem.Difficulty >= 0)
                        ? mem.Difficulty
                        : (_state.HasLastMatchDifficulty && _state.LastMatchDifficulty >= 0 ? _state.LastMatchDifficulty : -1);

                    if (desiredDifficulty >= 0
                        && team.Difficulty != ExtremeDifficultyValue
                        && CanApplyMatchDifficulty(matchData, team.MapId, desiredDifficulty))
                    {
                        targetDifficulty = desiredDifficulty;
                    }
                }

                if (targetMapId == team.MapId && targetDifficulty == team.Difficulty) return;
                if (isPve && !IsDifficultyUnlocked(targetDifficulty)) return;

                matchLogic.RequestChangeMatchTeamC2S((MapModeType)mode, targetMapId, targetDifficulty, team.Id);
                Log.Info("已为匹配模式 " + (MapModeType)mode + " 载入上次开局配置：地图=" + targetMapId + "，难度=" + targetDifficulty);
            }
            catch (Exception ex)
            {
                Log.Warn("进入匹配队伍同步模式配置失败：" + ex.Message);
            }
        }

        private void ApplyCurrentRoomListMode(bool forceReapply)
        {
            if (!IsCurrentPanelRoomList())
            {
                ExitCustomRoomScope();
                return;
            }

            RoomListLogic roomList = TryGetRoomListLogic();
            RoomDefaultSetting setting = TryGetRoomDefaultSetting();
            if (roomList == null || setting == null) return;

            EnsureTrackedSettingInstance(setting);

            int mode = roomList.mapModeType;
            RoomSettingCapabilities caps = EvaluateRoomCapabilities(mode);
            if (!caps.IsEditable)
            {
                // 不可编辑/单人/缺配置模式：立即回滚此前房间注入，绝不塞入意外数据
                RevertTrackedFields(setting, InjectedSettingField.AllRoom);
                _lastAppliedRoomMode = -1;
                return;
            }

            if (!forceReapply && mode == _lastAppliedRoomMode) return;
            _lastAppliedRoomMode = mode;

            // 先回滚该模式不支持的选框或用户关闭的子开关
            InjectedSettingField cleanupMask = ModePolicy.ComputeUnsupportedRoomFieldsMask(caps)
                | (ModePolicy.ComputeDisabledFieldsMask(_cfg) & InjectedSettingField.AllRoom);
            RevertTrackedFields(setting, cleanupMask);

            if (!_state.RoomModes.TryGetValue(mode, out RoomModeMemory mem))
            {
                // 切到未记录过的新可编辑模式：先清掉其他模式的地图/规则/密码注入，仅在支持难度选框时按预期回退上局难度
                RevertTrackedFields(setting, InjectedSettingField.AllRoom & ~InjectedSettingField.RoomDifficulty);

                if (caps.HasDifficulty && _cfg.RememberRoomDifficulty
                    && _state.HasLastRoomDifficulty && _state.LastRoomDifficulty >= 0
                    && IsDifficultyUnlocked(_state.LastRoomDifficulty))
                {
                    InjectRoomDifficulty(setting, _state.LastRoomDifficulty);
                    Log.Info("新房间模式 " + (MapModeType)mode + " 暂无独立记录，已沿用上局难度=" + _state.LastRoomDifficulty + "（不支持时将自动降级默认难度）。");
                }
                else
                {
                    RevertTrackedFields(setting, InjectedSettingField.RoomDifficulty);
                }
                return;
            }

            int applied = 0;

            if (caps.HasDifficulty && _cfg.RememberRoomDifficulty)
            {
                if (mem.HasDifficulty && mem.Difficulty >= 0 && IsDifficultyUnlocked(mem.Difficulty))
                {
                    InjectRoomDifficulty(setting, mem.Difficulty);
                    applied++;
                }
                else if (_state.HasLastRoomDifficulty && _state.LastRoomDifficulty >= 0
                    && IsDifficultyUnlocked(_state.LastRoomDifficulty))
                {
                    InjectRoomDifficulty(setting, _state.LastRoomDifficulty);
                    applied++;
                }
                else
                {
                    RevertTrackedFields(setting, InjectedSettingField.RoomDifficulty);
                }
            }

            if (caps.HasMap && _cfg.RememberRoomMap)
            {
                if (mem.HasMapId && mem.MapId > 0)
                {
                    InjectRoomMapId(setting, mem.MapId);
                    applied++;
                }
                else
                {
                    RevertTrackedFields(setting, InjectedSettingField.RoomMapId);
                }
            }

            if (caps.HasChoosingTime && _cfg.RememberRoomThinkTime)
            {
                if (mem.HasThinkTimeIndex && mem.ThinkTimeIndex >= 0)
                {
                    InjectRoomThinkTime(setting, mem.ThinkTimeIndex);
                    applied++;
                }
                else
                {
                    RevertTrackedFields(setting, InjectedSettingField.RoomThinkTime);
                }
            }

            if (caps.HasGameSpeed && _cfg.RememberRoomGameSpeed)
            {
                if (mem.HasGameSpeedIndex && mem.GameSpeedIndex >= 0)
                {
                    InjectRoomGameSpeed(setting, mem.GameSpeedIndex);
                    applied++;
                }
                else
                {
                    RevertTrackedFields(setting, InjectedSettingField.RoomGameSpeed);
                }
            }

            if (caps.HasUpgrade && _cfg.RememberRoomUpgrade)
            {
                if (mem.HasUpgradeIndex && mem.UpgradeIndex >= 0)
                {
                    InjectRoomUpgrade(setting, mem.UpgradeIndex);
                    applied++;
                }
                else
                {
                    RevertTrackedFields(setting, InjectedSettingField.RoomUpgrade);
                }
            }

            if (caps.HasLabel && _cfg.RememberRoomLabel)
            {
                if (mem.HasLabelIndex && mem.LabelIndex >= 0)
                {
                    InjectRoomLabel(setting, mem.LabelIndex);
                    applied++;
                }
                else
                {
                    RevertTrackedFields(setting, InjectedSettingField.RoomLabel);
                }
            }

            if (caps.HasPassword && _cfg.RememberRoomPassword)
            {
                if (mem.HasPassword)
                {
                    InjectRoomPassword(setting, mem.Password ?? string.Empty);
                    applied++;
                }
                else
                {
                    RevertTrackedFields(setting, InjectedSettingField.RoomPassword);
                }
            }

            if (applied > 0)
            {
                Log.Info("已为房间模式 " + (MapModeType)mode + " 载入 " + applied + " 项上次开局配置。");
            }
        }

        private void ApplyMatchEntranceDefaults()
        {
            if (!IsCurrentPanelMatchScope()) return;

            RoomDefaultSetting setting = TryGetRoomDefaultSetting();
            if (setting == null) return;
            EnsureTrackedSettingInstance(setting);

            if (_cfg.RememberMatchGameMode && _state.HasLastPvpMatchMode
                && IsEditablePvpMatchModeForApply(_state.LastPvpMatchMode))
            {
                InjectMatchGameMode(setting, _state.LastPvpMatchMode);
            }
            else
            {
                RevertTrackedFields(setting, InjectedSettingField.MatchGameMode);
            }

            if (_state.HasLastPveMatchMode
                && IsSupportedMatchModeForRecord(_state.LastPveMatchMode)
                && _state.MatchModes.TryGetValue(_state.LastPveMatchMode, out MatchModeMemory pveMem))
            {
                ApplyMatchModeToDefaultSetting(setting, _state.LastPveMatchMode, pveMem);
            }
            else if (_cfg.RememberMatchDifficulty && _state.HasLastMatchDifficulty && _state.LastMatchDifficulty >= 0)
            {
                InjectMatchDifficulty(setting, _state.LastMatchDifficulty);
                RevertTrackedFields(setting, InjectedSettingField.MatchMap);
            }
            else
            {
                RevertTrackedFields(setting, InjectedSettingField.MatchDifficulty | InjectedSettingField.MatchMap);
            }
        }

        private void ApplyCurrentMatchPanelDefaults()
        {
            if (!IsCurrentPanelMatchScope()) return;

            RoomDefaultSetting setting = TryGetRoomDefaultSetting();
            MatchData matchData = TryGetMatchData();
            if (setting == null || matchData == null) return;
            EnsureTrackedSettingInstance(setting);

            int mode = (int)matchData.GetCurMapMode();
            if (!IsSupportedMatchModeForRecord(mode))
            {
                RevertTrackedFields(setting, InjectedSettingField.AllMatch);
                return;
            }

            if (_cfg.RememberMatchGameMode && IsEditablePvpMatchModeForApply(mode))
            {
                InjectMatchGameMode(setting, mode);
            }

            if (_state.MatchModes.TryGetValue(mode, out MatchModeMemory mem))
            {
                ApplyMatchModeToDefaultSetting(setting, mode, mem);
            }
            else if (IsMultiplayerPveMode(mode) && _cfg.RememberMatchDifficulty
                && _state.HasLastMatchDifficulty && _state.LastMatchDifficulty >= 0)
            {
                InjectMatchDifficulty(setting, _state.LastMatchDifficulty);
                RevertTrackedFields(setting, InjectedSettingField.MatchMap);
            }
        }

        private void ApplyMatchModeToDefaultSetting(RoomDefaultSetting setting, int mode, MatchModeMemory mem)
        {
            EnsureTrackedSettingInstance(setting);

            if (IsMultiplayerPveMode(mode) && _cfg.RememberMatchDifficulty && mem.HasDifficulty && mem.Difficulty >= 0)
            {
                InjectMatchDifficulty(setting, mem.Difficulty);
            }
            else
            {
                RevertTrackedFields(setting, InjectedSettingField.MatchDifficulty);
            }

            if (_cfg.RememberMatchMap && mem.HasMap && mem.MapId > 0)
            {
                InjectMatchMap(setting, mem.MapId, mem.IsExtreme);
            }
            else
            {
                RevertTrackedFields(setting, InjectedSettingField.MatchMap);
            }
        }

        // =====================================================================
        // 4. 受追踪的注入与按所有权精确回滚
        // =====================================================================

        private void EnsureTrackedSettingInstance(RoomDefaultSetting setting)
        {
            if (setting == null) return;
            if (!ReferenceEquals(_trackedSetting, setting))
            {
                _tracker.Reset();
                _trackedSetting = setting;
                _lastAppliedRoomMode = -1;
            }
        }

        private void InjectRoomDifficulty(RoomDefaultSetting setting, int difficulty)
        {
            setting.UpdateRoomDifficulty(difficulty);
            _tracker.MarkRoomDifficulty(difficulty);
        }

        private void InjectRoomMapId(RoomDefaultSetting setting, int mapId)
        {
            setting.UpdateRoomMapId(mapId);
            _tracker.MarkRoomMapId(mapId);
        }

        private void InjectRoomThinkTime(RoomDefaultSetting setting, int index)
        {
            setting.UpdateRoomThinkTimeIndex(index);
            _tracker.MarkRoomThinkTime(index);
        }

        private void InjectRoomGameSpeed(RoomDefaultSetting setting, int index)
        {
            setting.UpdateRoomGameSpeedIndex(index);
            _tracker.MarkRoomGameSpeed(index);
        }

        private void InjectRoomUpgrade(RoomDefaultSetting setting, int index)
        {
            setting.UpdateRoomUpgradeIndex(index);
            _tracker.MarkRoomUpgrade(index);
        }

        private void InjectRoomLabel(RoomDefaultSetting setting, int index)
        {
            setting.UpdateRoomLabelIndex(index);
            _tracker.MarkRoomLabel(index);
        }

        private void InjectRoomPassword(RoomDefaultSetting setting, string password)
        {
            string value = password ?? string.Empty;
            setting.UpdateRoomPassword(value);
            _tracker.MarkRoomPassword(value);
        }

        private void InjectMatchDifficulty(RoomDefaultSetting setting, int difficulty)
        {
            setting.UpdateMatchDifficulty(difficulty);
            _tracker.MarkMatchDifficulty(difficulty);
        }

        private void InjectMatchMap(RoomDefaultSetting setting, int mapId, bool isExtreme)
        {
            setting.UpdateMatchMap(mapId, isExtreme);
            _tracker.MarkMatchMap(mapId, isExtreme);
        }

        private void InjectMatchGameMode(RoomDefaultSetting setting, int mode)
        {
            setting.UpdateMatchGameMode((MapModeType)mode);
            _tracker.MarkMatchGameMode(mode);
        }

        private void RevertTrackedFields(RoomDefaultSetting setting, InjectedSettingField targetMask)
        {
            if (targetMask == InjectedSettingField.None || _tracker.ActiveMask == InjectedSettingField.None)
            {
                return;
            }

            if (setting == null)
            {
                if ((targetMask & InjectedSettingField.All) == InjectedSettingField.All)
                {
                    _tracker.Reset();
                    _trackedSetting = null;
                    _lastAppliedRoomMode = -1;
                }
                return;
            }

            if (!ReferenceEquals(_trackedSetting, setting))
            {
                // 登出重登或控制器重建导致 RoomDefaultSetting 换了新实例：直接清空旧实例追踪，不误碰新实例
                _tracker.Reset();
                _trackedSetting = setting;
                _lastAppliedRoomMode = -1;
                return;
            }

            if (_tracker.ConsumeShouldRevertInt(InjectedSettingField.RoomDifficulty, targetMask, setting.RoomDifficulty))
            {
                SetFieldInitialized(setting, FieldRoomDifficultyInit, false);
                setting.RoomDifficulty = 0;
            }

            if (_tracker.ConsumeShouldRevertInt(InjectedSettingField.RoomMapId, targetMask, setting.RoomMapId))
            {
                SetFieldInitialized(setting, FieldRoomMapInit, false);
                setting.RoomMapId = 0;
            }

            if (_tracker.ConsumeShouldRevertInt(InjectedSettingField.RoomThinkTime, targetMask, setting.RoomThinkTimeIndex))
            {
                SetFieldInitialized(setting, FieldRoomThinkTimeInit, false);
                setting.RoomThinkTimeIndex = 0;
            }

            if (_tracker.ConsumeShouldRevertInt(InjectedSettingField.RoomGameSpeed, targetMask, setting.RoomGameSpeedIndex))
            {
                SetFieldInitialized(setting, FieldRoomGameSpeedInit, false);
                setting.RoomGameSpeedIndex = 0;
            }

            if (_tracker.ConsumeShouldRevertInt(InjectedSettingField.RoomUpgrade, targetMask, setting.RoomUpgrade))
            {
                SetFieldInitialized(setting, FieldRoomUpgradeInit, false);
                setting.RoomUpgrade = 0;
            }

            if (_tracker.ConsumeShouldRevertInt(InjectedSettingField.RoomLabel, targetMask, setting.RoomLabelIndex))
            {
                SetFieldInitialized(setting, FieldRoomLabelInit, false);
                setting.RoomLabelIndex = 0;
            }

            if (_tracker.ConsumeShouldRevertPassword(targetMask, setting.RoomPassword))
            {
                setting.UpdateRoomPassword(string.Empty);
            }

            if (_tracker.ConsumeShouldRevertInt(InjectedSettingField.MatchDifficulty, targetMask, setting.MatchDifficulty))
            {
                SetFieldInitialized(setting, FieldMatchDifficultyInit, false);
                setting.MatchDifficulty = 0;
            }

            if (_tracker.ConsumeShouldRevertMatchMap(targetMask, setting.MatchMapId, setting.MatchMapIsExtreme))
            {
                SetFieldInitialized(setting, FieldMatchMapInit, false);
                setting.MatchMapId = 0;
                setting.MatchMapIsExtreme = false;
            }

            if (_tracker.ConsumeShouldRevertInt(InjectedSettingField.MatchGameMode, targetMask, setting.MatchGameMode))
            {
                SetFieldInitialized(setting, FieldMatchGameModeInit, false);
                setting.MatchGameMode = 0;
            }
        }

        // =====================================================================
        // 5. 选框可编辑性与配置表能力校验 + 权威 Room 枚举映射
        // =====================================================================

        private static bool IsSingleOrPracticeMode(int mode)
        {
            if (mode <= 0) return true;

            try
            {
                return BattleConfig.IsPractice(mode) || BattleConfig.IsSingleGameModel(mode);
            }
            catch
            {
                return ModePolicy.IsSinglePlayerMode(mode);
            }
        }

        private static bool IsMultiplayerPveMode(int mode)
        {
            if (IsSingleOrPracticeMode(mode)) return false;

            // BattleConfig.IsPVE 在查不到配置表时会打 Debug.LogError 并返回 true，因此先确认配置项存在再调用
            if (TryGetGameModeInfo(mode) != null)
            {
                try
                {
                    return BattleConfig.IsPVE(mode);
                }
                catch { }
            }
            return ModePolicy.IsMultiplayerPveMode(mode);
        }

        private static RoomSettingCapabilities EvaluateRoomCapabilities(int mode)
        {
            // 与 UICom_RoomSetting.RefreshData / TouchableStatus 1:1 对齐：只排除单人/练习并校验 RoomsettingDict 选框能力
            if (mode <= 0 || IsSingleOrPracticeMode(mode))
            {
                return RoomSettingCapabilities.NonEditable;
            }

            ChoosingTimeLimitroomsettingConfigure roomCfg = TryGetRoomSettingConfig(mode);
            if (roomCfg == null)
            {
                return RoomSettingCapabilities.NonEditable;
            }

            return new RoomSettingCapabilities
            {
                IsEditable = true,
                HasMap = roomCfg.HasMap,
                HasChoosingTime = roomCfg.HasChoosingTime,
                HasGameSpeed = roomCfg.HasGameSpeed,
                HasDifficulty = roomCfg.HasDifficulty,
                HasUpgrade = roomCfg.HasUpgrade,
                HasLabel = roomCfg.HasLabel != null && roomCfg.HasLabel.Count > 0,
                HasPassword = true
            };
        }

        private static bool IsSupportedMatchModeForRecord(int mode)
        {
            if (mode <= 0 || IsSingleOrPracticeMode(mode)) return false;

            MatchData matchData = TryGetMatchData();
            if (matchData != null)
            {
                try
                {
                    return (int)matchData.GetMatchMode((MapModeType)mode) != 0;
                }
                catch { }
            }
            return ModePolicy.IsSupportedMatchMode(mode);
        }

        private static bool IsEditablePvpMatchModeForApply(int mode)
        {
            if (!IsSupportedMatchModeForRecord(mode) || IsMultiplayerPveMode(mode)) return false;

            // 与 MatchData.GetPVPGameMode 对齐：仅 PVP 匹配子模式校验 GameModeInfoConfigure.IsMatch 与有效期
            GameModeInfoConfigure modeCfg = TryGetGameModeInfo(mode);
            return modeCfg != null && modeCfg.IsMatch && IsModeInValidTime(modeCfg);
        }

        private static GameModeInfoConfigure TryGetGameModeInfo(int mode)
        {
            try
            {
                GameModeConfigure cfg = StaticConfigure.GameMode;
                if (cfg != null && cfg.InfoDict != null && cfg.InfoDict.TryGetValue(mode, out GameModeInfoConfigure info))
                {
                    return info;
                }
            }
            catch { }
            return null;
        }

        private static ChoosingTimeLimitroomsettingConfigure TryGetRoomSettingConfig(int mode)
        {
            try
            {
                ChoosingTimeLimitConfigure cfg = StaticConfigure.ChoosingTimeLimit;
                if (cfg != null && cfg.RoomsettingDict != null
                    && cfg.RoomsettingDict.TryGetValue(mode, out ChoosingTimeLimitroomsettingConfigure roomCfg))
                {
                    return roomCfg;
                }
            }
            catch { }
            return null;
        }

        private static bool IsModeInValidTime(GameModeInfoConfigure modeCfg)
        {
            if (modeCfg == null) return false;
            try
            {
                return TimeHelper.ValidityTime(modeCfg.BeginTime, modeCfg.EndTime);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryResolveThinkTimeIndex(int timePlan, out int index)
        {
            index = -1;
            try
            {
                var infos = StaticConfigure.ChoosingTimeLimit?.Infos;
                if (infos == null) return false;

                for (int i = 0; i < infos.Count; i++)
                {
                    if ((int)infos[i].ChoosingTimeType == timePlan)
                    {
                        index = i;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool TryResolveGameSpeedIndex(int speedType, out int index)
        {
            index = -1;
            try
            {
                var speeds = StaticConfigure.ChoosingTimeLimit?.Gamespeeds;
                if (speeds == null) return false;

                for (int i = 0; i < speeds.Count; i++)
                {
                    if ((int)speeds[i].GameSpeedType == speedType)
                    {
                        index = i;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool TryResolveUpgradeIndex(int mode, int upgradePlan, out int index)
        {
            index = -1;
            try
            {
                GameModeInfoConfigure modeCfg = TryGetGameModeInfo(mode);
                var dataDict = StaticConfigure.Upgrade?.DataDict;
                if (modeCfg == null || modeCfg.Upgrade == null || dataDict == null) return false;

                int validIdx = 0;
                for (int i = 0; i < modeCfg.Upgrade.Count; i++)
                {
                    int upgradeId = modeCfg.Upgrade[i];
                    if (!dataDict.TryGetValue(upgradeId, out UpgradeDataConfigure item) || item == null)
                    {
                        continue;
                    }
                    if (item.Id == upgradePlan)
                    {
                        index = validIdx;
                        return true;
                    }
                    validIdx++;
                }
            }
            catch { }
            return false;
        }

        // =====================================================================
        // 6. 辅助方法（均带 hasInstance 防护，绝不误触发单例延迟构造）
        // =====================================================================

        private static IBasePanel TryGetCurrentPanel()
        {
            if (!SimpleSingletonProvider<UIManager>.hasInstance) return null;
            return SimpleSingletonProvider<UIManager>.inst?.currentPanel;
        }

        private static bool IsCurrentPanelRoomList()
        {
            return TryGetCurrentPanel() is RoomListPanel;
        }

        private static bool IsCurrentPanelMatchScope()
        {
            IBasePanel panel = TryGetCurrentPanel();
            return panel is MatchEntrancePanel || panel is MatchPanel;
        }

        private static void SetFieldInitialized(RoomDefaultSetting setting, FieldInfo field, bool value)
        {
            if (setting == null || field == null) return;
            try { field.SetValue(setting, value); }
            catch { }
        }

        private static RoomDefaultSetting TryGetRoomDefaultSetting()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return null;
            return SimpleSingletonProvider<GameLogicManager>.inst?.room?.roomController?.roomDefaultSetting;
        }

        private static Room TryGetCurrentRoom()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return null;
            return SimpleSingletonProvider<GameLogicManager>.inst?.room?.curRoomInfo?.info;
        }

        private static RoomListLogic TryGetRoomListLogic()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return null;
            return SimpleSingletonProvider<GameLogicManager>.inst?.roomList;
        }

        private static MatchLogic TryGetMatchLogic()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return null;
            return SimpleSingletonProvider<GameLogicManager>.inst?.match;
        }

        private static MatchData TryGetMatchData()
        {
            return TryGetMatchLogic()?.matchData;
        }

        private static bool IsSpectatingOrReplay()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return false;
            GameLogicManager glm = SimpleSingletonProvider<GameLogicManager>.inst;
            if (glm == null) return false;

            if (glm.watch != null && glm.watch.PlayerIsWatcher()) return true;
            if (glm.replay != null && glm.replay.Session != null && glm.replay.Session.IsReplay) return true;
            return false;
        }

        private static long TryGetMyPlayerId()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return 0;
            AccountLogic account = SimpleSingletonProvider<GameLogicManager>.inst?.account;
            return account != null ? account.GetPlayerID() : 0;
        }

        private static bool IsDifficultyUnlocked(int difficulty)
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return false;
            RoomLogic room = SimpleSingletonProvider<GameLogicManager>.inst?.room;
            return room != null && room.IsVailDifficulty(difficulty);
        }

        private static bool CanApplyMatchDifficulty(MatchData matchData, int mapId, int difficulty)
        {
            if (matchData == null || !IsDifficultyUnlocked(difficulty)) return false;

            if (difficulty == ExtremeDifficultyValue)
            {
                List<ValueTuple<int, bool>> mapIds = matchData.MapIds;
                if (mapIds == null) return false;
                for (int i = 0; i < mapIds.Count; i++)
                {
                    if (mapIds[i].Item1 == mapId && mapIds[i].Item2) return true;
                }
                return false;
            }

            List<int> defaults = matchData.DefaultDifficultyConfigTypes;
            return defaults == null || defaults.Count == 0 || defaults.Contains(difficulty);
        }

        private string ResolveStateFilePath()
        {
            string dir = (Context != null && !string.IsNullOrEmpty(Context.Directory))
                ? Context.Directory
                : SdkPath.GetModDirectory(ModId);
            return SdkPath.Combine(dir, "state.json");
        }
    }
}
