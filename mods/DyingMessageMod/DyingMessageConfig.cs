using CesiumLoader.SDK.Configuration;

namespace DyingMessageMod
{
    /// <summary>
    /// 死亡讯息配置模型（仅保存用户偏好，不混入任何对局运行态）。
    /// </summary>
    internal sealed class DyingMessageConfig
    {
        public bool Enabled { get; private set; } = true;
        public bool EnableCardRed { get; private set; } = true;
        public bool EnableTeammateRed { get; private set; } = true;
        public bool EnableSkillRed { get; private set; } = true;
        public bool EnableTrapLandRed { get; private set; } = true;
        public bool TeammateRedOnlyOnMyTurn { get; private set; } = true;
        public bool TrapLandRedOnlyOnMyTurn { get; private set; } = true;
        public bool HandCardOnlyWhenUsable { get; private set; } = true;

        [ModConfigDefaults]
        public static void PopulateDefaults(ModConfig config)
        {
            if (config == null)
                return;

            config.SetDefault(
                "enabled",
                true,
                ConfigDoc.Of("启用死亡讯息总开关（关闭后即时清除全部泛红并停用局内监测）"));

            config.SetDefault(
                "enableCardRed",
                true,
                ConfigDoc.Of("致死手牌泛红：打出效果牌或自伤手牌将导致自身阵亡时，对应手牌泛红"));

            config.SetDefault(
                "enableTeammateRed",
                true,
                ConfigDoc.Of("致死队友泛红：存在经过队友扣血等效果且经过队友将导致自身阵亡时，棋盘存活队友泛红"));

            config.SetDefault(
                "enableSkillRed",
                true,
                ConfigDoc.Of("致死主动技能泛红：释放自身主动技能将导致自身阵亡时，技能按钮泛红"));

            config.SetDefault(
                "enableTrapLandRed",
                true,
                ConfigDoc.Of("致死陷阱地块泛红：棋盘上存在谜之物体、爆破专家、雷云、毒雾、敌方影子等动态陷阱且停留将致死时，为对应地块包红圈与半透明红罩（不含天降横祸等原生地块）"));

            config.SetDefault(
                "teammateRedOnlyOnMyTurn",
                true,
                ConfigDoc.Of("队友泛红仅在本机行动回合显示（关闭后只要本机存活且经过队友致死即持续泛红）"));

            config.SetDefault(
                "trapLandRedOnlyOnMyTurn",
                true,
                ConfigDoc.Of("陷阱地块泛红仅在本机行动回合显示（关闭后只要本机存活且停留该陷阱格致死即全对局持续高亮）"));

            config.SetDefault(
                "handCardOnlyWhenUsable",
                true,
                ConfigDoc.Of("手牌泛红仅在手牌当前可使用时显示（关闭后非出牌窗口也持续标红高危手牌）"));
        }

        public void LoadFrom(ModConfig config)
        {
            if (config == null)
                return;

            Enabled = config.GetBool("enabled", true);
            EnableCardRed = config.GetBool("enableCardRed", true);
            EnableTeammateRed = config.GetBool("enableTeammateRed", true);
            EnableSkillRed = config.GetBool("enableSkillRed", true);
            EnableTrapLandRed = config.GetBool("enableTrapLandRed", true);
            TeammateRedOnlyOnMyTurn = config.GetBool("teammateRedOnlyOnMyTurn", true);
            TrapLandRedOnlyOnMyTurn = config.GetBool("trapLandRedOnlyOnMyTurn", true);
            HandCardOnlyWhenUsable = config.GetBool("handCardOnlyWhenUsable", true);
        }
    }
}
