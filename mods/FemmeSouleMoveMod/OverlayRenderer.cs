using System;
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

namespace FemmeSouleMoveMod
{
    internal enum EnsureReadyResult
    {
        Ready = 0,
        WaitingForHost = 1,
        AssetFailed = 2
    }

    /// <summary>
    /// 独立 ScreenSpaceOverlay 穿透浮层渲染器：
    /// - 通过 WidgetService.Canvas(..., persist: true) 创建跨场景保留的独立 Canvas（自带 CanvasScaler 1920×1080 缩放适配），
    ///   并主动移除其默认挂载的 GraphicRaycaster，同时将 RawImage.raycastTarget 与 CanvasGroup.blocksRaycasts 全部置为 false，
    ///   实现物理级零射线遍历、零鼠标拦截；
    /// - 子节点在创建时默认隐藏，待 Canvas 完成首次布局（canvasRect.rect 有效）并写入真实位姿后再显示，避免多分辨率首帧错位闪现；
    /// - 通过 AssetGateway.CreateNTexture 加载内置高清透明 PNG，卸载时显式销毁底层原生 Texture2D 杜绝显存泄漏；
    /// - 全部直接触碰 Unity ECall 与 UnityEngine.Object 判空的方法均标注 [MethodImpl(MethodImplOptions.NoInlining)]，
    ///   不与 try/catch 共处同一方法，严格满足 HybridCLR 红线。
    /// </summary>
    internal sealed class OverlayRenderer : IDisposable
    {
        private const string CanvasObjectName = "Cesium_FemmeSouleMove_Canvas";
        private const string SpriteObjectName = "FemmeSoule_Sprite";

        private static bool s_reflectionInitialized;
        private static Type s_rawImageType;
        private static PropertyInfo s_rawTextureProp;
        private static PropertyInfo s_rawColorProp;
        private static PropertyInfo s_rawRaycastProp;
        private static Type s_canvasGroupType;
        private static PropertyInfo s_cgAlphaProp;
        private static PropertyInfo s_cgInteractableProp;
        private static PropertyInfo s_cgBlocksRaycastsProp;
        private static Type s_graphicRaycasterType;

        private readonly ModLogger _log;
        private WidgetHandle _canvasHandle;
        private RectTransform _canvasRect;
        private GameObject _spriteGo;
        private RectTransform _spriteRect;
        private object _rawImageComp;
        private object _canvasGroupComp;
        private NTexture _nTexture;

        private string _failedSpritePath;
        private bool _spriteVisible;
        private int _textureWidth;
        private int _textureHeight;
        private float _lastOpacity = -1f;

        public OverlayRenderer(ModLogger log)
        {
            _log = log;
        }

        public bool IsReady
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            get => CheckOverlayAliveSafe(_canvasHandle, _spriteRect, _rawImageComp, _nTexture);
        }

        public int TextureWidth => _textureWidth;
        public int TextureHeight => _textureHeight;

        public void ResetFailureState()
        {
            _failedSpritePath = null;
        }

        public EnsureReadyResult EnsureReady(string modDir, ModConfigModel cfg)
        {
            if (cfg == null)
                return EnsureReadyResult.AssetFailed;

            if (!WidgetService.IsAvailable)
                return EnsureReadyResult.WaitingForHost;

            EnsureReflectionTypes();
            if (s_rawImageType == null || s_rawTextureProp == null)
                return EnsureReadyResult.WaitingForHost;

            string spritePath = ResolveSpritePath(modDir);
            if (!string.IsNullOrEmpty(_failedSpritePath)
                && string.Equals(_failedSpritePath, spritePath, StringComparison.OrdinalIgnoreCase))
            {
                return EnsureReadyResult.AssetFailed;
            }

            if (!IsNTextureAliveSafe(_nTexture))
            {
                if (!LoadSpriteTexture(spritePath))
                {
                    Dispose();
                    _failedSpritePath = spritePath;
                    return EnsureReadyResult.AssetFailed;
                }
                _failedSpritePath = null;
            }

            if (!IsReady)
            {
                DestroyCanvasOnly();
                if (!CreateOverlayObjects(cfg))
                    return EnsureReadyResult.WaitingForHost;
            }

            ApplyVisualSettings(cfg);
            return IsReady ? EnsureReadyResult.Ready : EnsureReadyResult.WaitingForHost;
        }

        public bool TryGetViewportSize(out float width, out float height)
        {
            width = 0f;
            height = 0f;
            if (!IsReady)
                return false;

            try
            {
                return ReadViewportSizeSafe(_canvasRect, out width, out height);
            }
            catch
            {
                return false;
            }
        }

        public bool TryGetPointerCanvasPosition(float canvasWidth, float canvasHeight, out float pointerX, out float pointerY)
        {
            pointerX = 0f;
            pointerY = 0f;
            try
            {
                return ReadPointerCanvasPositionSafe(canvasWidth, canvasHeight, out pointerX, out pointerY);
            }
            catch
            {
                return false;
            }
        }

        public void ApplyTransform(
            float x,
            float y,
            float width,
            float height,
            float rotationDeg,
            float scaleX,
            float scaleY,
            bool flipX)
        {
            if (!IsReady)
                return;

            ApplySpriteTransformSafe(_spriteRect, x, y, width, height, rotationDeg, scaleX, scaleY, flipX);

            if (!_spriteVisible)
            {
                SetGameObjectActiveSafe(_spriteGo, true);
                _spriteVisible = true;
            }
        }

        public void ApplyVisualSettings(ModConfigModel cfg)
        {
            if (cfg == null || !IsReady)
                return;

            if (Math.Abs(cfg.Opacity - _lastOpacity) > 0.001f)
            {
                ApplyOpacitySafe(_canvasGroupComp, _rawImageComp, cfg.Opacity);
                _lastOpacity = cfg.Opacity;
            }
        }

        public void Dispose()
        {
            DestroyCanvasOnly();
            UnloadTextureOnly();
        }

        private static string ResolveSpritePath(string modDir)
        {
            string root = !string.IsNullOrEmpty(modDir)
                ? modDir
                : SdkPath.GetModDirectory("FemmeSouleMoveMod");
            return SdkPath.Combine(root, "data", ModConfigModel.InternalSpriteFile);
        }

        private bool LoadSpriteTexture(string spritePath)
        {
            if (string.IsNullOrEmpty(spritePath) || !File.Exists(spritePath))
            {
                _log?.Warn("未找到贴图文件（已暂停显示）：" + spritePath);
                return false;
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(spritePath);
            }
            catch (Exception ex)
            {
                _log?.Warn("读取贴图文件失败（已暂停显示）：" + ex.Message);
                return false;
            }

            if (bytes == null || bytes.Length == 0)
            {
                _log?.Warn("贴图文件为空（已暂停显示）：" + spritePath);
                return false;
            }

            NTexture newTex;
            try
            {
                newTex = CreateNTextureSafe(bytes);
            }
            catch (Exception ex)
            {
                _log?.Warn("解码贴图失败（已暂停显示）：" + ex.Message);
                return false;
            }

            if (!IsNTextureAliveSafe(newTex))
            {
                _log?.Warn("创建纹理返回空对象（已暂停显示）：" + spritePath);
                return false;
            }

            if (!ReferenceEquals(_rawImageComp, null))
            {
                ClearRawImageTextureSafe(_rawImageComp);
            }
            UnloadTextureOnly();

            _nTexture = newTex;
            _textureWidth = Math.Max(1, newTex.width);
            _textureHeight = Math.Max(1, newTex.height);
            return true;
        }

        private bool CreateOverlayObjects(ModConfigModel cfg)
        {
            try
            {
                if (!CreateOverlayCoreSafe(
                    ModConfigModel.InternalSortingOrder,
                    cfg.Opacity,
                    _nTexture,
                    out WidgetHandle canvasHandle,
                    out RectTransform canvasRect,
                    out GameObject spriteGo,
                    out RectTransform spriteRect,
                    out object rawImage,
                    out object canvasGroup))
                {
                    return false;
                }

                _canvasHandle = canvasHandle;
                _canvasRect = canvasRect;
                _spriteGo = spriteGo;
                _spriteRect = spriteRect;
                _rawImageComp = rawImage;
                _canvasGroupComp = canvasGroup;
                _spriteVisible = false;
                _lastOpacity = cfg.Opacity;
                return true;
            }
            catch (Exception ex)
            {
                _log?.Warn("创建巡边浮层失败：" + ex.Message);
                DestroyCanvasOnly();
                return false;
            }
        }

        private void DestroyCanvasOnly()
        {
            object rawToClear = _rawImageComp;
            RectTransform toDestroy = _canvasRect;

            _canvasHandle = null;
            _canvasRect = null;
            _spriteGo = null;
            _spriteRect = null;
            _rawImageComp = null;
            _canvasGroupComp = null;
            _spriteVisible = false;
            _lastOpacity = -1f;

            if (!ReferenceEquals(rawToClear, null))
            {
                try { ClearRawImageTextureSafe(rawToClear); } catch { }
            }

            if (!ReferenceEquals(toDestroy, null))
            {
                try { DestroyCanvasRectSafe(toDestroy); } catch { }
            }
        }

        private void UnloadTextureOnly()
        {
            NTexture tex = _nTexture;
            _nTexture = null;
            _textureWidth = 0;
            _textureHeight = 0;
            if (!ReferenceEquals(tex, null))
            {
                try { UnloadNTextureSafe(tex); } catch { }
            }
        }

        private static void EnsureReflectionTypes()
        {
            if (s_reflectionInitialized)
                return;

            s_rawImageType = RuntimeAssemblyService.FindType("UnityEngine.UI.RawImage");
            if (s_rawImageType != null)
            {
                s_rawTextureProp = RuntimeAssemblyService.FindProperty(s_rawImageType, "texture");
                s_rawColorProp = RuntimeAssemblyService.FindProperty(s_rawImageType, "color");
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

            // 仅当核心渲染类型成功解析后才锁定初始化，避免早期调用永久失败
            if (s_rawImageType != null && s_rawTextureProp != null)
            {
                s_reflectionInitialized = true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CheckOverlayAliveSafe(
            WidgetHandle canvasHandle,
            RectTransform spriteRect,
            object rawImageComp,
            NTexture nTexture)
        {
            if (canvasHandle == null || !canvasHandle.IsAlive)
                return false;
            if (spriteRect == null)
                return false;
            UnityEngine.Object rawObj = rawImageComp as UnityEngine.Object;
            if (rawObj == null)
                return false;
            return nTexture != null && nTexture.nativeTexture != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsNTextureAliveSafe(NTexture tex)
        {
            return tex != null && tex.nativeTexture != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static NTexture CreateNTextureSafe(byte[] bytes)
        {
            return AssetGateway.CreateNTexture(bytes, "FemmeSouleMove_Sprite", false, true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UnloadNTextureSafe(NTexture tex)
        {
            if (tex == null)
                return;

            // AssetGateway.CreateNTexture 默认 DestroyMethod.None，NTexture.Dispose 不会销毁底层原生 Texture2D，
            // 需先取出纹理句柄，清理 FairyGUI 侧引用后再显式 Destroy 释放显存。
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
        private static bool CreateOverlayCoreSafe(
            int sortingOrder,
            float opacity,
            NTexture nTexture,
            out WidgetHandle canvasHandle,
            out RectTransform canvasRect,
            out GameObject spriteGo,
            out RectTransform spriteRect,
            out object rawImage,
            out object canvasGroup)
        {
            canvasHandle = null;
            canvasRect = null;
            spriteGo = null;
            spriteRect = null;
            rawImage = null;
            canvasGroup = null;

            if (nTexture == null || nTexture.nativeTexture == null)
                return false;

            WidgetHandle canvas = WidgetService.Canvas(CanvasObjectName, sortingOrder, persist: true);
            if (canvas == null || !canvas.IsAlive || canvas.Rect == null)
                return false;

            RectTransform cRect = canvas.Rect;
            GameObject canvasGo = cRect.gameObject;
            if (canvasGo != null)
            {
                // 移除 WidgetService.Canvas 默认附加的 GraphicRaycaster，避免高 sortingOrder 参与每帧射线遍历
                if (s_graphicRaycasterType != null)
                {
                    Component raycaster = canvasGo.GetComponent(s_graphicRaycasterType);
                    if (raycaster != null)
                    {
                        UnityEngine.Object.Destroy(raycaster);
                    }
                }

                // 在 Canvas 根节点同时保留 CanvasGroup(blocksRaycasts=false, interactable=false) 作为双重穿透与整体透明度控制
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

            GameObject go = new GameObject(SpriteObjectName, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(cRect, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = Vector2.zero;
            rt.localScale = Vector3.one;
            rt.localEulerAngles = Vector3.zero;

            Component raw = go.AddComponent(s_rawImageType);
            if (raw == null)
            {
                UnityEngine.Object.Destroy(go);
                WidgetService.Destroy(cRect);
                return false;
            }

            s_rawRaycastProp?.SetValue(raw, false, null);
            s_rawTextureProp?.SetValue(raw, nTexture.nativeTexture, null);
            s_rawColorProp?.SetValue(raw, canvasGroup != null ? Color.white : new Color(1f, 1f, 1f, opacity), null);

            // 创建时先保持隐藏，等首次拿到有效 canvasRect.rect 并定位后再激活，避免首帧闪现默认 100×100
            go.SetActive(false);

            canvasHandle = canvas;
            canvasRect = cRect;
            spriteGo = go;
            spriteRect = rt;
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
        private static void ClearRawImageTextureSafe(object rawImage)
        {
            UnityEngine.Object rawObj = rawImage as UnityEngine.Object;
            if (rawObj == null || s_rawTextureProp == null)
                return;
            s_rawTextureProp.SetValue(rawImage, null, null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadViewportSizeSafe(RectTransform canvasRect, out float width, out float height)
        {
            width = 0f;
            height = 0f;
            if (canvasRect == null)
                return false;

            // WidgetService.Canvas 挂载 ScaleWithScreenSize，严格使用 Canvas 虚拟尺寸，不混用物理 Screen.width/height
            Rect r = canvasRect.rect;
            width = r.width;
            height = r.height;
            return width > 1f && height > 1f;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadPointerCanvasPositionSafe(
            float canvasWidth,
            float canvasHeight,
            out float pointerX,
            out float pointerY)
        {
            pointerX = 0f;
            pointerY = 0f;
            if (canvasWidth <= 1f || canvasHeight <= 1f)
                return false;

            if (!Application.isFocused)
                return false;

            Stage stage = Stage.inst;
            if (stage == null)
                return false;

            if (Stage.touchScreen && stage.touchCount <= 0)
                return false;

            float stageW = stage.width;
            float stageH = stage.height;
            if (stageW <= 1f || stageH <= 1f)
                return false;

            Vector2 pos = stage.touchPosition;
            if (float.IsNaN(pos.x) || float.IsNaN(pos.y)
                || pos.x < 0f || pos.x > stageW
                || pos.y < 0f || pos.y > stageH)
            {
                return false;
            }

            // FairyGUI.Stage.touchPosition 原点在左上角（Y 向下），转换为与 uGUI Canvas 一致的左下角原点（Y 向上）
            pointerX = (pos.x / stageW) * canvasWidth;
            pointerY = (1f - (pos.y / stageH)) * canvasHeight;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplySpriteTransformSafe(
            RectTransform rt,
            float x,
            float y,
            float width,
            float height,
            float rotationDeg,
            float scaleX,
            float scaleY,
            bool flipX)
        {
            if (rt == null)
                return;

            float signedScaleX = flipX ? -Math.Abs(scaleX) : Math.Abs(scaleX);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = new Vector2(x, y);
            rt.localScale = new Vector3(signedScaleX, scaleY, 1f);
            rt.localEulerAngles = new Vector3(0f, 0f, rotationDeg);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyOpacitySafe(object canvasGroup, object rawImage, float opacity)
        {
            UnityEngine.Object cgObj = canvasGroup as UnityEngine.Object;
            if (cgObj != null && s_cgAlphaProp != null)
            {
                s_cgAlphaProp.SetValue(canvasGroup, opacity, null);
                return;
            }
            UnityEngine.Object rawObj = rawImage as UnityEngine.Object;
            if (rawObj != null && s_rawColorProp != null)
            {
                s_rawColorProp.SetValue(rawImage, new Color(1f, 1f, 1f, opacity), null);
            }
        }
    }
}
