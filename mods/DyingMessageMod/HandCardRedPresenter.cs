using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using FairyGUI;
using UI;
using UnityEngine;

namespace DyingMessageMod
{
    /// <summary>
    /// 手牌与主动技能纯泛红呈现器：
    /// - 程序化生成 128×128 SDF 九宫格三层叠影纹理（~0.82 透明度锐利细 outline + 紧贴外侧深绯红近影 + 仅向外扩散暗酒红远晕 + 克制内红罩），
    ///   通过 FairyGUI GImage + scale9Grid 旁路挂在 com_Card / btn_Skill 上，不篡改原版贴图/字体/点击监听；
    /// - 致死手牌按实例所有权临时隐藏原版青白可出牌边框（effectOutline / effectOutline_Suggest_Bottom），
    ///   以赤红荧光替代青白边避免被洗白；在不再致死、归还对象池、关开关或卸载时精确还原；
    /// - 若运行环境纹理创建失败，自动降级为细线 GGraph 兜底。
    /// </summary>
    internal sealed class HandCardRedPresenter
    {
        private const string CardOverlayName = "__DyingMessage_CardRed";
        private const string SkillOverlayName = "__DyingMessage_SkillRed";
        private const float SizeEpsilon = 0.5f;
        // 以标准视觉尺寸为基准对九宫格贴图做等比缩放：
        // 即使 com_Card 本地分辨率较高（如 350px 再由 zoomOutScale=0.44 缩放），细边框与外荧光仍能保持稳定比例，
        // 且始终满足九宫格展开宽度 >= Scale9Margin*2(84px)，细荧光线精准贴合卡面外沿。
        private const float CardReferenceWidth = 160f;
        private const float SkillReferenceWidth = 105f;
        private const float MinSliceBodySpan = 42f;

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly FieldInfo FieldCardEnableUse =
            typeof(UIHandCard_Button_Card).GetField("_EnableUse", PrivateInstance);

        private static readonly FieldInfo FieldCardIsSuggest =
            typeof(UIHandCard_Button_Card).GetField("_isSuggest", PrivateInstance);

        // 兜底 GGraph 细边配色（仅当程序化纹理不可用时启用）
        private static readonly Color FallbackBorderColor = new Color(1.00f, 0.25f, 0.23f, 0.82f);
        private static readonly Color FallbackFillColor = new Color(0.86f, 0.04f, 0.08f, 0.22f);

        private sealed class OverlayEntry
        {
            public GComponent Host;
            public GObject Overlay;
            public bool UsingGlowTexture;
            public float LastW;
            public float LastH;
        }

        private sealed class SuppressedOutlineRecord
        {
            public int CardGuid;
            public GComponent ExpectedParent;
            public bool SuppressedOutline;
            public bool SuppressedSuggest;
        }

        private readonly Dictionary<GComponent, OverlayEntry> _cardOverlays = new Dictionary<GComponent, OverlayEntry>();
        private readonly HashSet<GComponent> _activeLethalCardHosts = new HashSet<GComponent>();
        private readonly List<GComponent> _staleHostsScratch = new List<GComponent>();

        private readonly Dictionary<UIHandCard_Button_Card, SuppressedOutlineRecord> _suppressedOutlines =
            new Dictionary<UIHandCard_Button_Card, SuppressedOutlineRecord>();
        private readonly HashSet<UIHandCard_Button_Card> _activeLethalCards = new HashSet<UIHandCard_Button_Card>();
        private readonly List<UIHandCard_Button_Card> _staleOutlineCardsScratch = new List<UIHandCard_Button_Card>();

        private OverlayEntry _skillOverlay;

        private NTexture _sharedGlowTexture;
        private Texture2D _sharedNativeTexture;
        private bool _glowTextureAttempted;

        public void Sync(
            List<UIHandCard_Button_Card> cardButtons,
            HashSet<int> lethalCardGuids,
            UIHandCard_Com_Skill skillCom,
            bool isSkillLethal)
        {
            SyncCards(cardButtons, lethalCardGuids);
            SyncSkill(skillCom, isSkillLethal);
        }

        public void ClearAll()
        {
            foreach (KeyValuePair<GComponent, OverlayEntry> kv in _cardOverlays)
            {
                DisposeOverlayEntry(kv.Value);
            }
            _cardOverlays.Clear();
            _activeLethalCardHosts.Clear();
            _staleHostsScratch.Clear();

            RestoreAllSuppressedOutlines();

            if (_skillOverlay != null)
            {
                DisposeOverlayEntry(_skillOverlay);
                _skillOverlay = null;
            }
        }

        public void DisposeSharedResources()
        {
            ClearAll();
            ReleaseSharedGlowTextureSafe();
            _glowTextureAttempted = false;
        }

        private void SyncCards(List<UIHandCard_Button_Card> cardButtons, HashSet<int> lethalCardGuids)
        {
            _activeLethalCardHosts.Clear();
            _activeLethalCards.Clear();

            if (cardButtons != null && lethalCardGuids != null && lethalCardGuids.Count > 0)
            {
                for (int i = 0; i < cardButtons.Count; i++)
                {
                    UIHandCard_Button_Card btn = cardButtons[i];
                    if (btn == null || btn.isDisposed || btn.IsRelease || !btn.visible || !btn.onStage)
                        continue;

                    if (btn.CardData == null || !lethalCardGuids.Contains(btn.CardData.Guid))
                        continue;

                    // 优先挂在 com_Card 上：悬停缩放 ZoomInCard/ZoomOutCard 缩放 com_Card 时红光 1:1 跟随；
                    // 若 com_Card 存在裁切则会截断外发光，此时回退挂到外层 btn
                    GComponent host = ResolveUnclippedHost(btn.com_Card, btn);
                    if (host == null || host.isDisposed)
                        continue;

                    _activeLethalCardHosts.Add(host);
                    _activeLethalCards.Add(btn);
                    EnsureCardOverlayOnHost(host);
                    SuppressNativeOutline(btn);
                }
            }

            // 清理不再致死、已隐藏或已回收回 CardPool 的手牌红罩，防止对象池串色
            if (_cardOverlays.Count > 0)
            {
                _staleHostsScratch.Clear();
                foreach (KeyValuePair<GComponent, OverlayEntry> kv in _cardOverlays)
                {
                    if (kv.Key == null || kv.Key.isDisposed || !_activeLethalCardHosts.Contains(kv.Key))
                    {
                        _staleHostsScratch.Add(kv.Key);
                    }
                }

                for (int i = 0; i < _staleHostsScratch.Count; i++)
                {
                    GComponent staleHost = _staleHostsScratch[i];
                    if (_cardOverlays.TryGetValue(staleHost, out OverlayEntry entry))
                    {
                        DisposeOverlayEntry(entry);
                        _cardOverlays.Remove(staleHost);
                    }
                }
                _staleHostsScratch.Clear();
            }

            // 单向恢复不再致死手牌的原版青白可出牌边框（绝不主动向宿主写 false，避免掐断出牌特效 Effect[23] 或污染池化复用）
            if (_suppressedOutlines.Count > 0)
            {
                _staleOutlineCardsScratch.Clear();
                foreach (KeyValuePair<UIHandCard_Button_Card, SuppressedOutlineRecord> kv in _suppressedOutlines)
                {
                    if (kv.Key == null || kv.Key.isDisposed || !_activeLethalCards.Contains(kv.Key))
                    {
                        _staleOutlineCardsScratch.Add(kv.Key);
                    }
                }

                for (int i = 0; i < _staleOutlineCardsScratch.Count; i++)
                {
                    UIHandCard_Button_Card staleBtn = _staleOutlineCardsScratch[i];
                    if (_suppressedOutlines.TryGetValue(staleBtn, out SuppressedOutlineRecord rec))
                    {
                        _suppressedOutlines.Remove(staleBtn);
                        RestoreNativeOutline(staleBtn, rec);
                    }
                }
                _staleOutlineCardsScratch.Clear();
            }
        }

        private void SuppressNativeOutline(UIHandCard_Button_Card btn)
        {
            if (btn == null || btn.isDisposed || btn.IsRelease || btn.CardData == null)
                return;

            // 仅在卡牌处于真实可用态时压制原版青白可出牌边：
            // 不可用态下 effectOutline 可能正被宿主用于播放出牌闪光 Effect[23]，不得误压制（尤其 handCardOnlyWhenUsable=false 时）
            if (!btn.draggable || !ReadCardBoolField(btn, FieldCardEnableUse, false))
                return;

            int guid = btn.CardData.Guid;
            GComponent parent = btn.parent;
            bool outlineWasVisible = IsOutlineVisualVisibleSafe(btn.effectOutline);
            bool suggestWasVisible = IsOutlineVisualVisibleSafe(btn.effectOutline_Suggest_Bottom);

            if (!outlineWasVisible && !suggestWasVisible)
            {
                // 若对象池复用了同一 btn 且换成了不同手牌/父容器，清掉旧记录防止跨牌误还原
                if (_suppressedOutlines.TryGetValue(btn, out SuppressedOutlineRecord oldRec) &&
                    (oldRec.CardGuid != guid || !ReferenceEquals(oldRec.ExpectedParent, parent)))
                {
                    _suppressedOutlines.Remove(btn);
                }
                return;
            }

            if (!_suppressedOutlines.TryGetValue(btn, out SuppressedOutlineRecord rec) ||
                rec.CardGuid != guid ||
                !ReferenceEquals(rec.ExpectedParent, parent))
            {
                rec = new SuppressedOutlineRecord
                {
                    CardGuid = guid,
                    ExpectedParent = parent,
                };
                _suppressedOutlines[btn] = rec;
            }

            if (outlineWasVisible)
            {
                SetOutlineVisualVisibleSafe(btn.effectOutline, false);
                rec.SuppressedOutline = true;
            }

            if (suggestWasVisible)
            {
                SetOutlineVisualVisibleSafe(btn.effectOutline_Suggest_Bottom, false);
                rec.SuppressedSuggest = true;
            }
        }

        private void RestoreAllSuppressedOutlines()
        {
            if (_suppressedOutlines.Count == 0)
            {
                _activeLethalCards.Clear();
                _staleOutlineCardsScratch.Clear();
                return;
            }

            _staleOutlineCardsScratch.Clear();
            foreach (KeyValuePair<UIHandCard_Button_Card, SuppressedOutlineRecord> kv in _suppressedOutlines)
            {
                _staleOutlineCardsScratch.Add(kv.Key);
            }

            for (int i = 0; i < _staleOutlineCardsScratch.Count; i++)
            {
                UIHandCard_Button_Card btn = _staleOutlineCardsScratch[i];
                if (_suppressedOutlines.TryGetValue(btn, out SuppressedOutlineRecord rec))
                {
                    _suppressedOutlines.Remove(btn);
                    RestoreNativeOutline(btn, rec);
                }
            }
            _suppressedOutlines.Clear();
            _activeLethalCards.Clear();
            _staleOutlineCardsScratch.Clear();
        }

        private static void RestoreNativeOutline(UIHandCard_Button_Card btn, SuppressedOutlineRecord rec)
        {
            if (btn == null || btn.isDisposed || rec == null)
                return;

            // 单向所有权校验：仅在同一张未释放、仍在原手牌容器且当前真实可用的手牌上恢复 true，绝不主动写 false
            if (btn.IsRelease || !btn.visible || !btn.onStage)
                return;
            if (!ReferenceEquals(btn.parent, rec.ExpectedParent))
                return;
            if (btn.CardData == null || btn.CardData.Guid != rec.CardGuid)
                return;
            if (btn.com_Card != null && (btn.com_Card.isDisposed || !btn.com_Card.visible))
                return;

            // 宿主 InitData_EffectCard/Release 不重置 _EnableUse，须同时核验 draggable 避免重建手牌后误亮
            bool trulyUsable = btn.draggable && ReadCardBoolField(btn, FieldCardEnableUse, false);
            if (!trulyUsable)
                return;

            if (rec.SuppressedOutline)
            {
                SetOutlineVisualVisibleSafe(btn.effectOutline, true);
            }

            if (rec.SuppressedSuggest && ReadCardBoolField(btn, FieldCardIsSuggest, false))
            {
                SetOutlineVisualVisibleSafe(btn.effectOutline_Suggest_Bottom, true);
            }
        }

        private static bool ReadCardBoolField(UIHandCard_Button_Card btn, FieldInfo field, bool fallback)
        {
            if (btn == null || field == null)
                return fallback;
            object val = field.GetValue(btn);
            return val is bool b ? b : fallback;
        }

        private void SyncSkill(UIHandCard_Com_Skill skillCom, bool isSkillLethal)
        {
            GComponent targetHost = null;
            if (isSkillLethal && skillCom != null && !skillCom.isDisposed && skillCom.visible && skillCom.onStage)
            {
                targetHost = ResolveUnclippedHost(skillCom.btn_Skill, skillCom);
            }

            if (targetHost == null)
            {
                if (_skillOverlay != null)
                {
                    DisposeOverlayEntry(_skillOverlay);
                    _skillOverlay = null;
                }
                return;
            }

            if (_skillOverlay != null && !ReferenceEquals(_skillOverlay.Host, targetHost))
            {
                DisposeOverlayEntry(_skillOverlay);
                _skillOverlay = null;
            }

            if (_skillOverlay == null ||
                _skillOverlay.Overlay == null ||
                _skillOverlay.Overlay.isDisposed ||
                _skillOverlay.Overlay.parent != targetHost)
            {
                if (_skillOverlay != null)
                {
                    DisposeOverlayEntry(_skillOverlay);
                    _skillOverlay = null;
                }

                RemoveStaleChild(targetHost, SkillOverlayName);
                _skillOverlay = CreateOverlayEntry(targetHost, SkillOverlayName);
            }

            RefreshOverlayGeometry(_skillOverlay, SkillReferenceWidth, fallbackBorder: 2.4f, fallbackCorner: 12f);
        }

        private void EnsureCardOverlayOnHost(GComponent host)
        {
            if (!_cardOverlays.TryGetValue(host, out OverlayEntry entry) ||
                entry == null ||
                entry.Overlay == null ||
                entry.Overlay.isDisposed ||
                entry.Overlay.parent != host)
            {
                if (entry != null)
                {
                    DisposeOverlayEntry(entry);
                }

                RemoveStaleChild(host, CardOverlayName);
                entry = CreateOverlayEntry(host, CardOverlayName);
                _cardOverlays[host] = entry;
            }

            RefreshOverlayGeometry(entry, CardReferenceWidth, fallbackBorder: 2.7f, fallbackCorner: 14f);
        }

        private OverlayEntry CreateOverlayEntry(GComponent host, string name)
        {
            NTexture glowTex = EnsureSharedGlowTexture();
            if (glowTex != null && !glowTex.disposed)
            {
                GImage img = CreateGlowImageSafe(name, glowTex);
                host.AddChild(img);
                return new OverlayEntry
                {
                    Host = host,
                    Overlay = img,
                    UsingGlowTexture = true,
                    LastW = -1f,
                    LastH = -1f,
                };
            }

            GGraph g = new GGraph();
            g.name = name;
            g.touchable = false;
            g.SetXY(0f, 0f);
            g.visible = true;
            host.AddChild(g);
            return new OverlayEntry
            {
                Host = host,
                Overlay = g,
                UsingGlowTexture = false,
                LastW = -1f,
                LastH = -1f,
            };
        }

        private static void RefreshOverlayGeometry(
            OverlayEntry entry,
            float referenceWidth,
            float fallbackBorder,
            float fallbackCorner)
        {
            if (entry == null || entry.Host == null || entry.Host.isDisposed || entry.Overlay == null || entry.Overlay.isDisposed)
                return;

            float w = entry.Host.width;
            float h = entry.Host.height;
            if (w <= 1f || h <= 1f)
                return;

            if (Math.Abs(w - entry.LastW) > SizeEpsilon || Math.Abs(h - entry.LastH) > SizeEpsilon)
            {
                entry.LastW = w;
                entry.LastH = h;

                if (entry.UsingGlowTexture)
                {
                    float scale = ComputeOverlayScale(w, h, referenceWidth);
                    float padLocal = RedGlowTextureMath.OuterGlowPad;
                    float padParent = padLocal * scale;

                    // 缩放后的 GImage 外沿扩展 padParent，使细荧光主线（距贴图边缘 padLocal）严丝合缝落在 [0..w, 0..h] 上
                    entry.Overlay.SetScale(scale, scale);
                    entry.Overlay.SetXY(-padParent, -padParent);
                    entry.Overlay.SetSize(w / scale + padLocal * 2f, h / scale + padLocal * 2f);
                }
                else if (entry.Overlay is GGraph g)
                {
                    g.SetScale(1f, 1f);
                    g.SetXY(0f, 0f);
                    g.SetSize(w, h);
                    g.shape.DrawRoundRect(
                        fallbackBorder,
                        FallbackBorderColor,
                        FallbackFillColor,
                        fallbackCorner,
                        fallbackCorner,
                        fallbackCorner,
                        fallbackCorner);
                }
            }

            // 保持位于父组件顶层，防止游戏重绘卡面时压住泛红层
            int topIndex = entry.Host.numChildren - 1;
            if (topIndex >= 0 && entry.Host.GetChildIndex(entry.Overlay) != topIndex)
            {
                entry.Host.SetChildIndex(entry.Overlay, topIndex);
            }

            if (!entry.Overlay.visible)
            {
                entry.Overlay.visible = true;
            }
        }

        private static float ComputeOverlayScale(float w, float h, float referenceWidth)
        {
            float scale = referenceWidth > 1f ? w / referenceWidth : 1f;
            if (scale < 0.60f) scale = 0.60f;
            if (scale > 2.40f) scale = 2.40f;

            // 保证九宫格未缩放尺寸 (minDim / scale + OuterGlowPad*2) >= Scale9Margin*2，避免角部重叠挤压
            float minDim = w < h ? w : h;
            float maxSafeScale = minDim / MinSliceBodySpan;
            if (maxSafeScale > 0.1f && scale > maxSafeScale)
                scale = maxSafeScale;

            return scale;
        }

        private static bool IsComponentClipped(GComponent comp)
        {
            if (comp == null || comp.isDisposed)
                return true;
            if (comp.scrollPane != null || comp.mask != null)
                return true;
            if (comp.rootContainer != null && comp.rootContainer.clipRect.HasValue)
                return true;
            if (comp.container != null && comp.container.clipRect.HasValue)
                return true;
            return false;
        }

        private static GComponent ResolveUnclippedHost(GComponent preferred, GComponent fallback)
        {
            if (!IsComponentClipped(preferred))
                return preferred;
            return fallback != null && !fallback.isDisposed ? fallback : preferred;
        }

        private static void RemoveStaleChild(GComponent host, string name)
        {
            GObject existing = host.GetChild(name);
            if (existing != null && !existing.isDisposed)
            {
                existing.RemoveFromParent();
                existing.Dispose();
            }
        }

        private static void DisposeOverlayEntry(OverlayEntry entry)
        {
            if (entry == null || entry.Overlay == null || entry.Overlay.isDisposed)
                return;

            entry.Overlay.RemoveFromParent();
            entry.Overlay.Dispose();
        }

        private NTexture EnsureSharedGlowTexture()
        {
            if (_sharedGlowTexture != null && !_sharedGlowTexture.disposed)
                return _sharedGlowTexture;

            if (_glowTextureAttempted)
                return null;

            _glowTextureAttempted = true;
            try
            {
                byte[] rgba = RedGlowTextureMath.GenerateRgba32Bytes();
                BuildSharedGlowTextureSafe(rgba);
                return _sharedGlowTexture;
            }
            catch
            {
                ReleaseSharedGlowTextureSafe();
                return null;
            }
        }

        // =====================================================================
        // Unity Texture2D / GameObject / FairyGUI 隔离方法（严禁在下列方法内放置 try/catch，满足 CESIUM004）
        // =====================================================================

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsOutlineVisualVisibleSafe(GGraph outline)
        {
            if (outline == null || outline.isDisposed)
                return false;

            if (outline.visible)
                return true;

            DisplayObject dobj = outline.displayObject;
            if (dobj != null)
            {
                GameObject go = dobj.gameObject;
                if (go != null && go.activeSelf)
                    return true;
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetOutlineVisualVisibleSafe(GGraph outline, bool visible)
        {
            if (outline == null || outline.isDisposed)
                return;

            if (outline.visible != visible)
            {
                outline.visible = visible;
            }

            DisplayObject dobj = outline.displayObject;
            if (dobj != null)
            {
                GameObject go = dobj.gameObject;
                if (go != null && go.activeSelf != visible)
                {
                    go.SetActive(visible);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void BuildSharedGlowTextureSafe(byte[] rgba)
        {
            int size = RedGlowTextureMath.TextureSize;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false);
            tex.name = "__DyingMessage_Glow9Slice";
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

            NTexture ntex = new NTexture(tex);
            ntex.destroyMethod = DestroyMethod.None;

            _sharedNativeTexture = tex;
            _sharedGlowTexture = ntex;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GImage CreateGlowImageSafe(string name, NTexture glowTex)
        {
            GImage img = new GImage();
            img.name = name;
            img.touchable = false;
            img.texture = glowTex;
            img.visible = true;

            int m = RedGlowTextureMath.Scale9Margin;
            int centerSpan = RedGlowTextureMath.TextureSize - m * 2;
            if (img.displayObject is FairyGUI.Image nativeImg)
            {
                nativeImg.scale9Grid = new Rect(m, m, centerSpan, centerSpan);
            }

            return img;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ReleaseSharedGlowTextureSafe()
        {
            if (_sharedGlowTexture != null)
            {
                if (!_sharedGlowTexture.disposed)
                {
                    _sharedGlowTexture.Dispose();
                }
                _sharedGlowTexture = null;
            }

            if (_sharedNativeTexture != null)
            {
                UnityEngine.Object.Destroy(_sharedNativeTexture);
                _sharedNativeTexture = null;
            }
        }
    }
}
