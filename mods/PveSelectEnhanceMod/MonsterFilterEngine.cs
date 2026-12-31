using System;
using System.Collections.Generic;

namespace PveSelectEnhanceMod
{
    /// <summary>
    /// 筛选条中单个怪物种类图标的 5 种互斥视觉状态。
    /// </summary>
    internal enum FilterSlotVisualState
    {
        /// <summary>选框候选内没有该种类怪物：禁用、去色变暗、不响应点击与悬停。</summary>
        Disabled = 0,
        /// <summary>全部态下的可选种类：正常亮显，可点击进入筛选。</summary>
        Normal = 1,
        /// <summary>筛选态下的其他可选种类：变暗区分，但仍可悬停高亮与点击直接切换。</summary>
        Dimmed = 2,
        /// <summary>筛选态下当前激活的种类：高亮标出，再次点击恢复全部。</summary>
        Active = 3,
        /// <summary>任意可选种类处于鼠标悬停态：橙色高亮放大提示。</summary>
        Hovered = 4
    }

    /// <summary>
    /// 纯托管怪物选框行动序排序与种类筛选内核（零 Unity / FairyGUI / Runtime 依赖）：
    /// 1) 候选列表数为 0 或 1、或选框内可选怪物种类 <= 1（含无怪物或仅单一怪种）时，不激活筛选与重排，保持原版平铺；
    /// 2) 全部态保留非怪物槽位不动，仅对怪物槽位按真实行动顺序 (ActionWeight 升序, SpawnSeq 升序, MonsterIndex 升序, PlayerId 升序) 排列；
    /// 3) 筛选栏收录地图存活怪物种类与候选怪物种类的并集，按同类最早行动顺序排列，候选内没有的种类标记为禁用变暗；
    /// 4) 点击可选种类切换/还原筛选态；筛选态下棋盘点选另一类怪或非怪物时自动切回全部态。
    /// </summary>
    internal static class MonsterFilterEngine
    {
        public sealed class MonsterTargetDescriptor
        {
            public int OriginalIndex { get; }
            public long PlayerId { get; }
            public int HeroId { get; }
            public string DisplayName { get; }
            public string IconUrl { get; }
            public bool IsMonster { get; }
            public int ActionWeight { get; }
            public int SpawnSeq { get; }
            public int MonsterIndex { get; }

            public MonsterTargetDescriptor(
                int originalIndex,
                long playerId,
                int heroId,
                string displayName,
                string iconUrl,
                bool isMonster,
                int actionWeight,
                int spawnSeq,
                int monsterIndex)
            {
                OriginalIndex = originalIndex;
                PlayerId = playerId;
                HeroId = heroId;
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? ("怪物 #" + heroId) : displayName.Trim();
                IconUrl = iconUrl ?? string.Empty;
                IsMonster = isMonster;
                ActionWeight = actionWeight;
                SpawnSeq = spawnSeq;
                MonsterIndex = monsterIndex;
            }
        }

        public sealed class MapMonsterSpeciesInfo
        {
            public long PlayerId { get; }
            public int HeroId { get; }
            public string DisplayName { get; }
            public string IconUrl { get; }
            public int ActionWeight { get; }
            public int SpawnSeq { get; }
            public int MonsterIndex { get; }

            public MapMonsterSpeciesInfo(
                long playerId,
                int heroId,
                string displayName,
                string iconUrl,
                int actionWeight,
                int spawnSeq,
                int monsterIndex)
            {
                PlayerId = playerId;
                HeroId = heroId;
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? ("怪物 #" + heroId) : displayName.Trim();
                IconUrl = iconUrl ?? string.Empty;
                ActionWeight = actionWeight;
                SpawnSeq = spawnSeq;
                MonsterIndex = monsterIndex;
            }
        }

        public sealed class FilterSpeciesEntry
        {
            public int HeroId { get; }
            public string DisplayName { get; internal set; }
            public string IconUrl { get; internal set; }
            public List<int> MemberOriginalIndices { get; } = new List<int>();
            public List<long> MemberPlayerIds { get; } = new List<long>();

            internal int MinActionWeight;
            internal int MinSpawnSeq;
            internal int MinMonsterIndex;
            internal long MinPlayerId;

            public int SelectableCount => MemberOriginalIndices.Count;
            public bool HasSelectableCandidate => MemberOriginalIndices.Count > 0;

            public FilterSpeciesEntry(
                int heroId,
                string displayName,
                string iconUrl,
                int actionWeight,
                int spawnSeq,
                int monsterIndex,
                long playerId)
            {
                HeroId = heroId;
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? ("怪物 #" + heroId) : displayName.Trim();
                IconUrl = iconUrl ?? string.Empty;
                MinActionWeight = actionWeight;
                MinSpawnSeq = spawnSeq;
                MinMonsterIndex = monsterIndex;
                MinPlayerId = playerId;
            }

            internal void ConsiderSortKey(int actionWeight, int spawnSeq, int monsterIndex, long playerId)
            {
                if (CompareActionKey(
                    actionWeight, spawnSeq, monsterIndex, playerId,
                    MinActionWeight, MinSpawnSeq, MinMonsterIndex, MinPlayerId) < 0)
                {
                    MinActionWeight = actionWeight;
                    MinSpawnSeq = spawnSeq;
                    MinMonsterIndex = monsterIndex;
                    MinPlayerId = playerId;
                }
            }
        }

        public sealed class FilterPlan
        {
            public bool ShouldActivate { get; }
            public int SelectableSpeciesCount { get; }
            public List<int> OrderedCandidateIndices { get; }
            public List<FilterSpeciesEntry> Species { get; }
            private readonly Dictionary<int, FilterSpeciesEntry> _speciesByHeroId;

            public FilterPlan(
                bool shouldActivate,
                int selectableSpeciesCount,
                List<int> orderedCandidateIndices,
                List<FilterSpeciesEntry> species)
            {
                ShouldActivate = shouldActivate;
                SelectableSpeciesCount = selectableSpeciesCount;
                OrderedCandidateIndices = orderedCandidateIndices ?? new List<int>();
                Species = species ?? new List<FilterSpeciesEntry>();
                _speciesByHeroId = new Dictionary<int, FilterSpeciesEntry>(Species.Count);
                for (int i = 0; i < Species.Count; i++)
                {
                    _speciesByHeroId[Species[i].HeroId] = Species[i];
                }
            }

            public FilterSpeciesEntry FindSpecies(int heroId)
            {
                return _speciesByHeroId.TryGetValue(heroId, out FilterSpeciesEntry entry) ? entry : null;
            }

            public IList<int> GetVisibleOriginalIndices(int? activeFilterHeroId)
            {
                if (!activeFilterHeroId.HasValue)
                    return OrderedCandidateIndices;

                if (_speciesByHeroId.TryGetValue(activeFilterHeroId.Value, out FilterSpeciesEntry entry)
                    && entry.HasSelectableCandidate)
                {
                    return entry.MemberOriginalIndices;
                }

                return OrderedCandidateIndices;
            }
        }

        public static FilterPlan BuildPlan(
            IList<MonsterTargetDescriptor> candidates,
            IList<MapMonsterSpeciesInfo> mapMonsters)
        {
            // 候选列表为 0 或 1 时不展示类别选择列表，保持原版平铺
            if (candidates == null || candidates.Count <= 1)
                return new FilterPlan(false, 0, null, null);

            int count = candidates.Count;
            var monsterSlots = new List<int>(count);
            var monsterCandidates = new List<MonsterTargetDescriptor>(count);

            for (int i = 0; i < count; i++)
            {
                MonsterTargetDescriptor item = candidates[i];
                if (item != null && item.IsMonster)
                {
                    monsterSlots.Add(i);
                    monsterCandidates.Add(item);
                }
            }

            // 纯非怪物弹窗（例如纯选玩家角色）不介入
            if (monsterCandidates.Count == 0)
                return new FilterPlan(false, 0, null, null);

            // 全部态：非怪物槽位保持原位不动，怪物槽位按真实行动顺序升序排列
            monsterCandidates.Sort(CompareTargetDescriptors);

            var orderedIndices = new List<int>(count);
            for (int i = 0; i < count; i++)
            {
                orderedIndices.Add(candidates[i] != null ? candidates[i].OriginalIndex : i);
            }
            for (int k = 0; k < monsterSlots.Count; k++)
            {
                orderedIndices[monsterSlots[k]] = monsterCandidates[k].OriginalIndex;
            }

            // 筛选栏：合并「选框内可选怪物」与「地图存活怪物」，按种类最早行动顺序排列
            var speciesByHeroId = new Dictionary<int, FilterSpeciesEntry>();
            var speciesList = new List<FilterSpeciesEntry>();

            // 先收录已按行动序排好的候选怪物，使每类的 MemberOriginalIndices 天然有序
            for (int i = 0; i < monsterCandidates.Count; i++)
            {
                MonsterTargetDescriptor m = monsterCandidates[i];
                if (!speciesByHeroId.TryGetValue(m.HeroId, out FilterSpeciesEntry entry))
                {
                    entry = new FilterSpeciesEntry(
                        m.HeroId,
                        m.DisplayName,
                        m.IconUrl,
                        m.ActionWeight,
                        m.SpawnSeq,
                        m.MonsterIndex,
                        m.PlayerId);
                    speciesByHeroId[m.HeroId] = entry;
                    speciesList.Add(entry);
                }
                else
                {
                    entry.ConsiderSortKey(m.ActionWeight, m.SpawnSeq, m.MonsterIndex, m.PlayerId);
                    if (string.IsNullOrEmpty(entry.IconUrl) && !string.IsNullOrEmpty(m.IconUrl))
                        entry.IconUrl = m.IconUrl;
                }

                entry.MemberOriginalIndices.Add(m.OriginalIndex);
                entry.MemberPlayerIds.Add(m.PlayerId);
            }

            // 选框内只有 1 种可选怪物时，筛选该种与展示全部结果完全相同，不展示无意义的类别选择列表
            int selectableSpeciesCount = speciesList.Count;
            if (selectableSpeciesCount <= 1)
                return new FilterPlan(false, selectableSpeciesCount, orderedIndices, speciesList);

            // 再并入地图上其他存活怪物（不在本次选框候选中者保持 SelectableCount==0，显示为禁用变暗）
            if (mapMonsters != null)
            {
                for (int i = 0; i < mapMonsters.Count; i++)
                {
                    MapMonsterSpeciesInfo info = mapMonsters[i];
                    if (info == null)
                        continue;

                    if (!speciesByHeroId.TryGetValue(info.HeroId, out FilterSpeciesEntry entry))
                    {
                        entry = new FilterSpeciesEntry(
                            info.HeroId,
                            info.DisplayName,
                            info.IconUrl,
                            info.ActionWeight,
                            info.SpawnSeq,
                            info.MonsterIndex,
                            info.PlayerId);
                        speciesByHeroId[info.HeroId] = entry;
                        speciesList.Add(entry);
                    }
                    else
                    {
                        entry.ConsiderSortKey(info.ActionWeight, info.SpawnSeq, info.MonsterIndex, info.PlayerId);
                        if (string.IsNullOrEmpty(entry.IconUrl) && !string.IsNullOrEmpty(info.IconUrl))
                            entry.IconUrl = info.IconUrl;
                    }
                }
            }

            speciesList.Sort(CompareSpeciesEntries);
            return new FilterPlan(true, selectableSpeciesCount, orderedIndices, speciesList);
        }

        public static int? ResolveNextFilterHeroId(
            int? currentFilterHeroId,
            int clickedHeroId,
            bool hasSelectableCandidate)
        {
            if (!hasSelectableCandidate)
                return currentFilterHeroId;

            if (currentFilterHeroId.HasValue && currentFilterHeroId.Value == clickedHeroId)
                return null;

            return clickedHeroId;
        }

        public static bool ShouldClearFilterOnBoardClick(
            int? currentFilterHeroId,
            bool clickedIsMonster,
            int clickedHeroId)
        {
            if (!currentFilterHeroId.HasValue)
                return false;

            if (!clickedIsMonster)
                return true;

            return clickedHeroId != currentFilterHeroId.Value;
        }

        public static FilterSlotVisualState ResolveSlotVisualState(
            bool hasSelectableCandidate,
            int? activeFilterHeroId,
            int slotHeroId,
            bool isHovered)
        {
            if (!hasSelectableCandidate)
                return FilterSlotVisualState.Disabled;

            if (isHovered)
                return FilterSlotVisualState.Hovered;

            if (!activeFilterHeroId.HasValue)
                return FilterSlotVisualState.Normal;

            return activeFilterHeroId.Value == slotHeroId
                ? FilterSlotVisualState.Active
                : FilterSlotVisualState.Dimmed;
        }

        public static int CountSelectedInSpecies(
            FilterSpeciesEntry species,
            ICollection<long> selectedPlayerIds)
        {
            if (species == null || selectedPlayerIds == null || selectedPlayerIds.Count == 0)
                return 0;

            int count = 0;
            List<long> ids = species.MemberPlayerIds;
            for (int i = 0; i < ids.Count; i++)
            {
                if (selectedPlayerIds.Contains(ids[i]))
                    count++;
            }

            return count;
        }

        private static int CompareTargetDescriptors(MonsterTargetDescriptor a, MonsterTargetDescriptor b)
        {
            int cmp = CompareActionKey(
                a.ActionWeight, a.SpawnSeq, a.MonsterIndex, a.PlayerId,
                b.ActionWeight, b.SpawnSeq, b.MonsterIndex, b.PlayerId);
            if (cmp != 0) return cmp;
            return a.OriginalIndex.CompareTo(b.OriginalIndex);
        }

        private static int CompareSpeciesEntries(FilterSpeciesEntry a, FilterSpeciesEntry b)
        {
            int cmp = CompareActionKey(
                a.MinActionWeight, a.MinSpawnSeq, a.MinMonsterIndex, a.MinPlayerId,
                b.MinActionWeight, b.MinSpawnSeq, b.MinMonsterIndex, b.MinPlayerId);
            if (cmp != 0) return cmp;
            return a.HeroId.CompareTo(b.HeroId);
        }

        private static int CompareActionKey(
            int awA, int spawnA, int indexA, long idA,
            int awB, int spawnB, int indexB, long idB)
        {
            int cmp = awA.CompareTo(awB);
            if (cmp != 0) return cmp;

            cmp = spawnA.CompareTo(spawnB);
            if (cmp != 0) return cmp;

            cmp = indexA.CompareTo(indexB);
            if (cmp != 0) return cmp;

            return idA.CompareTo(idB);
        }
    }
}
