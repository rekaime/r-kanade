using System;
using System.Collections.Generic;

namespace PveSelectEnhanceMod
{
    /// <summary>
    /// 纯托管怪物目标分组计算内核（零 Unity / FairyGUI 依赖）：
    /// 仅对怪物条目（IsGroupable=true）按种类（HeroId）保持首次出现顺序归组；
    /// 非怪物条目（如友方角色）永远独立成单卡直选，绝不误折叠。
    /// </summary>
    internal static class MonsterGroupingEngine
    {
        public sealed class MonsterItemDescriptor
        {
            public int OriginalIndex { get; }
            public long PlayerId { get; }
            public int HeroId { get; }
            public string DisplayName { get; }
            public bool IsGroupable { get; }

            public MonsterItemDescriptor(int originalIndex, long playerId, int heroId, string displayName, bool isGroupable = true)
            {
                OriginalIndex = originalIndex;
                PlayerId = playerId;
                HeroId = heroId;
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? ("怪物 #" + heroId) : displayName.Trim();
                IsGroupable = isGroupable;
            }
        }

        public sealed class MonsterGroup
        {
            public int HeroId { get; }
            public string DisplayName { get; }
            public bool IsGroupable { get; }
            public List<MonsterItemDescriptor> Members { get; } = new List<MonsterItemDescriptor>();

            public bool IsMulti => IsGroupable && Members.Count >= 2;
            public int Count => Members.Count;

            public MonsterGroup(int heroId, string displayName, bool isGroupable = true)
            {
                HeroId = heroId;
                DisplayName = displayName;
                IsGroupable = isGroupable;
            }

            public string FormatCategoryTitle()
            {
                return DisplayName + " ×" + Members.Count;
            }
        }

        public sealed class GroupingPlan
        {
            public bool ShouldGroup { get; }
            public List<MonsterGroup> Groups { get; }

            public GroupingPlan(bool shouldGroup, List<MonsterGroup> groups)
            {
                ShouldGroup = shouldGroup;
                Groups = groups ?? new List<MonsterGroup>();
            }
        }

        public static GroupingPlan BuildPlan(IList<MonsterItemDescriptor> items, int rawThreshold)
        {
            int threshold = rawThreshold < 1 ? 1 : rawThreshold;
            if (items == null || items.Count < threshold)
                return new GroupingPlan(false, null);

            var groups = new List<MonsterGroup>();
            var groupByHero = new Dictionary<int, MonsterGroup>();

            for (int i = 0; i < items.Count; i++)
            {
                MonsterItemDescriptor item = items[i];
                if (item == null) continue;

                // 非怪物条目（例如友方英雄）永不参与同类合并，各自保持独立直选卡
                if (!item.IsGroupable)
                {
                    var standalone = new MonsterGroup(item.HeroId, item.DisplayName, isGroupable: false);
                    standalone.Members.Add(item);
                    groups.Add(standalone);
                    continue;
                }

                if (!groupByHero.TryGetValue(item.HeroId, out MonsterGroup group))
                {
                    group = new MonsterGroup(item.HeroId, item.DisplayName, isGroupable: true);
                    groupByHero[item.HeroId] = group;
                    groups.Add(group);
                }

                group.Members.Add(item);
            }

            // 边界 1：全场只有 1 个分组（例如全是同一种怪）时，折叠无意义，保留原版平铺列表
            if (groups.Count <= 1)
                return new GroupingPlan(false, groups);

            // 边界 2：没有任何 >=2 只的多怪分组时，无需折叠
            bool hasAnyMultiGroup = false;
            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].IsMulti)
                {
                    hasAnyMultiGroup = true;
                    break;
                }
            }

            if (!hasAnyMultiGroup)
                return new GroupingPlan(false, groups);

            return new GroupingPlan(true, groups);
        }

        public static int CountSelectedInGroup(MonsterGroup group, ICollection<long> selectedPlayerIds)
        {
            if (group == null || selectedPlayerIds == null || selectedPlayerIds.Count == 0)
                return 0;

            int count = 0;
            for (int i = 0; i < group.Members.Count; i++)
            {
                if (selectedPlayerIds.Contains(group.Members[i].PlayerId))
                    count++;
            }

            return count;
        }
    }
}
