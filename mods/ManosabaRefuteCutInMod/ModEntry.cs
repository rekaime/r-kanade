using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using CesiumLoader.SDK;
using CesiumLoader.SDK.Engine;
using CesiumLoader.SDK.Gameplay;
using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Mods;
using CesiumLoader.SDK.Networking;
using CesiumLoader.SDK.Runtime;
using CesiumLoader.SDK.Scheduling;
using Core.Net;
using Core.Scene;
using GameLogic;
using GameLogic.Replay;
using party.model;
using party.protocol;

namespace ManosabaRefuteCutInMod
{
    public static class ModEntry
    {
        public static void Main()
        {
            SdkManifest.ExportSidecar();
            ModBase.Run(new ManosabaRefuteCutInController(), tag: "ManosabaRefuteCutIn");
        }
    }

    public sealed class ManosabaRefuteCutInController : ModBase
    {
        private const string ModId = "ManosabaRefuteCutInMod";
        private const float MaxFrameDeltaSec = 0.1f;
        private const int MaxConsecutiveFaults = 3;

        private static bool s_directorFieldsResolved;
        private static bool s_directorFieldsWarned;
        private static FieldInfo s_defendDiceResultField;
        private static FieldInfo s_counterAttackField;
        private static FieldInfo s_directorDefendeIdField;

        private readonly ModConfigModel _cfg = new ModConfigModel();
        private readonly CutInDecisionEngine _decisionEngine = new CutInDecisionEngine();
        private readonly SparklePose[] _sparkleBuffer = new SparklePose[CutInTimelineEvaluator.SparklePoolSize];
        private readonly WitchParticlePose[] _witchFireBuffer = new WitchParticlePose[CutInTimelineEvaluator.WitchFirePoolSize];
        private readonly WitchParticlePose[] _witchGlowBuffer = new WitchParticlePose[CutInTimelineEvaluator.WitchGlowPoolSize];
        private readonly WitchParticlePose[] _witchButterflyBuffer = new WitchParticlePose[CutInTimelineEvaluator.WitchButterflyPoolSize];

        private CutInOverlayRenderer _renderer;
        private CutInAudioPlayer _audio;

        private bool _hooksAttached;
        private IDisposable _battleSub;
        private IDisposable _syncRoomSub;
        private IDisposable _updateSub;
        private SceneManager _subscribedSceneManager;
        private Action<SceneType> _onSceneTypeChangedCallback;

        private bool _isPlaying;
        private bool _skipNextDelta;
        private CutInCharacter _activeCharacter;
        private CutInTriggerKind _activeTriggerKind;
        private CutInPoseVariant _activeVariant;
        private bool _activeUseWitchForm;
        private float _playTimeSec;
        private float _lastTimelineSec;
        private DateTime _playStartUtc;
        private bool _firedCrack1;
        private bool _firedCrack2;

        private bool _updateErrorLogged;
        private int _consecutiveUpdateFailures;
        private bool _playbackTripped;
        private bool _wallTimeoutWarned;
        private bool _sceneAttachErrorLogged;
        private int _consecutiveSceneAttachFailures;
        private bool _sceneAttachTripped;
        private bool _scopeErrorLogged;
        private int _consecutiveScopeFailures;
        private bool _scopeTripped;
        private bool _directorReadErrorLogged;
        private int _consecutiveDirectorFailures;
        private bool _directorReadTripped;
        private bool _playerQueryErrorLogged;
        private int _consecutivePlayerQueryFailures;
        private bool _playerQueryTripped;

        public override string Name => "異議あり！";
        public override string Version => "1.1.0";
        public override string Author => "rekaime";
        public override string Description =>
            "魔裁联动角色，击杀、闪避时播放魔裁论破动画";

        public override void OnInitialize()
        {
            if (Config != null)
            {
                ModConfigModel.PopulateDefaults(Config);
                Config.SaveIfDirty();
                _cfg.LoadFrom(Config);
            }

            _renderer = new CutInOverlayRenderer(Log);
            _audio = new CutInAudioPlayer(Log);
            _onSceneTypeChangedCallback = OnSceneTypeChanged;

            if (_cfg.Enabled)
            {
                AttachRuntimeHooks();
            }

            Log.Info(string.Format(
                "異議あり！ v{0} 已就绪（enabled={1}，倍速={2:F2}x，不透明度={3:F2}，音效音量={4:F2}，希罗魔女化={5}）。",
                Version,
                _cfg.Enabled,
                _cfg.PlaybackSpeed,
                _cfg.Opacity,
                _cfg.AudioVolume,
                _cfg.HiroWitchPortraitEnabled));
        }

        public override void OnConfigChanged()
        {
            if (Config == null)
                return;

            try
            {
                ModConfigModel.PopulateDefaults(Config);
                Config.SaveIfDirty();
                _cfg.LoadFrom(Config);
                ResetFaultStates();

                if (!_cfg.Enabled)
                {
                    DetachRuntimeHooksAndReleaseResources();
                    Log.Info("配置已关闭「異議あり！」，监听与演出资源已即时释放。");
                    return;
                }

                AttachRuntimeHooks();
                if (_isPlaying)
                {
                    if (!_cfg.IsTriggerEnabled(_activeCharacter, _activeTriggerKind))
                    {
                        StopPlaybackAndHide();
                    }
                    else
                    {
                        _renderer?.ApplyMasterOpacity(_cfg.Opacity);
                    }
                }

                Log.Info(string.Format(
                    "配置已热重载（倍速={0:F2}x，不透明度={1:F2}，音效音量={2:F2}，希罗魔女化={3}）。",
                    _cfg.PlaybackSpeed,
                    _cfg.Opacity,
                    _cfg.AudioVolume,
                    _cfg.HiroWitchPortraitEnabled));
            }
            catch (Exception ex)
            {
                Log.Warn("热重载配置失败：" + ex.Message);
            }
        }

        public override void OnUnload()
        {
            DetachRuntimeHooksAndReleaseResources();
            ResetFaultStates();
            _renderer = null;
            _audio = null;
        }

        private void ResetFaultStates()
        {
            _updateErrorLogged = false;
            _consecutiveUpdateFailures = 0;
            _playbackTripped = false;
            _wallTimeoutWarned = false;
            _sceneAttachErrorLogged = false;
            _consecutiveSceneAttachFailures = 0;
            _sceneAttachTripped = false;
            _scopeErrorLogged = false;
            _consecutiveScopeFailures = 0;
            _scopeTripped = false;
            _directorReadErrorLogged = false;
            _consecutiveDirectorFailures = 0;
            _directorReadTripped = false;
            _playerQueryErrorLogged = false;
            _consecutivePlayerQueryFailures = 0;
            _playerQueryTripped = false;

            if (s_defendDiceResultField == null || s_counterAttackField == null)
            {
                s_directorFieldsResolved = false;
                s_directorFieldsWarned = false;
            }

            _renderer?.ResetFailureCache();
            _audio?.ResetFailureState();
        }

        /// <summary>
        /// 仅在局内首次触发后按需挂载到 UpdateService，单局内复用同一订阅防 ModContext._cleanups 累积；
        /// 离场回大厅、关闭总开关或卸载时立即释放，空闲非战斗与 enabled=false 保持绝对零每帧分发。
        /// </summary>
        private void TickPlayback()
        {
            if (!_isPlaying)
                return;

            try
            {
                if (!_cfg.Enabled || !IsScopeCurrentlyEligible())
                {
                    StopPlaybackAndReleaseSceneResources();
                    return;
                }

                if (!_cfg.IsTriggerEnabled(_activeCharacter, _activeTriggerKind))
                {
                    StopPlaybackAndHide();
                    return;
                }

                float duration = CutInTimelineEvaluator.DurationSec;
                DateTime nowUtc = DateTime.UtcNow;
                if (nowUtc < _playStartUtc)
                {
                    // 防止系统时钟回拨导致超时计时失准
                    _playStartUtc = nowUtc;
                }

                double expectedWallSec = duration / Math.Max(0.1f, _cfg.PlaybackSpeed);
                double wallTimeoutSec = Math.Max(expectedWallSec * 2.0, expectedWallSec + 3.0);
                if ((nowUtc - _playStartUtc).TotalSeconds >= wallTimeoutSec)
                {
                    if (!_wallTimeoutWarned)
                    {
                        _wallTimeoutWarned = true;
                        Log.Warn("论破演出触发挂钟超时兜底，已强制收尾隐藏浮层。");
                    }
                    StopPlaybackAndHide();
                    return;
                }

                if (_renderer == null || !_renderer.TryGetViewportSize(out float vw, out float vh))
                {
                    _renderer?.HideOverlay();
                    return;
                }

                float dt;
                if (_skipNextDelta)
                {
                    _skipNextDelta = false;
                    dt = 1f / 60f;
                }
                else
                {
                    dt = ReadSafeUnscaledDeltaTime();
                }

                float prevTl = _lastTimelineSec;
                _playTimeSec += dt * _cfg.PlaybackSpeed;

                if (_playTimeSec >= duration)
                {
                    StopPlaybackAndHide();
                    return;
                }

                float curTl = CutInTimelineEvaluator.MapDisplayTimeToTimeline(_playTimeSec);
                _lastTimelineSec = curTl;

                if (_cfg.AudioVolume > 0.001f && _audio != null)
                {
                    string modDir = Context != null ? Context.Directory : null;
                    if (!_firedCrack1 && CutInTimelineEvaluator.CrossedThreshold(prevTl, curTl, CutInTimelineEvaluator.Crack1TimelineSec))
                    {
                        _firedCrack1 = true;
                        _audio.PlayCrack1(modDir, _cfg.AudioVolume);
                    }
                    if (!_firedCrack2 && CutInTimelineEvaluator.CrossedThreshold(prevTl, curTl, CutInTimelineEvaluator.Crack2TimelineSec))
                    {
                        _firedCrack2 = true;
                        _audio.PlayCrack2(modDir, _cfg.AudioVolume);
                    }
                }

                CutInFrameState frame = CutInTimelineEvaluator.EvaluateFrame(
                    _activeCharacter,
                    curTl,
                    vw,
                    vh,
                    _sparkleBuffer,
                    _activeUseWitchForm);

                if (_activeUseWitchForm)
                {
                    CutInTimelineEvaluator.EvaluateWitchParticles(
                        _playTimeSec,
                        curTl,
                        vw,
                        vh,
                        _witchFireBuffer,
                        _witchGlowBuffer,
                        _witchButterflyBuffer);
                    _renderer.RenderFrame(
                        _activeCharacter,
                        _activeVariant,
                        in frame,
                        _sparkleBuffer,
                        true,
                        _witchFireBuffer,
                        _witchGlowBuffer,
                        _witchButterflyBuffer);
                }
                else
                {
                    _renderer.RenderFrame(_activeCharacter, _activeVariant, in frame, _sparkleBuffer);
                }
                _consecutiveUpdateFailures = 0;
            }
            catch (Exception ex)
            {
                _consecutiveUpdateFailures++;
                if (!_updateErrorLogged)
                {
                    _updateErrorLogged = true;
                    Log.Warn("驱动论破动画异常，已中止本次演出：" + ex.Message);
                }
                if (_consecutiveUpdateFailures >= MaxConsecutiveFaults && !_playbackTripped)
                {
                    _playbackTripped = true;
                    Log.Warn("论破动画驱动连续异常已熔断，离场或热重载配置后自动恢复。");
                }
                StopPlaybackAndHide();
            }
        }

        private void AttachRuntimeHooks()
        {
            if (!_hooksAttached)
            {
                _hooksAttached = true;
                _battleSub = RpcCallbackHub.Subscribe<BattleS2CRPC, BattleS2C>(OnBattleS2C, ModId);
                _syncRoomSub = RpcCallbackHub.Subscribe<SyncRoomS2CRPC, SyncRoomS2C>(OnSyncRoomS2C, ModId);
            }

            TryAttachSceneListener();
        }

        private void DetachRuntimeHooksAndReleaseResources()
        {
            if (_hooksAttached)
            {
                _hooksAttached = false;
                DisposeSub(ref _battleSub);
                DisposeSub(ref _syncRoomSub);
            }

            DetachSceneListener();
            StopPlaybackAndReleaseSceneResources();
        }

        private static void DisposeSub(ref IDisposable sub)
        {
            IDisposable cur = sub;
            sub = null;
            if (cur != null)
            {
                try { cur.Dispose(); } catch { }
            }
        }

        private void TryAttachSceneListener()
        {
            if (_subscribedSceneManager != null || _sceneAttachTripped)
                return;

            try
            {
                AttachSceneListenerSafe(out SceneManager mgr);
                _subscribedSceneManager = mgr;
                _consecutiveSceneAttachFailures = 0;
            }
            catch (Exception ex)
            {
                _consecutiveSceneAttachFailures++;
                if (!_sceneAttachErrorLogged)
                {
                    _sceneAttachErrorLogged = true;
                    Log.Warn("挂载场景切换监听异常：" + ex.Message);
                }
                if (_consecutiveSceneAttachFailures >= MaxConsecutiveFaults && !_sceneAttachTripped)
                {
                    _sceneAttachTripped = true;
                    Log.Warn("场景切换监听挂载连续异常已熔断，热重载配置后自动恢复。");
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void AttachSceneListenerSafe(out SceneManager attachedMgr)
        {
            attachedMgr = null;
            if (!SceneManager.hasInstance)
                return;

            SceneManager mgr = SceneManager.inst;
            if (mgr == null || mgr.currentType == null || _onSceneTypeChangedCallback == null)
                return;

            mgr.currentType.AddListener(_onSceneTypeChangedCallback, false);
            attachedMgr = mgr;
        }

        private void DetachSceneListener()
        {
            SceneManager mgr = _subscribedSceneManager;
            _subscribedSceneManager = null;
            if (mgr == null)
                return;

            try
            {
                DetachSceneListenerSafe(mgr);
            }
            catch { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void DetachSceneListenerSafe(SceneManager mgr)
        {
            if (mgr != null && mgr.currentType != null && _onSceneTypeChangedCallback != null)
            {
                mgr.currentType.RemoveListener(_onSceneTypeChangedCallback);
            }
        }

        private void OnSceneTypeChanged(SceneType sceneType)
        {
            if (sceneType != SceneType.Battle)
            {
                // 离场释放大图 GPU 纹理、Canvas 与 UpdateService 订阅，并复位单局内故障/熔断状态
                StopPlaybackAndReleaseSceneResources();
                ResetFaultStates();
            }
        }

        private void OnSyncRoomS2C(SyncRoomS2C model, int errId, bool isDispatch)
        {
            if (!_cfg.Enabled || errId != 0 || model == null || model.Room == null)
                return;

            // 断线重连同步房间时立即中止旧演出并按房间快照抑制已结束战斗的重连补包
            StopPlaybackAndHide();

            Battle b = model.Room.Battle;
            if (b == null)
            {
                _decisionEngine.Reset();
                return;
            }

            long atkId = b.Attacker != null ? b.Attacker.PlayerId : 0L;
            long defId = b.Defender != null ? b.Defender.PlayerId : 0L;
            _decisionEngine.ObserveReconnectSync(b.BattleId, b.IsEnd, atkId, defId);
        }

        /// <summary>
        /// 单一收口裁决点：仅在 BattleS2C(IsEnd=true) 到达时统一裁决普通闪避、闪避反击与直接战斗击杀：
        /// - 本机为防御方且选择闪避时，同步读取 BattleShowDirector 的 defendDiceResult / COUNTERATTACK（与 DefendDiceSuccess 同源）；
        /// - 本机为攻击方且非自伤时，同步读取防御方战前 HP 与本包 IncHp（与 BattleShowDirector.VictimDead 同源）；
        /// - 同一套单点收口同时适用于 PVP 与 PVE（含反击第二回合击杀）。
        /// </summary>
        private void OnBattleS2C(BattleS2C model, int errId, bool isDispatch)
        {
            if (!_cfg.Enabled || errId != 0 || model == null || model.Battle == null)
                return;

            TryAttachSceneListener();
            if (!IsScopeCurrentlyEligible())
                return;

            Battle b = model.Battle;
            if (!b.IsEnd || b.Attacker == null || b.Defender == null)
                return;

            long atkId = b.Attacker.PlayerId;
            long defId = b.Defender.PlayerId;
            long chainAtkId = b.Defender.ChainAttacker;
            bool isDefSelf = IsSelfControlledPlayer(defId);
            bool isAtkSelf = !isDefSelf && IsSelfControlledPlayer(atkId);
            bool isChainAtkSelf = !isDefSelf
                && chainAtkId != 0
                && chainAtkId != defId
                && (chainAtkId == atkId ? isAtkSelf : IsSelfControlledPlayer(chainAtkId));
            if (!isDefSelf && !isAtkSelf && !isChainAtkSelf)
                return;

            int primaryAtkHeroId = 0;
            int primaryDefHeroId = 0;
            int primaryChainAtkHeroId = 0;
            int defendDiceResult = 0;
            bool counterAttack = false;
            int defenderPreHp = 0;

            if (isDefSelf)
            {
                if (!b.Defender.Dodge)
                    return;

                primaryDefHeroId = ResolvePrimaryHeroIdSafe(defId);
                if (!TryReadDirectorDodgeState(defId, out defendDiceResult, out counterAttack))
                    return;
            }
            else
            {
                bool mainCanKill = isAtkSelf && atkId != 0 && atkId != defId && b.Defender.IncHp < 0;
                bool chainCanKill = isChainAtkSelf && b.Defender.ChainAttackDamage < 0;
                if (!mainCanKill && !chainCanKill)
                    return;

                if (isAtkSelf)
                {
                    primaryAtkHeroId = ResolvePrimaryHeroIdSafe(atkId);
                }
                if (isChainAtkSelf)
                {
                    primaryChainAtkHeroId = chainAtkId == atkId
                        ? primaryAtkHeroId
                        : ResolvePrimaryHeroIdSafe(chainAtkId);
                }
                defenderPreHp = ResolvePlayerCurrentHpSafe(defId);
            }

            var snap = new BattleResolutionSnapshot(
                b.BattleId,
                atkId,
                b.Attacker.HeroId,
                b.Attacker.Point,
                defId,
                b.Defender.HeroId,
                b.Defender.Dodge,
                defenderPreHp,
                b.Defender.IncHp,
                chainAtkId,
                b.Defender.ChainAttackDamage,
                b.IsEnd,
                defendDiceResult,
                counterAttack);

            if (_decisionEngine.TryEvaluateResolution(
                    snap,
                    isAtkSelf,
                    primaryAtkHeroId,
                    isDefSelf,
                    primaryDefHeroId,
                    isChainAtkSelf,
                    primaryChainAtkHeroId,
                    out CutInTriggerEvent trigger)
                && _cfg.IsTriggerEnabled(trigger.Character, trigger.Kind))
            {
                StartPlayback(trigger);
            }
        }

        private void StartPlayback(CutInTriggerEvent trigger)
        {
            if (!_cfg.Enabled
                || _playbackTripped
                || _renderer == null
                || trigger.Character == CutInCharacter.None
                || !_cfg.IsTriggerEnabled(trigger.Character, trigger.Kind))
            {
                return;
            }

            try
            {
                string modDir = Context != null ? Context.Directory : null;
                bool useWitchForm = _cfg.ShouldUseWitchForm(trigger.Character);
                if (!_renderer.PrepareForCharacter(modDir, trigger.Character, trigger.Variant, _cfg.Opacity, useWitchForm))
                {
                    StopPlaybackAndHide();
                    return;
                }

                _activeCharacter = trigger.Character;
                _activeTriggerKind = trigger.Kind;
                _activeVariant = trigger.Variant;
                _activeUseWitchForm = useWitchForm;
                _playTimeSec = 0f;
                _lastTimelineSec = -0.001f;
                _playStartUtc = DateTime.UtcNow;
                _firedCrack1 = false;
                _firedCrack2 = false;
                _skipNextDelta = true;
                _isPlaying = true;

                if (_renderer.TryGetViewportSize(out float vw, out float vh))
                {
                    CutInFrameState firstFrame = CutInTimelineEvaluator.EvaluateFrame(
                        trigger.Character,
                        0f,
                        vw,
                        vh,
                        _sparkleBuffer,
                        useWitchForm);
                    if (useWitchForm)
                    {
                        CutInTimelineEvaluator.EvaluateWitchParticles(
                            0f,
                            0f,
                            vw,
                            vh,
                            _witchFireBuffer,
                            _witchGlowBuffer,
                            _witchButterflyBuffer);
                        _renderer.RenderFrame(
                            trigger.Character,
                            trigger.Variant,
                            in firstFrame,
                            _sparkleBuffer,
                            true,
                            _witchFireBuffer,
                            _witchGlowBuffer,
                            _witchButterflyBuffer);
                    }
                    else
                    {
                        _renderer.RenderFrame(trigger.Character, trigger.Variant, in firstFrame, _sparkleBuffer);
                    }
                }
                else
                {
                    _renderer.HideOverlay();
                }

                if (_updateSub == null)
                {
                    _updateSub = UpdateService.SubscribeUpdate(TickPlayback, Context, ModId);
                }

                _consecutiveUpdateFailures = 0;

                string charName = CutInDecisionEngine.ResolveDisplayName(trigger.Character);
                if (useWitchForm)
                {
                    charName += "（魔女化）";
                }
                string triggerName = CutInDecisionEngine.ResolveTriggerName(trigger.Kind);
                if (trigger.Kind == CutInTriggerKind.Kill)
                {
                    Log.Info(string.Format(
                        "触发论破演出：{0}（{1}，battleId={2}，目标战前HP={3}，战斗伤害={4}）。",
                        charName,
                        triggerName,
                        trigger.BattleId,
                        trigger.DefenderPreHp,
                        trigger.DefenderIncHp));
                }
                else
                {
                    Log.Info(string.Format(
                        "触发论破演出：{0}（{1}，battleId={2}，攻骰={3}，闪避终值={4}）。",
                        charName,
                        triggerName,
                        trigger.BattleId,
                        trigger.AttackerPoint,
                        trigger.DefenderVal));
                }
            }
            catch (Exception ex)
            {
                _consecutiveUpdateFailures++;
                if (!_updateErrorLogged)
                {
                    _updateErrorLogged = true;
                    Log.Warn("启动论破动画异常，已中止本次演出：" + ex.Message);
                }
                if (_consecutiveUpdateFailures >= MaxConsecutiveFaults && !_playbackTripped)
                {
                    _playbackTripped = true;
                    Log.Warn("论破动画驱动连续异常已熔断，离场或热重载配置后自动恢复。");
                }
                StopPlaybackAndHide();
            }
        }

        private void StopPlaybackAndHide()
        {
            _isPlaying = false;
            _skipNextDelta = false;
            _activeCharacter = CutInCharacter.None;
            _activeTriggerKind = CutInTriggerKind.None;
            _activeVariant = CutInPoseVariant.Primary;
            _activeUseWitchForm = false;
            _playTimeSec = 0f;
            _lastTimelineSec = 0f;
            _firedCrack1 = false;
            _firedCrack2 = false;
            _renderer?.HideOverlay();
        }

        private void StopPlaybackAndReleaseSceneResources()
        {
            StopPlaybackAndHide();
            DisposeSub(ref _updateSub);
            _decisionEngine.Reset();
            _renderer?.Dispose();
        }

        private bool TryReadDirectorDodgeState(long expectedDefenderId, out int defendDiceResult, out bool counterAttack)
        {
            defendDiceResult = 0;
            counterAttack = false;

            if (_directorReadTripped)
                return false;

            EnsureDirectorFieldsResolved();
            if (s_defendDiceResultField == null || s_counterAttackField == null)
                return false;

            try
            {
                bool ok = ReadDirectorDodgeStateSafe(expectedDefenderId, out defendDiceResult, out counterAttack);
                _consecutiveDirectorFailures = 0;
                return ok;
            }
            catch (Exception ex)
            {
                defendDiceResult = 0;
                counterAttack = false;
                _consecutiveDirectorFailures++;
                if (!_directorReadErrorLogged)
                {
                    _directorReadErrorLogged = true;
                    Log.Warn("读取 BattleShowDirector 闪避状态异常：" + ex.Message);
                }
                if (_consecutiveDirectorFailures >= MaxConsecutiveFaults && !_directorReadTripped)
                {
                    _directorReadTripped = true;
                    Log.Warn("BattleShowDirector 闪避状态读取连续异常已熔断，离场或热重载配置后自动恢复。");
                }
                return false;
            }
        }

        private void EnsureDirectorFieldsResolved()
        {
            if (s_directorFieldsResolved)
                return;

            s_directorFieldsResolved = true;
            Type dirType = typeof(BattleShowDirector);
            s_defendDiceResultField = RuntimeAssemblyService.FindField(dirType, "defendDiceResult");
            s_counterAttackField = RuntimeAssemblyService.FindField(dirType, "COUNTERATTACK");
            s_directorDefendeIdField = RuntimeAssemblyService.FindField(dirType, "defendeId");

            if ((s_defendDiceResultField == null || s_counterAttackField == null) && !s_directorFieldsWarned)
            {
                s_directorFieldsWarned = true;
                Log.Warn("未能解析 BattleShowDirector 闪避结算字段（defendDiceResult / COUNTERATTACK），论破演出已安全停用；如游戏更新请检查字段变更。");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadDirectorDodgeStateSafe(long expectedDefenderId, out int defendDiceResult, out bool counterAttack)
        {
            defendDiceResult = 0;
            counterAttack = false;

            BattleSceneController ctrl = BattleSceneController.inst;
            if (ctrl == null)
                return false;

            BattleShowDirector director = ctrl.directorManager;
            if (director == null)
                return false;

            if (s_directorDefendeIdField != null)
            {
                long directorDefId = (long)s_directorDefendeIdField.GetValue(director);
                if (directorDefId != 0L && directorDefId != expectedDefenderId)
                    return false;
            }

            defendDiceResult = (int)s_defendDiceResultField.GetValue(director);
            counterAttack = (bool)s_counterAttackField.GetValue(director);
            return true;
        }

        private bool IsScopeCurrentlyEligible()
        {
            if (_scopeTripped)
                return false;

            try
            {
                ReadScopeFlagsSafe(
                    out bool isBattleScene,
                    out bool isRoomRunning,
                    out bool isWatcher,
                    out bool isReplay);

                _consecutiveScopeFailures = 0;
                return CutInDecisionEngine.IsScopeEligible(
                    _cfg.Enabled,
                    isBattleScene,
                    isRoomRunning,
                    isWatcher,
                    isReplay);
            }
            catch (Exception ex)
            {
                _consecutiveScopeFailures++;
                if (!_scopeErrorLogged)
                {
                    _scopeErrorLogged = true;
                    Log.Warn("检查战斗作用域状态异常：" + ex.Message);
                }
                if (_consecutiveScopeFailures >= MaxConsecutiveFaults && !_scopeTripped)
                {
                    _scopeTripped = true;
                    Log.Warn("战斗作用域状态检查连续异常已熔断，离场或热重载配置后自动恢复。");
                }
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadScopeFlagsSafe(
            out bool isBattleScene,
            out bool isRoomRunning,
            out bool isWatcher,
            out bool isReplay)
        {
            isBattleScene = false;
            isRoomRunning = false;
            isWatcher = false;
            isReplay = false;

            if (SceneManager.hasInstance)
            {
                SceneManager sm = SceneManager.inst;
                if (sm != null && sm.currentType != null)
                {
                    isBattleScene = sm.currentType.Value == SceneType.Battle;
                }
            }

            if (!GameLogicManager.hasInstance)
                return;

            GameLogicManager gm = GameLogicManager.inst;
            if (gm == null)
                return;

            RoomLogic room = gm.room;
            if (room != null && room.roomController != null)
            {
                isRoomRunning = room.roomController.roomStateType == RoomStateType.RUNNING;
            }

            WatchLogic watch = gm.watch;
            if (watch != null)
            {
                isWatcher = watch.PlayerIsWatcher();
            }

            ReplayLogic replay = gm.replay;
            if (replay != null && replay.Session != null)
            {
                isReplay = replay.Session.IsReplay;
            }
        }

        private bool IsSelfControlledPlayer(long playerId)
        {
            if (playerId == 0 || _playerQueryTripped)
                return false;

            try
            {
                bool res = Players.IsSelf(playerId);
                _consecutivePlayerQueryFailures = 0;
                return res;
            }
            catch (Exception ex)
            {
                RecordPlayerQueryFault("校验本机玩家身份异常", ex);
                return false;
            }
        }

        private int ResolvePrimaryHeroIdSafe(long playerId)
        {
            if (playerId == 0 || _playerQueryTripped)
                return 0;

            try
            {
                int heroId = ReadPrimaryHeroIdCore(playerId);
                _consecutivePlayerQueryFailures = 0;
                return heroId;
            }
            catch (Exception ex)
            {
                RecordPlayerQueryFault("查询本机角色 HeroId 异常", ex);
                return 0;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadPrimaryHeroIdCore(long playerId)
        {
            BattlePlayerData pd = Players.Get(playerId);
            return pd != null && pd.player != null && pd.player.Hero != null
                ? pd.player.Hero.HeroId
                : 0;
        }

        private int ResolvePlayerCurrentHpSafe(long playerId)
        {
            if (playerId == 0 || _playerQueryTripped)
                return 0;

            try
            {
                int hp = ReadPlayerCurrentHpCore(playerId);
                _consecutivePlayerQueryFailures = 0;
                return hp;
            }
            catch (Exception ex)
            {
                RecordPlayerQueryFault("查询防御方战前生命值异常", ex);
                return 0;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadPlayerCurrentHpCore(long playerId)
        {
            BattlePlayerData pd = Players.Get(playerId);
            return pd != null && pd.Property != null && pd.Property.HP != null
                ? pd.Property.HP.Value
                : 0;
        }

        private void RecordPlayerQueryFault(string label, Exception ex)
        {
            _consecutivePlayerQueryFailures++;
            if (!_playerQueryErrorLogged)
            {
                _playerQueryErrorLogged = true;
                Log.Warn(label + "：" + ex.Message);
            }
            if (_consecutivePlayerQueryFailures >= MaxConsecutiveFaults && !_playerQueryTripped)
            {
                _playerQueryTripped = true;
                Log.Warn("玩家身份/角色查询连续异常已熔断，离场或热重载配置后自动恢复。");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadSafeUnscaledDeltaTime()
        {
            float dt = UnityTime.UnscaledDeltaTime;
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f)
                return 0f;
            return dt > MaxFrameDeltaSec ? MaxFrameDeltaSec : dt;
        }
    }
}
