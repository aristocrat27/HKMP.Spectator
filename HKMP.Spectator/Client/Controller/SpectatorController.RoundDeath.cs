using GlobalEnums;
using HKMP.Spectator.Shared;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        public bool EnterRoundSpectating(ushort targetPlayerId)
        {
            if (!_roundDeathSpectator)
            {
                _visionOverride.Restore();
            }

            if (!_spectating)
            {
                if (!BeginSpectating(SpectatorMode.Round, false))
                {
                    return false;
                }
            }
            else if (!_roundDeathSpectator)
            {
                SetSpectatorMode(SpectatorMode.Round);
            }

            if (!_roundDeathSpectator)
            {
                _roundDeathSpectator = true;
                _roundDeathManualFreeCamera = false;
                _roundDeathRespawnCompleted = false;
                _roundDeathPlayerRespawned = false;
                _roundEndedWaitingForRespawn = false;
                _returnToBenchRequested = false;
                _roundDeathStartedAt = Time.unscaledTime;
                _roundDeathControlSuppressedHero = null;
                _roundDeathPreferredTargetId = targetPlayerId;
                _nextRoundDeathTargetRefreshAt = 0f;
                TryFadeSceneIn();
            }
            else if (_roundDeathPreferredTargetId == ushort.MaxValue &&
                     targetPlayerId != ushort.MaxValue)
            {
                _roundDeathPreferredTargetId = targetPlayerId;
            }

            try
            {
                HeroController hero = HeroController.instance;
                if (hero != null)
                {
                    hero.damageMode = DamageMode.NO_DAMAGE;
                    hero.RelinquishControl();
                }
            }
            catch
            {
            }

            TrySelectRoundDeathTarget();
            RefreshCameraOverrideMode();
            return _spectating && _roundDeathSpectator;
        }

        public void OnRoundEnded()
        {
            if (!_spectating || _exitRespawnSequenceRunning) return;

            if (_roundDeathSpectator)
            {
                _roundWasActiveWhileSpectating = false;
                _roundEndHandled = true;
                BeginRoundEndRespawnWait();
                if (SpectatorClientAddon.HasSuppressedRoundDeath) CompleteSuppressedRoundDeath();
                ObserveRoundsManagedBenchReturn(true);
                return;
            }

            if (SpectatorClientAddon.IsRoundActive())
            {
                _roundWasActiveWhileSpectating = true;
                _roundEndHandled = false;
                return;
            }

            _roundWasActiveWhileSpectating = false;
            _roundEndHandled = true;

            if (SpectatorClientAddon.ExitLocked) return;
            if (ObserveRoundsManagedBenchReturn(true))
            {
                BeginRoundEndRespawnWait();
                return;
            }

            if (SpectatorRoundsBenchIntegration.IsAtRoundsReturnBench())
            {
                _roundsBenchReturnObserved = true;
                BeginRoundEndRespawnWait();
                return;
            }

            if (_transitionInProgress)
            {
                _exitAfterSceneTransition = true;
                return;
            }

            BeginSafeSpectatorExit();
        }

        private void CompleteSuppressedRoundDeath()
        {
            if (!SpectatorRoundsBenchIntegration.CompleteSuppressedRoundDeath())
            {
                if (!_suppressedRoundDeathCompletionFailedLogged)
                {
                    _suppressedRoundDeathCompletionFailedLogged = true;
                    Modding.Logger.LogError(
                        "[HKMP.Spectator] Could not complete the suppressed death before HKMP.Rounds bench return.");
                }

                return;
            }

            _suppressedRoundDeathCompletionFailedLogged = false;
            SpectatorClientAddon.ClearSuppressedRoundDeath();
        }

        private void BeginRoundEndRespawnWait()
        {
            if (_roundEndedWaitingForRespawn)
            {
                return;
            }

            _roundEndedWaitingForRespawn = true;
            _roundsBenchReturnFinishedAt = -1f;
            _roundsBenchReturnReadyFrames = 0;
            _benchRetryCount = 0;
            _exitAfterSceneTransition = false;
            _roundDeathRespawnCompleted = false;
            _roundDeathPlayerRespawned = false;
            _showTransitions = false;
            LeaveFollow();
        }

        private bool ObserveRoundsManagedBenchReturn(bool force = false)
        {
            float now = Time.unscaledTime;
            if (!force && now < _nextRoundsBenchReturnPollAt)
            {
                return _roundsBenchReturnInProgress;
            }

            _nextRoundsBenchReturnPollAt = now + 0.1f;
            _roundsBenchReturnInProgress =
                SpectatorRoundsBenchIntegration.IsRoundEndReturnPending ||
                SpectatorRoundsBenchIntegration.IsBenchWarpRunning;

            if (_roundsBenchReturnInProgress && !_roundsBenchReturnObserved)
            {
                _roundsBenchReturnObserved = true;
                _roundsBenchReturnFinishedAt = -1f;
                _nextRoundsBenchDestinationPollAt = 0f;
                _roundsBenchReturnReadyFrames = 0;
            }

            return _roundsBenchReturnInProgress;
        }

        private bool UpdateRoundsManagedBenchReturn()
        {
            if (!_spectating || (!_roundDeathSpectator && !_roundsBenchReturnObserved)) return false;

            if (ObserveRoundsManagedBenchReturn())
            {
                _roundsBenchReturnFinishedAt = -1f;
                _roundsBenchReturnReadyFrames = 0;
                return true;
            }

            float now = Time.unscaledTime;
            var manager = GameManager.instance;
            var hero = HeroController.instance;
            var cameras = GameCameras.instance;
            Scene scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (manager == null || manager.isPaused || manager.IsInSceneTransition ||
                manager.IsLoadingSceneTransition || hero == null || hero.cState?.dead == true ||
                cameras == null || cameras.cameraController == null || cameras.tk2dCam == null ||
                !scene.IsValid() || !scene.isLoaded)
            {
                _roundsBenchReturnReadyFrames = 0;
                _roundsBenchReturnFinishedAt = -1f;
                return true;
            }

            if (_roundsBenchReturnFinishedAt < 0f)
            {
                _roundsBenchReturnFinishedAt = now;
                _nextRoundsBenchDestinationPollAt = now;
            }
            if (now < _nextRoundsBenchDestinationPollAt) return true;
            _nextRoundsBenchDestinationPollAt = now + RoundDeathRespawnPollInterval;

            if (SpectatorRoundsBenchIntegration.IsAtRoundsReturnBench())
            {
                if (++_roundsBenchReturnReadyFrames < 2 || ObserveRoundsManagedBenchReturn(true)) return true;
                _frozenHeroPosition = hero.transform.position;
                _frozenHeroRotation = hero.transform.rotation;
                TryFadeSceneIn();
                StopSpectating();
                return true;
            }

            _roundsBenchReturnReadyFrames = 0;
            float elapsed = now - _roundsBenchReturnFinishedAt;
            if (!_roundDeathSpectator)
            {
                if (elapsed < 1f) return true;
                _roundsBenchReturnObserved = false;
                _roundsBenchReturnFinishedAt = -1f;
                return false;
            }

            float delay = _benchRetryCount == 0 ? RoundDeathRespawnGraceSeconds : _benchRetryCount == 1 ? 5f : 30f;
            if (elapsed < delay || ObserveRoundsManagedBenchReturn(true)) return true;
            _roundsBenchReturnFinishedAt = now;
            _benchRetryCount++;
            if (SpectatorRoundsBenchIntegration.TryStartRoundEndBenchWarp(out string message))
            {
                ObserveRoundsManagedBenchReturn(true);
            }
            else
            {
                Modding.Logger.LogWarn("[HKMP.Spectator] Waiting for the round return bench: " + message);
            }
            return true;
        }
    }
}
