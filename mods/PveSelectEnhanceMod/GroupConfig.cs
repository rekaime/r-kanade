using System;
using System.Globalization;
using CesiumLoader.SDK.Configuration;

namespace PveSelectEnhanceMod
{
    public sealed class GroupConfig
    {
        public const bool DefaultEnableMonsterGrouping = false;
        public const int DefaultMonsterCountThreshold = 5;
        public const string DefaultCategoryNameColorHex = "";
        public const string DefaultCategoryStrokeColorHex = "#BE185D";
        public const bool DefaultBoardSelectOnlyWhenHidden = false;

        public bool Enabled { get; private set; } = true;
        public bool EnableBoardClickSelect { get; private set; } = true;
        public bool BoardSelectOnlyWhenHidden { get; private set; } = DefaultBoardSelectOnlyWhenHidden;
        public bool EnableMonsterTileOrder { get; private set; } = true;
        public bool EnableMonsterGrouping { get; private set; } = DefaultEnableMonsterGrouping;
        public int MonsterCountThreshold { get; private set; } = DefaultMonsterCountThreshold;
        public string CategoryNameColorHex { get; private set; } = DefaultCategoryNameColorHex;
        public string CategoryNameStrokeColorHex { get; private set; } = DefaultCategoryStrokeColorHex;

        /// <summary>
        /// 代码内静默保底最小值为 1，避免误配 0 或负数导致语义异常。
        /// </summary>
        public int EffectiveThreshold => MonsterCountThreshold < 1 ? 1 : MonsterCountThreshold;

        /// <summary>
        /// 仅当配置中填写了有效 hex6 时才覆盖字体颜色；留空或无效时沿用游戏原版默认值。
        /// </summary>
        public bool HasCustomNameColor { get; private set; }
        public string EffectiveNameColorHex { get; private set; } = string.Empty;
        public byte NameColorR { get; private set; }
        public byte NameColorG { get; private set; }
        public byte NameColorB { get; private set; }

        /// <summary>
        /// 仅当配置中填写了有效 hex6 时才覆盖外轮廓（描边）颜色；留空或无效时沿用游戏原版默认值。
        /// </summary>
        public bool HasCustomStrokeColor { get; private set; }
        public string EffectiveStrokeColorHex { get; private set; } = string.Empty;
        public byte StrokeColorR { get; private set; }
        public byte StrokeColorG { get; private set; }
        public byte StrokeColorB { get; private set; }

        [ModConfigDefaults]
        public static void PopulateDefaults(ModConfig cfg)
        {
            if (cfg == null) return;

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

            cfg.SetDefault("enableMonsterGrouping", DefaultEnableMonsterGrouping, ConfigDoc.Of(
                "【怪物折叠】启用怪物列表按种类折叠（二级选框的返回在左上角）",
                zhHant: "【怪物摺疊】啟用怪物列表按種類摺疊（二級選框的返回在左上角）",
                en: "[Monster Grouping] Group target list by monster species (back button at top-left)",
                ja: "【種類まとめ】モンスター選択リストを種類別に折りたたむ（戻るボタンは左上）"));

            cfg.SetDefault("monsterCountThreshold", DefaultMonsterCountThreshold, ConfigDoc.Of(
                "【怪物折叠】全场至少存在多少只怪时触发折叠（最小值 1）",
                zhHant: "【怪物摺疊】全場至少存在多少隻怪時觸發摺疊（最小值 1）",
                en: "[Monster Grouping] Minimum monster count to trigger grouping (min 1)",
                ja: "【種類まとめ】折りたたみを発動する最小モンスター数（最小値 1）"));

            cfg.SetDefault("categoryNameStrokeColorHex", DefaultCategoryStrokeColorHex, ConfigDoc.Of(
                "【怪物折叠】自定义名称描边颜色",
                zhHant: "【怪物摺疊】自訂名稱描邊顏色",
                en: "[Monster Grouping] Custom category title outline color (#RRGGBB, empty keeps default)",
                ja: "【種類まとめ】カテゴリ名の縁取り色（#RRGGBB、空欄でデフォルト）"));

            cfg.SetDefault("categoryNameColorHex", DefaultCategoryNameColorHex, ConfigDoc.Of(
                "【怪物折叠】自定义名称颜色",
                zhHant: "【怪物摺疊】自訂名稱顏色",
                en: "[Monster Grouping] Custom category title text color (#RRGGBB, empty keeps default)",
                ja: "【種類まとめ】カテゴリ名の文字色（#RRGGBB、空欄でデフォルト）"));
        }

        public void LoadFrom(ModConfig cfg)
        {
            if (cfg == null) return;

            Enabled = cfg.GetBool("enabled", true);
            EnableBoardClickSelect = cfg.GetBool("enableBoardClickSelect", true);
            BoardSelectOnlyWhenHidden = cfg.GetBool("boardSelectOnlyWhenHidden", DefaultBoardSelectOnlyWhenHidden);
            EnableMonsterTileOrder = cfg.GetBool("enableMonsterTileOrder", true);
            EnableMonsterGrouping = cfg.GetBool("enableMonsterGrouping", DefaultEnableMonsterGrouping);
            MonsterCountThreshold = cfg.GetInt("monsterCountThreshold", DefaultMonsterCountThreshold);
            CategoryNameColorHex = cfg.GetString("categoryNameColorHex", DefaultCategoryNameColorHex) ?? string.Empty;
            CategoryNameStrokeColorHex = cfg.GetString("categoryNameStrokeColorHex", DefaultCategoryStrokeColorHex) ?? string.Empty;

            if (TryParseHex6(CategoryNameColorHex, out string normName, out byte nr, out byte ng, out byte nb))
            {
                HasCustomNameColor = true;
                EffectiveNameColorHex = normName;
                NameColorR = nr;
                NameColorG = ng;
                NameColorB = nb;
            }
            else
            {
                HasCustomNameColor = false;
                EffectiveNameColorHex = string.Empty;
                NameColorR = 0;
                NameColorG = 0;
                NameColorB = 0;
            }

            if (TryParseHex6(CategoryNameStrokeColorHex, out string normStroke, out byte sr, out byte sg, out byte sb))
            {
                HasCustomStrokeColor = true;
                EffectiveStrokeColorHex = normStroke;
                StrokeColorR = sr;
                StrokeColorG = sg;
                StrokeColorB = sb;
            }
            else
            {
                HasCustomStrokeColor = false;
                EffectiveStrokeColorHex = string.Empty;
                StrokeColorR = 0;
                StrokeColorG = 0;
                StrokeColorB = 0;
            }
        }

        public static bool TryParseHex6(string raw, out string normalizedHex, out byte r, out byte g, out byte b)
        {
            normalizedHex = string.Empty;
            r = 0;
            g = 0;
            b = 0;

            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string s = raw.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal))
                s = s.Substring(1);

            if (s.Length != 6)
                return false;

            if (!byte.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte pr) ||
                !byte.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte pg) ||
                !byte.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte pb))
            {
                return false;
            }

            normalizedHex = "#" + s.ToUpperInvariant();
            r = pr;
            g = pg;
            b = pb;
            return true;
        }
    }
}
