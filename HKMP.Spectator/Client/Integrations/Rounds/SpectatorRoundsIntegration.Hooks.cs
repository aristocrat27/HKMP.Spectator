using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Hkmp.Api.Command;
using Hkmp.Api.Command.Server;
using Hkmp.Api.Server;
using HKMP.Spectator.Shared;

namespace HKMP.Spectator.Server
{
    internal static partial class SpectatorRoundsIntegration
    {
        private static void OnSetNetwork<TOrig, TSelf, TNetwork>(
            TOrig orig,
            TSelf self,
            TNetwork network)
            where TOrig : class
        {
            InvokeOriginal(orig, self, network);
            _roundManager = self;
            ApplyExternalSpectatorsToManager(self);
        }

        private static void OnPlayerConnect<TOrig, TSelf, TPlayer>(
            TOrig orig,
            TSelf self,
            TPlayer player)
            where TOrig : class
        {
            _roundManager = self;
            InvokeOriginal(orig, self, player);
            ApplyExternalSpectatorsToManager(self);
        }

        private static bool OnMarkReady<TOrig, TSelf>(
            TOrig orig,
            TSelf self,
            ushort playerId)
            where TOrig : class
        {
            _roundManager = self;
            ApplyExternalSpectatorsToManager(self);
            if (IsSpectator(playerId))
            {
                RemoveReadyVote(self, playerId);
                return false;
            }

            object result = InvokeOriginal(orig, self, playerId);
            return result is bool && (bool)result;
        }

        private delegate bool ToggleReadyOriginal<TSelf>(TSelf self, ushort playerId, out string message);

        private static bool OnToggleReady<TSelf>(
            ToggleReadyOriginal<TSelf> orig,
            TSelf self,
            ushort playerId,
            out string message)
        {
            _roundManager = self;
            ushort[] spectators;
            lock (Sync) spectators = SpectatorModes.Keys.ToArray();
            foreach (ushort id in spectators)
                RemoveReadyVote(self, id);

            if (Array.IndexOf(spectators, playerId) >= 0)
            {
                message = "Spectators cannot change ready status.";
                return false;
            }

            return orig(self, playerId, out message);
        }

        private static bool RemoveReadyVote(object manager, ushort playerId)
        {
            bool removed = GetHashSet(manager, "_readyPlayers")?.Remove(playerId) == true;
            var order = GetInstanceField(manager, "_readyOrder") as List<ushort>;
            return (order?.RemoveAll(id => id == playerId) > 0) || removed;
        }

        private static void RefreshReadiness(object manager, ushort playerId, SpectatorMode mode, bool eligibilityChanged)
        {
            if (!TryEnterPlayerContext(manager, playerId, out var context)) return;
            using (context)
            {
                bool removed = mode != SpectatorMode.None && RemoveReadyVote(manager, playerId);
                if (!removed && !eligibilityChanged) return;
                if (mode == SpectatorMode.Free && !IsRoundInProgress(manager))
                    InvokeInstanceMethod(manager, "CheckAutoStart");
                InvokeInstanceMethod(GetInstanceField(manager, "_network"), "BroadcastRoundSettingsState", string.Empty);
            }
        }

        private static void OnReadyCommandExecute<TOrig, TSelf>(
            TOrig orig,
            TSelf self,
            ICommandSender sender,
            string[] arguments)
            where TOrig : class
        {
            object manager = GetInstanceField(self, "_roundManager") ?? _roundManager;
            if (manager != null &&
                string.Equals(
                    manager.GetType().FullName,
                    "HKMP.Rounds.Server.RoundManager",
                    StringComparison.Ordinal))
            {
                _roundManager = manager;
            }

            IPlayerCommandSender playerSender = sender as IPlayerCommandSender;
            if (playerSender != null && IsSpectator(playerSender.Id))
            {
                sender.SendMessage("Spectators cannot use /rd.");
                return;
            }

            InvokeOriginal(orig, self, sender, arguments);
        }

        private static bool OnStartRoundWithParticipants<TOrig, TSelf>(
            TOrig orig,
            TSelf self,
            IReadOnlyCollection<ushort> participantIds)
            where TOrig : class
        {
            _roundManager = self;
            if (participantIds == null)
            {
                object nullResult = InvokeOriginal(orig, self, participantIds);
                return nullResult is bool && (bool)nullResult;
            }

            HashSet<ushort> externalSpectators = GetExternalSpectatorIds();
            if (externalSpectators.Count == 0)
            {
                object unchangedResult = InvokeOriginal(orig, self, participantIds);
                return unchangedResult is bool && (bool)unchangedResult;
            }

            ApplyExternalSpectatorsToManager(self);
            List<ushort> eligibleParticipants = participantIds
                .Where(playerId => !externalSpectators.Contains(playerId))
                .ToList();
            if (eligibleParticipants.Count < 2)
            {
                return false;
            }

            object result = InvokeOriginal(orig, self, eligibleParticipants);
            return result is bool && (bool)result;
        }

        private static int OnGetEffectiveReadyRequiredCount<TOrig, TSelf>(
            TOrig orig,
            TSelf self)
            where TOrig : class
        {
            object result = InvokeOriginal(orig, self);
            if (!(result is int))
            {
                return 0;
            }

            int requiredCount = (int)result;
            object settings = GetInstanceField(self, "_settings");
            object configuredCount = GetInstanceField(settings, "ReadyRequiredCount");
            if (!(configuredCount is int) || (int)configuredCount != 0)
            {
                return requiredCount;
            }

            int externalCount = GetConnectedExternalSpectatorCountInCurrentContext(self);
            return Math.Max(0, requiredCount - externalCount);
        }

        private static int GetConnectedExternalSpectatorCountInCurrentContext(object manager)
        {
            IServerApi serverApi = GetInstanceField(manager, "_serverApi") as IServerApi;
            if (serverApi == null || serverApi.ServerManager == null ||
                serverApi.ServerManager.Players == null)
            {
                return 0;
            }

            HashSet<ushort> externalSpectators = GetExternalSpectatorIds();
            if (externalSpectators.Count == 0)
            {
                return 0;
            }

            bool independentRoundsPerRoom = ReadBooleanField(manager, "IndependentRoundsPerRoom");
            if (!independentRoundsPerRoom)
            {
                return serverApi.ServerManager.Players.Count(player =>
                    player != null && externalSpectators.Contains(player.Id));
            }

            string currentScene = GetInstanceField(manager, "CurrentContextSceneName") as string;
            if (string.IsNullOrWhiteSpace(currentScene))
            {
                return 0;
            }

            int count = 0;
            foreach (IServerPlayer player in serverApi.ServerManager.Players)
            {
                if (player == null || !externalSpectators.Contains(player.Id))
                {
                    continue;
                }

                IDisposable playerContext;
                if (!TryEnterPlayerContext(manager, player.Id, out playerContext))
                {
                    continue;
                }

                using (playerContext)
                {
                    string playerScene = GetInstanceField(manager, "CurrentContextSceneName") as string;
                    if (string.Equals(
                        currentScene,
                        playerScene,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        private static bool OnStartRound<TOrig, TSelf>(
            TOrig orig,
            TSelf self)
            where TOrig : class
        {
            _roundManager = self;

            HashSet<ushort> externalSpectators = GetExternalSpectatorIds();
            if (externalSpectators.Count > 0 &&
                GetEligibleConnectedPlayerCount(self, externalSpectators) < 2)
            {
                return false;
            }

            object result = InvokeOriginal(orig, self);
            bool started = result is bool && (bool)result;
            if (!started)
            {
                return false;
            }

            bool hasEnoughParticipants = ExcludeExternalSpectatorsFromRound(self);
            if (!hasEnoughParticipants)
            {
                ClearRoundStartParticipants();
                InvokeInstanceMethod(self, "AbortPreparation");
                return false;
            }

            CaptureRoundStartParticipants(self);
            return true;
        }

        private static void OnCheckAutoStart<TOrig, TSelf>(
            TOrig orig,
            TSelf self)
            where TOrig : class
        {
            _roundManager = self;
            ApplyExternalSpectatorsToManager(self);

            HashSet<ushort> externalSpectators = GetExternalSpectatorIds();
            if (externalSpectators.Count > 0)
            {
                int eligiblePlayerCount =
                    GetEligibleConnectedPlayerCount(self, externalSpectators);

                if (eligiblePlayerCount < 2)
                {
                    HashSet<ushort> readyPlayers =
                        GetHashSet(self, "_readyPlayers");

                    if (readyPlayers != null)
                    {
                        foreach (ushort playerId in externalSpectators)
                        {
                            readyPlayers.Remove(playerId);
                        }
                    }

                    return;
                }
            }

            HashSet<ushort> readySet = GetHashSet(self, "_readyPlayers");
            List<ushort> addedForAutoStart = new List<ushort>();

            if (readySet != null)
            {
                foreach (ushort playerId in externalSpectators)
                {
                    if (readySet.Add(playerId))
                    {
                        addedForAutoStart.Add(playerId);
                    }
                }
            }

            try
            {
                InvokeOriginal(orig, self);
            }
            finally
            {
                if (readySet != null)
                {
                    foreach (ushort playerId in addedForAutoStart)
                    {
                        readySet.Remove(playerId);
                    }
                }
            }
        }

        private static int GetEligibleConnectedPlayerCount(
            object manager,
            HashSet<ushort> externalSpectators)
        {
            IServerApi serverApi =
                GetInstanceField(manager, "_serverApi") as IServerApi;

            if (serverApi == null ||
                serverApi.ServerManager == null ||
                serverApi.ServerManager.Players == null ||
                externalSpectators == null)
            {
                return -1;
            }

            int count = 0;
            foreach (IServerPlayer player in serverApi.ServerManager.Players)
            {
                if (player != null &&
                    !externalSpectators.Contains(player.Id))
                {
                    count++;
                }
            }

            return count;
        }

        private static void OnSendPrepareRound<TOrig, TSelf>(
            TOrig orig,
            TSelf self,
            ushort playerId,
            uint roundId)
            where TOrig : class
        {
            if (IsExternalSpectator(playerId))
            {
                return;
            }

            InvokeOriginal(orig, self, playerId, roundId);
        }

        private static void ApplyExternalSpectatorsToManager(object manager)
        {
            if (manager == null)
            {
                return;
            }

            foreach (ushort playerId in GetExternalSpectatorIds())
            {
                string username = GetExternalUsername(playerId);
                ExcludePlayerFromRound(manager, playerId);
                HidePlayerStats(manager, playerId, username);
            }

            bool snapshotAvailable;
            bool legacyRoundLifecycle;
            lock (Sync)
            {
                snapshotAvailable = _roundStartSnapshotAvailable;
                legacyRoundLifecycle = _legacyRoundLifecycle;
            }

            if (legacyRoundLifecycle && !snapshotAvailable && IsRoundInProgress(manager))
            {
                CaptureRoundStartParticipants(manager);
            }
        }

        private static bool ExcludeExternalSpectatorsFromRound(object manager)
        {
            if (manager == null)
            {
                return true;
            }

            foreach (ushort playerId in GetExternalSpectatorIds())
            {
                string username = GetExternalUsername(playerId);
                RemoveRoundMembership(manager, playerId);
                HidePlayerStats(manager, playerId, username);
            }

            bool waiting = ReadBooleanField(manager, "_waitingForPreparation");
            int participantCount = GetCount(manager, "_participants");
            if (waiting && participantCount < 2)
            {
                return false;
            }

            return participantCount >= 2;
        }

        private static void ExcludePlayerFromRound(
            object manager,
            ushort playerId)
        {
            if (manager == null)
            {
                return;
            }

            if (TryInvokeContextAwarePlayerDisconnect(manager, playerId))
            {
                return;
            }

            IDisposable playerContext;
            if (!TryEnterPlayerContext(manager, playerId, out playerContext))
            {
                return;
            }

            using (playerContext)
            {
                RemoveRoundMembership(manager, playerId);

                if (ReadBooleanField(manager, "_waitingForPreparation"))
                {
                    if (GetCount(manager, "_participants") < 2)
                    {
                        InvokeInstanceMethod(manager, "AbortPreparation");
                    }
                    else
                    {
                        InvokeInstanceMethod(manager, "TryActivateRound");
                    }
                }
                else if (ReadBooleanField(manager, "_roundActive"))
                {
                    InvokeInstanceMethod(manager, "CheckRoundEnd");
                }
            }
        }

        private static bool TryInvokeContextAwarePlayerDisconnect(
            object manager,
            ushort playerId)
        {
            MethodInfo method = manager.GetType().GetMethod(
                "OnPlayerDisconnect",
                InstanceFlags,
                null,
                new[] { typeof(ushort), typeof(string) },
                null);
            if (method == null)
            {
                return false;
            }

            try
            {
                method.Invoke(manager, new object[] { playerId, null });
                return true;
            }
            catch (TargetInvocationException exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HKMP.Rounds.OnPlayerDisconnect failed: " +
                    (exception.InnerException ?? exception));
                return true;
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HKMP.Rounds.OnPlayerDisconnect failed: " + exception);
                return true;
            }
        }

        private static bool TryEnterPlayerContext(
            object manager,
            ushort playerId,
            out IDisposable context)
        {
            context = null;
            if (manager == null)
            {
                return true;
            }

            MethodInfo method = manager.GetType().GetMethod(
                "EnterPlayerContext",
                InstanceFlags,
                null,
                new[] { typeof(ushort) },
                null);
            if (method == null)
            {
                return true;
            }

            try
            {
                context = method.Invoke(manager, new object[] { playerId }) as IDisposable;
                return context != null;
            }
            catch (TargetInvocationException exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HKMP.Rounds.EnterPlayerContext failed: " +
                    (exception.InnerException ?? exception));
                return false;
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HKMP.Rounds.EnterPlayerContext failed: " + exception);
                return false;
            }
        }

        private static void RemoveRoundMembership(
            object manager,
            ushort playerId)
        {
            RemoveHashSetEntry(manager, "_participants", playerId);
            RemoveHashSetEntry(manager, "_alivePlayers", playerId);
            RemoveHashSetEntry(manager, "_preparedPlayers", playerId);
            RemoveReadyVote(manager, playerId);
            RemoveDictionaryEntry(manager, "_playerHealth", playerId);
            RemoveDictionaryEntry(manager, "_participantTeams", playerId);
        }
    }
}
