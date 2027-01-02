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
        public readonly int KeepRound;
        public readonly long UniqueId;

        public BuffInstanceSnapshot(int buffId, int progress, int delayRound = 0)
            : this(buffId, progress, delayRound, 0, 0L)
        {
        }

        public BuffInstanceSnapshot(int buffId, int progress, int delayRound, int keepRound, long uniqueId)
        {
            BuffId = buffId;
            Progress = progress;
            DelayRound = delayRound;
            KeepRound = keepRound;
            UniqueId = uniqueId;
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
    /// 己方存活角色（本机或同队存活队友）的完整承伤快照，用于全局事件（如侦探主动技能事件池与二选一弹窗）的多人精准演算。
    /// </summary>
    public sealed class AllyCombatSnapshot
    {
        public long PlayerId;
        public int HeroId;
        public bool IsSelf;
        public int Hp;
        public int MaxHp;
        public bool IsLockHp;
        public int MarkCount;
        public int EnergyNum;
        public bool SherryHannaProtectionActive;

        public readonly HashSet<int> RelicIds = new HashSet<int>();
        public readonly HashSet<int> PassiveSkillIds = new HashSet<int>();
        public readonly List<BuffInstanceSnapshot> Buffs = new List<BuffInstanceSnapshot>();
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
        public bool IsPveMatch = true;
        public int BoardMaxAliveHeroHp;
        public bool SherryHannaProtectionActive;

        public readonly HashSet<int> ActiveMutatorIds = new HashSet<int>();
        public readonly HashSet<int> SelfRelicIds = new HashSet<int>();
        public readonly HashSet<int> SelfPassiveSkillIds = new HashSet<int>();
        public readonly List<BuffInstanceSnapshot> SelfBuffs = new List<BuffInstanceSnapshot>();
        public readonly List<HandCardSnapshot> HandCards = new List<HandCardSnapshot>();
        public readonly List<TeammateUnitSnapshot> Teammates = new List<TeammateUnitSnapshot>();
        public readonly List<AllyCombatSnapshot> AllyUnits = new List<AllyCombatSnapshot>();
        public readonly List<LandTrapInstanceSnapshot> LandTraps = new List<LandTrapInstanceSnapshot>();
        public readonly List<int> EventChoiceCandidateIds = new List<int>();
    }

    /// <summary>
    /// 单段待结算伤害事件。
    /// </summary>
    public struct DamageEvent
    {
        public int BaseDamage;
        public DamageChannel Channel;
        public HazardTiming Timing;
        public bool DamageEqualsCurrentHp;

        public DamageEvent(int baseDamage, DamageChannel channel, HazardTiming timing)
            : this(baseDamage, channel, timing, false)
        {
        }

        public DamageEvent(int baseDamage, DamageChannel channel, HazardTiming timing, bool damageEqualsCurrentHp)
        {
            BaseDamage = baseDamage;
            Channel = channel;
            Timing = timing;
            DamageEqualsCurrentHp = damageEqualsCurrentHp;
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
    /// 触发源告警级别（互斥分层，同时开启时 Lethal 严格高于 Warning）：
    /// - None：无扣血风险（含减伤/护盾/免疫/安全气囊归 0 或 1 血锁血不掉血）
    /// - Warning：橙色警告（本次触发将造成实际净扣血，不判断致死）
    /// - Lethal：红色致命（本次触发将导致本机角色阵亡）
    /// </summary>
    public enum AlertSeverity
    {
        None = 0,
        Warning = 1,
        Lethal = 2,
    }

    /// <summary>
    /// 独立危险状态栏单个待展示 Buff 的预警结果（按红优先、同级按规则注册顺序排列）。
    /// </summary>
    public struct DangerBuffAlert
    {
        public int BuffId;
        public AlertSeverity Severity;

        public DangerBuffAlert(int buffId, AlertSeverity severity)
        {
            BuffId = buffId;
            Severity = severity;
        }
    }

    /// <summary>
    /// 局内全触发源评估结果（红/橙两集合严格互斥，红色优先，不生成 UI 文本）。
    /// </summary>
    public sealed class LethalEvaluationResult
    {
        public readonly HashSet<int> LethalCardGuids = new HashSet<int>();
        public readonly HashSet<int> WarningCardGuids = new HashSet<int>();
        public readonly HashSet<long> LethalTeammateIds = new HashSet<long>();
        public readonly HashSet<long> WarningTeammateIds = new HashSet<long>();
        public readonly HashSet<int> LethalLandIds = new HashSet<int>();
        public readonly HashSet<int> WarningLandIds = new HashSet<int>();
        public readonly Dictionary<int, AlertSeverity> EventChoiceIndexSeverities = new Dictionary<int, AlertSeverity>();
        public readonly List<DangerBuffAlert> DangerBuffAlerts = new List<DangerBuffAlert>();
        public bool IsActiveSkillLethal;
        public bool IsActiveSkillWarning;

        public AlertSeverity ActiveSkillSeverity =>
            IsActiveSkillLethal ? AlertSeverity.Lethal :
            IsActiveSkillWarning ? AlertSeverity.Warning :
            AlertSeverity.None;

        public bool HasAnyCardAlerts => LethalCardGuids.Count > 0 || WarningCardGuids.Count > 0;
        public bool HasAnyTeammateAlerts => LethalTeammateIds.Count > 0 || WarningTeammateIds.Count > 0;
        public bool HasAnyLandAlerts => LethalLandIds.Count > 0 || WarningLandIds.Count > 0;
        public bool HasAnyEventChoiceAlerts => EventChoiceIndexSeverities.Count > 0;
        public bool HasAnyBuffAlerts => DangerBuffAlerts.Count > 0;

        public AlertSeverity GetBuffSeverity(int buffId)
        {
            for (int i = 0; i < DangerBuffAlerts.Count; i++)
            {
                if (DangerBuffAlerts[i].BuffId == buffId)
                    return DangerBuffAlerts[i].Severity;
            }
            return AlertSeverity.None;
        }

        public AlertSeverity GetEventChoiceSeverity(int index)
        {
            return EventChoiceIndexSeverities.TryGetValue(index, out AlertSeverity sev)
                ? sev
                : AlertSeverity.None;
        }

        public void RecordEventChoice(int index, AlertSeverity severity)
        {
            if (index < 0 || severity == AlertSeverity.None)
                return;

            if (!EventChoiceIndexSeverities.TryGetValue(index, out AlertSeverity existing) || severity > existing)
            {
                EventChoiceIndexSeverities[index] = severity;
            }
        }

        public AlertSeverity GetCardSeverity(int guid)
        {
            if (LethalCardGuids.Contains(guid))
                return AlertSeverity.Lethal;
            if (WarningCardGuids.Contains(guid))
                return AlertSeverity.Warning;
            return AlertSeverity.None;
        }

        public AlertSeverity GetTeammateSeverity(long playerId)
        {
            if (LethalTeammateIds.Contains(playerId))
                return AlertSeverity.Lethal;
            if (WarningTeammateIds.Contains(playerId))
                return AlertSeverity.Warning;
            return AlertSeverity.None;
        }

        public AlertSeverity GetLandSeverity(int landId)
        {
            if (LethalLandIds.Contains(landId))
                return AlertSeverity.Lethal;
            if (WarningLandIds.Contains(landId))
                return AlertSeverity.Warning;
            return AlertSeverity.None;
        }

        public void RecordCard(int guid, AlertSeverity severity)
        {
            if (severity == AlertSeverity.Lethal)
            {
                WarningCardGuids.Remove(guid);
                LethalCardGuids.Add(guid);
            }
            else if (severity == AlertSeverity.Warning && !LethalCardGuids.Contains(guid))
            {
                WarningCardGuids.Add(guid);
            }
        }

        public void RecordTeammate(long playerId, AlertSeverity severity)
        {
            if (severity == AlertSeverity.Lethal)
            {
                WarningTeammateIds.Remove(playerId);
                LethalTeammateIds.Add(playerId);
            }
            else if (severity == AlertSeverity.Warning && !LethalTeammateIds.Contains(playerId))
            {
                WarningTeammateIds.Add(playerId);
            }
        }

        public void RecordLand(int landId, AlertSeverity severity)
        {
            if (severity == AlertSeverity.Lethal)
            {
                WarningLandIds.Remove(landId);
                LethalLandIds.Add(landId);
            }
            else if (severity == AlertSeverity.Warning && !LethalLandIds.Contains(landId))
            {
                WarningLandIds.Add(landId);
            }
        }

        public void RecordActiveSkill(AlertSeverity severity)
        {
            if (severity == AlertSeverity.Lethal)
            {
                IsActiveSkillLethal = true;
                IsActiveSkillWarning = false;
            }
            else if (severity == AlertSeverity.Warning && !IsActiveSkillLethal)
            {
                IsActiveSkillWarning = true;
            }
        }

        public void Clear()
        {
            LethalCardGuids.Clear();
            WarningCardGuids.Clear();
            LethalTeammateIds.Clear();
            WarningTeammateIds.Clear();
            LethalLandIds.Clear();
            WarningLandIds.Clear();
            EventChoiceIndexSeverities.Clear();
            DangerBuffAlerts.Clear();
            IsActiveSkillLethal = false;
            IsActiveSkillWarning = false;
        }
    }

    /// <summary>
    /// 评估开关选项（与配置项一一对应，零依赖）。
    /// </summary>
    public struct EvaluationOptions
    {
        public bool EnableLethalRed;
        public bool EnableDamageWarning;
        public bool EnableCardRed;
        public bool EnableTeammateRed;
        public bool EnableSkillRed;
        public bool EnableTrapLandRed;
        public bool EnableBuffAlert;
        public bool TeammateRedOnlyOnMyTurn;
        public bool TrapLandRedOnlyOnMyTurn;
        public bool HandCardOnlyWhenUsable;

        public static EvaluationOptions AllEnabled()
        {
            return new EvaluationOptions
            {
                EnableLethalRed = true,
                EnableDamageWarning = true,
                EnableCardRed = true,
                EnableTeammateRed = true,
                EnableSkillRed = true,
                EnableTrapLandRed = true,
                EnableBuffAlert = true,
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
                LethalRuleRegistry.DefaultLandHazardRules,
                LethalRuleRegistry.DefaultGlobalEventRules,
                LethalRuleRegistry.DefaultTurnEndBuffRules);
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
                LethalRuleRegistry.DefaultLandHazardRules,
                LethalRuleRegistry.DefaultGlobalEventRules,
                LethalRuleRegistry.DefaultTurnEndBuffRules);
        }

        public static LethalEvaluationResult Evaluate(
            MatchRiskSnapshot snapshot,
            EvaluationOptions options,
            IReadOnlyList<HazardRule> hazardRules,
            IReadOnlyList<DamageModifierRule> modifierRules,
            IReadOnlyList<LandHazardRule> landHazardRules)
        {
            return Evaluate(
                snapshot,
                options,
                hazardRules,
                modifierRules,
                landHazardRules,
                LethalRuleRegistry.DefaultGlobalEventRules,
                LethalRuleRegistry.DefaultTurnEndBuffRules);
        }

        public static LethalEvaluationResult Evaluate(
            MatchRiskSnapshot snapshot,
            EvaluationOptions options,
            IReadOnlyList<HazardRule> hazardRules,
            IReadOnlyList<DamageModifierRule> modifierRules,
            IReadOnlyList<LandHazardRule> landHazardRules,
            IReadOnlyList<GlobalEventHazardRule> globalEventRules)
        {
            return Evaluate(
                snapshot,
                options,
                hazardRules,
                modifierRules,
                landHazardRules,
                globalEventRules,
                LethalRuleRegistry.DefaultTurnEndBuffRules);
        }

        public static LethalEvaluationResult Evaluate(
            MatchRiskSnapshot snapshot,
            EvaluationOptions options,
            IReadOnlyList<HazardRule> hazardRules,
            IReadOnlyList<DamageModifierRule> modifierRules,
            IReadOnlyList<LandHazardRule> landHazardRules,
            IReadOnlyList<GlobalEventHazardRule> globalEventRules,
            IReadOnlyList<TurnEndBuffHazardRule> turnEndBuffRules)
        {
            LethalEvaluationResult result = new LethalEvaluationResult();
            if (snapshot == null || snapshot.SelfHp <= 0)
                return result;

            if (!options.EnableLethalRed && !options.EnableDamageWarning)
                return result;

            List<ActiveModifierInstance> activeModifiers = CollectActiveModifiers(snapshot, modifierRules);
            bool selfHasPreventDeath = HasPreventDeath(activeModifiers);

            // 仅当本机锁血、未开扣血警告、且不存在需多人演算的侦探随机事件风险时才可早退
            bool needsTeamEventEvaluation = options.EnableSkillRed &&
                globalEventRules != null &&
                globalEventRules.Count > 0 &&
                ((snapshot.SelfActiveSkillUsable && LethalRuleRegistry.IsRandomEventActiveSkill(snapshot.SelfActiveSkillId)) ||
                 snapshot.EventChoiceCandidateIds.Count > 0);

            if (selfHasPreventDeath && !options.EnableDamageWarning && !needsTeamEventEvaluation)
                return result;

            OnHitDerivedContext onHitCtx = BuildOnHitDerivedContext(snapshot);

            // 1) 评估每张手牌（先汇总全局用效果牌 BeforeAction 伤害，再附加该卡自身 OnAction 伤害）
            if ((!selfHasPreventDeath || options.EnableDamageWarning) && options.EnableCardRed && snapshot.HandCards.Count > 0)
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

                    AlertSeverity severity = ResolveSeverity(snapshot.SelfHp, outcome, options);
                    if (severity != AlertSeverity.None)
                    {
                        result.RecordCard(card.Guid, severity);
                    }
                }
            }

            // 2) 评估棋盘存活队友（如「抢断」经过队友扣血）
            if ((!selfHasPreventDeath || options.EnableDamageWarning) &&
                options.EnableTeammateRed &&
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

                    AlertSeverity severity = ResolveSeverity(snapshot.SelfHp, outcome, options);
                    if (severity != AlertSeverity.None)
                    {
                        for (int i = 0; i < snapshot.Teammates.Count; i++)
                        {
                            TeammateUnitSnapshot mate = snapshot.Teammates[i];
                            if (mate != null && mate.IsAlive && mate.PlayerId != snapshot.SelfPlayerId)
                            {
                                result.RecordTeammate(mate.PlayerId, severity);
                            }
                        }
                    }
                }
            }

            // 3) 评估本机主动技能按钮（确定自伤技如「嘬你一口」+ 侦探随机事件技 10201/10202 斩杀线橙色预警）
            if (options.EnableSkillRed &&
                snapshot.SelfActiveSkillId > 0 &&
                snapshot.SelfActiveSkillUsable)
            {
                if (!selfHasPreventDeath || options.EnableDamageWarning)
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

                        AlertSeverity severity = ResolveSeverity(snapshot.SelfHp, outcome, options);
                        result.RecordActiveSkill(severity);
                    }
                }

                // 侦探主动技（10201 停留额外事件 / 10202 突破事件二选一）：
                // 仅当当前模式事件池中存在“会使本机或任意存活队友直接阵亡”的即伤事件时，按钮亮橙色预警（防满血期常亮噪点）
                if (options.EnableDamageWarning &&
                    !result.IsActiveSkillLethal &&
                    globalEventRules != null &&
                    globalEventRules.Count > 0 &&
                    LethalRuleRegistry.IsRandomEventActiveSkill(snapshot.SelfActiveSkillId))
                {
                    if (HasAnyPoolEventLethalToAllies(snapshot, modifierRules, globalEventRules))
                    {
                        result.RecordActiveSkill(AlertSeverity.Warning);
                    }
                }
            }

            // 3.5) 评估侦探突破二选一弹窗（LandEventWindow.list_Event）中的具体候选事件卡：
            // 选项已知且后果确定 -> 致死自己或队友亮红（优先），不致死但造成实际掉高亮橙
            if (options.EnableSkillRed &&
                snapshot.EventChoiceCandidateIds.Count > 0 &&
                globalEventRules != null &&
                globalEventRules.Count > 0)
            {
                EvaluateEventChoiceCandidates(snapshot, options, modifierRules, globalEventRules, result);
            }

            // 4) 评估棋盘动态陷阱地块（仅动态放置/生成的谜之物体、爆破专家、雷云、毒雾、敌方影子等，排除地图原生 LandType 地块）
            if ((!selfHasPreventDeath || options.EnableDamageWarning) &&
                options.EnableTrapLandRed &&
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

                        AlertSeverity severity = ResolveSeverity(snapshot.SelfHp, outcome, options);
                        if (severity != AlertSeverity.None)
                        {
                            result.RecordLand(kv.Key, severity);
                        }
                    }
                }
            }

            // 5) 评估本机独立危险状态栏（全对局保持显示，仅在触发回合挂载本回合末/到期爆发型出伤 Buff）
            if ((!selfHasPreventDeath || options.EnableDamageWarning) &&
                options.EnableBuffAlert &&
                snapshot.SelfBuffs.Count > 0 &&
                turnEndBuffRules != null &&
                turnEndBuffRules.Count > 0)
            {
                EvaluateDangerBuffs(snapshot, options, activeModifiers, onHitCtx, turnEndBuffRules, result);
            }

            return result;
        }

        private sealed class TriggeredBuffGroup
        {
            public int BuffId;
            public int RuleOrder;
            public readonly List<DamageEvent> Events = new List<DamageEvent>(2);
            public SurvivalSimulationOutcome IndividualOutcome;
            public bool DealtDamageInCombined;
            public bool BrokeShieldInCombined;
            public bool BrokeAirbagInCombined;
        }

        private struct TaggedBuffDamageEvent
        {
            public int GroupIndex;
            public DamageEvent Event;
        }

        private static void EvaluateDangerBuffs(
            MatchRiskSnapshot snapshot,
            EvaluationOptions options,
            List<ActiveModifierInstance> activeModifiers,
            OnHitDerivedContext onHitCtx,
            IReadOnlyList<TurnEndBuffHazardRule> turnEndBuffRules,
            LethalEvaluationResult result)
        {
            // 按规则顺序建立已触发的 Buff 分组（相同 BuffId 合并为单格显示；相同 UniqueId 去重）
            List<TriggeredBuffGroup> groups = null;
            HashSet<long> seenUniqueIds = null;

            for (int rIdx = 0; rIdx < turnEndBuffRules.Count; rIdx++)
            {
                TurnEndBuffHazardRule rule = turnEndBuffRules[rIdx];
                if (rule == null || rule.BuffId <= 0)
                    continue;

                int totalStacks = 0;
                int matchedCount = 0;

                for (int bIdx = 0; bIdx < snapshot.SelfBuffs.Count; bIdx++)
                {
                    BuffInstanceSnapshot b = snapshot.SelfBuffs[bIdx];
                    if (b == null || b.BuffId != rule.BuffId || b.DelayRound > 0)
                        continue;

                    if (b.UniqueId != 0L)
                    {
                        if (seenUniqueIds == null)
                            seenUniqueIds = new HashSet<long>();
                        if (!seenUniqueIds.Add(b.UniqueId))
                            continue;
                    }

                    if (!IsBuffOnTriggerTurn(b.Progress, b.KeepRound, rule.TriggerMode))
                        continue;

                    matchedCount++;
                    if (rule.ScaleByStack)
                    {
                        if (b.Progress > 0)
                            totalStacks += b.Progress;
                        else if (rule.CountZeroProgressAsOne)
                            totalStacks += 1;
                    }
                }

                if (matchedCount == 0)
                    continue;

                TriggeredBuffGroup grp = new TriggeredBuffGroup
                {
                    BuffId = rule.BuffId,
                    RuleOrder = rIdx,
                };

                if (rule.DamageEqualsCurrentHp)
                {
                    for (int k = 0; k < matchedCount; k++)
                    {
                        // 动态按结算当下 hp 取值，不冻结初始 SelfHp（防止前段掉血或双改造产生虚假气囊/误报致死）
                        grp.Events.Add(new DamageEvent(snapshot.SelfHp, rule.Channel, HazardTiming.OnAction, damageEqualsCurrentHp: true));
                    }
                }
                else if (rule.ScaleByStack)
                {
                    int raw = rule.BaseDamage * totalStacks;
                    if (raw > 0)
                    {
                        grp.Events.Add(new DamageEvent(raw, rule.Channel, HazardTiming.OnAction));
                    }
                }
                else if (rule.BaseDamage > 0)
                {
                    for (int k = 0; k < matchedCount; k++)
                    {
                        grp.Events.Add(new DamageEvent(rule.BaseDamage, rule.Channel, HazardTiming.OnAction));
                    }
                }

                if (grp.Events.Count == 0)
                    continue;

                if (groups == null)
                    groups = new List<TriggeredBuffGroup>(4);
                groups.Add(grp);
            }

            if (groups == null || groups.Count == 0)
                return;

            // 先逐个单独结算，并组装同窗口合算事件序列
            List<TaggedBuffDamageEvent> ascEvents = new List<TaggedBuffDamageEvent>(groups.Count * 2);
            for (int g = 0; g < groups.Count; g++)
            {
                TriggeredBuffGroup grp = groups[g];
                grp.IndividualOutcome = SimulateDamageSequence(
                    snapshot.SelfHp,
                    snapshot.SelfIsLockHp,
                    snapshot.SelfEnergyNum,
                    activeModifiers,
                    grp.Events,
                    onHitCtx);

                for (int e = 0; e < grp.Events.Count; e++)
                {
                    ascEvents.Add(new TaggedBuffDamageEvent
                    {
                        GroupIndex = g,
                        Event = grp.Events[e],
                    });
                }
            }

            for (int i = 1; i < ascEvents.Count; i++)
            {
                TaggedBuffDamageEvent key = ascEvents[i];
                int j = i - 1;
                while (j >= 0 && ascEvents[j].Event.BaseDamage > key.Event.BaseDamage)
                {
                    ascEvents[j + 1] = ascEvents[j];
                    j--;
                }
                ascEvents[j + 1] = key;
            }

            // 同时模拟升序（小伤先破一次性盾）与降序（大伤先落，避免小伤提前充能安全气囊/触发小蛇减伤掩盖致死）取最保守结果
            SurvivalSimulationOutcome ascOutcome = SimulateCombinedBuffEvents(
                snapshot.SelfHp,
                snapshot.SelfIsLockHp,
                snapshot.SelfEnergyNum,
                activeModifiers,
                ascEvents,
                groups,
                onHitCtx);

            bool anyCombinedLethal = ascOutcome.IsLethal;
            int maxCombinedNetDamage = snapshot.SelfHp - ascOutcome.RemainingHp;

            if (ascEvents.Count > 1)
            {
                List<TaggedBuffDamageEvent> descEvents = new List<TaggedBuffDamageEvent>(ascEvents.Count);
                for (int i = ascEvents.Count - 1; i >= 0; i--)
                {
                    descEvents.Add(ascEvents[i]);
                }

                SurvivalSimulationOutcome descOutcome = SimulateCombinedBuffEvents(
                    snapshot.SelfHp,
                    snapshot.SelfIsLockHp,
                    snapshot.SelfEnergyNum,
                    activeModifiers,
                    descEvents,
                    groups,
                    onHitCtx);

                if (descOutcome.IsLethal)
                {
                    anyCombinedLethal = true;
                }
                int descNetDamage = snapshot.SelfHp - descOutcome.RemainingHp;
                if (descNetDamage > maxCombinedNetDamage)
                {
                    maxCombinedNetDamage = descNetDamage;
                }
            }

            List<DangerBuffAlert> lethalList = null;
            List<DangerBuffAlert> warningList = null;

            for (int g = 0; g < groups.Count; g++)
            {
                TriggeredBuffGroup grp = groups[g];
                int indNetDamage = snapshot.SelfHp - grp.IndividualOutcome.RemainingHp;

                AlertSeverity sev = AlertSeverity.None;
                if (anyCombinedLethal || grp.IndividualOutcome.IsLethal)
                {
                    bool participates = grp.DealtDamageInCombined ||
                                        grp.BrokeShieldInCombined ||
                                        grp.BrokeAirbagInCombined ||
                                        grp.IndividualOutcome.IsLethal ||
                                        indNetDamage > 0;
                    if (participates)
                    {
                        sev = options.EnableLethalRed
                            ? AlertSeverity.Lethal
                            : (options.EnableDamageWarning ? AlertSeverity.Warning : AlertSeverity.None);
                    }
                }
                else if (maxCombinedNetDamage > 0 && options.EnableDamageWarning)
                {
                    if (grp.DealtDamageInCombined || grp.BrokeShieldInCombined || indNetDamage > 0)
                    {
                        sev = AlertSeverity.Warning;
                    }
                }

                if (sev == AlertSeverity.Lethal)
                {
                    if (lethalList == null) lethalList = new List<DangerBuffAlert>(4);
                    lethalList.Add(new DangerBuffAlert(grp.BuffId, AlertSeverity.Lethal));
                }
                else if (sev == AlertSeverity.Warning)
                {
                    if (warningList == null) warningList = new List<DangerBuffAlert>(4);
                    warningList.Add(new DangerBuffAlert(grp.BuffId, AlertSeverity.Warning));
                }
            }

            // 红色（致死）排左，橙色（扣血）排右，同级维持规则注册顺序
            if (lethalList != null)
            {
                for (int i = 0; i < lethalList.Count; i++)
                    result.DangerBuffAlerts.Add(lethalList[i]);
            }
            if (warningList != null)
            {
                for (int i = 0; i < warningList.Count; i++)
                    result.DangerBuffAlerts.Add(warningList[i]);
            }
        }

        internal static bool IsBuffOnTriggerTurn(int progress, int keepRound, BuffTriggerMode mode)
        {
            switch (mode)
            {
                case BuffTriggerMode.EveryTurnEnd:
                    return true;
                case BuffTriggerMode.OnFinalKeepRound:
                    // 宿主 KeepRound == 0 表示永久或已过期关闭，严格仅 KeepRound == 1 为引爆最后一回合
                    return keepRound == 1;
                case BuffTriggerMode.OnFinalProgressStack:
                    return progress == 1;
                default:
                    return false;
            }
        }

        private static SurvivalSimulationOutcome SimulateCombinedBuffEvents(
            int startHp,
            bool isLockHp,
            int startEnergy,
            IReadOnlyList<ActiveModifierInstance> sourceModifiers,
            List<TaggedBuffDamageEvent> taggedEvents,
            List<TriggeredBuffGroup> groups,
            OnHitDerivedContext onHitCtx)
        {
            if (startHp <= 0 || taggedEvents == null || taggedEvents.Count == 0)
                return new SurvivalSimulationOutcome(false, startHp, 0);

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

            for (int e = 0; e < taggedEvents.Count; e++)
            {
                TaggedBuffDamageEvent tagged = taggedEvents[e];
                DamageEvent ev = tagged.Event;
                int baseDamage = ev.DamageEqualsCurrentHp ? hp : ev.BaseDamage;
                if (baseDamage <= 0)
                    continue;

                TriggeredBuffGroup grp = groups[tagged.GroupIndex];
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
                                minFloor = mods[m].MinDamageAfterSub;
                            break;
                        case DamageModifierOp.CapMax:
                            if (mods[m].Value < maxCap)
                                maxCap = mods[m].Value;
                            break;
                        case DamageModifierOp.AirbagExceedHpZero:
                            if (airbagIndex < 0)
                                airbagIndex = m;
                            break;
                    }
                }

                if (immune)
                    continue;

                if (derivedSubBonus > 0 && LethalRuleRegistry.ChannelMatches(DamageChannelMask.DirectAndTrap, ev.Channel))
                {
                    subTotal += derivedSubBonus;
                }

                for (int m = 0; m < mods.Length; m++)
                {
                    if (mods[m].Consumed || !mods[m].ConsumeOnHit)
                        continue;
                    if (!LethalRuleRegistry.ChannelMatches(mods[m].Channels, ev.Channel))
                        continue;
                    if (mods[m].Op == DamageModifierOp.Add || mods[m].Op == DamageModifierOp.Sub)
                    {
                        mods[m].Consumed = true;
                        if (mods[m].Op == DamageModifierOp.Sub)
                        {
                            grp.BrokeShieldInCombined = true;
                        }
                    }
                }

                int dmg = baseDamage + addTotal - subTotal;
                if (subTotal > 0 && dmg < minFloor)
                    dmg = minFloor;
                if (dmg < 0)
                    dmg = 0;
                if (dmg > maxCap)
                    dmg = maxCap;

                if (airbagIndex >= 0 && dmg >= hp)
                {
                    int cost = mods[airbagIndex].Value;
                    if (energy >= cost)
                    {
                        energy -= cost;
                        dmg = 0;
                        grp.BrokeAirbagInCombined = true;
                    }
                }

                if (dmg > 0)
                {
                    grp.DealtDamageInCombined = true;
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

        private static AlertSeverity ResolveSeverity(
            int startHp,
            SurvivalSimulationOutcome outcome,
            EvaluationOptions options)
        {
            // 同时开启时红色（致死 Error）严格优先于橙色（扣血 Warning）
            if (options.EnableLethalRed && outcome.IsLethal)
                return AlertSeverity.Lethal;

            // 橙色警告按“经过完整减伤/免疫/护盾/气囊/锁血结算后实际会净掉血”判定
            if (options.EnableDamageWarning && (startHp - outcome.RemainingHp) > 0)
                return AlertSeverity.Warning;

            return AlertSeverity.None;
        }

        private static bool HasAnyPoolEventLethalToAllies(
            MatchRiskSnapshot snapshot,
            IReadOnlyList<DamageModifierRule> modifierRules,
            IReadOnlyList<GlobalEventHazardRule> globalEventRules)
        {
            MatchModeMask modeFlag = snapshot.IsPveMatch ? MatchModeMask.Pve : MatchModeMask.Pvp;
            List<AllyCombatSnapshot> allies = ResolveEvaluatedAllies(snapshot);
            if (allies.Count == 0)
                return false;

            int boardMaxHp = ResolveBoardMaxAliveHeroHp(snapshot, allies);

            for (int i = 0; i < globalEventRules.Count; i++)
            {
                GlobalEventHazardRule rule = globalEventRules[i];
                if (rule == null || (rule.Modes & modeFlag) == 0)
                    continue;
                if (rule.TargetScope == GlobalEventTargetScope.SetAllHpToOne || rule.BaseDamage <= 0)
                    continue;

                EvaluateSingleGlobalEventAgainstAllies(rule, allies, boardMaxHp, modifierRules, out bool anyLethal, out _);
                if (anyLethal)
                    return true;
            }

            return false;
        }

        private static void EvaluateEventChoiceCandidates(
            MatchRiskSnapshot snapshot,
            EvaluationOptions options,
            IReadOnlyList<DamageModifierRule> modifierRules,
            IReadOnlyList<GlobalEventHazardRule> globalEventRules,
            LethalEvaluationResult result)
        {
            List<AllyCombatSnapshot> allies = ResolveEvaluatedAllies(snapshot);
            if (allies.Count == 0)
                return;

            int boardMaxHp = ResolveBoardMaxAliveHeroHp(snapshot, allies);

            for (int i = 0; i < snapshot.EventChoiceCandidateIds.Count; i++)
            {
                int eventId = snapshot.EventChoiceCandidateIds[i];
                GlobalEventHazardRule rule = LethalRuleRegistry.TryMatchGlobalEventRule(eventId, globalEventRules);
                if (rule == null)
                    continue;

                EvaluateSingleGlobalEventAgainstAllies(rule, allies, boardMaxHp, modifierRules, out bool anyLethal, out bool anyHpLost);
                if (options.EnableLethalRed && anyLethal)
                {
                    result.RecordEventChoice(i, AlertSeverity.Lethal);
                }
                else if (options.EnableDamageWarning && (anyLethal || anyHpLost))
                {
                    result.RecordEventChoice(i, AlertSeverity.Warning);
                }
            }
        }

        private static void EvaluateSingleGlobalEventAgainstAllies(
            GlobalEventHazardRule rule,
            List<AllyCombatSnapshot> allies,
            int boardMaxHp,
            IReadOnlyList<DamageModifierRule> modifierRules,
            out bool anyLethal,
            out bool anyHpLost)
        {
            anyLethal = false;
            anyHpLost = false;

            if (rule == null || allies == null || allies.Count == 0)
                return;

            if (rule.TargetScope == GlobalEventTargetScope.SetAllHpToOne)
            {
                for (int i = 0; i < allies.Count; i++)
                {
                    AllyCombatSnapshot ally = allies[i];
                    if (ally != null && ally.Hp > 1)
                    {
                        anyHpLost = true;
                        break;
                    }
                }
                return;
            }

            if (rule.BaseDamage <= 0)
                return;

            DamageEvent[] evs = new DamageEvent[]
            {
                new DamageEvent(rule.BaseDamage, rule.Channel, HazardTiming.OnAction),
            };

            for (int i = 0; i < allies.Count; i++)
            {
                AllyCombatSnapshot ally = allies[i];
                if (ally == null || ally.Hp <= 0)
                    continue;

                if (rule.TargetScope == GlobalEventTargetScope.HighestHpAliveHeroes &&
                    (boardMaxHp <= 0 || ally.Hp < boardMaxHp))
                {
                    continue;
                }

                List<ActiveModifierInstance> allyMods = CollectActiveModifiersForUnit(
                    ally.IsLockHp,
                    ally.MarkCount,
                    ally.SherryHannaProtectionActive,
                    ally.RelicIds,
                    ally.PassiveSkillIds,
                    ally.Buffs,
                    modifierRules);

                OnHitDerivedContext allyOnHit = new OnHitDerivedContext
                {
                    MaxHp = ally.MaxHp,
                    HasSnakeDollRelic = ally.RelicIds.Contains(LethalRuleRegistry.RelicSnakeDollId),
                    HasSwampKingPassive = ally.PassiveSkillIds.Contains(LethalRuleRegistry.SkillSwampKingId),
                    HasWhetstoneRelic = ally.RelicIds.Contains(LethalRuleRegistry.RelicWhetstoneId),
                    WhetstoneAlreadyActive = HasActiveBuff(ally.Buffs, LethalRuleRegistry.BuffWhetstoneActiveId),
                };

                SurvivalSimulationOutcome outcome = SimulateDamageSequence(
                    ally.Hp,
                    ally.IsLockHp,
                    ally.EnergyNum,
                    allyMods,
                    evs,
                    allyOnHit);

                if (outcome.IsLethal)
                {
                    anyLethal = true;
                    anyHpLost = true;
                    return;
                }

                if ((ally.Hp - outcome.RemainingHp) > 0)
                {
                    anyHpLost = true;
                }
            }
        }

        private static List<AllyCombatSnapshot> ResolveEvaluatedAllies(MatchRiskSnapshot snapshot)
        {
            if (snapshot.AllyUnits.Count > 0)
                return snapshot.AllyUnits;

            // 兼容仅填充 Self* 字段的旧快照/单测：自动构造本机单人列表
            List<AllyCombatSnapshot> fallback = new List<AllyCombatSnapshot>(1);
            if (snapshot.SelfHp > 0)
            {
                AllyCombatSnapshot self = new AllyCombatSnapshot
                {
                    PlayerId = snapshot.SelfPlayerId,
                    HeroId = snapshot.SelfHeroId,
                    IsSelf = true,
                    Hp = snapshot.SelfHp,
                    MaxHp = snapshot.SelfMaxHp,
                    IsLockHp = snapshot.SelfIsLockHp,
                    MarkCount = snapshot.SelfMarkCount,
                    EnergyNum = snapshot.SelfEnergyNum,
                    SherryHannaProtectionActive = snapshot.SherryHannaProtectionActive,
                };
                foreach (int r in snapshot.SelfRelicIds) self.RelicIds.Add(r);
                foreach (int p in snapshot.SelfPassiveSkillIds) self.PassiveSkillIds.Add(p);
                for (int i = 0; i < snapshot.SelfBuffs.Count; i++) self.Buffs.Add(snapshot.SelfBuffs[i]);
                fallback.Add(self);
            }
            return fallback;
        }

        private static int ResolveBoardMaxAliveHeroHp(MatchRiskSnapshot snapshot, List<AllyCombatSnapshot> allies)
        {
            int maxHp = snapshot.BoardMaxAliveHeroHp;
            for (int i = 0; i < allies.Count; i++)
            {
                AllyCombatSnapshot ally = allies[i];
                if (ally != null && ally.Hp > maxHp)
                {
                    maxHp = ally.Hp;
                }
            }
            return maxHp;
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
                int baseDamage = ev.DamageEqualsCurrentHp ? hp : ev.BaseDamage;
                if (baseDamage <= 0)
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

                int dmg = baseDamage + addTotal - subTotal;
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

                // 安全气囊（50086）：受到致命伤害（dmg >= hp，即足以使生命值归零）且充能 >= 消耗值时，消耗充能使本次伤害变为 0
                // 注：配表字面写“超过当前生命值”，实际服务端按致死即免伤（dmg >= hp）结算
                if (airbagIndex >= 0 && dmg >= hp)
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
            return CollectActiveModifiersForUnit(
                snapshot.SelfIsLockHp,
                snapshot.SelfMarkCount,
                snapshot.SherryHannaProtectionActive,
                snapshot.SelfRelicIds,
                snapshot.SelfPassiveSkillIds,
                snapshot.SelfBuffs,
                rules);
        }

        private static List<ActiveModifierInstance> CollectActiveModifiersForUnit(
            bool isLockHp,
            int markCount,
            bool sherryHannaProtectionActive,
            HashSet<int> relicIds,
            HashSet<int> passiveSkillIds,
            List<BuffInstanceSnapshot> buffs,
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
                        if (isLockHp || HasActiveBuff(buffs, rule.AltBuffId))
                        {
                            matchedNonConsumableKeys.Add(rule.Key);
                            list.Add(MakeModifier(rule, rule.Value));
                        }
                        break;

                    case RuleSourceKind.PropertyMark:
                        if (markCount > 0 || HasActiveBuff(buffs, rule.AltBuffId))
                        {
                            matchedNonConsumableKeys.Add(rule.Key);
                            list.Add(MakeModifier(rule, rule.Value));
                        }
                        break;

                    case RuleSourceKind.SkillPassive:
                        if ((passiveSkillIds != null && passiveSkillIds.Contains(rule.SourceId)) ||
                            HasActiveBuff(buffs, rule.AltBuffId))
                        {
                            matchedNonConsumableKeys.Add(rule.Key);
                            list.Add(MakeModifier(rule, rule.Value));
                        }
                        break;

                    case RuleSourceKind.Relic:
                        if ((relicIds != null && relicIds.Contains(rule.SourceId)) ||
                            HasActiveBuff(buffs, rule.AltBuffId))
                        {
                            matchedNonConsumableKeys.Add(rule.Key);
                            list.Add(MakeModifier(rule, rule.Value));
                        }
                        break;

                    case RuleSourceKind.SherryHannaProximity:
                        if (sherryHannaProtectionActive)
                        {
                            matchedNonConsumableKeys.Add(rule.Key);
                            list.Add(MakeModifier(rule, rule.Value));
                        }
                        break;

                    case RuleSourceKind.HeroBuff:
                        if (buffs == null)
                            break;

                        if (rule.ConsumeOnHit)
                        {
                            // 一次性消耗型修正（如多层鼠鼠护盾/好运）：每个 Buff 实例独立加入消耗池
                            for (int b = 0; b < buffs.Count; b++)
                            {
                                BuffInstanceSnapshot buff = buffs[b];
                                if (buff == null || buff.DelayRound > 0 || buff.BuffId != rule.SourceId)
                                    continue;
                                list.Add(MakeModifier(rule, rule.Value));
                            }
                        }
                        else if (rule.ScaleByStack)
                        {
                            int totalStacks = SumActiveBuffStacks(buffs, rule.SourceId, rule.CountZeroProgressAsOne);
                            if (totalStacks > 0)
                            {
                                matchedNonConsumableKeys.Add(rule.Key);
                                list.Add(MakeModifier(rule, rule.Value * totalStacks));
                            }
                        }
                        else
                        {
                            if (HasActiveBuff(buffs, rule.SourceId))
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
    /// 支持 None / Warning（橙）/ Lethal（红）三态平滑切换，确保在原生 Mark 悬停、选人/选怪窗打开、离场或异步加载竞态下绝不污染宿主状态。
    /// </summary>
    public enum OutlineSyncAction
    {
        None = 0,
        ApplyRed = 1,
        ClearOutline = 2,
        ReleaseOwnershipOnly = 3,
        ApplyWarning = 4,
    }

    /// <summary>
    /// 宿主 CharacterOutlineController 当前真实轮廓状态（用于捕获 Mark 悬停快进快出或其他系统接管引起的状态漂移）。
    /// </summary>
    public enum HostOutlineState
    {
        Inactive = 0,
        ModWarning = 1,
        ModLethal = 2,
        ForeignColor = 3,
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
            return DecideSyncAction(
                wantRed ? AlertSeverity.Lethal : AlertSeverity.None,
                nativeMarked,
                externalModalYield,
                modOwnsOutline,
                outlineLoadInFlight,
                redCurrentlyApplied ? AlertSeverity.Lethal : AlertSeverity.None);
        }

        public static OutlineSyncAction DecideSyncAction(
            AlertSeverity desiredSeverity,
            bool nativeMarked,
            bool externalModalYield,
            bool modOwnsOutline,
            bool outlineLoadInFlight,
            AlertSeverity appliedSeverity)
        {
            HostOutlineState assumedHostState = !modOwnsOutline || appliedSeverity == AlertSeverity.None
                ? HostOutlineState.Inactive
                : (appliedSeverity == AlertSeverity.Lethal ? HostOutlineState.ModLethal : HostOutlineState.ModWarning);

            return DecideSyncAction(
                desiredSeverity,
                nativeMarked,
                externalModalYield,
                modOwnsOutline,
                outlineLoadInFlight,
                assumedHostState);
        }

        public static OutlineSyncAction DecideSyncAction(
            AlertSeverity desiredSeverity,
            bool nativeMarked,
            bool externalModalYield,
            bool modOwnsOutline,
            bool outlineLoadInFlight,
            HostOutlineState hostState)
        {
            if (nativeMarked)
            {
                // 宿主 CharacterAnimator.Marked 已接管该角色轮廓（原版橙色），仅让权绝不误关
                return modOwnsOutline ? OutlineSyncAction.ReleaseOwnershipOnly : OutlineSyncAction.None;
            }

            if (externalModalYield)
            {
                // Mark 模式开启（未悬停本角色）或选人/选怪窗打开时，主动清掉本 Mod 轮廓再让权，防止残留
                if (!modOwnsOutline)
                    return OutlineSyncAction.None;
                return hostState == HostOutlineState.ForeignColor || hostState == HostOutlineState.Inactive
                    ? OutlineSyncAction.ReleaseOwnershipOnly
                    : OutlineSyncAction.ClearOutline;
            }

            if (outlineLoadInFlight)
            {
                // 首次材质异步加载在途时不重发，防止材质加载风暴（落地后由 DecideAsyncCompletionAction 纠正色值）
                return OutlineSyncAction.None;
            }

            // 宿主当前已被其他系统/Mod 覆写为非本 Mod 色值时，持续按字段级所有权让权，绝不强行抢写或误清
            if (hostState == HostOutlineState.ForeignColor)
            {
                return modOwnsOutline ? OutlineSyncAction.ReleaseOwnershipOnly : OutlineSyncAction.None;
            }

            if (desiredSeverity == AlertSeverity.None)
            {
                if (!modOwnsOutline)
                    return OutlineSyncAction.None;
                return hostState == HostOutlineState.Inactive
                    ? OutlineSyncAction.ReleaseOwnershipOnly
                    : OutlineSyncAction.ClearOutline;
            }

            AlertSeverity effectiveHostSeverity =
                hostState == HostOutlineState.ModLethal ? AlertSeverity.Lethal :
                hostState == HostOutlineState.ModWarning ? AlertSeverity.Warning :
                AlertSeverity.None;

            if (modOwnsOutline && effectiveHostSeverity == desiredSeverity)
                return OutlineSyncAction.None;

            return desiredSeverity == AlertSeverity.Lethal
                ? OutlineSyncAction.ApplyRed
                : OutlineSyncAction.ApplyWarning;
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
            return DecideAsyncCompletionAction(
                expectedSession,
                currentSession,
                presenterActive,
                nativeMarked,
                externalModalYield,
                modOwnsOutline,
                wantRed ? AlertSeverity.Lethal : AlertSeverity.None,
                AlertSeverity.Lethal,
                expectedOpVersion,
                currentOpVersion);
        }

        public static OutlineSyncAction DecideAsyncCompletionAction(
            int expectedSession,
            int currentSession,
            bool presenterActive,
            bool nativeMarked,
            bool externalModalYield,
            bool modOwnsOutline,
            AlertSeverity desiredSeverity,
            AlertSeverity inFlightSeverity,
            int expectedOpVersion,
            int currentOpVersion)
        {
            if (nativeMarked)
            {
                // 异步加载刚落地可能覆盖了原生 Mark 橙色，放弃所有权并恢复原版橙色
                return OutlineSyncAction.ReleaseOwnershipOnly;
            }

            if (externalModalYield ||
                expectedSession != currentSession ||
                !presenterActive ||
                !modOwnsOutline ||
                desiredSeverity == AlertSeverity.None)
            {
                return OutlineSyncAction.ClearOutline;
            }

            if (expectedOpVersion != currentOpVersion || inFlightSeverity != desiredSeverity)
            {
                return desiredSeverity == AlertSeverity.Lethal
                    ? OutlineSyncAction.ApplyRed
                    : OutlineSyncAction.ApplyWarning;
            }

            return OutlineSyncAction.None;
        }
    }
}
