using System;
using System.Collections;
using GlobalEnums;
using HKMP.Spectator.Shared;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private void BeginSpectating()
        {
            if (_spectating || _beginSpectatingRequested)
            {
                return;
            }

            _beginSpectatingRequested = true;
        }

        private IEnumerator BeginSpectatingAfterPause()
        {

            if (!BeginSpectating(SpectatorMode.Free, false, true, true))
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not start free spectator mode. " +
                    "The HeroController or camera is not ready.");
                yield break;
            }

            try
            {
                if (GameManager.instance != null &&
                    GameManager.instance.isPaused)
                {
                    GameManager.instance.ui.TogglePauseGame();
                }
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not close pause menu after activating spectator mode: " +
                    ex.Message);
                StopSpectating();
                yield break;
            }

            _hudVisibility.Hide();
            yield return null;
            TryFadeSceneIn();
        }

        private void CaptureSpectatorEntryPoint(HeroController hero)
        {
            _spectatorEntryPointCaptured = false;
            _spectatorEntryScene = string.Empty;
            _spectatorEntryGateName = string.Empty;
            _spectatorEntryPosition = Vector3.zero;
            _spectatorEntryFacingRight = true;

            if (hero == null)
            {
                return;
            }

            string sceneName = SafeCurrentScene();
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                sceneName = activeScene.IsValid() ? activeScene.name : string.Empty;
            }

            Vector3 position = hero.transform.position;
            if (string.IsNullOrWhiteSpace(sceneName) || !IsFiniteVector3(position))
            {
                return;
            }

            _spectatorEntryScene = sceneName;
            _spectatorEntryGateName = string.Equals(
                _lastEntryGateScene,
                sceneName,
                StringComparison.OrdinalIgnoreCase)
                ? (_lastEntryGateName ?? string.Empty)
                : string.Empty;
            _spectatorEntryPosition = position;
            _spectatorEntryFacingRight = hero.transform.localScale.x >= 0f;
            _spectatorEntryPointCaptured = true;
        }

        private bool BeginSpectating(
            SpectatorMode mode,
            bool closePauseMenu,
            bool notifyServer = true,
            bool deferHudHide = false)
        {
            if (_spectating || HeroController.instance == null ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null ||
                GameCameras.instance.tk2dCam == null ||
                (mode != SpectatorMode.Free && mode != SpectatorMode.Round))
            {
                return false;
            }

            HeroController hero = HeroController.instance;
            _cursorWasVisible = Cursor.visible;
            _cursorWasLocked = Cursor.lockState;

            Transform cameraTransform =
                GameCameras.instance.cameraController.transform;

            _freeCameraTarget = cameraTransform.position;
            _freeCameraVelocity = Vector3.zero;
            _followCameraVelocity = Vector3.zero;
            CaptureSpectatorEntryPoint(hero);
            _frozenHeroPosition = hero.transform.position;
            _frozenHeroRotation = hero.transform.rotation;
            _cameraFollowOffset = cameraTransform.position - _frozenHeroPosition;
            _desiredZoom = Mathf.Clamp(
                GameCameras.instance.tk2dCam.ZoomFactor,
                MinimumZoom,
                MaximumZoom);

            _mode = mode;
            bool roundActiveAtStart;
            _roundWasActiveWhileSpectating =
                SpectatorClientAddon.TryGetRoundActive(out roundActiveAtStart) &&
                roundActiveAtStart;
            _roundEndHandled = false;
            _roundsBenchReturnObserved = false;
            _roundsBenchReturnInProgress = false;
            _roundsBenchReturnFinishedAt = -1f;
            _nextRoundsBenchReturnPollAt = 0f;
            _nextRoundsBenchDestinationPollAt = 0f;
            _roundsBenchReturnReadyFrames = 0;
            _roundDeathSpectator = false;
            _roundDeathManualFreeCamera = false;
            _roundDeathLocked = false;
            _roundDeathRespawnCompleted = false;
            _roundDeathPlayerRespawned = false;
            _roundEndedWaitingForRespawn = false;
            _returnToBenchRequested = false;
            _roundDeathStartedAt = 0f;
            _roundDeathPreferredTargetId = ushort.MaxValue;
            _nextRoundDeathTargetRefreshAt = 0f;
            _roundDeathControlSuppressedHero = null;
            CaptureAndSuppressLocalHero(mode != SpectatorMode.Round);

            _spectating = true;
            _readyHotkeyBlock = SpectatorRoundsBenchIntegration.BlockReadyHotkey();
            Camera.onPreCull += HideHeroForCamera;
            Camera.onPostRender += RestoreHeroAfterCamera;
            HKMP.Spectator.API.SpectatorAPI.PublishState(this, _spectating, _mode);
            _visionOverride.Invalidate();
            _exitAfterSceneTransition = false;
            _exitRespawnSequenceRunning = false;
            _exitRespawnAfterReload = false;
            _exitRespawnScene = string.Empty;
            _exitRespawnMarkerName = string.Empty;
            _exitRespawnPosition = Vector3.zero;
            _exitRespawnFacingRight = true;
            _followingTarget = false;
            ResetFollowPositionHistory();
            _showTransitions = false;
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
            _hasTarget = false;
            _targetScene = string.Empty;
            _pendingTargetTransitionScene = string.Empty;
            _pendingTargetTransitionStartedAt = -1f;
            _nextFollowSceneTransitionAttemptAt = 0f;
            _followSceneTransitionRetryCount = 0;
            RefreshCameraOverrideMode();

            BeginCursorOverride();

            try
            {
                if (hero.vignette != null)
                {
                    hero.vignette.gameObject.SetActive(false);
                }

                if (mode == SpectatorMode.Free || mode == SpectatorMode.Round)
                {
                    hero.damageMode = DamageMode.NO_DAMAGE;
                    hero.RelinquishControl();
                }
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not disable local hero control: " +
                    ex.Message);
            }

            if (closePauseMenu)
            {
                try
                {
                    if (GameManager.instance != null && GameManager.instance.isPaused)
                    {
                        GameManager.instance.ui.TogglePauseGame();
                    }
                }
                catch (Exception ex)
                {
                    Modding.Logger.LogError(
                        "[HKMP.Spectator] Could not close pause menu: " +
                        ex.Message);
                }
            }

            if (!deferHudHide)
            {
                _hudVisibility.Hide();
            }

            if (notifyServer)
            {
                NotifySpectatorStateChanged(_mode);
            }

            return true;
        }

    }
}
