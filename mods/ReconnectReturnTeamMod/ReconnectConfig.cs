using CesiumLoader.SDK.Configuration;

namespace ReconnectReturnTeamMod
{
    /// <summary>
    /// 控制闪退重连打完对局后自动回队/回房的开关。
    /// 保存于 <c>mods/ReconnectReturnTeamMod/config.json</c>，支持热重载。
    /// </summary>
    public sealed class ReconnectConfig
    {
        public bool Enabled = true;
        public bool ReturnMatchTeam = true;
        public bool RejoinMatchTeamIfRemoved = true;
        public bool ReturnCustomRoom = true;

        [ModConfigDefaults]
        public static void PopulateDefaults(ModConfig cfg)
        {
            if (cfg == null) return;

            cfg.SetDefault("enabled", true, ConfigDoc.Of(
                "启用模组",
                en: "Enable mod"));

            cfg.SetDefault("returnMatchTeam", true, ConfigDoc.Of(
                "【匹配】重连打完后自动回队",
                en: "[Match] Auto return to team after reconnect"));

            cfg.SetDefault("rejoinMatchTeamIfRemoved", true, ConfigDoc.Of(
                "【匹配】已被移出时尝试凭队号重进",
                en: "[Match] Try rejoining team if removed"));

            cfg.SetDefault("returnCustomRoom", true, ConfigDoc.Of(
                "【自定义】重连打完后自动回房",
                en: "[Custom] Auto return to room after reconnect"));
        }

        public void LoadFrom(ModConfig cfg)
        {
            if (cfg == null) return;

            Enabled = cfg.GetBool("enabled", true);
            ReturnMatchTeam = cfg.GetBool("returnMatchTeam", true);
            RejoinMatchTeamIfRemoved = cfg.GetBool("rejoinMatchTeamIfRemoved", true);
            ReturnCustomRoom = cfg.GetBool("returnCustomRoom", true);
        }
    }
}
