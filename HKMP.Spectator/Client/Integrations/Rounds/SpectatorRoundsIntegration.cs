using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Hkmp.Api.Command.Server;
using Hkmp.Api.Server;
using HKMP.Spectator.Shared;
using MonoMod.RuntimeDetour;

namespace HKMP.Spectator.Server
{
    internal static partial class SpectatorRoundsIntegration
    {
        private const BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private const BindingFlags StaticFlags =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly object Sync = new object();
        private static readonly Dictionary<ushort, SpectatorMode> SpectatorModes = new();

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
        private static bool _legacyRoundLifecycle;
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
                return SpectatorModes.TryGetValue(playerId, out var mode) && mode == SpectatorMode.Free;
            }
        }

        private static bool IsSpectator(ushort playerId)
        {
            lock (Sync) return SpectatorModes.ContainsKey(playerId);
        }

        public static bool CanChangeSpectatorMode(
            ushort playerId,
            SpectatorMode currentMode,
            SpectatorMode requestedMode,
            bool exitLocked)
        {
            object manager = _roundManager;
            if (manager == null)
            {
                return true;
            }

            IDisposable playerContext;
            if (!TryEnterPlayerContext(manager, playerId, out playerContext))
            {
                return false;
            }

            using (playerContext)
            {
                bool roundActive = ReadBooleanField(manager, "_roundActive");
                if (exitLocked && roundActive && currentMode == SpectatorMode.Round &&
                    requestedMode == SpectatorMode.None)
                    return false;
                bool waitingForPreparation = ReadBooleanField(manager, "_waitingForPreparation");
                if (!roundActive && !waitingForPreparation)
                {
                    return true;
                }

                HashSet<ushort> readyPlayers = GetHashSet(manager, "_readyPlayers");
                if (requestedMode == SpectatorMode.Free &&
                    currentMode == SpectatorMode.None &&
                    readyPlayers != null && readyPlayers.Contains(playerId))
                {
                    return false;
                }

                bool isExternal = IsExternalSpectator(playerId) ||
                                  currentMode == SpectatorMode.Free;

                if (!roundActive && requestedMode == SpectatorMode.None)
                {
                    return true;
                }

                HashSet<ushort> participants = GetHashSet(manager, "_participants");
                HashSet<ushort> alivePlayers = GetHashSet(manager, "_alivePlayers");
                bool wasParticipantAtRoundStart = false;
                bool legacyRoundLifecycle;
                lock (Sync)
                {
                    legacyRoundLifecycle = _legacyRoundLifecycle;
                    if (legacyRoundLifecycle)
                    {
                        wasParticipantAtRoundStart = _roundStartSnapshotAvailable &&
                                                     RoundStartParticipantIds.Contains(playerId);
                    }
                }

                bool isParticipant = (participants != null && participants.Contains(playerId)) ||
                                     wasParticipantAtRoundStart;
                bool isAliveParticipant = participants != null && participants.Contains(playerId) &&
                                          alivePlayers != null && alivePlayers.Contains(playerId);

                if (waitingForPreparation)
                {
                    if (requestedMode == SpectatorMode.Free &&
                        currentMode != SpectatorMode.Free)
                    {
                        return !isParticipant;
                    }

                    if (isExternal)
                    {
                        return requestedMode == SpectatorMode.Free;
                    }

                    return currentMode == requestedMode;
                }

                if (roundActive)
                {
                    if (requestedMode == SpectatorMode.Free &&
                        currentMode != SpectatorMode.Free)
                    {
                        return false;
                    }

                    if (requestedMode == SpectatorMode.Round &&
                        currentMode != SpectatorMode.Round)
                    {
                        return isParticipant && !isAliveParticipant;
                    }

                    if (currentMode == SpectatorMode.Round &&
                        requestedMode == SpectatorMode.None)
                    {
                        return isParticipant && !isAliveParticipant;
                    }

                    if (isExternal)
                    {
                        return requestedMode == SpectatorMode.Free;
                    }

                    return currentMode == requestedMode;
                }

                return currentMode == requestedMode;
            }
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
            => SetSpectatorState(playerId, enabled ? SpectatorMode.Free : SpectatorMode.None, username);

        internal static void SetSpectatorState(ushort playerId, SpectatorMode mode, string username)
        {
            TryInstallHooks();

            bool enabled = mode == SpectatorMode.Free;
            bool wasExternal;
            lock (Sync)
            {
                SpectatorModes.TryGetValue(playerId, out var previous);
                wasExternal = previous == SpectatorMode.Free;
                if (mode == SpectatorMode.None) SpectatorModes.Remove(playerId);
                else SpectatorModes[playerId] = mode;

                if (enabled)
                {
                    if (!string.IsNullOrWhiteSpace(username))
                    {
                        ExternalUsernames[playerId] = username.Trim();
                    }
                }
                else
                {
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
                else if (wasExternal)
                {
                    RestorePlayerStats(manager, playerId, username);
                }

                if (enabled != wasExternal || mode == SpectatorMode.Round)
                    RefreshReadiness(manager, playerId, mode, enabled != wasExternal);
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

            Type[] toggleParameters = { typeof(ushort), typeof(string).MakeByRefType() };
            bool toggleReadyInstalled = InstallHook(
                roundManagerType,
                roundManagerType.GetMethod("ToggleReadyInCurrentContext", InstanceFlags, null, toggleParameters, null) != null
                    ? "ToggleReadyInCurrentContext" : "ToggleReady",
                toggleParameters,
                nameof(OnToggleReady),
                false);
            bool legacyReadyInstalled = false;
            if (!toggleReadyInstalled)
            {
                legacyReadyInstalled = InstallHook(
                    roundManagerType,
                    "MarkReady",
                    new[] { typeof(ushort) },
                    nameof(OnMarkReady),
                    false);
            }

            bool readinessInstalled = toggleReadyInstalled || legacyReadyInstalled;
            if (readinessInstalled) installed++;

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

            bool startWithParticipantsInstalled = InstallHook(
                roundManagerType,
                "StartRound",
                new[] { typeof(IReadOnlyCollection<ushort>) },
                nameof(OnStartRoundWithParticipants),
                false);
            bool legacyStartInstalled = false;
            if (!startWithParticipantsInstalled)
            {
                legacyStartInstalled = InstallHook(
                    roundManagerType,
                    "StartRound",
                    Type.EmptyTypes,
                    nameof(OnStartRound),
                    false);
            }

            bool startRoundInstalled = startWithParticipantsInstalled || legacyStartInstalled;
            if (startRoundInstalled) installed++;

            bool readyCountInstalled = InstallHook(
                roundManagerType,
                "get_EffectiveReadyRequiredCount",
                Type.EmptyTypes,
                nameof(OnGetEffectiveReadyRequiredCount),
                false);
            bool legacyAutoStartInstalled = false;
            if (!readyCountInstalled)
            {
                legacyAutoStartInstalled = InstallHook(
                    roundManagerType,
                    "CheckAutoStart",
                    Type.EmptyTypes,
                    nameof(OnCheckAutoStart),
                    false);
            }

            bool readyThresholdInstalled = readyCountInstalled || legacyAutoStartInstalled;
            if (readyThresholdInstalled) installed++;

            bool prepareInstalled = InstallHook(
                roundServerNetManagerType,
                "SendPrepareRound",
                new[] { typeof(ushort), typeof(uint) },
                nameof(OnSendPrepareRound),
                false);
            if (prepareInstalled) installed++;

            bool allRequiredHooksInstalled = setNetworkInstalled &&
                                            playerConnectInstalled &&
                                            readinessInstalled &&
                                            readyCommandInstalled &&
                                            startRoundInstalled &&
                                            readyThresholdInstalled &&
                                            prepareInstalled;
            lock (Sync)
            {
                _legacyRoundLifecycle = legacyStartInstalled || legacyAutoStartInstalled;
            }

            lock (Sync)
            {
                _hooksInstalled = allRequiredHooksInstalled;
            }

            if (!allRequiredHooksInstalled)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HKMP.Rounds integration is partial (" + installed + "/7 hooks). Spectator state changes will retry hook installation.");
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
                MethodInfo callback = typeof(SpectatorRoundsIntegration).GetMethod(
                    callbackName,
                    StaticFlags);

                if (callback == null)
                {
                    throw new MissingMethodException(
                        typeof(SpectatorRoundsIntegration).FullName,
                        callbackName);
                }

                if (callbackName == nameof(OnToggleReady))
                {
                    callback = callback.MakeGenericMethod(hostType);
                }
                else if (callback.IsGenericMethodDefinition)
                {
                    Type[] originalSignature = new[] { hostType }
                        .Concat(parameterTypes)
                        .Concat(new[] { target.ReturnType })
                        .ToArray();
                    List<Type> genericArguments = new List<Type>
                    {
                        Expression.GetDelegateType(originalSignature),
                        hostType
                    };

                    if (makeParametersGeneric)
                    {
                        genericArguments.AddRange(parameterTypes);
                    }

                    callback = callback.MakeGenericMethod(genericArguments.ToArray());
                }

                Hook hook = new Hook(target, callback);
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

    }
}
