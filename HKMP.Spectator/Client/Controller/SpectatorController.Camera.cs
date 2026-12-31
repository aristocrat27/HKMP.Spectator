using System;
using Hkmp.Api.Client;
using HKMP.Spectator.Shared;
using HKMP.Spectator.Settings;
using UnityEngine;
namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private Vector3 _freeCameraTarget;
        private Vector3 _cameraFollowOffset;
        private Vector3 _freeCameraVelocity;
        private Vector3 _followCameraVelocity;

        private void UpdateFreeCamera(bool allowInput)
        {
            float horizontal = 0f;
            float vertical = 0f;

            var actions = allowInput ? InputHandler.Instance?.inputActions : null;
            if (actions != null)
            {
                if (actions.left.IsPressed) horizontal -= 1f;
                if (actions.right.IsPressed) horizontal += 1f;
                if (actions.up.IsPressed) vertical += 1f;
                if (actions.down.IsPressed) vertical -= 1f;
            }

            if (allowInput && Mathf.Abs(horizontal) < 0.01f)
            {
                if (Input.GetKey(KeyCode.A)) horizontal -= 1f;
                if (Input.GetKey(KeyCode.D)) horizontal += 1f;
            }

            if (allowInput && Mathf.Abs(vertical) < 0.01f)
            {
                if (Input.GetKey(KeyCode.W)) vertical += 1f;
                if (Input.GetKey(KeyCode.S)) vertical -= 1f;
            }

            var cameras = GameCameras.instance;
            float deltaTime = Mathf.Min(0.05f, GetCameraDeltaTime());
            if (horizontal != 0f || vertical != 0f)
            {
                float zoom = Mathf.Max(0.1f, cameras.tk2dCam.ZoomFactor);
                bool fast = SpectatorInputActions.Keybinds?.FastCamera?.IsPressed == true;
                float speedMultiplier = fast ? GetCameraAccelerationMultiplier() : 1f;
                Vector2 direction = new Vector2(horizontal, vertical);
                if (direction.sqrMagnitude > 1f)
                {
                    direction.Normalize();
                }

                float distance = deltaTime * GetCameraMoveSpeed() * speedMultiplier / zoom;
                _freeCameraTarget += new Vector3(direction.x * distance, direction.y * distance, 0f);
            }

            Transform cameraTransform = cameras.cameraController.transform;
            var current = cameraTransform.position;
            var next = FreeCameraMotion.Advance(current, _freeCameraTarget, ref _freeCameraVelocity,
                GetFreeCameraSmoothTime(), deltaTime);
            if (current.x != next.x || current.y != next.y) cameraTransform.position = next;
        }

        private bool CanUseNativeFollowCamera() =>
            _spectating && !_roundDeathSpectator && _mode == SpectatorMode.Free &&
            SpectatorVisionOverride.RadianceGate(_targetScene) == null;

        private bool ShouldUseNativeFollowCamera() => CanUseNativeFollowCamera() && LocalFollowTarget() != null;

        private void RefreshCameraOverrideMode()
        {
            CameraOverrideActive = _spectating &&
                                   !_externalSceneTransitionInProgress &&
                                   !ShouldUseNativeFollowCamera();
        }

        private void UpdateNativeFollowHero(IClientPlayer target)
        {
            var hero = HeroController.instance;
            if (hero == null) return;
            var root = hero.transform;
            var current = root.position;
            var position = GetInterpolatedFollowPosition(target);
            position.z = current.z;
            if (position != current) root.position = position;
        }

        private void UpdateZoom()
        {
            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.001f)
            {
                if (_followingTarget && _targetZoomInitialized)
                {
                    _followZoomAdjustment += scroll / 20f;
                    _desiredZoom = Mathf.Clamp(
                        _targetZoomFactor + _followZoomAdjustment,
                        MinimumZoom,
                        MaximumZoom);
                }
                else
                {
                    _desiredZoom = Mathf.Clamp(
                        _desiredZoom + scroll / 20f,
                        MinimumZoom,
                        MaximumZoom);
                }
            }

            float current = GameCameras.instance.tk2dCam.ZoomFactor;
            if (current == _desiredZoom) return;
            if (Mathf.Abs(current - _desiredZoom) < 0.0001f)
            {
                GameCameras.instance.tk2dCam.ZoomFactor = _desiredZoom;
                return;
            }
            float deltaTime = Mathf.Max(0f, Time.unscaledDeltaTime);
            float blend = 1f - Mathf.Exp(-CameraZoomSmoothing * deltaTime);

            GameCameras.instance.tk2dCam.ZoomFactor = Mathf.Lerp(
                current,
                _desiredZoom,
                blend);
        }

        internal EnemyStream Enemies { get; } = new();

        private void LateUpdate()
        {
            bool capture = !_spectating && SpectatorClientAddon.CaptureRequested;
            var target = _spectating && !_transitionInProgress && !_externalSceneTransitionInProgress
                ? LocalFollowTarget() : null;
            if (capture || target != null)
                Enemies.Tick(SafeCurrentScene(), target?.Id ?? ushort.MaxValue, capture);
            else if (Enemies.Running) Enemies.Reset();

            UpdateSpectatorUi();
            if (target != null) UpdateFollowVisualOffset(target);
            else if (_followVisualPlayerObject != null || _followVisualNameplate != null)
            {
                RestoreFollowVisualOffset();
            }

            if (!_spectating)
            {
                SendLocalCameraStateIfDue();
                return;
            }

            if (_externalSceneTransitionInProgress)
            {
                CameraOverrideActive = false;
                return;
            }

            if (!_transitionInProgress)
            {
                _visionOverride.Apply(SafeCurrentScene());

                SuppressSpectatorVignette();
            }

            if (_transitionInProgress ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null)
            {
                return;
            }

            bool nativeFollow = target != null && CanUseNativeFollowCamera();
            CameraOverrideActive = !nativeFollow;

            if (_followingTarget && !nativeFollow)
            {
                if (!string.IsNullOrEmpty(_targetScene) &&
                    !string.Equals(_targetScene, SafeCurrentScene(), StringComparison.OrdinalIgnoreCase)) return;
                if (target != null) _lastTargetPosition = GetInterpolatedFollowPosition(target);
                _freeCameraTarget = _lastTargetPosition + _cameraFollowOffset;
                Transform followCamera = GameCameras.instance.cameraController.transform;
                Vector3 followPosition = _freeCameraTarget;
                Vector3 current = followCamera.position;
                followPosition.z = current.z;
                followCamera.position = Vector3.SmoothDamp(
                    current,
                    followPosition,
                    ref _followCameraVelocity,
                    FollowCameraSmoothTime,
                    Mathf.Infinity,
                    Mathf.Max(0.0001f, GetCameraDeltaTime()));
                TryCompleteFollowLockFadeIfAttached(false);
            }
        }

    }
}
