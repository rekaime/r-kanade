using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Scene;
using Core.Unit;
using FairyGUI;
using GameLogic;
using Google.Protobuf.Collections;
using party.model;
using Tools;
using UI;

namespace DyingMessageMod
{
    /// <summary>
    /// 本帧采集结果：包含纯逻辑快照以及供 Presenter 使用的实时 UI/角色引用。
    /// </summary>
    internal sealed class LiveMatchRiskFrame
    {
        public bool InEligibleMatch;
        public MatchRiskSnapshot Snapshot;
        public HandCardPanel HandCardPanel;
        public List<UIHandCard_Button_Card> CardButtons;
        public UIHandCard_Com_Skill SkillCom;
        public List<UILandEvent_Button_Card> EventChoiceButtons;
        public UIBattleInfoPanel BattleInfoUi;
        public Dictionary<int, Buff> LiveSelfBuffsById;
        public Dictionary<long, Character> TeammateCharacters;
        public Dictionary<int, UnitLand> TrapLandUnits;
    }

    /// <summary>
    /// 宿主只读状态采集器：严格按白名单作用域隔离（仅局内战斗、非观战、非回放、非新手教程、本机存活），
    /// 读取 RoomTerms、BuffContainer（含隐藏 Buff）、筹码、手牌与队友列表。
    /// </summary>
    internal static class MatchRiskSnapshotReader
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly FieldInfo FieldHandCardItemList =
            typeof(HandCardPanel).GetField("cardItemList", PrivateInstance);

        private static readonly FieldInfo FieldCardEnableUse =
            typeof(UIHandCard_Button_Card).GetField("_EnableUse", PrivateInstance);

        private static readonly FieldInfo FieldBattleCurPlayerId =
            typeof(BattleLogic).GetField("CurPlayerId", PrivateInstance);

        private static readonly FieldInfo FieldSummonLandDict =
            typeof(SummonLogic).GetField("_landSummonDict", PrivateInstance);

        private static readonly FieldInfo FieldCachedLandEventWindow =
            typeof(UIManager).GetField("_cachedLandEventWindow", PrivateInstance);

        private static readonly FieldInfo FieldLandEventConfigures =
            typeof(LandEventWindow).GetField("_eventInfoConfigures", PrivateInstance);

        public static LiveMatchRiskFrame TryCapture()
        {
            LiveMatchRiskFrame frame = new LiveMatchRiskFrame();

            if (!IsInBattleSceneSafe())
                return frame;

            if (!TryGetGameLogicManagerSafe(out GameLogicManager glm) || glm == null)
                return frame;

            // 白名单隔离：排除观战、回放与新手教程（吉星小镇为 SceneType.SinglePlayer，已在 Battle 场景门控中隔离；保留人机训练/战役模式）
            if (glm.watch != null && glm.watch.PlayerIsWatcher())
                return frame;

            if (glm.replay != null && glm.replay.Session != null && glm.replay.Session.IsReplay)
                return frame;

            RoomInfo roomInfo = glm.room != null ? glm.room.curRoomInfo : null;
            if (roomInfo == null || !IsEligibleMapMode((MapModeType)roomInfo.MapType))
                return frame;

            BattleLogic battle = glm.battle;
            if (battle == null)
                return frame;

            BattlePlayerData selfData = battle.GetSelfPlayerData();
            if (selfData == null || selfData.player == null || selfData.Property == null)
                return frame;

            BattleProperty prop = selfData.Property;
            int selfHp = prop.HP != null ? prop.HP.Value : 0;
            if (selfHp <= 0)
                return frame;

            long selfId = selfData.player.Id;
            long selfTeamId = selfData.player.TeamId;
            Hero selfHero = selfData.player.Hero;
            int selfHeroId = selfHero != null ? selfHero.HeroId : 0;
            int resolvedMaxHp = prop.maxHP > 0 ? prop.maxHP : (selfHero != null ? selfHero.MaxHp : 0);
            long rawCurPlayerId = ReadRawCurPlayerId(battle);
            ActionLogic actionLogic = glm.action;
            bool isMyTurn = rawCurPlayerId > 0
                ? (rawCurPlayerId == selfId)
                : (actionLogic != null && actionLogic.playerAction != PlayerActionEnum.NONE);

            MatchRiskSnapshot snap = new MatchRiskSnapshot
            {
                SelfPlayerId = selfId,
                SelfHeroId = selfHeroId,
                SelfHp = selfHp,
                SelfMaxHp = resolvedMaxHp,
                SelfIsLockHp = prop.LockHP != null && prop.LockHP.property != null && prop.LockHP.property.Value > 0,
                SelfMarkCount = prop.MarkCount != null && prop.MarkCount.property != null ? prop.MarkCount.property.Value : 0,
                SelfEnergyNum = prop.EnergyNum != null && prop.EnergyNum.property != null ? prop.EnergyNum.property.Value : 0,
                SelfActiveSkillId = selfData.player.GetBattleActiveSkillId(),
                IsMyTurn = isMyTurn,
                IsPveMatch = roomInfo.IsPVE(),
            };

            // 1) 当前局生效的畸变组件（RoomTerms）
            RepeatedField<int> terms = roomInfo.RoomTerms;
            if (terms != null)
            {
                for (int i = 0; i < terms.Count; i++)
                {
                    snap.ActiveMutatorIds.Add(terms[i]);
                }
            }

            // 2) 本机筹码
            List<int> relics = selfData.GetRelicIds();
            if (relics != null)
            {
                for (int i = 0; i < relics.Count; i++)
                {
                    snap.SelfRelicIds.Add(relics[i]);
                }
            }

            // 3) 本机被动技能（含隐藏被动，如 11011 有好有坏）
            RepeatedField<int> passives = selfData.player.GetBattlePassiveSkillId();
            if (passives != null)
            {
                for (int i = 0; i < passives.Count; i++)
                {
                    snap.SelfPassiveSkillIds.Add(passives[i]);
                }
            }

            // 4) 本机全部 Buff（直接遍历 _buffDict，确保包含 IsShow=false 的隐藏 Buff，同时记录 KeepRound/UniqueId 及供独立危险栏复用的实时 Buff 对象）
            BuffContainer buffContainer = selfData.buffContainer;
            Dictionary<int, Buff> liveSelfBuffsById = null;
            if (buffContainer != null && buffContainer._buffDict != null)
            {
                foreach (KeyValuePair<long, Buff> kv in buffContainer._buffDict)
                {
                    Buff b = kv.Value;
                    if (b == null)
                        continue;
                    snap.SelfBuffs.Add(new BuffInstanceSnapshot(b.BuffId, b.Progress, b.DelayRound, b.KeepRound, b.UniqueId));

                    if (b.DelayRound <= 0)
                    {
                        TurnEndBuffHazardRule buffRule = LethalRuleRegistry.TryMatchTurnEndBuffRule(
                            b.BuffId,
                            LethalRuleRegistry.DefaultTurnEndBuffRules);
                        if (buffRule != null &&
                            LethalSimulationEngine.IsBuffOnTriggerTurn(b.Progress, b.KeepRound, buffRule.TriggerMode))
                        {
                            if (liveSelfBuffsById == null)
                                liveSelfBuffsById = new Dictionary<int, Buff>(4);

                            // 仅从已命中触发回合的实例中挑选展示代表，避免未触发的高层/长回合实例覆盖当前角标
                            if (!liveSelfBuffsById.TryGetValue(b.BuffId, out Buff prev) ||
                                ShouldPreferDisplayBuff(b, prev, buffRule.TriggerMode))
                            {
                                liveSelfBuffsById[b.BuffId] = b;
                            }
                        }
                    }
                }
            }

            // 5) 手牌、主动技能与 BattleInfoPanel UI 引用（PK 战斗中面板仅缩放到 (0,0) 而 visible 保持 true，须严格隔离）
            bool inFight = glm.fight != null && glm.fight.fightStatus;
            UIBattleInfoPanel battleInfoUi = null;
            if (!inFight && battle.battleInfo != null)
            {
                UIBattleInfoPanel biUi = battle.battleInfo.UIObject;
                if (biUi != null &&
                    !biUi.isDisposed &&
                    biUi.visible &&
                    biUi.onStage &&
                    biUi.scaleX > 0.01f &&
                    biUi.scaleY > 0.01f)
                {
                    battleInfoUi = biUi;
                }
            }
            HandCardPanel handPanel = battle.handCard;
            List<UIHandCard_Button_Card> cardButtons = null;
            UIHandCard_Com_Skill skillCom = null;

            if (!inFight && handPanel != null)
            {
                UIHandCardPanel ui = handPanel.UIObject;
                bool panelVisible = ui != null &&
                                    !ui.isDisposed &&
                                    ui.visible &&
                                    ui.onStage &&
                                    ui.scaleX > 0.01f &&
                                    ui.scaleY > 0.01f;
                if (panelVisible)
                {
                    skillCom = ui.com_Skill;
                    GComponent cardContainer = ui.container_Card;
                    cardButtons = ReadHandCardButtons(handPanel);
                    if (cardButtons != null)
                    {
                        for (int i = 0; i < cardButtons.Count; i++)
                        {
                            UIHandCard_Button_Card btn = cardButtons[i];
                            if (btn == null || btn.isDisposed || !btn.visible || !btn.onStage)
                                continue;
                            if (cardContainer != null && btn.parent != cardContainer)
                                continue;

                            HandCardData cardData = btn.CardData;
                            CardInfoConfigure cfg = btn._config;
                            if (cardData == null || cfg == null)
                                continue;

                            bool isEffect = cfg.CardType == CardType.Effect;
                            bool isUsable = ReadCardEnableUse(btn);
                            snap.HandCards.Add(new HandCardSnapshot(cardData.Guid, cfg.Id, isEffect, isUsable));
                        }
                    }

                    // 仅对规则表已登记自伤/随机事件的主动技能做零副作用门控；
                    // 宿主 ForbidOperate() 锁定拖牌/选怪窗口时将 container_Card.touchable 置为 false（不改 btn_Skill.touchable），需一并校验
                    if (LethalRuleRegistry.HasActiveSkillHazardRule(snap.SelfActiveSkillId))
                    {
                        bool inCardActionWindow = actionLogic != null &&
                                                  actionLogic.CardSN > 0 &&
                                                  actionLogic.playerAction == PlayerActionEnum.CARD;
                        bool cardOperateAllowed = cardContainer == null || cardContainer.touchable;
                        bool skillUiTouchable = skillCom != null &&
                                                !skillCom.isDisposed &&
                                                skillCom.visible &&
                                                skillCom.btn_Skill != null &&
                                                !skillCom.btn_Skill.isDisposed &&
                                                skillCom.btn_Skill.touchable &&
                                                !skillCom.btn_Skill.grayed;

                        snap.SelfActiveSkillUsable = inCardActionWindow &&
                                                     cardOperateAllowed &&
                                                     skillUiTouchable &&
                                                     IsUnityObjectAliveSafe(selfData.CharacterInst) &&
                                                     selfData.CharacterInst.activeSkillVail;
                    }
                }
            }

            // 6) 棋盘同队存活队友 + 橘雪莉/远野汉娜 4 格「挚友守护」实时判定 + 全局事件所需的全队承伤快照
            // PK 战斗期间（inFight == true）主相机禁用，棋盘队友/事件弹窗/陷阱格全部隔离，避免 3D 轮廓后台空跑或 2D 框穿透 PK 界面
            Dictionary<long, Character> teammateChars = null;
            List<UILandEvent_Button_Card> eventChoiceButtons = null;
            int boardMaxAliveHeroHp = selfHp;
            bool sherryGuardActive = HasActiveBuffInSnapshot(snap.SelfBuffs, LethalRuleRegistry.BuffBestFriendGuardId);

            if (!inFight)
            {
                teammateChars = new Dictionary<long, Character>();
                int selfNodeId = ResolvePlayerNodeId(selfData);
                eventChoiceButtons = TryCaptureEventChoicePopup(snap.EventChoiceCandidateIds);

                bool needTeamCombatSnapshots =
                    (snap.SelfActiveSkillUsable && LethalRuleRegistry.IsRandomEventActiveSkill(snap.SelfActiveSkillId)) ||
                    snap.EventChoiceCandidateIds.Count > 0;

                List<BattlePlayerData> aliveAllyDatas = needTeamCombatSnapshots ? new List<BattlePlayerData>(4) : null;
                if (aliveAllyDatas != null)
                {
                    aliveAllyDatas.Add(selfData);
                }

                List<BattlePlayerData> allPlayers = battle.PlayerDatas;
                if (allPlayers != null)
                {
                    for (int i = 0; i < allPlayers.Count; i++)
                    {
                        BattlePlayerData pd = allPlayers[i];
                        if (pd == null || pd.player == null || pd.player.Id == selfId)
                            continue;
                        if (pd.characterType != CharacterType.Hero)
                            continue;

                        int unitHp = pd.Property != null && pd.Property.HP != null ? pd.Property.HP.Value : 0;
                        bool isAlive = unitHp > 0;
                        if (isAlive && unitHp > boardMaxAliveHeroHp)
                        {
                            boardMaxAliveHeroHp = unitHp;
                        }

                        // 对齐宿主 Skill.IsVailEnemy / Card.GetTargetPlayers 真源：双方 Hero 非空且 TeamId 相等即同队（兼容 TeamId == 0 阵营）
                        if (selfHero == null || pd.player.Hero == null || pd.player.TeamId != selfTeamId)
                            continue;

                        int mateHeroId = pd.player.Hero.HeroId;

                        snap.Teammates.Add(new TeammateUnitSnapshot(pd.player.Id, mateHeroId, isAlive));
                        if (isAlive && IsUnityObjectAliveSafe(pd.CharacterInst))
                        {
                            teammateChars[pd.player.Id] = pd.CharacterInst;
                        }
                        if (isAlive && aliveAllyDatas != null)
                        {
                            aliveAllyDatas.Add(pd);
                        }

                        if (!sherryGuardActive &&
                            isAlive &&
                            selfHeroId == LethalRuleRegistry.HeroHannaId &&
                            mateHeroId == LethalRuleRegistry.HeroSherryId &&
                            HasSherryBestFriendGuard(pd))
                        {
                            int mateNodeId = ResolvePlayerNodeId(pd);
                            if (IsWithinBoardSteps(selfNodeId, mateNodeId, LethalRuleRegistry.SherryHannaGuardRange))
                            {
                                sherryGuardActive = true;
                            }
                        }
                    }
                }

                if (aliveAllyDatas != null)
                {
                    PopulateAllyCombatSnapshots(aliveAllyDatas, selfId, sherryGuardActive, snap.AllyUnits);
                }
            }

            snap.SherryHannaProtectionActive = sherryGuardActive;
            snap.BoardMaxAliveHeroHp = boardMaxAliveHeroHp;

            // 7) 棋盘动态地格陷阱/附着物采集（仅来自 SummonLogic._landSummonDict，严格排除地图原生 LandType 地块）
            Dictionary<int, UnitLand> trapLandUnits = null;
            if (!inFight)
            {
                trapLandUnits = CollectDynamicLandTraps(battle, selfId, selfHero != null, selfTeamId, snap.LandTraps);
            }

            frame.InEligibleMatch = true;
            frame.Snapshot = snap;
            frame.HandCardPanel = handPanel;
            frame.CardButtons = cardButtons;
            frame.SkillCom = skillCom;
            frame.EventChoiceButtons = eventChoiceButtons;
            frame.BattleInfoUi = battleInfoUi;
            frame.LiveSelfBuffsById = liveSelfBuffsById;
            frame.TeammateCharacters = teammateChars;
            frame.TrapLandUnits = trapLandUnits;
            return frame;
        }

        private static bool ShouldPreferDisplayBuff(Buff candidate, Buff current, BuffTriggerMode mode)
        {
            if (current == null)
                return true;

            if (mode == BuffTriggerMode.OnFinalKeepRound)
            {
                if (candidate.KeepRound > 0 && current.KeepRound > 0 && candidate.KeepRound != current.KeepRound)
                    return candidate.KeepRound < current.KeepRound;
                return candidate.Progress > current.Progress;
            }

            if (mode == BuffTriggerMode.OnFinalProgressStack)
            {
                if (candidate.Progress != current.Progress)
                    return candidate.Progress < current.Progress;
                if (candidate.KeepRound > 0 && current.KeepRound > 0 && candidate.KeepRound != current.KeepRound)
                    return candidate.KeepRound < current.KeepRound;
                return false;
            }

            if (candidate.Progress != current.Progress)
                return candidate.Progress > current.Progress;
            if (candidate.KeepRound > 0 && current.KeepRound > 0 && candidate.KeepRound != current.KeepRound)
                return candidate.KeepRound < current.KeepRound;
            return false;
        }

        private static List<UILandEvent_Button_Card> TryCaptureEventChoicePopup(List<int> outCandidateIds)
        {
            if (outCandidateIds == null || FieldCachedLandEventWindow == null || FieldLandEventConfigures == null)
                return null;

            if (!TryGetUIManagerSafe(out UIManager uiMgr) || uiMgr == null)
                return null;

            LandEventWindow win = FieldCachedLandEventWindow.GetValue(uiMgr) as LandEventWindow;
            if (win == null || win.isDisposed || !win.isShowing)
                return null;

            UILandEventWindow pane = win.contentPane as UILandEventWindow;
            if (pane == null || pane.isDisposed || !pane.visible || !pane.onStage)
                return null;

            // 白名单校验：宿主 LandEventWindow.ShowSkill10202 专属设置 eventUI.selectedIndex = 3（OnHide 复位为 0）
            if (pane.eventUI == null || pane.eventUI.selectedIndex != 3)
                return null;

            GList list = pane.list_Event;
            if (list == null || list.isDisposed || !list.visible || !list.onStage)
                return null;

            List<EventInfoConfigure> configs = FieldLandEventConfigures.GetValue(win) as List<EventInfoConfigure>;
            if (configs == null || configs.Count == 0)
                return null;

            int count = Math.Min(configs.Count, list.numChildren);
            if (count <= 0)
                return null;

            List<UILandEvent_Button_Card> buttons = new List<UILandEvent_Button_Card>(count);
            for (int i = 0; i < count; i++)
            {
                EventInfoConfigure cfg = configs[i];
                UILandEvent_Button_Card btn = list.GetChildAt(i) as UILandEvent_Button_Card;
                if (cfg == null || btn == null || btn.isDisposed || !btn.visible || !btn.onStage)
                {
                    outCandidateIds.Add(0);
                    buttons.Add(null);
                    continue;
                }

                outCandidateIds.Add(cfg.Id);
                buttons.Add(btn);
            }

            return buttons;
        }

        private static void PopulateAllyCombatSnapshots(
            List<BattlePlayerData> aliveAllies,
            long selfId,
            bool selfSherryGuardActive,
            List<AllyCombatSnapshot> outAllies)
        {
            if (aliveAllies == null || outAllies == null)
                return;

            for (int i = 0; i < aliveAllies.Count; i++)
            {
                BattlePlayerData pd = aliveAllies[i];
                if (pd == null || pd.player == null || pd.Property == null)
                    continue;

                BattleProperty p = pd.Property;
                int hp = p.HP != null ? p.HP.Value : 0;
                if (hp <= 0)
                    continue;

                Hero hero = pd.player.Hero;
                int heroId = hero != null ? hero.HeroId : 0;
                int maxHp = p.maxHP > 0 ? p.maxHP : (hero != null ? hero.MaxHp : 0);
                bool isSelf = pd.player.Id == selfId;

                AllyCombatSnapshot unit = new AllyCombatSnapshot
                {
                    PlayerId = pd.player.Id,
                    HeroId = heroId,
                    IsSelf = isSelf,
                    Hp = hp,
                    MaxHp = maxHp,
                    IsLockHp = p.LockHP != null && p.LockHP.property != null && p.LockHP.property.Value > 0,
                    MarkCount = p.MarkCount != null && p.MarkCount.property != null ? p.MarkCount.property.Value : 0,
                    EnergyNum = p.EnergyNum != null && p.EnergyNum.property != null ? p.EnergyNum.property.Value : 0,
                };

                List<int> relics = pd.GetRelicIds();
                if (relics != null)
                {
                    for (int r = 0; r < relics.Count; r++)
                        unit.RelicIds.Add(relics[r]);
                }

                RepeatedField<int> passives = pd.player.GetBattlePassiveSkillId();
                if (passives != null)
                {
                    for (int k = 0; k < passives.Count; k++)
                        unit.PassiveSkillIds.Add(passives[k]);
                }

                BuffContainer bc = pd.buffContainer;
                if (bc != null && bc._buffDict != null)
                {
                    foreach (KeyValuePair<long, Buff> kv in bc._buffDict)
                    {
                        Buff b = kv.Value;
                        if (b != null)
                            unit.Buffs.Add(new BuffInstanceSnapshot(b.BuffId, b.Progress, b.DelayRound));
                    }
                }

                bool guardActive = isSelf
                    ? selfSherryGuardActive
                    : HasActiveBuffInSnapshot(unit.Buffs, LethalRuleRegistry.BuffBestFriendGuardId);

                if (!guardActive && !isSelf && heroId == LethalRuleRegistry.HeroHannaId)
                {
                    int hannaNode = ResolvePlayerNodeId(pd);
                    for (int j = 0; j < aliveAllies.Count; j++)
                    {
                        BattlePlayerData other = aliveAllies[j];
                        if (other == null || other.player == null || other.player.Id == pd.player.Id)
                            continue;
                        int otherHeroId = other.player.Hero != null ? other.player.Hero.HeroId : 0;
                        if (otherHeroId == LethalRuleRegistry.HeroSherryId && HasSherryBestFriendGuard(other))
                        {
                            int sherryNode = ResolvePlayerNodeId(other);
                            if (IsWithinBoardSteps(hannaNode, sherryNode, LethalRuleRegistry.SherryHannaGuardRange))
                            {
                                guardActive = true;
                                break;
                            }
                        }
                    }
                }

                unit.SherryHannaProtectionActive = guardActive;
                outAllies.Add(unit);
            }
        }

        /// <summary>
        /// 对局模式显式白名单（宁漏不串）：排除 None、Novice、Pvenovice、HeroTrial 及未来未知教学/剧情模式。
        /// </summary>
        private static bool IsEligibleMapMode(MapModeType mode)
        {
            switch (mode)
            {
                case MapModeType.Standard:
                case MapModeType.Ultra:
                case MapModeType.Pve:
                case MapModeType.CampaignPvp:
                case MapModeType.CampaignPve:
                case MapModeType.AsymmetricalBattle:
                case MapModeType.PracticePvp:
                case MapModeType.PracticePve:
                case MapModeType.LuckyStarBattle:
                case MapModeType.MutatorPve:
                    return true;
                default:
                    return false;
            }
        }

        private static Dictionary<int, UnitLand> CollectDynamicLandTraps(
            BattleLogic battle,
            long selfId,
            bool selfHasHero,
            long selfTeamId,
            List<LandTrapInstanceSnapshot> outTraps)
        {
            if (battle == null || battle.summon == null || FieldSummonLandDict == null || outTraps == null)
                return null;

            Dictionary<long, LandBuffData> landSummonDict =
                FieldSummonLandDict.GetValue(battle.summon) as Dictionary<long, LandBuffData>;
            if (landSummonDict == null || landSummonDict.Count == 0)
                return null;

            if (!TryGetLandManagerSafe(out LandManager landMgr) || landMgr == null)
                return null;

            Dictionary<int, UnitLand> landUnits = null;
            foreach (KeyValuePair<long, LandBuffData> kv in landSummonDict)
            {
                LandBuffData lbd = kv.Value;
                if (lbd == null || lbd.buffData == null || lbd.LandId < 0)
                    continue;

                Buff b = lbd.buffData;
                int buffId = b.BuffId;
                int summonId = (b.Source != null && (int)b.Source.S == 4) ? b.Source.Id : 0;

                // 一次性陷阱触发后宿主 HideSummon()->CloseSummon() 会将 Summon 置空但暂留于 _landSummonDict；
                // CreateSummon->AddSummon 在 await 前即同步写入 Summon，故 FinishSummon && Summon==null 唯一标识已销毁的陷阱
                if (summonId > 0 && lbd.FinishSummon && lbd.Summon == null)
                    continue;

                // 仅采集表 A-地格已登记的动态陷阱（自然排除路障、金币、增益、魔渊减速区及一切原生 LandType 地块）
                if (LethalRuleRegistry.TryMatchLandHazardRule(summonId, buffId, LethalRuleRegistry.DefaultLandHazardRules) == null)
                    continue;

                UnitLand unitLand = landMgr.GetLandById(lbd.LandId);
                if (!IsUnityObjectAliveSafe(unitLand) || unitLand.Disable)
                    continue;

                bool isEnemyOwned = IsLandBuffEnemyOwned(lbd, selfId, selfHasHero, selfTeamId);
                outTraps.Add(new LandTrapInstanceSnapshot(
                    uniqueId: lbd.UniqueId,
                    landId: lbd.LandId,
                    summonId: summonId,
                    buffId: buffId,
                    delayRound: b.DelayRound,
                    isEnemyOwned: isEnemyOwned));

                if (landUnits == null)
                    landUnits = new Dictionary<int, UnitLand>();
                landUnits[lbd.LandId] = unitLand;
            }

            return landUnits;
        }

        private static bool IsLandBuffEnemyOwned(LandBuffData lbd, long selfId, bool selfHasHero, long selfTeamId)
        {
            if (lbd == null)
                return false;

            BattlePlayerData owner = lbd.TryGetBuffOwner();
            if (owner == null || owner.player == null)
                return false;

            long ownerId = owner.player.Id;
            if (ownerId == selfId)
                return false;

            if (selfHasHero && owner.player.Hero != null && owner.player.TeamId == selfTeamId)
                return false;

            return true;
        }

        private static List<UIHandCard_Button_Card> ReadHandCardButtons(HandCardPanel panel)
        {
            if (panel == null || FieldHandCardItemList == null)
                return null;
            return FieldHandCardItemList.GetValue(panel) as List<UIHandCard_Button_Card>;
        }

        private static bool ReadCardEnableUse(UIHandCard_Button_Card btn)
        {
            if (btn == null || btn.isDisposed || btn.IsRelease || !btn.draggable)
                return false;

            if (FieldCardEnableUse != null)
            {
                object val = FieldCardEnableUse.GetValue(btn);
                if (val is bool b)
                    return b;
            }
            return true;
        }

        private static bool HasActiveBuffInSnapshot(List<BuffInstanceSnapshot> buffs, int buffId)
        {
            for (int i = 0; i < buffs.Count; i++)
            {
                BuffInstanceSnapshot b = buffs[i];
                if (b != null && b.BuffId == buffId && b.DelayRound <= 0)
                    return true;
            }
            return false;
        }

        private static bool HasSherryBestFriendGuard(BattlePlayerData sherryData)
        {
            if (sherryData == null || sherryData.player == null)
                return false;

            RepeatedField<int> passives = sherryData.player.GetBattlePassiveSkillId();
            if (passives != null)
            {
                for (int i = 0; i < passives.Count; i++)
                {
                    if (passives[i] == LethalRuleRegistry.SkillBestFriendGuardId)
                        return true;
                }
            }

            if (sherryData.buffContainer != null && sherryData.buffContainer.Contain(LethalRuleRegistry.BuffBestFriendGuardId))
                return true;

            return false;
        }

        private static int ResolvePlayerNodeId(BattlePlayerData pd)
        {
            if (pd == null)
                return -1;
            if (IsUnityObjectAliveSafe(pd.CharacterInst))
            {
                UnitLand stand = ReadStandLandSafe(pd.CharacterInst);
                if (IsUnityObjectAliveSafe(stand))
                    return stand.Id;
            }
            return pd.player != null ? pd.player.NodeId : -1;
        }

        private static long ReadRawCurPlayerId(BattleLogic battle)
        {
            if (battle == null || FieldBattleCurPlayerId == null)
                return 0L;
            object val = FieldBattleCurPlayerId.GetValue(battle);
            return val is long id ? id : 0L;
        }

        private static bool IsWithinBoardSteps(int startNodeId, int targetNodeId, int maxSteps)
        {
            if (startNodeId < 0 || targetNodeId < 0 || maxSteps < 0)
                return false;
            if (startNodeId == targetNodeId)
                return true;

            if (!TryGetLandManagerSafe(out LandManager landMgr) || landMgr == null)
                return false;

            if (!IsUnityObjectAliveSafe(landMgr.GetLandById(startNodeId)))
                return false;

            HashSet<int> visited = new HashSet<int> { startNodeId };
            Queue<KeyValuePair<int, int>> queue = new Queue<KeyValuePair<int, int>>();
            queue.Enqueue(new KeyValuePair<int, int>(startNodeId, 0));

            while (queue.Count > 0)
            {
                KeyValuePair<int, int> cur = queue.Dequeue();
                if (cur.Value >= maxSteps)
                    continue;

                UnitLand curLand = landMgr.GetLandById(cur.Key);
                if (!IsUnityObjectAliveSafe(curLand))
                    continue;

                List<int> neighbors = curLand.AdjacencyLandIds;
                if (neighbors == null)
                    continue;

                for (int i = 0; i < neighbors.Count; i++)
                {
                    int next = neighbors[i];
                    if (next == targetNodeId)
                        return true;
                    if (visited.Add(next))
                    {
                        queue.Enqueue(new KeyValuePair<int, int>(next, cur.Value + 1));
                    }
                }
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool IsInBattleSceneSafe()
        {
            if (!SimpleSingletonProvider<Core.Scene.SceneManager>.hasInstance)
                return false;

            Core.Scene.SceneManager sm = SimpleSingletonProvider<Core.Scene.SceneManager>.inst;
            return sm != null && sm.currentType != null && sm.currentType.Value == SceneType.Battle;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryGetGameLogicManagerSafe(out GameLogicManager glm)
        {
            glm = null;
            if (!SimpleSingletonProvider<GameLogicManager>.hasInstance)
                return false;
            glm = SimpleSingletonProvider<GameLogicManager>.inst;
            return glm != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryGetUIManagerSafe(out UIManager uiMgr)
        {
            uiMgr = null;
            if (!SimpleSingletonProvider<UIManager>.hasInstance)
                return false;
            uiMgr = SimpleSingletonProvider<UIManager>.inst;
            return uiMgr != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryGetLandManagerSafe(out LandManager lm)
        {
            lm = null;
            if (!SimpleSingletonProvider<LandManager>.hasInstance)
                return false;
            lm = SimpleSingletonProvider<LandManager>.inst;
            return lm != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static UnitLand ReadStandLandSafe(Character ch)
        {
            return ch != null ? ch.standLand : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsUnityObjectAliveSafe(UnityEngine.Object obj)
        {
            return obj != null;
        }
    }
}
