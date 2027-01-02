using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using CesiumLoader.SDK.Logging;
using Core.Scene;
using Core.Unit;
using Cysharp.Threading.Tasks;
using FairyGUI;
using Tools;
using UI;
using UnityEngine;

namespace DyingMessageMod
{
    /// <summary>
    /// 棋盘存活队友双级轮廓呈现器（红色 Lethal 致死 / 琥珀金橙 Warning 扣血）：
    /// - 优先复用宿主原生 3D 轮廓描边（CharacterOutlineController.SetOutline），严格追踪所有权、色值与在途异步版本戳；
    /// - 警告色选用偏亮琥珀金橙 (1.90, 1.05, 0.08)，与游戏原版 MarkManager 橙色 (1.741, 0.605, 0) 在肉眼及色值校验上均清晰区分；
    /// - 当原生 MarkManager 悬停/标记、或选人/选怪窗口开启时立即让权，绝不干扰原版或其他 Mod 高亮；
    /// - 缺少原生轮廓组件或材质异常时自动降级为同色 2D 圆角框（零文本、touchable=false）。
    /// </summary>
    internal sealed class BoardTeammateRedPresenter
    {
        private const string FallbackLayerName = "__DyingMessage_TeammateFallbackLayer";
        private const float FallbackPadding = 8f;
        private const float FallbackMinSize = 68f;
        private const float FallbackMaxSize = 240f;
        private const float FallbackCornerRadius = 14f;
        private const float FallbackLineWidth = 4f;
        private const float SizeEpsilon = 1.5f;

        // HDR 鲜红色轮廓（Error / 致死级）
        private static readonly Color OutlineRedColor = new Color(1.95f, 0.14f, 0.14f, 1.0f);
        // HDR 琥珀金橙轮廓（Warning / 扣血级；与原版 Mark 橙色 G=0.605 拉开明显色距，视觉及所有权判定零歧义）
        private static readonly Color OutlineWarningColor = new Color(1.90f, 1.05f, 0.08f, 1.0f);
        // 原版 MarkManager HDR 橙色（用于异步竞态落地时还原）
        private static readonly Color NativeMarkOrangeColor = new Color(1.741101f, 0.6051623f, 0.0f, 1.0f);

        private static readonly Color FallbackRedBorderColor = new Color(1.00f, 0.16f, 0.16f, 0.94f);
        private static readonly Color FallbackRedFillColor = new Color(0.95f, 0.08f, 0.08f, 0.16f);
        private static readonly Color FallbackWarningBorderColor = new Color(1.00f, 0.62f, 0.14f, 0.90f);
        private static readonly Color FallbackWarningFillColor = new Color(0.92f, 0.44f, 0.05f, 0.13f);

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly FieldInfo FieldOutlineBlurMat =
            typeof(CharacterOutlineController).GetField("blurMaterial", PrivateInstance);
        private static readonly FieldInfo FieldOutlineStepMat =
            typeof(CharacterOutlineController).GetField("stepMaterail", PrivateInstance);
        private static readonly FieldInfo FieldOutlineDrawMat =
            typeof(CharacterOutlineController).GetField("drawMaterial", PrivateInstance);
        private static readonly FieldInfo FieldOutlineIsActive =
            typeof(CharacterOutlineController).GetField("isOutline", PrivateInstance);
        private static readonly FieldInfo FieldOutlineColor =
            typeof(CharacterOutlineController).GetField("outlineColor", PrivateInstance);
        private static readonly FieldInfo FieldOutlineChildRenderer =
            typeof(CharacterOutlineController).GetField("childRenderer", PrivateInstance);
        private static readonly MethodInfo MethodOutlineClearAllAsset =
            typeof(CharacterOutlineController).GetMethod("ClearAllAsset", PrivateInstance);
        private static readonly FieldInfo FieldCachedSelectMonsterWindow =
            typeof(UIManager).GetField("_cachedBattleSelectMonsterWindow", PrivateInstance);

        private sealed class TeammateSlot
        {
            public long PlayerId;
            public Character CharacterInst;
            public CharacterAnimator Animator;
            public CharacterOutlineController OutlineController;
            public bool HasNativeOutline;
            public bool ModOwnsOutline;
            public bool OutlineLoadInFlight;
            public AlertSeverity InFlightSeverity;
            public AlertSeverity AppliedSeverity;
            public AlertSeverity DesiredSeverity;
            public int OutlineOpVersion;
            public List<Renderer> CachedRenderers;
            public GGraph FallbackFrame;
            public AlertSeverity LastFallbackSeverity;
            public float LastFallbackW;
            public float LastFallbackH;
        }

        private readonly ModLogger _log;
        private readonly Dictionary<long, TeammateSlot> _slots = new Dictionary<long, TeammateSlot>();
        private readonly List<long> _staleIdsScratch = new List<long>();
        private GComponent _fallbackLayer;
        private bool _active;
        private int _sessionVersion;
        private bool _fallbackLogged;

        public BoardTeammateRedPresenter(ModLogger log)
        {
            _log = log;
        }

        public bool HasAnyFallbackActive
        {
            get
            {
                if (!_active)
                    return false;
                foreach (KeyValuePair<long, TeammateSlot> kv in _slots)
                {
                    TeammateSlot slot = kv.Value;
                    if (slot != null && slot.DesiredSeverity != AlertSeverity.None && !slot.HasNativeOutline)
                        return true;
                }
                return false;
            }
        }

        public void Sync(
            Dictionary<long, Character> teammateCharacters,
            LethalEvaluationResult result)
        {
            _active = true;

            bool globalExternalModal = IsNativeMarkModeActiveSafe() || IsExternalSelectionModalShowingSafe();

            // 1) 移除已不存在或已更换 Character 实例的旧槽位
            _staleIdsScratch.Clear();
            foreach (KeyValuePair<long, TeammateSlot> kv in _slots)
            {
                Character curChar = null;
                bool exists = teammateCharacters != null && teammateCharacters.TryGetValue(kv.Key, out curChar);
                if (!exists || !IsUnityObjectAliveSafe(curChar) || !ReferenceEquals(curChar, kv.Value.CharacterInst))
                {
                    _staleIdsScratch.Add(kv.Key);
                }
            }
            for (int i = 0; i < _staleIdsScratch.Count; i++)
            {
                long id = _staleIdsScratch[i];
                if (_slots.TryGetValue(id, out TeammateSlot oldSlot))
                {
                    DisposeSlot(oldSlot);
                    _slots.Remove(id);
                }
            }
            _staleIdsScratch.Clear();

            // 2) 为告警集合（红 + 橙）中尚未登记的存活队友建槽
            if (teammateCharacters != null && result != null && result.HasAnyTeammateAlerts)
            {
                EnsureSlotsForIds(teammateCharacters, result.LethalTeammateIds);
                EnsureSlotsForIds(teammateCharacters, result.WarningTeammateIds);
            }

            // 3) 同步每个槽位的 3D 轮廓（红 / 橙）或 2D 兜底框
            bool anyFallbackVisible = false;
            foreach (KeyValuePair<long, TeammateSlot> kv in _slots)
            {
                TeammateSlot slot = kv.Value;
                AlertSeverity desiredSeverity = result != null ? result.GetTeammateSeverity(kv.Key) : AlertSeverity.None;
                slot.DesiredSeverity = desiredSeverity;

                bool nativeMarked = IsNativeMarkedSafe(slot.Animator);
                bool externalModalYield = globalExternalModal;

                if (slot.HasNativeOutline && IsUnityObjectAliveSafe(slot.OutlineController))
                {
                    HideFallbackFrame(slot);
                    SyncSlotNativeOutline(slot, desiredSeverity, nativeMarked, externalModalYield);
                }
                else
                {
                    if (desiredSeverity != AlertSeverity.None && !nativeMarked && !externalModalYield)
                    {
                        if (UpdateFallbackFrame(slot, desiredSeverity))
                        {
                            anyFallbackVisible = true;
                        }
                    }
                    else
                    {
                        HideFallbackFrame(slot);
                    }
                }
            }

            if (_fallbackLayer != null && !_fallbackLayer.isDisposed)
            {
                _fallbackLayer.visible = anyFallbackVisible;
            }
        }

        /// <summary>
        /// 仅在存在 2D 兜底框时随相机更新位置；正常 3D 轮廓路径零每帧开销。
        /// </summary>
        public void RefreshFallbackProjection()
        {
            if (!_active || !HasAnyFallbackActive)
                return;

            bool globalExternalModal = IsNativeMarkModeActiveSafe() || IsExternalSelectionModalShowingSafe();
            bool anyVisible = false;

            foreach (KeyValuePair<long, TeammateSlot> kv in _slots)
            {
                TeammateSlot slot = kv.Value;
                if (slot == null || slot.HasNativeOutline)
                    continue;

                bool externalActive = globalExternalModal || IsNativeMarkedSafe(slot.Animator);
                if (slot.DesiredSeverity != AlertSeverity.None && !externalActive && UpdateFallbackFrame(slot, slot.DesiredSeverity))
                {
                    anyVisible = true;
                }
                else
                {
                    HideFallbackFrame(slot);
                }
            }

            if (_fallbackLayer != null && !_fallbackLayer.isDisposed)
            {
                _fallbackLayer.visible = anyVisible;
            }
        }

        public void ClearAll()
        {
            _active = false;
            _sessionVersion++;

            foreach (KeyValuePair<long, TeammateSlot> kv in _slots)
            {
                DisposeSlot(kv.Value);
            }
            _slots.Clear();
            _staleIdsScratch.Clear();

            if (_fallbackLayer != null && !_fallbackLayer.isDisposed)
            {
                _fallbackLayer.RemoveFromParent();
                _fallbackLayer.Dispose();
            }
            _fallbackLayer = null;
        }

        private void EnsureSlotsForIds(Dictionary<long, Character> teammateCharacters, HashSet<long> ids)
        {
            if (ids == null || ids.Count == 0)
                return;

            foreach (long pid in ids)
            {
                if (_slots.ContainsKey(pid))
                    continue;
                if (!teammateCharacters.TryGetValue(pid, out Character ch) || !IsUnityObjectAliveSafe(ch))
                    continue;

                _slots[pid] = CreateSlot(pid, ch);
            }
        }

        private TeammateSlot CreateSlot(long playerId, Character ch)
        {
            CharacterAnimator anim = ResolveCharacterAnimatorSafe(ch);
            CharacterOutlineController ctrl = ResolveOutlineControllerSafe(ch, anim);
            return new TeammateSlot
            {
                PlayerId = playerId,
                CharacterInst = ch,
                Animator = anim,
                OutlineController = ctrl,
                HasNativeOutline = IsUnityObjectAliveSafe(ctrl),
                LastFallbackSeverity = AlertSeverity.None,
                LastFallbackW = -1f,
                LastFallbackH = -1f,
            };
        }

        private void SyncSlotNativeOutline(
            TeammateSlot slot,
            AlertSeverity desiredSeverity,
            bool nativeMarked,
            bool externalModalYield)
        {
            if (slot == null || !IsUnityObjectAliveSafe(slot.OutlineController))
                return;

            // 核验宿主真实 isOutline/outlineColor 状态：
            // 1) 防止 Mark 悬停快进快出（<250ms）清掉轮廓后缓存失真导致永久丢失；
            // 2) 防止第三方 Mod 正在展示异色轮廓时被本 Mod 抢写覆盖
            HostOutlineState hostState = !slot.OutlineLoadInFlight
                ? ReadHostOutlineStateSafe(slot.OutlineController)
                : HostOutlineState.Inactive;

            OutlineSyncAction action = TeammateOutlinePolicy.DecideSyncAction(
                desiredSeverity,
                nativeMarked,
                externalModalYield,
                slot.ModOwnsOutline,
                slot.OutlineLoadInFlight,
                hostState);

            switch (action)
            {
                case OutlineSyncAction.ReleaseOwnershipOnly:
                    slot.ModOwnsOutline = false;
                    slot.AppliedSeverity = AlertSeverity.None;
                    slot.OutlineOpVersion++;
                    break;

                case OutlineSyncAction.ClearOutline:
                    ClearSlotOutline(slot);
                    break;

                case OutlineSyncAction.ApplyRed:
                    ApplySlotOutline(slot, AlertSeverity.Lethal);
                    break;

                case OutlineSyncAction.ApplyWarning:
                    ApplySlotOutline(slot, AlertSeverity.Warning);
                    break;
            }
        }

        private void ApplySlotOutline(TeammateSlot slot, AlertSeverity targetSeverity)
        {
            CharacterOutlineController ctrl = slot.OutlineController;
            if (!IsUnityObjectAliveSafe(ctrl))
                return;

            slot.ModOwnsOutline = true;
            slot.OutlineOpVersion++;

            int expectedSession = _sessionVersion;
            int expectedOp = slot.OutlineOpVersion;
            Color targetColor = ResolveOutlineColor(targetSeverity);

            try
            {
                UniTask.Awaiter awaiter = StartSetOutlineSafe(ctrl, true, targetColor);
                if (awaiter.IsCompleted)
                {
                    CompleteAwaiterSafe(awaiter);
                    if (!AreOutlineMaterialsReadySafe(ctrl))
                    {
                        DegradeSlotToFallback(slot, "原生轮廓材质未就绪");
                        return;
                    }
                    slot.OutlineLoadInFlight = false;
                    slot.InFlightSeverity = AlertSeverity.None;
                    slot.AppliedSeverity = targetSeverity;
                    return;
                }

                slot.OutlineLoadInFlight = true;
                slot.InFlightSeverity = targetSeverity;
                slot.AppliedSeverity = AlertSeverity.None;
                awaiter.OnCompleted(() => OnOutlineAsyncCompleted(ctrl, slot.Animator, slot, targetSeverity, expectedSession, expectedOp, awaiter));
            }
            catch (Exception ex)
            {
                DegradeSlotToFallback(slot, ex.Message);
            }
        }

        private const int MaxAsyncRetargetDepth = 2;

        private void OnOutlineAsyncCompleted(
            CharacterOutlineController ctrl,
            CharacterAnimator anim,
            TeammateSlot slot,
            AlertSeverity inFlightSeverity,
            int expectedSession,
            int expectedOp,
            UniTask.Awaiter awaiter,
            int retargetDepth = 0)
        {
            slot.OutlineLoadInFlight = false;
            slot.InFlightSeverity = AlertSeverity.None;

            try
            {
                CompleteAwaiterSafe(awaiter);
            }
            catch (Exception ex)
            {
                DegradeSlotToFallback(slot, ex.Message);
                return;
            }

            if (!IsUnityObjectAliveSafe(ctrl))
                return;

            if (!AreOutlineMaterialsReadySafe(ctrl))
            {
                DegradeSlotToFallback(slot, "原生轮廓材质加载返回空");
                return;
            }

            bool nativeMarked = IsNativeMarkedSafe(anim);
            bool externalModalYield = IsNativeMarkModeActiveSafe() || IsExternalSelectionModalShowingSafe();

            OutlineSyncAction action = TeammateOutlinePolicy.DecideAsyncCompletionAction(
                expectedSession,
                _sessionVersion,
                _active,
                nativeMarked,
                externalModalYield,
                slot.ModOwnsOutline,
                slot.DesiredSeverity,
                inFlightSeverity,
                expectedOp,
                slot.OutlineOpVersion);

            try
            {
                switch (action)
                {
                    case OutlineSyncAction.ReleaseOwnershipOnly:
                        slot.ModOwnsOutline = false;
                        slot.AppliedSeverity = AlertSeverity.None;
                        if (nativeMarked)
                        {
                            UniTask.Awaiter restore = StartSetOutlineSafe(ctrl, true, NativeMarkOrangeColor);
                            if (restore.IsCompleted)
                            {
                                CompleteAwaiterSafe(restore);
                            }
                            else
                            {
                                restore.OnCompleted(() => CompleteDetachedRestoreSafe(ctrl, anim, slot, restore));
                            }
                        }
                        break;

                    case OutlineSyncAction.ClearOutline:
                        if (!ReadOutlineActiveFlagSafe(ctrl) || IsCurrentOutlineModColorSafe(ctrl))
                        {
                            ForceClearOutlineSyncSafe(ctrl);
                        }
                        slot.ModOwnsOutline = false;
                        slot.AppliedSeverity = AlertSeverity.None;
                        break;

                    case OutlineSyncAction.ApplyRed:
                    case OutlineSyncAction.ApplyWarning:
                        if (retargetDepth >= MaxAsyncRetargetDepth)
                        {
                            // 超过单次异步回调链重瞄上限时绝不发射无追踪写入，直接降级至 2D 兜底框
                            DegradeSlotToFallback(slot, "原生轮廓异步重瞄超过上限");
                            return;
                        }

                        AlertSeverity retarget = action == OutlineSyncAction.ApplyRed ? AlertSeverity.Lethal : AlertSeverity.Warning;
                        UniTask.Awaiter sync = StartSetOutlineSafe(ctrl, true, ResolveOutlineColor(retarget));
                        if (sync.IsCompleted)
                        {
                            CompleteAwaiterSafe(sync);
                            if (!AreOutlineMaterialsReadySafe(ctrl))
                            {
                                DegradeSlotToFallback(slot, "原生轮廓材质二次加载未就绪");
                                return;
                            }
                            slot.AppliedSeverity = retarget;
                        }
                        else
                        {
                            slot.OutlineOpVersion++;
                            int nextSession = _sessionVersion;
                            int nextOp = slot.OutlineOpVersion;
                            slot.OutlineLoadInFlight = true;
                            slot.InFlightSeverity = retarget;
                            slot.AppliedSeverity = AlertSeverity.None;
                            sync.OnCompleted(() => OnOutlineAsyncCompleted(ctrl, anim, slot, retarget, nextSession, nextOp, sync, retargetDepth + 1));
                        }
                        break;

                    default:
                        slot.AppliedSeverity = inFlightSeverity;
                        break;
                }
            }
            catch (Exception ex)
            {
                DegradeSlotToFallback(slot, ex.Message);
            }
        }

        private void CompleteDetachedRestoreSafe(
            CharacterOutlineController ctrl,
            CharacterAnimator anim,
            TeammateSlot slot,
            UniTask.Awaiter awaiter)
        {
            try
            {
                CompleteAwaiterSafe(awaiter);
                // 若异步恢复原生橙色落地时 Mark 悬停已结束且本 Mod 未重新接管，清除由本次异步恢复写入的残留橙边
                if (IsUnityObjectAliveSafe(ctrl) &&
                    !IsNativeMarkedSafe(anim) &&
                    (slot == null || !slot.ModOwnsOutline) &&
                    ReadOutlineActiveFlagSafe(ctrl) &&
                    IsCurrentOutlineColorSafe(ctrl, NativeMarkOrangeColor))
                {
                    ForceClearOutlineSyncSafe(ctrl);
                }
            }
            catch (Exception ex)
            {
                _log?.Warn("轮廓异步恢复收尾回调异常：" + ex.Message);
            }
        }

        private void ClearSlotOutline(TeammateSlot slot)
        {
            if (slot == null)
                return;

            bool owned = slot.ModOwnsOutline;
            slot.ModOwnsOutline = false;
            slot.AppliedSeverity = AlertSeverity.None;
            slot.OutlineOpVersion++;

            if (!owned || !IsUnityObjectAliveSafe(slot.OutlineController))
                return;

            if (IsNativeMarkedSafe(slot.Animator))
                return;

            try
            {
                // 字段级所有权校验：若其他 Mod/系统已覆盖为非本 Mod 色值轮廓，绝不误清对方轮廓
                if (ReadOutlineActiveFlagSafe(slot.OutlineController) && !IsCurrentOutlineModColorSafe(slot.OutlineController))
                    return;

                if (AreOutlineMaterialsReadySafe(slot.OutlineController) || ReadOutlineActiveFlagSafe(slot.OutlineController))
                {
                    ForceClearOutlineSyncSafe(slot.OutlineController);
                }
            }
            catch (Exception ex)
            {
                _log?.Warn("清除队友预警轮廓失败：" + ex.Message);
            }
        }

        private void DegradeSlotToFallback(TeammateSlot slot, string reason)
        {
            if (slot == null)
                return;

            slot.HasNativeOutline = false;
            slot.ModOwnsOutline = false;
            slot.OutlineLoadInFlight = false;
            slot.InFlightSeverity = AlertSeverity.None;
            slot.AppliedSeverity = AlertSeverity.None;

            if (!_fallbackLogged)
            {
                _fallbackLogged = true;
                _log?.Warn("队友原生轮廓描边不可用，已自动降级为 2D 预警框：" + reason);
            }
        }

        private void DisposeSlot(TeammateSlot slot)
        {
            if (slot == null)
                return;

            ClearSlotOutline(slot);
            if (slot.FallbackFrame != null && !slot.FallbackFrame.isDisposed)
            {
                slot.FallbackFrame.RemoveFromParent();
                slot.FallbackFrame.Dispose();
            }
            slot.FallbackFrame = null;
        }

        private bool UpdateFallbackFrame(TeammateSlot slot, AlertSeverity severity)
        {
            Camera cam = ResolveBattleCameraSafe();
            GRoot root = GRoot.inst;
            if (!IsUnityObjectAliveSafe(cam) || root == null || root.isDisposed || !IsUnityObjectAliveSafe(slot.CharacterInst))
            {
                HideFallbackFrame(slot);
                return false;
            }

            if (slot.CachedRenderers == null)
            {
                slot.CachedRenderers = CollectRenderersSafe(slot.CharacterInst, slot.OutlineController);
            }

            if (!TryProjectBoundsSafe(cam, root, slot.CharacterInst, slot.CachedRenderers, out float bx, out float by, out float bw, out float bh))
            {
                HideFallbackFrame(slot);
                return false;
            }

            EnsureFallbackLayer(root);
            if (slot.FallbackFrame == null || slot.FallbackFrame.isDisposed)
            {
                GGraph g = new GGraph();
                g.name = "__DyingMessage_Mate_" + slot.PlayerId;
                g.touchable = false;
                _fallbackLayer.AddChild(g);
                slot.FallbackFrame = g;
                slot.LastFallbackSeverity = AlertSeverity.None;
                slot.LastFallbackW = -1f;
                slot.LastFallbackH = -1f;
            }

            slot.FallbackFrame.SetXY(bx, by);
            if (slot.LastFallbackSeverity != severity ||
                Math.Abs(bw - slot.LastFallbackW) > SizeEpsilon ||
                Math.Abs(bh - slot.LastFallbackH) > SizeEpsilon)
            {
                slot.LastFallbackSeverity = severity;
                slot.LastFallbackW = bw;
                slot.LastFallbackH = bh;
                slot.FallbackFrame.SetSize(bw, bh);

                bool isWarning = severity == AlertSeverity.Warning;
                slot.FallbackFrame.shape.DrawRoundRect(
                    FallbackLineWidth,
                    isWarning ? FallbackWarningBorderColor : FallbackRedBorderColor,
                    isWarning ? FallbackWarningFillColor : FallbackRedFillColor,
                    FallbackCornerRadius,
                    FallbackCornerRadius,
                    FallbackCornerRadius,
                    FallbackCornerRadius);
            }
            slot.FallbackFrame.visible = true;
            return true;
        }

        private void EnsureFallbackLayer(GRoot root)
        {
            if (_fallbackLayer == null || _fallbackLayer.isDisposed || !_fallbackLayer.onStage)
            {
                GObject stale = root.GetChild(FallbackLayerName);
                if (stale != null && !stale.isDisposed)
                {
                    stale.RemoveFromParent();
                    stale.Dispose();
                }

                _fallbackLayer = new GComponent();
                _fallbackLayer.name = FallbackLayerName;
                _fallbackLayer.opaque = false;
                _fallbackLayer.touchable = false;
                _fallbackLayer.sortingOrder = 0;
                _fallbackLayer.SetXY(0f, 0f);
                _fallbackLayer.SetSize(root.width, root.height);
                root.AddChild(_fallbackLayer);
            }
            else if (Math.Abs(_fallbackLayer.width - root.width) > 0.5f || Math.Abs(_fallbackLayer.height - root.height) > 0.5f)
            {
                _fallbackLayer.SetSize(root.width, root.height);
            }
        }

        private static void HideFallbackFrame(TeammateSlot slot)
        {
            if (slot != null && slot.FallbackFrame != null && !slot.FallbackFrame.isDisposed && slot.FallbackFrame.visible)
            {
                slot.FallbackFrame.visible = false;
            }
        }

        private static Color ResolveOutlineColor(AlertSeverity severity)
        {
            return severity == AlertSeverity.Warning ? OutlineWarningColor : OutlineRedColor;
        }

        private static bool MatchesColor(Color a, Color b)
        {
            return Math.Abs(a.r - b.r) < 0.05f &&
                   Math.Abs(a.g - b.g) < 0.05f &&
                   Math.Abs(a.b - b.b) < 0.05f;
        }

        // =====================================================================
        // Unity ECall 隔离辅助方法（严禁在下列方法内放置 try/catch，满足 CESIUM004）
        // =====================================================================

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsUnityObjectAliveSafe(UnityEngine.Object obj)
        {
            return obj != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CharacterAnimator ResolveCharacterAnimatorSafe(Character ch)
        {
            if (ch == null)
                return null;
            if (ch.characterAnimator != null)
                return ch.characterAnimator;
            GameObject root = ch.characterObject != null ? ch.characterObject.gameObject : ch.cachedGo;
            return root != null ? root.GetComponentInChildren<CharacterAnimator>(true) : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CharacterOutlineController ResolveOutlineControllerSafe(Character ch, CharacterAnimator anim)
        {
            if (anim != null)
            {
                CharacterOutlineController onAnim = anim.GetComponent<CharacterOutlineController>()
                    ?? anim.GetComponentInChildren<CharacterOutlineController>(true);
                if (onAnim != null)
                    return onAnim;
            }
            if (ch == null)
                return null;
            GameObject root = ch.characterObject != null ? ch.characterObject.gameObject : ch.cachedGo;
            return root != null ? root.GetComponentInChildren<CharacterOutlineController>(true) : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsNativeMarkedSafe(CharacterAnimator anim)
        {
            return anim != null && anim.Marked;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsNativeMarkModeActiveSafe()
        {
            BattleSceneController bsc = BattleSceneController.inst;
            return bsc != null && bsc.MarkManager != null && bsc.MarkManager.IsActive;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsExternalSelectionModalShowingSafe()
        {
            if (!SimpleSingletonProvider<UIManager>.hasInstance)
                return false;
            UIManager uiMgr = SimpleSingletonProvider<UIManager>.inst;
            if (uiMgr == null)
                return false;

            if (FieldCachedSelectMonsterWindow != null)
            {
                BattleSelectMonsterWindow selWin = FieldCachedSelectMonsterWindow.GetValue(uiMgr) as BattleSelectMonsterWindow;
                if (selWin != null && !selWin.isDisposed && selWin.isShowing)
                    return true;
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool AreOutlineMaterialsReadySafe(CharacterOutlineController ctrl)
        {
            if (ctrl == null || FieldOutlineBlurMat == null || FieldOutlineStepMat == null || FieldOutlineDrawMat == null)
                return false;

            Material blur = FieldOutlineBlurMat.GetValue(ctrl) as Material;
            Material step = FieldOutlineStepMat.GetValue(ctrl) as Material;
            Material draw = FieldOutlineDrawMat.GetValue(ctrl) as Material;
            return blur != null && step != null && draw != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadOutlineActiveFlagSafe(CharacterOutlineController ctrl)
        {
            if (ctrl == null || FieldOutlineIsActive == null)
                return false;
            return (bool)FieldOutlineIsActive.GetValue(ctrl);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static HostOutlineState ReadHostOutlineStateSafe(CharacterOutlineController ctrl)
        {
            if (ctrl == null || FieldOutlineIsActive == null)
                return HostOutlineState.Inactive;

            bool isActive = (bool)FieldOutlineIsActive.GetValue(ctrl);
            if (!isActive)
                return HostOutlineState.Inactive;

            if (FieldOutlineColor == null)
                return HostOutlineState.ForeignColor;

            object raw = FieldOutlineColor.GetValue(ctrl);
            if (!(raw is Color c))
                return HostOutlineState.ForeignColor;

            if (MatchesColor(c, OutlineRedColor))
                return HostOutlineState.ModLethal;
            if (MatchesColor(c, OutlineWarningColor))
                return HostOutlineState.ModWarning;

            return HostOutlineState.ForeignColor;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsCurrentOutlineModColorSafe(CharacterOutlineController ctrl)
        {
            if (ctrl == null || FieldOutlineColor == null)
                return true;

            object raw = FieldOutlineColor.GetValue(ctrl);
            if (!(raw is Color c))
                return true;

            return MatchesColor(c, OutlineRedColor) || MatchesColor(c, OutlineWarningColor);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsCurrentOutlineColorSafe(CharacterOutlineController ctrl, Color target)
        {
            if (ctrl == null || FieldOutlineColor == null)
                return false;

            object raw = FieldOutlineColor.GetValue(ctrl);
            return raw is Color c && MatchesColor(c, target);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static UniTask.Awaiter StartSetOutlineSafe(CharacterOutlineController ctrl, bool active, Color color)
        {
            return ctrl.SetOutline(active, color).GetAwaiter();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CompleteAwaiterSafe(UniTask.Awaiter awaiter)
        {
            awaiter.GetResult();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ForceClearOutlineSyncSafe(CharacterOutlineController ctrl)
        {
            if (ctrl == null)
                return;

            if (FieldOutlineIsActive != null)
            {
                FieldOutlineIsActive.SetValue(ctrl, false);
            }
            MethodOutlineClearAllAsset?.Invoke(ctrl, null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Camera ResolveBattleCameraSafe()
        {
            BattleSceneController bsc = BattleSceneController.inst;
            if (bsc != null && bsc.mainCamera != null)
            {
                // PK 战斗期间 BattleShowDirector.CloseBattlePlatform 会禁用 mainCamera，此时严禁继续投影 2D 框穿透 PK 界面
                if (bsc.mainCamera.enabled && bsc.mainCamera.gameObject.activeInHierarchy)
                    return bsc.mainCamera;
                return null;
            }
            Camera main = Camera.main;
            return main != null && main.enabled && main.gameObject.activeInHierarchy ? main : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Renderer> CollectRenderersSafe(Character ch, CharacterOutlineController outlineCtrl)
        {
            List<Renderer> list = new List<Renderer>();
            if (ch == null)
                return list;

            SpriteRenderer mainSprite = outlineCtrl != null ? outlineCtrl.GetComponent<SpriteRenderer>() : null;
            if (mainSprite != null)
                list.Add(mainSprite);

            Renderer outlineChild = (outlineCtrl != null && FieldOutlineChildRenderer != null)
                ? (FieldOutlineChildRenderer.GetValue(outlineCtrl) as Renderer)
                : null;

            GameObject root = ch.characterObject != null ? ch.characterObject.gameObject : ch.cachedGo;
            if (root == null)
                return list;

            Renderer[] all = root.GetComponentsInChildren<Renderer>(true);
            if (all == null)
                return list;

            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (r == null || ReferenceEquals(r, mainSprite))
                    continue;
                if (outlineChild != null && ReferenceEquals(r, outlineChild))
                    continue;

                string tn = r.GetType().Name;
                if (tn == "ParticleSystemRenderer" || tn == "TrailRenderer" || tn == "LineRenderer")
                    continue;
                if (r is MeshRenderer && r.gameObject.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                list.Add(r);
            }

            return list;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryProjectBoundsSafe(
            Camera cam,
            GRoot root,
            Character ch,
            List<Renderer> renderers,
            out float bx,
            out float by,
            out float bw,
            out float bh)
        {
            bx = by = bw = bh = 0f;
            if (ch == null || ch.cachedGo == null || !ch.cachedGo.activeInHierarchy)
                return false;

            bool hasBounds = false;
            Bounds combined = default(Bounds);
            if (renderers != null)
            {
                for (int i = 0; i < renderers.Count; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy)
                        continue;

                    Bounds b = r.bounds;
                    if (b.size.sqrMagnitude <= 0.0001f)
                        continue;

                    if (!hasBounds)
                    {
                        combined = b;
                        hasBounds = true;
                    }
                    else
                    {
                        combined.Encapsulate(b);
                    }
                }
            }

            if (!hasBounds)
            {
                Vector3 pos = ch.cachedTrans.position;
                combined = new Bounds(pos + new Vector3(0f, 0.75f, 0f), new Vector3(1.0f, 1.4f, 1.0f));
            }

            float stageH = Screen.height;
            Vector3 bMin = combined.min;
            Vector3 bMax = combined.max;
            float minX = float.MaxValue;
            float minY = float.MaxValue;
            float maxX = float.MinValue;
            float maxY = float.MinValue;
            bool anyInFront = false;

            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 wc = new Vector3(
                    (corner & 1) == 0 ? bMin.x : bMax.x,
                    (corner & 2) == 0 ? bMin.y : bMax.y,
                    (corner & 4) == 0 ? bMin.z : bMax.z);

                Vector3 sp = cam.WorldToScreenPoint(wc);
                if (sp.z <= 0.01f)
                    continue;

                anyInFront = true;
                Vector2 local = root.GlobalToLocal(new Vector2(sp.x, stageH - sp.y));
                if (local.x < minX) minX = local.x;
                if (local.x > maxX) maxX = local.x;
                if (local.y < minY) minY = local.y;
                if (local.y > maxY) maxY = local.y;
            }

            if (!anyInFront)
                return false;

            float rawW = Math.Max(0f, maxX - minX) + FallbackPadding * 2f;
            float rawH = Math.Max(0f, maxY - minY) + FallbackPadding * 2f;
            bw = Math.Min(FallbackMaxSize, Math.Max(FallbackMinSize, rawW));
            bh = Math.Min(FallbackMaxSize, Math.Max(FallbackMinSize, rawH));
            bx = (minX + maxX) * 0.5f - bw * 0.5f;
            by = (minY + maxY) * 0.5f - bh * 0.5f;

            return !(bx + bw < 0f || bx > root.width || by + bh < 0f || by > root.height);
        }
    }
}
