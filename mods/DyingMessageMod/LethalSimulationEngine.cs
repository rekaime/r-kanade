using System;
using System.Collections.Generic;

namespace DyingMessageMod
{
    /// <summary>
    /// 本机玩家身上单个 Buff 实例的只读快照。
    /// </summary>
    public sealed class BuffInstanceSnapshot
    {
        public readonly int BuffId;
        public readonly int Progress;
        public readonly int DelayRound;

        public BuffInstanceSnapshot(int buffId, int progress, int delayRound = 0)
        {
            BuffId = buffId;
            Progress = progress;
            DelayRound = delayRound;
        }
    }

    /// <summary>
    /// 手牌只读快照。
    /// </summary>
    public sealed class HandCardSnapshot
    {
        public readonly int Guid;
        public readonly int CardId;
        public readonly bool IsEffectCard;
        public readonly bool IsUsable;

        public HandCardSnapshot(int guid, int cardId, bool isEffectCard, bool isUsable)
        {
            Guid = guid;
            CardId = cardId;
            IsEffectCard = isEffectCard;
            IsUsable = isUsable;
        }
    }

    /// <summary>
    /// 棋盘存活队友只读快照。
    /// </summary>
    public sealed class TeammateUnitSnapshot
    {
        public readonly long PlayerId;
        public readonly int HeroId;
        public readonly bool IsAlive;

        public TeammateUnitSnapshot(long playerId, int heroId, bool isAlive)
        {
            PlayerId = playerId;
            HeroId = heroId;
            IsAlive = isAlive;
        }
    }

    /// <summary>
    /// 棋盘动态地格陷阱/附着物只读快照（仅来自 SummonLogic._landSummonDict，不含地图原生 LandType 地块）。
    /// </summary>
    public sealed class LandTrapInstanceSnapshot
    {
        public readonly long UniqueId;
        public readonly int LandId;
        public readonly int SummonId;
        public readonly int BuffId;
        public readonly int DelayRound;
        public readonly bool IsEnemyOwned;

        public LandTrapInstanceSnapshot(
            long uniqueId,
            int landId,
            int summonId,
            int buffId,
            int delayRound = 0,
            bool isEnemyOwned = false)
        {
            UniqueId = uniqueId;
            LandId = landId;
            SummonId = summonId;
            BuffId = buffId;
            DelayRound = delayRound;
            IsEnemyOwned = isEnemyOwned;
        }
    }

    /// <summary>
    /// 局内风险评估输入快照（零 Unity 依赖，便于纯逻辑单元测试）。
    /// </summary>
    public sealed class MatchRiskSnapshot
    {
        public long SelfPlayerId;
        public int SelfHeroId;
        public int SelfHp;
        public int SelfMaxHp;
        public bool SelfIsLockHp;
        public int SelfMarkCount;
        public int SelfEnergyNum;
        public int SelfActiveSkillId;
        public bool SelfActiveSkillUsable;
        public bool IsMyTurn;
        public bool SherryHannaProtectionActive;

        public readonly HashSet<int> ActiveMutatorIds = new HashSet<int>();
        public readonly HashSet<int> SelfRelicIds = new HashSet<int>();
        public readonly HashSet<int> SelfPassiveSkillIds = new HashSet<int>();
        public readonly List<BuffInstanceSnapshot> SelfBuffs = new List<BuffInstanceSnapshot>();
        public readonly List<HandCardSnapshot> HandCards = new List<HandCardSnapshot>();
        public readonly List<TeammateUnitSnapshot> Teammates = new List<TeammateUnitSnapshot>();
        public readonly List<LandTrapInstanceSnapshot> LandTraps = new List<LandTrapInstanceSnapshot>();
    }

    /// <summary>
    /// 单段待结算伤害事件。
    /// </summary>
    public struct DamageEvent
    {
        public int BaseDamage;
        public DamageChannel Channel;
        public HazardTiming Timing;

        public DamageEvent(int baseDamage, DamageChannel channel, HazardTiming timing)
        {
            BaseDamage = baseDamage;
            Channel = channel;
            Timing = timing;
        }
    }

    /// <summary>
    /// 模拟结果。
    /// </summary>
    public struct SurvivalSimulationOutcome
    {
        public bool IsLethal;
        public int RemainingHp;
        public int TotalFinalDamage;

        public SurvivalSimulationOutcome(bool isLethal, int remainingHp, int totalFinalDamage)
        {
            IsLethal = isLethal;
            RemainingHp = remainingHp;
            TotalFinalDamage = totalFinalDamage;
        }
    }

    /// <summary>
    /// 局内全触发源评估结果（仅保留泛红集合，不生成 UI 文本）。
    /// </summary>
    public sealed class LethalEvaluationResult
    {
        public readonly HashSet<int> LethalCardGuids = new HashSet<int>();
        public readonly HashSet<long> LethalTeammateIds = new HashSet<long>();
        public readonly HashSet<int> LethalLandIds = new HashSet<int>();
        public bool IsActiveSkillLethal;

        public void Clear()
        {
            LethalCardGuids.Clear();
            LethalTeammateIds.Clear();
            LethalLandIds.Clear();
            IsActiveSkillLethal = false;
        }
    }

    /// <summary>
    /// 评估开关选项（与配置项一一对应，零依赖）。
    /// </summary>
    public struct EvaluationOptions
    {
        public bool EnableCardRed;
        public bool EnableTeammateRed;
        public bool EnableSkillRed;
        public bool EnableTrapLandRed;
        public bool TeammateRedOnlyOnMyTurn;
        public bool TrapLandRedOnlyOnMyTurn;
        public bool HandCardOnlyWhenUsable;

        public static EvaluationOptions AllEnabled()
        {
            return new EvaluationOptions
            {
                EnableCardRed = true,
                EnableTeammateRed = true,
                EnableSkillRed = true,
                EnableTrapLandRed = true,
                TeammateRedOnlyOnMyTurn = true,
                TrapLandRedOnlyOnMyTurn = true,
                HandCardOnlyWhenUsable = true,
            };
        }
    }

    /// <summary>
    /// 通用逐段伤害模拟与触发源致死评估内核（纯 C#，零 Unity 依赖）。
    /// </summary>
    public static class LethalSimulationEngine
    {
        internal struct ActiveModifierInstance
        {
            public DamageModifierOp Op;
            public int Value;
            public bool ConsumeOnHit;
            public DamageChannelMask Channels;
            public int MinDamageAfterSub;
            public bool Consumed;
        }

        internal struct OnHitDerivedContext
        {
            public int MaxHp;
            public bool HasSnakeDollRelic;
            public bool HasSwampKingPassive;
            public bool HasWhetstoneRelic;
            public bool WhetstoneAlreadyActive;
        }

        public static LethalEvaluationResult Evaluate(
            MatchRiskSnapshot snapshot,
            EvaluationOptions options)
        {
            return Evaluate(
                snapshot,
                options,
                LethalRuleRegistry.DefaultHazardRules,
                LethalRuleRegistry.DefaultModifierRules,
                LethalRuleRegistry.DefaultLandHazardRules);
        }

        public static LethalEvaluationResult Evaluate(
            MatchRiskSnapshot snapshot,
            EvaluationOptions options,
            IReadOnlyList<HazardRule> hazardRules,
            IReadOnlyList<DamageModifierRule> modifierRules)
        {
            return Evaluate(
                snapshot,
                options,
                hazardRules,
                modifierRules,
                LethalRuleRegistry.DefaultLandHazardRules);
        }

        public static LethalEvaluationResult Evaluate(
            MatchRiskSnapshot snapshot,
            EvaluationOptions options,
            IReadOnlyList<HazardRule> hazardRules,
            IReadOnlyList<DamageModifierRule> modifierRules,
            IReadOnlyList<LandHazardRule> landHazardRules)
        {
            LethalEvaluationResult result = new LethalEvaluationResult();
            if (snapshot == null || snapshot.SelfHp <= 0)
                return result;

            List<ActiveModifierInstance> activeModifiers = CollectActiveModifiers(snapshot, modifierRules);

            // 若存在全局锁血（PreventDeath），则任何触发源均不会致死
            if (HasPreventDeath(activeModifiers))
                return result;

            OnHitDerivedContext onHitCtx = BuildOnHitDerivedContext(snapshot);

            // 1) 评估每张手牌（先汇总全局用效果牌 BeforeAction 伤害，再附加该卡自身 OnAction 伤害）
            if (options.EnableCardRed && snapshot.HandCards.Count > 0)
            {
                List<DamageEvent> globalEffectCardEvents = CollectActiveHazardEvents(
                    snapshot,
                    hazardRules,
                    HazardTargetKind.AllEffectHandCards,
                    cardId: 0);

                List<DamageEvent> cardEvents = new List<DamageEvent>(4);
                for (int i = 0; i < snapshot.HandCards.Count; i++)
                {
                    HandCardSnapshot card = snapshot.HandCards[i];
                    if (card == null)
                        continue;
                    if (options.HandCardOnlyWhenUsable && !card.IsUsable)
                        continue;

                    cardEvents.Clear();
                    if (card.IsEffectCard && globalEffectCardEvents.Count > 0)
                    {
                        for (int j = 0; j < globalEffectCardEvents.Count; j++)
                        {
                            cardEvents.Add(globalEffectCardEvents[j]);
                        }
                    }

                    AppendMatchingCardHazardEvents(snapshot, hazardRules, card.CardId, cardEvents);
                    if (cardEvents.Count == 0)
                        continue;

                    SortEventsByTiming(cardEvents);
                    SurvivalSimulationOutcome outcome = SimulateDamageSequence(
                        snapshot.SelfHp,
                        snapshot.SelfIsLockHp,
                        snapshot.SelfEnergyNum,
                        activeModifiers,
                        cardEvents,
                        onHitCtx);

                    if (outcome.IsLethal)
                    {
                        result.LethalCardGuids.Add(card.Guid);
                    }
                }
            }

            // 2) 评估棋盘存活队友（如「抢断」经过队友扣血）
            if (options.EnableTeammateRed &&
                snapshot.Teammates.Count > 0 &&
                (!options.TeammateRedOnlyOnMyTurn || snapshot.IsMyTurn))
            {
                List<DamageEvent> teammateEvents = CollectActiveHazardEvents(
                    snapshot,
                    hazardRules,
                    HazardTargetKind.BoardTeammates,
                    cardId: 0);

                if (teammateEvents.Count > 0)
                {
                    SortEventsByTiming(teammateEvents);
                    SurvivalSimulationOutcome outcome = SimulateDamageSequence(
                        snapshot.SelfHp,
                        snapshot.SelfIsLockHp,
                        snapshot.SelfEnergyNum,
                        activeModifiers,
                        teammateEvents,
                        onHitCtx);

                    if (outcome.IsLethal)
                    {
                        for (int i = 0; i < snapshot.Teammates.Count; i++)
                        {
                            TeammateUnitSnapshot mate = snapshot.Teammates[i];
                            if (mate != null && mate.IsAlive && mate.PlayerId != snapshot.SelfPlayerId)
                            {
                                result.LethalTeammateIds.Add(mate.PlayerId);
                            }
                        }
                    }
                }
            }

            // 3) 评估本机主动技能按钮（如「嘬你一口」）
            if (options.EnableSkillRed &&
                snapshot.SelfActiveSkillId > 0 &&
                snapshot.SelfActiveSkillUsable)
            {
                List<DamageEvent> skillEvents = CollectActiveHazardEvents(
                    snapshot,
                    hazardRules,
                    HazardTargetKind.ActiveSkillButton,
                    cardId: 0);

                if (skillEvents.Count > 0)
                {
                    SortEventsByTiming(skillEvents);
                    SurvivalSimulationOutcome outcome = SimulateDamageSequence(
                        snapshot.SelfHp,
                        snapshot.SelfIsLockHp,
                        snapshot.SelfEnergyNum,
                        activeModifiers,
                        skillEvents,
                        onHitCtx);

                    result.IsActiveSkillLethal = outcome.IsLethal;
                }
            }

            // 4) 评估棋盘动态陷阱地块（仅动态放置/生成的谜之物体、爆破专家、雷云、毒雾、敌方影子等，排除地图原生 LandType 地块）
            if (options.EnableTrapLandRed &&
                snapshot.LandTraps.Count > 0 &&
                landHazardRules != null &&
                landHazardRules.Count > 0 &&
                (!options.TrapLandRedOnlyOnMyTurn || snapshot.IsMyTurn))
            {
                Dictionary<int, List<DamageEvent>> eventsByLand = null;
                HashSet<long> seenUniqueIds = null;

                for (int i = 0; i < snapshot.LandTraps.Count; i++)
                {
                    LandTrapInstanceSnapshot trap = snapshot.LandTraps[i];
                    if (trap == null || trap.LandId < 0 || trap.DelayRound > 0)
                        continue;

                    if (trap.UniqueId != 0L)
                    {
                        if (seenUniqueIds == null)
                            seenUniqueIds = new HashSet<long>();
                        if (!seenUniqueIds.Add(trap.UniqueId))
                            continue;
                    }

                    LandHazardRule rule = LethalRuleRegistry.TryMatchLandHazardRule(trap.SummonId, trap.BuffId, landHazardRules);
                    if (rule == null || rule.BaseDamage <= 0)
                        continue;
                    if (rule.EnemyOwnerOnly && !trap.IsEnemyOwned)
                        continue;

                    if (eventsByLand == null)
                        eventsByLand = new Dictionary<int, List<DamageEvent>>();

                    if (!eventsByLand.TryGetValue(trap.LandId, out List<DamageEvent> landEvents))
                    {
                        landEvents = new List<DamageEvent>(2);
                        eventsByLand[trap.LandId] = landEvents;
                    }

                    landEvents.Add(new DamageEvent(rule.BaseDamage, rule.Channel, HazardTiming.OnAction));
                }

                if (eventsByLand != null)
                {
                    foreach (KeyValuePair<int, List<DamageEvent>> kv in eventsByLand)
                    {
                        if (kv.Value.Count == 0)
                            continue;

                        SurvivalSimulationOutcome outcome = SimulateDamageSequence(
                            snapshot.SelfHp,
                            snapshot.SelfIsLockHp,
                            snapshot.SelfEnergyNum,
                            activeModifiers,
                            kv.Value,
                            onHitCtx);

                        if (outcome.IsLethal)
                        {
                            result.LethalLandIds.Add(kv.Key);
                        }
                    }
                }
            }

            return result;
        }

        private static OnHitDerivedContext BuildOnHitDerivedContext(MatchRiskSnapshot snapshot)
        {
            return new OnHitDerivedContext
            {
                MaxHp = snapshot.SelfMaxHp,
                HasSnakeDollRelic = snapshot.SelfRelicIds.Contains(LethalRuleRegistry.RelicSnakeDollId),
                HasSwampKingPassive = snapshot.SelfPassiveSkillIds.Contains(LethalRuleRegistry.SkillSwampKingId),
                HasWhetstoneRelic = snapshot.SelfRelicIds.Contains(LethalRuleRegistry.RelicWhetstoneId),
                WhetstoneAlreadyActive = HasActiveBuff(snapshot.SelfBuffs, LethalRuleRegistry.BuffWhetstoneActiveId),
            };
        }

        /// <summary>
        /// 逐段伤害管线模拟：按事件先后次序分别结算增伤/减伤/下限/封顶/一次性护盾、安全气囊及受击派生减伤与充能，模拟 HP 演化。
        /// </summary>
        internal static SurvivalSimulationOutcome SimulateDamageSequence(
            int startHp,
            bool isLockHp,
            int startEnergy,
            IReadOnlyList<ActiveModifierInstance> sourceModifiers,
            IReadOnlyList<DamageEvent> events,
            OnHitDerivedContext onHitCtx = default(OnHitDerivedContext))
        {
            if (startHp <= 0)
                return new SurvivalSimulationOutcome(false, startHp, 0);

            if (events == null || events.Count == 0)
                return new SurvivalSimulationOutcome(false, startHp, 0);

            // 复制一次性消耗状态，避免污染调用方列表
            int modCount = sourceModifiers != null ? sourceModifiers.Count : 0;
            ActiveModifierInstance[] mods = modCount > 0 ? new ActiveModifierInstance[modCount] : Array.Empty<ActiveModifierInstance>();
            bool preventDeath = isLockHp;
            for (int i = 0; i < modCount; i++)
            {
                mods[i] = sourceModifiers[i];
                if (mods[i].Op == DamageModifierOp.PreventDeath)
                {
                    preventDeath = true;
                }
            }

            int hp = startHp;
            int energy = Math.Max(0, startEnergy);
            int totalDamage = 0;
            int derivedSubBonus = 0;
            bool whetstoneTriggered = onHitCtx.WhetstoneAlreadyActive;

            for (int e = 0; e < events.Count; e++)
            {
                DamageEvent ev = events[e];
                if (ev.BaseDamage <= 0)
                    continue;

                bool immune = false;
                int addTotal = 0;
                int subTotal = 0;
                int minFloor = 0;
                int maxCap = int.MaxValue;
                int airbagIndex = -1;

                for (int m = 0; m < mods.Length; m++)
                {
                    if (mods[m].Consumed)
                        continue;
                    if (!LethalRuleRegistry.ChannelMatches(mods[m].Channels, ev.Channel))
                        continue;

                    switch (mods[m].Op)
                    {
                        case DamageModifierOp.Immune:
                            immune = true;
                            break;

                        case DamageModifierOp.Add:
                            addTotal += mods[m].Value;
                            break;

                        case DamageModifierOp.Sub:
                            subTotal += mods[m].Value;
                            if (mods[m].MinDamageAfterSub > minFloor)
                            {
                                minFloor = mods[m].MinDamageAfterSub;
                            }
                            break;

                        case DamageModifierOp.CapMax:
                            if (mods[m].Value < maxCap)
                            {
                                maxCap = mods[m].Value;
                            }
                            break;

                        case DamageModifierOp.AirbagExceedHpZero:
                            if (airbagIndex < 0)
                            {
                                airbagIndex = m;
                            }
                            break;
                    }
                }

                if (immune)
                    continue;

                // 叠加前一段非致命受击派生的持续减伤（小蛇玩偶逆鳞 -2 / 湖沼之王 -1 / 磨刀石 -1）
                if (derivedSubBonus > 0 && LethalRuleRegistry.ChannelMatches(DamageChannelMask.DirectAndTrap, ev.Channel))
                {
                    subTotal += derivedSubBonus;
                }

                // 消费本段命中的一次性增伤/减伤修正器（即使减伤后归 0，一次性护盾依然被本段伤害触发消耗）
                for (int m = 0; m < mods.Length; m++)
                {
                    if (mods[m].Consumed || !mods[m].ConsumeOnHit)
                        continue;
                    if (!LethalRuleRegistry.ChannelMatches(mods[m].Channels, ev.Channel))
                        continue;
                    if (mods[m].Op == DamageModifierOp.Add || mods[m].Op == DamageModifierOp.Sub)
                    {
                        mods[m].Consumed = true;
                    }
                }

                int dmg = ev.BaseDamage + addTotal - subTotal;
                if (subTotal > 0 && dmg < minFloor)
                {
                    dmg = minFloor;
                }
                if (dmg < 0)
                {
                    dmg = 0;
                }
                if (dmg > maxCap)
                {
                    dmg = maxCap;
                }

                // 安全气囊：若受到“超过当前生命值”的伤害且充能 >= 消耗值，则消耗充能使本次伤害变为 0
                if (airbagIndex >= 0 && dmg > hp)
                {
                    int cost = mods[airbagIndex].Value;
                    if (energy >= cost)
                    {
                        energy -= cost;
                        dmg = 0;
                    }
                }

                totalDamage += dmg;
                hp -= dmg;

                if (hp <= 0)
                {
                    if (preventDeath)
                    {
                        hp = 1;
                    }
                    else
                    {
                        return new SurvivalSimulationOutcome(true, hp, totalDamage);
                    }
                }

                // 多段伤害中，本段实际造成伤害且未阵亡时，同步结算受击派生状态供后续段使用
                if (dmg > 0)
                {
                    if (airbagIndex >= 0)
                    {
                        energy = Math.Min(15, energy + 1);
                    }
                    if (onHitCtx.HasSnakeDollRelic)
                    {
                        derivedSubBonus += 2;
                    }
                    if (onHitCtx.HasSwampKingPassive)
                    {
                        derivedSubBonus += 1;
                    }
                    if (onHitCtx.HasWhetstoneRelic && !whetstoneTriggered && onHitCtx.MaxHp > 0 && hp * 2 <= onHitCtx.MaxHp)
                    {
                        whetstoneTriggered = true;
                        derivedSubBonus += 1;
                    }
                }
            }

            return new SurvivalSimulationOutcome(false, hp, totalDamage);
        }

        private static bool HasPreventDeath(List<ActiveModifierInstance> mods)
        {
            for (int i = 0; i < mods.Count; i++)
            {
                if (mods[i].Op == DamageModifierOp.PreventDeath)
                    return true;
            }
            return false;
        }

        private static List<ActiveModifierInstance> CollectActiveModifiers(
            MatchRiskSnapshot snapshot,
            IReadOnlyList<DamageModifierRule> rules)
        {
            List<ActiveModifierInstance> list = new List<ActiveModifierInstance>(8);
            if (rules == null || rules.Count == 0)
                return list;

            HashSet<string> matchedNonConsumableKeys = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < rules.Count; i++)
            {
                DamageModifierRule rule = rules[i];
                if (rule == null)
                    continue;

                if (!rule.ConsumeOnHit && matchedNonConsumableKeys.Contains(rule.Key))
                    continue;

                switch (rule.SourceKind)
                {
                    case RuleSourceKind.PropertyLockHp:
                        if (snapshot.SelfIsLockHp || HasActiveBuff(snapshot.SelfBuffs, rule.AltBuffId))
                        {
                            matchedNonConsumableKeys.Add(rule.Key);
                            list.Add(MakeModifier(rule, rule.Value));
                        }
                        break;

                    case RuleSourceKind.PropertyMark:
                        if (snapshot.SelfMarkCount > 0 || HasActiveBuff(snapshot.SelfBuffs, rule.AltBuffId))
                        {
                            matchedNonConsumableKeys.Add(rule.Key);
                            list.Add(MakeModifier(rule, rule.Value));
                        }
                        break;

                    case RuleSourceKind.SkillPassive:
                        if (snapshot.SelfPassiveSkillIds.Contains(rule.SourceId) ||
                            HasActiveBuff(snapshot.SelfBuffs, rule.AltBuffId))
                        {
                            matchedNonConsumableKeys.Add(rule.Key);
                            list.Add(MakeModifier(rule, rule.Value));
                        }
                        break;

                    case RuleSourceKind.Relic:
                        if (snapshot.SelfRelicIds.Contains(rule.SourceId) ||
                            HasActiveBuff(snapshot.SelfBuffs, rule.AltBuffId))
                        {
                            matchedNonConsumableKeys.Add(rule.Key);
                            list.Add(MakeModifier(rule, rule.Value));
                        }
                        break;

                    case RuleSourceKind.SherryHannaProximity:
                        if (snapshot.SherryHannaProtectionActive)
                        {
                            matchedNonConsumableKeys.Add(rule.Key);
                            list.Add(MakeModifier(rule, rule.Value));
                        }
                        break;

                    case RuleSourceKind.HeroBuff:
                        if (rule.ConsumeOnHit)
                        {
                            // 一次性消耗型修正（如多层鼠鼠护盾/好运）：每个 Buff 实例独立加入消耗池
                            for (int b = 0; b < snapshot.SelfBuffs.Count; b++)
                            {
                                BuffInstanceSnapshot buff = snapshot.SelfBuffs[b];
                                if (buff == null || buff.DelayRound > 0 || buff.BuffId != rule.SourceId)
                                    continue;
                                list.Add(MakeModifier(rule, rule.Value));
                            }
                        }
                        else if (rule.ScaleByStack)
                        {
                            int totalStacks = SumActiveBuffStacks(snapshot.SelfBuffs, rule.SourceId, rule.CountZeroProgressAsOne);
                            if (totalStacks > 0)
                            {
                                matchedNonConsumableKeys.Add(rule.Key);
                                list.Add(MakeModifier(rule, rule.Value * totalStacks));
                            }
                        }
                        else
                        {
                            if (HasActiveBuff(snapshot.SelfBuffs, rule.SourceId))
                            {
                                matchedNonConsumableKeys.Add(rule.Key);
                                list.Add(MakeModifier(rule, rule.Value));
                            }
                        }
                        break;
                }
            }

            return list;
        }

        private static ActiveModifierInstance MakeModifier(DamageModifierRule rule, int value)
        {
            return new ActiveModifierInstance
            {
                Op = rule.Op,
                Value = value,
                ConsumeOnHit = rule.ConsumeOnHit,
                Channels = rule.Channels,
                MinDamageAfterSub = rule.MinDamageAfterSub,
                Consumed = false,
            };
        }

        private static List<DamageEvent> CollectActiveHazardEvents(
            MatchRiskSnapshot snapshot,
            IReadOnlyList<HazardRule> rules,
            HazardTargetKind targetKind,
            int cardId)
        {
            List<DamageEvent> events = new List<DamageEvent>(4);
            if (rules == null || rules.Count == 0)
                return events;

            HashSet<string> matchedKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rules.Count; i++)
            {
                HazardRule rule = rules[i];
                if (rule == null || rule.TargetKind != targetKind)
                    continue;
                if (targetKind == HazardTargetKind.SpecificHandCard && rule.TargetCardId != cardId)
                    continue;
                if (matchedKeys.Contains(rule.Key))
                    continue;

                if (!IsHazardRuleActive(snapshot, rule))
                    continue;

                matchedKeys.Add(rule.Key);
                events.Add(new DamageEvent(rule.BaseDamage, rule.Channel, rule.Timing));
            }

            return events;
        }

        private static void AppendMatchingCardHazardEvents(
            MatchRiskSnapshot snapshot,
            IReadOnlyList<HazardRule> rules,
            int cardId,
            List<DamageEvent> output)
        {
            if (rules == null || rules.Count == 0)
                return;

            HashSet<string> matchedKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rules.Count; i++)
            {
                HazardRule rule = rules[i];
                if (rule == null ||
                    rule.TargetKind != HazardTargetKind.SpecificHandCard ||
                    rule.TargetCardId != cardId)
                    continue;
                if (matchedKeys.Contains(rule.Key))
                    continue;
                if (!IsHazardRuleActive(snapshot, rule))
                    continue;

                matchedKeys.Add(rule.Key);
                output.Add(new DamageEvent(rule.BaseDamage, rule.Channel, rule.Timing));
            }
        }

        private static bool IsHazardRuleActive(MatchRiskSnapshot snapshot, HazardRule rule)
        {
            if (rule.RequireHpAboveHalfMax)
            {
                if (snapshot.SelfMaxHp <= 0 || snapshot.SelfHp * 2 <= snapshot.SelfMaxHp)
                    return false;
            }

            switch (rule.SourceKind)
            {
                case RuleSourceKind.Mutator:
                    return snapshot.ActiveMutatorIds.Contains(rule.SourceId) ||
                           HasActiveBuff(snapshot.SelfBuffs, rule.AltBuffId);

                case RuleSourceKind.Relic:
                    return snapshot.SelfRelicIds.Contains(rule.SourceId) ||
                           HasActiveBuff(snapshot.SelfBuffs, rule.AltBuffId);

                case RuleSourceKind.HeroBuff:
                    return HasActiveBuff(snapshot.SelfBuffs, rule.SourceId);

                case RuleSourceKind.Card:
                    return true;

                case RuleSourceKind.SkillActive:
                    return snapshot.SelfActiveSkillId == rule.SourceId;

                default:
                    return false;
            }
        }

        private static bool HasActiveBuff(List<BuffInstanceSnapshot> buffs, int buffId)
        {
            if (buffId <= 0 || buffs == null)
                return false;

            for (int i = 0; i < buffs.Count; i++)
            {
                BuffInstanceSnapshot b = buffs[i];
                if (b != null && b.BuffId == buffId && b.DelayRound <= 0)
                    return true;
            }
            return false;
        }

        private static int SumActiveBuffStacks(
            List<BuffInstanceSnapshot> buffs,
            int buffId,
            bool countZeroProgressAsOne)
        {
            if (buffId <= 0 || buffs == null)
                return 0;

            int sum = 0;
            for (int i = 0; i < buffs.Count; i++)
            {
                BuffInstanceSnapshot b = buffs[i];
                if (b == null || b.BuffId != buffId || b.DelayRound > 0)
                    continue;

                if (b.Progress > 0)
                {
                    sum += b.Progress;
                }
                else if (countZeroProgressAsOne)
                {
                    // 宿主 IsShowIconProgressZero=true 的叠层 Buff，Progress=0 表示生效中的 1 层
                    sum += 1;
                }
            }
            return sum;
        }

        private static void SortEventsByTiming(List<DamageEvent> events)
        {
            if (events.Count <= 1)
                return;

            // 简单稳定的插入排序（列表极短 2~4 项，零分配）
            for (int i = 1; i < events.Count; i++)
            {
                DamageEvent key = events[i];
                int j = i - 1;
                while (j >= 0 && events[j].Timing > key.Timing)
                {
                    events[j + 1] = events[j];
                    j--;
                }
                events[j + 1] = key;
            }
        }
    }

    /// <summary>
    /// 棋盘角色 3D 轮廓所有权仲裁策略（纯逻辑，零 Unity 依赖）：
    /// 确保死亡讯息的红色轮廓在原生 Mark 悬停、选人/选怪窗打开、离场或异步加载竞态下绝不污染宿主状态。
    /// </summary>
    public enum OutlineSyncAction
    {
        None = 0,
        ApplyRed = 1,
        ClearOutline = 2,
        ReleaseOwnershipOnly = 3,
    }

    public static class TeammateOutlinePolicy
    {
        public static OutlineSyncAction DecideSyncAction(
            bool wantRed,
            bool nativeMarked,
            bool externalModalYield,
            bool modOwnsOutline,
            bool outlineLoadInFlight,
            bool redCurrentlyApplied)
        {
            if (nativeMarked)
            {
                // 宿主 CharacterAnimator.Marked 已接管该角色轮廓（橙色），仅让权绝不误关
                return modOwnsOutline ? OutlineSyncAction.ReleaseOwnershipOnly : OutlineSyncAction.None;
            }

            if (externalModalYield)
            {
                // Mark 模式开启（未悬停本角色）或选人/选怪窗打开时，主动清掉本 Mod 红色轮廓再让权，防止红边永久残留
                return modOwnsOutline ? OutlineSyncAction.ClearOutline : OutlineSyncAction.None;
            }

            if (!wantRed)
            {
                return modOwnsOutline ? OutlineSyncAction.ClearOutline : OutlineSyncAction.None;
            }

            if (outlineLoadInFlight)
            {
                // 首次材质异步加载在途时不重发，防止材质加载风暴
                return OutlineSyncAction.None;
            }

            if (modOwnsOutline && redCurrentlyApplied)
                return OutlineSyncAction.None;

            return OutlineSyncAction.ApplyRed;
        }

        public static OutlineSyncAction DecideAsyncCompletionAction(
            int expectedSession,
            int currentSession,
            bool presenterActive,
            bool nativeMarked,
            bool externalModalYield,
            bool modOwnsOutline,
            bool wantRed,
            int expectedOpVersion,
            int currentOpVersion)
        {
            if (nativeMarked)
            {
                // 异步加载刚落地可能覆盖了原生 Mark 橙色，放弃所有权并恢复原版橙色
                return OutlineSyncAction.ReleaseOwnershipOnly;
            }

            if (externalModalYield || expectedSession != currentSession || !presenterActive || !modOwnsOutline || !wantRed)
            {
                return OutlineSyncAction.ClearOutline;
            }

            if (expectedOpVersion != currentOpVersion)
            {
                return OutlineSyncAction.ApplyRed;
            }

            return OutlineSyncAction.None;
        }
    }
}
