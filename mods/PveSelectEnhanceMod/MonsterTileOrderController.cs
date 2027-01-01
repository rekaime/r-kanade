using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using CesiumLoader.SDK.Logging;
using CesiumLoader.SDK.Networking;
using Core.Net;
using Core.Scene;
using Core.Unit;
using Cysharp.Threading.Tasks;
using GameLogic;
using party.model;
using party.protocol;
using Tools;
using UI;

namespace PveSelectEnhanceMod
{
    /// <summary>
    /// PVE 同格怪物按挑战顺序从左到右排列子模块（纯事件驱动，零 OnUpdate 轮询）：
    /// 1) 仅在 SceneType.Battle × RoomStateType.RUNNING × 非回放 × 显式 PVE 模式白名单（Pve/CampaignPve/PracticePve/MutatorPve）生效；
    /// 2) 收口挂接 5 个低频时机：BattleStart 完成信号 showActionMask(false)、MapIndexChangeS2C 切图保护与后置、
    ///    MonsterRefreshS2C 前置记序+后置重排、ChangePlayerSlotS2C 后置、SyncRoomS2C 后置，严格避开 BattleStart / MapSceneChange 跨 await 窗口；
    /// 3) 总开关或子开关关闭/卸载时零事件挂载并精确回滚，连续异常自动熔断停用。
    /// </summary>
    internal sealed class MonsterTileOrderController
    {
        private const string RpcLabel = "PveSelectEnhanceMod.TileOrder";
        private const int MaxConsecutiveErrors = 3;
        private const BindingFlags AnyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly FieldInfo FieldCharacterMove =
            typeof(Character).GetField("move", AnyInstance);
        private static readonly FieldInfo FieldMovePathQueue =
            typeof(CharacterMove).GetField("pathQueue", AnyInstance);
        private static readonly MethodInfo MethodDotweenIsTweening =
            ResolveDotweenIsTweeningMethod();

        private readonly ModLogger _log;
        private readonly MonsterOrderTracker _tracker = new MonsterOrderTracker();
        private readonly Action<bool> _onShowActionMaskCallback;

        private IDisposable _monsterRefreshSub;
        private IDisposable _changePlayerSlotSub;
        private IDisposable _syncRoomSub;
        private IDisposable _mapIndexChangeSub;
        private BattleLogic _subscribedBattle;

        private bool _active;
        private bool _initialDeployDoneForBattle;
        private bool _hasPendingMultiTileDeploy;
        private int _mapChangeDepth;
        private long _trackedRoomId;
        private int _trackedMapIndex = -1;
        private int _syncGeneration;
        private int _consecutiveErrors;

        public MonsterTileOrderController(ModLogger log)
        {
            _log = log;
            _onShowActionMaskCallback = OnShowActionMask;
        }

        public void SetActive(bool active)
        {
            if (_active == active)
                return;

            _active = active;
            _consecutiveErrors = 0;

            if (!active)
            {
                DetachAllHooks();
                if (_mapChangeDepth == 0)
                {
                    TryRollbackCurrentBattle("关闭同格排序");
                }
                ResetBattleTracking();
                return;
            }

            AttachRpcHooks();
            if (_mapChangeDepth > 0)
                return;

            try
            {
                if (TryGetActivePveBattle(out BattleLogic battle, out RoomInfo roomInfo))
                {
                    EnsureBattleSignalSubscribed(battle);
                    if (battle.clientFinishReady)
                    {
                        SyncRoomScopeIfChanged(roomInfo);
                        SyncMonsterOrder(
                            battle,
                            roomInfo,
                            preferredLandId: 0,
                            forceDeployAllMultiMonsterTiles: true,
                            reason: "启用同格排序");
                        _initialDeployDoneForBattle = true;
                    }
                }
            }
            catch (Exception ex)
            {
                HandleRuntimeError("启用同格排序同步时异常", ex);
            }
        }

        public void OnBattleSceneChanged(bool isBattle)
        {
            _consecutiveErrors = 0;

            if (!isBattle)
            {
                DetachBattleSignal();
                ResetBattleTracking();
                return;
            }

            ResetBattleTracking();

            if (!_active || _mapChangeDepth > 0)
                return;

            try
            {
                if (TryGetActivePveBattle(out BattleLogic battle, out RoomInfo roomInfo))
                {
                    EnsureBattleSignalSubscribed(battle);
                    if (battle.clientFinishReady)
                    {
                        SyncRoomScopeIfChanged(roomInfo);
                        SyncMonsterOrder(
                            battle,
                            roomInfo,
                            preferredLandId: 0,
                            forceDeployAllMultiMonsterTiles: true,
                            reason: "进入战斗同步");
                        _initialDeployDoneForBattle = true;
                    }
                }
            }
            catch (Exception ex)
            {
                HandleRuntimeError("进入战斗初始化排序时异常", ex);
            }
        }

        public int GetSpawnOrderHint(long entityId)
        {
            return _active ? _tracker.GetSpawnOrderHint(entityId) : int.MaxValue;
        }

        public void Dispose()
        {
            _active = false;
            DetachAllHooks();
            if (_mapChangeDepth == 0)
            {
                TryRollbackCurrentBattle("模组卸载");
            }
            ResetBattleTracking();
        }

        private void ResetBattleTracking()
        {
            _tracker.Reset();
            _initialDeployDoneForBattle = false;
            _hasPendingMultiTileDeploy = false;
            _trackedRoomId = 0;
            _trackedMapIndex = -1;
        }

        private void SyncRoomScopeIfChanged(RoomInfo roomInfo)
        {
            if (roomInfo == null)
                return;

            long roomId = roomInfo.Id;
            int mapIndex = roomInfo.MapIndex;
            bool roomChanged = _trackedRoomId != 0 && roomId != 0 && roomId != _trackedRoomId;
            bool mapChanged = _trackedMapIndex >= 0 && mapIndex != _trackedMapIndex;

            if (roomChanged || mapChanged)
            {
                _tracker.Reset();
                _initialDeployDoneForBattle = false;
                _hasPendingMultiTileDeploy = false;
            }

            if (roomId != 0)
            {
                _trackedRoomId = roomId;
            }
            _trackedMapIndex = mapIndex;
        }

        private void AttachRpcHooks()
        {
            if (_mapIndexChangeSub == null)
            {
                _mapIndexChangeSub = RpcCallbackHub.Intercept<MapIndexChangeS2CRPC, MapIndexChangeS2C>(
                    OnMapIndexChangeIntercept, 0, RpcLabel);
            }

            if (_monsterRefreshSub == null)
            {
                _monsterRefreshSub = RpcCallbackHub.Intercept<MonsterRefreshS2CRPC, MonsterRefreshS2C>(
                    OnMonsterRefreshIntercept, 0, RpcLabel);
            }

            if (_changePlayerSlotSub == null)
            {
                _changePlayerSlotSub = RpcCallbackHub.Intercept<ChangePlayerSlotS2CRPC, ChangePlayerSlotS2C>(
                    OnChangePlayerSlotIntercept, 0, RpcLabel);
            }

            if (_syncRoomSub == null)
            {
                _syncRoomSub = RpcCallbackHub.Intercept<SyncRoomS2CRPC, SyncRoomS2C>(
                    OnSyncRoomIntercept, 0, RpcLabel);
            }
        }

        private void DetachAllHooks()
        {
            DetachBattleSignal();
            DisposeSub(ref _mapIndexChangeSub);
            DisposeSub(ref _monsterRefreshSub);
            DisposeSub(ref _changePlayerSlotSub);
            DisposeSub(ref _syncRoomSub);
        }

        private static void DisposeSub(ref IDisposable sub)
        {
            if (sub == null)
                return;

            try
            {
                sub.Dispose();
            }
            catch
            {
                // 卸载时忽略底层清理异常，避免阻断其他清理步骤
            }
            finally
            {
                sub = null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void EnsureBattleSignalSubscribed(BattleLogic battle)
        {
            if (battle == null || battle.signal == null || battle.signal.showActionMask == null)
                return;

            if (ReferenceEquals(_subscribedBattle, battle))
                return;

            DetachBattleSignal();
            battle.signal.showActionMask.AddListener(_onShowActionMaskCallback);
            _subscribedBattle = battle;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DetachBattleSignal()
        {
            if (_subscribedBattle != null &&
                _subscribedBattle.signal != null &&
                _subscribedBattle.signal.showActionMask != null)
            {
                _subscribedBattle.signal.showActionMask.RemoveListener(_onShowActionMaskCallback);
            }

            _subscribedBattle = null;
        }

        private void OnShowActionMask(bool showMask)
        {
            // showActionMask(false) 也会由 CardWindow.OnHide 频繁触发；开局首同步完成后首行短路退出
            if (showMask || !_active || _mapChangeDepth > 0 || _initialDeployDoneForBattle)
                return;

            try
            {
                if (!TryGetActivePveBattle(out BattleLogic battle, out RoomInfo roomInfo))
                    return;

                if (!battle.clientFinishReady)
                    return;

                SyncRoomScopeIfChanged(roomInfo);
                SyncMonsterOrder(
                    battle,
                    roomInfo,
                    preferredLandId: 0,
                    forceDeployAllMultiMonsterTiles: true,
                    reason: "对局就绪");
                _initialDeployDoneForBattle = true;
            }
            catch (Exception ex)
            {
                HandleRuntimeError("处理对局就绪排序时异常", ex);
            }
        }

        private async UniTask OnMapIndexChangeIntercept(
            RpcCallbackContext<MapIndexChangeS2C> ctx,
            Func<UniTask> next)
        {
            // MapIndexChangeS2C 会直接 await MapSceneChange() -> BattleStart(false)，期间不重置 clientFinishReady；
            // 用 _mapChangeDepth 屏蔽切图窗口内的并发改写，并在完成后立即为新阶段地图重建基线与排序。
            bool entered = _active && ctx.ErrorId == 0;
            if (entered)
            {
                _mapChangeDepth++;
                ResetBattleTracking();
            }

            try
            {
                await next();
            }
            finally
            {
                if (entered && _mapChangeDepth > 0)
                {
                    _mapChangeDepth--;
                }
            }

            if (!_active || _mapChangeDepth > 0 || ctx.ErrorId != 0)
                return;

            try
            {
                if (!TryGetActivePveBattle(out BattleLogic battle, out RoomInfo roomInfo))
                    return;

                EnsureBattleSignalSubscribed(battle);
                if (!battle.clientFinishReady)
                    return;

                SyncRoomScopeIfChanged(roomInfo);
                SyncMonsterOrder(
                    battle,
                    roomInfo,
                    preferredLandId: 0,
                    forceDeployAllMultiMonsterTiles: true,
                    reason: "切图同步");
                _initialDeployDoneForBattle = true;
            }
            catch (Exception ex)
            {
                HandleRuntimeError("处理切图后怪物重排时异常", ex);
            }
        }

        private async UniTask OnMonsterRefreshIntercept(
            RpcCallbackContext<MonsterRefreshS2C> ctx,
            Func<UniTask> next)
        {
            long spawnedId = 0;
            if (_active && _mapChangeDepth == 0 && ctx.ErrorId == 0 && ctx.Model != null && ctx.Model.Monster != null)
            {
                try
                {
                    // 在 await next() 前先以 RoomInfo.Monsters 补全既有怪物基线，再登记新刷怪 spawnSeq，
                    // 既防首包刷怪抢占 spawnSeq=1 导致与存量同权重老怪序反转，也防多只同时刷怪预加载完成乱序
                    if (TryGetActivePveBattle(out _, out RoomInfo preRoomInfo))
                    {
                        SyncRoomScopeIfChanged(preRoomInfo);
                        SeedSpawnOrderFromRoom(preRoomInfo);
                        spawnedId = ctx.Model.Monster.Id;
                        _tracker.RegisterSpawn(spawnedId);
                    }
                }
                catch (Exception ex)
                {
                    HandleRuntimeError("预登记刷怪序号时异常", ex);
                }
            }

            await next();

            if (!_active || _mapChangeDepth > 0 || ctx.ErrorId != 0 || spawnedId <= 0)
                return;

            try
            {
                if (!TryGetActivePveBattle(out BattleLogic battle, out RoomInfo roomInfo))
                    return;

                if (!battle.clientFinishReady)
                    return;

                EnsureBattleSignalSubscribed(battle);
                SyncRoomScopeIfChanged(roomInfo);
                int landId = TryGetMonsterStandLandIdSafe(battle, spawnedId);
                SyncMonsterOrder(
                    battle,
                    roomInfo,
                    preferredLandId: landId,
                    forceDeployAllMultiMonsterTiles: false,
                    reason: "刷怪同步");
            }
            catch (Exception ex)
            {
                HandleRuntimeError("处理刷怪站位排序时异常", ex);
            }
        }

        private async UniTask OnChangePlayerSlotIntercept(
            RpcCallbackContext<ChangePlayerSlotS2C> ctx,
            Func<UniTask> next)
        {
            await next();

            if (!_active || _mapChangeDepth > 0 || ctx.ErrorId != 0)
                return;

            try
            {
                if (!TryGetActivePveBattle(out BattleLogic battle, out RoomInfo roomInfo))
                    return;

                if (!battle.clientFinishReady)
                    return;

                EnsureBattleSignalSubscribed(battle);
                SyncRoomScopeIfChanged(roomInfo);
                SyncMonsterOrder(
                    battle,
                    roomInfo,
                    preferredLandId: 0,
                    forceDeployAllMultiMonsterTiles: false,
                    reason: "换位纠偏");
            }
            catch (Exception ex)
            {
                HandleRuntimeError("处理换位后怪物重排时异常", ex);
            }
        }

        private async UniTask OnSyncRoomIntercept(
            RpcCallbackContext<SyncRoomS2C> ctx,
            Func<UniTask> next)
        {
            int syncGenBefore = _syncGeneration;

            await next();

            if (!_active || _mapChangeDepth > 0 || ctx.ErrorId != 0)
                return;

            try
            {
                if (!TryGetActivePveBattle(out BattleLogic battle, out RoomInfo roomInfo))
                    return;

                EnsureBattleSignalSubscribed(battle);
                if (!battle.clientFinishReady)
                    return;

                SyncRoomScopeIfChanged(roomInfo);
                // 冷重连期间 BattleStart 已触发 OnShowActionMask 完成全格刷新（_syncGeneration 已递增），
                // 此时仅在后续 DealReconnectCache 改变了顺序时重刷；热重连（UpdateMonsterByReconnect）则全格重刷。
                bool forceDeploy = !_initialDeployDoneForBattle || (_syncGeneration == syncGenBefore);
                SyncMonsterOrder(
                    battle,
                    roomInfo,
                    preferredLandId: 0,
                    forceDeployAllMultiMonsterTiles: forceDeploy,
                    reason: "重连同步");
                _initialDeployDoneForBattle = true;
            }
            catch (Exception ex)
            {
                HandleRuntimeError("处理重连房间怪物重排时异常", ex);
            }
        }

        private void SyncMonsterOrder(
            BattleLogic battle,
            RoomInfo roomInfo,
            int preferredLandId,
            bool forceDeployAllMultiMonsterTiles,
            string reason)
        {
            if (battle == null || battle.PlayerDatas == null || battle.PlayerDatas.Count == 0)
                return;

            SeedSpawnOrderFromRoom(roomInfo);

            List<MonsterOrderSnapshotEntry> snapshot = BuildSnapshot(battle.PlayerDatas);
            bool changed = _tracker.ComputeSortedPermutation(snapshot, out int[] permutation);
            if (changed)
            {
                MonsterOrderTracker.ApplyPermutation(battle.PlayerDatas, permutation);
            }

            _syncGeneration++;
            _consecutiveErrors = 0;

            bool effectiveForceDeploy = forceDeployAllMultiMonsterTiles || _hasPendingMultiTileDeploy;
            if (!changed && !effectiveForceDeploy)
                return;

            int deployedCount = DeployAffectedTilesSafe(
                battle,
                preferredLandId: (changed && preferredLandId > 0 && !effectiveForceDeploy) ? preferredLandId : 0,
                deployAllMultiMonsterTiles: effectiveForceDeploy || (changed && preferredLandId <= 0),
                out string skipNote);

            _hasPendingMultiTileDeploy = !string.IsNullOrEmpty(skipNote);

            if (changed || deployedCount > 0 || !string.IsNullOrEmpty(skipNote))
            {
                string suffix = string.IsNullOrEmpty(skipNote) ? string.Empty : ("（跳过=" + skipNote + "）");
                _log?.Info(string.Format(
                    "[同格排序] {0}：列表重排={1}，刷新多怪格={2}{3}。",
                    reason,
                    changed,
                    deployedCount,
                    suffix));
            }
        }

        private void TryRollbackCurrentBattle(string reason)
        {
            if (!_tracker.HasMutated || _mapChangeDepth > 0)
                return;

            try
            {
                if (!TryGetActivePveBattle(out BattleLogic battle, out _))
                    return;

                if (battle == null || !battle.clientFinishReady || battle.PlayerDatas == null || battle.PlayerDatas.Count == 0)
                    return;

                List<MonsterOrderSnapshotEntry> snapshot = BuildSnapshot(battle.PlayerDatas);
                bool changed = _tracker.ComputeRestorePermutation(snapshot, out int[] permutation);
                if (!changed)
                    return;

                MonsterOrderTracker.ApplyPermutation(battle.PlayerDatas, permutation);
                int deployedCount = DeployAffectedTilesSafe(
                    battle,
                    preferredLandId: 0,
                    deployAllMultiMonsterTiles: true,
                    out string skipNote);

                string suffix = string.IsNullOrEmpty(skipNote) ? string.Empty : ("（跳过=" + skipNote + "）");
                _log?.Info(string.Format(
                    "[同格排序] {0}：已还原怪物原序并重刷 {1} 个多怪格{2}。",
                    reason,
                    deployedCount,
                    suffix));
            }
            catch (Exception ex)
            {
                _log?.Warn("还原怪物排序时异常：" + ex.Message);
            }
        }

        private void SeedSpawnOrderFromRoom(RoomInfo roomInfo)
        {
            if (roomInfo == null || roomInfo.Monsters == null || roomInfo.Monsters.Count == 0)
                return;

            var ids = new List<long>(roomInfo.Monsters.Count);
            for (int i = 0; i < roomInfo.Monsters.Count; i++)
            {
                RoomPlayer monster = roomInfo.Monsters[i];
                if (monster != null && monster.Id > 0)
                {
                    ids.Add(monster.Id);
                }
            }

            _tracker.SeedSpawnOrder(ids);
        }

        private static List<MonsterOrderSnapshotEntry> BuildSnapshot(List<BattlePlayerData> playerDatas)
        {
            var result = new List<MonsterOrderSnapshotEntry>(playerDatas.Count);
            for (int i = 0; i < playerDatas.Count; i++)
            {
                BattlePlayerData pd = playerDatas[i];
                if (pd == null || pd.player == null)
                {
                    result.Add(new MonsterOrderSnapshotEntry(i, 0L, isMonster: false, actionWeight: 0, monsterIndex: 0));
                    continue;
                }

                bool isMonster = pd.characterType == CharacterType.Monster;
                Hero hero = pd.player.Hero;
                int actionWeight = hero != null ? hero.ActionWeight : 0;
                int monsterIndex = hero != null ? hero.MonsterIndex : 0;
                result.Add(new MonsterOrderSnapshotEntry(i, pd.player.Id, isMonster, actionWeight, monsterIndex));
            }

            return result;
        }

        /// <summary>
        /// 所有 Unity Object 判空与 DeployPlayers 调用统一隔离在 NoInlining 无 try/catch 方法中，满足 HybridCLR CESIUM004。
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int DeployAffectedTilesSafe(
            BattleLogic battle,
            int preferredLandId,
            bool deployAllMultiMonsterTiles,
            out string skipNote)
        {
            skipNote = null;

            if (battle == null || battle.PlayerDatas == null || battle.PlayerDatas.Count == 0)
                return 0;

            if (!SimpleSingletonProvider<LandManager>.hasInstance)
                return 0;

            LandManager landMgr = SimpleSingletonProvider<LandManager>.inst;
            if (landMgr == null)
                return 0;

            var aliveMonstersByLand = new Dictionary<int, int>();
            var movingLands = new HashSet<int>();
            List<BattlePlayerData> list = battle.PlayerDatas;

            for (int i = 0; i < list.Count; i++)
            {
                BattlePlayerData pd = list[i];
                if (pd == null)
                    continue;

                bool isMonster = pd.characterType == CharacterType.Monster;
                if (isMonster)
                {
                    if (pd.Property == null || pd.Property.HP == null || pd.Property.HP.Value <= 0)
                        continue;
                }

                Character ch = pd.CharacterInst;
                if (ch == null)
                    continue;

                if (ch.characterAnimator == null || ch.characterAnimator.IsHide())
                    continue;

                // BattleLogic.DeployPlayers(int) 内部未对 standLand 判空；若存在半初始化活跃单位则安全跳过本次重排
                UnitLand standLand = ch.standLand;
                if (standLand == null)
                {
                    skipNote = "存在未就绪单位(standLand=null)";
                    return 0;
                }

                int landId = standLand.Id;
                if (landId <= 0)
                    continue;

                CollectMovingLandsSafe(ch, landId, movingLands);

                if (isMonster)
                {
                    aliveMonstersByLand.TryGetValue(landId, out int cur);
                    aliveMonstersByLand[landId] = cur + 1;
                }
            }

            int deployed = 0;
            if (preferredLandId > 0 && !deployAllMultiMonsterTiles)
            {
                if (aliveMonstersByLand.TryGetValue(preferredLandId, out int mCount) &&
                    MonsterOrderTracker.ShouldDeployTile(mCount))
                {
                    if (movingLands.Contains(preferredLandId))
                    {
                        skipNote = "目标格移动中(land=" + preferredLandId + ")";
                    }
                    else if (landMgr.GetLandById(preferredLandId) == null)
                    {
                        skipNote = "目标格缺失(land=" + preferredLandId + ")";
                    }
                    else
                    {
                        battle.DeployPlayers(preferredLandId);
                        deployed = 1;
                    }
                }

                return deployed;
            }

            int skippedMoving = 0;
            int skippedMissing = 0;
            foreach (KeyValuePair<int, int> kv in aliveMonstersByLand)
            {
                int landId = kv.Key;
                if (!MonsterOrderTracker.ShouldDeployTile(kv.Value))
                    continue;
                if (movingLands.Contains(landId))
                {
                    skippedMoving++;
                    continue;
                }
                if (landMgr.GetLandById(landId) == null)
                {
                    skippedMissing++;
                    continue;
                }

                battle.DeployPlayers(landId);
                deployed++;
            }

            if (skippedMoving > 0 || skippedMissing > 0)
            {
                if (skippedMoving > 0 && skippedMissing > 0)
                    skipNote = string.Format("移动中{0}格/地块缺失{1}格", skippedMoving, skippedMissing);
                else if (skippedMoving > 0)
                    skipNote = string.Format("移动中{0}格", skippedMoving);
                else
                    skipNote = string.Format("地块缺失{0}格", skippedMissing);
            }

            return deployed;
        }

        private static MethodInfo ResolveDotweenIsTweeningMethod()
        {
            try
            {
                Type dotweenType = Type.GetType("DG.Tweening.DOTween, DOTween");
                if (dotweenType == null)
                    return null;

                return dotweenType.GetMethod(
                    "IsTweening",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(object), typeof(bool) },
                    null);
            }
            catch
            {
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CollectMovingLandsSafe(Character ch, int standLandId, HashSet<int> movingLands)
        {
            // 优先以宿主零残留的 DOTween 活跃缓动判定在途移动：
            // 1) CharacterMove.nextStandLand 在 _End=false 带余步停步、阵亡、传送、取消时均不清零；
            // 2) CharacterMove.pathQueue 在单步/末步 DOMove 期间已出队为 0（漏判），且热重连置 clientFinishReady=false 时可能残留；
            // 3) CharacterMove.MoveToPositionAsync 仅对 ch.transform 执行 DOMove，缓动结束或取消即刻为 false。
            if (MethodDotweenIsTweening != null)
            {
                object tweening = MethodDotweenIsTweening.Invoke(null, new object[] { ch.transform, true });
                if (tweening is bool isMoving && isMoving)
                {
                    movingLands.Add(standLandId);
                }

                return;
            }

            if (FieldCharacterMove == null || FieldMovePathQueue == null)
                return;

            CharacterMove move = FieldCharacterMove.GetValue(ch) as CharacterMove;
            if (move == null)
                return;

            ICollection queue = FieldMovePathQueue.GetValue(move) as ICollection;
            if (queue != null && queue.Count > 0)
            {
                movingLands.Add(standLandId);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int TryGetMonsterStandLandIdSafe(BattleLogic battle, long monsterId)
        {
            if (battle == null || monsterId <= 0)
                return 0;

            BattlePlayerData pd = battle.GetPlayerDataById(monsterId);
            if (pd == null || pd.CharacterInst == null)
                return 0;

            UnitLand standLand = pd.CharacterInst.standLand;
            return standLand != null ? standLand.Id : 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryGetActivePveBattle(out BattleLogic battle, out RoomInfo roomInfo)
        {
            battle = null;
            roomInfo = null;

            if (!SimpleSingletonProvider<Core.Scene.SceneManager>.hasInstance)
                return false;

            Core.Scene.SceneManager sceneMgr = SimpleSingletonProvider<Core.Scene.SceneManager>.inst;
            if (sceneMgr == null || sceneMgr.currentType == null || sceneMgr.currentType.Value != SceneType.Battle)
                return false;

            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance)
                return false;

            GameLogicManager glm = SimpleSingletonProvider<GameLogicManager>.inst;
            if (glm == null || glm.battle == null || glm.room == null)
                return false;

            // 回放模式拥有独立的快照回放管线，严格隔离不介入
            if (glm.replay != null && glm.replay.Session != null && glm.replay.Session.IsReplay)
                return false;

            // 仅在对局进行中（RoomStateType.RUNNING）生效，排除结算态/准备态/离线空房间
            if (glm.room.roomController == null || glm.room.roomController.roomStateType != RoomStateType.RUNNING)
                return false;

            RoomInfo curRoom = glm.room.curRoomInfo;
            if (curRoom == null || !MonsterOrderTracker.IsAllowedPveMapMode(curRoom.MapType))
                return false;

            // 先核验模式配表存在再调原生 IsPVE()，规避未命中配表时 BattleConfig.IsPVE 的 fail-open 与 LogError
            if (UIHelper.GetGameModeInfoConfigure(curRoom.MapType) == null || !curRoom.IsPVE())
                return false;

            battle = glm.battle;
            roomInfo = curRoom;
            return true;
        }

        private void HandleRuntimeError(string context, Exception ex)
        {
            _consecutiveErrors++;
            if (_consecutiveErrors <= MaxConsecutiveErrors)
            {
                _log?.Warn(string.Format("[同格排序] {0}（第 {1}/{2} 次）：{3}", context, _consecutiveErrors, MaxConsecutiveErrors, ex.Message));
            }

            if (_consecutiveErrors >= MaxConsecutiveErrors && _active)
            {
                _log?.Warn("[同格排序] 连续异常达到阈值，已自动熔断停用（热重载配置或重启模组可恢复）。");
                SetActive(false);
            }
        }
    }
}
