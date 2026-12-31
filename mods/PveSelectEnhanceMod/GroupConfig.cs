using CesiumLoader.SDK.Configuration;

namespace PveSelectEnhanceMod
{
    public sealed class GroupConfig
    {
        public const bool DefaultBoardSelectOnlyWhenHidden = false;
        public const bool DefaultEnableMonsterFilter = true;

        public bool Enabled { get; private set; } = true;
        public bool EnableBoardClickSelect { get; private set; } = true;
        public bool BoardSelectOnlyWhenHidden { get; private set; } = DefaultBoardSelectOnlyWhenHidden;
        public bool EnableMonsterTileOrder { get; private set; } = true;
        public bool EnableMonsterFilter { get; private set; } = DefaultEnableMonsterFilter;

        [ModConfigDefaults]
        public static void PopulateDefaults(ModConfig cfg)
        {
            if (cfg == null) return;

            // 升级兼容：清理 v1.1.1 及更早版本的「怪物折叠」废弃配置键，避免工具箱配置页残留无效选项
            RemoveDeprecatedKey(cfg, "enableMonsterGrouping");
            RemoveDeprecatedKey(cfg, "monsterCountThreshold");
            RemoveDeprecatedKey(cfg, "categoryNameStrokeColorHex");
            RemoveDeprecatedKey(cfg, "categoryNameColorHex");

            cfg.SetDefault("enabled", true, ConfigDoc.Of(
                "启用模组",
                zhHant: "啟用模組",
                en: "Enable mod",
                ja: "MODを有効化"));

            cfg.SetDefault("enableBoardClickSelect", true, ConfigDoc.Of(
                "【怪物点选】触发怪物选择时，可以直接在地图上点选怪物",
                zhHant: "【怪物點選】觸發怪物選擇時，可以直接在地圖上點選怪物",
                en: "[Monster Click] Allow clicking monsters directly on the map during selection",
                ja: "【モンスター選択】モンスター選択中、マップ上のモンスターを直接クリックして選択"));

            cfg.SetDefault("boardSelectOnlyWhenHidden", DefaultBoardSelectOnlyWhenHidden, ConfigDoc.Of(
                "【怪物点选】仅在隐藏选怪列表时，启用点选",
                zhHant: "【怪物點選】僅在隱藏選怪列表時，啟用點選",
                en: "[Monster Click] Enable map clicking only while the target list is hidden",
                ja: "【モンスター選択】選択リストを非表示にしている時のみマップ直接選択を有効化"));

            cfg.SetDefault("enableMonsterTileOrder", true, ConfigDoc.Of(
                "【同格排序】PVE 中按挑战顺序从左到右排列同一格的怪物",
                zhHant: "【同格排序】PVE 中按挑戰順序從左到右排列同一格的怪物",
                en: "[Tile Order] Arrange stacked PVE monsters left-to-right in challenge order",
                ja: "【同マス整列】PVEで同じマスのモンスターを挑戦順に左から並べる"));

            cfg.SetDefault("enableMonsterFilter", DefaultEnableMonsterFilter, ConfigDoc.Of(
                "【种类筛选】怪物选框按行动顺序排列，并在上方展示怪物种类筛选条",
                zhHant: "【種類篩選】怪物選框按行動順序排列，並在上方展示怪物種類篩選條",
                en: "[Species Filter] Sort target list by action order and show a monster species filter bar above",
                ja: "【種類フィルター】選択リストを行動順に並べ替え、上部にモンスター種類フィルターバーを表示"));
        }

        public void LoadFrom(ModConfig cfg)
        {
            if (cfg == null) return;

            Enabled = cfg.GetBool("enabled", true);
            EnableBoardClickSelect = cfg.GetBool("enableBoardClickSelect", true);
            BoardSelectOnlyWhenHidden = cfg.GetBool("boardSelectOnlyWhenHidden", DefaultBoardSelectOnlyWhenHidden);
            EnableMonsterTileOrder = cfg.GetBool("enableMonsterTileOrder", true);
            EnableMonsterFilter = cfg.GetBool("enableMonsterFilter", DefaultEnableMonsterFilter);
        }

        private static void RemoveDeprecatedKey(ModConfig cfg, string key)
        {
            if (cfg.Has(key))
            {
                cfg.Remove(key);
            }
        }
    }
}
