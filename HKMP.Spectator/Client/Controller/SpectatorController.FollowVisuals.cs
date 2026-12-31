using Hkmp.Api.Client;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private readonly SpectatorMotionBuffer _followMotionBuffer =
            new SpectatorMotionBuffer();
        private int _followMotionCacheFrame = -1;
        private bool _followMotionCacheValid;
        private Vector3 _followMotionCachedPosition;
        private ushort _followVisualPlayerId = ushort.MaxValue;
        private GameObject _followVisualContainer;
        private Transform _followVisualPlayerObject;
        private Transform _followVisualNameplate;
        private Vector3 _followVisualAppliedOffset;

        private void UpdateFollowVisualOffset(IClientPlayer player)
        {
            if (player == null || player.PlayerObject == null)
            {
                RestoreFollowVisualOffset();
                return;
            }

            GameObject container = player.PlayerContainer;
            Transform playerObject = player.PlayerObject.transform;
            if (_followVisualPlayerId != player.Id ||
                _followVisualContainer != container ||
                _followVisualPlayerObject != playerObject)
            {
                RestoreFollowVisualOffset();
                _followVisualPlayerId = player.Id;
                _followVisualContainer = container;
                _followVisualPlayerObject = playerObject;
                _followVisualNameplate = container.transform.Find("Username");
            }

            Vector3 rootPosition = container.transform.position;
            Vector3 visualPosition = GetInterpolatedFollowPosition(player);
            Vector3 worldOffset = visualPosition - rootPosition;
            worldOffset.z = 0f;
            if (worldOffset == Vector3.zero && _followVisualAppliedOffset == Vector3.zero) return;
            Vector3 offset = container.transform.InverseTransformVector(worldOffset);
            offset.z = 0f;
            if (offset == _followVisualAppliedOffset) return;
            if (!IsFiniteVector3(offset))
            {
                RestoreFollowVisualOffset();
                return;
            }

            if (_followVisualPlayerObject != null)
            {
                Vector3 basePosition =
                    _followVisualPlayerObject.localPosition - _followVisualAppliedOffset;
                _followVisualPlayerObject.localPosition = basePosition + offset;
            }

            if (_followVisualNameplate != null)
            {
                Vector3 basePosition =
                    _followVisualNameplate.localPosition - _followVisualAppliedOffset;
                _followVisualNameplate.localPosition = basePosition + offset;
            }

            _followVisualAppliedOffset = offset;
        }

        private void RestoreFollowVisualOffset()
        {
            if (_followVisualPlayerObject != null)
            {
                _followVisualPlayerObject.localPosition -= _followVisualAppliedOffset;
            }

            if (_followVisualNameplate != null)
            {
                _followVisualNameplate.localPosition -= _followVisualAppliedOffset;
            }

            _followVisualPlayerId = ushort.MaxValue;
            _followVisualContainer = null;
            _followVisualPlayerObject = null;
            _followVisualNameplate = null;
            _followVisualAppliedOffset = Vector3.zero;
        }

        private Vector3 GetInterpolatedFollowPosition(IClientPlayer target)
        {
            if (!_spectating || !_followingTarget || !_hasTarget)
            {
                return _lastTargetPosition;
            }

            int frame = Time.frameCount;
            if (_followMotionCacheValid && _followMotionCacheFrame == frame)
            {
                return _followMotionCachedPosition;
            }

            if (target == null || !target.IsInLocalScene || target.PlayerContainer == null)
            {
                ResetFollowPositionHistory();
                _followMotionCachedPosition = _lastTargetPosition;
                _followMotionCacheFrame = frame;
                _followMotionCacheValid = true;
                return _followMotionCachedPosition;
            }

            _followMotionBuffer.Capture(target, SafeCurrentScene());
            _followMotionCachedPosition = _followMotionBuffer.GetPosition(_lastTargetPosition);
            _followMotionCacheFrame = frame;
            _followMotionCacheValid = true;
            return _followMotionCachedPosition;
        }

        private void ResetFollowPositionHistory()
        {
            Enemies.Reset();
            _targetLookupFrame = -1;
            _cachedPlayer = null;
            _followMotionBuffer.Reset();
            _followMotionCacheFrame = -1;
            _followMotionCacheValid = false;
            _followMotionCachedPosition = Vector3.zero;
        }
    }
}
