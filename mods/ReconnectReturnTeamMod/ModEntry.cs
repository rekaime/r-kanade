using System;
using System.Collections.Generic;
using System.Text;
using CesiumLoader.SDK;
using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Mods;
using CesiumLoader.SDK.Networking;
using Core.Net;
using Core.Scene;
using GameLogic;
using party.model;
using party.protocol;
using Tools;
using UI;
using UnityEngine.SceneManagement;

namespace ReconnectReturnTeamMod
{
    public static class ModEntry
    {
        public static void Main()
        {
            SdkManifest.ExportSidecar();
            ModBase.Run(new ReconnectReturnTeamController(), tag: "ReconnectReturnTeam");
        }
    }

    /// <summary>
    /// 纯事件驱动、零轮询、零定时器的启动重连回队/回房修复器：
    /// 1) 正常匹配成功/开局时在本地留存当前对局的 roomId / teamId / roomPwd 快照（正常结算或主动退出自动清理）；
    /// 2) 仅在「启动后直接重连进入正在进行的对局」时激活恢复上下文（即便重登后服务端下发 MatchTeamId=0，
    ///    也能按 roomId 精确找回崩溃前队号），绝不干预正常对局与主动退出；
    /// 3) 匹配组队局：收到 GameFinishS2C（仍在结算界面）时立刻静默补拉 RefreshMatchTeamInfoC2S，
    ///    在玩家点击确认回大厅前把 MatchData.InTeam 修复为 true，由游戏原生逻辑无缝带回队伍；
    ///    若服务端已将掉线者移出队伍，则在回到大厅的事件中凭原 TeamId 兜底重进一次；
    /// 4) 自定义房间局：结算回大厅时若同步失败或停在 Finish 态，由对应 RPC / 面板事件兜底同步或重进一次。
    /// </summary>
    public sealed class ReconnectReturnTeamController : ModBase
    {
        private const string ModId = "ReconnectReturnTeamMod";

        private enum SessionPhase
        {
            InReconnectedMatch = 1,
            AwaitingReturn = 2
        }

        private sealed class ReconnectSession
        {
            public SessionPhase Phase;
            public bool IsMatchRoom;
            public long RoomId;
            public string RoomPwd = string.Empty;
            public int RoomServerId;
            public long TeamId;

            // 严格至多执行一次的防呆标记，杜绝循环重试
            public bool MatchRefreshSentInBattle;
            public bool MatchRefreshSentInHome;
            public bool MatchRefreshReturnedEmpty;
            public bool MatchRejoinAttempted;

            public bool CustomSyncAttemptedInHome;
            public bool CustomSyncFailedInHome;
            public bool CustomRoomWasFinishing;
            public bool CustomRetrySyncAfterFinishSent;
            public bool CustomRejoinAttempted;
        }

        private readonly ReconnectConfig _cfg = new ReconnectConfig();
        private readonly List<IDisposable> _rpcSubscriptions = new List<IDisposable>();

        private UIManager _subscribedUiManager;
        private string _snapshotFilePath = string.Empty;
        private SessionSnapshot _savedSnapshot;

        private bool _sawNormalMatchStart;
        private long _lastConnectTeamId;
        private long _liveTeamId;
        private int _liveTeamPlayerCount;
        private long _pendingReconnectRoomId;
        private ReconnectSession _session;

        public override string Name => "不要把我一个人留在这绝望的地方口牙";
        public override string Version => "1.0.4";
        public override string Author => "rekaime";
        public override string Description => "闪退重连打完这局后，别把我一个人丢在大厅！自动帮你把断掉的队伍或房间状态接回来，无缝回到原组队房间。";

        public override void OnInitialize()
        {
            if (Config != null)
            {
                ReconnectConfig.PopulateDefaults(Config);
                Config.SaveIfDirty();
                _cfg.LoadFrom(Config);
            }

            _snapshotFilePath = ResolveSnapshotFilePath();
            _savedSnapshot = SessionSnapshot.Load(_snapshotFilePath, Log);

            SubscribeEvents();
            Context?.RegisterCleanup(UnsubscribeEvents);

            // 兼容模组初始化较晚、启动重连 RPC 在 OnInitialize 之前已经触发的情形
            InspectExistingStartupReconnectState();

            Log.Info("不要把我一个人留在这绝望的地方口牙 v" + Version + " 已就绪（enabled=" + _cfg.Enabled
                + "，本地快照=" + (_savedSnapshot != null ? ("roomId=" + _savedSnapshot.RoomId + ", teamId=" + _savedSnapshot.TeamId) : "无") + "）。");
        }

        public override void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, LoadSceneMode mode)
        {
            EnsureUiSignalHooked();
        }

        public override void OnConfigChanged()
        {
            if (Config == null) return;

            ReconnectConfig.PopulateDefaults(Config);
            Config.SaveIfDirty();
            _cfg.LoadFrom(Config);

            if (!_cfg.Enabled && _session != null)
            {
                _session = null;
                Log.Info("重连回队配置已热重载（enabled=False，已清空当前活动重连会话）。");
                return;
            }

            Log.Info("重连回队配置已热重载（enabled=" + _cfg.Enabled + "）。");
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

            // 启动重连指纹与登录态
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<ConnectS2CRPC, ConnectS2C>(OnConnectS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<OnlineSyncRoomIdS2CRPC, OnlineSyncRoomIdS2C>(OnOnlineSyncRoomIdS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<SyncRoomS2CRPC, SyncRoomS2C>(OnSyncRoomS2C, ModId));

            // 崩溃前实时追踪当前队伍与开局快照 + 正常开局隔离 + 主动退出感知
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<CreateMatchTeamS2CRPC, CreateMatchTeamS2C>(OnCreateMatchTeamS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<StartGameS2CRPC, StartGameS2C>(OnStartGameS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<MatchSuccessS2CRPC, MatchSuccessS2C>(OnMatchSuccessS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<ExitRoomS2CRPC, ExitRoomS2C>(OnExitRoomS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<RoomKickPlayerS2CRPC, RoomKickPlayerS2C>(OnRoomKickPlayerS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<ExitMatchTeamS2CRPC, ExitMatchTeamS2C>(OnExitMatchTeamS2C, ModId));

            // 结算触发点与回队/回房回包事件
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<GameFinishS2CRPC, GameFinishS2C>(OnGameFinishS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<RefreshMatchTeamInfoS2CRPC, RefreshMatchTeamInfoS2C>(OnRefreshMatchTeamInfoS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<JoinMatchTeamS2CRPC, JoinMatchTeamS2C>(OnJoinMatchTeamS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<RefreshRoomStateS2CRPC, RefreshRoomStateS2C>(OnRefreshRoomStateS2C, ModId));
            _rpcSubscriptions.Add(RpcCallbackHub.Subscribe<JoinRoomS2CRPC, JoinRoomS2C>(OnJoinRoomS2C, ModId));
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

            _session = null;
            _pendingReconnectRoomId = 0;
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
        // 1. 崩溃前快照留底 & 启动重连识别
        // =====================================================================

        private void InspectExistingStartupReconnectState()
        {
            try
            {
                long accountTeamId = TryGetAccountTeamId();
                if (accountTeamId > 0) _lastConnectTeamId = accountTeamId;

                MatchData matchData = TryGetMatchData();
                if (matchData != null && matchData.TeamId > 0)
                {
                    _lastConnectTeamId = matchData.TeamId;
                    _liveTeamId = matchData.TeamId;
                    if (matchData.TeamPlayers != null) _liveTeamPlayerCount = matchData.TeamPlayers.Count;
                }

                if (IsSpectatingOrReplay()) return;

                long connectRoomId = TryGetConnectRoomId();
                if (connectRoomId > 0)
                {
                    _pendingReconnectRoomId = connectRoomId;
                }

                Room curRoom = TryGetCurrentRoom();
                if (curRoom == null || curRoom.Id <= 0) return;

                SceneType curScene = TryGetCurrentSceneType();
                RoomController rc = TryGetRoomController();
                bool inActiveMatch = curScene == SceneType.Battle
                    || (rc != null && (rc.roomStateType == RoomStateType.CHOICE
                        || rc.roomStateType == RoomStateType.READY
                        || rc.roomStateType == RoomStateType.RUNNING))
                    || IsActiveMatchRoomState(curRoom.State);

                if (inActiveMatch)
                {
                    TryActivateReconnectSession(curRoom, "启动初始化已在重连对局中");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("检查启动重连状态失败：" + ex.Message);
            }
        }

        private void OnConnectS2C(ConnectS2C model, int errId, bool isDispatch)
        {
            EnsureUiSignalHooked();
            if (errId != 0 || model?.Player == null) return;

            if (model.Player.MatchTeamId > 0)
            {
                _lastConnectTeamId = model.Player.MatchTeamId;
            }
        }

        private void OnOnlineSyncRoomIdS2C(OnlineSyncRoomIdS2C model, int errId, bool isDispatch)
        {
            EnsureUiSignalHooked();
            if (errId != 0 || model == null) return;

            if (model.RoomId > 0 && !_sawNormalMatchStart)
            {
                _pendingReconnectRoomId = model.RoomId;
            }
        }

        private void OnCreateMatchTeamS2C(CreateMatchTeamS2C model, int errId, bool isDispatch)
        {
            if (errId != 0 || model?.Team == null || model.Team.Id <= 0) return;

            _liveTeamId = model.Team.Id;
            _liveTeamPlayerCount = model.Team.Players != null ? model.Team.Players.Count : 0;
        }

        private void OnMatchSuccessS2C(MatchSuccessS2C model, int errId, bool isDispatch)
        {
            if (errId != 0) return;

            // 本次进程正常匹配开局：退出启动重连态，并在本地保存当前匹配对局快照供闪退重连使用
            _sawNormalMatchStart = true;
            _pendingReconnectRoomId = 0;
            _session = null;

            try
            {
                Room room = model?.Room;
                if (!_cfg.Enabled || room == null || room.Id <= 0 || IsSpectatingOrReplay()) return;

                long teamId = ResolveLiveTeamIdBeforeCrash(room);
                int playerCount = ResolveLiveTeamPlayerCount();
                SaveSnapshot(new SessionSnapshot
                {
                    RoomId = room.Id,
                    IsMatchRoom = true,
                    TeamId = teamId,
                    TeamPlayerCount = playerCount,
                    RoomPwd = room.Pwd ?? string.Empty,
                    RoomServerId = room.RoomServerId
                }, "MatchSuccessS2C");
            }
            catch (Exception ex)
            {
                Log.Warn("保存匹配开局快照失败：" + ex.Message);
            }
        }

        private void OnStartGameS2C(StartGameS2C model, int errId, bool isDispatch)
        {
            if (errId != 0) return;

            // 本次进程正常开局：退出启动重连跟踪，绝不干扰正常对局
            _sawNormalMatchStart = true;
            _pendingReconnectRoomId = 0;
            _session = null;

            try
            {
                Room room = model?.Room ?? TryGetCurrentRoom();
                if (!_cfg.Enabled || room == null || room.Id <= 0 || IsSpectatingOrReplay() || IsSoloOnlyMode(room.MapType)) return;

                bool isMatch = room.IsMatchRoom || (room.MatchTeamIds != null && room.MatchTeamIds.Count > 0);
                if (isMatch)
                {
                    // 若 MatchSuccessS2C 已为同一 roomId 保存了有效 teamId，不覆盖
                    if (_savedSnapshot != null && _savedSnapshot.RoomId == room.Id && _savedSnapshot.TeamId > 0) return;

                    long teamId = ResolveLiveTeamIdBeforeCrash(room);
                    if (teamId > 0)
                    {
                        SaveSnapshot(new SessionSnapshot
                        {
                            RoomId = room.Id,
                            IsMatchRoom = true,
                            TeamId = teamId,
                            TeamPlayerCount = ResolveLiveTeamPlayerCount(),
                            RoomPwd = room.Pwd ?? string.Empty,
                            RoomServerId = room.RoomServerId
                        }, "StartGameS2C");
                    }
                    return;
                }

                SaveSnapshot(new SessionSnapshot
                {
                    RoomId = room.Id,
                    IsMatchRoom = false,
                    TeamId = 0,
                    TeamPlayerCount = room.Players != null ? room.Players.Count : 0,
                    RoomPwd = room.Pwd ?? string.Empty,
                    RoomServerId = room.RoomServerId
                }, "StartGameS2C");
            }
            catch (Exception ex)
            {
                Log.Warn("保存开局房间快照失败：" + ex.Message);
            }
        }

        private void OnExitRoomS2C(ExitRoomS2C model, int errId, bool isDispatch)
        {
            if (errId != 0 || model == null) return;

            long myId = TryGetMyPlayerId();
            bool isSelfVoluntaryOrDissolve = model.Dissolve || (myId > 0 && model.PlayerId == myId && !model.GameFinish);
            if (!isSelfVoluntaryOrDissolve) return;

            if (_savedSnapshot != null && (_savedSnapshot.RoomId == model.RoomId || model.RoomId == 0))
            {
                ClearSnapshot();
            }

            if (_session != null && (_session.RoomId == model.RoomId || model.RoomId == 0))
            {
                Log.Info("检测到房间解散或主动退出，取消自动回房（roomId=" + _session.RoomId + "）。");
                _session = null;
            }
        }

        private void OnRoomKickPlayerS2C(RoomKickPlayerS2C model, int errId, bool isDispatch)
        {
            if (errId != 0 || model == null) return;

            long myId = TryGetMyPlayerId();
            if (myId <= 0 || model.PlayerId != myId) return;

            if (_savedSnapshot != null && !_savedSnapshot.IsMatchRoom)
            {
                ClearSnapshot();
            }

            if (_session != null && !_session.IsMatchRoom)
            {
                Log.Info("检测到已被房主移出房间，取消自动回房（roomId=" + _session.RoomId + "）。");
                _session = null;
            }
        }

        private void OnExitMatchTeamS2C(ExitMatchTeamS2C model, int errId, bool isDispatch)
        {
            if (errId != 0 || model == null) return;

            long myId = TryGetMyPlayerId();
            if (myId > 0 && model.ExitPlayerId == myId)
            {
                _lastConnectTeamId = 0;
                _liveTeamId = 0;
                _liveTeamPlayerCount = 0;

                if (_savedSnapshot != null && _savedSnapshot.IsMatchRoom)
                {
                    ClearSnapshot();
                }

                if (_session != null && _session.IsMatchRoom)
                {
                    Log.Info("检测到玩家主动退队，取消自动回队。");
                    _session = null;
                }
            }
        }

        private void TryActivateReconnectSession(Room room, string source)
        {
            if (!_cfg.Enabled || room == null || room.Id <= 0) return;
            if (IsSpectatingOrReplay()) return;
            if (IsSoloOnlyMode(room.MapType)) return;

            bool isMatch = room.IsMatchRoom || (room.MatchTeamIds != null && room.MatchTeamIds.Count > 0);
            SessionSnapshot matchedSnap = GetMatchedSnapshotForRoom(room.Id);

            long teamId = 0;
            string teamSource = "none";
            if (isMatch)
            {
                teamId = ResolveReconnectTeamId(room, matchedSnap, out teamSource);
            }

            string pwd = !string.IsNullOrEmpty(room.Pwd)
                ? room.Pwd
                : (matchedSnap != null ? matchedSnap.RoomPwd : string.Empty);
            int serverId = room.RoomServerId != 0
                ? room.RoomServerId
                : (matchedSnap != null ? matchedSnap.RoomServerId : 0);

            if (isMatch && teamId <= 0)
            {
                Log.Info("检测到重连匹配局（roomId=" + room.Id + "），但未获取到自身队伍 ID（"
                    + BuildTeamDiagnosticSummary(room, matchedSnap) + "），跳过自动回队。");
                return;
            }

            if (isMatch)
            {
                int teamSize = ResolveReconnectTeamSize(room, teamId, matchedSnap);
                if (teamSize == 1)
                {
                    Log.Info("检测到单人匹配重连局（roomId=" + room.Id + "，teamId=" + teamId + "，队内人数=1），无需自动回队。");
                    return;
                }
            }

            _session = new ReconnectSession
            {
                Phase = SessionPhase.InReconnectedMatch,
                IsMatchRoom = isMatch,
                RoomId = room.Id,
                RoomPwd = pwd ?? string.Empty,
                RoomServerId = serverId,
                TeamId = teamId
            };
            _pendingReconnectRoomId = 0;

            if (isMatch)
            {
                Log.Info("已锁存启动重连匹配局（来源=" + source + "，roomId=" + room.Id
                    + "，teamId=" + teamId + "，队号来源=" + teamSource + "，"
                    + BuildTeamDiagnosticSummary(room, matchedSnap) + "）。");
            }
            else
            {
                Log.Info("已锁存启动重连自定义房（来源=" + source + "，roomId=" + room.Id
                    + "，serverId=" + serverId + "，命中快照=" + (matchedSnap != null) + "）。");
            }
        }

        // =====================================================================
        // 2. 结算瞬间提前修复 + 回大厅事件驱动兜底（零定时器）
        // =====================================================================

        private void OnGameFinishS2C(GameFinishS2C model, int errId, bool isDispatch)
        {
            EnsureUiSignalHooked();
            if (errId != 0) return;

            // 正常非重连对局顺利结束：清理本地崩溃快照
            if (_session == null)
            {
                if (_savedSnapshot != null && (model == null || model.RoomId == 0 || model.RoomId == _savedSnapshot.RoomId))
                {
                    ClearSnapshot();
                }
                return;
            }

            if (!_cfg.Enabled || _session.Phase != SessionPhase.InReconnectedMatch) return;
            if (model != null && model.RoomId > 0 && _session.RoomId > 0 && model.RoomId != _session.RoomId) return;

            try
            {
                if (TryIsVoluntaryWithdrawal())
                {
                    FinishAndClearSession();
                    return;
                }

                // 补齐可能在对局中同步到的房间信息
                Room curRoom = TryGetCurrentRoom();
                if (curRoom != null && curRoom.Id == _session.RoomId)
                {
                    if (string.IsNullOrEmpty(_session.RoomPwd) && !string.IsNullOrEmpty(curRoom.Pwd))
                    {
                        _session.RoomPwd = curRoom.Pwd;
                    }
                    if (_session.RoomServerId == 0 && curRoom.RoomServerId != 0)
                    {
                        _session.RoomServerId = curRoom.RoomServerId;
                    }
                    if (_session.IsMatchRoom && _session.TeamId <= 0)
                    {
                        SessionSnapshot snap = GetMatchedSnapshotForRoom(curRoom.Id);
                        _session.TeamId = ResolveReconnectTeamId(curRoom, snap, out _);
                    }
                }

                _session.Phase = SessionPhase.AwaitingReturn;

                if (_session.IsMatchRoom)
                {
                    if (!_cfg.ReturnMatchTeam || _session.TeamId <= 0)
                    {
                        FinishAndClearSession();
                        return;
                    }

                    MatchLogic matchLogic = TryGetMatchLogic();
                    MatchData matchData = matchLogic?.matchData;
                    if (matchLogic != null && matchData != null && !matchData.InTeam && !_session.MatchRefreshSentInBattle)
                    {
                        if (matchData.TeamId <= 0)
                        {
                            matchData.TeamId = _session.TeamId;
                        }
                        _session.MatchRefreshSentInBattle = true;
                        matchLogic.RequestRefreshMatchTeamInfoC2S();
                        Log.Info("重连匹配局已结算：趁结算界面静默补拉队伍信息（teamId=" + _session.TeamId + "）。");
                    }
                }
                else
                {
                    if (!_cfg.ReturnCustomRoom || _session.RoomId <= 0)
                    {
                        FinishAndClearSession();
                        return;
                    }
                    Log.Info("重连自定义房已结算：等待返回大厅后校验并恢复原房间（roomId=" + _session.RoomId + "）。");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("处理重连局结算事件失败：" + ex.Message);
            }
        }

        private void OnRefreshMatchTeamInfoS2C(RefreshMatchTeamInfoS2C model, int errId, bool isDispatch)
        {
            if (errId == 0 && model?.Team != null && model.Team.Id > 0)
            {
                _liveTeamId = model.Team.Id;
                _liveTeamPlayerCount = model.Team.Players != null ? model.Team.Players.Count : 0;
            }

            if (!_cfg.Enabled || _session == null || !_session.IsMatchRoom) return;
            if (_session.Phase != SessionPhase.AwaitingReturn) return;

            try
            {
                bool validTeam = errId == 0 && model?.Team != null && model.Team.Id > 0;
                if (validTeam)
                {
                    _session.MatchRefreshReturnedEmpty = false;
                    if (TryGetCurrentSceneType() == SceneType.Battle)
                    {
                        int count = model.Team.Players != null ? model.Team.Players.Count : 0;
                        Log.Info("结算阶段已补齐队伍成员缓存（teamId=" + model.Team.Id + "，人数=" + count + "），确认结算后将由游戏原生逻辑回队。");
                    }
                    return;
                }

                // 服务端确认当前已不在队伍中（可能掉线期间被移出或队伍已解散）
                _session.MatchRefreshReturnedEmpty = true;
                Log.Info("刷新原匹配队伍返回空/错误（errId=" + errId + "，teamId=" + _session.TeamId + "），将在返回大厅后尝试凭队号重进。");

                if (TryGetCurrentSceneType() == SceneType.Home)
                {
                    TryRejoinMatchTeamOnce();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("处理刷新匹配队伍回包失败：" + ex.Message);
            }
        }

        private void OnJoinMatchTeamS2C(JoinMatchTeamS2C model, int errId, bool isDispatch)
        {
            if (errId == 0 && model?.Team != null && model.Team.Id > 0)
            {
                _liveTeamId = model.Team.Id;
                _liveTeamPlayerCount = model.Team.Players != null ? model.Team.Players.Count : 0;
            }

            if (_session == null || !_session.IsMatchRoom || !_session.MatchRejoinAttempted) return;

            if (errId == 0 && model?.Team != null && model.Team.Id > 0)
            {
                Log.Info("已凭原队号成功重进匹配队伍（teamId=" + model.Team.Id + "）。");
            }
            else
            {
                Log.Info("尝试重进原匹配队伍未成功（errId=" + errId + "，可能队伍已解散或需要重新邀请），停止重试。");
            }
            FinishAndClearSession();
        }

        private void OnSyncRoomS2C(SyncRoomS2C model, int errId, bool isDispatch)
        {
            EnsureUiSignalHooked();
            if (!_cfg.Enabled) return;

            try
            {
                Room room = model?.Room;

                // 情况 A：启动后直接重连进入正在进行的对局
                if (errId == 0 && room != null && IsActiveMatchRoomState(room.State))
                {
                    bool isStartupReconnect = !_sawNormalMatchStart
                        && (_pendingReconnectRoomId == 0 || _pendingReconnectRoomId == room.Id);
                    if (isStartupReconnect && (_session == null || _session.RoomId != room.Id))
                    {
                        TryActivateReconnectSession(room, "SyncRoomS2C");
                    }
                    return;
                }

                // 情况 B：重连自定义房结算回到大厅后的同步结果判定
                if (_session == null || _session.IsMatchRoom || _session.Phase != SessionPhase.AwaitingReturn) return;
                if (TryGetCurrentSceneType() != SceneType.Home) return;

                if (TryIsVoluntaryWithdrawal())
                {
                    FinishAndClearSession();
                    return;
                }

                if (errId == 0 && room != null)
                {
                    if (room.State == Room.Types.State.Wait)
                    {
                        return;
                    }

                    if (room.State == Room.Types.State.Finish)
                    {
                        _session.CustomRoomWasFinishing = true;
                        Log.Info("回大厅同步房间时仍处于 Finish 状态，等待房间切回 Wait 推送后自动同步（roomId=" + room.Id + "）。");
                        return;
                    }

                    return;
                }

                _session.CustomSyncFailedInHome = true;

                if (_session.CustomSyncAttemptedInHome)
                {
                    TryRejoinCustomRoomOnce();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("处理 SyncRoomS2C 事件失败：" + ex.Message);
            }
        }

        private void OnRefreshRoomStateS2C(RefreshRoomStateS2C model, int errId, bool isDispatch)
        {
            if (!_cfg.Enabled || errId != 0 || model == null) return;
            if (_session == null || _session.IsMatchRoom || _session.Phase != SessionPhase.AwaitingReturn) return;
            if (!_session.CustomRoomWasFinishing || _session.CustomRetrySyncAfterFinishSent) return;
            if (model.RoomId != _session.RoomId || model.State != Room.Types.State.Wait) return;
            if (TryGetCurrentSceneType() != SceneType.Home) return;

            try
            {
                if (TryIsVoluntaryWithdrawal())
                {
                    FinishAndClearSession();
                    return;
                }

                RoomLogic roomLogic = TryGetRoomLogic();
                if (roomLogic != null)
                {
                    _session.CustomRetrySyncAfterFinishSent = true;
                    _session.CustomSyncAttemptedInHome = true;
                    roomLogic.RequestSyncRoomC2S(_session.RoomId);
                    Log.Info("监听到原房间已切回等待态，补发一次房间同步（roomId=" + _session.RoomId + "）。");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("处理 RefreshRoomStateS2C 失败：" + ex.Message);
            }
        }

        private void OnJoinRoomS2C(JoinRoomS2C model, int errId, bool isDispatch)
        {
            if (_session == null || _session.IsMatchRoom || !_session.CustomRejoinAttempted) return;

            if (errId == 0 && model?.Room != null)
            {
                Log.Info("已成功重新进入原自定义房间（roomId=" + model.Room.Id + "）。");
            }
            else
            {
                Log.Info("尝试重新进入原自定义房间未成功（errId=" + errId + "，可能已解散、满员或已开下局），停止重试。");
            }
            FinishAndClearSession();
        }

        private void OnPanelShown(UIPanelType panelType)
        {
            if (!_cfg.Enabled) return;

            // 仍在战斗场景（例如刚打开 UI.BattleSettlementPanel 结算页）时绝不误清理待恢复会话
            if (TryGetCurrentSceneType() != SceneType.Home) return;

            // 正常登录回到大厅且无任何待重连对局时，自动清理之前闪退未重连遗留的过期快照
            if (_session == null)
            {
                if (panelType == UIPanelType.Home
                    && _savedSnapshot != null
                    && _pendingReconnectRoomId == 0
                    && TryGetConnectRoomId() == 0
                    && TryGetCurrentRoom() == null)
                {
                    ClearSnapshot();
                    Log.Info("正常进入大厅且无待重连对局，已清理过期对局快照。");
                }
                return;
            }

            if (_session.Phase != SessionPhase.AwaitingReturn) return;

            try
            {
                if (_session.IsMatchRoom && panelType == UIPanelType.Match)
                {
                    Log.Info("重连对局结束后已顺利回到匹配队伍（teamId=" + _session.TeamId + "）。");
                    FinishAndClearSession();
                    return;
                }
                if (!_session.IsMatchRoom && panelType == UIPanelType.RoomWait)
                {
                    Log.Info("重连对局结束后已顺利回到原自定义房间（roomId=" + _session.RoomId + "）。");
                    FinishAndClearSession();
                    return;
                }

                if (TryIsVoluntaryWithdrawal())
                {
                    FinishAndClearSession();
                    return;
                }

                if (panelType != UIPanelType.Home && panelType != UIPanelType.MatchEntrance)
                {
                    FinishAndClearSession();
                    return;
                }

                if (_session.IsMatchRoom)
                {
                    HandlePostMatchHomeForMatchTeam(panelType);
                }
                else if (panelType == UIPanelType.Home)
                {
                    HandlePostMatchHomeForCustomRoom();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("回大厅兜底恢复队伍/房间失败：" + ex.Message);
            }
        }

        private void HandlePostMatchHomeForMatchTeam(UIPanelType panelType)
        {
            if (!_cfg.ReturnMatchTeam || _session == null || _session.TeamId <= 0)
            {
                FinishAndClearSession();
                return;
            }

            if (_session.MatchRefreshReturnedEmpty)
            {
                TryRejoinMatchTeamOnce();
                return;
            }

            MatchLogic matchLogic = TryGetMatchLogic();
            MatchData matchData = matchLogic?.matchData;
            if (matchLogic == null || matchData == null) return;

            if (!_session.MatchRefreshSentInHome && (panelType == UIPanelType.Home || !matchData.InTeam))
            {
                if (matchData.TeamId <= 0)
                {
                    matchData.TeamId = _session.TeamId;
                }
                _session.MatchRefreshSentInHome = true;
                matchLogic.RequestRefreshMatchTeamInfoC2S();
                Log.Info("结算返回大厅后补拉匹配队伍信息（teamId=" + _session.TeamId + "）。");
            }
        }

        private void HandlePostMatchHomeForCustomRoom()
        {
            if (!_cfg.ReturnCustomRoom || _session == null || _session.RoomId <= 0)
            {
                FinishAndClearSession();
                return;
            }

            if (_session.CustomSyncFailedInHome)
            {
                TryRejoinCustomRoomOnce();
                return;
            }

            if (!_session.CustomSyncAttemptedInHome)
            {
                RoomLogic roomLogic = TryGetRoomLogic();
                if (roomLogic != null)
                {
                    _session.CustomSyncAttemptedInHome = true;
                    roomLogic.RequestSyncRoomC2S(_session.RoomId);
                    Log.Info("结算返回大厅未自动进房，补发一次原房间同步（roomId=" + _session.RoomId + "）。");
                }
            }
        }

        private void TryRejoinMatchTeamOnce()
        {
            if (_session == null || !_session.IsMatchRoom || _session.MatchRejoinAttempted) return;

            if (!_cfg.RejoinMatchTeamIfRemoved || _session.TeamId <= 0 || TryIsVoluntaryWithdrawal())
            {
                FinishAndClearSession();
                return;
            }

            MatchLogic matchLogic = TryGetMatchLogic();
            if (matchLogic == null)
            {
                FinishAndClearSession();
                return;
            }

            _session.MatchRejoinAttempted = true;
            matchLogic.RequestJoinMatchTeamC2S(0, _session.TeamId);
            Log.Info("原匹配队伍状态已丢失，尝试凭原队号重新加入一次（teamId=" + _session.TeamId + "）。");
        }

        private void TryRejoinCustomRoomOnce()
        {
            if (_session == null || _session.IsMatchRoom || _session.CustomRejoinAttempted) return;

            if (!_cfg.ReturnCustomRoom || _session.RoomId <= 0 || TryIsVoluntaryWithdrawal())
            {
                FinishAndClearSession();
                return;
            }

            RoomLogic roomLogic = TryGetRoomLogic();
            if (roomLogic == null)
            {
                FinishAndClearSession();
                return;
            }

            _session.CustomRejoinAttempted = true;
            roomLogic.RequestJoinRoomC2S(_session.RoomId, _session.RoomPwd ?? string.Empty, _session.RoomServerId);
            Log.Info("同步原自定义房未成功，尝试重新进入一次（roomId=" + _session.RoomId + "）。");
        }

        // =====================================================================
        // 辅助方法（全部带 hasInstance 防护）
        // =====================================================================

        private void SaveSnapshot(SessionSnapshot snapshot, string source)
        {
            if (snapshot == null || snapshot.RoomId <= 0) return;
            if (snapshot.PlayerId <= 0) snapshot.PlayerId = TryGetMyPlayerId();
            _savedSnapshot = snapshot;
            if (snapshot.Save(_snapshotFilePath, Log))
            {
                Log.Info("已保存开局对局快照（来源=" + source + "，roomId=" + snapshot.RoomId
                    + "，isMatch=" + snapshot.IsMatchRoom + "，teamId=" + snapshot.TeamId
                    + "，人数=" + snapshot.TeamPlayerCount + "）。");
            }
        }

        private SessionSnapshot GetMatchedSnapshotForRoom(long roomId)
        {
            if (_savedSnapshot == null || _savedSnapshot.RoomId != roomId) return null;
            long myId = TryGetMyPlayerId();
            if (_savedSnapshot.PlayerId > 0 && myId > 0 && _savedSnapshot.PlayerId != myId) return null;
            return _savedSnapshot;
        }

        private int ResolveReconnectTeamSize(Room room, long teamId, SessionSnapshot matchedSnap)
        {
            if (matchedSnap != null && matchedSnap.TeamPlayerCount >= 2)
            {
                return matchedSnap.TeamPlayerCount;
            }

            int inRoomCount = 0;
            if (room?.Players != null && teamId > 0)
            {
                for (int i = 0; i < room.Players.Count; i++)
                {
                    Player p = room.Players[i];
                    if (p != null && p.MatchTeamId == teamId)
                    {
                        inRoomCount++;
                    }
                }
            }
            if (inRoomCount > 0) return inRoomCount;

            MatchData md = TryGetMatchData();
            if (md?.TeamPlayers != null && md.TeamPlayers.Count > 0) return md.TeamPlayers.Count;

            return matchedSnap != null ? matchedSnap.TeamPlayerCount : 0;
        }

        private void ClearSnapshot()
        {
            _savedSnapshot = null;
            SessionSnapshot.Clear(_snapshotFilePath, Log);
        }

        private void FinishAndClearSession()
        {
            _session = null;
            ClearSnapshot();
        }

        private long ResolveLiveTeamIdBeforeCrash(Room room)
        {
            MatchData matchData = TryGetMatchData();
            if (matchData != null && matchData.TeamId > 0) return matchData.TeamId;
            if (_liveTeamId > 0) return _liveTeamId;

            long accountTeamId = TryGetAccountTeamId();
            if (accountTeamId > 0) return accountTeamId;
            if (_lastConnectTeamId > 0) return _lastConnectTeamId;

            long selfInRoom = TryGetSelfTeamIdFromRoomPlayers(room);
            if (selfInRoom > 0) return selfInRoom;

            if (room?.MatchTeamIds != null && room.MatchTeamIds.Count == 1 && room.MatchTeamIds[0] > 0)
            {
                return room.MatchTeamIds[0];
            }

            return 0;
        }

        private int ResolveLiveTeamPlayerCount()
        {
            MatchData matchData = TryGetMatchData();
            if (matchData?.TeamPlayers != null && matchData.TeamPlayers.Count > 0)
            {
                return matchData.TeamPlayers.Count;
            }
            return _liveTeamPlayerCount;
        }

        private long ResolveReconnectTeamId(Room room, SessionSnapshot matchedSnap, out string source)
        {
            MatchData matchData = TryGetMatchData();
            if (matchData != null && matchData.TeamId > 0)
            {
                source = "MatchData";
                return matchData.TeamId;
            }

            long accountTeamId = TryGetAccountTeamId();
            if (accountTeamId > 0)
            {
                source = "AccountPlayer";
                return accountTeamId;
            }

            if (_lastConnectTeamId > 0)
            {
                source = "ConnectS2C";
                return _lastConnectTeamId;
            }

            long selfInRoom = TryGetSelfTeamIdFromRoomPlayers(room);
            if (selfInRoom > 0)
            {
                source = "RoomPlayers";
                return selfInRoom;
            }

            if (matchedSnap != null && matchedSnap.TeamId > 0)
            {
                source = "SessionSnapshot";
                return matchedSnap.TeamId;
            }

            // 仅当整局只有 1 支队伍时才安全回退取唯一队伍 ID，绝不误猜路人队
            if (room?.MatchTeamIds != null && room.MatchTeamIds.Count == 1 && room.MatchTeamIds[0] > 0)
            {
                source = "SingleMatchTeamId";
                return room.MatchTeamIds[0];
            }

            source = "none";
            return 0;
        }

        private long TryGetSelfTeamIdFromRoomPlayers(Room room)
        {
            if (room?.Players == null) return 0;
            long myId = TryGetMyPlayerId();
            if (myId <= 0) return 0;

            for (int i = 0; i < room.Players.Count; i++)
            {
                Player p = room.Players[i];
                if (p != null && p.Id == myId && p.MatchTeamId > 0)
                {
                    return p.MatchTeamId;
                }
            }
            return 0;
        }

        private string BuildTeamDiagnosticSummary(Room room, SessionSnapshot matchedSnap)
        {
            MatchData md = TryGetMatchData();
            long mdTeamId = md != null ? md.TeamId : 0;
            long accTeamId = TryGetAccountTeamId();
            long roomSelfTeamId = TryGetSelfTeamIdFromRoomPlayers(room);
            long snapTeamId = matchedSnap != null ? matchedSnap.TeamId : 0;

            var sb = new StringBuilder();
            sb.Append("md=").Append(mdTeamId)
              .Append(", acc=").Append(accTeamId)
              .Append(", roomSelf=").Append(roomSelfTeamId)
              .Append(", snap=").Append(snapTeamId)
              .Append(", roomTeamIds=[");
            if (room?.MatchTeamIds != null)
            {
                for (int i = 0; i < room.MatchTeamIds.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(room.MatchTeamIds[i]);
                }
            }
            sb.Append(']');
            return sb.ToString();
        }

        private string ResolveSnapshotFilePath()
        {
            string dir = (Context != null && !string.IsNullOrEmpty(Context.Directory))
                ? Context.Directory
                : SdkPath.GetModDirectory(ModId);
            return SdkPath.Combine(dir, "session.json");
        }

        private static bool IsActiveMatchRoomState(Room.Types.State state)
        {
            return state == Room.Types.State.ChoiceHero
                || state == Room.Types.State.ChoiceSkin
                || state == Room.Types.State.Ready1
                || state == Room.Types.State.Running;
        }

        private static bool IsSoloOnlyMode(int mapType)
        {
            MapModeType m = (MapModeType)mapType;
            return m == MapModeType.Novice
                || m == MapModeType.CampaignPvp
                || m == MapModeType.CampaignPve
                || m == MapModeType.PracticePvp
                || m == MapModeType.PracticePve
                || m == MapModeType.Pvenovice
                || m == MapModeType.HeroTrial;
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

        private static bool TryIsVoluntaryWithdrawal()
        {
            RoomLogic roomLogic = TryGetRoomLogic();
            return roomLogic != null && roomLogic.voluntaryWithdrawal;
        }

        private static SceneType TryGetCurrentSceneType()
        {
            if (!SimpleSingletonProvider<Core.Scene.SceneManager>.hasInstance) return SceneType.None;
            ReactiveProperty<SceneType> prop = SimpleSingletonProvider<Core.Scene.SceneManager>.inst?.currentType;
            return prop != null ? prop.Value : SceneType.None;
        }

        private static long TryGetConnectRoomId()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return 0;
            GameLogicManager glm = SimpleSingletonProvider<GameLogicManager>.inst;
            return glm != null ? glm.connectRoomId : 0;
        }

        private static RoomLogic TryGetRoomLogic()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return null;
            return SimpleSingletonProvider<GameLogicManager>.inst?.room;
        }

        private static RoomController TryGetRoomController()
        {
            return TryGetRoomLogic()?.roomController;
        }

        private static Room TryGetCurrentRoom()
        {
            return TryGetRoomLogic()?.curRoomInfo?.info;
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

        private static long TryGetMyPlayerId()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return 0;
            AccountLogic account = SimpleSingletonProvider<GameLogicManager>.inst?.account;
            return account != null ? account.GetPlayerID() : 0;
        }

        private static long TryGetAccountTeamId()
        {
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance) return 0;
            Player info = SimpleSingletonProvider<GameLogicManager>.inst?.account?.GetPlayerInfo();
            return info != null ? info.MatchTeamId : 0;
        }
    }
}
