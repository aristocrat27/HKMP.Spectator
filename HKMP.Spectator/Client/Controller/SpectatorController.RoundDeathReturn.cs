using System.Collections.Generic;
using GlobalEnums;
using Hkmp.Api.Client;
using HKMP.Spectator.Shared;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private void RequestSpectatorExit()
        {
            TryStopSpectatingFromUser();
        }

        private void SetSpectatorMode(SpectatorMode mode, bool notifyServer = true)
        {
            if (!_spectating ||
                (mode != SpectatorMode.Free && mode != SpectatorMode.Round) ||
                _mode == mode)
            {
                return;
            }

            _mode = mode;
            HKMP.Spectator.API.SpectatorAPI.PublishState(this, _spectating, _mode);

            HeroController hero = HeroController.instance;
            if (hero != null)
            {
                if (_mode == SpectatorMode.Free && !_roundDeathSpectator)
                {
                    _frozenHeroPosition = hero.transform.position;
                    _frozenHeroRotation = hero.transform.rotation;
                    try
                    {
                        hero.damageMode = DamageMode.NO_DAMAGE;
                        hero.RelinquishControl();
                    }
                    catch
                    {
                    }
                }
            }

            if (_localHeroSnapshot != null && _localHeroSnapshot.Hero != null)
            {
                _localHeroSnapshot.Suppress(
                    ShouldDisableHeroColliders(),
                    ShouldSuppressLocalHeroVisuals());
            }

            RefreshCameraOverrideMode();

            if (notifyServer)
            {
                NotifySpectatorStateChanged(_mode);
            }
        }

        private bool ShouldDisableHeroColliders()
        {
            if (!_roundDeathSpectator)
            {
                return true;
            }

            return _roundDeathRespawnCompleted && !_transitionInProgress;
        }

        private bool ShouldSuppressLocalHeroVisuals()
        {
            return !_roundDeathSpectator || !_roundDeathPlayerRespawned;
        }

        private void UpdateRoundDeathControlLock()
        {
            if (!_roundDeathLocked)
            {
                return;
            }

            HeroController hero = HeroController.instance;
            if (SpectatorClientAddon.IsRoundActive())
            {
                if (hero != null && hero != _roundDeathControlSuppressedHero)
                {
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

                return;
            }

            _roundDeathLocked = false;
            _roundDeathControlSuppressedHero = null;
            if (hero != null)
            {
                try
                {
                    hero.RegainControl();
                }
                catch
                {
                }
            }
        }

        private void CompleteRoundDeathRespawn()
        {
            _roundDeathRespawnCompleted = true;
            _roundDeathPlayerRespawned = true;

            HeroController hero = HeroController.instance;
            if (hero == null)
            {
                _roundDeathControlSuppressedHero = null;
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

            if (_localHeroSnapshot != null &&
                _localHeroSnapshot.Hero == hero)
            {
                _localHeroSnapshot.Suppress(true, false);
            }
            else
            {
                CaptureAndSuppressLocalHero(true, false);
            }
        }

        private void MaintainRoundDeathTarget()
        {
            if (!_roundDeathSpectator || !_spectating ||
                _roundDeathManualFreeCamera ||
                !SpectatorClientAddon.IsRoundActive() ||
                Time.unscaledTime < _nextRoundDeathTargetRefreshAt)
            {
                return;
            }

            _nextRoundDeathTargetRefreshAt = Time.unscaledTime + 0.15f;

            if (_followingTarget && _hasTarget)
            {
                if (GetTargetPlayer() != null &&
                    !SpectatorClientAddon.IsRoundPlayerDead(_targetPlayerId))
                {
                    return;
                }

                LeaveFollow();
            }

            TrySelectRoundDeathTarget();
        }

        internal bool CanEnterRoundDeathSpectating()
        {
            return _api != null &&
                   _api.ClientManager != null &&
                   HasMultipleRoundSurvivors(GetEligiblePlayers(true));
        }

        private void TrySelectRoundDeathTarget()
        {
            if (!_roundDeathSpectator || !_spectating ||
                _roundDeathManualFreeCamera || _followingTarget)
            {
                return;
            }

            if (_roundDeathPreferredTargetId == ushort.MaxValue)
            {
                ushort latestAttacker;
                if (SpectatorClientAddon.TryGetLastAttackerForSpectator(out latestAttacker))
                {
                    _roundDeathPreferredTargetId = latestAttacker;
                }
                else if (Time.unscaledTime - _roundDeathStartedAt < 0.5f)
                {
                    return;
                }
            }

            List<IClientPlayer> livingPlayers = GetEligiblePlayers();
            if (!HasMultipleRoundSurvivors(livingPlayers))
            {
                return;
            }

            IClientPlayer target = null;
            if (_roundDeathPreferredTargetId != ushort.MaxValue)
            {
                for (int i = 0; i < livingPlayers.Count; i++)
                {
                    if (livingPlayers[i].Id == _roundDeathPreferredTargetId)
                    {
                        target = livingPlayers[i];
                        break;
                    }
                }

                if (target == null &&
                    Time.unscaledTime - _roundDeathStartedAt < 0.75f)
                {
                    return;
                }
            }

            if (target == null)
            {
                target = FindNearestPlayer(livingPlayers);
            }

            if (target == null)
            {
                return;
            }

            SetTarget(target);
            _followingTarget = true;
            RefreshCameraOverrideMode();
        }

        private static bool HasMultipleRoundSurvivors(
            List<IClientPlayer> players)
        {
            if (players == null || players.Count < 2)
            {
                return false;
            }

            var team = players[0].Team;
            if (team == Hkmp.Game.Team.None) return true;
            for (int i = 1; i < players.Count; i++)
            {
                if (players[i].Team != team) return true;
            }
            return false;
        }

    }
}
