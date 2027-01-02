using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using CesiumLoader.SDK.Logging;
using Core.Scene;
using Core.Unit;
using FairyGUI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityBlendMode = UnityEngine.Rendering.BlendMode;

namespace DyingMessageMod
{
    /// <summary>
    /// 棋盘动态陷阱地块双级光环呈现器（红色 Lethal 致死 / 橙色 Warning 扣血，不含地图原生 LandType 地块）：
    /// - 对齐游戏原生地块 hover 表现（不含竖直光柱与粒子）：在命中预警的动态陷阱 UnitLand 上方微悬一层独立 3D 贴地 Quad，
    ///   贴上程序化 128×128 圆形 SDF 贴图（外包荧光光环 + 圆盘内部半透明罩），按 PlatformFrame.StampRenderer.bounds 自动对齐圆盘尺寸；
    /// - 严格旁路零侵入：不修改原版 UnitLand / PlatformFrame / Summon 任何材质与子物体树，红/橙切换原地替换共享材质；
    /// - 若运行环境缺少可用透明 3D Shader，自动无缝降级为同色 2D FairyGUI 屏幕投影圆形光环。
    /// </summary>
    internal sealed class BoardTrapLandRedPresenter
    {
        private const string RootObjectName = "__DyingMessage_TrapLandRoot";
        private const string QuadPrefix = "__DyingMessage_TrapLand_";
        private const string FallbackLayerName = "__DyingMessage_TrapLandFallbackLayer";

        private const float SurfaceHoverOffsetY = 0.035f;
        private const float DefaultDiscRadiusWorld = 0.68f;
        private const float MinDiscRadiusWorld = 0.25f;
        private const float MaxDiscRadiusWorld = 2.60f;
        private const float PositionEpsilonSq = 0.0004f;
        private const float ScaleEpsilon = 0.005f;
        private const float FallbackMinDiameterPx = 44f;
        private const float FallbackMaxDiameterPx = 280f;

        private const BindingFlags AnyInstance = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

        private static readonly PropertyInfo PropUnitLandPlatformFrame =
            typeof(UnitLand).GetProperty("_PlatformFrame", AnyInstance);

        private static readonly FieldInfo FieldPlatformStamp =
            typeof(PlatformFrame).GetField("Stamp", AnyInstance);

        private static readonly FieldInfo FieldPlatformPolySurface =
            typeof(PlatformFrame).GetField("PolySurface", AnyInstance);

        private sealed class LandOverlaySlot
        {
            public int LandId;
            public UnitLand Land;
            public GameObject QuadGo;
            public AlertSeverity AppliedSeverity;
            public Vector3 LastWorldCenter;
            public float LastDiscRadius;
            public float LastQuadHalfWorld;
            public int LastLayer;
            public GImage FallbackImage;
            public float LastFallbackSize;
        }

        private readonly ModLogger _log;
        private readonly Dictionary<int, LandOverlaySlot> _slots = new Dictionary<int, LandOverlaySlot>();
        private readonly List<int> _staleIdsScratch = new List<int>();

        private GameObject _rootGo;
        private GComponent _fallbackLayer;

        private Texture2D _redRadialTexture;
        private Texture2D _orangeRadialTexture;
        private Mesh _sharedQuadMesh;
        private Material _red3DMaterial;
        private Material _orange3DMaterial;
        private NTexture _redFallbackNTexture;
        private NTexture _orangeFallbackNTexture;
        private bool _resourcesAttempted;
        private bool _resourcesReady;
        private bool _use3DMode;
        private bool _fallbackLogged;

        public BoardTrapLandRedPresenter(ModLogger log)
        {
            _log = log;
        }

        public bool HasAnyFallbackActive => !_use3DMode && _slots.Count > 0;

        public void Sync(
            Dictionary<int, UnitLand> trapLandUnits,
            LethalEvaluationResult result)
        {
            if (trapLandUnits == null || result == null || !result.HasAnyLandAlerts)
            {
                if (_slots.Count > 0)
                {
                    ClearAll();
                }
                return;
            }

            EnsureSharedResources();
            if (!_resourcesReady)
            {
                if (_slots.Count > 0)
                {
                    ClearAll();
                }
                return;
            }

            // 1) 移除不再告警、已销毁或引用已更换的地块光环
            if (_slots.Count > 0)
            {
                _staleIdsScratch.Clear();
                foreach (KeyValuePair<int, LandOverlaySlot> kv in _slots)
                {
                    UnitLand curLand = null;
                    bool keep = result.GetLandSeverity(kv.Key) != AlertSeverity.None &&
                                trapLandUnits.TryGetValue(kv.Key, out curLand) &&
                                IsUnityObjectAliveSafe(curLand) &&
                                !curLand.Disable &&
                                ReferenceEquals(curLand, kv.Value.Land);
                    if (!keep)
                    {
                        _staleIdsScratch.Add(kv.Key);
                    }
                }

                for (int i = 0; i < _staleIdsScratch.Count; i++)
                {
                    int staleId = _staleIdsScratch[i];
                    if (_slots.TryGetValue(staleId, out LandOverlaySlot slot))
                    {
                        DisposeSlot(slot);
                        _slots.Remove(staleId);
                    }
                }
                _staleIdsScratch.Clear();
            }

            // 2) 为所有命中红（致死）或橙（扣血）的动态陷阱地块创建或同步光环
            SyncSeverityLands(trapLandUnits, result.LethalLandIds, AlertSeverity.Lethal);
            SyncSeverityLands(trapLandUnits, result.WarningLandIds, AlertSeverity.Warning);

            if (_slots.Count == 0)
            {
                DestroyContainersOnly();
            }
        }

        private void SyncSeverityLands(
            Dictionary<int, UnitLand> trapLandUnits,
            HashSet<int> landIds,
            AlertSeverity severity)
        {
            if (landIds == null || landIds.Count == 0)
                return;

            foreach (int landId in landIds)
            {
                if (!trapLandUnits.TryGetValue(landId, out UnitLand land) ||
                    !IsUnityObjectAliveSafe(land) ||
                    land.Disable)
                {
                    continue;
                }

                if (!_slots.TryGetValue(landId, out LandOverlaySlot slot))
                {
                    slot = new LandOverlaySlot
                    {
                        LandId = landId,
                        Land = land,
                        AppliedSeverity = AlertSeverity.None,
                        LastLayer = -1,
                    };
                    _slots[landId] = slot;
                }

                if (_use3DMode)
                {
                    EnsureAndSync3DQuad(slot, severity);
                }
                else
                {
                    EnsureAndSync2DFallback(slot, severity);
                }
            }
        }

        public void RefreshFallbackProjection()
        {
            if (_use3DMode || _slots.Count == 0)
                return;

            foreach (KeyValuePair<int, LandOverlaySlot> kv in _slots)
            {
                LandOverlaySlot slot = kv.Value;
                if (slot == null || !IsUnityObjectAliveSafe(slot.Land))
                    continue;
                UpdateFallbackProjectionSafe(slot);
            }
        }

        public void ClearAll()
        {
            foreach (KeyValuePair<int, LandOverlaySlot> kv in _slots)
            {
                DisposeSlot(kv.Value);
            }
            _slots.Clear();
            _staleIdsScratch.Clear();
            DestroyContainersOnly();
        }

        public void DisposeSharedResources()
        {
            ClearAll();
            ReleaseSharedResourcesSafe();
            _resourcesReady = false;
            _resourcesAttempted = false;
            _use3DMode = false;
        }

        private void EnsureAndSync3DQuad(LandOverlaySlot slot, AlertSeverity severity)
        {
            if (!TryMeasureLandDiscSafe(slot.Land, out Vector3 worldCenter, out float discRadius, out int renderLayer))
                return;

            float quadHalfWorld = discRadius / RadialGlowTextureMath.DiscRadius;
            Material mat = Resolve3DMaterial(severity);

            if (!IsUnityObjectAliveSafe(slot.QuadGo))
            {
                EnsureRootObjectSafe();
                slot.QuadGo = CreateQuadObjectSafe(slot.LandId, renderLayer, mat);
                slot.AppliedSeverity = severity;
                slot.LastWorldCenter = new Vector3(float.NaN, float.NaN, float.NaN);
                slot.LastQuadHalfWorld = -1f;
                slot.LastLayer = renderLayer;
            }
            else if (slot.AppliedSeverity != severity)
            {
                ApplyQuadMaterialSafe(slot.QuadGo, mat);
                slot.AppliedSeverity = severity;
            }

            if (!IsUnityObjectAliveSafe(slot.QuadGo))
                return;

            slot.LastDiscRadius = discRadius;
            UpdateQuadTransformSafe(slot, worldCenter, quadHalfWorld, renderLayer);
        }

        private void EnsureAndSync2DFallback(LandOverlaySlot slot, AlertSeverity severity)
        {
            if (!TryMeasureLandDiscSafe(slot.Land, out Vector3 worldCenter, out float discRadius, out _))
                return;

            slot.LastWorldCenter = worldCenter;
            slot.LastDiscRadius = discRadius;

            EnsureFallbackLayer();
            if (_fallbackLayer == null || _fallbackLayer.isDisposed)
                return;

            NTexture targetTex = ResolveFallbackTexture(severity);
            if (targetTex == null || targetTex.disposed)
                return;

            if (slot.FallbackImage == null || slot.FallbackImage.isDisposed || slot.FallbackImage.parent != _fallbackLayer)
            {
                if (slot.FallbackImage != null && !slot.FallbackImage.isDisposed)
                {
                    slot.FallbackImage.RemoveFromParent();
                    slot.FallbackImage.Dispose();
                }

                GImage img = new GImage();
                img.name = QuadPrefix + slot.LandId;
                img.touchable = false;
                img.texture = targetTex;
                img.visible = false;
                _fallbackLayer.AddChild(img);
                slot.FallbackImage = img;
                slot.AppliedSeverity = severity;
                slot.LastFallbackSize = -1f;
            }
            else if (slot.AppliedSeverity != severity)
            {
                slot.FallbackImage.texture = targetTex;
                slot.AppliedSeverity = severity;
            }

            UpdateFallbackProjectionSafe(slot);
        }

        private Material Resolve3DMaterial(AlertSeverity severity)
        {
            return severity == AlertSeverity.Warning && IsUnityObjectAliveSafe(_orange3DMaterial)
                ? _orange3DMaterial
                : _red3DMaterial;
        }

        private NTexture ResolveFallbackTexture(AlertSeverity severity)
        {
            return severity == AlertSeverity.Warning && _orangeFallbackNTexture != null && !_orangeFallbackNTexture.disposed
                ? _orangeFallbackNTexture
                : _redFallbackNTexture;
        }

        private void EnsureFallbackLayer()
        {
            GRoot root = GRoot.inst;
            if (root == null || root.isDisposed)
                return;

            if (_fallbackLayer == null || _fallbackLayer.isDisposed || !_fallbackLayer.onStage)
            {
                GObject stale = root.GetChild(FallbackLayerName);
                if (stale != null && !stale.isDisposed)
                {
                    stale.RemoveFromParent();
                    stale.Dispose();
                }

                GComponent layer = new GComponent();
                layer.name = FallbackLayerName;
                layer.touchable = false;
                layer.opaque = false;
                layer.sortingOrder = 0;
                layer.SetXY(0f, 0f);
                layer.SetSize(root.width, root.height);
                // 与 BoardTeammateRedPresenter 统一：使用 AddChild + sortingOrder = 0，避免修改 GRoot 首索引（index 0）
                root.AddChild(layer);
                _fallbackLayer = layer;
            }
            else if (Math.Abs(_fallbackLayer.width - root.width) > 0.5f || Math.Abs(_fallbackLayer.height - root.height) > 0.5f)
            {
                _fallbackLayer.SetSize(root.width, root.height);
            }
        }

        private void DisposeSlot(LandOverlaySlot slot)
        {
            if (slot == null)
                return;

            if (!ReferenceEquals(slot.QuadGo, null))
            {
                DestroyUnityObjectSafe(slot.QuadGo);
                slot.QuadGo = null;
            }

            if (slot.FallbackImage != null)
            {
                if (!slot.FallbackImage.isDisposed)
                {
                    slot.FallbackImage.texture = null;
                    slot.FallbackImage.RemoveFromParent();
                    slot.FallbackImage.Dispose();
                }
                slot.FallbackImage = null;
            }
        }

        private void DestroyContainersOnly()
        {
            if (!ReferenceEquals(_rootGo, null))
            {
                DestroyUnityObjectSafe(_rootGo);
                _rootGo = null;
            }

            if (_fallbackLayer != null)
            {
                if (!_fallbackLayer.isDisposed)
                {
                    _fallbackLayer.RemoveFromParent();
                    _fallbackLayer.Dispose();
                }
                _fallbackLayer = null;
            }
        }

        private void EnsureSharedResources()
        {
            if (_resourcesReady)
            {
                if (AreSharedResourcesAliveSafe())
                    return;

                // 已构建的共享原生资产若在极端情况下被外部回收，先解绑清理残余句柄再允许重建一次
                DisposeSharedResources();
            }

            if (_resourcesAttempted)
                return;

            _resourcesAttempted = true;
            try
            {
                byte[] redRgba = RadialGlowTextureMath.GenerateRgba32Bytes(AlertSeverity.Lethal);
                byte[] orangeRgba = RadialGlowTextureMath.GenerateRgba32Bytes(AlertSeverity.Warning);
                BuildSharedResourcesSafe(redRgba, orangeRgba);
                _resourcesReady = AreSharedResourcesAliveSafe();
                if (!_resourcesReady)
                {
                    ReleaseSharedResourcesSafe();
                    _use3DMode = false;
                }
                else if (!_use3DMode && !_fallbackLogged)
                {
                    _fallbackLogged = true;
                    _log?.Info("陷阱地块光环未找到可用透明 3D Shader，已自动切换至 2D 屏幕投影降级模式。");
                }
            }
            catch (Exception ex)
            {
                ReleaseSharedResourcesSafe();
                _resourcesReady = false;
                _use3DMode = false;
                if (!_fallbackLogged)
                {
                    _fallbackLogged = true;
                    _log?.Warn("构建陷阱地块光环资源失败：" + ex.Message);
                }
            }
        }

        // =====================================================================
        // Unity 3D / Texture2D / Camera 隔离方法（严禁在下列方法内放置 try/catch，满足 CESIUM004）
        // =====================================================================

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void BuildSharedResourcesSafe(byte[] redRgba, byte[] orangeRgba)
        {
            // 逐项创建后即刻落字段，确保任意一步抛异常时外层 ReleaseSharedResourcesSafe 可完整回收已分配原生资源
            _redRadialTexture = CreateRadialTextureSafe(redRgba, "__DyingMessage_TrapRadialGlow_Red");
            _orangeRadialTexture = CreateRadialTextureSafe(orangeRgba, "__DyingMessage_TrapRadialGlow_Orange");

            _red3DMaterial = TryCreateTransparent3DMaterialSafe(_redRadialTexture, "Red");
            _orange3DMaterial = _red3DMaterial != null
                ? TryCreateTransparent3DMaterialSafe(_orangeRadialTexture, "Orange")
                : null;
            if (_red3DMaterial != null && _orange3DMaterial != null)
            {
                _sharedQuadMesh = CreateUnitXZQuadMeshSafe();
                _use3DMode = true;
                return;
            }

            if (_red3DMaterial != null)
            {
                UnityEngine.Object.Destroy(_red3DMaterial);
                _red3DMaterial = null;
            }
            if (_orange3DMaterial != null)
            {
                UnityEngine.Object.Destroy(_orange3DMaterial);
                _orange3DMaterial = null;
            }

            // 降级为 FairyGUI 2D 屏幕投影圆形光环
            _redFallbackNTexture = new NTexture(_redRadialTexture);
            _redFallbackNTexture.destroyMethod = DestroyMethod.None;
            _orangeFallbackNTexture = new NTexture(_orangeRadialTexture);
            _orangeFallbackNTexture.destroyMethod = DestroyMethod.None;
            _use3DMode = false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool AreSharedResourcesAliveSafe()
        {
            if (_redRadialTexture == null || _orangeRadialTexture == null)
                return false;

            if (_use3DMode)
            {
                return _red3DMaterial != null &&
                       _orange3DMaterial != null &&
                       _sharedQuadMesh != null;
            }

            return _redFallbackNTexture != null &&
                   !_redFallbackNTexture.disposed &&
                   _orangeFallbackNTexture != null &&
                   !_orangeFallbackNTexture.disposed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Texture2D CreateRadialTextureSafe(byte[] rgba, string name)
        {
            int size = RadialGlowTextureMath.TextureSize;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false);
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            tex.name = name;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            int pixelCount = size * size;
            Color32[] colors = new Color32[pixelCount];
            for (int i = 0; i < pixelCount; i++)
            {
                int o = i * 4;
                colors[i] = new Color32(rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]);
            }

            tex.SetPixels32(colors);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Material TryCreateTransparent3DMaterialSafe(Texture2D tex, string suffix)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null)
            {
                Material mat = new Material(shader);
                mat.hideFlags = HideFlags.DontUnloadUnusedAsset;
                mat.name = "__DyingMessage_TrapLandMat_Sprites_" + suffix;
                mat.mainTexture = tex;
                mat.color = Color.white;
                mat.renderQueue = 3000;
                return mat;
            }

            shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader != null)
            {
                Material mat = new Material(shader);
                mat.hideFlags = HideFlags.DontUnloadUnusedAsset;
                mat.name = "__DyingMessage_TrapLandMat_URPParticles_" + suffix;
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetInt("_SrcBlend", (int)UnityBlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityBlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.SetFloat("_Cull", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.SetTexture("_BaseMap", tex);
                mat.mainTexture = tex;
                mat.SetColor("_BaseColor", Color.white);
                mat.renderQueue = 3000;
                return mat;
            }

            shader = ShaderConfig.GetShader(ShaderConfig.imageShader);
            if (shader != null)
            {
                Material mat = new Material(shader);
                mat.hideFlags = HideFlags.DontUnloadUnusedAsset;
                mat.name = "__DyingMessage_TrapLandMat_FGUI_" + suffix;
                mat.mainTexture = tex;
                mat.SetInt(ShaderConfig.ID_BlendSrcFactor, (int)UnityBlendMode.SrcAlpha);
                mat.SetInt(ShaderConfig.ID_BlendDstFactor, (int)UnityBlendMode.OneMinusSrcAlpha);
                mat.SetInt(ShaderConfig.ID_StencilComp, (int)UnityEngine.Rendering.CompareFunction.Always);
                mat.SetInt(ShaderConfig.ID_ColorMask, 15);
                mat.renderQueue = 3000;
                return mat;
            }

            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Mesh CreateUnitXZQuadMeshSafe()
        {
            Mesh mesh = new Mesh();
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            mesh.name = "__DyingMessage_TrapLandQuadMesh";
            mesh.vertices = new Vector3[]
            {
                new Vector3(-1f, 0f, -1f),
                new Vector3( 1f, 0f, -1f),
                new Vector3( 1f, 0f,  1f),
                new Vector3(-1f, 0f,  1f),
            };
            mesh.uv = new Vector2[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f),
            };
            mesh.colors = new Color[]
            {
                Color.white,
                Color.white,
                Color.white,
                Color.white,
            };
            // Unity 左手坐标系中，自上而下俯视 XZ 平面顺时针绕序 (0,3,2) / (0,2,1) 使法线朝上 (+Y)
            mesh.triangles = new int[] { 0, 3, 2, 0, 2, 1 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void EnsureRootObjectSafe()
        {
            if (_rootGo != null)
                return;

            GameObject root = new GameObject(RootObjectName);
            root.transform.position = Vector3.zero;
            root.transform.rotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;
            _rootGo = root;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private GameObject CreateQuadObjectSafe(int landId, int layer, Material material)
        {
            GameObject go = new GameObject(QuadPrefix + landId);
            if (_rootGo != null)
            {
                go.transform.SetParent(_rootGo.transform, worldPositionStays: false);
            }
            go.layer = layer;

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = _sharedQuadMesh;

            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            return go;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyQuadMaterialSafe(GameObject quadGo, Material material)
        {
            if (quadGo == null || material == null)
                return;

            MeshRenderer mr = quadGo.GetComponent<MeshRenderer>();
            if (mr != null && !ReferenceEquals(mr.sharedMaterial, material))
            {
                mr.sharedMaterial = material;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UpdateQuadTransformSafe(
            LandOverlaySlot slot,
            Vector3 worldCenter,
            float quadHalfWorld,
            int renderLayer)
        {
            GameObject go = slot.QuadGo;
            if (go == null)
                return;

            if (slot.LastLayer != renderLayer)
            {
                go.layer = renderLayer;
                slot.LastLayer = renderLayer;
            }

            Vector3 delta = worldCenter - slot.LastWorldCenter;
            if (float.IsNaN(slot.LastWorldCenter.x) || delta.sqrMagnitude > PositionEpsilonSq)
            {
                go.transform.position = worldCenter;
                go.transform.rotation = Quaternion.identity;
                slot.LastWorldCenter = worldCenter;
            }

            if (Math.Abs(quadHalfWorld - slot.LastQuadHalfWorld) > ScaleEpsilon)
            {
                go.transform.localScale = new Vector3(quadHalfWorld, 1f, quadHalfWorld);
                slot.LastQuadHalfWorld = quadHalfWorld;
            }

            if (!go.activeSelf)
            {
                go.SetActive(true);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryMeasureLandDiscSafe(
            UnitLand land,
            out Vector3 worldCenter,
            out float discWorldRadius,
            out int renderLayer)
        {
            worldCenter = Vector3.zero;
            discWorldRadius = DefaultDiscRadiusWorld;
            renderLayer = 0;

            if (land == null || !land.gameObject.activeInHierarchy)
                return false;

            renderLayer = land.gameObject.layer;

            PlatformFrame frame = ResolvePlatformFrameSafe(land);
            if (frame != null)
            {
                GameObject stampGo = FieldPlatformStamp != null ? FieldPlatformStamp.GetValue(frame) as GameObject : null;
                if (stampGo != null && stampGo.activeInHierarchy)
                {
                    Renderer stampRenderer = stampGo.GetComponent<Renderer>();
                    if (stampRenderer != null && stampRenderer.enabled)
                    {
                        Bounds b = stampRenderer.bounds;
                        float r = Math.Max(b.extents.x, b.extents.z);
                        if (r >= MinDiscRadiusWorld && r <= MaxDiscRadiusWorld)
                        {
                            discWorldRadius = r;
                            worldCenter = new Vector3(b.center.x, b.max.y + SurfaceHoverOffsetY, b.center.z);
                            renderLayer = stampRenderer.gameObject.layer;
                            return true;
                        }
                    }
                }

                GameObject polyGo = FieldPlatformPolySurface != null ? FieldPlatformPolySurface.GetValue(frame) as GameObject : null;
                if (polyGo != null && polyGo.activeInHierarchy)
                {
                    Renderer polyRenderer = polyGo.GetComponent<Renderer>();
                    if (polyRenderer != null && polyRenderer.enabled)
                    {
                        Bounds b = polyRenderer.bounds;
                        float r = Math.Max(b.extents.x, b.extents.z);
                        if (r >= MinDiscRadiusWorld && r <= MaxDiscRadiusWorld)
                        {
                            discWorldRadius = r;
                            worldCenter = new Vector3(b.center.x, b.max.y + SurfaceHoverOffsetY, b.center.z);
                            renderLayer = polyRenderer.gameObject.layer;
                            return true;
                        }
                    }
                }
            }

            Vector3 pos = land.transform.position;
            worldCenter = new Vector3(pos.x, pos.y + SurfaceHoverOffsetY, pos.z);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static PlatformFrame ResolvePlatformFrameSafe(UnitLand land)
        {
            if (land == null)
                return null;

            if (PropUnitLandPlatformFrame != null)
            {
                PlatformFrame f = PropUnitLandPlatformFrame.GetValue(land, null) as PlatformFrame;
                if (f != null)
                    return f;
            }

            return land.GetComponentInChildren<PlatformFrame>();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Camera ResolveMainCameraSafe()
        {
            BattleSceneController bsc = BattleSceneController.inst;
            if (bsc != null && bsc.mainCamera != null)
            {
                if (bsc.mainCamera.enabled && bsc.mainCamera.gameObject.activeInHierarchy)
                    return bsc.mainCamera;
                return null;
            }
            Camera main = Camera.main;
            return main != null && main.enabled && main.gameObject.activeInHierarchy ? main : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UpdateFallbackProjectionSafe(LandOverlaySlot slot)
        {
            if (slot == null || slot.FallbackImage == null || slot.FallbackImage.isDisposed)
                return;

            Camera cam = ResolveMainCameraSafe();
            if (cam == null)
            {
                slot.FallbackImage.visible = false;
                return;
            }

            Vector3 spCenter = cam.WorldToScreenPoint(slot.LastWorldCenter);
            if (spCenter.z <= 0.05f)
            {
                slot.FallbackImage.visible = false;
                return;
            }

            // 用世界空间圆盘右边缘点投影反推 FairyGUI 逻辑像素直径，并用 GlobalToLocal 对齐宽屏/黑边缩放
            float quadHalfWorld = slot.LastDiscRadius / RadialGlowTextureMath.DiscRadius;
            Vector3 rightEdgeWorld = slot.LastWorldCenter + cam.transform.right * quadHalfWorld;
            Vector3 spEdge = cam.WorldToScreenPoint(rightEdgeWorld);

            GRoot root = GRoot.inst;
            if (root == null || root.isDisposed || Screen.width <= 0 || Screen.height <= 0)
            {
                slot.FallbackImage.visible = false;
                return;
            }

            Vector2 uiCenter = root.GlobalToLocal(new Vector2(spCenter.x, Screen.height - spCenter.y));
            Vector2 uiEdge = root.GlobalToLocal(new Vector2(spEdge.x, Screen.height - spEdge.y));
            float halfUi = Vector2.Distance(uiCenter, uiEdge);
            float diameter = Math.Max(FallbackMinDiameterPx, Math.Min(FallbackMaxDiameterPx, halfUi * 2f));

            float uiX = uiCenter.x - diameter * 0.5f;
            float uiY = uiCenter.y - diameter * 0.5f;

            if (Math.Abs(diameter - slot.LastFallbackSize) > 1.0f)
            {
                slot.FallbackImage.SetSize(diameter, diameter);
                slot.LastFallbackSize = diameter;
            }

            slot.FallbackImage.SetXY(uiX, uiY);
            if (!slot.FallbackImage.visible)
            {
                slot.FallbackImage.visible = true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ReleaseSharedResourcesSafe()
        {
            if (_redFallbackNTexture != null)
            {
                if (!_redFallbackNTexture.disposed)
                    _redFallbackNTexture.Dispose();
                _redFallbackNTexture = null;
            }

            if (_orangeFallbackNTexture != null)
            {
                if (!_orangeFallbackNTexture.disposed)
                    _orangeFallbackNTexture.Dispose();
                _orangeFallbackNTexture = null;
            }

            if (_red3DMaterial != null)
            {
                UnityEngine.Object.Destroy(_red3DMaterial);
            }
            _red3DMaterial = null;

            if (_orange3DMaterial != null)
            {
                UnityEngine.Object.Destroy(_orange3DMaterial);
            }
            _orange3DMaterial = null;

            if (_sharedQuadMesh != null)
            {
                UnityEngine.Object.Destroy(_sharedQuadMesh);
            }
            _sharedQuadMesh = null;

            if (_redRadialTexture != null)
            {
                UnityEngine.Object.Destroy(_redRadialTexture);
            }
            _redRadialTexture = null;

            if (_orangeRadialTexture != null)
            {
                UnityEngine.Object.Destroy(_orangeRadialTexture);
            }
            _orangeRadialTexture = null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DestroyUnityObjectSafe(UnityEngine.Object obj)
        {
            if (obj != null)
            {
                UnityEngine.Object.Destroy(obj);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsUnityObjectAliveSafe(UnityEngine.Object obj)
        {
            return obj != null;
        }
    }
}
