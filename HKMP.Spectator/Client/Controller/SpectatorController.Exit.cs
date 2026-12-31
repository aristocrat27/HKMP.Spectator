using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private bool _exitRespawnSequenceRunning;
        private bool _exitRespawnAfterReload;
        private bool _exitRespawnFacingRight;
        private string _exitRespawnScene = string.Empty;
        private string _exitRespawnMarkerName = string.Empty;
        private Vector3 _exitRespawnPosition;

        private void TryStopSpectatingFromUser()
        {
            if (!_spectating || SpectatorClientAddon.ExitLocked) return;

            if ((!_roundDeathSpectator && _roundsBenchReturnObserved) ||
                SpectatorRoundsBenchIntegration.IsRoundEndReturnPending ||
                SpectatorRoundsBenchIntegration.IsBenchWarpRunning)
            {
                _returnToBenchRequested = true;
                return;
            }

            if (_roundDeathSpectator)
            {
                if (SpectatorClientAddon.IsRoundActive())
                {
                    _returnToBenchRequested = true;
                    return;
                }

                BeginRoundEndRespawnWait();
                _benchRetryCount = 0;
                _roundsBenchReturnFinishedAt = Time.unscaledTime - RoundDeathRespawnGraceSeconds;
                return;
            }

            if (SpectatorClientAddon.IsRoundActive())
            {
                return;
            }

            BeginSafeSpectatorExit();
        }

        private void BeginSafeSpectatorExit()
        {
            if (!_spectating || _roundDeathSpectator || _exitRespawnSequenceRunning ||
                SpectatorClientAddon.ExitLocked ||
                SpectatorClientAddon.IsRoundActive() ||
                _roundsBenchReturnObserved ||
                SpectatorRoundsBenchIntegration.IsRoundEndReturnPending ||
                SpectatorRoundsBenchIntegration.IsBenchWarpRunning)
            {
                return;
            }

            bool useEntryPoint = !_roundDeathSpectator && _spectatorEntryPointCaptured;
            string sceneName = useEntryPoint ? _spectatorEntryScene : SafeCurrentScene();
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                sceneName = activeScene.IsValid() ? activeScene.name : string.Empty;
            }

            if (string.IsNullOrWhiteSpace(sceneName))
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Cannot exit spectator mode because the active scene is unknown.");
                return;
            }

            HeroController hero = HeroController.instance;
            Vector3 origin = useEntryPoint
                ? _spectatorEntryPosition
                : (hero != null ? hero.transform.position : _frozenHeroPosition);
            bool facingRight = useEntryPoint
                ? _spectatorEntryFacingRight
                : (hero == null || hero.transform.localScale.x >= 0f);

            CaptureExitHazardRespawn(sceneName, origin, facingRight);

            LeaveFollow(false);
            _exitRespawnSequenceRunning = true;
            _exitRespawnAfterReload = true;
            _exitAfterSceneTransition = false;
            _exitRespawnScene = sceneName;
            if (_followLockFadeActive)
            {
                _followLockFadeRevealing = false;
                _followLockFadeReleaseRequested = false;
                _followLockFadeStartedAt = Time.unscaledTime - FollowLockFadeOutDuration;
                _followLockFadeRevealStartedAt = 0f;
            }

            CameraOverrideActive = true;
            if (_clickTransitionRevealCoroutine != null)
            {
                StopCoroutine(_clickTransitionRevealCoroutine);
                _clickTransitionRevealCoroutine = null;
            }

            if (!_clickSceneTransitionFadeActive || _clickSceneTransitionFadeRevealing)
            {
                BeginClickSceneTransitionFade();
            }
            else
            {
                _clickSceneTransitionFadeRevealing = false;
                _clickSceneTransitionFadeStartedAt =
                    Time.unscaledTime - ClickTransitionFadeDuration;
                _clickSceneTransitionFadeRevealStartedAt = 0f;
                _clickSceneTransitionFadeRevealStartAlpha = 1f;
            }

            StartCoroutine(BeginSpectatorExitReload());
        }

        private void SwitchExitRespawnToCurrentScene()
        {
            string sceneName = SafeCurrentScene();
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                sceneName = activeScene.IsValid() ? activeScene.name : string.Empty;
            }

            if (string.IsNullOrWhiteSpace(sceneName) ||
                string.Equals(
                    sceneName,
                    _exitRespawnScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            HeroController hero = HeroController.instance;
            Vector3 origin = hero != null
                ? hero.transform.position
                : _frozenHeroPosition;
            bool facingRight = hero == null || hero.transform.localScale.x >= 0f;
            _exitRespawnScene = sceneName;
            CaptureExitHazardRespawn(sceneName, origin, facingRight);
        }

        private void CaptureExitHazardRespawn(
            string sceneName,
            Vector3 origin,
            bool fallbackFacingRight)
        {
            HazardRespawnMarker marker =
                FindNearestHazardRespawnMarker(
                    sceneName,
                    origin,
                    string.Empty,
                    false);

            PlayerData playerData = PlayerData.instance;
            if (marker != null)
            {
                _exitRespawnMarkerName = marker.gameObject.name;
                _exitRespawnPosition = marker.transform.position;
                _exitRespawnFacingRight = marker.respawnFacingRight;

                if (playerData != null)
                {
                    playerData.SetHazardRespawn(marker);
                }

                return;
            }

            HeroController hero = HeroController.instance;
            Vector3 fallbackPosition = IsFiniteVector3(origin)
                ? origin
                : (hero != null ? hero.transform.position : Vector3.zero);
            _exitRespawnMarkerName = string.Empty;
            _exitRespawnPosition = fallbackPosition;
            _exitRespawnFacingRight = fallbackFacingRight;

            if (playerData != null)
            {
                playerData.SetHazardRespawn(
                    _exitRespawnPosition,
                    _exitRespawnFacingRight);
            }

            Modding.Logger.LogWarn(
                "[HKMP.Spectator] This scene contains no active HazardRespawnMarker; " +
                "the exit will use the hidden character's current position as a safe fallback.");
        }

        private HazardRespawnMarker FindNearestHazardRespawnMarker(
            string sceneName,
            Vector3 origin,
            string preferredMarkerName,
            bool preferName)
        {
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                return null;
            }

            HazardRespawnMarker[] markers =
                Resources.FindObjectsOfTypeAll<HazardRespawnMarker>();
            if (markers == null || markers.Length == 0)
            {
                return null;
            }

            IEnumerable<HazardRespawnMarker> candidates = markers
                .Where(marker =>
                    marker != null &&
                    marker.gameObject != null &&
                    marker.enabled &&
                    marker.gameObject.activeInHierarchy &&
                    marker.gameObject.scene.IsValid() &&
                    marker.gameObject.scene.isLoaded &&
                    string.Equals(
                        marker.gameObject.scene.name,
                        sceneName,
                        StringComparison.OrdinalIgnoreCase) &&
                    IsFiniteVector3(marker.transform.position));

            if (preferName && !string.IsNullOrWhiteSpace(preferredMarkerName))
            {
                List<HazardRespawnMarker> named = candidates
                    .Where(marker => string.Equals(
                        marker.gameObject.name,
                        preferredMarkerName,
                        StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (named.Count > 0)
                {
                    return named
                        .OrderBy(marker =>
                            (marker.transform.position - origin).sqrMagnitude)
                        .FirstOrDefault();
                }
            }

            return candidates
                .OrderBy(marker =>
                    (marker.transform.position - origin).sqrMagnitude)
                .FirstOrDefault();
        }

        private static bool IsFiniteVector3(Vector3 value)
        {
            return IsFinite(value.x) &&
                   IsFinite(value.y) &&
                   IsFinite(value.z);
        }

        private string FindSceneReloadGateName(string sceneName)
        {
            if (!_roundDeathSpectator &&
                _spectatorEntryPointCaptured &&
                string.Equals(
                    sceneName,
                    _spectatorEntryScene,
                    StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(_spectatorEntryGateName))
            {
                return _spectatorEntryGateName;
            }

            RefreshTransitionCache();
            return _transitionPoints
                .Where(point =>
                    point != null &&
                    point.gameObject != null &&
                    point.gameObject.activeInHierarchy &&
                    point.gameObject.scene.IsValid() &&
                    point.gameObject.scene.isLoaded &&
                    string.Equals(
                        point.gameObject.scene.name,
                        sceneName,
                        StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(point.name))
                .OrderBy(point =>
                    (point.transform.position - _exitRespawnPosition).sqrMagnitude)
                .Select(point => point.name)
                .FirstOrDefault() ?? "door";
        }

        private IEnumerator BeginSpectatorExitReload()
        {
            float fadeDeadline = Time.unscaledTime + ClickTransitionFadeDuration + 0.03f;
            while (_spectating &&
                   _exitRespawnSequenceRunning &&
                   Time.unscaledTime < fadeDeadline)
            {
                yield return null;
            }

            if (!_spectating || !_exitRespawnSequenceRunning)
            {
                yield break;
            }

            ClearFollowLockFade();
            float deadline = Time.unscaledTime + ExitSceneReloadTimeout;
            GameManager gameManager = GameManager.instance;
            while (gameManager != null &&
                   (gameManager.IsInSceneTransition || gameManager.IsLoadingSceneTransition) &&
                   Time.unscaledTime < deadline)
            {
                yield return null;
                gameManager = GameManager.instance;
            }

            if (!_spectating || !_exitRespawnSequenceRunning)
            {
                yield break;
            }

            gameManager = GameManager.instance;
            string sceneName = _exitRespawnScene;
            if (gameManager == null || string.IsNullOrWhiteSpace(sceneName))
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] GameManager became unavailable during exit; using the current scene hazard respawn without reloading.");
                SwitchExitRespawnToCurrentScene();
                _exitRespawnAfterReload = false;
                yield return StartCoroutine(CompleteSpectatorExitAfterReload());
                yield break;
            }

            ClearCompletedSceneLoad(gameManager);
            string gateName = FindSceneReloadGateName(sceneName);
            if (string.IsNullOrWhiteSpace(gateName))
            {
                gateName = "door";
            }

            bool beganTransition = false;
            while (_spectating &&
                   _exitRespawnSequenceRunning &&
                   Time.unscaledTime < deadline)
            {
                if (BeginSceneTransitionState(sceneName))
                {
                    beganTransition = true;
                    break;
                }

                yield return null;
                gameManager = GameManager.instance;
                if (gameManager == null)
                {
                    break;
                }
            }

            if (!_spectating || !_exitRespawnSequenceRunning)
            {
                yield break;
            }

            if (!beganTransition)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not begin the scene reload for spectator exit; completing the hazard respawn under the screen fade.");
                SwitchExitRespawnToCurrentScene();
                _exitRespawnAfterReload = false;
                yield return StartCoroutine(CompleteSpectatorExitAfterReload());
                yield break;
            }

            _transitionDestinationEntryGateName = gateName;
            _isFollowingSceneTransition = false;
            _followTransitionArmed = false;
            _manualSceneTransitionFade = false;

            TransitionPoint sourcePoint = FindTransitionPointByName(gateName);
            SubmitGameManagerSceneTransition(
                sceneName,
                gateName,
                gateName,
                sourcePoint,
                false);

            if (!_transitionInProgress)
            {
                SwitchExitRespawnToCurrentScene();
                _exitRespawnAfterReload = false;
                yield return StartCoroutine(CompleteSpectatorExitAfterReload());
            }
        }

        private IEnumerator CompleteSpectatorExitAfterReload()
        {
            int readyFrames = 0;
            int frame = 0;
            while (frame < 180 && _spectating && _exitRespawnSequenceRunning)
            {
                HeroController currentHero = HeroController.instance;
                GameManager gameManager = GameManager.instance;
                bool cameraReady =
                    GameCameras.instance != null &&
                    GameCameras.instance.cameraController != null &&
                    GameCameras.instance.tk2dCam != null;
                bool gameReady = gameManager != null &&
                                 !gameManager.IsInSceneTransition &&
                                 !gameManager.IsLoadingSceneTransition &&
                                 !gameManager.isPaused;

                if (currentHero != null && cameraReady && gameReady)
                {
                    readyFrames++;
                    if (readyFrames >= 2)
                    {
                        break;
                    }
                }
                else
                {
                    readyFrames = 0;
                }

                frame++;
                yield return null;
            }

            if (!_spectating || !_exitRespawnSequenceRunning)
            {
                yield break;
            }

            HeroController hero = HeroController.instance;
            if (hero == null)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HeroController is unavailable after scene reload; ending spectator mode under the fade so input and spectator state do not remain stuck.");
                _exitRespawnSequenceRunning = false;
                _exitRespawnAfterReload = false;
                StopSpectating(true, true);
                yield return StartCoroutine(RevealAfterSpectatorExitCameraSettles());
                yield break;
            }

            string currentScene = SafeCurrentScene();
            HazardRespawnMarker marker = FindNearestHazardRespawnMarker(
                currentScene,
                _exitRespawnPosition,
                _exitRespawnMarkerName,
                true);

            PlayerData playerData = PlayerData.instance;
            if (playerData != null)
            {
                if (marker != null)
                {
                    playerData.SetHazardRespawn(marker);
                    _exitRespawnPosition = marker.transform.position;
                    _exitRespawnFacingRight = marker.respawnFacingRight;
                }
                else
                {
                    playerData.SetHazardRespawn(
                        _exitRespawnPosition,
                        _exitRespawnFacingRight);
                }
            }

            if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
            {
                CaptureAndSuppressLocalHero(false);
            }
            else
            {
                _localHeroSnapshot.PrepareForSceneTransition(false);
            }

            Rigidbody2D body = hero.GetComponent<Rigidbody2D>();
            if (body != null)
            {
                body.velocity = Vector2.zero;
                body.angularVelocity = 0f;
            }

            Coroutine hazardRespawnCoroutine = null;
            try
            {
                hazardRespawnCoroutine = StartCoroutine(hero.HazardRespawn());
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not start the native hazard respawn: " + ex.Message);
            }

            if (hazardRespawnCoroutine != null)
            {
                yield return hazardRespawnCoroutine;
            }
            else
            {
                hero.transform.position = _exitRespawnPosition;
                if (_exitRespawnFacingRight)
                {
                    hero.FaceRight();
                }
                else
                {
                    hero.FaceLeft();
                }
            }

            hero = HeroController.instance;
            if (hero == null)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HeroController disappeared during hazard respawn; ending spectator mode under the fade.");
                _exitRespawnSequenceRunning = false;
                _exitRespawnAfterReload = false;
                StopSpectating(true, true);
                yield return StartCoroutine(RevealAfterSpectatorExitCameraSettles());
                yield break;
            }

            if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
            {
                CaptureAndSuppressLocalHero(true);
            }

            _frozenHeroPosition = hero.transform.position;
            _frozenHeroRotation = hero.transform.rotation;
            if (_localHeroSnapshot != null && _localHeroSnapshot.Hero == hero)
            {
                _localHeroSnapshot.Suppress(true);
            }

            _followingTarget = false;
            _hasTarget = false;
            _roundDeathSpectator = false;
            _roundDeathManualFreeCamera = false;
            _exitRespawnAfterReload = false;
            _exitAfterSceneTransition = false;
            _exitRespawnSequenceRunning = false;

            if (_mode == Shared.SpectatorMode.Free && SpectatorClientAddon.ExitLocked)
            {
                _freeCameraTarget = _frozenHeroPosition + _cameraFollowOffset;
                RefreshCameraOverrideMode();
                RequestFollowLockFadeRelease();
            }
            else
            {
                StopSpectating(true, true);
            }
            yield return StartCoroutine(RevealAfterSpectatorExitCameraSettles());
        }

        private IEnumerator RevealAfterSpectatorExitCameraSettles()
        {
            float deadline = Time.unscaledTime + ExitCameraSettleTimeout;
            int stableFrames = 0;
            Vector3 previousPosition = Vector3.zero;
            bool hasPreviousPosition = false;

            while (Time.unscaledTime < deadline)
            {
                Transform cameraTransform = GameCameras.instance != null &&
                                            GameCameras.instance.cameraController != null
                    ? GameCameras.instance.cameraController.transform
                    : null;
                if (cameraTransform == null)
                {
                    stableFrames = 0;
                    hasPreviousPosition = false;
                    yield return null;
                    continue;
                }

                Vector3 currentPosition = cameraTransform.position;
                if (hasPreviousPosition &&
                    (currentPosition - previousPosition).sqrMagnitude <= 0.0004f)
                {
                    stableFrames++;
                }
                else
                {
                    stableFrames = 0;
                }

                previousPosition = currentPosition;
                hasPreviousPosition = true;
                if (stableFrames >= 2)
                {
                    break;
                }

                yield return null;
            }

            if (_clickSceneTransitionFadeActive)
            {
                BeginClickSceneTransitionFadeIn(false);
            }
        }

    }
}
