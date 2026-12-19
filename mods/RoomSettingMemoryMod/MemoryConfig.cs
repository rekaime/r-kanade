using CesiumLoader.SDK.Configuration;

namespace RoomSettingMemoryMod
{
    /// <summary>
    /// 控制在游戏开局时记录、并在下次进入同模式时自动载入的配置项。
    /// 保存于 <c>mods/RoomSettingMemoryMod/config.json</c>，支持热重载。
    /// </summary>
    public sealed class MemoryConfig
    {
        public bool Enabled = true;
        public bool RecordOnlyAsHost = false;

        // 自定义房间（按 MapModeType 独立记录与恢复）
        public bool RememberRoomDifficulty = true;
        public bool RememberRoomMap = false;
        public bool RememberRoomThinkTime = false;
        public bool RememberRoomGameSpeed = false;
        public bool RememberRoomUpgrade = false;
        public bool RememberRoomLabel = false;
        public bool RememberRoomPassword = false;

        // 匹配大厅（按 MapModeType 独立记录与恢复）
        public bool RememberMatchDifficulty = true;
        public bool RememberMatchMap = false;
        public bool RememberMatchGameMode = false;

        [ModConfigDefaults]
        public static void PopulateDefaults(ModConfig cfg)
        {
            if (cfg == null) return;

            cfg.SetDefault("enabled", true, ConfigDoc.Of(
                "启用模组",
                en: "Enable mod"));

            cfg.SetDefault("recordOnlyAsHost", false, ConfigDoc.Of(
                "仅房主开局时记录（关闭则跟房也会记）",
                en: "Record only when hosting (off: also record when joining)"));

            cfg.SetDefault("rememberRoomDifficulty", true, ConfigDoc.Of(
                "【自定义】难度",
                en: "[Custom] Difficulty"));

            cfg.SetDefault("rememberRoomMap", false, ConfigDoc.Of(
                "【自定义】地图",
                en: "[Custom] Map"));

            cfg.SetDefault("rememberRoomThinkTime", false, ConfigDoc.Of(
                "【自定义】思考时间",
                en: "[Custom] Think Time"));

            cfg.SetDefault("rememberRoomGameSpeed", false, ConfigDoc.Of(
                "【自定义】游戏速度",
                en: "[Custom] Game Speed"));

            cfg.SetDefault("rememberRoomUpgrade", false, ConfigDoc.Of(
                "【自定义】升级条件",
                en: "[Custom] Upgrade Condition"));

            cfg.SetDefault("rememberRoomLabel", false, ConfigDoc.Of(
                "【自定义】房间标签",
                en: "[Custom] Room Label"));

            cfg.SetDefault("rememberRoomPassword", false, ConfigDoc.Of(
                "【自定义】房间密码（关闭会清空已存密码）",
                en: "[Custom] Room Password (clears saved password when off)"));

            cfg.SetDefault("rememberMatchDifficulty", true, ConfigDoc.Of(
                "【匹配】PVE 难度",
                en: "[Match] PVE Difficulty"));

            cfg.SetDefault("rememberMatchMap", false, ConfigDoc.Of(
                "【匹配】地图",
                en: "[Match] Map"));

            cfg.SetDefault("rememberMatchGameMode", false, ConfigDoc.Of(
                "【匹配】PVP 模式",
                en: "[Match] PVP Mode"));
        }

        public void LoadFrom(ModConfig cfg)
        {
            if (cfg == null) return;

            Enabled = cfg.GetBool("enabled", true);
            RecordOnlyAsHost = cfg.GetBool("recordOnlyAsHost", false);
            RememberRoomDifficulty = cfg.GetBool("rememberRoomDifficulty", true);
            RememberRoomMap = cfg.GetBool("rememberRoomMap", false);
            RememberRoomThinkTime = cfg.GetBool("rememberRoomThinkTime", false);
            RememberRoomGameSpeed = cfg.GetBool("rememberRoomGameSpeed", false);
            RememberRoomUpgrade = cfg.GetBool("rememberRoomUpgrade", false);
            RememberRoomLabel = cfg.GetBool("rememberRoomLabel", false);
            RememberRoomPassword = cfg.GetBool("rememberRoomPassword", false);
            RememberMatchDifficulty = cfg.GetBool("rememberMatchDifficulty", true);
            RememberMatchMap = cfg.GetBool("rememberMatchMap", false);
            RememberMatchGameMode = cfg.GetBool("rememberMatchGameMode", false);
        }
    }
}
