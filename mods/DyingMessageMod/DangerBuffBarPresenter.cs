using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using FairyGUI;
using party.model;
using UI;
using UnityEngine;

namespace DyingMessageMod
{
    /// <summary>
    /// 独立危险状态（异步出伤 Buff）横排预警栏呈现器：
    /// - 严格旁路挂载到 UIBattleInfoPanel 上（锚定在「查看筹码」按钮正上方；PVP 无该按钮时自动回退到防御数值右侧），
    ///   绝不修改宿主 BattleInfoPanel.showBuffs 或 UIBattleInfoPanel.list_Buff 对象池，保留原版 Buff 点击查看说明能力；
    /// - 容器与所有子项均设 touchable = false 全穿透、无 scrollPane/clipRect，确保不拦截交互且完整保留九宫格红/橙外发光；
    /// - 直接复用宿主 UIButton_Buff.CreateInstance() + RefreshBuff(buff) 显示官方图标、层数与剩余回合数，
    ///   并共享 HandCardRedPresenter 的九宫格红/橙 SDF 纹理（无额外 Texture2D 显存开销）。
    /// </summary>
    internal sealed class DangerBuffBarPresenter
    {
        private const string BarContainerName = "__DyingMessage_DangerBuffBar";
        private const string OverlayName = "__DyingMessage_DangerBuffGlow";

        private const float SlotVisualSize = 52f;
        private const float DefaultSlotGap = 10f;
        private const float MinSlotGap = 4f;
        private const float MaxBarWidth = 360f;
        private const float AnchorGapAboveRelic = 12f;
        private const float ScreenEdgePadding = 16f;
        private const float BuffGlowReferenceWidth = 92f;
        private const float MinSliceBodySpan = 42f;
        private const float FallbackBorderWidth = 2.0f;
        private const float FallbackCornerRadius = 8f;

        private static readonly Color FallbackRedBorderColor = new Color(1.00f, 0.25f, 0.23f, 0.84f);
        private static readonly Color FallbackRedFillColor = new Color(0.86f, 0.04f, 0.08f, 0.20f);
        private static readonly Color FallbackOrangeBorderColor = new Color(1.00f, 0.62f, 0.14f, 0.82f);
        private static readonly Color FallbackOrangeFillColor = new Color(0.90f, 0.42f, 0.04f, 0.09f);

        private sealed class BuffSlot
        {
            public int BuffId;
            public GComponent Root;
            public UIButton_Buff BuffButton;
            public GObject Overlay;
            public bool UsingGlowTexture;
            public AlertSeverity AppliedSeverity;
            public long LastUniqueId;
            public int LastProgress;
            public int LastKeepRound;
            public int LastDelayRound;
            public bool RefreshedOnce;
        }

        private readonly HandCardRedPresenter _sharedTextureSource;
        private readonly Dictionary<int, BuffSlot> _slots = new Dictionary<int, BuffSlot>();
        private readonly HashSet<int> _activeBuffIds = new HashSet<int>();
        private readonly List<int> _staleBuffIdsScratch = new List<int>();

        private UIBattleInfoPanel _hostPanel;
        private GComponent _barContainer;

        public DangerBuffBarPresenter(HandCardRedPresenter sharedTextureSource)
        {
            _sharedTextureSource = sharedTextureSource;
        }

        public void Sync(
            UIBattleInfoPanel panelUi,
            Dictionary<int, Buff> liveBuffsById,
            LethalEvaluationResult result)
        {
            if (panelUi == null ||
                panelUi.isDisposed ||
                !panelUi.visible ||
                !panelUi.onStage ||
                liveBuffsById == null ||
                result == null ||
                !result.HasAnyBuffAlerts)
            {
                if (_slots.Count > 0 || _barContainer != null)
                {
                    ClearAll();
                }
                return;
            }

            EnsureContainerOnPanel(panelUi);
            if (_barContainer == null || _barContainer.isDisposed)
                return;

            _activeBuffIds.Clear();

            // 预统计实际存在实时 Buff 引用且配置表含图标定义的条目数，计算不溢出的横向间距
            int renderCount = 0;
            List<DangerBuffAlert> alerts = result.DangerBuffAlerts;
            for (int i = 0; i < alerts.Count; i++)
            {
                DangerBuffAlert alert = alerts[i];
                if (alert.Severity != AlertSeverity.None &&
                    liveBuffsById.TryGetValue(alert.BuffId, out Buff probeBuff) &&
                    HasValidBuffConfigure(probeBuff))
                {
                    renderCount++;
                }
            }

            if (renderCount == 0)
            {
                ClearAll();
                return;
            }

            float gap = ComputeSlotGap(renderCount);
            float step = SlotVisualSize + gap;
            int renderedIndex = 0;

            for (int i = 0; i < alerts.Count; i++)
            {
                DangerBuffAlert alert = alerts[i];
                if (alert.Severity == AlertSeverity.None)
                    continue;
                if (!liveBuffsById.TryGetValue(alert.BuffId, out Buff liveBuff) || !HasValidBuffConfigure(liveBuff))
                    continue;

                _activeBuffIds.Add(alert.BuffId);

                BuffSlot slot = EnsureSlot(alert.BuffId, alert.Severity);
                if (slot == null)
                    continue;

                SyncSlotBuffContent(slot, liveBuff);
                SyncSlotOverlay(slot, alert.Severity);
                slot.Root.SetXY(renderedIndex * step, 0f);
                slot.Root.visible = true;
                renderedIndex++;
            }

            // 移除不再处于触发回合或已被消除/免疫的 Buff 槽位
            if (_slots.Count > 0)
            {
                _staleBuffIdsScratch.Clear();
                foreach (KeyValuePair<int, BuffSlot> kv in _slots)
                {
                    if (!_activeBuffIds.Contains(kv.Key))
                    {
                        _staleBuffIdsScratch.Add(kv.Key);
                    }
                }

                for (int i = 0; i < _staleBuffIdsScratch.Count; i++)
                {
                    int staleId = _staleBuffIdsScratch[i];
                    if (_slots.TryGetValue(staleId, out BuffSlot staleSlot))
                    {
                        DisposeSlot(staleSlot);
                        _slots.Remove(staleId);
                    }
                }
                _staleBuffIdsScratch.Clear();
            }

            if (renderedIndex == 0)
            {
                ClearAll();
                return;
            }

            float totalWidth = renderedIndex * SlotVisualSize + Math.Max(0, renderedIndex - 1) * gap;
            PositionBarContainer(panelUi, totalWidth);
        }

        public void ClearAll()
        {
            foreach (KeyValuePair<int, BuffSlot> kv in _slots)
            {
                DisposeSlot(kv.Value);
            }
            _slots.Clear();
            _activeBuffIds.Clear();
            _staleBuffIdsScratch.Clear();

            if (_barContainer != null)
            {
                if (!_barContainer.isDisposed)
                {
                    _barContainer.RemoveFromParent();
                    _barContainer.Dispose();
                }
                _barContainer = null;
            }
            _hostPanel = null;
        }

        private void EnsureContainerOnPanel(UIBattleInfoPanel panelUi)
        {
            if (ReferenceEquals(_hostPanel, panelUi) &&
                _barContainer != null &&
                !_barContainer.isDisposed &&
                _barContainer.parent == panelUi)
            {
                return;
            }

            ClearAll();

            GObject stale = panelUi.GetChild(BarContainerName);
            if (stale != null && !stale.isDisposed)
            {
                stale.RemoveFromParent();
                stale.Dispose();
            }

            GComponent bar = new GComponent();
            bar.name = BarContainerName;
            bar.touchable = false;
            bar.opaque = false;
            bar.SetSize(SlotVisualSize, SlotVisualSize);

            // 严格插在原版 list_Buff（Child 13）正上方、showBuff 详情浮窗（Child 14~17）与 com_BattlePlayer（Child 27）下方，绝不压挡原版说明与选人层
            int insertIdx = -1;
            if (panelUi.list_Buff != null && !panelUi.list_Buff.isDisposed && panelUi.list_Buff.parent == panelUi)
            {
                insertIdx = panelUi.GetChildIndex(panelUi.list_Buff) + 1;
            }
            else if (panelUi.btn_ShowRelic != null && !panelUi.btn_ShowRelic.isDisposed && panelUi.btn_ShowRelic.parent == panelUi)
            {
                insertIdx = panelUi.GetChildIndex(panelUi.btn_ShowRelic) + 1;
            }

            if (insertIdx >= 0 && insertIdx <= panelUi.numChildren)
                panelUi.AddChildAt(bar, insertIdx);
            else
                panelUi.AddChild(bar);

            _hostPanel = panelUi;
            _barContainer = bar;
        }

        private BuffSlot EnsureSlot(int buffId, AlertSeverity severity)
        {
            if (_slots.TryGetValue(buffId, out BuffSlot existing) &&
                existing != null &&
                existing.Root != null &&
                !existing.Root.isDisposed &&
                existing.Root.parent == _barContainer &&
                existing.BuffButton != null &&
                !existing.BuffButton.isDisposed)
            {
                return existing;
            }

            if (existing != null)
            {
                DisposeSlot(existing);
                _slots.Remove(buffId);
            }

            UIButton_Buff buffBtn = UIButton_Buff.CreateInstance();
            if (buffBtn == null || buffBtn.isDisposed)
                return null;

            buffBtn.touchable = false;
            // 归零 pivot，防止模板带中心 pivot 时 SetScale 造成图标相对 (0,0,SlotVisualSize,SlotVisualSize) 荧光框错位
            buffBtn.SetPivot(0f, 0f, false);
            float nativeW = buffBtn.width > 1f ? buffBtn.width : 60f;
            float nativeH = buffBtn.height > 1f ? buffBtn.height : 60f;
            float btnScale = SlotVisualSize / Math.Max(nativeW, nativeH);
            buffBtn.SetScale(btnScale, btnScale);
            buffBtn.SetXY(
                (SlotVisualSize - nativeW * btnScale) * 0.5f,
                (SlotVisualSize - nativeH * btnScale) * 0.5f);

            GComponent slotRoot = new GComponent();
            slotRoot.name = "__DyingMessage_BuffSlot_" + buffId;
            slotRoot.touchable = false;
            slotRoot.opaque = false;
            slotRoot.SetSize(SlotVisualSize, SlotVisualSize);
            slotRoot.AddChild(buffBtn);

            BuffSlot slot = new BuffSlot
            {
                BuffId = buffId,
                Root = slotRoot,
                BuffButton = buffBtn,
                AppliedSeverity = AlertSeverity.None,
            };

            AttachOverlay(slot, severity);
            _barContainer.AddChild(slotRoot);
            _slots[buffId] = slot;
            return slot;
        }

        private void AttachOverlay(BuffSlot slot, AlertSeverity severity)
        {
            NTexture glowTex = _sharedTextureSource != null
                ? _sharedTextureSource.GetOrEnsureSharedGlowTexture(severity)
                : null;

            if (glowTex != null && !glowTex.disposed)
            {
                GImage img = CreateGlowImageSafe(glowTex);
                slot.Root.AddChild(img);
                slot.Overlay = img;
                slot.UsingGlowTexture = true;
                slot.AppliedSeverity = severity;
                ApplyGlowImageGeometry(img);
                return;
            }

            GGraph g = new GGraph();
            g.name = OverlayName;
            g.touchable = false;
            g.visible = true;
            slot.Root.AddChild(g);
            slot.Overlay = g;
            slot.UsingGlowTexture = false;
            DrawFallbackGraph(slot, g, severity);
        }

        private void SyncSlotBuffContent(BuffSlot slot, Buff liveBuff)
        {
            if (slot.RefreshedOnce &&
                slot.LastUniqueId == liveBuff.UniqueId &&
                slot.LastProgress == liveBuff.Progress &&
                slot.LastKeepRound == liveBuff.KeepRound &&
                slot.LastDelayRound == liveBuff.DelayRound)
            {
                return;
            }

            slot.BuffButton.RefreshBuff(liveBuff);
            slot.BuffButton.touchable = false;
            slot.LastUniqueId = liveBuff.UniqueId;
            slot.LastProgress = liveBuff.Progress;
            slot.LastKeepRound = liveBuff.KeepRound;
            slot.LastDelayRound = liveBuff.DelayRound;
            slot.RefreshedOnce = true;
        }

        private void SyncSlotOverlay(BuffSlot slot, AlertSeverity desiredSeverity)
        {
            if (slot.Overlay == null || slot.Overlay.isDisposed || slot.Overlay.parent != slot.Root)
            {
                DisposeOverlayOnly(slot);
                AttachOverlay(slot, desiredSeverity);
                return;
            }

            if (slot.UsingGlowTexture && slot.Overlay is GImage img)
            {
                NTexture targetTex = _sharedTextureSource != null
                    ? _sharedTextureSource.GetOrEnsureSharedGlowTexture(desiredSeverity)
                    : null;

                if (targetTex != null && !targetTex.disposed)
                {
                    if (slot.AppliedSeverity != desiredSeverity || !ReferenceEquals(img.texture, targetTex))
                    {
                        img.texture = targetTex;
                        slot.AppliedSeverity = desiredSeverity;
                    }
                }
                else
                {
                    DisposeOverlayOnly(slot);
                    GGraph g = new GGraph();
                    g.name = OverlayName;
                    g.touchable = false;
                    g.visible = true;
                    slot.Root.AddChild(g);
                    slot.Overlay = g;
                    slot.UsingGlowTexture = false;
                    DrawFallbackGraph(slot, g, desiredSeverity);
                }
            }
            else if (slot.Overlay is GGraph g && slot.AppliedSeverity != desiredSeverity)
            {
                DrawFallbackGraph(slot, g, desiredSeverity);
            }

            int topIdx = slot.Root.numChildren - 1;
            if (topIdx >= 0 && slot.Root.GetChildIndex(slot.Overlay) != topIdx)
            {
                slot.Root.SetChildIndex(slot.Overlay, topIdx);
            }
        }

        private void PositionBarContainer(UIBattleInfoPanel panelUi, float totalWidth)
        {
            float barX = 180f;
            float barY = Math.Max(ScreenEdgePadding, panelUi.height - SlotVisualSize - 110f);

            float minSafeX = ScreenEdgePadding;
            if (panelUi.txt_ATK != null && !panelUi.txt_ATK.isDisposed && panelUi.txt_ATK.visible)
            {
                float atkRight = panelUi.txt_ATK.xMin + Math.Max(panelUi.txt_ATK.width, 64f) + 12f;
                if (atkRight > minSafeX)
                    minSafeX = atkRight;
            }
            if (panelUi.txt_DEF != null && !panelUi.txt_DEF.isDisposed && panelUi.txt_DEF.visible)
            {
                float defRight = panelUi.txt_DEF.xMin + Math.Max(panelUi.txt_DEF.width, 64f) + 12f;
                if (defRight > minSafeX)
                    minSafeX = defRight;
            }

            UIBattleInfo_Button_ShowRelic relicBtn = panelUi.btn_ShowRelic;
            if (relicBtn != null && !relicBtn.isDisposed && (relicBtn.xMin > 1f || relicBtn.yMin > 1f))
            {
                // 即使 PVP 隐藏 btn_ShowRelic，FairyGUI 仍保留设计稿锚点坐标；统一读 xMin/yMin 兼容 pivotAsAnchor
                barX = Math.Max(relicBtn.xMin, minSafeX);
                barY = relicBtn.yMin - SlotVisualSize - AnchorGapAboveRelic;
            }
            else if (panelUi.txt_DEF != null && !panelUi.txt_DEF.isDisposed)
            {
                barX = minSafeX + 6f;
                barY = panelUi.txt_DEF.yMin - SlotVisualSize + 10f;
            }

            float maxX = Math.Max(ScreenEdgePadding, panelUi.width - totalWidth - ScreenEdgePadding);
            float maxY = Math.Max(ScreenEdgePadding, panelUi.height - SlotVisualSize - ScreenEdgePadding);
            if (barX < ScreenEdgePadding) barX = ScreenEdgePadding;
            if (barX > maxX) barX = maxX;
            if (barY < ScreenEdgePadding) barY = ScreenEdgePadding;
            if (barY > maxY) barY = maxY;

            _barContainer.SetSize(totalWidth, SlotVisualSize);
            _barContainer.SetXY(barX, barY);
            if (!_barContainer.visible)
            {
                _barContainer.visible = true;
            }
        }

        private static bool HasValidBuffConfigure(Buff buff)
        {
            if (buff == null || buff.BuffId <= 0)
                return false;

            BuffInfoConfigure cfg = UIHelper.GetBuffConfigure(buff.BuffId);
            return cfg != null && !string.IsNullOrEmpty(cfg.Icon);
        }

        private static float ComputeSlotGap(int count)
        {
            if (count <= 1)
                return DefaultSlotGap;

            float rawTotal = count * SlotVisualSize + (count - 1) * DefaultSlotGap;
            if (rawTotal <= MaxBarWidth)
                return DefaultSlotGap;

            float compressed = (MaxBarWidth - count * SlotVisualSize) / (count - 1);
            return compressed < MinSlotGap ? MinSlotGap : compressed;
        }

        private static void ApplyGlowImageGeometry(GImage img)
        {
            float scale = SlotVisualSize / BuffGlowReferenceWidth;
            if (scale < 0.50f) scale = 0.50f;
            float maxSafeScale = SlotVisualSize / MinSliceBodySpan;
            if (scale > maxSafeScale) scale = maxSafeScale;

            float padLocal = RedGlowTextureMath.OuterGlowPad;
            float padParent = padLocal * scale;

            img.SetScale(scale, scale);
            img.SetXY(-padParent, -padParent);
            img.SetSize(SlotVisualSize / scale + padLocal * 2f, SlotVisualSize / scale + padLocal * 2f);
        }

        private static void DrawFallbackGraph(BuffSlot slot, GGraph g, AlertSeverity severity)
        {
            slot.AppliedSeverity = severity;
            bool isWarning = severity == AlertSeverity.Warning;
            Color border = isWarning ? FallbackOrangeBorderColor : FallbackRedBorderColor;
            Color fill = isWarning ? FallbackOrangeFillColor : FallbackRedFillColor;

            g.SetScale(1f, 1f);
            g.SetXY(0f, 0f);
            g.SetSize(SlotVisualSize, SlotVisualSize);
            g.shape.DrawRoundRect(
                FallbackBorderWidth,
                border,
                fill,
                FallbackCornerRadius,
                FallbackCornerRadius,
                FallbackCornerRadius,
                FallbackCornerRadius);
        }

        private static void DisposeOverlayOnly(BuffSlot slot)
        {
            if (slot == null || slot.Overlay == null)
                return;

            if (!slot.Overlay.isDisposed)
            {
                if (slot.Overlay is GImage img)
                {
                    img.texture = null;
                }
                slot.Overlay.RemoveFromParent();
                slot.Overlay.Dispose();
            }
            slot.Overlay = null;
            slot.UsingGlowTexture = false;
            slot.AppliedSeverity = AlertSeverity.None;
        }

        private static void DisposeSlot(BuffSlot slot)
        {
            if (slot == null)
                return;

            DisposeOverlayOnly(slot);

            if (slot.BuffButton != null)
            {
                if (!slot.BuffButton.isDisposed)
                {
                    slot.BuffButton.RemoveFromParent();
                    slot.BuffButton.Dispose();
                }
                slot.BuffButton = null;
            }

            if (slot.Root != null)
            {
                if (!slot.Root.isDisposed)
                {
                    slot.Root.RemoveFromParent();
                    slot.Root.Dispose();
                }
                slot.Root = null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GImage CreateGlowImageSafe(NTexture glowTex)
        {
            GImage img = new GImage();
            img.name = OverlayName;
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
    }
}
