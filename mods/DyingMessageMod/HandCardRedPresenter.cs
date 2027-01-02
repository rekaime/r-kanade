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
    /// 手牌与主动技能双级预警呈现器（红色 Lethal 致死 / 橙色 Warning 扣血）：
    /// - 程序化生成红/橙两张 128×128 SDF 九宫格三层叠影纹理（~0.80~0.82 明确边界 outline + 深色紧实近影 + 仅向外暗淡远晕 + 克制内罩），
    ///   通过 FairyGUI GImage + scale9Grid 旁路挂在 com_Card / btn_Skill 上，不篡改原版贴图/字体/点击监听；
    /// - 红/橙切换原地替换 GImage.texture 零抖动；
    /// - 命中红或橙预警的可用手牌均按实例所有权单向压制原版青白可出牌边框（effectOutline / effectOutline_Suggest_Bottom），
    ///   不再告警、归还对象池、关开关或卸载时精确还原；
    /// - 若运行环境纹理创建失败，自动降级为同色细线 GGraph 兜底。
    /// </summary>
    internal sealed class HandCardRedPresenter
    {
        private const string CardOverlayName = "__DyingMessage_CardRed";
        private const string SkillOverlayName = "__DyingMessage_SkillRed";
        private const string EventChoiceOverlayName = "__DyingMessage_EventCardAlert";
        private const float SizeEpsilon = 0.5f;
        // 以标准视觉尺寸为基准对九宫格贴图做等比缩放：
        // 即使 com_Card 本地分辨率较高（如 350px 再由 zoomOutScale=0.44 缩放），细边框与外阴影仍能保持稳定比例，
        // 且始终满足九宫格展开宽度 >= Scale9Margin*2(84px)，细边界线精准贴合卡面外沿。
        private const float CardReferenceWidth = 160f;
        private const float SkillReferenceWidth = 105f;
        private const float MinSliceBodySpan = 42f;

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly FieldInfo FieldCardEnableUse =
            typeof(UIHandCard_Button_Card).GetField("_EnableUse", PrivateInstance);

        private static readonly FieldInfo FieldCardIsSuggest =
            typeof(UIHandCard_Button_Card).GetField("_isSuggest", PrivateInstance);

        // 兜底 GGraph 细边配色（仅当程序化纹理不可用时启用）
        private static readonly Color FallbackRedBorderColor = new Color(1.00f, 0.25f, 0.23f, 0.82f);
        private static readonly Color FallbackRedFillColor = new Color(0.86f, 0.04f, 0.08f, 0.22f);
        private static readonly Color FallbackOrangeBorderColor = new Color(1.00f, 0.62f, 0.14f, 0.80f);
        private static readonly Color FallbackOrangeFillColor = new Color(0.90f, 0.42f, 0.04f, 0.09f);

        private sealed class OverlayEntry
        {
            public GComponent Host;
            public GObject Overlay;
            public bool UsingGlowTexture;
            public AlertSeverity AppliedSeverity;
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
        private readonly HashSet<GComponent> _activeAlertCardHosts = new HashSet<GComponent>();
        private readonly List<GComponent> _staleHostsScratch = new List<GComponent>();

        private readonly Dictionary<UIHandCard_Button_Card, SuppressedOutlineRecord> _suppressedOutlines =
            new Dictionary<UIHandCard_Button_Card, SuppressedOutlineRecord>();
        private readonly HashSet<UIHandCard_Button_Card> _activeAlertCards = new HashSet<UIHandCard_Button_Card>();
        private readonly List<UIHandCard_Button_Card> _staleOutlineCardsScratch = new List<UIHandCard_Button_Card>();

        private readonly Dictionary<GComponent, OverlayEntry> _eventChoiceOverlays = new Dictionary<GComponent, OverlayEntry>();
        private readonly HashSet<GComponent> _activeEventChoiceHosts = new HashSet<GComponent>();

        private OverlayEntry _skillOverlay;

        private NTexture _redGlowTexture;
        private Texture2D _redNativeTexture;
        private bool _redGlowTextureAttempted;

        private NTexture _orangeGlowTexture;
        private Texture2D _orangeNativeTexture;
        private bool _orangeGlowTextureAttempted;

        public void Sync(
            List<UIHandCard_Button_Card> cardButtons,
            LethalEvaluationResult result,
            UIHandCard_Com_Skill skillCom,
            List<UILandEvent_Button_Card> eventChoiceButtons = null)
        {
            SyncCards(cardButtons, result);
            SyncSkill(skillCom, result != null ? result.ActiveSkillSeverity : AlertSeverity.None);
            SyncEventChoiceCards(eventChoiceButtons, result);
        }

        public void ClearAll()
        {
            foreach (KeyValuePair<GComponent, OverlayEntry> kv in _cardOverlays)
            {
                DisposeOverlayEntry(kv.Value);
            }
            _cardOverlays.Clear();
            _activeAlertCardHosts.Clear();
            _staleHostsScratch.Clear();

            RestoreAllSuppressedOutlines();

            ClearEventChoiceOverlays();

            if (_skillOverlay != null)
            {
                DisposeOverlayEntry(_skillOverlay);
                _skillOverlay = null;
            }
        }

        public void DisposeSharedResources()
        {
            ClearAll();
            ReleaseSharedGlowTexturesSafe();
            _redGlowTextureAttempted = false;
            _orangeGlowTextureAttempted = false;
        }

        private void SyncCards(List<UIHandCard_Button_Card> cardButtons, LethalEvaluationResult result)
        {
            _activeAlertCardHosts.Clear();
            _activeAlertCards.Clear();

            if (cardButtons != null && result != null && result.HasAnyCardAlerts)
            {
                for (int i = 0; i < cardButtons.Count; i++)
                {
                    UIHandCard_Button_Card btn = cardButtons[i];
                    if (btn == null || btn.isDisposed || btn.IsRelease || !btn.visible || !btn.onStage)
                        continue;

                    if (btn.CardData == null)
                        continue;

                    AlertSeverity severity = result.GetCardSeverity(btn.CardData.Guid);
                    if (severity == AlertSeverity.None)
                        continue;

                    // 优先挂在 com_Card 上：悬停缩放 ZoomInCard/ZoomOutCard 缩放 com_Card 时高亮 1:1 跟随；
                    // 若 com_Card 存在裁切则会截断外阴影，此时回退挂到外层 btn
                    GComponent host = ResolveUnclippedHost(btn.com_Card, btn);
                    if (host == null || host.isDisposed)
                        continue;

                    _activeAlertCardHosts.Add(host);
                    _activeAlertCards.Add(btn);
                    EnsureCardOverlayOnHost(host, severity);
                    SuppressNativeOutline(btn);
                }
            }

            // 清理不再告警、已隐藏或已回收回 CardPool 的手牌高亮罩，防止对象池串色
            if (_cardOverlays.Count > 0)
            {
                _staleHostsScratch.Clear();
                foreach (KeyValuePair<GComponent, OverlayEntry> kv in _cardOverlays)
                {
                    if (kv.Key == null || kv.Key.isDisposed || !_activeAlertCardHosts.Contains(kv.Key))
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

            // 单向恢复不再告警手牌的原版青白可出牌边框（绝不主动向宿主写 false，避免掐断出牌特效 Effect[23] 或污染池化复用）
            if (_suppressedOutlines.Count > 0)
            {
                _staleOutlineCardsScratch.Clear();
                foreach (KeyValuePair<UIHandCard_Button_Card, SuppressedOutlineRecord> kv in _suppressedOutlines)
                {
                    if (kv.Key == null || kv.Key.isDisposed || !_activeAlertCards.Contains(kv.Key))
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
                _activeAlertCards.Clear();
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
            _activeAlertCards.Clear();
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

        private void SyncSkill(UIHandCard_Com_Skill skillCom, AlertSeverity severity)
        {
            GComponent targetHost = null;
            if (severity != AlertSeverity.None && skillCom != null && !skillCom.isDisposed && skillCom.visible && skillCom.onStage)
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
                _skillOverlay = CreateOverlayEntry(targetHost, SkillOverlayName, severity);
            }

            RefreshOverlayGeometry(_skillOverlay, severity, SkillReferenceWidth, fallbackBorder: 2.4f, fallbackCorner: 12f);
        }

        private void SyncEventChoiceCards(
            List<UILandEvent_Button_Card> eventChoiceButtons,
            LethalEvaluationResult result)
        {
            _activeEventChoiceHosts.Clear();

            if (eventChoiceButtons != null && result != null && result.HasAnyEventChoiceAlerts)
            {
                for (int i = 0; i < eventChoiceButtons.Count; i++)
                {
                    AlertSeverity severity = result.GetEventChoiceSeverity(i);
                    if (severity == AlertSeverity.None)
                        continue;

                    UILandEvent_Button_Card btn = eventChoiceButtons[i];
                    if (btn == null || btn.isDisposed || !btn.visible || !btn.onStage)
                        continue;

                    // 优先挂在 com_Card（Child 0），让宿主选定态 downEffect（Child 1）仍位于其上方且点击零拦截
                    GComponent host = ResolveUnclippedHost(btn.com_Card, btn);
                    if (host == null || host.isDisposed)
                        continue;

                    _activeEventChoiceHosts.Add(host);
                    EnsureEventChoiceOverlayOnHost(host, severity);
                }
            }

            if (_eventChoiceOverlays.Count > 0)
            {
                _staleHostsScratch.Clear();
                foreach (KeyValuePair<GComponent, OverlayEntry> kv in _eventChoiceOverlays)
                {
                    if (kv.Key == null || kv.Key.isDisposed || !_activeEventChoiceHosts.Contains(kv.Key))
                    {
                        _staleHostsScratch.Add(kv.Key);
                    }
                }

                for (int i = 0; i < _staleHostsScratch.Count; i++)
                {
                    GComponent staleHost = _staleHostsScratch[i];
                    if (_eventChoiceOverlays.TryGetValue(staleHost, out OverlayEntry entry))
                    {
                        DisposeOverlayEntry(entry);
                        _eventChoiceOverlays.Remove(staleHost);
                    }
                }
                _staleHostsScratch.Clear();
            }
        }

        private void EnsureEventChoiceOverlayOnHost(GComponent host, AlertSeverity severity)
        {
            if (!_eventChoiceOverlays.TryGetValue(host, out OverlayEntry entry) ||
                entry == null ||
                entry.Overlay == null ||
                entry.Overlay.isDisposed ||
                entry.Overlay.parent != host)
            {
                if (entry != null)
                {
                    DisposeOverlayEntry(entry);
                }

                RemoveStaleChild(host, EventChoiceOverlayName);
                entry = CreateOverlayEntry(host, EventChoiceOverlayName, severity);
                _eventChoiceOverlays[host] = entry;
            }

            RefreshOverlayGeometry(entry, severity, CardReferenceWidth, fallbackBorder: 2.4f, fallbackCorner: 14f);
        }

        private void ClearEventChoiceOverlays()
        {
            foreach (KeyValuePair<GComponent, OverlayEntry> kv in _eventChoiceOverlays)
            {
                DisposeOverlayEntry(kv.Value);
            }
            _eventChoiceOverlays.Clear();
            _activeEventChoiceHosts.Clear();
        }

        private void EnsureCardOverlayOnHost(GComponent host, AlertSeverity severity)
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
                entry = CreateOverlayEntry(host, CardOverlayName, severity);
                _cardOverlays[host] = entry;
            }

            RefreshOverlayGeometry(entry, severity, CardReferenceWidth, fallbackBorder: 2.4f, fallbackCorner: 14f);
        }

        private OverlayEntry CreateOverlayEntry(GComponent host, string name, AlertSeverity severity)
        {
            NTexture glowTex = EnsureSharedGlowTexture(severity);
            if (glowTex != null && !glowTex.disposed)
            {
                GImage img = CreateGlowImageSafe(name, glowTex);
                host.AddChild(img);
                return new OverlayEntry
                {
                    Host = host,
                    Overlay = img,
                    UsingGlowTexture = true,
                    AppliedSeverity = severity,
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
                AppliedSeverity = AlertSeverity.None,
                LastW = -1f,
                LastH = -1f,
            };
        }

        private void RefreshOverlayGeometry(
            OverlayEntry entry,
            AlertSeverity desiredSeverity,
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

            bool sizeChanged = Math.Abs(w - entry.LastW) > SizeEpsilon || Math.Abs(h - entry.LastH) > SizeEpsilon;
            bool severityChanged = entry.AppliedSeverity != desiredSeverity;

            if (entry.UsingGlowTexture)
            {
                if (entry.Overlay is GImage img)
                {
                    NTexture targetTex = EnsureSharedGlowTexture(desiredSeverity);
                    if (targetTex != null && !targetTex.disposed)
                    {
                        if (severityChanged || !ReferenceEquals(img.texture, targetTex))
                        {
                            img.texture = targetTex;
                            entry.AppliedSeverity = desiredSeverity;
                        }
                    }
                    else
                    {
                        // 单色贴图罕见构建失败或底层原生纹理失效时，降级切换为对应色级 GGraph，杜绝用失效贴图/旧色误画
                        DegradeEntryToFallbackGraph(entry, desiredSeverity, w, h, fallbackBorder, fallbackCorner);
                        EnsureOverlayTopAndVisible(entry);
                        return;
                    }
                }

                if (sizeChanged)
                {
                    entry.LastW = w;
                    entry.LastH = h;

                    float scale = ComputeOverlayScale(w, h, referenceWidth);
                    float padLocal = RedGlowTextureMath.OuterGlowPad;
                    float padParent = padLocal * scale;

                    // 缩放后的 GImage 外沿扩展 padParent，使细边界线（距贴图边缘 padLocal）严丝合缝落在 [0..w, 0..h] 上
                    entry.Overlay.SetScale(scale, scale);
                    entry.Overlay.SetXY(-padParent, -padParent);
                    entry.Overlay.SetSize(w / scale + padLocal * 2f, h / scale + padLocal * 2f);
                }
            }
            else if (entry.Overlay is GGraph g && (sizeChanged || severityChanged))
            {
                DrawFallbackGraph(entry, g, desiredSeverity, w, h, fallbackBorder, fallbackCorner);
            }

            EnsureOverlayTopAndVisible(entry);
        }

        private static void DegradeEntryToFallbackGraph(
            OverlayEntry entry,
            AlertSeverity desiredSeverity,
            float w,
            float h,
            float fallbackBorder,
            float fallbackCorner)
        {
            string overlayName = entry.Overlay != null ? entry.Overlay.name : CardOverlayName;
            DisposeOverlayEntry(entry);

            GGraph g = new GGraph();
            g.name = overlayName;
            g.touchable = false;
            g.visible = true;
            entry.Host.AddChild(g);

            entry.Overlay = g;
            entry.UsingGlowTexture = false;
            DrawFallbackGraph(entry, g, desiredSeverity, w, h, fallbackBorder, fallbackCorner);
        }

        private static void DrawFallbackGraph(
            OverlayEntry entry,
            GGraph g,
            AlertSeverity desiredSeverity,
            float w,
            float h,
            float fallbackBorder,
            float fallbackCorner)
        {
            entry.LastW = w;
            entry.LastH = h;
            entry.AppliedSeverity = desiredSeverity;

            bool isWarning = desiredSeverity == AlertSeverity.Warning;
            Color borderColor = isWarning ? FallbackOrangeBorderColor : FallbackRedBorderColor;
            Color fillColor = isWarning ? FallbackOrangeFillColor : FallbackRedFillColor;

            g.SetScale(1f, 1f);
            g.SetXY(0f, 0f);
            g.SetSize(w, h);
            g.shape.DrawRoundRect(
                fallbackBorder,
                borderColor,
                fillColor,
                fallbackCorner,
                fallbackCorner,
                fallbackCorner,
                fallbackCorner);
        }

        private static void EnsureOverlayTopAndVisible(OverlayEntry entry)
        {
            // 保持位于父组件顶层，防止游戏重绘卡面时压住预警层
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

            if (entry.Overlay is GImage img)
            {
                img.texture = null;
            }
            entry.Overlay.RemoveFromParent();
            entry.Overlay.Dispose();
        }

        internal NTexture GetOrEnsureSharedGlowTexture(AlertSeverity severity)
        {
            return EnsureSharedGlowTexture(severity);
        }

        private NTexture EnsureSharedGlowTexture(AlertSeverity severity)
        {
            bool isWarning = severity == AlertSeverity.Warning;
            NTexture existing = isWarning ? _orangeGlowTexture : _redGlowTexture;
            Texture2D existingNative = isWarning ? _orangeNativeTexture : _redNativeTexture;

            if (existing != null)
            {
                if (!existing.disposed && IsNativeTextureAliveSafe(existingNative))
                    return existing;

                // 底层 Unity Texture2D 失效或包装层 NTexture 被外部释放时，先彻底清理原生句柄并允许重建一次
                ReleaseSingleGlowTextureSafe(isWarning);
                if (isWarning)
                    _orangeGlowTextureAttempted = false;
                else
                    _redGlowTextureAttempted = false;
            }

            if (isWarning)
            {
                if (_orangeGlowTextureAttempted)
                    return null;
                _orangeGlowTextureAttempted = true;
            }
            else
            {
                if (_redGlowTextureAttempted)
                    return null;
                _redGlowTextureAttempted = true;
            }

            try
            {
                byte[] rgba = RedGlowTextureMath.GenerateRgba32Bytes(severity);
                BuildSharedGlowTextureSafe(rgba, isWarning);
                return isWarning ? _orangeGlowTexture : _redGlowTexture;
            }
            catch
            {
                ReleaseSingleGlowTextureSafe(isWarning);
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
        private static bool IsNativeTextureAliveSafe(Texture2D tex)
        {
            return tex != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void BuildSharedGlowTextureSafe(byte[] rgba, bool isWarning)
        {
            int size = RedGlowTextureMath.TextureSize;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false);
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            // 创建后即刻落字段，确保后续 NTexture 包装异常时 ReleaseSingleGlowTextureSafe 可完整销毁原生贴图
            if (isWarning)
                _orangeNativeTexture = tex;
            else
                _redNativeTexture = tex;

            tex.name = isWarning ? "__DyingMessage_Glow9Slice_Orange" : "__DyingMessage_Glow9Slice_Red";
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

            if (isWarning)
                _orangeGlowTexture = ntex;
            else
                _redGlowTexture = ntex;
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
        private void ReleaseSingleGlowTextureSafe(bool isWarning)
        {
            if (isWarning)
            {
                if (_orangeGlowTexture != null)
                {
                    if (!_orangeGlowTexture.disposed)
                        _orangeGlowTexture.Dispose();
                    _orangeGlowTexture = null;
                }
                if (_orangeNativeTexture != null)
                {
                    UnityEngine.Object.Destroy(_orangeNativeTexture);
                }
                _orangeNativeTexture = null;
            }
            else
            {
                if (_redGlowTexture != null)
                {
                    if (!_redGlowTexture.disposed)
                        _redGlowTexture.Dispose();
                    _redGlowTexture = null;
                }
                if (_redNativeTexture != null)
                {
                    UnityEngine.Object.Destroy(_redNativeTexture);
                }
                _redNativeTexture = null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ReleaseSharedGlowTexturesSafe()
        {
            ReleaseSingleGlowTextureSafe(isWarning: false);
            ReleaseSingleGlowTextureSafe(isWarning: true);
        }
    }
}
