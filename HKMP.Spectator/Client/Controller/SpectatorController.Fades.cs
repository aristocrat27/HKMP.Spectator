using System;
using Hkmp.Api.Client;
using HKMP.Spectator.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using System.Collections;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private bool _followLockFadeActive;
        private bool _followLockFadeReleaseRequested;
        private bool _followLockFadeRevealing;
        private float _followLockFadeStartedAt;
        private float _followLockFadeRevealStartedAt;
        private ushort _followLockFadeTargetPlayerId;
        private bool _clickSceneTransitionFadeActive;
        private bool _clickSceneTransitionFadeRevealing;
        private float _clickSceneTransitionFadeStartedAt;
        private float _clickSceneTransitionFadeRevealStartedAt;
        private float _clickSceneTransitionFadeRevealStartAlpha = 1f;
        private Coroutine _clickTransitionRevealCoroutine;

        private static float GetCameraDeltaTime()
        {
            return Mathf.Max(0f, Time.unscaledDeltaTime);
        }

        private void BeginFollowLockFade(ushort targetPlayerId)
        {
            float now = Time.unscaledTime;
            if (_followLockFadeActive)
            {
                _followLockFadeTargetPlayerId = targetPlayerId;
                _followLockFadeReleaseRequested = false;
                if (_followLockFadeRevealing)
                {
                    _followLockFadeRevealing = false;
                    _followLockFadeStartedAt = now - FollowLockFadeOutDuration;
                    _followLockFadeRevealStartedAt = 0f;
                }

                return;
            }

            _followLockFadeActive = true;
            _followLockFadeReleaseRequested = false;
            _followLockFadeRevealing = false;
            _followLockFadeStartedAt = now;
            _followLockFadeRevealStartedAt = 0f;
            _followLockFadeTargetPlayerId = targetPlayerId;
        }

        private void RequestFollowLockFadeRelease()
        {
            if (!_followLockFadeActive)
            {
                return;
            }

            _followLockFadeReleaseRequested = true;
            UpdateFollowLockFade();
        }

        private void UpdateFollowLockFade()
        {
            if (!_followLockFadeActive)
            {
                return;
            }

            float now = Time.unscaledTime;
            if (!_followLockFadeReleaseRequested &&
                now - _followLockFadeStartedAt >= FollowLockFadeTimeout)
            {
                _followLockFadeReleaseRequested = true;
            }

            if (!_followLockFadeRevealing)
            {
                if (_followLockFadeReleaseRequested &&
                    now - _followLockFadeStartedAt >= FollowLockFadeOutDuration)
                {
                    _followLockFadeRevealing = true;
                    _followLockFadeRevealStartedAt = now;
                }

                return;
            }

            if (now - _followLockFadeRevealStartedAt >= FollowLockFadeInDuration)
            {
                ClearFollowLockFade();
            }
        }

        private float GetFollowLockFadeAlpha()
        {
            if (!_followLockFadeActive)
            {
                return 0f;
            }

            if (_followLockFadeRevealing)
            {
                return 1f - Mathf.Clamp01(
                    (Time.unscaledTime - _followLockFadeRevealStartedAt) /
                    FollowLockFadeInDuration);
            }

            return Mathf.Clamp01(
                (Time.unscaledTime - _followLockFadeStartedAt) /
                FollowLockFadeOutDuration);
        }

        private void BeginClickSceneTransitionFade()
        {
            if (_clickTransitionRevealCoroutine != null)
            {
                StopCoroutine(_clickTransitionRevealCoroutine);
                _clickTransitionRevealCoroutine = null;
            }

            _clickSceneTransitionFadeActive = true;
            _clickSceneTransitionFadeRevealing = false;
            _clickSceneTransitionFadeStartedAt = Time.unscaledTime;
            _clickSceneTransitionFadeRevealStartedAt = 0f;
            _clickSceneTransitionFadeRevealStartAlpha = 1f;
        }

        private void BeginClickSceneTransitionFadeIn(bool waitUntilFullyOpaque)
        {
            if (!_clickSceneTransitionFadeActive)
            {
                return;
            }

            bool wasRevealing = _clickSceneTransitionFadeRevealing;
            float currentAlpha = GetClickSceneTransitionFadeAlpha();
            float now = Time.unscaledTime;
            _clickSceneTransitionFadeRevealing = true;

            if (waitUntilFullyOpaque && !wasRevealing)
            {
                _clickSceneTransitionFadeRevealStartAlpha = 1f;
                _clickSceneTransitionFadeRevealStartedAt = Mathf.Max(
                    now,
                    _clickSceneTransitionFadeStartedAt + ClickTransitionFadeDuration);
            }
            else
            {
                _clickSceneTransitionFadeRevealStartAlpha = currentAlpha;
                _clickSceneTransitionFadeRevealStartedAt = now;
            }
        }

        private IEnumerator RevealClickTransitionAfterCameraSettles()
        {
            float deadline = Time.unscaledTime + ExitCameraSettleTimeout;
            int stableFrames = 0;
            Vector3 previousPosition = Vector3.zero;
            bool hasPreviousPosition = false;

            while (_spectating &&
                   _clickSceneTransitionFadeActive &&
                   !_transitionInProgress &&
                   Time.unscaledTime < deadline)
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

            if (_clickSceneTransitionFadeActive && !_transitionInProgress)
            {
                BeginClickSceneTransitionFadeIn(false);
            }

            _clickTransitionRevealCoroutine = null;
        }

        private void UpdateClickSceneTransitionFade()
        {
            if (_clickSceneTransitionFadeActive &&
                _clickSceneTransitionFadeRevealing &&
                Time.unscaledTime - _clickSceneTransitionFadeRevealStartedAt >=
                ClickTransitionFadeDuration)
            {
                ClearClickSceneTransitionFade();
            }
        }

        private float GetClickSceneTransitionFadeAlpha()
        {
            if (!_clickSceneTransitionFadeActive)
            {
                return 0f;
            }

            if (_clickSceneTransitionFadeRevealing)
            {
                return Mathf.Lerp(
                    _clickSceneTransitionFadeRevealStartAlpha,
                    0f,
                    Mathf.Clamp01(
                        (Time.unscaledTime - _clickSceneTransitionFadeRevealStartedAt) /
                        ClickTransitionFadeDuration));
            }

            return Mathf.Clamp01(
                (Time.unscaledTime - _clickSceneTransitionFadeStartedAt) /
                ClickTransitionFadeDuration);
        }

        private void ClearClickSceneTransitionFade()
        {
            if (_clickTransitionRevealCoroutine != null) StopCoroutine(_clickTransitionRevealCoroutine);
            _clickSceneTransitionFadeActive = false;
            _clickSceneTransitionFadeRevealing = false;
            _clickTransitionRevealCoroutine = null;
            _clickSceneTransitionFadeStartedAt = 0f;
            _clickSceneTransitionFadeRevealStartedAt = 0f;
            _clickSceneTransitionFadeRevealStartAlpha = 1f;
        }

        private void UpdateFadeOverlay()
        {
            float alpha = Mathf.Max(
                GetFollowLockFadeAlpha(),
                GetClickSceneTransitionFadeAlpha());
            SpectatorFadeOverlay.SetAlpha(alpha);
        }

        private void TryCompleteFollowLockFadeIfAttached(bool nativeCameraUpdated)
        {
            if (!_followLockFadeActive ||
                !_spectating ||
                !_followingTarget ||
                !_hasTarget ||
                _targetPlayerId != _followLockFadeTargetPlayerId ||
                _transitionInProgress)
            {
                return;
            }

            string currentScene = SafeCurrentScene();
            if (string.IsNullOrWhiteSpace(currentScene) ||
                !string.Equals(
                    _targetScene,
                    currentScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            IClientPlayer target = GetTargetPlayer();
            if (target == null ||
                !target.IsInLocalScene ||
                target.PlayerContainer == null)
            {
                Scene loadedScene = UnityEngine.SceneManagement.SceneManager.GetSceneByName(
                    currentScene);
                if (!_roundDeathSpectator ||
                    !loadedScene.IsValid() ||
                    !loadedScene.isLoaded ||
                    Time.unscaledTime - _followLockFadeStartedAt < 0.35f)
                {
                    return;
                }

                Transform fallbackCamera = GameCameras.instance != null &&
                                           GameCameras.instance.cameraController != null
                    ? GameCameras.instance.cameraController.transform
                    : null;
                if (fallbackCamera == null)
                {
                    return;
                }

                Vector3 fallbackPosition = _lastTargetPosition + _cameraFollowOffset;
                fallbackPosition.z = fallbackCamera.position.z;
                fallbackCamera.position = fallbackPosition;
                _freeCameraTarget = fallbackPosition;
                _followCameraVelocity = Vector3.zero;
                RequestFollowLockFadeRelease();
                return;
            }

            Vector3 targetPosition = GetInterpolatedFollowPosition(target);
            _lastTargetPosition = targetPosition;

            if (!nativeCameraUpdated)
            {
                if (ShouldUseNativeFollowCamera())
                {
                    return;
                }

                Transform cameraTransform = GameCameras.instance != null &&
                                           GameCameras.instance.cameraController != null
                    ? GameCameras.instance.cameraController.transform
                    : null;
                if (cameraTransform == null)
                {
                    return;
                }

                Vector3 cameraPosition = targetPosition + _cameraFollowOffset;
                cameraPosition.z = cameraTransform.position.z;
                cameraTransform.position = cameraPosition;
                _freeCameraTarget = cameraPosition;
            }

            RequestFollowLockFadeRelease();
        }

        private void ClearFollowLockFade()
        {
            _followLockFadeActive = false;
            _followLockFadeReleaseRequested = false;
            _followLockFadeRevealing = false;
            _followLockFadeStartedAt = 0f;
            _followLockFadeRevealStartedAt = 0f;
            _followLockFadeTargetPlayerId = 0;
        }

    }
}
