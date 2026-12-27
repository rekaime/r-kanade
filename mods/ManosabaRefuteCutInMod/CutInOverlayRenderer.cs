using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using CesiumLoader.SDK.Assets;
using CesiumLoader.SDK.Logging;
using CesiumLoader.SDK.Runtime;
using CesiumLoader.SDK.UserInterface;
using FairyGUI;
using UnityEngine;
using SdkPath = CesiumLoader.SDK.IO.Path;

namespace ManosabaRefuteCutInMod
{
    /// <summary>
    /// 独立全屏穿透多层 RawImage 论破动画渲染器：
    /// - 基于 WidgetService.Canvas 创建独立 ScreenSpaceOverlay Canvas，主动移除 GraphicRaycaster
    ///   并挂载 CanvasGroup(interactable=false, blocksRaycasts=false)，保证物理级零输入拦截；
    /// - 严格按照原版 Prefab SortingOrder 顺序构建 10 个主图层 + 24 个星光粒子池，全部无自定义 Shader；
    /// - 按角色懒加载所需贴图，非战斗/禁用/卸载时清空 RawImage.texture 引用并显式 Destroy 原生 Texture2D；
    /// - 所有 Unity ECall 与 UnityEngine.Object 判空均隔离在 [MethodImpl(MethodImplOptions.NoInlining)] 独立方法，
    ///   绝不与 try/catch 同处一方法（严格遵循 HybridCLR CESIUM004 红线）。
    /// </summary>
    internal sealed class CutInOverlayRenderer : IDisposable
    {
        private const string CanvasObjectName = "Cesium_ManosabaRefuteCutIn_Canvas";
        private const int MaxConsecutiveViewportFailures = 3;

        private static readonly Color ShadowTint = new Color(0.451f, 0.490f, 0.600f, 1f);

        private sealed class CharacterVisualProfile
        {
            public readonly Color LumTint;
            public readonly Color GlassLumTint;
            public readonly Color SparkleTint;
            public readonly string BgKey;
            public readonly string Glass001Key;
            public readonly string Glass002Key;
            public readonly string Glass003Key;
            public readonly string GlassLumKey;
            public readonly string GlassKiraKey;
            public readonly string Frag001Key;
            public readonly string Frag002Key;
            public readonly string[] BackgroundKeys;

            public CharacterVisualProfile(
                string prefix,
                string glassLumKey,
                string glassKiraKey,
                Color lumTint,
                Color glassLumTint,
                Color sparkleTint)
            {
                LumTint = lumTint;
                GlassLumTint = glassLumTint;
                SparkleTint = sparkleTint;
                BgKey = prefix + "bg";
                Glass001Key = prefix + "glass_001";
                Glass002Key = prefix + "glass_002";
                Glass003Key = prefix + "glass_003";
                GlassLumKey = glassLumKey;
                GlassKiraKey = glassKiraKey;
                Frag001Key = prefix + "frag_001";
                Frag002Key = prefix + "frag_002";
                BackgroundKeys = new[]
                {
                    BgKey,
                    Glass001Key, Glass002Key, Glass003Key, GlassLumKey, GlassKiraKey,
                    Frag001Key, Frag002Key
                };
            }
        }

        private static readonly string[] SharedAssetKeys = { "white", "kirakira" };
        private static readonly string[] WitchButterflyKeys =
        {
            "witch_butterfly_0",
            "witch_butterfly_1",
            "witch_butterfly_2",
            "witch_butterfly_3"
        };
        private static readonly string[] WitchParticleAssetKeys =
        {
            "witch_butterfly_0",
            "witch_butterfly_1",
            "witch_butterfly_2",
            "witch_butterfly_3",
            "witch_spark",
            "witch_glow"
        };

        private static readonly CharacterVisualProfile EmaProfile = new CharacterVisualProfile(
            "ema_",
            "shared_glass_lum",
            "ema_glass_kira",
            new Color(0.949f, 0.682f, 0.933f, 1f),
            new Color(1.000f, 0.610f, 0.960f, 1f),
            new Color(1.000f, 0.920f, 1.000f, 1f));

        private static readonly CharacterVisualProfile HiroProfile = new CharacterVisualProfile(
            "hiro_",
            "hiro_glass_lum",
            "shared_glass_kira",
            new Color(0.973f, 0.439f, 0.463f, 1f),
            new Color(1.000f, 0.280f, 0.320f, 1f),
            new Color(1.000f, 0.820f, 0.840f, 1f));

        private static readonly CharacterVisualProfile HannaProfile = new CharacterVisualProfile(
            "hanna_",
            "shared_glass_lum",
            "shared_glass_kira",
            new Color(0.635f, 0.831f, 0.424f, 1f),
            new Color(0.682f, 0.918f, 0.424f, 1f),
            new Color(1.000f, 0.984f, 0.894f, 1f));

        private static readonly CharacterVisualProfile SherryProfile = new CharacterVisualProfile(
            "sherry_",
            "shared_glass_lum",
            "shared_glass_kira",
            new Color(0.431f, 0.714f, 0.949f, 1f),
            new Color(0.424f, 0.776f, 1.000f, 1f),
            new Color(1.000f, 0.957f, 0.839f, 1f));

        private static CharacterVisualProfile GetVisualProfile(CutInCharacter character)
        {
            switch (character)
            {
                case CutInCharacter.Ema: return EmaProfile;
                case CutInCharacter.Hiro: return HiroProfile;
                case CutInCharacter.Hanna: return HannaProfile;
                case CutInCharacter.Sherry: return SherryProfile;
                default: return null;
            }
        }

        private static bool s_reflectionAttempted;
        private static Type s_rawImageType;
        private static PropertyInfo s_rawTextureProp;
        private static PropertyInfo s_rawColorProp;
        private static MethodInfo s_rawColorSetter;
        private static PropertyInfo s_rawRaycastProp;
        private static Type s_canvasGroupType;
        private static PropertyInfo s_cgAlphaProp;
        private static PropertyInfo s_cgInteractableProp;
        private static PropertyInfo s_cgBlocksRaycastsProp;
        private static Type s_graphicRaycasterType;
        private static readonly object[] s_singleArgBuffer = new object[1];

        private sealed class LayerNode
        {
            public GameObject Go;
            public RectTransform Rect;
            public object RawImage;
            public Texture AssignedTex;
            public Color AssignedColor;
            public bool HasAssignedColor;
            public bool Active;
        }

        private readonly ModLogger _log;
        private readonly Dictionary<string, NTexture> _textures = new Dictionary<string, NTexture>(StringComparer.Ordinal);
        private readonly HashSet<string> _failedKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly LayerNode[] _sparkles = new LayerNode[CutInTimelineEvaluator.SparklePoolSize];
        private readonly LayerNode[] _witchFires = new LayerNode[CutInTimelineEvaluator.WitchFirePoolSize];
        private readonly LayerNode[] _witchGlows = new LayerNode[CutInTimelineEvaluator.WitchGlowPoolSize];
        private readonly LayerNode[] _witchButterflies = new LayerNode[CutInTimelineEvaluator.WitchButterflyPoolSize];

        private WidgetHandle _canvasHandle;
        private RectTransform _canvasRect;
        private GameObject _rootGroupGo;
        private object _canvasGroupComp;
        private bool _rootVisible;
        private float _lastOpacity = -1f;
        private float _masterOpacity = 1f;

        private GameObject _witchFireRootGo;
        private RectTransform _witchFireRootRect;
        private GameObject _witchGlowRootGo;
        private RectTransform _witchGlowRootRect;
        private GameObject _witchButterflyRootGo;
        private RectTransform _witchButterflyRootRect;
        private bool _witchLayersCreated;
        private bool _witchContainersActive;

        private bool _reflectionWarned;
        private bool _viewportErrorLogged;
        private int _consecutiveViewportFailures;
        private bool _viewportTripped;
        private bool _opacityErrorLogged;
        private bool _hideErrorLogged;
        private bool _createLayerWarned;
        private bool _witchLayerWarned;

        private LayerNode _bgLayer;
        private LayerNode _charLumLayer;
        private LayerNode _glassLumLayer;
        private LayerNode _glassBannerLayer;
        private LayerNode _glassKiraLayer;
        private LayerNode _charShadowLayer;
        private LayerNode _whiteFlashLayer;
        private LayerNode _charPortraitLayer;
        private LayerNode _frag001Layer;
        private LayerNode _frag002Layer;

        public CutInOverlayRenderer(ModLogger log)
        {
            _log = log;
        }

        public bool IsCanvasAlive
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => CheckCanvasAliveSafe(_canvasHandle, _canvasRect, _rootGroupGo);
        }

        public bool PrepareForCharacter(
            string modDir,
            CutInCharacter character,
            CutInPoseVariant variant,
            float masterOpacity,
            bool useWitchForm = false)
        {
            if (character == CutInCharacter.None)
                return false;

            if (!WidgetService.IsAvailable)
                return false;

            EnsureReflectionTypes();
            if (s_rawImageType == null || s_rawTextureProp == null || s_rawColorProp == null)
                return false;

            bool effectiveWitch = character == CutInCharacter.Hiro && useWitchForm;
            if (!EnsureCharacterTexturesLoaded(modDir, character, variant, effectiveWitch))
                return false;

            if (!IsCanvasAlive)
            {
                DestroyCanvasOnly();
                if (!CreateCanvasAndLayers(masterOpacity))
                    return false;
            }

            if (effectiveWitch && !EnsureWitchLayersCreated())
                return false;

            ApplyMasterOpacity(masterOpacity);
            return IsCanvasAlive;
        }

        public bool TryGetViewportSize(out float width, out float height)
        {
            width = 0f;
            height = 0f;
            if (_viewportTripped || !IsCanvasAlive)
                return false;

            try
            {
                bool ok = ReadViewportSizeSafe(_canvasRect, out width, out height);
                _consecutiveViewportFailures = 0;
                return ok;
            }
            catch (Exception ex)
            {
                _consecutiveViewportFailures++;
                if (!_viewportErrorLogged)
                {
                    _viewportErrorLogged = true;
                    _log?.Warn("读取论破浮层视口尺寸异常：" + ex.Message);
                }
                if (_consecutiveViewportFailures >= MaxConsecutiveViewportFailures && !_viewportTripped)
                {
                    _viewportTripped = true;
                    _log?.Warn("论破浮层视口读取连续异常已熔断，离场或热重载配置后自动恢复。");
                }
                return false;
            }
        }

        public void ApplyMasterOpacity(float opacity)
        {
            _masterOpacity = opacity;
            if (!IsCanvasAlive)
                return;

            if (Math.Abs(opacity - _lastOpacity) <= 0.001f)
                return;

            if (ReferenceEquals(_canvasGroupComp, null))
            {
                _lastOpacity = opacity;
                return;
            }

            try
            {
                ApplyCanvasGroupAlphaSafe(_canvasGroupComp, opacity);
                _lastOpacity = opacity;
            }
            catch (Exception ex)
            {
                if (!_opacityErrorLogged)
                {
                    _opacityErrorLogged = true;
                    _log?.Warn("写入 CanvasGroup 不透明度异常，已退回图层级透明度控制：" + ex.Message);
                }
                _canvasGroupComp = null;
                _lastOpacity = opacity;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void RenderFrame(
            CutInCharacter character,
            CutInPoseVariant variant,
            in CutInFrameState state,
            SparklePose[] sparkles,
            bool useWitchForm = false,
            WitchParticlePose[] witchFires = null,
            WitchParticlePose[] witchGlows = null,
            WitchParticlePose[] witchButterflies = null)
        {
            if (!IsCanvasAlive)
                return;

            CharacterVisualProfile profile = GetVisualProfile(character);
            if (profile == null)
                return;

            bool useWitchPortrait = character == CutInCharacter.Hiro && useWitchForm;
            bool useWitchParticles = useWitchPortrait && _witchLayersCreated;

            // 1. Background vignette (-200)
            ApplyFullscreenLayer(_bgLayer, GetNativeTexture(profile.BgKey), Color.white, state.BgAlpha);

            // 2. Character luminescence (-100)
            string lumKey = CutInDecisionEngine.ResolveLumKey(character, variant, useWitchPortrait);
            ApplyPositionedLayer(_charLumLayer, GetNativeTexture(lumKey), profile.LumTint, state.CharLum);

            // 3. Stained glass luminescence & 3-stage banner & shimmer (150 / 200 / 210)
            ApplyPositionedLayer(_glassLumLayer, GetNativeTexture(profile.GlassLumKey), profile.GlassLumTint, state.GlassLum);

            Texture glassTex = null;
            if (state.GlassStage == StainedGlassStage.Intact001) glassTex = GetNativeTexture(profile.Glass001Key);
            else if (state.GlassStage == StainedGlassStage.Cracked002) glassTex = GetNativeTexture(profile.Glass002Key);
            else if (state.GlassStage == StainedGlassStage.Shattered003) glassTex = GetNativeTexture(profile.Glass003Key);
            ApplyPositionedLayer(_glassBannerLayer, glassTex, Color.white, state.GlassBanner);

            ApplyPositionedLayer(_glassKiraLayer, GetNativeTexture(profile.GlassKiraKey), Color.white, state.GlassKira);

            // 3.5 Witch-exclusive embers (250) / crimson glow (292) / foreground butterflies (305)
            if (useWitchParticles)
            {
                SetWitchContainersActive(true);
                RenderWitchSingleTexPool(_witchFires, witchFires, GetNativeTexture("witch_spark"));
                RenderWitchSingleTexPool(_witchGlows, witchGlows, GetNativeTexture("witch_glow"));
                RenderWitchButterflyPool(witchButterflies);
            }
            else if (_witchContainersActive)
            {
                SetWitchContainersActive(false);
            }

            // 4. Character shadow (290)
            string shadowKey = CutInDecisionEngine.ResolveShadowKey(character, variant, useWitchPortrait);
            ApplyPositionedLayer(_charShadowLayer, GetNativeTexture(shadowKey), ShadowTint, state.CharShadow);

            // 5. Double white flash (295 — between shadow and character foreground)
            ApplyFullscreenLayer(_whiteFlashLayer, GetNativeTexture("white"), Color.white, state.WhiteFlashAlpha);

            // 6. Character foreground portrait (300)
            string portraitKey = CutInDecisionEngine.ResolvePortraitKey(character, variant, useWitchPortrait);
            ApplyPositionedLayer(_charPortraitLayer, GetNativeTexture(portraitKey), Color.white, state.CharPortrait);

            // 7. Flying glass fragments (400 / 401)
            ApplyPositionedLayer(_frag001Layer, GetNativeTexture(profile.Frag001Key), Color.white, state.Frag001);
            ApplyPositionedLayer(_frag002Layer, GetNativeTexture(profile.Frag002Key), Color.white, state.Frag002);

            // 8. Sparkle particle pool (1100)
            Texture kiraTex = GetNativeTexture("kirakira");
            Color kiraTint = profile.SparkleTint;
            int count = sparkles != null ? Math.Min(_sparkles.Length, sparkles.Length) : 0;
            for (int i = 0; i < _sparkles.Length; i++)
            {
                LayerNode node = _sparkles[i];
                if (node == null)
                    continue;

                if (i >= count || !sparkles[i].Visible || ReferenceEquals(kiraTex, null))
                {
                    SetLayerActive(node, false);
                    continue;
                }

                SparklePose sp = sparkles[i];
                ApplyLayerVisual(node, kiraTex, kiraTint, sp.Alpha, sp.CenterX, sp.CenterY, sp.Size, sp.Size, 0f);
            }

            if (!_rootVisible)
            {
                SetGameObjectActiveSafe(_rootGroupGo, true);
                _rootVisible = true;
            }
        }

        public void HideOverlay()
        {
            if (!_rootVisible)
                return;

            try
            {
                SetGameObjectActiveSafe(_rootGroupGo, false);
                _rootVisible = false;
            }
            catch (Exception ex)
            {
                if (!_hideErrorLogged)
                {
                    _hideErrorLogged = true;
                    _log?.Warn("隐藏论破动画浮层异常：" + ex.Message);
                }
                if (!IsCanvasAlive)
                {
                    _rootVisible = false;
                }
            }
        }

        public void ResetFailureCache()
        {
            _failedKeys.Clear();
            _reflectionWarned = false;
            _viewportErrorLogged = false;
            _consecutiveViewportFailures = 0;
            _viewportTripped = false;
            _opacityErrorLogged = false;
            _hideErrorLogged = false;
            _createLayerWarned = false;
            _witchLayerWarned = false;
            if (s_rawImageType == null || s_rawTextureProp == null || s_rawColorProp == null)
            {
                s_reflectionAttempted = false;
            }
        }

        public void Dispose()
        {
            DestroyCanvasOnly();
            UnloadAllTextures();
            _failedKeys.Clear();
        }

        private bool EnsureCharacterTexturesLoaded(
            string modDir,
            CutInCharacter character,
            CutInPoseVariant variant,
            bool useWitchForm)
        {
            CharacterVisualProfile profile = GetVisualProfile(character);
            if (profile == null)
                return false;

            string root = !string.IsNullOrEmpty(modDir)
                ? modDir
                : SdkPath.GetModDirectory("ManosabaRefuteCutInMod");

            List<string> newlyLoaded = null;

            for (int i = 0; i < SharedAssetKeys.Length; i++)
            {
                if (!EnsureTextureKeyLoaded(root, SharedAssetKeys[i], ref newlyLoaded))
                {
                    RollbackNewlyLoadedTextures(newlyLoaded);
                    return false;
                }
            }

            string portraitKey = CutInDecisionEngine.ResolvePortraitKey(character, variant, useWitchForm);
            if (string.IsNullOrEmpty(portraitKey) || !EnsureTextureKeyLoaded(root, portraitKey, ref newlyLoaded))
            {
                RollbackNewlyLoadedTextures(newlyLoaded);
                return false;
            }

            string lumKey = CutInDecisionEngine.ResolveLumKey(character, variant, useWitchForm);
            if (string.IsNullOrEmpty(lumKey) || !EnsureTextureKeyLoaded(root, lumKey, ref newlyLoaded))
            {
                RollbackNewlyLoadedTextures(newlyLoaded);
                return false;
            }

            string shadowKey = CutInDecisionEngine.ResolveShadowKey(character, variant, useWitchForm);
            if (string.IsNullOrEmpty(shadowKey) || !EnsureTextureKeyLoaded(root, shadowKey, ref newlyLoaded))
            {
                RollbackNewlyLoadedTextures(newlyLoaded);
                return false;
            }

            string[] bgKeys = profile.BackgroundKeys;
            for (int i = 0; i < bgKeys.Length; i++)
            {
                if (!EnsureTextureKeyLoaded(root, bgKeys[i], ref newlyLoaded))
                {
                    RollbackNewlyLoadedTextures(newlyLoaded);
                    return false;
                }
            }

            if (useWitchForm)
            {
                for (int i = 0; i < WitchParticleAssetKeys.Length; i++)
                {
                    if (!EnsureTextureKeyLoaded(root, WitchParticleAssetKeys[i], ref newlyLoaded))
                    {
                        RollbackNewlyLoadedTextures(newlyLoaded);
                        return false;
                    }
                }
            }

            return true;
        }

        private void RollbackNewlyLoadedTextures(List<string> newlyLoaded)
        {
            if (newlyLoaded == null || newlyLoaded.Count == 0)
                return;

            for (int i = 0; i < newlyLoaded.Count; i++)
            {
                string key = newlyLoaded[i];
                if (_textures.TryGetValue(key, out NTexture tex))
                {
                    _textures.Remove(key);
                    if (tex != null)
                    {
                        try { UnloadNTextureSafe(tex); } catch { }
                    }
                }
            }
        }

        private bool EnsureTextureKeyLoaded(string modRoot, string key, ref List<string> newlyLoaded)
        {
            if (_textures.TryGetValue(key, out NTexture existing) && IsNTextureAliveSafe(existing))
                return true;

            if (_failedKeys.Contains(key))
                return false;

            string filePath = SdkPath.Combine(modRoot, "data", key + ".png");
            if (!File.Exists(filePath))
            {
                _failedKeys.Add(key);
                _log?.Warn("未找到演出贴图文件：" + filePath);
                return false;
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(filePath);
            }
            catch (Exception ex)
            {
                _failedKeys.Add(key);
                _log?.Warn("读取演出贴图失败（" + key + "）：" + ex.Message);
                return false;
            }

            if (bytes == null || bytes.Length == 0)
            {
                _failedKeys.Add(key);
                _log?.Warn("演出贴图文件为空：" + filePath);
                return false;
            }

            NTexture created;
            try
            {
                created = CreateNTextureSafe(bytes, "ManosabaCutIn_" + key);
            }
            catch (Exception ex)
            {
                _failedKeys.Add(key);
                _log?.Warn("解码演出贴图失败（" + key + "）：" + ex.Message);
                return false;
            }

            if (!IsNTextureAliveSafe(created))
            {
                _failedKeys.Add(key);
                _log?.Warn("创建演出纹理返回空对象：" + key);
                return false;
            }

            if (existing != null)
            {
                try { UnloadNTextureSafe(existing); } catch { }
            }

            _textures[key] = created;
            if (newlyLoaded == null)
            {
                newlyLoaded = new List<string>(13);
            }
            newlyLoaded.Add(key);
            return true;
        }

        private Texture GetNativeTexture(string key)
        {
            if (string.IsNullOrEmpty(key))
                return null;
            if (!_textures.TryGetValue(key, out NTexture tex))
                return null;
            return ReadNativeTextureSafe(tex);
        }

        private bool CreateCanvasAndLayers(float masterOpacity)
        {
            try
            {
                if (!CreateCanvasCoreSafe(
                    ModConfigModel.InternalSortingOrder,
                    masterOpacity,
                    out WidgetHandle handle,
                    out RectTransform cRect,
                    out GameObject rootGroupGo,
                    out RectTransform rootGroupRect,
                    out object canvasGroup))
                {
                    return false;
                }

                _canvasHandle = handle;
                _canvasRect = cRect;
                _rootGroupGo = rootGroupGo;
                _canvasGroupComp = canvasGroup;
                _rootVisible = false;
                _lastOpacity = masterOpacity;

                _bgLayer = CreateLayerNode(rootGroupRect, "BgVignette", stretchFullscreen: true);
                _charLumLayer = CreateLayerNode(rootGroupRect, "CharLum", stretchFullscreen: false);
                _glassLumLayer = CreateLayerNode(rootGroupRect, "GlassLum", stretchFullscreen: false);
                _glassBannerLayer = CreateLayerNode(rootGroupRect, "GlassBanner", stretchFullscreen: false);
                _glassKiraLayer = CreateLayerNode(rootGroupRect, "GlassKira", stretchFullscreen: false);
                bool witchFireReady = CreateContainerSafe(rootGroupRect, "WitchFireRoot", out _witchFireRootGo, out _witchFireRootRect);
                _charShadowLayer = CreateLayerNode(rootGroupRect, "CharShadow", stretchFullscreen: false);
                bool witchGlowReady = CreateContainerSafe(rootGroupRect, "WitchGlowRoot", out _witchGlowRootGo, out _witchGlowRootRect);
                _whiteFlashLayer = CreateLayerNode(rootGroupRect, "WhiteFlash", stretchFullscreen: true);
                _charPortraitLayer = CreateLayerNode(rootGroupRect, "CharPortrait", stretchFullscreen: false);
                bool witchButterflyReady = CreateContainerSafe(rootGroupRect, "WitchButterflyRoot", out _witchButterflyRootGo, out _witchButterflyRootRect);
                _frag001Layer = CreateLayerNode(rootGroupRect, "Frag001", stretchFullscreen: false);
                _frag002Layer = CreateLayerNode(rootGroupRect, "Frag002", stretchFullscreen: false);
                _witchLayersCreated = false;
                _witchContainersActive = false;

                for (int i = 0; i < _sparkles.Length; i++)
                {
                    _sparkles[i] = CreateLayerNode(rootGroupRect, "Sparkle_" + i, stretchFullscreen: false);
                }

                bool coreLayersReady = _bgLayer != null
                    && _charLumLayer != null
                    && _glassLumLayer != null
                    && _glassBannerLayer != null
                    && _glassKiraLayer != null
                    && witchFireReady
                    && _charShadowLayer != null
                    && witchGlowReady
                    && _whiteFlashLayer != null
                    && _charPortraitLayer != null
                    && witchButterflyReady
                    && _frag001Layer != null
                    && _frag002Layer != null;

                if (!coreLayersReady)
                {
                    if (!_createLayerWarned)
                    {
                        _createLayerWarned = true;
                        _log?.Warn("论破动画核心图层未完整建立，已自动回滚并销毁浮层 Canvas。");
                    }
                    DestroyCanvasOnly();
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                _log?.Warn("创建论破动画浮层失败：" + ex.Message);
                DestroyCanvasOnly();
                return false;
            }
        }

        private bool EnsureWitchLayersCreated()
        {
            if (_witchLayersCreated)
                return AreWitchContainersAliveSafe(_witchFireRootGo, _witchFireRootRect, _witchGlowRootGo, _witchGlowRootRect, _witchButterflyRootGo, _witchButterflyRootRect);

            if (!AreWitchContainersAliveSafe(_witchFireRootGo, _witchFireRootRect, _witchGlowRootGo, _witchGlowRootRect, _witchButterflyRootGo, _witchButterflyRootRect))
                return false;

            try
            {
                bool allCreated = true;
                for (int i = 0; i < _witchFires.Length; i++)
                {
                    if (_witchFires[i] == null)
                        _witchFires[i] = CreateLayerNode(_witchFireRootRect, "WitchFire_" + i, stretchFullscreen: false);
                    if (_witchFires[i] == null)
                        allCreated = false;
                }
                for (int i = 0; i < _witchGlows.Length; i++)
                {
                    if (_witchGlows[i] == null)
                        _witchGlows[i] = CreateLayerNode(_witchGlowRootRect, "WitchGlow_" + i, stretchFullscreen: false);
                    if (_witchGlows[i] == null)
                        allCreated = false;
                }
                for (int i = 0; i < _witchButterflies.Length; i++)
                {
                    if (_witchButterflies[i] == null)
                        _witchButterflies[i] = CreateLayerNode(_witchButterflyRootRect, "WitchButterfly_" + i, stretchFullscreen: false);
                    if (_witchButterflies[i] == null)
                        allCreated = false;
                }

                if (!allCreated)
                {
                    if (!_witchLayerWarned)
                    {
                        _witchLayerWarned = true;
                        _log?.Warn("魔女化希罗专属粒子图层未完整建立，本次跳过魔女化粒子层（下次触发将重试）。");
                    }
                    return false;
                }

                _witchLayersCreated = true;
                return true;
            }
            catch (Exception ex)
            {
                if (!_witchLayerWarned)
                {
                    _witchLayerWarned = true;
                    _log?.Warn("按需创建魔女化希罗专属粒子图层失败：" + ex.Message);
                }
                return false;
            }
        }

        private void SetWitchContainersActive(bool active)
        {
            if (_witchContainersActive == active)
                return;

            SetGameObjectActiveSafe(_witchFireRootGo, active);
            SetGameObjectActiveSafe(_witchGlowRootGo, active);
            SetGameObjectActiveSafe(_witchButterflyRootGo, active);
            _witchContainersActive = active;
        }

        private void RenderWitchSingleTexPool(LayerNode[] nodes, WitchParticlePose[] poses, Texture tex)
        {
            int count = poses != null ? Math.Min(nodes.Length, poses.Length) : 0;
            bool texMissing = ReferenceEquals(tex, null);
            for (int i = 0; i < nodes.Length; i++)
            {
                LayerNode node = nodes[i];
                if (node == null)
                    continue;

                if (i >= count || !poses[i].Visible || texMissing)
                {
                    SetLayerActive(node, false);
                    continue;
                }

                WitchParticlePose p = poses[i];
                ApplyLayerVisual(
                    node,
                    tex,
                    new Color(p.R, p.G, p.B, 1f),
                    p.Alpha,
                    p.CenterX,
                    p.CenterY,
                    p.Width,
                    p.Height,
                    p.RotationDeg);
            }
        }

        private void RenderWitchButterflyPool(WitchParticlePose[] poses)
        {
            Texture t0 = GetNativeTexture(WitchButterflyKeys[0]);
            Texture t1 = GetNativeTexture(WitchButterflyKeys[1]);
            Texture t2 = GetNativeTexture(WitchButterflyKeys[2]);
            Texture t3 = GetNativeTexture(WitchButterflyKeys[3]);
            int count = poses != null ? Math.Min(_witchButterflies.Length, poses.Length) : 0;
            for (int i = 0; i < _witchButterflies.Length; i++)
            {
                LayerNode node = _witchButterflies[i];
                if (node == null)
                    continue;

                if (i >= count || !poses[i].Visible)
                {
                    SetLayerActive(node, false);
                    continue;
                }

                WitchParticlePose p = poses[i];
                Texture frameTex = p.FrameIndex == 1 ? t1 : (p.FrameIndex == 2 ? t2 : (p.FrameIndex == 3 ? t3 : t0));
                if (ReferenceEquals(frameTex, null))
                {
                    SetLayerActive(node, false);
                    continue;
                }

                ApplyLayerVisual(
                    node,
                    frameTex,
                    new Color(p.R, p.G, p.B, 1f),
                    p.Alpha,
                    p.CenterX,
                    p.CenterY,
                    p.Width,
                    p.Height,
                    p.RotationDeg);
            }
        }

        private LayerNode CreateLayerNode(RectTransform parent, string name, bool stretchFullscreen)
        {
            if (!CreateLayerObjectSafe(parent, name, stretchFullscreen, out GameObject go, out RectTransform rt, out object rawImage))
                return null;

            return new LayerNode
            {
                Go = go,
                Rect = rt,
                RawImage = rawImage,
                AssignedTex = null,
                Active = false
            };
        }

        private void ApplyFullscreenLayer(LayerNode node, Texture tex, Color tint, float alpha)
        {
            if (node == null)
                return;

            float effectiveAlpha = ReferenceEquals(_canvasGroupComp, null) ? alpha * _masterOpacity : alpha;
            if (ReferenceEquals(tex, null) || effectiveAlpha <= 0.002f)
            {
                SetLayerActive(node, false);
                return;
            }

            if (!ReferenceEquals(node.AssignedTex, tex))
            {
                SetRawImageTextureSafe(node.RawImage, tex);
                node.AssignedTex = tex;
            }

            Color targetColor = new Color(tint.r, tint.g, tint.b, effectiveAlpha);
            ApplyLayerColorIfChanged(node, targetColor);
            SetLayerActive(node, true);
        }

        private void ApplyPositionedLayer(LayerNode node, Texture tex, Color tint, in LayerPose pose)
        {
            if (node == null)
                return;

            if (!pose.Visible || ReferenceEquals(tex, null))
            {
                SetLayerActive(node, false);
                return;
            }

            ApplyLayerVisual(node, tex, tint, pose.Alpha, pose.CenterX, pose.CenterY, pose.Width, pose.Height, pose.RotationDeg);
        }

        private void ApplyLayerVisual(
            LayerNode node,
            Texture tex,
            Color tint,
            float alpha,
            float cx,
            float cy,
            float w,
            float h,
            float rotDeg)
        {
            if (!ReferenceEquals(node.AssignedTex, tex))
            {
                SetRawImageTextureSafe(node.RawImage, tex);
                node.AssignedTex = tex;
            }

            float effectiveAlpha = ReferenceEquals(_canvasGroupComp, null) ? alpha * _masterOpacity : alpha;
            Color targetColor = new Color(tint.r, tint.g, tint.b, effectiveAlpha);
            ApplyLayerColorIfChanged(node, targetColor);
            ApplyRectPoseSafe(node.Rect, cx, cy, w, h, rotDeg);
            SetLayerActive(node, true);
        }

        private static void ApplyLayerColorIfChanged(LayerNode node, Color targetColor)
        {
            if (node.HasAssignedColor
                && Math.Abs(node.AssignedColor.r - targetColor.r) <= 0.002f
                && Math.Abs(node.AssignedColor.g - targetColor.g) <= 0.002f
                && Math.Abs(node.AssignedColor.b - targetColor.b) <= 0.002f
                && Math.Abs(node.AssignedColor.a - targetColor.a) <= 0.002f)
            {
                return;
            }

            SetRawImageColorSafe(node.RawImage, targetColor);
            node.AssignedColor = targetColor;
            node.HasAssignedColor = true;
        }

        private static void SetLayerActive(LayerNode node, bool active)
        {
            if (node == null || node.Active == active)
                return;

            SetGameObjectActiveSafe(node.Go, active);
            node.Active = active;
        }

        private void ClearAllLayerTextures()
        {
            ClearSingleLayer(_bgLayer);
            ClearSingleLayer(_charLumLayer);
            ClearSingleLayer(_glassLumLayer);
            ClearSingleLayer(_glassBannerLayer);
            ClearSingleLayer(_glassKiraLayer);
            ClearSingleLayer(_charShadowLayer);
            ClearSingleLayer(_whiteFlashLayer);
            ClearSingleLayer(_charPortraitLayer);
            ClearSingleLayer(_frag001Layer);
            ClearSingleLayer(_frag002Layer);
            for (int i = 0; i < _sparkles.Length; i++)
            {
                ClearSingleLayer(_sparkles[i]);
                _sparkles[i] = null;
            }
            for (int i = 0; i < _witchFires.Length; i++)
            {
                ClearSingleLayer(_witchFires[i]);
                _witchFires[i] = null;
            }
            for (int i = 0; i < _witchGlows.Length; i++)
            {
                ClearSingleLayer(_witchGlows[i]);
                _witchGlows[i] = null;
            }
            for (int i = 0; i < _witchButterflies.Length; i++)
            {
                ClearSingleLayer(_witchButterflies[i]);
                _witchButterflies[i] = null;
            }
            _witchFireRootGo = null;
            _witchFireRootRect = null;
            _witchGlowRootGo = null;
            _witchGlowRootRect = null;
            _witchButterflyRootGo = null;
            _witchButterflyRootRect = null;
            _witchLayersCreated = false;
            _witchContainersActive = false;
            _bgLayer = null;
            _charLumLayer = null;
            _glassLumLayer = null;
            _glassBannerLayer = null;
            _glassKiraLayer = null;
            _charShadowLayer = null;
            _whiteFlashLayer = null;
            _charPortraitLayer = null;
            _frag001Layer = null;
            _frag002Layer = null;
        }

        private static void ClearSingleLayer(LayerNode node)
        {
            if (node == null || ReferenceEquals(node.RawImage, null))
                return;
            try { SetRawImageTextureSafe(node.RawImage, null); } catch { }
            node.AssignedTex = null;
        }

        private void DestroyCanvasOnly()
        {
            ClearAllLayerTextures();

            RectTransform toDestroy = _canvasRect;
            _canvasHandle = null;
            _canvasRect = null;
            _rootGroupGo = null;
            _canvasGroupComp = null;
            _rootVisible = false;
            _lastOpacity = -1f;

            if (!ReferenceEquals(toDestroy, null))
            {
                try { DestroyCanvasRectSafe(toDestroy); } catch { }
            }
        }

        private void UnloadAllTextures()
        {
            if (_textures.Count == 0)
                return;

            foreach (KeyValuePair<string, NTexture> kv in _textures)
            {
                if (kv.Value != null)
                {
                    try { UnloadNTextureSafe(kv.Value); } catch { }
                }
            }
            _textures.Clear();
        }

        private void EnsureReflectionTypes()
        {
            if (s_reflectionAttempted)
                return;

            s_reflectionAttempted = true;
            s_rawImageType = RuntimeAssemblyService.FindType("UnityEngine.UI.RawImage");
            if (s_rawImageType != null)
            {
                s_rawTextureProp = RuntimeAssemblyService.FindProperty(s_rawImageType, "texture");
                s_rawColorProp = RuntimeAssemblyService.FindProperty(s_rawImageType, "color");
                s_rawColorSetter = s_rawColorProp != null ? s_rawColorProp.GetSetMethod(false) : null;
                s_rawRaycastProp = RuntimeAssemblyService.FindProperty(s_rawImageType, "raycastTarget");
            }

            s_canvasGroupType = RuntimeAssemblyService.FindType("UnityEngine.CanvasGroup");
            if (s_canvasGroupType != null)
            {
                s_cgAlphaProp = RuntimeAssemblyService.FindProperty(s_canvasGroupType, "alpha");
                s_cgInteractableProp = RuntimeAssemblyService.FindProperty(s_canvasGroupType, "interactable");
                s_cgBlocksRaycastsProp = RuntimeAssemblyService.FindProperty(s_canvasGroupType, "blocksRaycasts");
            }

            s_graphicRaycasterType = RuntimeAssemblyService.FindType("UnityEngine.UI.GraphicRaycaster");

            if ((s_rawImageType == null || s_rawTextureProp == null || s_rawColorProp == null) && !_reflectionWarned)
            {
                _reflectionWarned = true;
                _log?.Warn("未能解析 UnityEngine.UI.RawImage 渲染组件类型或属性，论破浮层渲染已安全停用（热重载配置后可重试）。");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CheckCanvasAliveSafe(WidgetHandle canvasHandle, RectTransform canvasRect, GameObject rootGroupGo)
        {
            return canvasHandle != null
                && canvasHandle.IsAlive
                && canvasRect != null
                && rootGroupGo != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsNTextureAliveSafe(NTexture tex)
        {
            return tex != null && tex.nativeTexture != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Texture ReadNativeTextureSafe(NTexture tex)
        {
            if (tex == null)
                return null;
            Texture nativeTex = tex.nativeTexture;
            return nativeTex != null ? nativeTex : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static NTexture CreateNTextureSafe(byte[] bytes, string name)
        {
            return AssetGateway.CreateNTexture(bytes, name, false, true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UnloadNTextureSafe(NTexture tex)
        {
            if (tex == null)
                return;

            Texture nativeTex = tex.nativeTexture;
            Texture alphaTex = tex.alphaTexture;
            tex.Dispose();

            if (nativeTex != null)
            {
                UnityEngine.Object.Destroy(nativeTex);
            }
            if (alphaTex != null && !ReferenceEquals(alphaTex, nativeTex))
            {
                UnityEngine.Object.Destroy(alphaTex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CreateCanvasCoreSafe(
            int sortingOrder,
            float opacity,
            out WidgetHandle canvasHandle,
            out RectTransform canvasRect,
            out GameObject rootGroupGo,
            out RectTransform rootGroupRect,
            out object canvasGroup)
        {
            canvasHandle = null;
            canvasRect = null;
            rootGroupGo = null;
            rootGroupRect = null;
            canvasGroup = null;

            WidgetHandle canvas = WidgetService.Canvas(CanvasObjectName, sortingOrder, persist: true);
            if (canvas == null || !canvas.IsAlive || canvas.Rect == null)
                return false;

            RectTransform cRect = canvas.Rect;
            GameObject canvasGo = cRect.gameObject;
            if (canvasGo != null)
            {
                if (s_graphicRaycasterType != null)
                {
                    Component raycaster = canvasGo.GetComponent(s_graphicRaycasterType);
                    if (raycaster != null)
                    {
                        UnityEngine.Object.Destroy(raycaster);
                    }
                }

                if (s_canvasGroupType != null)
                {
                    Component cg = canvasGo.GetComponent(s_canvasGroupType) ?? canvasGo.AddComponent(s_canvasGroupType);
                    if (cg != null)
                    {
                        s_cgInteractableProp?.SetValue(cg, false, null);
                        s_cgBlocksRaycastsProp?.SetValue(cg, false, null);
                        s_cgAlphaProp?.SetValue(cg, opacity, null);
                        canvasGroup = cg;
                    }
                }
            }

            GameObject rootGo = new GameObject("CutInRoot", typeof(RectTransform));
            RectTransform rootRt = rootGo.GetComponent<RectTransform>();
            rootRt.SetParent(cRect, false);
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;
            rootRt.localScale = Vector3.one;
            rootRt.localEulerAngles = Vector3.zero;
            rootGo.SetActive(false);

            canvasHandle = canvas;
            canvasRect = cRect;
            rootGroupGo = rootGo;
            rootGroupRect = rootRt;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool AreWitchContainersAliveSafe(
            GameObject fireGo,
            RectTransform fireRect,
            GameObject glowGo,
            RectTransform glowRect,
            GameObject butterflyGo,
            RectTransform butterflyRect)
        {
            return fireGo != null
                && fireRect != null
                && glowGo != null
                && glowRect != null
                && butterflyGo != null
                && butterflyRect != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CreateContainerSafe(
            RectTransform parent,
            string name,
            out GameObject go,
            out RectTransform rt)
        {
            go = null;
            rt = null;
            if (parent == null)
                return false;

            GameObject obj = new GameObject(name, typeof(RectTransform));
            RectTransform rect = obj.GetComponent<RectTransform>();
            if (rect == null)
            {
                UnityEngine.Object.Destroy(obj);
                return false;
            }

            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
            rect.localEulerAngles = Vector3.zero;
            obj.SetActive(false);

            go = obj;
            rt = rect;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CreateLayerObjectSafe(
            RectTransform parent,
            string name,
            bool stretchFullscreen,
            out GameObject go,
            out RectTransform rt,
            out object rawImage)
        {
            go = null;
            rt = null;
            rawImage = null;
            if (parent == null || s_rawImageType == null)
                return false;

            GameObject obj = new GameObject(name, typeof(RectTransform));
            RectTransform rect = obj.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            if (stretchFullscreen)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
            }
            else
            {
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = Vector2.zero;
                rect.sizeDelta = Vector2.zero;
            }
            rect.localScale = Vector3.one;
            rect.localEulerAngles = Vector3.zero;

            Component raw = obj.AddComponent(s_rawImageType);
            if (raw == null)
            {
                UnityEngine.Object.Destroy(obj);
                return false;
            }

            s_rawRaycastProp?.SetValue(raw, false, null);
            s_rawColorProp?.SetValue(raw, Color.clear, null);
            obj.SetActive(false);

            go = obj;
            rt = rect;
            rawImage = raw;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DestroyCanvasRectSafe(RectTransform canvasRect)
        {
            if (canvasRect == null)
                return;
            WidgetService.Destroy(canvasRect);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetGameObjectActiveSafe(GameObject go, bool active)
        {
            if (go == null)
                return;
            go.SetActive(active);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetRawImageTextureSafe(object rawImage, Texture tex)
        {
            UnityEngine.Object rawObj = rawImage as UnityEngine.Object;
            if (rawObj == null || s_rawTextureProp == null)
                return;
            s_rawTextureProp.SetValue(rawImage, tex, null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetRawImageColorSafe(object rawImage, Color color)
        {
            UnityEngine.Object rawObj = rawImage as UnityEngine.Object;
            if (rawObj == null)
                return;

            if (s_rawColorSetter != null)
            {
                InvokeSingleArg(s_rawColorSetter, rawImage, color);
                return;
            }

            if (s_rawColorProp != null)
            {
                s_rawColorProp.SetValue(rawImage, color, null);
            }
        }

        private static void InvokeSingleArg(MethodInfo setter, object target, object value)
        {
            s_singleArgBuffer[0] = value;
            try
            {
                setter.Invoke(target, s_singleArgBuffer);
            }
            finally
            {
                s_singleArgBuffer[0] = null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyRectPoseSafe(RectTransform rt, float cx, float cy, float w, float h, float rotDeg)
        {
            if (rt == null)
                return;
            rt.anchoredPosition = new Vector2(cx, cy);
            rt.sizeDelta = new Vector2(w, h);
            rt.localEulerAngles = new Vector3(0f, 0f, rotDeg);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyCanvasGroupAlphaSafe(object canvasGroup, float opacity)
        {
            UnityEngine.Object cgObj = canvasGroup as UnityEngine.Object;
            if (cgObj == null || s_cgAlphaProp == null)
                return;
            s_cgAlphaProp.SetValue(canvasGroup, opacity, null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadViewportSizeSafe(RectTransform canvasRect, out float width, out float height)
        {
            width = 0f;
            height = 0f;
            if (canvasRect == null)
                return false;

            Rect r = canvasRect.rect;
            width = r.width;
            height = r.height;
            return width > 1f && height > 1f;
        }
    }
}
