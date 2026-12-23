using CesiumLoader.SDK.Configuration;

namespace FemmeSouleMoveMod
{
    public sealed class ModConfigModel
    {
        public const float DefaultSpeedPxPerSec = 55f;
        public const bool DefaultClockwise = true;
        public const float DefaultScale = 1.0f;
        public const float DefaultCornerRadiusPx = 60f;
        public const float DefaultWobbleStrength = 1.0f;
        public const float DefaultStridePeriodSec = 0.48f;
        public const float DefaultOpacity = 1.0f;
        public const float DefaultMouseDodgeMultiplier = 4.5f;

        internal const int InternalSortingOrder = 900;
        internal const string InternalSpriteFile = "femme_soule.png";
        internal const float InternalBaseSpanRatio = 0.879f;
        internal const float InternalSkirtHeightRatio = 0f;

        public bool Enabled { get; private set; } = true;
        public float SpeedPxPerSec { get; private set; } = DefaultSpeedPxPerSec;
        public bool Clockwise { get; private set; } = DefaultClockwise;
        public float Scale { get; private set; } = DefaultScale;
        public float CornerRadiusPx { get; private set; } = DefaultCornerRadiusPx;
        public float WobbleStrength { get; private set; } = DefaultWobbleStrength;
        public float StridePeriodSec { get; private set; } = DefaultStridePeriodSec;
        public float Opacity { get; private set; } = DefaultOpacity;
        public float MouseDodgeMultiplier { get; private set; } = DefaultMouseDodgeMultiplier;

        [ModConfigDefaults]
        public static void PopulateDefaults(ModConfig cfg)
        {
            if (cfg == null) return;

            cfg.SetDefault("enabled", true, ConfigDoc.Of(
                "启用模组：关掉立刻消失拱蛋",
                en: "Enable mod"));

            cfg.SetDefault("speedPxPerSec", DefaultSpeedPxPerSec, ConfigDoc.Of(
                "蠕动速度：爬多快（5 ~ 600）",
                en: "Crawl speed in 1080p-equivalent px/s (5..600)"));

            cfg.SetDefault("clockwise", DefaultClockwise, ConfigDoc.Of(
                "蠕动方向：顺时针绕圈，关掉改逆时针",
                en: "Move clockwise around viewport edges (false for counter-clockwise)"));

            cfg.SetDefault("scale", DefaultScale, ConfigDoc.Of(
                "粉毛大小：多大只（0.25 ~ 3.0）",
                en: "Character display scale multiplier (0.25..3.0)"));

            cfg.SetDefault("wobbleStrength", DefaultWobbleStrength, ConfigDoc.Of(
                "蠕动弹性：Q 弹幅度，0 变平移（0 ~ 2.0）",
                en: "Bouncy inchworm squash-stretch intensity (0..2.0, 0 for steady glide)"));

            cfg.SetDefault("stridePeriodSec", DefaultStridePeriodSec, ConfigDoc.Of(
                "抖动频率：一拱一拱的速度，越小越急（0.2 ~ 2.0）",
                en: "Duration of one bounce cycle in seconds (0.2..2.0)"));

            cfg.SetDefault("cornerRadiusPx", DefaultCornerRadiusPx, ConfigDoc.Of(
                "拐弯弧度：爬到咔咔角角的地方要转多大角度拐上去（0 ~ 300）",
                en: "Corner turning radius in 1080p px (0..300, auto-clamped for gapless corners)"));

            cfg.SetDefault("opacity", DefaultOpacity, ConfigDoc.Of(
                "不透明度：不那么透明的度（0.05 ~ 1.0）",
                en: "Overall opacity (0.05..1.0)"));

            cfg.SetDefault("mouseDodgeMultiplier", DefaultMouseDodgeMultiplier, ConfigDoc.Of(
                "躲避鼠标：莫要挨起老娘！1.0 为关闭（1.0 ~ 8.0）",
                en: "Speed multiplier when dodging nearby cursor (1.0..8.0, 1.0 disables)"));
        }

        public void LoadFrom(ModConfig cfg)
        {
            if (cfg == null) return;

            Enabled = cfg.GetBool("enabled", true);
            SpeedPxPerSec = ClampFloat(cfg.GetFloat("speedPxPerSec", DefaultSpeedPxPerSec), 5f, 600f, DefaultSpeedPxPerSec);
            Clockwise = cfg.GetBool("clockwise", DefaultClockwise);
            Scale = ClampFloat(cfg.GetFloat("scale", DefaultScale), 0.25f, 3.0f, DefaultScale);
            WobbleStrength = ClampFloat(cfg.GetFloat("wobbleStrength", DefaultWobbleStrength), 0f, 2.0f, DefaultWobbleStrength);
            StridePeriodSec = ClampFloat(cfg.GetFloat("stridePeriodSec", DefaultStridePeriodSec), 0.2f, 2.0f, DefaultStridePeriodSec);
            CornerRadiusPx = ClampFloat(cfg.GetFloat("cornerRadiusPx", DefaultCornerRadiusPx), 0f, 300f, DefaultCornerRadiusPx);
            Opacity = ClampFloat(cfg.GetFloat("opacity", DefaultOpacity), 0.05f, 1.0f, DefaultOpacity);
            MouseDodgeMultiplier = ClampFloat(cfg.GetFloat("mouseDodgeMultiplier", DefaultMouseDodgeMultiplier), 1.0f, 8.0f, DefaultMouseDodgeMultiplier);
        }

        private static float ClampFloat(float v, float min, float max, float fallback)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return fallback;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
