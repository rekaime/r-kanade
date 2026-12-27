namespace ManosabaRefuteCutInMod
{
    public enum CutInCharacter
    {
        None = 0,
        Ema = 1,
        Hiro = 2,
        Hanna = 3,
        Sherry = 4
    }

    public enum CutInTriggerKind
    {
        None = 0,
        Kill = 1,
        Dodge = 2,
        DodgeCounter = 3
    }

    public enum CutInPoseVariant
    {
        Primary = 0,
        Intense = 1
    }

    public readonly struct CutInTriggerEvent
    {
        public readonly CutInCharacter Character;
        public readonly CutInTriggerKind Kind;
        public readonly CutInPoseVariant Variant;
        public readonly long BattleId;
        public readonly int AttackerPoint;
        public readonly int DefenderVal;
        public readonly int DefenderPreHp;
        public readonly int DefenderIncHp;

        public CutInTriggerEvent(
            CutInCharacter character,
            CutInTriggerKind kind,
            CutInPoseVariant variant,
            long battleId,
            int attackerPoint,
            int defenderVal,
            int defenderPreHp,
            int defenderIncHp)
        {
            Character = character;
            Kind = kind;
            Variant = variant;
            BattleId = battleId;
            AttackerPoint = attackerPoint;
            DefenderVal = defenderVal;
            DefenderPreHp = defenderPreHp;
            DefenderIncHp = defenderIncHp;
        }
    }

    /// <summary>
    /// 在 BattleS2C(IsEnd=true) 唯一收口点采集的权威结算快照：
    /// - Attacker / Defender 双方信息与 BattleId 直接来自当前 BattleS2C.Battle；
    /// - DirectorDefendDiceResult / DirectorCounterAttack 来自宿主 BattleShowDirector
    ///   （由前一串行包 BattleChoiceS2C -> RefreshDice_Defender 原子成对写入）；
    /// - DefenderPreHp 来自宿主 BattleLogic.PlayerDatas（BattleShowDirector.VictimHp 同源战前生命值）。
    /// </summary>
    public readonly struct BattleResolutionSnapshot
    {
        public readonly long BattleId;
        public readonly long AttackerPlayerId;
        public readonly int AttackerHeroId;
        public readonly int AttackerPoint;
        public readonly long DefenderPlayerId;
        public readonly int DefenderHeroId;
        public readonly bool DefenderDodge;
        public readonly int DefenderPreHp;
        public readonly int DefenderIncHp;
        public readonly long ChainAttackerPlayerId;
        public readonly int ChainAttackDamage;
        public readonly bool IsEnd;
        public readonly int DirectorDefendDiceResult;
        public readonly bool DirectorCounterAttack;

        public BattleResolutionSnapshot(
            long battleId,
            long attackerPlayerId,
            int attackerHeroId,
            int attackerPoint,
            long defenderPlayerId,
            int defenderHeroId,
            bool defenderDodge,
            int defenderPreHp,
            int defenderIncHp,
            long chainAttackerPlayerId,
            int chainAttackDamage,
            bool isEnd,
            int directorDefendDiceResult,
            bool directorCounterAttack)
        {
            BattleId = battleId;
            AttackerPlayerId = attackerPlayerId;
            AttackerHeroId = attackerHeroId;
            AttackerPoint = attackerPoint;
            DefenderPlayerId = defenderPlayerId;
            DefenderHeroId = defenderHeroId;
            DefenderDodge = defenderDodge;
            DefenderPreHp = defenderPreHp;
            DefenderIncHp = defenderIncHp;
            ChainAttackerPlayerId = chainAttackerPlayerId;
            ChainAttackDamage = chainAttackDamage;
            IsEnd = isEnd;
            DirectorDefendDiceResult = directorDefendDiceResult;
            DirectorCounterAttack = directorCounterAttack;
        }
    }

    /// <summary>
    /// 单一收口战斗演出裁决内核（零 Unity 依赖，可直接做确定性边界测试）：
    /// - 在 BattleS2C(IsEnd=true) 唯一收口点统一裁决三类战斗触发：
    ///   1) 防御方为本机：对齐 BattleShowDirector.DefendDiceSuccess() IL，判定普通闪避（Primary）或闪避反击（Intense）；
    ///   2) 攻击方或联携追击方为本机（非自伤）：对齐 BattleShowDirector.VictimDead() / VictimHp() IL，判定战斗击杀（Intense）；
    /// - 按 (BattleId, AttackerPlayerId, DefenderPlayerId) 粒度去重：既防止重连补包或同回合重复派发，
    ///   又兼容反击第二回合（攻防互换，即使服务端复用 BattleId）继续正常触发击杀演出。
    /// </summary>
    public sealed class CutInDecisionEngine
    {
        public const int HeroIdHanna = 305;
        public const int HeroIdSherry = 306;
        public const int HeroIdHiro = 307;
        public const int HeroIdEma = 308;

        private long _lastConsumedBattleId;
        private long _lastConsumedAttackerId;
        private long _lastConsumedDefenderId;
        private bool _suppressWholeBattleId;

        public static bool IsScopeEligible(
            bool enabled,
            bool isBattleScene,
            bool isRoomRunning,
            bool isWatcher,
            bool isReplay)
        {
            return enabled
                && isBattleScene
                && isRoomRunning
                && !isWatcher
                && !isReplay;
        }

        public static CutInCharacter ResolveCharacter(int heroId)
        {
            if (heroId == HeroIdEma) return CutInCharacter.Ema;
            if (heroId == HeroIdHiro) return CutInCharacter.Hiro;
            if (heroId == HeroIdHanna) return CutInCharacter.Hanna;
            if (heroId == HeroIdSherry) return CutInCharacter.Sherry;
            return CutInCharacter.None;
        }

        public static string ResolveDisplayName(CutInCharacter character)
        {
            switch (character)
            {
                case CutInCharacter.Ema: return "樱羽艾玛";
                case CutInCharacter.Hiro: return "二阶堂希罗";
                case CutInCharacter.Hanna: return "远野汉娜";
                case CutInCharacter.Sherry: return "橘雪莉";
                default: return "未知角色";
            }
        }

        public static string ResolveTriggerName(CutInTriggerKind kind)
        {
            switch (kind)
            {
                case CutInTriggerKind.Kill: return "战斗击杀";
                case CutInTriggerKind.Dodge: return "普通闪避";
                case CutInTriggerKind.DodgeCounter: return "闪避反击";
                default: return "未知触发";
            }
        }

        public static CutInPoseVariant ResolvePoseVariant(CutInTriggerKind kind)
        {
            return (kind == CutInTriggerKind.Kill || kind == CutInTriggerKind.DodgeCounter)
                ? CutInPoseVariant.Intense
                : CutInPoseVariant.Primary;
        }

        /// <summary>
        /// 按场景无关姿态键（&lt;char&gt;_primary / &lt;char&gt;_intense）解析前景立绘键名：
        /// - Primary（普通闪避）：ema_primary / hiro_primary（或 hiro_witch_primary）/ hanna_primary / sherry_primary
        /// - Intense（战斗击杀 / 闪避反击）：ema_intense / hiro_intense（或 hiro_witch_intense）/ hanna_intense / sherry_intense
        /// </summary>
        public static string ResolvePortraitKey(
            CutInCharacter character,
            CutInPoseVariant variant,
            bool useWitchForm = false)
        {
            bool intense = variant == CutInPoseVariant.Intense;
            switch (character)
            {
                case CutInCharacter.Ema:
                    return intense ? "ema_intense" : "ema_primary";
                case CutInCharacter.Hiro:
                    if (useWitchForm)
                        return intense ? "hiro_witch_intense" : "hiro_witch_primary";
                    return intense ? "hiro_intense" : "hiro_primary";
                case CutInCharacter.Hanna:
                    return intense ? "hanna_intense" : "hanna_primary";
                case CutInCharacter.Sherry:
                    return intense ? "sherry_intense" : "sherry_primary";
                default:
                    return null;
            }
        }

        /// <summary>
        /// 解析角色前景紧光晕蒙版键名（艾玛/希罗常态/希罗魔女化双态各共用单张；汉娜/雪莉按双姿态独立贴合轮廓）。
        /// </summary>
        public static string ResolveLumKey(
            CutInCharacter character,
            CutInPoseVariant variant,
            bool useWitchForm = false)
        {
            bool intense = variant == CutInPoseVariant.Intense;
            switch (character)
            {
                case CutInCharacter.Ema:
                    return "ema_lum";
                case CutInCharacter.Hiro:
                    return useWitchForm ? "hiro_witch_lum" : "hiro_lum";
                case CutInCharacter.Hanna:
                    return intense ? "hanna_intense_lum" : "hanna_primary_lum";
                case CutInCharacter.Sherry:
                    return intense ? "sherry_intense_lum" : "sherry_primary_lum";
                default:
                    return null;
            }
        }

        /// <summary>
        /// 解析角色前景锐利投影蒙版键名（艾玛/希罗常态/希罗魔女化双态各共用单张；汉娜/雪莉按双姿态独立贴合轮廓）。
        /// </summary>
        public static string ResolveShadowKey(
            CutInCharacter character,
            CutInPoseVariant variant,
            bool useWitchForm = false)
        {
            bool intense = variant == CutInPoseVariant.Intense;
            switch (character)
            {
                case CutInCharacter.Ema:
                    return "ema_shadow";
                case CutInCharacter.Hiro:
                    return useWitchForm ? "hiro_witch_shadow" : "hiro_shadow";
                case CutInCharacter.Hanna:
                    return intense ? "hanna_intense_shadow" : "hanna_primary_shadow";
                case CutInCharacter.Sherry:
                    return intense ? "sherry_intense_shadow" : "sherry_primary_shadow";
                default:
                    return null;
            }
        }

        /// <summary>
        /// 对齐宿主 BattleShowDirector.DefendDiceSuccess() IL：
        /// 攻方掷出 6 时防御方需最终闪避值 == 6 才算闪避成功，否则需严格大于攻方骰点；
        /// defendDiceResult <= 0 拦截未就绪/清零/摩西破绽归零值；攻方骰点仅拦截负数以兼容极端减攻归零卡效。
        /// </summary>
        public static bool IsDefendDiceSuccess(int attackerPoint, int defendDiceResult)
        {
            if (attackerPoint < 0 || defendDiceResult <= 0)
                return false;

            return attackerPoint == 6
                ? defendDiceResult == 6
                : defendDiceResult > attackerPoint;
        }

        /// <summary>
        /// 对齐宿主 BattleShowDirector.VictimDead() / VictimHp() IL：
        /// 防御方战前生命 > 0、本次战斗直接伤害 IncHp < 0、且战前生命 + IncHp <= 0 时判定为直接战斗击杀。
        /// 闪避成功/免伤（IncHp == 0）、锁血存活（preHp + IncHp > 0）与战前已倒地（preHp <= 0）均严格拦截。
        /// </summary>
        public static bool IsBattleKill(int defenderPreHp, int defenderIncHp)
        {
            return defenderPreHp > 0
                && defenderIncHp < 0
                && ((long)defenderPreHp + (long)defenderIncHp) <= 0L;
        }

        /// <summary>
        /// 对齐宿主 BattleShowDirector.VictimHp() / PlayChainHit() IL：
        /// 主攻未直接击杀（preHp + IncHp > 0），随后联携追击造成有效伤害（ChainAttackDamage < 0）
        /// 且总伤害致死（preHp + IncHp + ChainAttackDamage <= 0）时判定为联携战斗击杀。
        /// </summary>
        public static bool IsBattleChainKill(int defenderPreHp, int defenderIncHp, int chainAttackDamage)
        {
            if (defenderPreHp <= 0 || chainAttackDamage >= 0)
                return false;

            long hpAfterMain = (long)defenderPreHp + (long)defenderIncHp;
            if (hpAfterMain <= 0L)
                return false;

            return (hpAfterMain + (long)chainAttackDamage) <= 0L;
        }

        public void Reset()
        {
            _lastConsumedBattleId = 0;
            _lastConsumedAttackerId = 0;
            _lastConsumedDefenderId = 0;
            _suppressWholeBattleId = false;
        }

        /// <summary>
        /// 断线重连 SyncRoomS2C 到达时：若房间快照内的战斗已结束（isEnd=true），
        /// 标记该战斗回合已消费，抑制 DealReconnectCache 回放旧 BattleS2C(IsEnd=true) 误播。
        /// </summary>
        public void ObserveReconnectSync(
            long battleId,
            bool isEnd,
            long attackerPlayerId = 0,
            long defenderPlayerId = 0)
        {
            Reset();
            if (isEnd && battleId != 0)
            {
                _lastConsumedBattleId = battleId;
                _lastConsumedAttackerId = attackerPlayerId;
                _lastConsumedDefenderId = defenderPlayerId;
                _suppressWholeBattleId = attackerPlayerId == 0 && defenderPlayerId == 0;
            }
        }

        public bool TryEvaluateResolution(
            BattleResolutionSnapshot snap,
            bool isAttackerSelf,
            int primaryAttackerHeroId,
            bool isDefenderSelf,
            int primaryDefenderHeroId,
            bool isChainAttackerSelf,
            int primaryChainAttackerHeroId,
            out CutInTriggerEvent trigger)
        {
            trigger = default;

            if (!snap.IsEnd)
                return false;

            if (IsAlreadyConsumed(snap.BattleId, snap.AttackerPlayerId, snap.DefenderPlayerId))
                return false;

            // 分支 1：本机为防御方 -> 普通闪避 / 闪避反击
            if (isDefenderSelf)
            {
                if (!snap.DefenderDodge)
                    return false;

                int resolvedHeroId = primaryDefenderHeroId > 0
                    ? primaryDefenderHeroId
                    : snap.DefenderHeroId;

                CutInCharacter character = ResolveCharacter(resolvedHeroId);
                if (character == CutInCharacter.None)
                    return false;

                if (!IsDefendDiceSuccess(snap.AttackerPoint, snap.DirectorDefendDiceResult))
                    return false;

                CutInTriggerKind kind = snap.DirectorCounterAttack
                    ? CutInTriggerKind.DodgeCounter
                    : CutInTriggerKind.Dodge;

                MarkConsumed(snap.BattleId, snap.AttackerPlayerId, snap.DefenderPlayerId);

                trigger = new CutInTriggerEvent(
                    character,
                    kind,
                    ResolvePoseVariant(kind),
                    snap.BattleId,
                    snap.AttackerPoint,
                    snap.DirectorDefendDiceResult,
                    snap.DefenderPreHp,
                    snap.DefenderIncHp);
                return true;
            }

            // 分支 2：本机为主攻击方（且非自伤）-> 直接战斗击杀
            if (isAttackerSelf
                && snap.AttackerPlayerId != 0
                && snap.AttackerPlayerId != snap.DefenderPlayerId
                && IsBattleKill(snap.DefenderPreHp, snap.DefenderIncHp))
            {
                int resolvedHeroId = primaryAttackerHeroId > 0
                    ? primaryAttackerHeroId
                    : snap.AttackerHeroId;

                CutInCharacter character = ResolveCharacter(resolvedHeroId);
                if (character == CutInCharacter.None)
                    return false;

                MarkConsumed(snap.BattleId, snap.AttackerPlayerId, snap.DefenderPlayerId);

                trigger = new CutInTriggerEvent(
                    character,
                    CutInTriggerKind.Kill,
                    ResolvePoseVariant(CutInTriggerKind.Kill),
                    snap.BattleId,
                    snap.AttackerPoint,
                    0,
                    snap.DefenderPreHp,
                    snap.DefenderIncHp);
                return true;
            }

            // 分支 3：主攻未击杀且本机为联携追击方（ChainAttacker，且非自伤）-> 联携战斗击杀
            if (isChainAttackerSelf
                && snap.ChainAttackerPlayerId != 0
                && snap.ChainAttackerPlayerId != snap.DefenderPlayerId
                && IsBattleChainKill(snap.DefenderPreHp, snap.DefenderIncHp, snap.ChainAttackDamage))
            {
                CutInCharacter character = ResolveCharacter(primaryChainAttackerHeroId);
                if (character == CutInCharacter.None)
                    return false;

                MarkConsumed(snap.BattleId, snap.AttackerPlayerId, snap.DefenderPlayerId);

                long totalDmg = (long)snap.DefenderIncHp + (long)snap.ChainAttackDamage;
                int clampedDmg = totalDmg < int.MinValue ? int.MinValue : (int)totalDmg;
                trigger = new CutInTriggerEvent(
                    character,
                    CutInTriggerKind.Kill,
                    ResolvePoseVariant(CutInTriggerKind.Kill),
                    snap.BattleId,
                    snap.AttackerPoint,
                    0,
                    snap.DefenderPreHp,
                    clampedDmg);
                return true;
            }

            return false;
        }

        private bool IsAlreadyConsumed(long battleId, long attackerId, long defenderId)
        {
            if (battleId == 0 || battleId != _lastConsumedBattleId)
                return false;
            if (_suppressWholeBattleId)
                return true;
            return attackerId == _lastConsumedAttackerId && defenderId == _lastConsumedDefenderId;
        }

        private void MarkConsumed(long battleId, long attackerId, long defenderId)
        {
            if (battleId != 0)
            {
                _lastConsumedBattleId = battleId;
                _lastConsumedAttackerId = attackerId;
                _lastConsumedDefenderId = defenderId;
                _suppressWholeBattleId = false;
            }
        }
    }
}
