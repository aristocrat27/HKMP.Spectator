using GlobalEnums;
using HKMP.Spectator.Shared;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private System.IDisposable _readyHotkeyBlock;

        internal void OnClientDisconnected()
        {
            Enemies.Reset();
            ClearPendingTargetInfoPackets();
            lock (_viewerRosterSync)
            {
                _pendingViewerRosterPacket = null;
            }
            lock (_remoteSpectatorStateSync)
            {
                _pendingRemoteSpectatorStates.Clear();
            }
            _viewerRoster.Clear();
            _viewerDrawerOpen = false;
            if (_spectating)
            {
                StopSpectating(false);
            }
        }

        private void StopSpectating(
            bool notifyServer = true,
            bool preserveClickFade = false)
        {
            if (!_spectating)
            {
                return;
            }

            bool wasDeathSpectator = _roundDeathSpectator;
            bool keepDeathControlsLocked =
                wasDeathSpectator && SpectatorClientAddon.IsRoundActive();
            if (wasDeathSpectator && !keepDeathControlsLocked)
            {
                CompleteRoundDeathRespawn();
            }

            HeroController currentHero = HeroController.instance;
            if (wasDeathSpectator && currentHero != null &&
                (_localHeroSnapshot == null || _localHeroSnapshot.Hero != currentHero))
            {
                CaptureAndSuppressLocalHero(
                    ShouldDisableHeroColliders(),
                    ShouldSuppressLocalHeroVisuals());
            }

            ReleaseRoundsTransitionScope();
            CancelPinTravel();
            ResetMapPins();
            _sceneBookmarks.Clear();
            _eligiblePlayersBuffer.Clear();
            _transitionPoints = System.Array.Empty<TransitionPoint>();
            DestroyTransitionMarkerElements();
            _pinNoticeUntil = 0f;
            _hasTarget = false;
            _targetPlayerId = ushort.MaxValue;
            ClearPendingTargetInfoPackets();
            _spectating = false;
            _readyHotkeyBlock?.Dispose();
            _readyHotkeyBlock = null;
            Camera.onPreCull -= HideHeroForCamera;
            Camera.onPostRender -= RestoreHeroAfterCamera;
            RestoreHeroAfterCamera(_renderingCamera);
            HKMP.Spectator.API.SpectatorAPI.PublishState(
                this,
                false,
                SpectatorMode.None);
            _hudVisibility.Restore();
            ClearFollowLockFade();
            if (!preserveClickFade)
            {
                ClearClickSceneTransitionFade();
            }
            UpdateFadeOverlay();
            _exitAfterSceneTransition = false;
            _followTransitionArmed = false;
            _manualSceneTransitionFade = false;
            _mode = SpectatorMode.None;
            _followingTarget = false;
            _showTransitions = false;
            _cinemaMode = false;
            _viewerDrawerOpen = false;
            _viewerRoster.Clear();
            _transitionInProgress = false;
            _externalSceneTransitionInProgress = false;
            _externalSceneTransitionStartedAt = 0f;
            _externalSceneTransitionReadyFrames = 0;
            _externalSceneTransitionDestinationScene = string.Empty;
            _sceneTransitionFinalizeScheduled = false;
            _transitionSourceScene = string.Empty;
            _transitionDestinationScene = string.Empty;
            _transitionDestinationEntryGateName = string.Empty;
            _isFollowingSceneTransition = false;
            _roundDeathSpectator = false;
            _roundDeathManualFreeCamera = false;
            _roundWasActiveWhileSpectating = false;
            _roundEndHandled = false;
            _roundsBenchReturnObserved = false;
            _roundsBenchReturnInProgress = false;
            _roundsBenchReturnFinishedAt = -1f;
            _nextRoundsBenchReturnPollAt = 0f;
            _nextRoundsBenchDestinationPollAt = 0f;
            _roundsBenchReturnReadyFrames = 0;
            _roundDeathRespawnCompleted = false;
            _roundDeathPlayerRespawned = false;
            _roundEndedWaitingForRespawn = false;
            _returnToBenchRequested = false;
            _roundDeathLocked = keepDeathControlsLocked;
            _roundDeathStartedAt = 0f;
            _roundDeathPreferredTargetId = ushort.MaxValue;
            _nextRoundDeathTargetRefreshAt = 0f;
            _roundDeathControlSuppressedHero = null;
            RestoreFollowVisualOffset();
            ResetFollowPositionHistory();
            _followCameraVelocity = Vector3.zero;
            _exitRespawnSequenceRunning = false;
            _exitRespawnAfterReload = false;
            _exitRespawnScene = string.Empty;
            _exitRespawnMarkerName = string.Empty;
            _exitRespawnPosition = Vector3.zero;
            _exitRespawnFacingRight = true;
            _spectatorEntryPointCaptured = false;
            _spectatorEntryScene = string.Empty;
            _spectatorEntryGateName = string.Empty;
            _spectatorEntryPosition = Vector3.zero;
            _spectatorEntryFacingRight = true;
            CameraOverrideActive = false;
            _visionOverride.Restore();

            if (_sceneTransitionCoroutine != null)
            {
                StopCoroutine(_sceneTransitionCoroutine);
                _sceneTransitionCoroutine = null;
            }

            HeroVisualSnapshot snapshotToRestore = _localHeroSnapshot;
            HeroVisualSnapshot controlSnapshot = snapshotToRestore != null &&
                                                  snapshotToRestore.Hero == currentHero
                ? snapshotToRestore
                : null;

            if (snapshotToRestore != null)
            {
                if (wasDeathSpectator)
                {
                    snapshotToRestore.RestoreCurrent(
                        !keepDeathControlsLocked && controlSnapshot != null,
                        true);
                }
                else
                {
                    snapshotToRestore.Restore(
                        _frozenHeroPosition,
                        _frozenHeroRotation,
                        true);
                }

                _localHeroSnapshot = null;
            }

            if (currentHero != null && !keepDeathControlsLocked)
                TryRestoreHeroVisibility(currentHero);

            if (!keepDeathControlsLocked &&
                !_destroying &&
                currentHero != null &&
                gameObject.activeInHierarchy)
            {
                StartCoroutine(
                    RestoreHeroControlWhenReady(
                        currentHero,
                        controlSnapshot,
                        wasDeathSpectator));
            }

            if (!_destroying && GameCameras.instance != null && GameCameras.instance.tk2dCam != null)
            {
                StartCoroutine(RestoreZoomSmoothly());
            }

            if (keepDeathControlsLocked && HeroController.instance != null)
            {
                try
                {
                    HeroController.instance.RelinquishControl();
                    _roundDeathControlSuppressedHero = HeroController.instance;
                }
                catch
                {
                    _roundDeathControlSuppressedHero = null;
                }
            }

            EndCursorOverride();
            Cursor.visible = _cursorWasVisible;
            Cursor.lockState = _cursorWasLocked;

            if (notifyServer)
            {
                NotifySpectatorStateChanged(SpectatorMode.None);
            }
        }

        private void CaptureAndSuppressLocalHero(
            bool disableColliders,
            bool suppressVisuals = true)
        {
            HeroController hero = HeroController.instance;
            if (hero == null)
            {
                return;
            }

            if (_localHeroSnapshot != null && _localHeroSnapshot.Hero == hero)
            {
                _localHeroSnapshot.Suppress(disableColliders, suppressVisuals);
                return;
            }

            if (_localHeroSnapshot != null)
            {
                _localHeroSnapshot.RestoreOriginal();
            }

            _localHeroSnapshot = new HeroVisualSnapshot(hero);
            _localHeroSnapshot.Suppress(disableColliders, suppressVisuals);
        }

        private void EnsureLocalHeroSuppressed()
        {
            HeroController hero = HeroController.instance;
            if (hero == null)
            {
                return;
            }

            if (_roundDeathSpectator && hero.cState.nailCharging)
            {
                hero.cState.nailCharging = false;
            }

            if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
            {
                if (_mode == SpectatorMode.Free && !_roundDeathSpectator)
                {
                    _frozenHeroPosition = hero.transform.position;
                    _frozenHeroRotation = hero.transform.rotation;
                }

                CaptureAndSuppressLocalHero(
                    _mode != SpectatorMode.Round && !_roundDeathSpectator,
                    ShouldSuppressLocalHeroVisuals());

                try
                {
                    if (_mode == SpectatorMode.Free && !_roundDeathSpectator)
                    {
                        hero.damageMode = DamageMode.NO_DAMAGE;
                        hero.RelinquishControl();
                    }

                }
                catch
                {
                }
            }
        }

        private void EnforceRoundDeathControlSuppressed()
        {
            if (!_roundDeathSpectator ||
                !_roundDeathRespawnCompleted ||
                _transitionInProgress)
            {
                return;
            }

            HeroController hero = HeroController.instance;
            if (hero == null || hero == _roundDeathControlSuppressedHero)
            {
                return;
            }

            try
            {
                hero.RelinquishControl();
                _roundDeathControlSuppressedHero = hero;
            }
            catch
            {
                _roundDeathControlSuppressedHero = null;
            }
        }

    }
}
