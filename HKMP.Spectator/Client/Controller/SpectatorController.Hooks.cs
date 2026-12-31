using System;
using HKMP.Spectator.Shared;
using UnityEngine;
namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private float _nextCameraStateSendAt;
        private string _lastEntryGateName = string.Empty;
        private string _lastEntryGateScene = string.Empty;
        private int _lastSceneLoadVisualization;
        private bool _lastPreventCameraFadeOut;
        private bool _lastWaitForSceneTransitionCameraFade = true;
        private bool _lastAlwaysUnloadUnusedAssets;

        private SpectatorCameraStatePacket _lastSentCamera;
        private float _nextCameraHeartbeat;

        private void SendLocalCameraStateIfDue()
        {
            if (!SpectatorClientAddon.CaptureRequested)
            {
                _lastSentCamera = null;
                return;
            }
            if (_sendCameraState == null ||
                Time.unscaledTime < _nextCameraStateSendAt ||
                GameManager.instance == null ||
                HeroController.instance == null ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null ||
                GameCameras.instance.tk2dCam == null)
            {
                return;
            }

            _nextCameraStateSendAt = Time.unscaledTime + CameraStateSendInterval;
            string sceneName = SafeCurrentScene();
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                return;
            }

            bool entryGateKnown = string.Equals(
                _lastEntryGateScene,
                sceneName,
                StringComparison.OrdinalIgnoreCase);
            string entryGate = string.Empty;

            if (entryGateKnown && GameManager.instance != null)
            {
                try
                {
                    entryGate = GameManager.instance.GetEntryGateName() ?? string.Empty;
                }
                catch
                {
                    entryGate = string.Empty;
                }

                if (string.IsNullOrWhiteSpace(entryGate))
                {
                    entryGate = _lastEntryGateName ?? string.Empty;
                }

                entryGate = entryGate.Trim();
                entryGateKnown = !string.IsNullOrWhiteSpace(entryGate);
            }

            float zoomFactor = GameCameras.instance.tk2dCam.ZoomFactor;
            if (!IsFinite(zoomFactor))
            {
                return;
            }

            PlayerData playerData = PlayerData.instance;
            bool statsAvailable = playerData != null;
            int health = statsAvailable ? Mathf.Clamp(playerData.health, 0, 99) : 0;
            int maxHealth = statsAvailable ? Mathf.Clamp(playerData.CurrentMaxHealth, 0, 99) : 0;
            int blueHealth = statsAvailable ? Mathf.Clamp(playerData.GetInt(nameof(PlayerData.healthBlue)), 0, 99) : 0;
            bool joni = statsAvailable && playerData.GetBool(nameof(PlayerData.equippedCharm_27));
            bool twister = statsAvailable && playerData.GetBool(nameof(PlayerData.equippedCharm_33));
            bool bound = statsAvailable && BossSequenceController.BoundSoul;
            int maxSoul = statsAvailable
                ? bound ? 33 : Mathf.Clamp(playerData.maxMP + playerData.MPReserveMax, 33, 198)
                : 0;
            int soul = statsAvailable
                ? Mathf.Clamp(playerData.MPCharge + (bound ? 0 : playerData.MPReserve), 0, maxSoul)
                : 0;

            zoomFactor = Mathf.Clamp(zoomFactor, MinimumZoom, MaximumZoom);
            var last = _lastSentCamera;
            if (last != null && Time.unscaledTime < _nextCameraHeartbeat &&
                last.SceneName == sceneName && last.EntryGateKnown == entryGateKnown &&
                last.EntryGateName == entryGate && last.ZoomFactor == zoomFactor &&
                last.SceneLoadVisualization == _lastSceneLoadVisualization &&
                last.PreventCameraFadeOut == _lastPreventCameraFadeOut &&
                last.WaitForSceneTransitionCameraFade == _lastWaitForSceneTransitionCameraFade &&
                last.AlwaysUnloadUnusedAssets == _lastAlwaysUnloadUnusedAssets &&
                last.StatsAvailable == statsAvailable && last.Health == health && last.MaxHealth == maxHealth &&
                last.BlueHealth == blueHealth && last.Joni == joni && last.SpellTwister == twister &&
                last.Soul == soul && last.MaxSoul == maxSoul) return;

            _nextCameraHeartbeat = Time.unscaledTime + 0.25f;
            _lastSentCamera = new SpectatorCameraStatePacket(
                sceneName,
                zoomFactor,
                entryGateKnown,
                entryGate,
                _lastSceneLoadVisualization,
                _lastPreventCameraFadeOut,
                _lastWaitForSceneTransitionCameraFade,
                _lastAlwaysUnloadUnusedAssets,
                statsAvailable,
                health,
                maxHealth,
                soul,
                maxSoul,
                blueHealth,
                joni,
                twister);
            _sendCameraState(_lastSentCamera);
        }

        private void OnGameManagerBeginSceneTransition(
            On.GameManager.orig_BeginSceneTransition orig,
            GameManager self,
            GameManager.SceneLoadInfo info)
        {
            bool captureLocalTransitionInfo = !_spectating && info != null;
            bool spectatorTransition = _spectating && _transitionInProgress && info != null;
            bool externalRoundDeathTransition = _spectating &&
                                                _roundDeathSpectator &&
                                                !_transitionInProgress &&
                                                info != null &&
                                                !string.IsNullOrWhiteSpace(info.SceneName);
            if (externalRoundDeathTransition)
            {
                BeginExternalRoundDeathSceneTransition(info.SceneName);
            }
            bool followTransition = spectatorTransition && _followTransitionArmed &&
                                    string.Equals(
                                        info.SceneName,
                                        _transitionDestinationScene,
                                        StringComparison.OrdinalIgnoreCase);
            if (spectatorTransition)
            {
                _visionOverride.Restore();
            }

            orig(self, info);

            if (captureLocalTransitionInfo && info != null)
            {
                _lastEntryGateScene = info.SceneName ?? string.Empty;
                _lastEntryGateName = info.EntryGateName ?? string.Empty;
                _lastSceneLoadVisualization = (int)info.Visualization;
                _lastPreventCameraFadeOut = info.PreventCameraFadeOut;
                _lastWaitForSceneTransitionCameraFade = info.WaitForSceneTransitionCameraFade;
                _lastAlwaysUnloadUnusedAssets = info.AlwaysUnloadUnusedAssets;
            }

            if (spectatorTransition && info != null &&
                !string.IsNullOrWhiteSpace(info.SceneName))
            {
                _transitionDestinationScene = info.SceneName;
                if (!string.IsNullOrWhiteSpace(info.EntryGateName))
                {
                    _transitionDestinationEntryGateName = info.EntryGateName;
                }
            }

            if (followTransition)
            {
                _followTransitionArmed = false;
            }
        }

        private void NotifySpectatorStateChanged(SpectatorMode mode)
        {
            if (_sendSpectatorState == null)
            {
                return;
            }

            unchecked
            {
                _stateRequestSequence++;
                if (_stateRequestSequence == 0)
                {
                    _stateRequestSequence++;
                }
            }

            _latestStateRequestId = _stateRequestSequence;
            _lastStateResponseRequestId = 0;
            _lastStateResponseAccepted = false;
            _sendSpectatorState(mode, _latestStateRequestId);
        }

        internal uint RetrySpectatorStateRequest()
        {
            if (!_spectating)
            {
                return 0;
            }

            NotifySpectatorStateChanged(_mode);
            return _latestStateRequestId;
        }

        internal bool TryGetStateResponse(uint requestId, out bool accepted)
        {
            accepted = false;
            if (requestId == 0 || _lastStateResponseRequestId != requestId)
            {
                return false;
            }

            accepted = _lastStateResponseAccepted;
            return true;
        }

        public void OnSpectatorStateResponse(SpectatorStateResponsePacket packet)
        {
            if (packet == null ||
                packet.RequestId == 0 ||
                packet.RequestId != _latestStateRequestId)
            {
                return;
            }

            _lastStateResponseRequestId = packet.RequestId;
            _lastStateResponseAccepted = packet.Accepted;
            if (packet.Accepted)
            {
                if (_spectating && _followingTarget && _hasTarget) RequestTargetInfoImmediately();
                return;
            }

            if (_roundDeathSpectator &&
                packet.CurrentMode == SpectatorMode.None &&
                (_roundEndedWaitingForRespawn || _roundsBenchReturnObserved || !SpectatorClientAddon.IsRoundActive() ||
                 SpectatorClientAddon.IsSuppressedRoundDeathPending ||
                 SpectatorClientAddon.WasSuppressedRoundDeathAccepted))
            {
                return;
            }

            ApplyAuthoritativeSpectatorMode(packet.CurrentMode);
        }

        internal void AbortRoundDeathSpectatingForNativeDeath()
        {
            if (_spectating && _roundDeathSpectator)
            {
                StopSpectating(false);
            }
        }

        private void ApplyAuthoritativeSpectatorMode(SpectatorMode mode)
        {
            if (mode != SpectatorMode.Free && mode != SpectatorMode.Round)
            {
                if (_spectating)
                {
                    StopSpectating(false);
                }

                return;
            }

            if (!_spectating)
            {
                Vector3 restorePosition = _frozenHeroPosition;
                Quaternion restoreRotation = _frozenHeroRotation;
                HeroController hero = HeroController.instance;
                if (hero != null)
                {
                    hero.transform.position = restorePosition;
                    hero.transform.rotation = restoreRotation;
                }

                if (BeginSpectating(mode, false, false))
                {
                    _frozenHeroPosition = restorePosition;
                    _frozenHeroRotation = restoreRotation;
                }

                return;
            }

            if (_mode != mode)
            {
                SetSpectatorMode(mode, false);
            }
        }

    }
}
