using System;
using System.Collections;
using System.Reflection;
using GlobalEnums;
using Hkmp.Api.Client;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private void BeginExternalRoundDeathSceneTransition(string destinationScene)
        {
            bool roundActive;
            if (!_spectating || !_roundDeathSpectator || _transitionInProgress ||
                _exitRespawnSequenceRunning ||
                !SpectatorClientAddon.TryGetRoundActive(out roundActive) ||
                roundActive)
            {
                return;
            }

            string resolvedDestination = destinationScene ?? string.Empty;
            bool destinationChanged =
                !string.IsNullOrWhiteSpace(resolvedDestination) &&
                !string.Equals(
                    resolvedDestination,
                    _externalSceneTransitionDestinationScene,
                    StringComparison.OrdinalIgnoreCase);

            if (!_externalSceneTransitionInProgress || destinationChanged)
            {
                _externalSceneTransitionStartedAt = Time.unscaledTime;
                _externalSceneTransitionReadyFrames = 0;
            }

            _externalSceneTransitionInProgress = true;
            _followCameraVelocity = Vector3.zero;
            if (!string.IsNullOrWhiteSpace(resolvedDestination))
            {
                _externalSceneTransitionDestinationScene = resolvedDestination;
            }

            _visionOverride.Restore();
            RestoreFollowVisualOffset();
            RequestFollowLockFadeRelease();
            if (_clickSceneTransitionFadeActive)
            {
                BeginClickSceneTransitionFadeIn(false);
            }
            CameraOverrideActive = false;
        }

        private void UpdateExternalRoundDeathSceneTransition()
        {
            if (!_externalSceneTransitionInProgress)
            {
                return;
            }

            GameManager manager = GameManager.instance;
            GameCameras cameras = GameCameras.instance;
            Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool sceneReady = activeScene.IsValid() && activeScene.isLoaded;
            bool destinationMatches =
                string.IsNullOrWhiteSpace(_externalSceneTransitionDestinationScene) ||
                string.Equals(
                    activeScene.name,
                    _externalSceneTransitionDestinationScene,
                    StringComparison.OrdinalIgnoreCase);
            bool managerTransitioning = manager != null &&
                                        (manager.IsInSceneTransition ||
                                         manager.IsLoadingSceneTransition);
            bool roundsTransitioning = ObserveRoundsManagedBenchReturn();
            bool transitionRunning = managerTransitioning || roundsTransitioning;
            bool cameraReady = cameras != null &&
                               cameras.cameraController != null &&
                               cameras.tk2dCam != null;

            if (manager != null && !transitionRunning && !manager.isPaused &&
                sceneReady && destinationMatches && cameraReady)
            {
                _externalSceneTransitionReadyFrames++;
                if (_externalSceneTransitionReadyFrames >=
                    ExternalSceneTransitionReadyFrameLimit)
                {
                    CompleteExternalRoundDeathSceneTransition();
                    return;
                }
            }
            else
            {
                _externalSceneTransitionReadyFrames = 0;
            }

            if (manager != null && !managerTransitioning && !manager.isPaused &&
                sceneReady && cameraReady &&
                Time.unscaledTime - _externalSceneTransitionStartedAt >=
                ExternalSceneTransitionTimeout)
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] External scene transition did not reach its requested destination; " +
                    "restoring spectator camera control in the loaded scene " + activeScene.name + ".");
                CompleteExternalRoundDeathSceneTransition();
            }
        }

        private void CompleteExternalRoundDeathSceneTransition()
        {
            if (!_externalSceneTransitionInProgress)
            {
                return;
            }

            _externalSceneTransitionInProgress = false;
            _externalSceneTransitionStartedAt = 0f;
            _externalSceneTransitionReadyFrames = 0;
            _externalSceneTransitionDestinationScene = string.Empty;

            GameCameras cameras = GameCameras.instance;
            if (!_followingTarget && cameras != null && cameras.cameraController != null)
            {
                _freeCameraTarget = cameras.cameraController.transform.position;
                _freeCameraVelocity = Vector3.zero;
            }

            _visionOverride.Invalidate();
            TryFadeSceneIn();
            RefreshCameraOverrideMode();
        }

        private void OnUnityActiveSceneChanged(Scene previous, Scene current)
        {
            Enemies.Reset();
            if (!_spectating || !_roundDeathSpectator || _transitionInProgress ||
                !current.IsValid() || !current.isLoaded)
            {
                return;
            }

            BeginExternalRoundDeathSceneTransition(current.name);
        }

        private void OnUnitySceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _nextTransitionRefreshAt = 0f;
            ResetMapPins();
            if (_spectating)
            {
                _hudVisibility.Hide();
            }

            Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (_spectating && _roundDeathSpectator && !_transitionInProgress &&
                scene.IsValid() && activeScene.IsValid() &&
                scene.handle == activeScene.handle)
            {
                BeginExternalRoundDeathSceneTransition(scene.name);
            }

            if (!_spectating || !_transitionInProgress ||
                string.IsNullOrWhiteSpace(_transitionDestinationScene))
            {
                return;
            }

            if (!string.Equals(
                    scene.name,
                    _transitionDestinationScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _visionOverride.Restore();
            BeginSceneTransitionFinalization();
        }

        private void UpdateDuringSceneTransition()
        {
            ForceSpectatorCursorVisible();

            HeroController hero = HeroController.instance;
            bool disableColliders = ShouldDisableHeroColliders();

            if (hero != null)
            {
                if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
                {
                    _frozenHeroPosition = hero.transform.position;
                    _frozenHeroRotation = hero.transform.rotation;
                    CaptureAndSuppressLocalHero(
                        disableColliders,
                        ShouldSuppressLocalHeroVisuals());
                }
                else
                {
                    _localHeroSnapshot.Suppress(
                        disableColliders,
                        ShouldSuppressLocalHeroVisuals());
                }
            }

            bool cameraReady =
                GameCameras.instance != null &&
                GameCameras.instance.cameraController != null &&
                GameCameras.instance.tk2dCam != null;

            if (!_sceneTransitionFinalizeScheduled &&
                hero != null &&
                cameraReady &&
                !string.IsNullOrWhiteSpace(_transitionDestinationScene) &&
                !string.Equals(_transitionSourceScene, _transitionDestinationScene, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    SafeCurrentScene(),
                    _transitionDestinationScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                BeginSceneTransitionFinalization();
            }

            if (!_sceneTransitionFinalizeScheduled &&
                Time.unscaledTime - _sceneTransitionStartedAt >= SceneTransitionTimeout)
            {
                CancelStalledSceneTransition();
            }
        }

        private bool IsDestinationEntryGateCustomFade()
        {
            if (string.IsNullOrWhiteSpace(_transitionDestinationScene) ||
                string.IsNullOrWhiteSpace(_transitionDestinationEntryGateName))
            {
                return false;
            }

            var points = TransitionPoint.TransitionPoints;

            if (points == null)
            {
                return false;
            }

            foreach (TransitionPoint point in points)
            {
                if (point == null || point.gameObject == null ||
                    !point.gameObject.scene.IsValid() ||
                    !point.gameObject.scene.isLoaded ||
                    !string.Equals(
                        point.gameObject.scene.name,
                        _transitionDestinationScene,
                        StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(
                        point.name,
                        _transitionDestinationEntryGateName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return point.customFade;
            }

            return false;
        }

        private void BeginSceneTransitionFinalization()
        {
            if (!_spectating || !_transitionInProgress ||
                _sceneTransitionFinalizeScheduled)
            {
                return;
            }

            _sceneTransitionFinalizeScheduled = true;
            _sceneTransitionCoroutine =
                StartCoroutine(FinalizeSceneTransition());
        }

        private static readonly MethodInfo FinishHeroEntry = typeof(HeroController).GetMethod(
            "FinishedEnteringScene", BindingFlags.Instance | BindingFlags.NonPublic,
            null, new[] { typeof(bool), typeof(bool) }, null);

        private IEnumerator FinalizeSceneTransition()
        {
            int frame = 0;
            int consecutiveReadyFrames = 0;
            const int stableFramesRequired = 2;
            float finalizeDeadline = Time.unscaledTime + SceneTransitionFinalizeTimeout;
            bool destinationReady = false;

            while (frame < SceneTransitionReadyFrameLimit &&
                   Time.unscaledTime < finalizeDeadline)
            {
                if (!_spectating || !_transitionInProgress)
                {
                    _sceneTransitionFinalizeScheduled = false;
                    _sceneTransitionCoroutine = null;
                    yield break;
                }

                HeroController hero = HeroController.instance;
                bool cameraReady =
                    GameCameras.instance != null &&
                    GameCameras.instance.cameraController != null &&
                    GameCameras.instance.tk2dCam != null;
                string managerScene = SafeCurrentScene();
                UnityEngine.SceneManagement.Scene destinationScene =
                    UnityEngine.SceneManagement.SceneManager.GetSceneByName(
                        _transitionDestinationScene);
                bool sceneManagerReady =
                    destinationScene.IsValid() && destinationScene.isLoaded;
                bool managerSceneMatches = string.Equals(
                    managerScene,
                    _transitionDestinationScene,
                    StringComparison.OrdinalIgnoreCase);
                GameManager gameManager = GameManager.instance;
                if (sceneManagerReady && managerSceneMatches && gameManager != null &&
                    hero != null && hero.transitionState == HeroTransitionState.DROPPING_DOWN &&
                    ShouldDisableHeroColliders() && !gameManager.HasFinishedEnteringScene)
                {
                    if (FinishHeroEntry != null)
                        FinishHeroEntry.Invoke(hero, new object[] { false, false });
                    else
                        hero.EnterSceneDreamGate();
                }

                bool nativeTransitionFinished =
                    gameManager != null &&
                    !gameManager.IsInSceneTransition &&
                    !gameManager.IsLoadingSceneTransition &&
                    (_exitRespawnAfterReload || _roundDeathSpectator || gameManager.HasFinishedEnteringScene);
                bool sceneReady =
                    managerSceneMatches &&
                    (sceneManagerReady || frame >= 12) &&
                    nativeTransitionFinished;

                if (hero != null && cameraReady && sceneReady)
                {
                    consecutiveReadyFrames++;
                    if (consecutiveReadyFrames >= stableFramesRequired)
                    {
                        destinationReady = true;
                        break;
                    }
                }
                else
                {
                    consecutiveReadyFrames = 0;
                }

                frame++;
                yield return null;
            }

            HeroController loadedHero = HeroController.instance;
            if (!destinationReady || loadedHero == null ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null ||
                GameCameras.instance.tk2dCam == null)
            {
                _sceneTransitionCoroutine = null;
                _sceneTransitionFinalizeScheduled = false;
                CancelStalledSceneTransition();
                yield break;
            }

            bool completedClickFade = _manualSceneTransitionFade;
            bool completedFollowSceneTransition = _isFollowingSceneTransition;
            bool exitRespawnReload = _exitRespawnAfterReload;
            bool exitAfterCurrentTransition =
                _exitAfterSceneTransition && !SpectatorClientAddon.ExitLocked && !SpectatorClientAddon.IsRoundActive();

            Vector3 arrivalPosition = loadedHero.transform.position;
            Quaternion arrivalRotation = loadedHero.transform.rotation;
            _frozenHeroPosition = arrivalPosition;
            _frozenHeroRotation = arrivalRotation;

            EnsureLocalHeroSuppressed();
            if (_localHeroSnapshot != null && _localHeroSnapshot.Hero != null)
            {
                _localHeroSnapshot.Suppress(
                    ShouldDisableHeroColliders(),
                    ShouldSuppressLocalHeroVisuals());
                _localHeroSnapshot.RefreshVignetteState();
            }

            Transform cameraTransform =
                GameCameras.instance.cameraController.transform;
            float cameraZ = cameraTransform.position.z;

            if (_followingTarget && _hasTarget)
            {
                _targetScene = SafeCurrentScene();
                IClientPlayer target = GetTargetPlayer();
                if (target != null && target.IsInLocalScene &&
                    target.PlayerContainer != null)
                {
                    ResetFollowPositionHistory();
                    _lastTargetPosition = GetInterpolatedFollowPosition(target);
                }
                else
                {
                    _lastTargetPosition.z = cameraZ;
                }

                _freeCameraTarget = _lastTargetPosition + _cameraFollowOffset;
            }
            else
            {
                _freeCameraTarget = arrivalPosition + _cameraFollowOffset;
                if (_arrivalPin != null && _arrivalPin.InRoom(SafeCurrentScene()))
                {
                    _freeCameraTarget = new Vector3(_arrivalPin.X, _arrivalPin.Y, cameraZ);
                    ShowPinNotice("At", _arrivalPin);
                }
            }

            if (completedClickFade && !_roundDeathSpectator) RestoreMenuInput();
            _arrivalPin = null;
            _freeCameraTarget.z = cameraZ;
            _freeCameraVelocity = Vector3.zero;
            _followCameraVelocity = Vector3.zero;
            if (!exitRespawnReload)
            {
                cameraTransform.position = _freeCameraTarget;
            }

            bool destinationRequiresFadeIn =
                IsDestinationEntryGateCustomFade();

            _transitionPoints = new TransitionPoint[0];
            _nextTransitionRefreshAt = 0f;
            _visionOverride.Invalidate();
            _followTransitionArmed = false;
            _manualSceneTransitionFade = false;
            ReleaseRoundsTransitionScope();
            _transitionInProgress = false;
            _sceneTransitionFinalizeScheduled = false;
            _transitionSourceScene = string.Empty;
            _transitionDestinationScene = string.Empty;
            _transitionDestinationEntryGateName = string.Empty;
            _isFollowingSceneTransition = false;
            ClearPendingFollowTransition();
            _sceneTransitionStartedAt = 0f;
            _sceneTransitionCoroutine = null;
            RefreshCameraOverrideMode();

            if (destinationRequiresFadeIn || completedFollowSceneTransition)
            {
                TryFadeSceneIn();
            }

            RefreshTransitionCache();

            if (exitRespawnReload)
            {
                _sceneTransitionCoroutine = null;
                StartCoroutine(CompleteSpectatorExitAfterReload());
                yield break;
            }

            if (exitAfterCurrentTransition)
            {
                _exitAfterSceneTransition = false;
                _sceneTransitionCoroutine = null;
                BeginSafeSpectatorExit();
                yield break;
            }

            if (completedFollowSceneTransition && _followLockFadeActive)
            {
                RequestFollowLockFadeRelease();
            }

            if (completedClickFade)
            {
                _clickTransitionRevealCoroutine =
                    StartCoroutine(RevealClickTransitionAfterCameraSettles());
            }

            if (_followingTarget)
            {
                if (_hasTarget &&
                    string.Equals(
                        SafeCurrentScene(),
                        _targetScene,
                        StringComparison.OrdinalIgnoreCase))
                {
                    RequestFollowLockFadeRelease();
                }

                RequestTargetInfoImmediately();
            }
        }

        private void CancelStalledSceneTransition()
        {
            CancelPinTravel();
            bool wasExitRespawnReload = _exitRespawnAfterReload;
            bool wasClickTransition = _manualSceneTransitionFade;
            bool restoreSceneFade =
                _isFollowingSceneTransition ||
                wasClickTransition ||
                IsDestinationEntryGateCustomFade();

            ReleaseRoundsTransitionScope();
            _followTransitionArmed = false;
            _manualSceneTransitionFade = false;
            RequestFollowLockFadeRelease();
            _transitionInProgress = false;
            _sceneTransitionFinalizeScheduled = false;
            _transitionSourceScene = string.Empty;
            _transitionDestinationScene = string.Empty;
            _transitionDestinationEntryGateName = string.Empty;
            _isFollowingSceneTransition = false;
            _sceneTransitionStartedAt = 0f;
            _pendingTargetTransitionScene = string.Empty;
            _pendingTargetTransitionStartedAt = -1f;
            _nextFollowSceneTransitionAttemptAt = 0f;

            string followDestinationScene = _targetScene;
            if (_followingTarget && _hasTarget &&
                _followSceneTransitionRetryCount <= MaximumFollowSceneTransitionRetries &&
                !string.IsNullOrWhiteSpace(followDestinationScene) &&
                !string.Equals(
                    SafeCurrentScene(),
                    followDestinationScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                _pendingTargetTransitionScene = followDestinationScene;
                _pendingTargetTransitionStartedAt = Time.unscaledTime;
                _nextFollowSceneTransitionAttemptAt =
                    Time.unscaledTime + FollowSceneTransitionRetryInterval;
            }

            if (_sceneTransitionCoroutine != null)
            {
                StopCoroutine(_sceneTransitionCoroutine);
                _sceneTransitionCoroutine = null;
            }

            HeroController hero = HeroController.instance;
            if (hero != null)
            {
                _frozenHeroPosition = hero.transform.position;
                _frozenHeroRotation = hero.transform.rotation;

                if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
                {
                    CaptureAndSuppressLocalHero(
                        ShouldDisableHeroColliders(),
                        ShouldSuppressLocalHeroVisuals());
                }
                else
                {
                    _localHeroSnapshot.Suppress(
                        ShouldDisableHeroColliders(),
                        ShouldSuppressLocalHeroVisuals());
                }
            }

            if (GameCameras.instance != null &&
                GameCameras.instance.cameraController != null)
            {
                Transform cameraTransform =
                    GameCameras.instance.cameraController.transform;
                _freeCameraTarget = cameraTransform.position;
            }

            RefreshCameraOverrideMode();
            _nextTransitionRefreshAt = 0f;
            RefreshTransitionCache();
            if (wasClickTransition)
            {
                _clickTransitionRevealCoroutine =
                    StartCoroutine(RevealClickTransitionAfterCameraSettles());
            }
            if (restoreSceneFade)
            {
                TryFadeSceneIn();
            }

            Modding.Logger.LogError(
                "[HKMP.Spectator] Scene transition did not finish in time; restored spectator camera control.");

            if (wasExitRespawnReload && _spectating && _exitRespawnSequenceRunning)
            {
                SwitchExitRespawnToCurrentScene();
                _exitRespawnAfterReload = false;
                StartCoroutine(CompleteSpectatorExitAfterReload());
            }
        }

    }
}
