using System.Collections.Generic;
using Hkmp.Api.Client;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        internal bool ApiIsSpectating
        {
            get { return _spectating; }
        }

        internal HKMP.Spectator.Shared.SpectatorMode ApiCurrentMode
        {
            get
            {
                return _spectating
                    ? _mode
                    : HKMP.Spectator.Shared.SpectatorMode.None;
            }
        }

        internal bool TryFollowPlayer(ushort playerId)
        {
            if (!_spectating || _transitionInProgress || _externalSceneTransitionInProgress ||
                _destroying || _roundEndedWaitingForRespawn || _returnToBenchRequested ||
                _api == null || _api.ClientManager == null)
            {
                return false;
            }

            IClientPlayer target = _api.ClientManager.GetPlayer(playerId);
            if (target == null ||
                (_isRemoteSpectator != null && _isRemoteSpectator(target.Id)))
            {
                return false;
            }

            List<IClientPlayer> eligiblePlayers = GetEligiblePlayers();
            bool isEligible = false;
            for (int i = 0; i < eligiblePlayers.Count; i++)
            {
                IClientPlayer eligiblePlayer = eligiblePlayers[i];
                if (eligiblePlayer != null && eligiblePlayer.Id == playerId)
                {
                    isEligible = true;
                    break;
                }
            }

            if (!isEligible)
            {
                return false;
            }

            if (!target.IsInLocalScene || target.PlayerContainer == null ||
                target.PlayerObject == null)
            {
                BeginFollowLockFade(target.Id);
            }

            SetTarget(target);
            _followingTarget = true;
            _roundDeathManualFreeCamera = false;
            RefreshCameraOverrideMode();
            return true;
        }

        internal bool TrySetFreeCamera()
        {
            if (!_spectating || _transitionInProgress || _externalSceneTransitionInProgress ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null)
            {
                return false;
            }

            if (!_followingTarget)
            {
                return true;
            }

            ToggleCameraMode();
            return !_followingTarget;
        }

        internal bool TryExitSpectator()
        {
            if (!_spectating || _destroying || SpectatorClientAddon.ExitLocked)
            {
                return false;
            }

            TryStopSpectatingFromUser();
            return true;
        }
    }
}
