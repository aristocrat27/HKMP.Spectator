using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Hkmp.Api.Command;
using Hkmp.Api.Command.Server;
using Hkmp.Api.Server;
using HKMP.Spectator.Networking;
using MonoMod.RuntimeDetour;

namespace HKMP.Spectator.Server
{
    internal static class SpectatorRoundsIntegration
    {
        private const BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private const BindingFlags StaticFlags =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly object Sync = new object();
        private static readonly HashSet<ushort> ExternalSpectatorIds =
            new HashSet<ushort>();

        private static readonly HashSet<ushort> RoundStartParticipantIds =
            new HashSet<ushort>();

        private static readonly Dictionary<ushort, string> ExternalUsernames =
            new Dictionary<ushort, string>();

        private static readonly Dictionary<string, object> HiddenPlayerStats =
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        private static readonly List<Hook> Hooks = new List<Hook>();
        private static readonly HashSet<string> InstalledHookKeys =
            new HashSet<string>(StringComparer.Ordinal);

        private static bool _initializationStarted;
        private static bool _hooksInstalled;
        private static bool _roundStartSnapshotAvailable;
        private static object _roundManager;

        public static void Initialize()
        {
            lock (Sync)
            {
                if (_initializationStarted)
                {
                    return;
                }

                _initializationStarted = true;
            }

            if (!TryInstallHooks())
            {
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            }
        }

        public static bool IsExternalSpectator(ushort playerId)
        {
            lock (Sync)
            {
                return ExternalSpectatorIds.Contains(playerId);
            }
        }

        public static bool CanChangeSpectatorMode(
            ushort playerId,
            SpectatorMode currentMode,
            SpectatorMode requestedMode)
        {
            object manager = _roundManager;

            if (requestedMode == SpectatorMode.Free &&
                currentMode == SpectatorMode.None)
            {
                HashSet<ushort> readyPlayers =
                    GetHashSet(manager, "_readyPlayers");

                if (readyPlayers != null &&
                    readyPlayers.Contains(playerId))
                {
                    return false;
                }
            }

            bool roundActive = ReadBooleanField(manager, "_roundActive");
            bool waitingForPreparation = ReadBooleanField(manager, "_waitingForPreparation");

            if (!roundActive && !waitingForPreparation)
            {
                return true;
            }

            bool snapshotAvailable;
            bool wasParticipantAtRoundStart;
            lock (Sync)
            {
                snapshotAvailable = _roundStartSnapshotAvailable;
                wasParticipantAtRoundStart = RoundStartParticipantIds.Contains(playerId);
            }

            bool isExternal = IsExternalSpectator(playerId) ||
                              currentMode == SpectatorMode.Free;

            if (waitingForPreparation)
            {
                if (requestedMode == SpectatorMode.Free &&
                    currentMode != SpectatorMode.Free)
                {
                    HashSet<ushort> participants =
                        GetHashSet(manager, "_participants");
                    bool isRoundParticipant =
                        participants != null && participants.Contains(playerId);

                    lock (Sync)
                    {
                        isRoundParticipant = isRoundParticipant ||
                                             RoundStartParticipantIds.Contains(playerId);
                    }

                    if (isRoundParticipant)
                    {
                        return false;
                    }

                    return true;
                }

                if (isExternal)
                {
                    return requestedMode == SpectatorMode.Free;
                }

                return currentMode == requestedMode;
            }

            if (roundActive &&
                requestedMode == SpectatorMode.Round &&
                currentMode != SpectatorMode.Round)
            {
                HashSet<ushort> participants = GetHashSet(manager, "_participants");
                HashSet<ushort> alivePlayers = GetHashSet(manager, "_alivePlayers");
                if (participants == null ||
                    alivePlayers == null ||
                    !participants.Contains(playerId) ||
                    alivePlayers.Contains(playerId))
                {
                    return false;
                }
            }

            if (roundActive &&
                currentMode == SpectatorMode.Round &&
                requestedMode == SpectatorMode.None)
            {
                HashSet<ushort> participants = GetHashSet(manager, "_participants");
                HashSet<ushort> alivePlayers = GetHashSet(manager, "_alivePlayers");
                return participants != null &&
                       alivePlayers != null &&
                       participants.Contains(playerId) &&
                       !alivePlayers.Contains(playerId);
            }

            if (!snapshotAvailable)
            {
                if (roundActive && requestedMode == SpectatorMode.Free &&
                    currentMode != SpectatorMode.Free)
                {
                    return false;
                }

                if (roundActive && isExternal)
                {
                    return requestedMode == SpectatorMode.Free;
                }

                return currentMode == requestedMode ||
                       (roundActive && currentMode == SpectatorMode.None &&
                        requestedMode == SpectatorMode.Round);
            }

            if (roundActive)
            {
                if (isExternal)
                {
                    return requestedMode == SpectatorMode.Free;
                }

                if (wasParticipantAtRoundStart)
                {
                    if (requestedMode == SpectatorMode.Free)
                    {
                        return false;
                    }

                    if (currentMode == SpectatorMode.Round)
                    {
                        return requestedMode == SpectatorMode.Round;
                    }

                    return currentMode == SpectatorMode.None &&
                           (requestedMode == SpectatorMode.None ||
                            requestedMode == SpectatorMode.Round);
                }

                return currentMode == requestedMode;
            }

            if (isExternal)
            {
                return requestedMode == SpectatorMode.Free;
            }

            if (requestedMode == SpectatorMode.Free &&
                currentMode == SpectatorMode.None)
            {
                return true;
            }

            return currentMode == requestedMode;
        }

        private static bool IsRoundInProgress(object manager)
        {
            return ReadBooleanField(manager, "_roundActive") ||
                   ReadBooleanField(manager, "_waitingForPreparation");
        }

        private static void CaptureRoundStartParticipants(object manager)
        {
            HashSet<ushort> participants = GetHashSet(manager, "_participants");
            if (participants == null)
            {
                lock (Sync)
                {
                    RoundStartParticipantIds.Clear();
                    _roundStartSnapshotAvailable = false;
                }

                return;
            }

            lock (Sync)
            {
                RoundStartParticipantIds.Clear();
                foreach (ushort playerId in participants)
                {
                    RoundStartParticipantIds.Add(playerId);
                }

                _roundStartSnapshotAvailable = true;
            }
        }

        private static void ClearRoundStartParticipants()
        {
            lock (Sync)
            {
                RoundStartParticipantIds.Clear();
                _roundStartSnapshotAvailable = false;
            }
        }

        public static void SetExternalSpectatorState(
            ushort playerId,
            bool enabled,
            string username)
        {
            TryInstallHooks();

            lock (Sync)
            {
                if (enabled)
                {
                    ExternalSpectatorIds.Add(playerId);
                    if (!string.IsNullOrWhiteSpace(username))
                    {
                        ExternalUsernames[playerId] = username.Trim();
                    }
                }
                else
                {
                    ExternalSpectatorIds.Remove(playerId);
                    ExternalUsernames.Remove(playerId);
                }
            }

            object manager = _roundManager;
            if (manager != null)
            {
                if (enabled)
                {
                    ExcludePlayerFromRound(manager, playerId);
                    HidePlayerStats(manager, playerId, username);
                }
                else
                {
                    RestorePlayerStats(manager, playerId, username);
                }
            }
        }

        public static void OnPlayerDisconnected(
            ushort playerId,
            string username)
        {
            SetExternalSpectatorState(playerId, false, username);
        }

        private static void OnAssemblyLoad(
            object sender,
            AssemblyLoadEventArgs args)
        {
            if (args == null || args.LoadedAssembly == null ||
                !string.Equals(
                    args.LoadedAssembly.GetName().Name,
                    "HKMP.Rounds",
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (TryInstallHooks(args.LoadedAssembly))
            {
                AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
            }
        }

        private static bool TryInstallHooks(Assembly roundsAssembly = null)
        {
            lock (Sync)
            {
                if (_hooksInstalled)
                {
                    return true;
                }
            }

            if (roundsAssembly == null)
            {
                roundsAssembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(assembly => string.Equals(
                        assembly.GetName().Name,
                        "HKMP.Rounds",
                        StringComparison.OrdinalIgnoreCase));
            }

            if (roundsAssembly == null)
            {
                return false;
            }

            Type roundManagerType = roundsAssembly.GetType(
                "HKMP.Rounds.Server.RoundManager",
                false);
            Type roundServerNetManagerType = roundsAssembly.GetType(
                "HKMP.Rounds.Server.RoundServerNetManager",
                false);
            Type readyCommandType = roundsAssembly.GetType(
                "HKMP.Rounds.Server.Commands.ReadyCommand",
                false);

            if (roundManagerType == null || roundServerNetManagerType == null)
            {
                return false;
            }

            int installed = 0;
            bool setNetworkInstalled = InstallHook(
                roundManagerType,
                "SetNetwork",
                new[] { roundServerNetManagerType },
                nameof(OnSetNetwork),
                true);
            if (setNetworkInstalled) installed++;

            bool playerConnectInstalled = InstallHook(
                roundManagerType,
                "OnPlayerConnect",
                new[] { typeof(IServerPlayer) },
                nameof(OnPlayerConnect),
                true);
            if (playerConnectInstalled) installed++;

            bool markReadyInstalled = InstallHook(
                roundManagerType,
                "MarkReady",
                new[] { typeof(ushort) },
                nameof(OnMarkReady),
                false);
            if (markReadyInstalled) installed++;

            bool readyCommandInstalled = false;
            if (readyCommandType != null)
            {
                readyCommandInstalled = InstallHook(
                    readyCommandType,
                    "Execute",
                    new[] { typeof(ICommandSender), typeof(string[]) },
                    nameof(OnReadyCommandExecute),
                    false);
                if (readyCommandInstalled) installed++;
            }
            else
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HKMP.Rounds ReadyCommand type was not found; spectator /rd command suppression is unavailable.");
            }

            bool startRoundInstalled = InstallHook(
                roundManagerType,
                "StartRound",
                Type.EmptyTypes,
                nameof(OnStartRound),
                false);
            if (startRoundInstalled) installed++;

            bool autoStartInstalled = InstallHook(
                roundManagerType,
                "CheckAutoStart",
                Type.EmptyTypes,
                nameof(OnCheckAutoStart),
                false);
            if (autoStartInstalled) installed++;

            bool prepareInstalled = InstallHook(
                roundServerNetManagerType,
                "SendPrepareRound",
                new[] { typeof(ushort), typeof(uint) },
                nameof(OnSendPrepareRound),
                false);
            if (prepareInstalled) installed++;

            bool allRequiredHooksInstalled = setNetworkInstalled &&
                                            playerConnectInstalled &&
                                            markReadyInstalled &&
                                            readyCommandInstalled &&
                                            startRoundInstalled &&
                                            autoStartInstalled &&
                                            prepareInstalled;
            lock (Sync)
            {
                _hooksInstalled = allRequiredHooksInstalled;
            }

            if (!allRequiredHooksInstalled)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HKMP.Rounds integration is partial (" + installed + "/7 hooks). Spectator state changes will retry hook installation; MarkReady remains guarded whenever its hook is available.");
            }
            else
            {
                Modding.Logger.Log(
                    "[HKMP.Spectator] HKMP.Rounds integration installed (" + installed + " hooks).");
            }

            object manager = _roundManager;
            if (manager != null)
            {
                ApplyExternalSpectatorsToManager(manager);
            }

            return allRequiredHooksInstalled;
        }

        private static bool InstallHook(
            Type hostType,
            string methodName,
            Type[] parameterTypes,
            string callbackName,
            bool makeParametersGeneric)
        {
            string hookKey = GetHookKey(hostType, methodName, parameterTypes);
            lock (Sync)
            {
                if (InstalledHookKeys.Contains(hookKey))
                {
                    return true;
                }
            }

            MethodInfo target = hostType.GetMethod(
                methodName,
                InstanceFlags,
                null,
                parameterTypes,
                null);

            if (target == null)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HKMP.Rounds method not found: " +
                    hostType.FullName + "." + methodName);
                return false;
            }

            try
            {
                Type[] originalSignature =
                    new[] { hostType }
                        .Concat(parameterTypes)
                        .Concat(new[] { target.ReturnType })
                        .ToArray();

                Type originalDelegateType =
                    Expression.GetDelegateType(originalSignature);

                Type[] hookSignature =
                    new[] { originalDelegateType, hostType }
                        .Concat(parameterTypes)
                        .Concat(new[] { target.ReturnType })
                        .ToArray();

                Type hookDelegateType = Expression.GetDelegateType(hookSignature);

                MethodInfo callback = typeof(SpectatorRoundsIntegration).GetMethod(
                    callbackName,
                    StaticFlags);

                if (callback == null)
                {
                    throw new MissingMethodException(
                        typeof(SpectatorRoundsIntegration).FullName,
                        callbackName);
                }

                if (callback.IsGenericMethodDefinition)
                {
                    List<Type> genericArguments = new List<Type>
                    {
                        originalDelegateType,
                        hostType
                    };

                    if (makeParametersGeneric)
                    {
                        genericArguments.AddRange(parameterTypes);
                    }

                    callback = callback.MakeGenericMethod(genericArguments.ToArray());
                }

                Delegate hookDelegate = Delegate.CreateDelegate(
                    hookDelegateType,
                    callback);

                Hook hook = new Hook(target, hookDelegate);
                lock (Sync)
                {
                    Hooks.Add(hook);
                    InstalledHookKeys.Add(hookKey);
                }

                return true;
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not hook HKMP.Rounds method " +
                    hostType.FullName + "." + methodName + ": " + exception);
                return false;
            }
        }

        private static string GetHookKey(
            Type hostType,
            string methodName,
            Type[] parameterTypes)
        {
            return hostType.AssemblyQualifiedName + "|" +
                   methodName + "|" +
                   string.Join(
                       ";",
                       parameterTypes.Select(type => type.AssemblyQualifiedName));
        }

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
            if (IsExternalSpectator(playerId))
            {
                RemoveRoundMembership(self, playerId);
                HidePlayerStats(self, playerId, GetExternalUsername(playerId));
                return false;
            }

            object result = InvokeOriginal(orig, self, playerId);
            return result is bool && (bool)result;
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
                ApplyExternalSpectatorsToManager(manager);
            }
            else
            {
                manager = _roundManager;
            }

            IPlayerCommandSender playerSender = sender as IPlayerCommandSender;
            if (playerSender != null && IsExternalSpectator(playerSender.Id))
            {
                if (manager != null)
                {
                    ExcludePlayerFromRound(manager, playerSender.Id);
                    HidePlayerStats(
                        manager,
                        playerSender.Id,
                        GetExternalUsername(playerSender.Id));
                }

                sender.SendMessage(
                    "Spectators are not round participants and cannot use /rd.");
                return;
            }

            InvokeOriginal(orig, self, sender, arguments);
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
            lock (Sync)
            {
                snapshotAvailable = _roundStartSnapshotAvailable;
            }

            if (!snapshotAvailable && IsRoundInProgress(manager))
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

        private static void RemoveRoundMembership(
            object manager,
            ushort playerId)
        {
            RemoveHashSetEntry(manager, "_participants", playerId);
            RemoveHashSetEntry(manager, "_alivePlayers", playerId);
            RemoveHashSetEntry(manager, "_preparedPlayers", playerId);
            RemoveHashSetEntry(manager, "_readyPlayers", playerId);
            RemoveDictionaryEntry(manager, "_playerHealth", playerId);
            RemoveDictionaryEntry(manager, "_participantTeams", playerId);
        }

        private static void HidePlayerStats(
            object manager,
            ushort playerId,
            string username)
        {
            string resolvedUsername = ResolveUsername(manager, playerId, username);
            if (string.IsNullOrWhiteSpace(resolvedUsername))
            {
                return;
            }

            IDictionary players = GetPlayerStatsDictionary(manager);
            if (players == null || !players.Contains(resolvedUsername))
            {
                return;
            }

            lock (Sync)
            {
                if (!HiddenPlayerStats.ContainsKey(resolvedUsername))
                {
                    HiddenPlayerStats[resolvedUsername] = players[resolvedUsername];
                }
            }

            players.Remove(resolvedUsername);
        }

        private static void RestorePlayerStats(
            object manager,
            ushort playerId,
            string username)
        {
            string resolvedUsername = ResolveUsername(manager, playerId, username);
            if (string.IsNullOrWhiteSpace(resolvedUsername))
            {
                return;
            }

            IDictionary players = GetPlayerStatsDictionary(manager);
            if (players == null)
            {
                return;
            }

            object hiddenStats = null;
            bool hadHiddenStats;
            lock (Sync)
            {
                hadHiddenStats = HiddenPlayerStats.TryGetValue(
                    resolvedUsername,
                    out hiddenStats);
                if (hadHiddenStats)
                {
                    HiddenPlayerStats.Remove(resolvedUsername);
                }
            }

            if (hadHiddenStats)
            {
                if (!players.Contains(resolvedUsername))
                {
                    players[resolvedUsername] = hiddenStats;
                }
                return;
            }

            if (!players.Contains(resolvedUsername))
            {
                object statsManager = GetInstanceField(manager, "_statsManager");
                if (statsManager != null)
                {
                    MethodInfo register = statsManager.GetType().GetMethod(
                        "RegisterPlayer",
                        InstanceFlags,
                        null,
                        new[] { typeof(string) },
                        null);
                    if (register != null)
                    {
                        register.Invoke(statsManager, new object[] { resolvedUsername });
                    }
                }
            }
        }

        private static string ResolveUsername(
            object manager,
            ushort playerId,
            string username)
        {
            if (!string.IsNullOrWhiteSpace(username))
            {
                return username.Trim();
            }

            string cached = GetExternalUsername(playerId);
            if (!string.IsNullOrWhiteSpace(cached))
            {
                return cached;
            }

            object api = GetInstanceField(manager, "_serverApi");
            if (api == null)
            {
                return null;
            }

            object serverManager = GetProperty(api, "ServerManager");
            if (serverManager == null)
            {
                return null;
            }

            MethodInfo getPlayer = serverManager.GetType().GetMethod(
                "GetPlayer",
                InstanceFlags,
                null,
                new[] { typeof(ushort) },
                null);
            if (getPlayer == null)
            {
                return null;
            }

            object player = getPlayer.Invoke(serverManager, new object[] { playerId });
            object value = GetProperty(player, "Username");
            return value as string;
        }

        private static IDictionary GetPlayerStatsDictionary(object manager)
        {
            object statsManager = GetInstanceField(manager, "_statsManager");
            if (statsManager == null)
            {
                return null;
            }

            object dictionary = GetInstanceField(statsManager, "_players");
            return dictionary as IDictionary;
        }

        private static HashSet<ushort> GetHashSet(
            object instance,
            string fieldName)
        {
            return GetInstanceField(instance, fieldName) as HashSet<ushort>;
        }

        private static void RemoveHashSetEntry(
            object instance,
            string fieldName,
            ushort playerId)
        {
            HashSet<ushort> values = GetHashSet(instance, fieldName);
            if (values != null)
            {
                values.Remove(playerId);
            }
        }

        private static void RemoveDictionaryEntry(
            object instance,
            string fieldName,
            ushort playerId)
        {
            object dictionary = GetInstanceField(instance, fieldName);
            if (dictionary == null)
            {
                return;
            }

            MethodInfo remove = dictionary.GetType().GetMethod(
                "Remove",
                InstanceFlags,
                null,
                new[] { typeof(ushort) },
                null);
            if (remove != null)
            {
                remove.Invoke(dictionary, new object[] { playerId });
            }
        }

        private static int GetCount(
            object instance,
            string fieldName)
        {
            object value = GetInstanceField(instance, fieldName);
            if (value == null)
            {
                return 0;
            }

            PropertyInfo count = value.GetType().GetProperty("Count", InstanceFlags);
            if (count == null)
            {
                return 0;
            }

            object countValue = count.GetValue(value, null);
            return countValue is int ? (int)countValue : 0;
        }

        private static bool ReadBooleanField(
            object instance,
            string fieldName)
        {
            object value = GetInstanceField(instance, fieldName);
            return value is bool && (bool)value;
        }

        private static object GetInstanceField(
            object instance,
            string fieldName)
        {
            if (instance == null)
            {
                return null;
            }

            FieldInfo field = instance.GetType().GetField(fieldName, InstanceFlags);
            return field == null ? null : field.GetValue(instance);
        }

        private static object GetProperty(
            object instance,
            string propertyName)
        {
            if (instance == null)
            {
                return null;
            }

            PropertyInfo property = instance.GetType().GetProperty(propertyName, InstanceFlags);
            if (property == null)
            {
                return null;
            }

            try
            {
                return property.GetValue(instance, null);
            }
            catch
            {
                return null;
            }
        }

        private static bool TryReadPlayerIdentity(
            object player,
            out ushort playerId,
            out string username)
        {
            playerId = 0;
            username = null;
            if (player == null)
            {
                return false;
            }

            object id = GetProperty(player, "Id");
            object name = GetProperty(player, "Username");
            if (!(id is ushort))
            {
                return false;
            }

            playerId = (ushort)id;
            username = name as string;
            return true;
        }

        private static HashSet<ushort> GetExternalSpectatorIds()
        {
            lock (Sync)
            {
                return new HashSet<ushort>(ExternalSpectatorIds);
            }
        }

        private static string GetExternalUsername(ushort playerId)
        {
            lock (Sync)
            {
                string username;
                return ExternalUsernames.TryGetValue(playerId, out username)
                    ? username
                    : null;
            }
        }

        private static void InvokeInstanceMethod(
            object instance,
            string methodName)
        {
            if (instance == null)
            {
                return;
            }

            MethodInfo method = instance.GetType().GetMethod(
                methodName,
                InstanceFlags,
                null,
                Type.EmptyTypes,
                null);
            if (method == null)
            {
                return;
            }

            try
            {
                method.Invoke(instance, null);
            }
            catch (TargetInvocationException exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HKMP.Rounds." + methodName + " failed: " +
                    (exception.InnerException ?? exception));
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HKMP.Rounds." + methodName + " failed: " + exception);
            }
        }

        private static object InvokeOriginal<TOrig>(TOrig orig, params object[] arguments)
            where TOrig : class
        {
            Delegate original = orig as Delegate;
            if (original == null)
            {
                throw new InvalidOperationException(
                    "HKMP.Rounds original method delegate is unavailable.");
            }

            return original.DynamicInvoke(arguments);
        }
    }
}
