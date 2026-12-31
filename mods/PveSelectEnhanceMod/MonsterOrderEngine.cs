using System;
using System.Collections.Generic;

namespace PveSelectEnhanceMod
{
    /// <summary>
    /// 纯托管怪物站位排序与可逆基线引擎（零 Unity / FairyGUI / Runtime 依赖）：
    /// 1) 仅重排 BattleLogic.PlayerDatas 中 Monster 槽位，所有 Hero/非怪物槽位保持原下标绝对不动；
    /// 2) 排序键对齐服务端 Room.Monsters / 踩格挑战遍历序：(ActionWeight 升序, SpawnSeq 升序, MonsterIndex 升序, EntityId 升序)；
    /// 3) 独立记录原生入场基线，支持热重载关闭子开关/总开关或卸载时精确还原。
    /// </summary>
    internal sealed class MonsterOrderSnapshotEntry
    {
        public int OriginalIndex { get; }
        public long EntityId { get; }
        public bool IsMonster { get; }
        public int ActionWeight { get; }
        public int MonsterIndex { get; }

        public MonsterOrderSnapshotEntry(
            int originalIndex,
            long entityId,
            bool isMonster,
            int actionWeight,
            int monsterIndex)
        {
            OriginalIndex = originalIndex;
            EntityId = entityId;
            IsMonster = isMonster;
            ActionWeight = actionWeight;
            MonsterIndex = monsterIndex;
        }
    }

    internal sealed class MonsterOrderTracker
    {
        private readonly Dictionary<long, int> _spawnSeqByEntityId = new Dictionary<long, int>();
        private readonly Dictionary<long, int> _nativeOrderByEntityId = new Dictionary<long, int>();
        private int _nextSpawnSeq;
        private int _nextNativeOrder;

        public bool HasMutated { get; private set; }

        public void Reset()
        {
            _spawnSeqByEntityId.Clear();
            _nativeOrderByEntityId.Clear();
            _nextSpawnSeq = 0;
            _nextNativeOrder = 0;
            HasMutated = false;
        }

        /// <summary>
        /// 按服务端 RoomInfo.Monsters 顺序为尚未记录的怪物建立入场序基线。
        /// </summary>
        public void SeedSpawnOrder(IList<long> orderedMonsterIds)
        {
            if (orderedMonsterIds == null)
                return;

            for (int i = 0; i < orderedMonsterIds.Count; i++)
            {
                RegisterSpawn(orderedMonsterIds[i]);
            }
        }

        /// <summary>
        /// 记录新刷出怪物的到达序号（已存在则幂等跳过，保证跨异步回调仍保序）。
        /// </summary>
        public void RegisterSpawn(long entityId)
        {
            if (entityId <= 0)
                return;

            if (!_spawnSeqByEntityId.ContainsKey(entityId))
            {
                _spawnSeqByEntityId[entityId] = ++_nextSpawnSeq;
            }
        }

        /// <summary>
        /// 计算仅重排 Monster 槽位的目标置换（targetSlot -> sourceIndex）。
        /// 若当前顺序已完全符合目标序，返回 false（零原地写入）。
        /// </summary>
        public bool ComputeSortedPermutation(
            IList<MonsterOrderSnapshotEntry> entries,
            out int[] sourceIndexByTargetSlot)
        {
            if (entries == null || entries.Count == 0)
            {
                sourceIndexByTargetSlot = Array.Empty<int>();
                return false;
            }

            int count = entries.Count;
            sourceIndexByTargetSlot = new int[count];
            var monsterSlots = new List<int>();
            var monsters = new List<MonsterOrderSnapshotEntry>();

            for (int i = 0; i < count; i++)
            {
                sourceIndexByTargetSlot[i] = i;
                MonsterOrderSnapshotEntry entry = entries[i];
                if (entry == null || !entry.IsMonster)
                    continue;

                EnsureTracked(entry.EntityId);
                monsterSlots.Add(i);
                monsters.Add(entry);
            }

            if (monsterSlots.Count <= 1)
                return false;

            monsters.Sort(CompareMonsterEntries);

            bool changed = false;
            for (int k = 0; k < monsterSlots.Count; k++)
            {
                int targetSlot = monsterSlots[k];
                int sourceIndex = monsters[k].OriginalIndex;
                sourceIndexByTargetSlot[targetSlot] = sourceIndex;
                if (sourceIndex != targetSlot)
                {
                    changed = true;
                }
            }

            if (changed)
            {
                HasMutated = true;
            }

            return changed;
        }

        /// <summary>
        /// 计算关闭子模块/总开关时的精确回滚置换（按原生入场顺序还原 Monster 槽位）。
        /// 若本局从未改写过顺序，直接返回 false（严格无副作用）。
        /// </summary>
        public bool ComputeRestorePermutation(
            IList<MonsterOrderSnapshotEntry> entries,
            out int[] sourceIndexByTargetSlot)
        {
            if (!HasMutated || entries == null || entries.Count == 0)
            {
                HasMutated = false;
                sourceIndexByTargetSlot = Array.Empty<int>();
                return false;
            }

            int count = entries.Count;
            sourceIndexByTargetSlot = new int[count];
            var monsterSlots = new List<int>();
            var monsters = new List<MonsterOrderSnapshotEntry>();

            for (int i = 0; i < count; i++)
            {
                sourceIndexByTargetSlot[i] = i;
                MonsterOrderSnapshotEntry entry = entries[i];
                if (entry == null || !entry.IsMonster)
                    continue;

                monsterSlots.Add(i);
                monsters.Add(entry);
            }

            HasMutated = false;
            if (monsterSlots.Count <= 1)
                return false;

            monsters.Sort(CompareByNativeOrder);

            bool changed = false;
            for (int k = 0; k < monsterSlots.Count; k++)
            {
                int targetSlot = monsterSlots[k];
                int sourceIndex = monsters[k].OriginalIndex;
                sourceIndexByTargetSlot[targetSlot] = sourceIndex;
                if (sourceIndex != targetSlot)
                {
                    changed = true;
                }
            }

            return changed;
        }

        public static void ApplyPermutation<T>(IList<T> list, int[] sourceIndexByTargetSlot)
        {
            if (list == null || sourceIndexByTargetSlot == null || list.Count != sourceIndexByTargetSlot.Length)
                return;

            int count = list.Count;
            var snapshot = new T[count];
            for (int i = 0; i < count; i++)
            {
                snapshot[i] = list[i];
            }

            for (int i = 0; i < count; i++)
            {
                list[i] = snapshot[sourceIndexByTargetSlot[i]];
            }
        }

        public static bool ShouldDeployTile(int aliveVisibleMonstersOnTile)
        {
            return aliveVisibleMonstersOnTile >= 2;
        }

        /// <summary>
        /// 显式 PVE 模式白名单（对齐宿主 MapModeType 枚举）：
        /// 4=Pve, 6=CampaignPve, 9=PracticePve, 12=MutatorPve；
        /// 显式排除 Pvenovice(10)/HeroTrial(13)/None(0)/所有 PVP 及未知未来模式。
        /// </summary>
        public static bool IsAllowedPveMapMode(int mapModeType)
        {
            return mapModeType == 4
                || mapModeType == 6
                || mapModeType == 9
                || mapModeType == 12;
        }

        /// <summary>
        /// 查询已记录的刷怪序号（未追踪返回 int.MaxValue，供选框按行动序排序时只读复用）。
        /// </summary>
        public int GetSpawnOrderHint(long entityId)
        {
            return GetSpawnSeq(entityId);
        }

        private void EnsureTracked(long entityId)
        {
            if (entityId <= 0)
                return;

            if (!_nativeOrderByEntityId.ContainsKey(entityId))
            {
                _nativeOrderByEntityId[entityId] = ++_nextNativeOrder;
            }

            if (!_spawnSeqByEntityId.ContainsKey(entityId))
            {
                _spawnSeqByEntityId[entityId] = ++_nextSpawnSeq;
            }
        }

        private int GetSpawnSeq(long entityId)
        {
            if (entityId > 0 && _spawnSeqByEntityId.TryGetValue(entityId, out int seq))
                return seq;
            return int.MaxValue;
        }

        private int GetNativeOrder(long entityId)
        {
            if (entityId > 0 && _nativeOrderByEntityId.TryGetValue(entityId, out int order))
                return order;
            return int.MaxValue;
        }

        private int CompareMonsterEntries(MonsterOrderSnapshotEntry a, MonsterOrderSnapshotEntry b)
        {
            int cmp = a.ActionWeight.CompareTo(b.ActionWeight);
            if (cmp != 0) return cmp;

            cmp = GetSpawnSeq(a.EntityId).CompareTo(GetSpawnSeq(b.EntityId));
            if (cmp != 0) return cmp;

            cmp = a.MonsterIndex.CompareTo(b.MonsterIndex);
            if (cmp != 0) return cmp;

            cmp = a.EntityId.CompareTo(b.EntityId);
            if (cmp != 0) return cmp;

            return a.OriginalIndex.CompareTo(b.OriginalIndex);
        }

        private int CompareByNativeOrder(MonsterOrderSnapshotEntry a, MonsterOrderSnapshotEntry b)
        {
            int cmp = GetNativeOrder(a.EntityId).CompareTo(GetNativeOrder(b.EntityId));
            if (cmp != 0) return cmp;

            return a.OriginalIndex.CompareTo(b.OriginalIndex);
        }
    }
}
