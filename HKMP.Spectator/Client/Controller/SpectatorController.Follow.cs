using System;
using System.Collections.Generic;
using Hkmp.Api.Client;
using HKMP.Spectator.Shared;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private bool _hasTarget;
        private ushort _targetPlayerId;
        private string _targetScene = string.Empty;
        private string _targetEntryGateName = string.Empty;
        private bool _targetEntryGateKnown;
        private bool _targetSceneTransitionMetadataAvailable;
        private int _targetSceneLoadVisualization;
        private string _pendingTargetTransitionScene = string.Empty;
        private float _pendingTargetTransitionStartedAt = -1f;
        private float _nextFollowSceneTransitionAttemptAt;
        private int _followSceneTransitionRetryCount;
        private TargetInfoPacket _pendingTargetInfo;
        private readonly List<IClientPlayer> _eligiblePlayersBuffer =
            new List<IClientPlayer>();
        private Vector3 _lastTargetPosition;
        private bool _targetZoomInitialized;
        private float _targetZoomFactor = 1f;
        private float _followZoomAdjustment;

        private void LeaveFollow(bool releaseFade = true)
        {
            var cameras = GameCameras.instance;
            if (cameras != null && cameras.cameraController != null)
                _freeCameraTarget = cameras.cameraController.transform.position;
            _freeCameraVelocity = _followCameraVelocity = Vector3.zero;
            RestoreFollowVisualOffset();
            ResetFollowPositionHistory();
            _followingTarget = _hasTarget = false;
            _targetScene = string.Empty;
            ClearServerTargetSubscription();
            ClearPendingFollowTransition();
            if (releaseFade) RequestFollowLockFadeRelease();
            RefreshCameraOverrideMode();
        }

        private void ClearPendingFollowTransition()
        {
            _pendingTargetTransitionScene = string.Empty;
            _pendingTargetTransitionStartedAt = -1f;
            _nextFollowSceneTransitionAttemptAt = 0f;
            _followSceneTransitionRetryCount = 0;
        }

        private void ToggleCameraMode()
        {
            if (_followingTarget)
            {
                _roundDeathManualFreeCamera = _roundDeathSpectator;
                LeaveFollow();
                return;
            }

            IClientPlayer nearest = FindNearestPlayer();
            if (nearest == null)
            {
                return;
            }

            SetTarget(nearest);
            _followingTarget = true;
            _roundDeathManualFreeCamera = false;
            BeginFollowLockFade(nearest.Id);
            RefreshCameraOverrideMode();
        }

        private void CycleTarget(int direction)
        {
            List<IClientPlayer> players = GetEligiblePlayers();
            if (players.Count == 0)
            {
                LeaveFollow();
                return;
            }

            int currentIndex = -1;
            if (_followingTarget && _hasTarget)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    if (players[i].Id == _targetPlayerId)
                    {
                        currentIndex = i;
                        break;
                    }
                }
            }

            int nextIndex;
            if (currentIndex < 0)
            {
                nextIndex = direction >= 0 ? 0 : players.Count - 1;
            }
            else
            {
                nextIndex = (currentIndex + direction + players.Count) % players.Count;
            }

            IClientPlayer nextTarget = players[nextIndex];
            _followingTarget = true;
            _roundDeathManualFreeCamera = false;
            bool targetIsInLocalScene =
                nextTarget.IsInLocalScene &&
                nextTarget.PlayerContainer != null &&
                nextTarget.PlayerObject != null;

            if (!targetIsInLocalScene)
            {
                BeginFollowLockFade(nextTarget.Id);
            }

            SetTarget(nextTarget);
            RefreshCameraOverrideMode();
        }

        private IClientPlayer FindNearestPlayer()
        {
            if (_api == null || _api.ClientManager == null)
            {
                return null;
            }

            List<IClientPlayer> players = GetEligiblePlayers();
            return FindNearestPlayer(players);
        }

        private IClientPlayer FindNearestPlayer(List<IClientPlayer> players)
        {
            if (players == null || players.Count == 0 ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null)
            {
                return null;
            }

            Vector3 origin = GameCameras.instance.cameraController.transform.position;
            IClientPlayer localSceneNearest = null;
            float nearestDistance = float.MaxValue;

            for (int i = 0; i < players.Count; i++)
            {
                IClientPlayer player = players[i];
                if (player == null || !player.IsInLocalScene ||
                    player.PlayerContainer == null)
                {
                    continue;
                }

                float distance =
                    (player.PlayerContainer.transform.position - origin).sqrMagnitude;
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    localSceneNearest = player;
                }
            }

            return localSceneNearest ?? players[0];
        }

        private bool HasEligiblePlayer()
        {
            if (_api?.ClientManager == null) return false;
            foreach (var player in _api.ClientManager.Players)
            {
                if (player != null && _isRemoteSpectator?.Invoke(player.Id) != true &&
                    (!_roundDeathSpectator || !SpectatorClientAddon.IsRoundPlayerDead(player.Id))) return true;
            }
            return false;
        }

        private List<IClientPlayer> GetEligiblePlayers(
            bool excludeDeadRoundPlayers = false)
        {
            List<IClientPlayer> eligiblePlayers = _eligiblePlayersBuffer;
            eligiblePlayers.Clear();
            if (_api == null || _api.ClientManager == null)
            {
                return eligiblePlayers;
            }

            bool filterDeadRoundPlayers = excludeDeadRoundPlayers ||
                                          _mode == SpectatorMode.Round ||
                                          _roundDeathSpectator;
            foreach (var player in _api.ClientManager.Players)
            {
                if (player == null ||
                    (_isRemoteSpectator != null && _isRemoteSpectator(player.Id)) ||
                    (filterDeadRoundPlayers &&
                     SpectatorClientAddon.IsRoundPlayerDead(player.Id)))
                {
                    continue;
                }

                eligiblePlayers.Add(player);
            }

            eligiblePlayers.Sort(delegate(IClientPlayer first, IClientPlayer second)
            {
                return first.Id.CompareTo(second.Id);
            });
            return eligiblePlayers;
        }

        private int _targetLookupFrame = -1;
        private ushort _cachedPlayerId;
        private IClientPlayer _cachedPlayer;

        private IClientPlayer GetTargetPlayer()
        {
            if (!_hasTarget || _api == null || _api.ClientManager == null)
            {
                return null;
            }

            int frame = Time.frameCount;
            if (_targetLookupFrame != frame || _cachedPlayerId != _targetPlayerId)
            {
                _targetLookupFrame = frame;
                _cachedPlayerId = _targetPlayerId;
                _api.ClientManager.TryGetPlayer(_targetPlayerId, out _cachedPlayer);
                if (_cachedPlayer != null && _isRemoteSpectator?.Invoke(_targetPlayerId) == true)
                {
                    _cachedPlayer = null;
                }
            }
            return _cachedPlayer;
        }

        private IClientPlayer LocalFollowTarget()
        {
            if (!_followingTarget || !_hasTarget ||
                (!string.IsNullOrEmpty(_targetScene) && !string.Equals(_targetScene, SafeCurrentScene(),
                    StringComparison.OrdinalIgnoreCase))) return null;
            var target = GetTargetPlayer();
            return target != null && target.IsInLocalScene && target.PlayerContainer != null ? target : null;
        }

        private void SetTarget(IClientPlayer player)
        {
            ClearPendingTargetInfoPackets();
            _rosterDirty = true;
            _viewerRosterPage = 0;
            _viewerRoster.Clear();
            _nextViewerRosterRequestAt = 0f;
            RestoreFollowVisualOffset();
            _targetPlayerId = player.Id;
            ResetFollowPositionHistory();
            _followCameraVelocity = Vector3.zero;
            if (_followLockFadeActive && !_followLockFadeRevealing)
            {
                _followLockFadeTargetPlayerId = player.Id;
            }
            _hasTarget = true;
            _lastTargetPosition = player.IsInLocalScene && player.PlayerContainer != null
                ? player.PlayerContainer.transform.position
                : (GameCameras.instance != null && GameCameras.instance.cameraController != null
                    ? GameCameras.instance.cameraController.transform.position
                    : Vector3.zero);
            _targetScene = SafeCurrentScene();
            ClearPendingFollowTransition();
            _targetEntryGateName = string.Empty;
            _targetEntryGateKnown = false;
            _targetSceneTransitionMetadataAvailable = false;
            _targetSceneLoadVisualization = (int)GameManager.SceneLoadVisualizations.Default;
            _targetZoomInitialized = false;
            _targetZoomFactor = 1f;
            _followZoomAdjustment = 0f;
            _targetStats = null;

            RequestTargetInfoImmediately();
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        public void OnRemoteSpectatorStateChanged(
            ushort playerId,
            bool isSpectating)
        {
            QueueRemoteSpectatorStateChanged(playerId, isSpectating);
        }

    }
}
