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
    /// 纯事件驱动、零轮询（未覆写 OnUpdate）的按模式房间/匹配配置记忆器：
    /// 1) 开局记录：订阅 StartGameS2C / StartMatchS2C / MatchSuccessS2C，在游戏真正开始时按 MapModeType 记下该模式的难度、地图等配置；
    /// 2) 进模式覆盖：订阅 UIManager.signal.showPanel（进入房间列表/匹配入口）、QueryRoomS2C（切换房间列表模式）与 CreateMatchTeamS2C（进入匹配队伍），
    ///    下次进入相同模式时按 config.json 勾选开关将上次记录注入 RoomDefaultSetting，不同模式互不串扰。
    /// </summary>
    public sealed class RoomSettingMemoryController : ModBase
    {
        private const string ModId = "RoomSettingMemoryMod";
        private const int ExtremeDifficultyValue = 4;

        // 静态缓存 RoomDefaultSetting 的私有初始化标志位，用于：
        // 1) 开局时确认 UI 索引字段确实被设置过（避免记录未初始化的 0）；
        // 2) 切换到未记录的新模式时，清掉前一个模式由本模组注入的旧值，避免跨模式串值。
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly FieldInfo FieldRoomDifficultyInit = typeof(RoomDefaultSetting).GetField("_roomDifficultyInitialized", PrivateInstance);
        private static readonly FieldInfo FieldRoomMapInit = typeof(RoomDefaultSetting).GetField("_roomMapInitialized", PrivateInstance);
        private static readonly FieldInfo FieldRoomThinkTimeInit = typeof(RoomDefaultSetting).GetField("_roomThinkTimeInitialized", PrivateInstance);
        private static readonly FieldInfo FieldRoomGameSpeedInit = typeof(RoomDefaultSetting).GetField("_roomGameSpeedInitialized", PrivateInstance);
        private static readonly FieldInfo FieldRoomUpgradeInit = typeof(RoomDefaultSetting).GetField("_roomUpgradeInitialized", PrivateInstance);
        private static readonly FieldInfo FieldRoomLabelInit = typeof(RoomDefaultSetting).GetField("_roomLabelInitialized", PrivateInstance);
        private static readonly FieldInfo FieldMatchDifficultyInit = typeof(RoomDefaultSetting).GetField("_matchDifficultyInitialized", PrivateInstance);
        private static readonly FieldInfo FieldMatchMapInit = typeof(RoomDefaultSetting).GetField("_matchMapInitialized", PrivateInstance);

        private readonly MemoryConfig _cfg = new MemoryConfig();
        private readonly List<IDisposable> _rpcSubscriptions = new List<IDisposable>();
        private MemoryState _state = new MemoryState();
        private string _stateFilePath = string.Empty;

        private UIManager _subscribedUiManager;
        private RoomDefaultSetting _lastAppliedSetting;
        private int _lastAppliedRoomMode = -1;
        private int _lastInjectedRoomMode = -1;

        public override string Name => "记到起房间配置";
        public override string Version => "1.0.3";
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

            if (!_cfg.RememberRoomPassword && _state.ClearAllPasswords())
            {
                _state.Save(_stateFilePath, Log);
            }

            SubscribeEvents();
            Context?.RegisterCleanup(UnsubscribeEvents);

            Log.Info("记到起房间配置已就绪（已载入房间模式记录 " + _state.RoomModes.Count + " 项、匹配模式记录 " + _state.MatchModes.Count + " 项）。");
        }

        public override void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // 仅在切场景时低频兜底检查 UIManager 信号挂载，零每帧开销
            EnsureUiSignalHooked();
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

            _lastAppliedSetting = null;
            _lastAppliedRoomMode = -1;
            _lastInjectedRoomMode = -1;
            Log.Info("记到起房间配置已热重载（enabled=" + _cfg.Enabled + "）。");
        }

        public override void OnUnload()
        {
            UnsubscribeEvents();
        }

        // =====================================================================
        // 事件订阅与清理
        // =====================================================================

        private void SubscribeEvents()
        {
            UnsubscribeEvents();
            EnsureUiSignalHooked();

            // 记录事件：仅在游戏真正开局 / 开始匹配时写入
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<StartGameS2CRPC, StartGameS2C>(OnStartGameS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<StartMatchS2CRPC, StartMatchS2C>(OnStartMatchS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<MatchSuccessS2CRPC, MatchSuccessS2C>(OnMatchSuccessS2C, ModId));

            // 恢复事件：进入房间列表 / 切换房间列表模式 / 进入匹配队伍时按模式套用
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<QueryRoomS2CRPC, QueryRoomS2C>(OnQueryRoomS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<CreateMatchTeamS2CRPC, CreateMatchTeamS2C>(OnCreateMatchTeamS2C, ModId));
        }

        private void UnsubscribeEvents()
        {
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

            _lastAppliedSetting = null;
            _lastAppliedRoomMode = -1;
            _lastInjectedRoomMode = -1;
        }

        private void EnsureUiSignalHooked()
        {
            if (!SimpleSingletonProvider<UIManager>.hasInstance) return;
            UIManager uiMgr = SimpleSingletonProvider<UIManager>.inst;
            if (uiMgr == null || ReferenceEquals(uiMgr, _subscribedUiManager)) return;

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

        // =====================================================================
        // 1. 开局记录（Record on Game Start）
        // =====================================================================

        private void OnStartGameS2C(StartGameS2C model, int errId, bool isDispatch)
        {
            if (!_cfg.Enabled || errId != 0) return;

            try
            {
                if (IsSpectatingOrReplay()) return;

                Room room = model?.Room ?? TryGetCurrentRoom();
                if (room == null || room.MapType <= 0) return;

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
                if (mode <= 0) return;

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
                    RecordMatchFromValues(room.MapType, room.MapId, room.Difficulty);
                    return;
                }

                MatchData matchData = TryGetMatchData();
                if (matchData == null) return;

                int mode = (int)matchData.GetCurMapMode();
                if (mode > 0)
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
            RoomModeMemory mem = _state.GetOrCreateRoomMode(mode);
            RoomDefaultSetting setting = TryGetRoomDefaultSetting();
            bool dirty = false;

            if (_cfg.RememberRoomDifficulty && room.Difficulty >= 0)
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

            if (_cfg.RememberRoomMap && room.MapId > 0)
            {
                if (!mem.HasMapId || mem.MapId != room.MapId)
                {
                    mem.HasMapId = true;
                    mem.MapId = room.MapId;
                    dirty = true;
                }
            }

            if (setting != null)
            {
                if (_cfg.RememberRoomThinkTime && IsFieldInitialized(setting, FieldRoomThinkTimeInit) && setting.RoomThinkTimeIndex >= 0)
                {
                    if (!mem.HasThinkTimeIndex || mem.ThinkTimeIndex != setting.RoomThinkTimeIndex)
                    {
                        mem.HasThinkTimeIndex = true;
                        mem.ThinkTimeIndex = setting.RoomThinkTimeIndex;
                        dirty = true;
                    }
                }

                if (_cfg.RememberRoomGameSpeed && IsFieldInitialized(setting, FieldRoomGameSpeedInit) && setting.RoomGameSpeedIndex >= 0)
                {
                    if (!mem.HasGameSpeedIndex || mem.GameSpeedIndex != setting.RoomGameSpeedIndex)
                    {
                        mem.HasGameSpeedIndex = true;
                        mem.GameSpeedIndex = setting.RoomGameSpeedIndex;
                        dirty = true;
                    }
                }

                if (_cfg.RememberRoomUpgrade && IsFieldInitialized(setting, FieldRoomUpgradeInit) && setting.RoomUpgrade >= 0)
                {
                    if (!mem.HasUpgradeIndex || mem.UpgradeIndex != setting.RoomUpgrade)
                    {
                        mem.HasUpgradeIndex = true;
                        mem.UpgradeIndex = setting.RoomUpgrade;
                        dirty = true;
                    }
                }

                if (_cfg.RememberRoomLabel && IsFieldInitialized(setting, FieldRoomLabelInit) && setting.RoomLabelIndex >= 0)
                {
                    if (!mem.HasLabelIndex || mem.LabelIndex != setting.RoomLabelIndex)
                    {
                        mem.HasLabelIndex = true;
                        mem.LabelIndex = setting.RoomLabelIndex;
                        dirty = true;
                    }
                }
            }

            if (_cfg.RememberRoomPassword)
            {
                string pwd = room.Pwd ?? string.Empty;
                if (!mem.HasPassword || !string.Equals(mem.Password, pwd, StringComparison.Ordinal))
                {
                    mem.HasPassword = true;
                    mem.Password = pwd;
                    dirty = true;
                }
            }

            // 无论本次是否有字段变更，只要开过局就重置已注入标记，确保下次再进房间列表时按最新记忆重新同步
            _lastAppliedRoomMode = -1;

            if (dirty)
            {
                _state.Save(_stateFilePath, Log);
                Log.Info("已记录自定义房间开局配置：模式=" + (MapModeType)mode + "，难度=" + room.Difficulty + "，地图=" + room.MapId);
            }
        }

        private void RecordMatchFromValues(int mode, int mapId, int difficulty)
        {
            if (mode <= 0) return;

            MatchModeMemory mem = _state.GetOrCreateMatchMode(mode);
            bool isPve = IsPveMode(mode);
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
        // 2. 进入同模式时覆盖（Apply per Mode on Entry / Switch）
        // =====================================================================

        private void OnPanelShown(UIPanelType panelType)
        {
            if (!_cfg.Enabled) return;

            try
            {
                if (panelType == UIPanelType.RoomList)
                {
                    ApplyCurrentRoomListMode(forceReapply: true);
                }
                else if (panelType == UIPanelType.MatchEntrance)
                {
                    ApplyMatchEntranceDefaults();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("切换面板自动载入房间配置失败：" + ex.Message);
            }
        }

        private void OnQueryRoomS2C(QueryRoomS2C model, int errId, bool isDispatch)
        {
            EnsureUiSignalHooked();
            if (!_cfg.Enabled || errId != 0) return;

            try
            {
                // 每次进入房间列表或切换房间列表模式标签都会触发 QueryRoomS2C，此时 roomList.mapModeType 已是新模式
                ApplyCurrentRoomListMode(forceReapply: false);
            }
            catch (Exception ex)
            {
                Log.Warn("房间列表切换模式自动载入配置失败：" + ex.Message);
            }
        }

        private void OnCreateMatchTeamS2C(CreateMatchTeamS2C model, int errId, bool isDispatch)
        {
            EnsureUiSignalHooked();
            if (!_cfg.Enabled || errId != 0) return;

            try
            {
                MatchTeamInfo team = model?.Team;
                if (team == null) return;

                int mode = (int)team.Mode;
                if (mode <= 0) return;

                bool isPve = IsPveMode(mode);
                bool hasModeMem = _state.MatchModes.TryGetValue(mode, out MatchModeMemory mem);
                bool hasFallbackDifficulty = !hasModeMem && isPve && _cfg.RememberMatchDifficulty
                    && _state.HasLastMatchDifficulty && _state.LastMatchDifficulty >= 0;

                RoomDefaultSetting setting = TryGetRoomDefaultSetting();
                if (!hasModeMem)
                {
                    // 未记录过的新匹配模式：地图标志清空防串图，但 PVE 难度按预期沿用上局最近难度（不支持时由下方校验安全降级）
                    if (setting != null)
                    {
                        if (_cfg.RememberMatchMap) SetFieldInitialized(setting, FieldMatchMapInit, false);
                        if (hasFallbackDifficulty)
                        {
                            setting.UpdateMatchDifficulty(_state.LastMatchDifficulty);
                        }
                        else if (_cfg.RememberMatchDifficulty)
                        {
                            SetFieldInitialized(setting, FieldMatchDifficultyInit, false);
                        }
                    }
                    if (!hasFallbackDifficulty) return;
                }
                else if (setting != null)
                {
                    ApplyMatchModeToDefaultSetting(setting, mode, mem);
                }

                // 若玩家从其它模式切换至此模式，导致 CreateMatchTeamC2S 用到了前一个模式的预填值，
                // 在“确认自己是队长（fail-closed）且当前单人建队”的前提下，自动切到当前模式（或跨模式回退）上次开局的合法地图/难度。
                long myId = TryGetMyPlayerId();
                if (myId <= 0 || team.LeaderId != myId) return;
                if (team.Players != null && team.Players.Count > 1) return;

                MatchLogic matchLogic = TryGetMatchLogic();
                MatchData matchData = matchLogic?.matchData;
                if (matchLogic == null || matchData == null) return;

                int targetMapId = team.MapId;
                int targetDifficulty = team.Difficulty;

                if (hasModeMem && _cfg.RememberMatchMap && mem.HasMap && mem.MapId > 0)
                {
                    // 借助游戏原生 GetDefaultMapInfo 校验当前轮换图池与极限难度合法性，避免向服务端发送过期地图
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

                    // 若当前地图/模式不支持该难度或未解锁，安静保留房间默认难度，不发非法 RPC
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
            RoomListLogic roomList = TryGetRoomListLogic();
            RoomDefaultSetting setting = TryGetRoomDefaultSetting();
            if (roomList == null || setting == null) return;

            int mode = roomList.mapModeType;
            if (mode <= 0) return;

            bool sameSettingInstance = ReferenceEquals(setting, _lastAppliedSetting);
            if (!forceReapply && sameSettingInstance && mode == _lastAppliedRoomMode) return;

            bool hadOtherModeInjection = sameSettingInstance && _lastInjectedRoomMode > 0 && _lastInjectedRoomMode != mode;
            if (!sameSettingInstance)
            {
                _lastInjectedRoomMode = -1;
            }

            _lastAppliedSetting = setting;
            _lastAppliedRoomMode = mode;

            if (!_state.RoomModes.TryGetValue(mode, out RoomModeMemory mem))
            {
                // 切到了没有记忆记录的新模式：清除其它模式的地图/密码等标志防串值；
                // 但难度按预期回退沿用上局最近难度（若当前地图不支持，游戏原生 GetRoomDifficultyIndex 会自动降级到默认难度 0）
                if (hadOtherModeInjection)
                {
                    ClearInjectedRoomFlags(setting);
                    _lastInjectedRoomMode = -1;
                }

                if (_cfg.RememberRoomDifficulty && _state.HasLastRoomDifficulty && _state.LastRoomDifficulty >= 0)
                {
                    setting.UpdateRoomDifficulty(_state.LastRoomDifficulty);
                    _lastInjectedRoomMode = mode;
                    Log.Info("新房间模式 " + (MapModeType)mode + " 暂无独立记录，已沿用上局难度=" + _state.LastRoomDifficulty + "（不支持时将自动降级默认难度）。");
                }
                return;
            }

            int applied = 0;

            if (_cfg.RememberRoomDifficulty)
            {
                if (mem.HasDifficulty && mem.Difficulty >= 0)
                {
                    setting.UpdateRoomDifficulty(mem.Difficulty);
                    applied++;
                }
                else if (_state.HasLastRoomDifficulty && _state.LastRoomDifficulty >= 0)
                {
                    setting.UpdateRoomDifficulty(_state.LastRoomDifficulty);
                    applied++;
                }
                else if (hadOtherModeInjection)
                {
                    SetFieldInitialized(setting, FieldRoomDifficultyInit, false);
                }
            }

            if (_cfg.RememberRoomMap)
            {
                if (mem.HasMapId && mem.MapId > 0)
                {
                    setting.UpdateRoomMapId(mem.MapId);
                    applied++;
                }
                else if (hadOtherModeInjection)
                {
                    SetFieldInitialized(setting, FieldRoomMapInit, false);
                }
            }

            if (_cfg.RememberRoomThinkTime)
            {
                if (mem.HasThinkTimeIndex && mem.ThinkTimeIndex >= 0)
                {
                    setting.UpdateRoomThinkTimeIndex(mem.ThinkTimeIndex);
                    applied++;
                }
                else if (hadOtherModeInjection)
                {
                    SetFieldInitialized(setting, FieldRoomThinkTimeInit, false);
                }
            }

            if (_cfg.RememberRoomGameSpeed)
            {
                if (mem.HasGameSpeedIndex && mem.GameSpeedIndex >= 0)
                {
                    setting.UpdateRoomGameSpeedIndex(mem.GameSpeedIndex);
                    applied++;
                }
                else if (hadOtherModeInjection)
                {
                    SetFieldInitialized(setting, FieldRoomGameSpeedInit, false);
                }
            }

            if (_cfg.RememberRoomUpgrade)
            {
                if (mem.HasUpgradeIndex && mem.UpgradeIndex >= 0)
                {
                    setting.UpdateRoomUpgradeIndex(mem.UpgradeIndex);
                    applied++;
                }
                else if (hadOtherModeInjection)
                {
                    SetFieldInitialized(setting, FieldRoomUpgradeInit, false);
                }
            }

            if (_cfg.RememberRoomLabel)
            {
                if (mem.HasLabelIndex && mem.LabelIndex >= 0)
                {
                    setting.UpdateRoomLabelIndex(mem.LabelIndex);
                    applied++;
                }
                else if (hadOtherModeInjection)
                {
                    SetFieldInitialized(setting, FieldRoomLabelInit, false);
                }
            }

            if (_cfg.RememberRoomPassword)
            {
                if (mem.HasPassword)
                {
                    setting.UpdateRoomPassword(mem.Password ?? string.Empty);
                    applied++;
                }
                else if (hadOtherModeInjection)
                {
                    setting.UpdateRoomPassword(string.Empty);
                }
            }

            if (applied > 0)
            {
                _lastInjectedRoomMode = mode;
                Log.Info("已为房间模式 " + (MapModeType)mode + " 载入 " + applied + " 项上次开局配置。");
            }
            else if (hadOtherModeInjection)
            {
                _lastInjectedRoomMode = -1;
            }
        }

        private void ApplyMatchEntranceDefaults()
        {
            RoomDefaultSetting setting = TryGetRoomDefaultSetting();
            if (setting == null) return;

            if (_cfg.RememberMatchGameMode && _state.HasLastPvpMatchMode && _state.LastPvpMatchMode > 0)
            {
                setting.UpdateMatchGameMode((MapModeType)_state.LastPvpMatchMode);
            }

            if (_state.HasLastPveMatchMode && _state.MatchModes.TryGetValue(_state.LastPveMatchMode, out MatchModeMemory pveMem))
            {
                ApplyMatchModeToDefaultSetting(setting, _state.LastPveMatchMode, pveMem);
            }
            else if (_cfg.RememberMatchDifficulty && _state.HasLastMatchDifficulty && _state.LastMatchDifficulty >= 0)
            {
                setting.UpdateMatchDifficulty(_state.LastMatchDifficulty);
            }
        }

        private void ApplyMatchModeToDefaultSetting(RoomDefaultSetting setting, int mode, MatchModeMemory mem)
        {
            if (IsPveMode(mode) && _cfg.RememberMatchDifficulty && mem.HasDifficulty && mem.Difficulty >= 0)
            {
                setting.UpdateMatchDifficulty(mem.Difficulty);
            }

            if (_cfg.RememberMatchMap && mem.HasMap && mem.MapId > 0)
            {
                setting.UpdateMatchMap(mem.MapId, mem.IsExtreme);
            }
        }

        private void ClearInjectedRoomFlags(RoomDefaultSetting setting)
        {
            if (_cfg.RememberRoomDifficulty) SetFieldInitialized(setting, FieldRoomDifficultyInit, false);
            if (_cfg.RememberRoomMap) SetFieldInitialized(setting, FieldRoomMapInit, false);
            if (_cfg.RememberRoomThinkTime) SetFieldInitialized(setting, FieldRoomThinkTimeInit, false);
            if (_cfg.RememberRoomGameSpeed) SetFieldInitialized(setting, FieldRoomGameSpeedInit, false);
            if (_cfg.RememberRoomUpgrade) SetFieldInitialized(setting, FieldRoomUpgradeInit, false);
            if (_cfg.RememberRoomLabel) SetFieldInitialized(setting, FieldRoomLabelInit, false);
            if (_cfg.RememberRoomPassword) setting.UpdateRoomPassword(string.Empty);
        }

        // =====================================================================
        // 辅助方法（均带 hasInstance 防护，绝不误触发单例延迟构造）
        // =====================================================================

        private static bool IsPveMode(int mode)
        {
            MapModeType m = (MapModeType)mode;
            return m == MapModeType.Pve
                || m == MapModeType.CampaignPve
                || m == MapModeType.PracticePve
                || m == MapModeType.Pvenovice
                || m == MapModeType.MutatorPve;
        }

        private static bool IsFieldInitialized(RoomDefaultSetting setting, FieldInfo field)
        {
            if (setting == null || field == null) return false;
            try
            {
                return field.GetValue(setting) is bool b && b;
            }
            catch
            {
                return false;
            }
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
