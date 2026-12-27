using System;
using System.Globalization;
using CesiumLoader.SDK.Configuration;

namespace PveSelectEnhanceMod
{
    public sealed class GroupConfig
    {
        public const int DefaultMonsterCountThreshold = 5;
        public const string DefaultCategoryNameColorHex = "";
        public const string DefaultCategoryStrokeColorHex = "#BE185D";
        public const bool DefaultBoardSelectOnlyWhenHidden = false;

        public bool Enabled { get; private set; } = true;
        public bool EnableMonsterGrouping { get; private set; } = true;
        public int MonsterCountThreshold { get; private set; } = DefaultMonsterCountThreshold;
        public string CategoryNameColorHex { get; private set; } = DefaultCategoryNameColorHex;
        public string CategoryNameStrokeColorHex { get; private set; } = DefaultCategoryStrokeColorHex;
        public bool EnableBoardClickSelect { get; private set; } = true;
        public bool BoardSelectOnlyWhenHidden { get; private set; } = DefaultBoardSelectOnlyWhenHidden;
        public bool BoardSelectAutoShowWindow { get; private set; } = true;
        public bool EnableMonsterTileOrder { get; private set; } = true;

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
                en: "Enable mod"));

            cfg.SetDefault("enableMonsterGrouping", true, ConfigDoc.Of(
                "【怪物折叠】启用怪物列表按种类折叠",
                en: "[Monster Grouping] Group target list by monster species"));

            cfg.SetDefault("monsterCountThreshold", DefaultMonsterCountThreshold, ConfigDoc.Of(
                "【怪物折叠】至少存在多少只怪时触发折叠（最小值 1）",
                en: "[Monster Grouping] Minimum monster count to trigger grouping (min 1)"));

            cfg.SetDefault("categoryNameStrokeColorHex", DefaultCategoryStrokeColorHex, ConfigDoc.Of(
                "【怪物折叠】自定义名称描边颜色",
                en: "[Monster Grouping] Custom category title outline color (#RRGGBB, empty keeps default)"));

            cfg.SetDefault("categoryNameColorHex", DefaultCategoryNameColorHex, ConfigDoc.Of(
                "【怪物折叠】自定义名称颜色",
                en: "[Monster Grouping] Custom category title text color (#RRGGBB, empty keeps default)"));

            cfg.SetDefault("enableBoardClickSelect", true, ConfigDoc.Of(
                "【棋盘点选】选怪时允许直接点击棋盘上的怪物",
                en: "[Board Click] Allow clicking monsters directly on the 3D board during selection"));

            cfg.SetDefault("boardSelectOnlyWhenHidden", DefaultBoardSelectOnlyWhenHidden, ConfigDoc.Of(
                "【棋盘点选】仅在隐藏选怪列表时启用描边与点选",
                en: "[Board Click] Enable board outline and clicking only while the target bar is hidden"));

            cfg.SetDefault("boardSelectAutoShowWindow", true, ConfigDoc.Of(
                "【棋盘点选】棋盘点选怪物后自动恢复显示选怪框并高亮该目标",
                en: "[Board Click] Automatically restore the target selection window after clicking a monster on board"));

            cfg.SetDefault("enableMonsterTileOrder", true, ConfigDoc.Of(
                "【同格排序】PVE 中按挑战顺序从左到右排列同一格的怪物",
                en: "[Tile Order] Arrange stacked PVE monsters left-to-right in challenge order"));
        }

        public void LoadFrom(ModConfig cfg)
        {
            if (cfg == null) return;

            Enabled = cfg.GetBool("enabled", true);
            EnableMonsterGrouping = cfg.GetBool("enableMonsterGrouping", true);
            MonsterCountThreshold = cfg.GetInt("monsterCountThreshold", DefaultMonsterCountThreshold);
            CategoryNameColorHex = cfg.GetString("categoryNameColorHex", DefaultCategoryNameColorHex) ?? string.Empty;
            CategoryNameStrokeColorHex = cfg.GetString("categoryNameStrokeColorHex", DefaultCategoryStrokeColorHex) ?? string.Empty;
            EnableBoardClickSelect = cfg.GetBool("enableBoardClickSelect", true);
            BoardSelectOnlyWhenHidden = cfg.GetBool("boardSelectOnlyWhenHidden", DefaultBoardSelectOnlyWhenHidden);
            BoardSelectAutoShowWindow = cfg.GetBool("boardSelectAutoShowWindow", true);
            EnableMonsterTileOrder = cfg.GetBool("enableMonsterTileOrder", true);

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
