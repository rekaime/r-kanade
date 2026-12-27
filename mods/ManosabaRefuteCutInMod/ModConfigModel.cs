using System;
using CesiumLoader.SDK.Configuration;

namespace ManosabaRefuteCutInMod
{
    public sealed class ModConfigModel
    {
        public const float DefaultPlaybackSpeed = 1.0f;
        public const float DefaultOpacity = 1.0f;
        public const float DefaultAudioVolume = 0.40f;

        internal const int InternalSortingOrder = 950;

        public bool Enabled { get; private set; } = true;
        public float PlaybackSpeed { get; private set; } = DefaultPlaybackSpeed;
        public float Opacity { get; private set; } = DefaultOpacity;
        public float AudioVolume { get; private set; } = DefaultAudioVolume;

        public bool EmaKillEnabled { get; private set; } = true;
        public bool EmaDodgeEnabled { get; private set; } = true;
        public bool EmaCounterEnabled { get; private set; } = true;

        public bool HiroKillEnabled { get; private set; } = true;
        public bool HiroDodgeEnabled { get; private set; } = true;
        public bool HiroCounterEnabled { get; private set; } = true;
        public bool HiroWitchPortraitEnabled { get; private set; } = false;

        public bool SherryKillEnabled { get; private set; } = true;
        public bool SherryDodgeEnabled { get; private set; } = true;
        public bool SherryCounterEnabled { get; private set; } = true;

        public bool HannaKillEnabled { get; private set; } = true;
        public bool HannaDodgeEnabled { get; private set; } = true;
        public bool HannaCounterEnabled { get; private set; } = true;

        [ModConfigDefaults]
        public static void PopulateDefaults(ModConfig cfg)
        {
            if (cfg == null) return;

            // 迁移早期测试版遗留键：若旧配置曾通过 enableAudio=false 静音，迁移为 audioVolume=0 并清理死键
            if (cfg.Has("enableAudio"))
            {
                if (!cfg.GetBool("enableAudio", true))
                {
                    cfg.Set("audioVolume", 0.0f);
                }
                cfg.Remove("enableAudio");
            }
            if (cfg.Has("pacingMode"))
            {
                cfg.Remove("pacingMode");
            }

            cfg.SetDefault("enabled", true, ConfigDoc.Of(
                "启用模组",
                zhHant: "啟用模組",
                en: "Enable mod",
                ja: "MODを有効にする"));

            cfg.SetDefault("playbackSpeed", DefaultPlaybackSpeed, ConfigDoc.Of(
                "动画播放速度（0.5 ~ 2.0）",
                zhHant: "動畫播放速度（0.5 ~ 2.0）",
                en: "Animation playback speed (0.5..2.0)",
                ja: "カットイン再生速度（0.5〜2.0）"));

            cfg.SetDefault("opacity", DefaultOpacity, ConfigDoc.Of(
                "不透明度（0.2 ~ 1.0）",
                zhHant: "不透明度（0.2 ~ 1.0）",
                en: "Opacity (0.2..1.0)",
                ja: "不透明度（0.2〜1.0）"));

            cfg.SetDefault("audioVolume", DefaultAudioVolume, ConfigDoc.Of(
                "碎玻璃音效音量（0.0 ~ 1.0，设为 0 即关闭音效）",
                zhHant: "碎玻璃音效音量（0.0 ~ 1.0，設為 0 即關閉音效）",
                en: "Glass shatter SFX volume (0.0..1.0; set 0 to mute)",
                ja: "ガラス破砕SE音量（0.0〜1.0、0でミュート）"));

            cfg.SetDefault("emaKillEnabled", true, ConfigDoc.Of(
                "【艾玛】启用击杀动画",
                zhHant: "【艾瑪】啟用擊殺動畫",
                en: "[Ema] Enable battle kill cut-in",
                ja: "【エマ】撃破カットインを有効にする"));

            cfg.SetDefault("emaDodgeEnabled", true, ConfigDoc.Of(
                "【艾玛】启用闪避动画",
                zhHant: "【艾瑪】啟用閃避動畫",
                en: "[Ema] Enable dodge cut-in",
                ja: "【エマ】回避カットインを有効にする"));

            cfg.SetDefault("emaCounterEnabled", true, ConfigDoc.Of(
                "【艾玛】启用闪避反击动画",
                zhHant: "【艾瑪】啟用閃避反擊動畫",
                en: "[Ema] Enable dodge counterattack cut-in",
                ja: "【エマ】回避反撃カットインを有効にする"));

            cfg.SetDefault("hiroKillEnabled", true, ConfigDoc.Of(
                "【希罗】启用击杀动画",
                zhHant: "【希羅】啟用擊殺動畫",
                en: "[Hiro] Enable battle kill cut-in",
                ja: "【ヒロ】撃破カットインを有効にする"));

            cfg.SetDefault("hiroDodgeEnabled", true, ConfigDoc.Of(
                "【希罗】启用闪避动画",
                zhHant: "【希羅】啟用閃避動畫",
                en: "[Hiro] Enable dodge cut-in",
                ja: "【ヒロ】回避カットインを有効にする"));

            cfg.SetDefault("hiroCounterEnabled", true, ConfigDoc.Of(
                "【希罗】启用闪避反击动画",
                zhHant: "【希羅】啟用閃避反擊動畫",
                en: "[Hiro] Enable dodge counterattack cut-in",
                ja: "【ヒロ】回避反撃カットインを有効にする"));

            cfg.SetDefault("hiroWitchPortraitEnabled", false, ConfigDoc.Of(
                "【希罗】使用魔女化立绘",
                zhHant: "【希羅】使用魔女化立繪",
                en: "[Hiro] Use witch-form portraits",
                ja: "【ヒロ】魔女化立ち絵を使用する"));

            cfg.SetDefault("sherryKillEnabled", true, ConfigDoc.Of(
                "【雪莉】启用击杀动画",
                zhHant: "【雪莉】啟用擊殺動畫",
                en: "[Sherry] Enable battle kill cut-in",
                ja: "【シェリー】撃破カットインを有効にする"));

            cfg.SetDefault("sherryDodgeEnabled", true, ConfigDoc.Of(
                "【雪莉】启用闪避动画",
                zhHant: "【雪莉】啟用閃避動畫",
                en: "[Sherry] Enable dodge cut-in",
                ja: "【シェリー】回避カットインを有効にする"));

            cfg.SetDefault("sherryCounterEnabled", true, ConfigDoc.Of(
                "【雪莉】启用闪避反击动画",
                zhHant: "【雪莉】啟用閃避反擊動畫",
                en: "[Sherry] Enable dodge counterattack cut-in",
                ja: "【シェリー】回避反撃カットインを有効にする"));

            cfg.SetDefault("hannaKillEnabled", true, ConfigDoc.Of(
                "【汉娜】启用击杀动画",
                zhHant: "【漢娜】啟用擊殺動畫",
                en: "[Hanna] Enable battle kill cut-in",
                ja: "【ハンナ】撃破カットインを有効にする"));

            cfg.SetDefault("hannaDodgeEnabled", true, ConfigDoc.Of(
                "【汉娜】启用闪避动画",
                zhHant: "【漢娜】啟用閃避動畫",
                en: "[Hanna] Enable dodge cut-in",
                ja: "【ハンナ】回避カットインを有効にする"));

            cfg.SetDefault("hannaCounterEnabled", true, ConfigDoc.Of(
                "【汉娜】启用闪避反击动画",
                zhHant: "【漢娜】啟用閃避反擊動畫",
                en: "[Hanna] Enable dodge counterattack cut-in",
                ja: "【ハンナ】回避反撃カットインを有効にする"));
        }

        public void LoadFrom(ModConfig cfg)
        {
            if (cfg == null) return;

            Enabled = cfg.GetBool("enabled", true);
            PlaybackSpeed = ClampFloat(cfg.GetFloat("playbackSpeed", DefaultPlaybackSpeed), 0.5f, 2.0f, DefaultPlaybackSpeed);
            Opacity = ClampFloat(cfg.GetFloat("opacity", DefaultOpacity), 0.2f, 1.0f, DefaultOpacity);
            AudioVolume = ClampFloat(cfg.GetFloat("audioVolume", DefaultAudioVolume), 0.0f, 1.0f, DefaultAudioVolume);

            EmaKillEnabled = cfg.GetBool("emaKillEnabled", true);
            EmaDodgeEnabled = cfg.GetBool("emaDodgeEnabled", true);
            EmaCounterEnabled = cfg.GetBool("emaCounterEnabled", true);

            HiroKillEnabled = cfg.GetBool("hiroKillEnabled", true);
            HiroDodgeEnabled = cfg.GetBool("hiroDodgeEnabled", true);
            HiroCounterEnabled = cfg.GetBool("hiroCounterEnabled", true);
            HiroWitchPortraitEnabled = cfg.GetBool("hiroWitchPortraitEnabled", false);

            SherryKillEnabled = cfg.GetBool("sherryKillEnabled", true);
            SherryDodgeEnabled = cfg.GetBool("sherryDodgeEnabled", true);
            SherryCounterEnabled = cfg.GetBool("sherryCounterEnabled", true);

            HannaKillEnabled = cfg.GetBool("hannaKillEnabled", true);
            HannaDodgeEnabled = cfg.GetBool("hannaDodgeEnabled", true);
            HannaCounterEnabled = cfg.GetBool("hannaCounterEnabled", true);
        }

        public bool IsTriggerEnabled(CutInCharacter character, CutInTriggerKind kind)
        {
            if (!Enabled)
                return false;

            switch (character)
            {
                case CutInCharacter.Ema:
                    if (kind == CutInTriggerKind.Kill) return EmaKillEnabled;
                    if (kind == CutInTriggerKind.Dodge) return EmaDodgeEnabled;
                    if (kind == CutInTriggerKind.DodgeCounter) return EmaCounterEnabled;
                    return false;
                case CutInCharacter.Hiro:
                    if (kind == CutInTriggerKind.Kill) return HiroKillEnabled;
                    if (kind == CutInTriggerKind.Dodge) return HiroDodgeEnabled;
                    if (kind == CutInTriggerKind.DodgeCounter) return HiroCounterEnabled;
                    return false;
                case CutInCharacter.Sherry:
                    if (kind == CutInTriggerKind.Kill) return SherryKillEnabled;
                    if (kind == CutInTriggerKind.Dodge) return SherryDodgeEnabled;
                    if (kind == CutInTriggerKind.DodgeCounter) return SherryCounterEnabled;
                    return false;
                case CutInCharacter.Hanna:
                    if (kind == CutInTriggerKind.Kill) return HannaKillEnabled;
                    if (kind == CutInTriggerKind.Dodge) return HannaDodgeEnabled;
                    if (kind == CutInTriggerKind.DodgeCounter) return HannaCounterEnabled;
                    return false;
                default:
                    return false;
            }
        }

        public bool ShouldUseWitchForm(CutInCharacter character)
        {
            return character == CutInCharacter.Hiro && HiroWitchPortraitEnabled;
        }

        internal static float ClampFloat(float v, float min, float max, float fallback)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return fallback;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
