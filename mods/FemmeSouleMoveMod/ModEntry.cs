using System;
using CesiumLoader.SDK;
using CesiumLoader.SDK.Engine;
using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Mods;

namespace FemmeSouleMoveMod
{
    public static class ModEntry
    {
        public static void Main()
        {
            SdkManifest.ExportSidecar();
            ModBase.Run(new FemmeSouleMoveController(), tag: "FemmeSouleMove");
        }
    }

    public sealed class FemmeSouleMoveController : ModBase
    {
        private const float BaseReferenceHeight = 1080f;
        private const float BaseDisplayWidthAt1080p = 160f;
        private const float MaxFrameDeltaSec = 0.1f;
        private const float HostRetryIntervalSec = 0.5f;
        private const int MaxHostRetryCount = 10;

        private readonly ModConfigModel _cfg = new ModConfigModel();
        private OverlayRenderer _renderer;

        private bool _orbitInitialized;
        private float _normalizedProgress;
        private float _stridePhaseRad;
        private float _dodgeIntensity;
        private bool _hasLastPointer;
        private float _lastPointerX;
        private float _lastPointerY;
        private bool _hasRimIdleStart;
        private DateTime _rimIdleStartUtc;
        private bool _runtimeErrorLogged;
        private bool _assetFailedHalted;
        private bool _hostRetryExhausted;
        private int _hostRetryCount;
        private DateTime _nextHostRetryUtc;

        public override string Name => "这是何物";
        public override string Version => "1.1.1";
        public override string Author => "rekaime";
        public override string Description =>
            "一只喝酒的小妹妹觉得你的游戏界面布局空空就爬过来了。";

        public override void OnInitialize()
        {
            if (Config != null)
            {
                ModConfigModel.PopulateDefaults(Config);
                Config.SaveIfDirty();
                _cfg.LoadFrom(Config);
            }

            _renderer = new OverlayRenderer(Log);
            _orbitInitialized = false;
            _stridePhaseRad = 0f;
            ResetDodgeState();
            ResetRetryState();

            if (_cfg.Enabled)
            {
                TryInitAndRenderOnce();
            }

            Log.Info(string.Format(
                "这是何物 v{0} 已就绪（enabled={1}，方向={2}，速度={3:F0}px/s，倍率={4:F2}，圆角={5:F0}px，弹性={6:F2}，步频={7:F2}s，躲避={8:F2}x）。",
                Version,
                _cfg.Enabled,
                _cfg.Clockwise ? "顺时针" : "逆时针",
                _cfg.SpeedPxPerSec,
                _cfg.Scale,
                _cfg.CornerRadiusPx,
                _cfg.WobbleStrength,
                _cfg.StridePeriodSec,
                _cfg.MouseDodgeMultiplier));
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
                ResetRetryState();

                if (!_cfg.Enabled)
                {
                    ResetDodgeState();
                    _renderer?.Dispose();
                    Log.Info("配置已关闭「这是何物」，巡边浮层已即时移除。");
                    return;
                }

                if (_cfg.MouseDodgeMultiplier <= 1.001f)
                {
                    ResetDodgeState();
                }

                TryInitAndRenderOnce();
                Log.Info(string.Format(
                    "配置已热重载（方向={0}，速度={1:F0}px/s，倍率={2:F2}，圆角={3:F0}px，弹性={4:F2}，不透明度={5:F2}，躲避={6:F2}x）。",
                    _cfg.Clockwise ? "顺时针" : "逆时针",
                    _cfg.SpeedPxPerSec,
                    _cfg.Scale,
                    _cfg.CornerRadiusPx,
                    _cfg.WobbleStrength,
                    _cfg.Opacity,
                    _cfg.MouseDodgeMultiplier));
            }
            catch (Exception ex)
            {
                Log.Warn("热重载配置失败：" + ex.Message);
            }
        }

        public override void OnUpdate()
        {
            if (!_cfg.Enabled || _renderer == null || _assetFailedHalted || _hostRetryExhausted)
                return;

            try
            {
                float dt = ReadSafeUnscaledDeltaTime();

                if (!_renderer.IsReady)
                {
                    DateTime nowUtc = DateTime.UtcNow;
                    if (_nextHostRetryUtc > DateTime.MinValue && nowUtc < _nextHostRetryUtc)
                    {
                        if ((_nextHostRetryUtc - nowUtc).TotalSeconds > HostRetryIntervalSec + 1.0)
                        {
                            _nextHostRetryUtc = nowUtc.AddSeconds(HostRetryIntervalSec);
                        }
                        return;
                    }

                    if (!TryEnsureReady(countAsRetry: true))
                        return;
                }

                if (!_renderer.TryGetViewportSize(out float vw, out float vh))
                    return;

                UpdateOrbitAndRender(vw, vh, dt);
            }
            catch (Exception ex)
            {
                if (!_runtimeErrorLogged)
                {
                    _runtimeErrorLogged = true;
                    Log.Warn("更新巡边角色状态异常，已停止报错刷屏：" + ex.Message);
                }
            }
        }

        public override void OnUnload()
        {
            ResetDodgeState();
            ResetRetryState();
            _renderer?.Dispose();
            _renderer = null;
            _orbitInitialized = false;
        }

        private void ResetDodgeState()
        {
            _dodgeIntensity = 0f;
            _hasLastPointer = false;
            _lastPointerX = 0f;
            _lastPointerY = 0f;
            _hasRimIdleStart = false;
            _rimIdleStartUtc = DateTime.MinValue;
        }

        private void ResetRetryState()
        {
            _runtimeErrorLogged = false;
            _assetFailedHalted = false;
            _hostRetryExhausted = false;
            _hostRetryCount = 0;
            _nextHostRetryUtc = DateTime.MinValue;
            _renderer?.ResetFailureState();
        }

        private void TryInitAndRenderOnce()
        {
            if (!TryEnsureReady(countAsRetry: false))
                return;

            if (_renderer.TryGetViewportSize(out float vw, out float vh))
            {
                UpdateOrbitAndRender(vw, vh, 0f);
            }
        }

        private bool TryEnsureReady(bool countAsRetry)
        {
            if (_renderer == null)
                return false;

            string modDir = Context != null ? Context.Directory : null;
            EnsureReadyResult status = _renderer.EnsureReady(modDir, _cfg);
            if (status == EnsureReadyResult.Ready)
            {
                _hostRetryCount = 0;
                _nextHostRetryUtc = DateTime.MinValue;
                return true;
            }

            if (status == EnsureReadyResult.AssetFailed)
            {
                _assetFailedHalted = true;
                return false;
            }

            _nextHostRetryUtc = DateTime.UtcNow.AddSeconds(HostRetryIntervalSec);
            if (countAsRetry)
            {
                _hostRetryCount++;
                if (_hostRetryCount >= MaxHostRetryCount)
                {
                    _hostRetryExhausted = true;
                    Log.Warn(string.Format(
                        "巡边浮层宿主在 {0} 次重试后仍未就绪，已停止自动重试（可在工具箱重新保存配置触发恢复）。",
                        MaxHostRetryCount));
                }
            }

            return false;
        }

        private void UpdateOrbitAndRender(float viewportWidth, float viewportHeight, float dt)
        {
            float resScale = viewportHeight / BaseReferenceHeight;
            if (resScale < 0.25f) resScale = 0.25f;

            float spriteAspect = ComputeSpriteAspectRatio();
            float displayW = BaseDisplayWidthAt1080p * _cfg.Scale * resScale;
            float displayH = displayW / spriteAspect;
            float cornerRadius = _cfg.CornerRadiusPx * resScale;
            float speedPx = _cfg.SpeedPxPerSec * resScale;

            var spec = new ViewportEdgeOrbit.OrbitSpec(
                viewportWidth,
                viewportHeight,
                displayW,
                displayH,
                cornerRadius,
                ModConfigModel.InternalBaseSpanRatio,
                ModConfigModel.InternalSkirtHeightRatio,
                _cfg.WobbleStrength);

            if (!_orbitInitialized)
            {
                _normalizedProgress = ViewportEdgeOrbit.ComputeBottomCenterProgress(spec);
                _orbitInitialized = true;
            }
            else if (dt > 0f)
            {
                ViewportEdgeOrbit.DodgeSample dodge = EvaluateMouseDodge(spec, viewportWidth, viewportHeight, displayW, displayH, dt);
                _stridePhaseRad = ViewportEdgeOrbit.AdvanceStridePhase(
                    _stridePhaseRad,
                    dt,
                    _cfg.StridePeriodSec,
                    dodge.CadenceMultiplier);
                _normalizedProgress = ViewportEdgeOrbit.AdvanceProgress(
                    _normalizedProgress,
                    speedPx * dodge.SpeedMultiplier,
                    dt,
                    _cfg.Clockwise,
                    spec,
                    _stridePhaseRad);
            }

            ViewportEdgeOrbit.Pose pose = ViewportEdgeOrbit.Evaluate(spec, _normalizedProgress, _stridePhaseRad, _cfg.Clockwise);
            _renderer.ApplyTransform(
                pose.X,
                pose.Y,
                displayW,
                displayH,
                pose.RotationDeg,
                pose.ScaleX,
                pose.ScaleY,
                pose.FlipX);
        }

        private ViewportEdgeOrbit.DodgeSample EvaluateMouseDodge(
            ViewportEdgeOrbit.OrbitSpec spec,
            float viewportWidth,
            float viewportHeight,
            float displayW,
            float displayH,
            float dt)
        {
            if (_cfg.MouseDodgeMultiplier <= 1.001f)
            {
                if (_dodgeIntensity > 0f || _hasLastPointer)
                {
                    ResetDodgeState();
                }
                return new ViewportEdgeOrbit.DodgeSample(1f, 1f);
            }

            float targetIntensity = 0f;
            if (_renderer.TryGetPointerCanvasPosition(viewportWidth, viewportHeight, out float mx, out float my, out bool usedStageFallback))
            {
                bool ignoreAsGhostCursor = false;
                if (usedStageFallback)
                {
                    bool nearRim = ViewportEdgeOrbit.IsPointerNearOuterRim(mx, my, viewportWidth, viewportHeight);
                    bool moved = !_hasLastPointer
                        || Math.Abs(mx - _lastPointerX) >= ViewportEdgeOrbit.PointerRimMoveThresholdPx
                        || Math.Abs(my - _lastPointerY) >= ViewportEdgeOrbit.PointerRimMoveThresholdPx;

                    _hasLastPointer = true;
                    _lastPointerX = mx;
                    _lastPointerY = my;

                    if (!nearRim || moved)
                    {
                        _hasRimIdleStart = false;
                    }
                    else
                    {
                        DateTime nowUtc = DateTime.UtcNow;
                        if (!_hasRimIdleStart || nowUtc < _rimIdleStartUtc)
                        {
                            _hasRimIdleStart = true;
                            _rimIdleStartUtc = nowUtc;
                        }
                    }

                    ignoreAsGhostCursor = nearRim
                        && _hasRimIdleStart
                        && (DateTime.UtcNow - _rimIdleStartUtc).TotalSeconds >= ViewportEdgeOrbit.PointerRimIdleTimeoutSec;
                }
                else
                {
                    _hasLastPointer = false;
                    _hasRimIdleStart = false;
                }

                if (!ignoreAsGhostCursor)
                {
                    ViewportEdgeOrbit.Pose curPose = ViewportEdgeOrbit.Evaluate(spec, _normalizedProgress, _stridePhaseRad, _cfg.Clockwise);
                    ViewportEdgeOrbit.ComputeVisualCenter(curPose, displayH, out float cx, out float cy);
                    float shortSide = Math.Min(viewportWidth, viewportHeight);
                    targetIntensity = ViewportEdgeOrbit.ComputeDodgeTargetIntensity(mx, my, cx, cy, displayW, shortSide);
                }
            }
            else
            {
                _hasLastPointer = false;
                _hasRimIdleStart = false;
            }

            _dodgeIntensity = ViewportEdgeOrbit.StepDodgeIntensity(_dodgeIntensity, targetIntensity, dt);
            return ViewportEdgeOrbit.EvaluateDodgeMultipliers(_dodgeIntensity, _cfg.MouseDodgeMultiplier);
        }

        private float ComputeSpriteAspectRatio()
        {
            float texW = _renderer.TextureWidth > 0 ? _renderer.TextureWidth : 480f;
            float texH = _renderer.TextureHeight > 0 ? _renderer.TextureHeight : 420f;
            float ratio = texW / Math.Max(1f, texH);
            return ratio > 0.05f ? ratio : 1f;
        }

        private static float ReadSafeUnscaledDeltaTime()
        {
            float dt = UnityTime.UnscaledDeltaTime;
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f)
                return 0f;
            return dt > MaxFrameDeltaSec ? MaxFrameDeltaSec : dt;
        }
    }
}
