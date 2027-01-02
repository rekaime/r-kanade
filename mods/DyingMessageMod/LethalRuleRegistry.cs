using System;
using System.Collections.Generic;

namespace DyingMessageMod
{
    /// <summary>
    /// 伤害通道分类：决定一段伤害事件吃哪些承伤修正器。
    /// </summary>
    public enum DamageChannel
    {
        /// <summary>
        /// 常规/效果牌/畸变/筹码直接伤害（吃狂暴、标记、各类减伤与护盾）。
        /// </summary>
        DirectDamage = 0,

        /// <summary>
        /// 无视常规减伤与护盾的生命流失（仅受锁血/免死保护）。
        /// </summary>
        HpLoss = 1,

        /// <summary>
        /// 地格陷阱类伤害（额外受铁壁/飘浮等陷阱免疫保护）。
        /// </summary>
        TrapDamage = 2,
    }

    [Flags]
    public enum DamageChannelMask
    {
        None = 0,
        DirectDamage = 1 << 0,
        HpLoss = 1 << 1,
        TrapDamage = 1 << 2,
        DirectAndTrap = DirectDamage | TrapDamage,
        AllNonBattle = DirectDamage | HpLoss | TrapDamage,
    }

    public enum RuleSourceKind
    {
        Mutator = 0,
        Relic = 1,
        HeroBuff = 2,
        Card = 3,
        SkillActive = 4,
        SkillPassive = 5,
        PropertyLockHp = 6,
        PropertyMark = 7,
        SherryHannaProximity = 8,
    }

    public enum HazardTargetKind
    {
        /// <summary>
        /// 手牌中所有效果牌（CardType.Effect）。
        /// </summary>
        AllEffectHandCards = 0,

        /// <summary>
        /// 匹配指定 CardId 的单张手牌。
        /// </summary>
        SpecificHandCard = 1,

        /// <summary>
        /// 棋盘上所有存活队友。
        /// </summary>
        BoardTeammates = 2,

        /// <summary>
        /// 本机角色的主动技能按钮。
        /// </summary>
        ActiveSkillButton = 3,
    }

    /// <summary>
    /// 同一触发动作中多段伤害的先后次序。
    /// 日志实证：惊涛御守(50056)/暴雨(60007) 等“使用效果牌时”扣血先于卡牌自身效果（王之力/以毒攻毒）结算。
    /// </summary>
    public enum HazardTiming
    {
        BeforeAction = 0,
        OnAction = 1,
    }

    /// <summary>
    /// 表 A：声明式危害触发源规则（纯数据，零 Unity 依赖）。
    /// </summary>
    public sealed class HazardRule
    {
        public readonly string Key;
        public readonly RuleSourceKind SourceKind;
        public readonly int SourceId;
        public readonly int AltBuffId;
        public readonly HazardTargetKind TargetKind;
        public readonly int TargetCardId;
        public readonly int BaseDamage;
        public readonly DamageChannel Channel;
        public readonly HazardTiming Timing;
        public readonly bool RequireHpAboveHalfMax;

        public HazardRule(
            string key,
            RuleSourceKind sourceKind,
            int sourceId,
            int altBuffId,
            HazardTargetKind targetKind,
            int targetCardId,
            int baseDamage,
            DamageChannel channel,
            HazardTiming timing,
            bool requireHpAboveHalfMax = false)
        {
            Key = key;
            SourceKind = sourceKind;
            SourceId = sourceId;
            AltBuffId = altBuffId;
            TargetKind = targetKind;
            TargetCardId = targetCardId;
            BaseDamage = baseDamage;
            Channel = channel;
            Timing = timing;
            RequireHpAboveHalfMax = requireHpAboveHalfMax;
        }
    }

    public enum DamageModifierOp
    {
        PreventDeath = 0,
        Immune = 1,
        Add = 2,
        Sub = 3,
        CapMax = 4,
        AirbagExceedHpZero = 5,
    }

    /// <summary>
    /// 表 B：声明式自身承伤修正与防死规则（纯数据，零 Unity 依赖）。
    /// </summary>
    public sealed class DamageModifierRule
    {
        public readonly string Key;
        public readonly RuleSourceKind SourceKind;
        public readonly int SourceId;
        public readonly int AltBuffId;
        public readonly DamageModifierOp Op;
        public readonly int Value;
        public readonly bool ScaleByStack;
        public readonly bool CountZeroProgressAsOne;
        public readonly bool ConsumeOnHit;
        public readonly DamageChannelMask Channels;
        public readonly int MinDamageAfterSub;

        public DamageModifierRule(
            string key,
            RuleSourceKind sourceKind,
            int sourceId,
            int altBuffId,
            DamageModifierOp op,
            int value,
            DamageChannelMask channels,
            bool scaleByStack = false,
            bool consumeOnHit = false,
            int minDamageAfterSub = 0,
            bool countZeroProgressAsOne = false)
        {
            Key = key;
            SourceKind = sourceKind;
            SourceId = sourceId;
            AltBuffId = altBuffId;
            Op = op;
            Value = value;
            Channels = channels;
            ScaleByStack = scaleByStack;
            CountZeroProgressAsOne = countZeroProgressAsOne;
            ConsumeOnHit = consumeOnHit;
            MinDamageAfterSub = minDamageAfterSub;
        }
    }

    /// <summary>
    /// 表 A-地格：声明式动态地格陷阱/附着物危害规则（仅限放置在地块上的召唤物/LandBuff，严格排除地图原生 LandType 地块）。
    /// </summary>
    public sealed class LandHazardRule
    {
        public readonly string Key;
        public readonly int SummonId;
        public readonly int BuffId;
        public readonly int BaseDamage;
        public readonly DamageChannel Channel;
        public readonly bool EnemyOwnerOnly;

        public LandHazardRule(
            string key,
            int summonId,
            int buffId,
            int baseDamage,
            DamageChannel channel,
            bool enemyOwnerOnly = false)
        {
            Key = key;
            SummonId = summonId;
            BuffId = buffId;
            BaseDamage = baseDamage;
            Channel = channel;
            EnemyOwnerOnly = enemyOwnerOnly;
        }
    }

    /// <summary>
    /// 全局事件生效的对局模式掩码（对齐 Event.bin GalleryShowMode）。
    /// </summary>
    [Flags]
    public enum MatchModeMask
    {
        None = 0,
        Pvp = 1 << 0,
        Pve = 1 << 1,
        All = Pvp | Pve,
    }

    /// <summary>
    /// 全局事件的伤害/扣血作用范围。
    /// </summary>
    public enum GlobalEventTargetScope
    {
        /// <summary>
        /// 场上所有存活角色（如 30006 食品安全 1 伤、30009 天崩地裂 2 伤）。
        /// </summary>
        AllAliveHeroes = 0,

        /// <summary>
        /// 全场生命值最高的存活角色（如 30206 取长补短 4 伤）。
        /// </summary>
        HighestHpAliveHeroes = 1,

        /// <summary>
        /// 将所有角色生命值设为 1（如 30020 人人平等：不致死，但 HP > 1 时会造成实际掉血）。
        /// </summary>
        SetAllHpToOne = 2,
    }

    /// <summary>
    /// 表 A-事件：声明式全局随机事件危害规则（用于侦探主动技「麻烦制造者」10201/10202 风险预警与二选一弹窗精准高亮）。
    /// </summary>
    public sealed class GlobalEventHazardRule
    {
        public readonly string Key;
        public readonly int EventId;
        public readonly GlobalEventTargetScope TargetScope;
        public readonly int BaseDamage;
        public readonly DamageChannel Channel;
        public readonly MatchModeMask Modes;

        public GlobalEventHazardRule(
            string key,
            int eventId,
            GlobalEventTargetScope targetScope,
            int baseDamage,
            DamageChannel channel,
            MatchModeMask modes)
        {
            Key = key;
            EventId = eventId;
            TargetScope = targetScope;
            BaseDamage = baseDamage;
            Channel = channel;
            Modes = modes;
        }
    }

    /// <summary>
    /// 异步出伤 Buff 的触发回合判定模式（仅在即将出伤的触发回合挂载独立危险 Buff 栏，不含下回合初类 Buff）。
    /// </summary>
    public enum BuffTriggerMode
    {
        /// <summary>
        /// 生效态（DelayRound <= 0）每回合结束触发。
        /// </summary>
        EveryTurnEnd = 0,

        /// <summary>
        /// 多回合倒计时到期引爆（DelayRound <= 0 且 KeepRound <= 1）。
        /// </summary>
        OnFinalKeepRound = 1,

        /// <summary>
        /// 叠层归零爆发（DelayRound <= 0 且 Progress == 1）。
        /// </summary>
        OnFinalProgressStack = 2,
    }

    /// <summary>
    /// 表 C：声明式独立危险状态（本回合末/到期出伤 Buff）危害规则（纯数据，零 Unity 依赖）。
    /// </summary>
    public sealed class TurnEndBuffHazardRule
    {
        public readonly string Key;
        public readonly int BuffId;
        public readonly BuffTriggerMode TriggerMode;
        public readonly int BaseDamage;
        public readonly bool ScaleByStack;
        public readonly bool CountZeroProgressAsOne;
        public readonly bool DamageEqualsCurrentHp;
        public readonly DamageChannel Channel;

        public TurnEndBuffHazardRule(
            string key,
            int buffId,
            BuffTriggerMode triggerMode,
            int baseDamage,
            DamageChannel channel,
            bool scaleByStack = false,
            bool countZeroProgressAsOne = false,
            bool damageEqualsCurrentHp = false)
        {
            Key = key;
            BuffId = buffId;
            TriggerMode = triggerMode;
            BaseDamage = baseDamage;
            Channel = channel;
            ScaleByStack = scaleByStack;
            CountZeroProgressAsOne = countZeroProgressAsOne;
            DamageEqualsCurrentHp = damageEqualsCurrentHp;
        }
    }

    /// <summary>
    /// 当前版本全量审计后的默认规则注册表（表 A + 表 A-地格 + 表 A-事件 + 表 B + 表 C）。
    /// 后续新增畸变、卡牌、筹码、地格陷阱、全局事件、异步出伤 Buff 或承伤修正时只需在此追加声明条目，无需改动评估内核与 UI 代码。
    /// </summary>
    public static class LethalRuleRegistry
    {
        // 独立危险状态栏：已从 Buff.bin 实核均含官方非空 Icon 且 IsShow=true（暂不纳入下回合初类 Buff）
        public const int BuffWarmFlameId = 10490101;          // 温焰（Icon: UT_Buff_1049）：回合结束固定受 2 点伤害（孔雀扇 4 层实机日志实证）
        public const int BuffRedPoisonId = 10081102;          // 赤红之毒（Icon: UT_Buff_RedDot）：每回合受 1 点伤害
        public const int BuffMoneyBombId = 3020801;           // 金钱炸弹（Icon: UT_Buff_HotHongBao）：持续时间结束（KeepRound==1）对 2 格内造成 3 点伤害
        public const int BuffRemodelId = 10009;               // 改造（Icon: UT_Buff_Gaizao）：层数归零时受到当前生命值的伤害
        // 侦探主动技能与全局事件 ID 常量（均已从 Event.bin / Skill.bin 核验）
        public const int SkillDetectiveEventSingleId = 10201; // 芬妮·麻烦制造者（未突破）：本回合停留后额外触发 1 次随机事件
        public const int SkillDetectiveEventChooseId = 10202; // 芬妮·麻烦制造者（突破）：从 2 个随机事件中选择 1 个立刻发动

        public const int EventFoodPoisonId = 30006;           // 食品安全（PVP/PVE）：所有角色立即受到 1 点伤害
        public const int EventEarthquakeId = 30009;           // 天崩地裂（PVP/PVE）：所有角色受到 2 点伤害
        public const int EventEqualityId = 30020;             // 人人平等（PVP）：所有角色生命值变为 1 点，下次受到伤害 -10
        public const int EventBalanceHpId = 30206;            // 取长补短（PVE）：生命值最低者回 4，生命值最高者受 4 点伤害

        // 动态地格陷阱 Summon / LandBuff ID 常量（均已从 GameData_CN 核验，排除原生 LandType 地块）
        public const int SummonBombExpertId = 2002;       // 爆破专家（卡牌 20018）：停留受 3 点伤害
        public const int LandBuffBombExpertId = 200201;
        public const int SummonGenericTrap3Id = 2004;     // 通用 3 伤地格陷阱：停留受 3 点伤害
        public const int LandBuffGenericTrap3Id = 200401;
        public const int SummonMysteryObjectId = 2005;    // 谜之物体 / 过期便当残留陷阱（晕船 60014 / 垃圾分类 10911 / 过期便当 20019）：停留受 3 点伤害
        public const int LandBuffMysteryObjectId = 200501;
        public const int SummonPoisonMistId = 2400;       // 毒雾（技能 103301 身体改造）：停留受 2 点伤害
        public const int LandBuffPoisonMistId = 240001;
        public const int SummonThundercloudId = 2401;     // 雷云（畸变 60013）：角色停留受 2 点伤害
        public const int LandBuffThundercloudId = 240101;
        public const int SummonTwinShadowId = 11111;      // 双生之影（墨影被动 11111）：仅敌方角色停留受 1 点伤害
        public const int LandBuffTwinShadowId = 1111103;
        // 关键游戏配置 ID 常量（均已从 GameData_CN 核验）
        public const int MutatorRainstormId = 60007;      // 暴雨：使用效果牌时受到 1 点伤害
        public const int BuffRainstormId = 6000701;
        public const int MutatorStealId = 60158;          // 抢断：经过友方角色时自身受到 1 点伤害
        public const int BuffStealId = 6015801;

        public const int RelicTideAmuletId = 50056;       // 惊涛御守：使用效果牌时受到 1 点伤害
        public const int BuffTideAmuletId = 5005601;
        public const int RelicSnakeDollId = 50060;        // 小蛇玩偶：受伤后获得逆鳞（-2伤）
        public const int BuffSnakeDollId = 5006001;
        public const int RelicWhetstoneId = 50082;        // 磨刀石：HP <= 50% MaxHP 时获得 -1 伤
        public const int BuffWhetstoneActiveId = 5008202;
        public const int RelicAirbagId = 50086;           // 安全气囊：受到致命伤害（>= 当前生命值）时消耗 6 充能归零；受伤后 +1 充能
        public const int BuffAirbagId = 5008601;
        public const int AirbagEnergyCost = 6;

        public const int CardPoisonCureId = 20006;        // 以毒攻毒：立刻失去 2 点生命（吃狂暴/减伤）
        public const int CardSelfDestructId = 20009;      // 自爆：对自身造成 3 点伤害
        public const int CardPowerOfKingId = 21004;       // 王之力：受到 4 点伤害
        public const int CardReleaseCrimsonId = 21019;    // 释放赤魂：受到 1 点伤害

        public const int SkillVampireBiteId = 10601;      // 嘬你一口：HP > 50% MaxHP 时受到 3 点伤害
        public const int SkillGoodAndBadId = 11011;       // 有好有坏：受到伤害 +1
        public const int BuffGoodAndBadId = 1101101;
        public const int SkillSwampKingId = 12611;        // 湖沼之王：受伤后获得 -1 伤（至回合结束）
        public const int BuffSwampKingId = 1261101;
        public const int SkillBestFriendGuardId = 30613;  // 挚友守护：远野汉娜(305)在橘雪莉(306) 4 格内受到伤害 -1
        public const int BuffBestFriendGuardId = 3061301;
        public const int HeroHannaId = 305;
        public const int HeroSherryId = 306;
        public const int SherryHannaGuardRange = 4;

        public static readonly HazardRule[] DefaultHazardRules = new HazardRule[]
        {
            // ---- 全局「使用效果牌」触发（BeforeAction：先于卡牌自身效果结算） ----
            new HazardRule(
                key: "mutator_rainstorm",
                sourceKind: RuleSourceKind.Mutator,
                sourceId: MutatorRainstormId,
                altBuffId: BuffRainstormId,
                targetKind: HazardTargetKind.AllEffectHandCards,
                targetCardId: 0,
                baseDamage: 1,
                channel: DamageChannel.DirectDamage,
                timing: HazardTiming.BeforeAction),

            new HazardRule(
                key: "relic_tide_amulet",
                sourceKind: RuleSourceKind.Relic,
                sourceId: RelicTideAmuletId,
                altBuffId: BuffTideAmuletId,
                targetKind: HazardTargetKind.AllEffectHandCards,
                targetCardId: 0,
                baseDamage: 1,
                channel: DamageChannel.DirectDamage,
                timing: HazardTiming.BeforeAction),

            // ---- 特定自伤手牌（OnAction） ----
            new HazardRule(
                key: "card_power_of_king",
                sourceKind: RuleSourceKind.Card,
                sourceId: CardPowerOfKingId,
                altBuffId: 0,
                targetKind: HazardTargetKind.SpecificHandCard,
                targetCardId: CardPowerOfKingId,
                baseDamage: 4,
                channel: DamageChannel.DirectDamage,
                timing: HazardTiming.OnAction),

            new HazardRule(
                key: "card_self_destruct",
                sourceKind: RuleSourceKind.Card,
                sourceId: CardSelfDestructId,
                altBuffId: 0,
                targetKind: HazardTargetKind.SpecificHandCard,
                targetCardId: CardSelfDestructId,
                baseDamage: 3,
                channel: DamageChannel.DirectDamage,
                timing: HazardTiming.OnAction),

            new HazardRule(
                key: "card_poison_cure",
                sourceKind: RuleSourceKind.Card,
                sourceId: CardPoisonCureId,
                altBuffId: 0,
                targetKind: HazardTargetKind.SpecificHandCard,
                targetCardId: CardPoisonCureId,
                baseDamage: 2,
                channel: DamageChannel.DirectDamage,
                timing: HazardTiming.OnAction),

            new HazardRule(
                key: "card_release_crimson",
                sourceKind: RuleSourceKind.Card,
                sourceId: CardReleaseCrimsonId,
                altBuffId: 0,
                targetKind: HazardTargetKind.SpecificHandCard,
                targetCardId: CardReleaseCrimsonId,
                baseDamage: 1,
                channel: DamageChannel.DirectDamage,
                timing: HazardTiming.OnAction),

            // ---- 棋盘经过队友触发（OnAction） ----
            new HazardRule(
                key: "mutator_steal",
                sourceKind: RuleSourceKind.Mutator,
                sourceId: MutatorStealId,
                altBuffId: BuffStealId,
                targetKind: HazardTargetKind.BoardTeammates,
                targetCardId: 0,
                baseDamage: 1,
                channel: DamageChannel.DirectDamage,
                timing: HazardTiming.OnAction),

            // ---- 自身主动技能自伤（OnAction） ----
            new HazardRule(
                key: "skill_vampire_bite",
                sourceKind: RuleSourceKind.SkillActive,
                sourceId: SkillVampireBiteId,
                altBuffId: 0,
                targetKind: HazardTargetKind.ActiveSkillButton,
                targetCardId: 0,
                baseDamage: 3,
                channel: DamageChannel.DirectDamage,
                timing: HazardTiming.OnAction,
                requireHpAboveHalfMax: true),
        };

        public static readonly LandHazardRule[] DefaultLandHazardRules = new LandHazardRule[]
        {
            new LandHazardRule(
                key: "land_mystery_object",
                summonId: SummonMysteryObjectId,
                buffId: LandBuffMysteryObjectId,
                baseDamage: 3,
                channel: DamageChannel.TrapDamage,
                enemyOwnerOnly: false),

            new LandHazardRule(
                key: "land_bomb_expert",
                summonId: SummonBombExpertId,
                buffId: LandBuffBombExpertId,
                baseDamage: 3,
                channel: DamageChannel.TrapDamage,
                enemyOwnerOnly: false),

            new LandHazardRule(
                key: "land_thundercloud",
                summonId: SummonThundercloudId,
                buffId: LandBuffThundercloudId,
                baseDamage: 2,
                channel: DamageChannel.TrapDamage,
                enemyOwnerOnly: false),

            new LandHazardRule(
                key: "land_poison_mist",
                summonId: SummonPoisonMistId,
                buffId: LandBuffPoisonMistId,
                baseDamage: 2,
                channel: DamageChannel.TrapDamage,
                enemyOwnerOnly: false),

            new LandHazardRule(
                key: "land_twin_shadow",
                summonId: SummonTwinShadowId,
                buffId: LandBuffTwinShadowId,
                baseDamage: 1,
                channel: DamageChannel.TrapDamage,
                enemyOwnerOnly: true),

            new LandHazardRule(
                key: "land_generic_trap_3",
                summonId: SummonGenericTrap3Id,
                buffId: LandBuffGenericTrap3Id,
                baseDamage: 3,
                channel: DamageChannel.TrapDamage,
                enemyOwnerOnly: false),
        };

        public static LandHazardRule TryMatchLandHazardRule(
            int summonId,
            int buffId,
            IReadOnlyList<LandHazardRule> rules)
        {
            if (rules == null || (summonId <= 0 && buffId <= 0))
                return null;

            for (int i = 0; i < rules.Count; i++)
            {
                LandHazardRule r = rules[i];
                if (r == null)
                    continue;
                if (summonId > 0 && r.SummonId == summonId)
                    return r;
                if (buffId > 0 && r.BuffId == buffId)
                    return r;
            }
            return null;
        }

        public static readonly DamageModifierRule[] DefaultModifierRules = new DamageModifierRule[]
        {
            // ---- 锁血 / 完全免疫 / 陷阱免疫 ----
            new DamageModifierRule("prop_lock_hp", RuleSourceKind.PropertyLockHp, 0, 10015, DamageModifierOp.PreventDeath, 0, DamageChannelMask.AllNonBattle),
            new DamageModifierRule("buff_invincible", RuleSourceKind.HeroBuff, 20000, 0, DamageModifierOp.Immune, 0, DamageChannelMask.AllNonBattle),
            new DamageModifierRule("buff_block_all", RuleSourceKind.HeroBuff, 20001, 0, DamageModifierOp.Immune, 0, DamageChannelMask.AllNonBattle),
            new DamageModifierRule("buff_stealth_aura", RuleSourceKind.HeroBuff, 1030201, 0, DamageModifierOp.Immune, 0, DamageChannelMask.AllNonBattle),
            new DamageModifierRule("buff_deep_mod", RuleSourceKind.HeroBuff, 10331101, 0, DamageModifierOp.Immune, 0, DamageChannelMask.AllNonBattle),
            new DamageModifierRule("buff_iron_wall_trap", RuleSourceKind.HeroBuff, 1030101, 0, DamageModifierOp.Immune, 0, DamageChannelMask.TrapDamage),
            new DamageModifierRule("buff_float_trap", RuleSourceKind.HeroBuff, 3050101, 0, DamageModifierOp.Immune, 0, DamageChannelMask.TrapDamage),

            // ---- 单次伤害上限封顶 ----
            new DamageModifierRule("buff_sturdy_cap1", RuleSourceKind.HeroBuff, 20002, 0, DamageModifierOp.CapMax, 1, DamageChannelMask.DirectAndTrap),

            // ---- 安全气囊（受到致命伤害 >= 当前 HP 时消耗 6 充能归零） ----
            new DamageModifierRule("relic_airbag", RuleSourceKind.Relic, RelicAirbagId, BuffAirbagId, DamageModifierOp.AirbagExceedHpZero, AirbagEnergyCost, DamageChannelMask.DirectAndTrap),

            // ---- 承伤增加 (+) ----
            new DamageModifierRule("buff_berserk", RuleSourceKind.HeroBuff, 2000801, 0, DamageModifierOp.Add, 1, DamageChannelMask.DirectAndTrap),
            new DamageModifierRule("prop_mark", RuleSourceKind.PropertyMark, 10006, 10006, DamageModifierOp.Add, 1, DamageChannelMask.DirectAndTrap),
            new DamageModifierRule("buff_fate_echo", RuleSourceKind.HeroBuff, 1140101, 0, DamageModifierOp.Add, 1, DamageChannelMask.DirectAndTrap),
            new DamageModifierRule("buff_weak_mark", RuleSourceKind.HeroBuff, 1140102, 0, DamageModifierOp.Add, 1, DamageChannelMask.DirectAndTrap),
            new DamageModifierRule("skill_good_and_bad", RuleSourceKind.SkillPassive, SkillGoodAndBadId, BuffGoodAndBadId, DamageModifierOp.Add, 1, DamageChannelMask.DirectAndTrap),
            new DamageModifierRule("buff_culprit", RuleSourceKind.HeroBuff, 10671302, 0, DamageModifierOp.Add, 2, DamageChannelMask.DirectAndTrap),
            new DamageModifierRule("buff_bad_luck_once", RuleSourceKind.HeroBuff, 4000401, 0, DamageModifierOp.Add, 2, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: true),
            new DamageModifierRule("buff_event_vuln_once", RuleSourceKind.HeroBuff, 3200501, 0, DamageModifierOp.Add, 2, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: true),

            // ---- 承伤减免 (-)，减伤后最低可降为 0 ----
            new DamageModifierRule("buff_mouse_shield_99", RuleSourceKind.HeroBuff, 1071101, 0, DamageModifierOp.Sub, 99, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: true, minDamageAfterSub: 0),
            new DamageModifierRule("buff_mouse_shield_3", RuleSourceKind.HeroBuff, 1071102, 0, DamageModifierOp.Sub, 3, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: true, minDamageAfterSub: 0),
            new DamageModifierRule("buff_equality_10", RuleSourceKind.HeroBuff, 3002001, 0, DamageModifierOp.Sub, 10, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: true, minDamageAfterSub: 0),
            new DamageModifierRule("buff_meal_shield_3", RuleSourceKind.HeroBuff, 6020102, 0, DamageModifierOp.Sub, 3, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: true, minDamageAfterSub: 0),
            new DamageModifierRule("buff_good_luck_2", RuleSourceKind.HeroBuff, 4000301, 0, DamageModifierOp.Sub, 2, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: true, minDamageAfterSub: 0),

            new DamageModifierRule("buff_reverse_scale_relic", RuleSourceKind.HeroBuff, 5006001, 0, DamageModifierOp.Sub, 2, DamageChannelMask.DirectAndTrap, scaleByStack: true, consumeOnHit: false, minDamageAfterSub: 0, countZeroProgressAsOne: true),
            new DamageModifierRule("buff_reverse_scale_unit", RuleSourceKind.HeroBuff, 10261101, 0, DamageModifierOp.Sub, 2, DamageChannelMask.DirectAndTrap, scaleByStack: true, consumeOnHit: false, minDamageAfterSub: 0, countZeroProgressAsOne: true),
            new DamageModifierRule("buff_swamp_king", RuleSourceKind.HeroBuff, 1261101, 0, DamageModifierOp.Sub, 1, DamageChannelMask.DirectAndTrap, scaleByStack: true, consumeOnHit: false, minDamageAfterSub: 0, countZeroProgressAsOne: true),
            new DamageModifierRule("buff_ash_stack", RuleSourceKind.HeroBuff, 10531201, 0, DamageModifierOp.Sub, 1, DamageChannelMask.DirectAndTrap, scaleByStack: true, consumeOnHit: false, minDamageAfterSub: 0, countZeroProgressAsOne: false),
            new DamageModifierRule("buff_stable_core", RuleSourceKind.HeroBuff, 10551101, 0, DamageModifierOp.Sub, 1, DamageChannelMask.DirectAndTrap, scaleByStack: true, consumeOnHit: false, minDamageAfterSub: 0, countZeroProgressAsOne: true),

            new DamageModifierRule("buff_holy_sword_guard", RuleSourceKind.HeroBuff, 8000001, 0, DamageModifierOp.Sub, 2, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: false, minDamageAfterSub: 0),
            new DamageModifierRule("buff_big_gong", RuleSourceKind.HeroBuff, 5007002, 0, DamageModifierOp.Sub, 1, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: false, minDamageAfterSub: 0),
            new DamageModifierRule("buff_adaptive_core", RuleSourceKind.HeroBuff, 5007502, 0, DamageModifierOp.Sub, 1, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: false, minDamageAfterSub: 0),
            new DamageModifierRule("buff_whetstone", RuleSourceKind.HeroBuff, 5008202, 0, DamageModifierOp.Sub, 1, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: false, minDamageAfterSub: 0),
            new DamageModifierRule("buff_spell_counter", RuleSourceKind.HeroBuff, 10781201, 0, DamageModifierOp.Sub, 3, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: false, minDamageAfterSub: 0),
            new DamageModifierRule("skill_sherry_hanna_guard", RuleSourceKind.SherryHannaProximity, SkillBestFriendGuardId, BuffBestFriendGuardId, DamageModifierOp.Sub, 1, DamageChannelMask.DirectAndTrap, scaleByStack: false, consumeOnHit: false, minDamageAfterSub: 0),
        };

        public static readonly GlobalEventHazardRule[] DefaultGlobalEventRules = new GlobalEventHazardRule[]
        {
            new GlobalEventHazardRule(
                key: "event_food_poison",
                eventId: EventFoodPoisonId,
                targetScope: GlobalEventTargetScope.AllAliveHeroes,
                baseDamage: 1,
                channel: DamageChannel.DirectDamage,
                modes: MatchModeMask.All),

            new GlobalEventHazardRule(
                key: "event_earthquake",
                eventId: EventEarthquakeId,
                targetScope: GlobalEventTargetScope.AllAliveHeroes,
                baseDamage: 2,
                channel: DamageChannel.DirectDamage,
                modes: MatchModeMask.All),

            new GlobalEventHazardRule(
                key: "event_balance_hp",
                eventId: EventBalanceHpId,
                targetScope: GlobalEventTargetScope.HighestHpAliveHeroes,
                baseDamage: 4,
                channel: DamageChannel.DirectDamage,
                modes: MatchModeMask.Pve),

            new GlobalEventHazardRule(
                key: "event_equality",
                eventId: EventEqualityId,
                targetScope: GlobalEventTargetScope.SetAllHpToOne,
                baseDamage: 0,
                channel: DamageChannel.HpLoss,
                modes: MatchModeMask.Pvp),
        };

        public static readonly TurnEndBuffHazardRule[] DefaultTurnEndBuffRules = new TurnEndBuffHazardRule[]
        {
            new TurnEndBuffHazardRule(
                key: "buff_warm_flame",
                buffId: BuffWarmFlameId,
                triggerMode: BuffTriggerMode.EveryTurnEnd,
                baseDamage: 2,
                channel: DamageChannel.DirectDamage),

            new TurnEndBuffHazardRule(
                key: "buff_red_poison",
                buffId: BuffRedPoisonId,
                triggerMode: BuffTriggerMode.EveryTurnEnd,
                baseDamage: 1,
                channel: DamageChannel.DirectDamage),

            new TurnEndBuffHazardRule(
                key: "buff_money_bomb",
                buffId: BuffMoneyBombId,
                triggerMode: BuffTriggerMode.OnFinalKeepRound,
                baseDamage: 3,
                channel: DamageChannel.DirectDamage),

            new TurnEndBuffHazardRule(
                key: "buff_remodel",
                buffId: BuffRemodelId,
                triggerMode: BuffTriggerMode.OnFinalProgressStack,
                baseDamage: 0,
                channel: DamageChannel.DirectDamage,
                damageEqualsCurrentHp: true),
        };

        public static TurnEndBuffHazardRule TryMatchTurnEndBuffRule(
            int buffId,
            IReadOnlyList<TurnEndBuffHazardRule> rules)
        {
            if (buffId <= 0 || rules == null)
                return null;

            for (int i = 0; i < rules.Count; i++)
            {
                TurnEndBuffHazardRule r = rules[i];
                if (r != null && r.BuffId == buffId)
                    return r;
            }
            return null;
        }

        public static bool IsRandomEventActiveSkill(int skillId)
        {
            return skillId == SkillDetectiveEventSingleId || skillId == SkillDetectiveEventChooseId;
        }

        public static GlobalEventHazardRule TryMatchGlobalEventRule(
            int eventId,
            IReadOnlyList<GlobalEventHazardRule> rules)
        {
            if (eventId <= 0 || rules == null)
                return null;

            for (int i = 0; i < rules.Count; i++)
            {
                GlobalEventHazardRule r = rules[i];
                if (r != null && r.EventId == eventId)
                    return r;
            }
            return null;
        }

        public static bool HasActiveSkillHazardRule(int skillId)
        {
            if (skillId <= 0)
                return false;

            if (IsRandomEventActiveSkill(skillId))
                return true;

            for (int i = 0; i < DefaultHazardRules.Length; i++)
            {
                HazardRule r = DefaultHazardRules[i];
                if (r.TargetKind == HazardTargetKind.ActiveSkillButton && r.SourceId == skillId)
                    return true;
            }
            return false;
        }

        public static bool ChannelMatches(DamageChannelMask mask, DamageChannel channel)
        {
            switch (channel)
            {
                case DamageChannel.DirectDamage:
                    return (mask & DamageChannelMask.DirectDamage) != 0;
                case DamageChannel.HpLoss:
                    return (mask & DamageChannelMask.HpLoss) != 0;
                case DamageChannel.TrapDamage:
                    return (mask & DamageChannelMask.TrapDamage) != 0;
                default:
                    return false;
            }
        }
    }
}
