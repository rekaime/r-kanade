using System;
using System.IO;
using System.Runtime.CompilerServices;
using CesiumLoader.SDK.Audio;
using CesiumLoader.SDK.Logging;
using SdkPath = CesiumLoader.SDK.IO.Path;

namespace ManosabaRefuteCutInMod
{
    /// <summary>
    /// 碎玻璃双段音效播放器（仅播放 Crack_01 初裂 + Crack_02 爆碎，不叠加语音）：
    /// - 通过 AudioService.PlayOneShot(filePath, ...) 复用 SDK 内部后端与缓存：
    ///   优先尝试 UnityAudioBackend（首次解码后复用 _clipCache）；不可用时 Android 走 AndroidAudioBackend
    ///   （MediaPlayer 池直放文件）、Windows 走 NativeAudioBackend；
    /// - 不调用 AudioService.UnloadClip（SDK UnloadClip 仅移出字典不销毁原生 AudioClip，反复卸载会造成泄漏）。
    /// </summary>
    internal sealed class CutInAudioPlayer
    {
        private const string Crack1FileName = "crack_01.wav";
        private const string Crack2FileName = "crack_02.wav";
        private const int MaxConsecutivePlayFailures = 3;

        private readonly ModLogger _log;
        private string _crack1Path;
        private string _crack2Path;
        private bool _missingCrack1Logged;
        private bool _missingCrack2Logged;
        private bool _playErrorLogged;
        private int _consecutivePlayFailures;
        private bool _audioTripped;

        public CutInAudioPlayer(ModLogger log)
        {
            _log = log;
        }

        public void ResetFailureState()
        {
            _missingCrack1Logged = false;
            _missingCrack2Logged = false;
            _playErrorLogged = false;
            _consecutivePlayFailures = 0;
            _audioTripped = false;
        }

        public void EnsurePaths(string modDir)
        {
            if (!string.IsNullOrEmpty(_crack1Path) && !string.IsNullOrEmpty(_crack2Path))
                return;

            string root = !string.IsNullOrEmpty(modDir)
                ? modDir
                : SdkPath.GetModDirectory("ManosabaRefuteCutInMod");

            _crack1Path = SdkPath.Combine(root, "sounds", Crack1FileName);
            _crack2Path = SdkPath.Combine(root, "sounds", Crack2FileName);
        }

        public void PlayCrack1(string modDir, float volume)
        {
            EnsurePaths(modDir);
            PlayFile(_crack1Path, volume, ref _missingCrack1Logged);
        }

        public void PlayCrack2(string modDir, float volume)
        {
            EnsurePaths(modDir);
            PlayFile(_crack2Path, volume, ref _missingCrack2Logged);
        }

        private void PlayFile(string filePath, float volume, ref bool missingLogged)
        {
            if (_audioTripped || volume <= 0.001f || string.IsNullOrEmpty(filePath))
                return;

            if (!File.Exists(filePath))
            {
                if (!missingLogged)
                {
                    missingLogged = true;
                    _log?.Warn("未找到碎玻璃音效文件：" + filePath);
                }
                return;
            }

            try
            {
                PlayOneShotSafe(filePath, volume);
                _consecutivePlayFailures = 0;
            }
            catch (Exception ex)
            {
                _consecutivePlayFailures++;
                if (!_playErrorLogged)
                {
                    _playErrorLogged = true;
                    _log?.Warn("播放碎玻璃音效异常（将静默继续演出）：" + ex.Message);
                }
                if (_consecutivePlayFailures >= MaxConsecutivePlayFailures && !_audioTripped)
                {
                    _audioTripped = true;
                    _log?.Warn("碎玻璃音效连续异常已熔断（画面演出不受影响），离场或热重载配置后自动恢复。");
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PlayOneShotSafe(string filePath, float volume)
        {
            if (!AudioService.IsAvailable)
                return;
            AudioService.PlayOneShot(filePath, volume, AudioChannel.Sfx);
        }
    }
}
