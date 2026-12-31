using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private bool _roundDeathSpectator;
        private bool _roundDeathManualFreeCamera;
        private bool _roundWasActiveWhileSpectating;
        private bool _roundEndHandled;
        private bool _roundsBenchReturnObserved;
        private bool _roundsBenchReturnInProgress;
        private float _roundsBenchReturnFinishedAt = -1f;
        private float _nextRoundsBenchReturnPollAt;
        private float _nextRoundsBenchDestinationPollAt;
        private int _roundsBenchReturnReadyFrames;
        private int _benchRetryCount;
        private bool _roundDeathLocked;
        private bool _suppressedRoundDeathCompletionFailedLogged;
        private bool _roundDeathRespawnCompleted;
        private bool _roundDeathPlayerRespawned;
        private bool _roundEndedWaitingForRespawn;
        private bool _returnToBenchRequested;
        private float _nextRoundExitPolicyRefreshAt;
        private float _roundDeathStartedAt;
        private float _nextRoundDeathTargetRefreshAt;
        private ushort _roundDeathPreferredTargetId = ushort.MaxValue;

        private bool UpdateRoundLifecycle()
        {
            if (!_roundDeathSpectator && SpectatorClientAddon.ExitLocked)
            {
                _roundWasActiveWhileSpectating = false;
                _roundsBenchReturnObserved = false;
                return false;
            }
            if (_roundDeathSpectator || _roundWasActiveWhileSpectating || _roundsBenchReturnObserved)
            {
                ObserveRoundsManagedBenchReturn();
            }
            GameManager transitionManager = GameManager.instance;
            if (_roundDeathSpectator &&
                !_transitionInProgress &&
                !_externalSceneTransitionInProgress &&
                transitionManager != null &&
                (transitionManager.IsInSceneTransition ||
                    transitionManager.IsLoadingSceneTransition))
            {
                BeginExternalRoundDeathSceneTransition(string.Empty);
            }
            bool roundActive;
            if (SpectatorClientAddon.TryGetRoundActive(out roundActive))
            {
                if (roundActive)
                {
                    _roundWasActiveWhileSpectating = true;
                    _roundEndHandled = false;
                }
                else if (_roundWasActiveWhileSpectating && !_roundEndHandled)
                {
                    _roundEndHandled = true;
                    OnRoundEnded();
                }
            }
            if (_roundDeathSpectator &&
                !roundActive &&
                SpectatorClientAddon.HasSuppressedRoundDeath)
            {
                CompleteSuppressedRoundDeath();
                return true;
            }
            if (_externalSceneTransitionInProgress)
            {
                UpdateExternalRoundDeathSceneTransition();
                if (_externalSceneTransitionInProgress)
                {
                    return true;
                }
            }
            if (_roundDeathSpectator && !roundActive)
            {
                BeginRoundEndRespawnWait();
                if (_transitionInProgress)
                {
                    UpdateDuringSceneTransition();
                    return true;
                }
                return UpdateRoundsManagedBenchReturn();
            }
            else if (_roundsBenchReturnObserved && !roundActive)
            {
                if (UpdateRoundsManagedBenchReturn())
                {
                    return true;
                }
                BeginSafeSpectatorExit();
                return true;
            }
            return false;
        }
    }
}
