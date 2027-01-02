using CesiumLoader.SDK.Configuration;

namespace DyingMessageMod
{
    /// <summary>
    /// 死亡讯息配置模型（仅保存用户偏好，不混入任何对局运行态）。
    /// </summary>
    internal sealed class DyingMessageConfig
    {
        public bool Enabled { get; private set; } = true;
        public bool EnableLethalAlert { get; private set; } = true;
        public bool EnableDamageWarning { get; private set; } = true;
        public bool EnableCardAlert { get; private set; } = true;
        public bool EnableTeammateAlert { get; private set; } = true;
        public bool EnableSkillAlert { get; private set; } = true;
        public bool EnableTrapLandAlert { get; private set; } = true;
        public bool EnableBuffAlert { get; private set; } = true;

        [ModConfigDefaults]
        public static void PopulateDefaults(ModConfig config)
        {
            if (config == null)
                return;

            config.SetDefault(
                "enabled",
                true,
                ConfigDoc.Of("这是一个总开关"));

            config.SetDefault(
                "enableLethalAlert",
                true,
                ConfigDoc.Of("启用死亡讯息（致死的那种、红色的）"));

            config.SetDefault(
                "enableDamageWarning",
                true,
                ConfigDoc.Of("启用扣血预警（不太致死的那种、橙色的）"));

            config.SetDefault(
                "enableCardAlert",
                true,
                ConfigDoc.Of("手牌"));

            config.SetDefault(
                "enableTeammateAlert",
                true,
                ConfigDoc.Of("友伤"));

            config.SetDefault(
                "enableSkillAlert",
                true,
                ConfigDoc.Of("主动技能"));

            config.SetDefault(
                "enableTrapLandAlert",
                true,
                ConfigDoc.Of("地块"));

            config.SetDefault(
                "enableBuffAlert",
                true,
                ConfigDoc.Of("状态"));
        }

        public void LoadFrom(ModConfig config)
        {
            if (config == null)
                return;

            Enabled = config.GetBool("enabled", true);
            EnableLethalAlert = config.GetBool("enableLethalAlert", true);
            EnableDamageWarning = config.GetBool("enableDamageWarning", true);
            EnableCardAlert = config.GetBool("enableCardAlert", true);
            EnableTeammateAlert = config.GetBool("enableTeammateAlert", true);
            EnableSkillAlert = config.GetBool("enableSkillAlert", true);
            EnableTrapLandAlert = config.GetBool("enableTrapLandAlert", true);
            EnableBuffAlert = config.GetBool("enableBuffAlert", true);
        }
    }
}
