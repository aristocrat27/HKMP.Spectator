using System;
using System.Collections;
using System.Reflection;
using Modding;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorClientAddon
    {
        private void OnBeforePlayerDead()
        {
            if (_controller == null ||
                !IsRoundActive() ||
                _controller.IsExternalSpectator ||
                _controller.IsRoundDeathSpectator)
            {
                return;
            }

            uint roundId = GetCurrentRoundId();
            if (roundId == 0 || _pendingDeathSpectateRound == roundId)
            {
                return;
            }

            _controller.CaptureRoundDeathVisualBaseline();

            ushort targetPlayerId;
            if (!TryGetLastAttacker(out targetPlayerId))
            {
                targetPlayerId = ushort.MaxValue;
            }

            _pendingDeathSpectateRound = roundId;
            _controller.StartCoroutine(
                EnterRoundSpectatingAfterDeath(roundId, targetPlayerId));
        }

        public static bool TryInterceptRoundDeath()
        {
            SpectatorClientAddon instance = _instance;
            if (instance == null || instance._controller == null ||
                !IsRoundActive() || instance._controller.IsExternalSpectator ||
                !SpectatorRoundsBenchIntegration.CanCompleteSuppressedRoundDeath)
            {
                return false;
            }

            uint roundId = GetCurrentRoundId();
            if (roundId == 0)
            {
                return false;
            }

            if (instance._suppressedDeathRound == roundId)
            {
                return true;
            }

            instance._suppressedDeathRound = roundId;
            instance._suppressedDeathEntryAccepted = false;
            instance._suppressedDeathEntryResolved = false;
            instance._suppressedDeathRestored = false;
            if (DispatchBeforePlayerDeadHook())
            {
                return true;
            }

            instance.ClearSuppressedRoundDeathState();
            return false;
        }

        private static bool DispatchBeforePlayerDeadHook()
        {
            if (_beforePlayerDeadHookMethod == null)
            {
                _beforePlayerDeadHookMethod = typeof(ModHooks).GetMethod(
                    "OnBeforePlayerDead",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null);
            }

            if (_beforePlayerDeadHookMethod == null)
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Could not locate ModHooks.OnBeforePlayerDead; the round death will not be suppressed.");
                return false;
            }

            try
            {
                _beforePlayerDeadHookMethod.Invoke(null, null);
                return true;
            }
            catch (Exception exception)
            {
                TargetInvocationException invocationException = exception as TargetInvocationException;
                Exception cause = invocationException != null && invocationException.InnerException != null
                    ? invocationException.InnerException
                    : exception;
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not dispatch the round death hook: " + cause.Message);
                return false;
            }
        }

        public static bool IsSuppressedRoundDeathResolved
        {
            get
            {
                return _instance != null &&
                       _instance._suppressedDeathRound != 0 &&
                       _instance._suppressedDeathEntryResolved;
            }
        }

        public static bool WasSuppressedRoundDeathAccepted
        {
            get
            {
                return _instance != null &&
                       _instance._suppressedDeathRound != 0 &&
                       _instance._suppressedDeathEntryAccepted;
            }
        }

        public static bool HasSuppressedRoundDeath
        {
            get
            {
                return _instance != null &&
                       _instance._suppressedDeathRound != 0 &&
                       _instance._suppressedDeathRestored;
            }
        }

        public static bool IsSuppressedRoundDeathPending
        {
            get
            {
                return _instance != null &&
                       _instance._suppressedDeathRound != 0 &&
                       !_instance._suppressedDeathEntryResolved;
            }
        }

        public static void MarkSuppressedRoundDeathRestored()
        {
            if (_instance != null && _instance._suppressedDeathRound != 0)
            {
                _instance._suppressedDeathRestored = true;
            }
        }

        public static void ClearSuppressedRoundDeath()
        {
            if (_instance != null)
            {
                _instance.ClearSuppressedRoundDeathState();
            }
        }

        public static void RejectSuppressedRoundDeath()
        {
            SpectatorClientAddon instance = _instance;
            if (instance == null)
            {
                return;
            }

            uint roundId = instance._suppressedDeathRound;
            instance.ClearSuppressedRoundDeathState();
            instance._pendingDeathSpectateRound = roundId;
        }

        private void ClearSuppressedRoundDeathState()
        {
            _suppressedDeathRound = 0;
            _suppressedDeathEntryAccepted = false;
            _suppressedDeathEntryResolved = false;
            _suppressedDeathRestored = false;
            _pendingDeathSpectateRound = 0;
        }

        private IEnumerator EnterRoundSpectatingAfterDeath(
            uint roundId,
            ushort targetPlayerId)
        {
            float startedAt = Time.unscaledTime;
            float nextAttackerLookupAt = startedAt;
            float nextEligibilityCheckAt = startedAt;
            float nextEntryAttemptAt = startedAt;
            float nextRequestAt = startedAt;
            float deadline = startedAt + 5f;
            uint requestId = 0;
            bool enteredSpectating = false;
            bool currentRequestResponded = false;
            yield return null;
            yield return new WaitForSecondsRealtime(0.12f);

            while (Time.unscaledTime < deadline)
            {
                float now = Time.unscaledTime;
                if (!IsRoundActive() || GetCurrentRoundId() != roundId ||
                    _controller == null || _controller.IsExternalSpectator)
                {
                    break;
                }

                if (now >= nextEligibilityCheckAt)
                {
                    if (!_controller.CanEnterRoundDeathSpectating())
                    {
                        break;
                    }

                    nextEligibilityCheckAt = now + 0.25f;
                }

                if (targetPlayerId == ushort.MaxValue || now >= nextAttackerLookupAt)
                {
                    ushort latestAttacker;
                    if (TryGetLastAttacker(out latestAttacker))
                    {
                        targetPlayerId = latestAttacker;
                    }

                    nextAttackerLookupAt = now + 0.25f;
                }

                if (!enteredSpectating)
                {
                    if (now < nextEntryAttemptAt)
                    {
                        yield return null;
                        continue;
                    }

                    enteredSpectating = _controller.EnterRoundSpectating(targetPlayerId);
                    nextEntryAttemptAt = now + 0.25f;
                    if (!enteredSpectating)
                    {
                        yield return null;
                        continue;
                    }

                    requestId = _controller.LatestStateRequestId;
                    nextRequestAt = now + 0.75f;
                }

                bool accepted;
                if (_controller.TryGetStateResponse(requestId, out accepted))
                {
                    currentRequestResponded = true;
                    if (accepted)
                    {
                        if (_suppressedDeathRound == roundId)
                        {
                            _suppressedDeathEntryAccepted = true;
                            _suppressedDeathEntryResolved = true;
                        }

                        break;
                    }

                    nextRequestAt = now + 0.75f;
                    requestId = 0;
                }

                if (now >= nextRequestAt)
                {
                    requestId = _controller.RetrySpectatorStateRequest();
                    currentRequestResponded = false;
                    nextRequestAt = now + 0.75f;
                }

                yield return null;
            }

            if (_pendingDeathSpectateRound == roundId)
            {
                _pendingDeathSpectateRound = 0;
            }

            if (_suppressedDeathRound == roundId && !_suppressedDeathEntryResolved)
            {
                bool localEntryStillActive = enteredSpectating &&
                                             _controller != null &&
                                             _controller.IsRoundDeathSpectator &&
                                             IsRoundActive() &&
                                             GetCurrentRoundId() == roundId;
                if (!currentRequestResponded && localEntryStillActive)
                {
                    _suppressedDeathEntryAccepted = true;
                    Modding.Logger.LogWarn(
                        "[HKMP.Spectator] No server confirmation was received for round-death spectating; " +
                        "keeping the locally active spectator session instead of restarting native death.");
                }

                _suppressedDeathEntryResolved = true;
            }
        }

        private static void EnsureRoundApiCached()
        {
            if (_roundManagerType != null &&
                _isRoundActive != null &&
                _getCurrentRoundId != null &&
                _isPlayerDead != null &&
                _tryGetLastAttacker != null)
            {
                return;
            }

            if (Time.unscaledTime < _nextRoundApiResolveAt)
            {
                return;
            }

            _nextRoundApiResolveAt = Time.unscaledTime + 1f;

            try
            {
                Type managerType = Type.GetType(
                    "HKMP.Rounds.Client.RoundClientManager, HKMP.Rounds",
                    false);
                if (managerType != null)
                {
                    if (_roundManagerType != managerType)
                    {
                        _roundManagerType = managerType;
                        _isRoundActive = null;
                        _lastKnownRoundActive = false;
                        _hasLastKnownRoundActive = false;
                        _getCurrentRoundId = null;
                        _isPlayerDead = null;
                    }

                    if (_isRoundActive == null)
                    {
                        const BindingFlags roundFlags =
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                        PropertyInfo property = managerType.GetProperty(
                            "IsRoundActive",
                            roundFlags);
                        MethodInfo getter = property != null &&
                                           property.PropertyType == typeof(bool)
                            ? property.GetGetMethod(true)
                            : null;
                        if (getter != null && getter.IsStatic)
                        {
                            _isRoundActive = (Func<bool>)Delegate.CreateDelegate(
                                typeof(Func<bool>),
                                getter);
                        }
                        else
                        {
                            MethodInfo method = managerType.GetMethod(
                                "IsRoundActive",
                                roundFlags,
                                null,
                                Type.EmptyTypes,
                                null);
                            if (method != null && method.ReturnType == typeof(bool))
                            {
                                _isRoundActive = (Func<bool>)Delegate.CreateDelegate(
                                    typeof(Func<bool>),
                                    method);
                            }
                            else
                            {
                                FieldInfo field = managerType.GetField("_roundActive", roundFlags) ??
                                                  managerType.GetField("RoundActive", roundFlags) ??
                                                  managerType.GetField("IsRoundActive", roundFlags);
                                if (field != null && field.FieldType == typeof(bool) && field.IsStatic)
                                {
                                    _isRoundActive = () => (bool)field.GetValue(null);
                                }
                            }
                        }
                    }

                    if (_getCurrentRoundId == null)
                    {
                        PropertyInfo property = managerType.GetProperty(
                            "CurrentRoundId",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                        MethodInfo getter = property != null &&
                                           property.PropertyType == typeof(uint)
                            ? property.GetGetMethod(true)
                            : null;
                        if (getter != null && getter.IsStatic)
                        {
                            _getCurrentRoundId = (Func<uint>)Delegate.CreateDelegate(
                                typeof(Func<uint>),
                                getter);
                        }
                    }

                    if (_isPlayerDead == null)
                    {
                        MethodInfo method = managerType.GetMethod(
                            "IsPlayerDead",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                            null,
                            new[] { typeof(ushort) },
                            null);
                        if (method != null && method.ReturnType == typeof(bool))
                        {
                            _isPlayerDead = (Func<ushort, bool>)Delegate.CreateDelegate(
                                typeof(Func<ushort, bool>),
                                method);
                        }
                    }
                }

                if (_tryGetLastAttacker == null)
                {
                    Type trackerType = Type.GetType(
                        "HKMP.Rounds.Client.Combat.LastAttackerTracker, HKMP.Rounds",
                        false);
                    if (trackerType != null)
                    {
                        MethodInfo method = trackerType.GetMethod(
                            "TryGetLastAttacker",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                            null,
                            new[] { typeof(ushort).MakeByRefType() },
                            null);
                        if (method != null && method.ReturnType == typeof(bool))
                        {
                            _tryGetLastAttacker =
                                (TryGetLastAttackerDelegate)Delegate.CreateDelegate(
                                    typeof(TryGetLastAttackerDelegate),
                                    method);
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Could not cache HKMP.Rounds integration: " +
                    exception.Message);
            }
        }

        public static bool TryGetRoundActive(out bool isActive)
        {
            EnsureRoundApiCached();
            try
            {
                if (_isRoundActive != null)
                {
                    isActive = _isRoundActive();
                    _lastKnownRoundActive = isActive;
                    _hasLastKnownRoundActive = true;
                    return true;
                }
            }
            catch (Exception exception)
            {
                if (Time.unscaledTime >= _nextRoundStateWarningAt)
                {
                    _nextRoundStateWarningAt = Time.unscaledTime + 5f;
                    Modding.Logger.LogWarn(
                        "[HKMP.Spectator] Could not read HKMP.Rounds round state: " +
                        exception.Message);
                }
            }

            isActive = _hasLastKnownRoundActive && _lastKnownRoundActive;
            return false;
        }

        public static bool IsRoundActive()
        {
            bool isActive;
            if (TryGetRoundActive(out isActive))
            {
                return isActive;
            }

            return _hasLastKnownRoundActive && _lastKnownRoundActive;
        }

        public static bool IsRoundKnownInactive()
        {
            bool isActive;
            bool stateAvailable = TryGetRoundActive(out isActive);
            return (stateAvailable || _hasLastKnownRoundActive) && !isActive;
        }

        private static uint GetCurrentRoundId()
        {
            EnsureRoundApiCached();
            try
            {
                return _getCurrentRoundId != null ? _getCurrentRoundId() : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static bool TryGetLastAttacker(out ushort playerId)
        {
            playerId = ushort.MaxValue;
            EnsureRoundApiCached();
            try
            {
                return _tryGetLastAttacker != null &&
                       _tryGetLastAttacker(out playerId);
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not read the last attacker from HKMP.Rounds: " +
                    exception.Message);
                playerId = ushort.MaxValue;
                return false;
            }
        }

        public static bool IsRoundPlayerDead(ushort playerId)
        {
            EnsureRoundApiCached();
            try
            {
                return _isPlayerDead != null && _isPlayerDead(playerId);
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryGetLastAttackerForSpectator(out ushort playerId)
        {
            return TryGetLastAttacker(out playerId);
        }

        public static void EnterRoundSpectating(ushort targetPlayerId)
        {
            if (_instance != null && _instance._controller != null)
            {
                _instance._controller.EnterRoundSpectating(targetPlayerId);
            }
        }

        public static void OnRoundEnded()
        {
            if (_instance != null)
            {
                _instance._pendingDeathSpectateRound = 0;
                if (_instance._controller != null)
                {
                    _instance._controller.OnRoundEnded();
                }
            }
        }
    }
}
