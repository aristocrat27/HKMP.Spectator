using System;
using HKMP.Spectator.Shared;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private void RequestTargetInfoImmediately()
        {
            if (_hasTarget && _requestTargetInfo != null)
            {
                _requestTargetInfo(_targetPlayerId);
            }
        }

        private void ClearServerTargetSubscription()
        {
            ClearPendingTargetInfoPackets();
            _targetStats = null;
            _targetPlayerId = ushort.MaxValue;
            _viewerRoster.Clear();
            _nextViewerRosterRequestAt = 0f;

            if (_spectating && _requestTargetInfo != null)
            {
                _requestTargetInfo(ushort.MaxValue);
            }
        }

        public void OnTargetInfoReceived(TargetInfoPacket packet)
        {
            if (packet != null && packet.TargetPlayerId == _targetPlayerId)
                System.Threading.Interlocked.Exchange(ref _pendingTargetInfo, packet);
        }

        private void ProcessPendingTargetInfoPackets()
        {
            var packet = System.Threading.Interlocked.Exchange(ref _pendingTargetInfo, null);
            if (packet != null) ProcessTargetInfoPacket(packet);
        }

        private void ClearPendingTargetInfoPackets()
        {
            System.Threading.Interlocked.Exchange(ref _pendingTargetInfo, null);
        }

        private void ProcessTargetInfoPacket(TargetInfoPacket packet)
        {
            if (!_spectating || !_followingTarget || !_hasTarget || packet == null ||
                packet.TargetPlayerId != _targetPlayerId)
            {
                return;
            }

            _targetStats = packet.HasStats ? packet : null;

            if (!packet.Exists ||
                ((_mode == SpectatorMode.Round || _roundDeathSpectator) &&
                 SpectatorClientAddon.IsRoundPlayerDead(packet.TargetPlayerId)))
            {
                CycleTarget(1);
                return;
            }

            string receivedScene = packet.SceneName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(receivedScene))
            {
                return;
            }

            string currentScene = SafeCurrentScene();
            bool sceneChanged = !string.Equals(
                currentScene,
                receivedScene,
                StringComparison.OrdinalIgnoreCase);

            float cameraZ = GameCameras.instance != null &&
                            GameCameras.instance.cameraController != null
                ? GameCameras.instance.cameraController.transform.position.z
                : _lastTargetPosition.z;

            if (IsFinite(packet.X) && IsFinite(packet.Y))
            {
                _lastTargetPosition = new Vector3(
                    packet.X,
                    packet.Y,
                    cameraZ);
            }

            bool targetEnteredDifferentScene = !string.Equals(
                _targetScene,
                receivedScene,
                StringComparison.OrdinalIgnoreCase);
            if (targetEnteredDifferentScene)
            {
                ResetFollowPositionHistory();
                _followSceneTransitionRetryCount = 0;
                _nextFollowSceneTransitionAttemptAt = 0f;
            }
            _targetScene = receivedScene;

            if (targetEnteredDifferentScene && !packet.CameraStateAvailable)
            {
                _targetEntryGateName = string.Empty;
                _targetEntryGateKnown = false;
                _targetSceneTransitionMetadataAvailable = false;
                _targetSceneLoadVisualization = (int)GameManager.SceneLoadVisualizations.Default;
            }

            if (packet.CameraStateAvailable)
            {
                _targetSceneTransitionMetadataAvailable = true;
                _targetSceneLoadVisualization = packet.SceneLoadVisualization;
            }

            if (packet.CameraStateAvailable &&
                IsFinite(packet.ZoomFactor))
            {
                _targetEntryGateName = packet.EntryGateName ?? string.Empty;
                _targetEntryGateKnown = packet.EntryGateKnown;
                _targetZoomFactor = Mathf.Clamp(
                    packet.ZoomFactor,
                    MinimumZoom,
                    MaximumZoom);
                if (!_targetZoomInitialized)
                {
                    _followZoomAdjustment = 0f;
                    _targetZoomInitialized = true;
                }

                _desiredZoom = Mathf.Clamp(
                    _targetZoomFactor + _followZoomAdjustment,
                    MinimumZoom,
                    MaximumZoom);
            }

            if (!sceneChanged)
            {
                ClearPendingFollowTransition();
                return;
            }

            if (!string.Equals(
                    _pendingTargetTransitionScene,
                    receivedScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                _pendingTargetTransitionScene = receivedScene;
                _pendingTargetTransitionStartedAt = Time.unscaledTime;
                _nextFollowSceneTransitionAttemptAt = 0f;
            }
        }

        private void TryBeginPendingFollowSceneTransition()
        {
            if (!_spectating || !_followingTarget || !_hasTarget ||
                _transitionInProgress ||
                _externalSceneTransitionInProgress ||
                (_roundDeathSpectator &&
                 (!_roundDeathRespawnCompleted || _returnToBenchRequested)) ||
                string.IsNullOrWhiteSpace(_pendingTargetTransitionScene))
            {
                return;
            }

            string destinationScene = _pendingTargetTransitionScene;
            string currentScene = SafeCurrentScene();
            if (string.Equals(
                    currentScene,
                    destinationScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                ClearPendingFollowTransition();
                RequestFollowLockFadeRelease();
                return;
            }

            float now = Time.unscaledTime;
            if (now < _nextFollowSceneTransitionAttemptAt)
            {
                return;
            }

            GameManager gameManager = GameManager.instance;
            if (gameManager == null || HeroController.instance == null ||
                gameManager.IsInSceneTransition ||
                gameManager.IsLoadingSceneTransition)
            {
                return;
            }

            string radianceGate = SpectatorVisionOverride.RadianceGate(destinationScene);
            bool targetGateHasName =
                _targetEntryGateKnown &&
                !string.IsNullOrWhiteSpace(_targetEntryGateName);
            TransitionPoint sourcePoint = FindTransitionToScene(destinationScene);
            bool sourcePointGateAvailable = sourcePoint != null &&
                                            !string.IsNullOrWhiteSpace(sourcePoint.entryPoint);
            bool gateWaitExpired = _pendingTargetTransitionStartedAt >= 0f &&
                                   now - _pendingTargetTransitionStartedAt >=
                                   TargetSceneGateWaitTimeout;

            if (radianceGate == null && !targetGateHasName && !sourcePointGateAvailable && !gateWaitExpired)
            {
                _nextFollowSceneTransitionAttemptAt = now + 0.03f;
                return;
            }

            string gateName = radianceGate ?? (targetGateHasName
                ? _targetEntryGateName
                : sourcePointGateAvailable ? sourcePoint.entryPoint : "door");

            if (_followSceneTransitionRetryCount > MaximumFollowSceneTransitionRetries)
            {
                _pendingTargetTransitionScene = string.Empty;
                _pendingTargetTransitionStartedAt = -1f;
                _nextFollowSceneTransitionAttemptAt = 0f;
                RequestFollowLockFadeRelease();
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Could not synchronize the follow camera with the target scene after repeated attempts.");
                return;
            }

            _followSceneTransitionRetryCount++;
            _nextFollowSceneTransitionAttemptAt =
                now + FollowSceneTransitionRetryInterval;
            BeginFollowSceneTransition(destinationScene, gateName, sourcePoint);
        }
    }
}
