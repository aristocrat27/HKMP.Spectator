using System;
using System.Collections.Generic;
using System.Reflection;

namespace HKMP.Spectator.Client
{
    internal static partial class SpectatorRoundsBenchIntegration
    {
        private const BindingFlags StaticFlags =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private const BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly object TypeCacheSync = new object();
        private static readonly Dictionary<string, Type> TypeCache =
            new Dictionary<string, Type>(StringComparer.Ordinal);
        private static Assembly _roundsAssembly;

        static SpectatorRoundsBenchIntegration()
        {
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoaded;
        }

        private static void OnAssemblyLoaded(object sender, AssemblyLoadEventArgs args)
        {
            Assembly loadedAssembly = args != null ? args.LoadedAssembly : null;
            if (loadedAssembly == null || !string.Equals(
                    loadedAssembly.GetName().Name,
                    "HKMP.Rounds",
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            lock (TypeCacheSync)
            {
                _roundsAssembly = loadedAssembly;
                TypeCache.Clear();
            }
        }

        private static object _activeTarget;
        private static Type _benchLocationType;
        private static bool _returnToNormalMantisInstance;
        private static string _activeScene = string.Empty;
        private static string _activeMarker = string.Empty;

        public static bool IsAvailable
        {
            get
            {
                try
                {
                    Type policyType = FindType("HKMP.Rounds.Client.BenchPolicyController");
                    Type preferencesType = FindType("HKMP.Rounds.Client.ClientPreferencesStore");
                    Type warpType = FindType("HKMP.Rounds.Client.EmergencyBenchWarpController");
                    Type phantomType = FindType("HKMP.Rounds.Client.PhantomMapClientController");
                    Type benchType = FindType("HKMP.Rounds.Settings.BenchLocation");
                    Type preparationType = FindType("HKMP.Rounds.Client.RoundPreparation");
                    if (policyType == null || preferencesType == null || warpType == null ||
                        phantomType == null || benchType == null || preparationType == null)
                    {
                        return false;
                    }

                    bool hasLastRealBench = HasMethod(
                        preferencesType,
                        "TryGetLastRealBench",
                        typeof(string).MakeByRefType(),
                        typeof(string).MakeByRefType(),
                        typeof(int).MakeByRefType()) ||
                        HasMethod(
                            preferencesType,
                            "TryGetLastRealBench",
                            typeof(string).MakeByRefType(),
                            typeof(string).MakeByRefType(),
                            typeof(int).MakeByRefType(),
                            typeof(int).MakeByRefType());
                    bool hasCurrentPhantomPolicy = HasMethod(
                        phantomType,
                        "ShouldKeepActivePhantomInstanceForBench",
                        benchType);
                    bool hasLegacyPhantomPolicy = HasMethod(
                        phantomType,
                        "IsAllowedPhantomBenchDestination",
                        benchType);
                    bool hasPhantomTransition = !hasCurrentPhantomPolicy ||
                        (HasMethod(phantomType, "ClearPendingPhantomDeathReturn") &&
                         HasMethod(phantomType, "ReturnToNormalMantisInstance"));

                    return policyType.GetMethod("TryResolveWarpTarget", StaticFlags) != null &&
                           HasMethod(policyType, "CanUseBenchLocation", benchType) &&
                           HasMethod(preferencesType, "TryGetPersonalBench", benchType.MakeByRefType()) &&
                           hasLastRealBench &&
                           HasMethod(warpType, "TryWarpToBench", benchType, typeof(bool), typeof(string).MakeByRefType()) &&
                           HasMethod(warpType, "IsHeroNearBench", typeof(HeroController), benchType) &&
                           (hasCurrentPhantomPolicy || hasLegacyPhantomPolicy) &&
                           hasPhantomTransition &&
                           HasMethod(phantomType, "TryGetActivePhantomBenchTarget", benchType.MakeByRefType());
                }
                catch
                {
                    return false;
                }
            }
        }

        public static bool WaitingForAuthoritativeBenchState
        {
            get
            {
                Type policyType = FindType("HKMP.Rounds.Client.BenchPolicyController");
                string message;
                return IsPolicyConnected(policyType) &&
                       IsWaitingForAuthoritativeBenchState(policyType, out message);
            }
        }

        public static bool IsBenchWarpRunning
        {
            get
            {
                return ReadStaticBoolean(
                    FindType("HKMP.Rounds.Client.EmergencyBenchWarpController"),
                    "IsWarpRunning");
            }
        }

        public static bool IsRoundEndReturnPending
        {
            get
            {
                return ReadStaticBoolean(
                    FindType("HKMP.Rounds.Client.RoundPreparation"),
                    "IsReturnToBenchPending");
            }
        }

        public static bool TryAcquireProgrammaticTransitionScope(out IDisposable scope)
        {
            scope = null;
            Type blockerType = FindType("HKMP.Rounds.Client.RoundRoomExitBlocker");
            if (blockerType == null)
            {
                return true;
            }

            MethodInfo acquireMethod = blockerType.GetMethod(
                "AcquireProgrammaticTransition",
                StaticFlags,
                null,
                Type.EmptyTypes,
                null);
            if (acquireMethod == null)
            {
                return false;
            }

            try
            {
                scope = acquireMethod.Invoke(null, null) as IDisposable;
                return scope != null;
            }
            catch (Exception exception)
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Could not acquire the HKMP.Rounds scene-transition scope: " +
                    UnwrapException(exception).Message);
                return false;
            }
        }

        public static bool CanCompleteSuppressedRoundDeath
        {
            get
            {
                Type preparationType = FindType("HKMP.Rounds.Client.RoundPreparation");
                Type shadeType = FindType("HKMP.Rounds.Client.DebugShadeController");
                Type phantomType = FindType("HKMP.Rounds.Client.PhantomMapClientController");
                return HasMethod(preparationType, "OnAfterPlayerDead") &&
                       HasMethod(shadeType, "AfterPlayerDead") &&
                       HasMethod(phantomType, "ClearPendingPhantomDeathReturn");
            }
        }

        public static bool CompleteSuppressedRoundDeath()
        {
            Type phantomType = FindType("HKMP.Rounds.Client.PhantomMapClientController");
            Type shadeType = FindType("HKMP.Rounds.Client.DebugShadeController");
            Type preparationType = FindType("HKMP.Rounds.Client.RoundPreparation");

            bool phantomStateCleared = InvokeStaticVoidMethod(
                phantomType,
                "ClearPendingPhantomDeathReturn");
            bool shadeStateCleared = InvokeStaticVoidMethod(
                shadeType,
                "AfterPlayerDead");
            bool roundStateCompleted = InvokeStaticVoidMethod(
                preparationType,
                "OnAfterPlayerDead");

            return phantomStateCleared && shadeStateCleared && roundStateCompleted;
        }

        public static bool TryPrepareBinocularBenchReturn(
            out string sceneName,
            out string markerName,
            out string message)
        {
            sceneName = string.Empty;
            markerName = string.Empty;
            message = string.Empty;
            _activeTarget = null;
            _benchLocationType = null;
            _returnToNormalMantisInstance = false;
            _activeScene = string.Empty;
            _activeMarker = string.Empty;

            Type policyType = FindType("HKMP.Rounds.Client.BenchPolicyController");
            Type preferencesType = FindType("HKMP.Rounds.Client.ClientPreferencesStore");
            Type warpType = FindType("HKMP.Rounds.Client.EmergencyBenchWarpController");
            _benchLocationType = FindType("HKMP.Rounds.Settings.BenchLocation");

            if (policyType == null || preferencesType == null || warpType == null ||
                _benchLocationType == null)
            {
                message = "The installed HKMP.Rounds version does not expose its bench policy and warp services.";
                return false;
            }

            if (IsBenchWarpRunning || IsRoundEndReturnPending)
            {
                message = "HKMP.Rounds is already performing a return-to-bench operation.";
                return false;
            }

            GameManager gameManager = GameManager.instance;
            if (gameManager == null || gameManager.IsInSceneTransition ||
                gameManager.IsLoadingSceneTransition || HeroController.instance == null ||
                PlayerData.instance == null)
            {
                message = "The game world is not ready for a bench return.";
                return false;
            }

            if (IsPolicyConnected(policyType) && IsWaitingForAuthoritativeBenchState(policyType, out message))
            {
                return false;
            }

            bool sharedLocked = ReadStaticBoolean(policyType, "SharedBenchLocked");
            bool exactSelection;
            object target;
            if (sharedLocked)
            {
                exactSelection = true;
                if (!ReadStaticBoolean(policyType, "HasSharedBench"))
                {
                    message = "The host locked the shared bench, but no host-selected bench is available.";
                    return false;
                }

                string sharedScene = ReadStaticString(policyType, "SharedBenchScene");
                string sharedMarker = ReadStaticString(policyType, "SharedBenchMarker");
                int sharedMapZone = ReadStaticInt32(policyType, "SharedBenchMapZone");
                target = CreateBenchLocation(
                    sharedScene,
                    sharedMarker,
                    sharedMapZone,
                    "Host-selected bench",
                    ReadStaticInt32(policyType, "SharedBenchPhantomMapId"));
            }
            else if (TryGetPersonalBench(preferencesType, out target))
            {
                exactSelection = true;
            }
            else if (TryGetLastRealBench(preferencesType, out target))
            {
                exactSelection = false;
            }
            else if (TryGetPlayerRespawnBench(out target))
            {
                exactSelection = false;
            }
            else
            {
                message = "No personal bench or saved vanilla respawn bench is available.";
                return false;
            }

            if (target == null || !IsBenchLocationValid(target))
            {
                message = "The selected return bench is invalid.";
                return false;
            }

            if (!TryResolvePhantomBenchDestination(ref target, exactSelection, out message))
            {
                return false;
            }

            if (!CanUseBenchLocation(policyType, target))
            {
                message = "The selected return bench is not available in the current game installation.";
                return false;
            }

            MethodInfo warpMethod = warpType.GetMethod(
                "TryWarpToBench",
                StaticFlags,
                null,
                new[]
                {
                    _benchLocationType,
                    typeof(bool),
                    typeof(string).MakeByRefType()
                },
                null);

            if (warpMethod == null)
            {
                message = "HKMP.Rounds does not expose the expected safe bench-warp method.";
                return false;
            }

            _activeTarget = target;
            _activeScene = ReadInstanceString(target, "SceneName");
            _activeMarker = ReadInstanceString(target, "MarkerName");
            sceneName = _activeScene;
            markerName = _activeMarker;
            return !string.IsNullOrWhiteSpace(sceneName) &&
                   !string.IsNullOrWhiteSpace(markerName);
        }

        internal static bool TryStartRoundEndBenchWarp(out string message)
        {
            ClearActiveTarget();
            try
            {
                var preparation = FindType("HKMP.Rounds.Client.RoundPreparation");
                var resolve = preparation?.GetMethod("ResolveRoundEndBench", StaticFlags, null,
                    new[] { typeof(bool).MakeByRefType(), typeof(string).MakeByRefType() }, null);
                if (resolve == null)
                {
                    if (!TryPrepareBinocularBenchReturn(out _, out _, out message)) return false;
                }
                else
                {
                    object[] arguments = { false, string.Empty };
                    _activeTarget = resolve.Invoke(null, arguments);
                    if (_activeTarget == null)
                    {
                        message = arguments[1] as string ?? "No round return bench is available.";
                        return false;
                    }
                    _benchLocationType = _activeTarget.GetType();
                }
                return TryStartPreparedBenchWarp(out message);
            }
            catch (Exception exception)
            {
                message = UnwrapException(exception).Message;
                return false;
            }
            finally
            {
                ClearActiveTarget();
            }
        }

        public static bool TryStartPreparedBenchWarp(out string message)
        {
            message = string.Empty;
            Type warpType = FindType("HKMP.Rounds.Client.EmergencyBenchWarpController");
            if (warpType == null || _benchLocationType == null || _activeTarget == null)
            {
                message = "No prepared HKMP.Rounds bench destination is available.";
                return false;
            }

            if (IsBenchWarpRunning || IsRoundEndReturnPending)
            {
                message = "HKMP.Rounds is already performing a return-to-bench operation.";
                return false;
            }

            MethodInfo warpMethod = warpType.GetMethod(
                "TryWarpToBench",
                StaticFlags,
                null,
                new[]
                {
                    _benchLocationType,
                    typeof(bool),
                    typeof(string).MakeByRefType()
                },
                null);
            if (warpMethod == null)
            {
                message = "HKMP.Rounds does not expose the expected safe bench-warp method.";
                return false;
            }

            if (!PreparePhantomInstanceForWarp(out message))
            {
                return false;
            }

            object[] arguments = { _activeTarget, true, string.Empty };
            try
            {
                object result = warpMethod.Invoke(null, arguments);
                message = arguments[2] as string ?? string.Empty;
                if (!(result is bool) || !(bool)result)
                {
                    if (string.IsNullOrWhiteSpace(message))
                    {
                        message = "HKMP.Rounds rejected the selected bench warp.";
                    }

                    return false;
                }

                return true;
            }
            catch (Exception exception)
            {
                message = UnwrapException(exception).Message;
                return false;
            }
        }

        public static bool TryCaptureCurrentRespawnBench(
            out string sceneName,
            out string markerName)
        {
            sceneName = string.Empty;
            markerName = string.Empty;
            _activeTarget = null;
            _benchLocationType = null;
            _activeScene = string.Empty;
            _activeMarker = string.Empty;
            _returnToNormalMantisInstance = false;
            _benchLocationType = FindType("HKMP.Rounds.Settings.BenchLocation");
            if (_benchLocationType == null)
            {
                return false;
            }

            object target;
            if (!TryGetPlayerRespawnBench(out target))
            {
                return false;
            }

            _activeTarget = target;
            _benchLocationType = target.GetType();
            _activeScene = ReadInstanceString(target, "SceneName");
            _activeMarker = ReadInstanceString(target, "MarkerName");
            sceneName = _activeScene;
            markerName = _activeMarker;
            return !string.IsNullOrWhiteSpace(sceneName) &&
                   !string.IsNullOrWhiteSpace(markerName);
        }

        public static bool IsAtActiveBench()
        {
            if (_activeTarget == null)
            {
                string sceneName;
                string markerName;
                if (!TryCaptureCurrentRespawnBench(out sceneName, out markerName))
                {
                    return false;
                }
            }

            if (HeroController.instance == null ||
                string.IsNullOrWhiteSpace(_activeScene) ||
                !string.Equals(
                    UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                    _activeScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            Type warpType = FindType("HKMP.Rounds.Client.EmergencyBenchWarpController");
            if (warpType == null || _activeTarget == null)
            {
                return false;
            }

            MethodInfo method = warpType.GetMethod(
                "IsHeroNearBench",
                StaticFlags,
                null,
                new[] { typeof(HeroController), _benchLocationType },
                null);
            if (method == null)
            {
                return false;
            }

            try
            {
                object result = method.Invoke(
                    null,
                    new object[] { HeroController.instance, _activeTarget });
                return result is bool && (bool)result;
            }
            catch
            {
                return false;
            }
        }

        public static void ClearActiveTarget()
        {
            _activeTarget = null;
            _benchLocationType = null;
            _returnToNormalMantisInstance = false;
            _activeScene = string.Empty;
            _activeMarker = string.Empty;
        }

        public static string ActiveScene
        {
            get { return _activeScene ?? string.Empty; }
        }

        public static string ActiveMarker
        {
            get { return _activeMarker ?? string.Empty; }
        }

        private static bool TryResolvePhantomBenchDestination(
            ref object target,
            bool exactSelection,
            out string message)
        {
            message = string.Empty;
            Type phantomType = FindType("HKMP.Rounds.Client.PhantomMapClientController");
            if (phantomType == null || !ReadStaticBoolean(phantomType, "IsActive"))
            {
                _returnToNormalMantisInstance = false;
                return true;
            }

            MethodInfo keepInstanceMethod = phantomType.GetMethod(
                "ShouldKeepActivePhantomInstanceForBench",
                StaticFlags,
                null,
                new[] { _benchLocationType },
                null);
            if (keepInstanceMethod != null)
            {
                try
                {
                    object keep = keepInstanceMethod.Invoke(null, new[] { target });
                    if (!(keep is bool))
                    {
                        message = "HKMP.Rounds returned an invalid phantom bench policy result.";
                        return false;
                    }

                    _returnToNormalMantisInstance = !(bool)keep;
                    return true;
                }
                catch (Exception exception)
                {
                    message = UnwrapException(exception).Message;
                    return false;
                }
            }

            MethodInfo isAllowedMethod = phantomType.GetMethod(
                "IsAllowedPhantomBenchDestination",
                StaticFlags,
                null,
                new[] { _benchLocationType },
                null);
            if (isAllowedMethod == null)
            {
                message = "HKMP.Rounds does not expose a compatible phantom-room bench policy.";
                return false;
            }

            try
            {
                object allowed = isAllowedMethod.Invoke(null, new[] { target });
                if (allowed is bool && (bool)allowed)
                {
                    _returnToNormalMantisInstance = false;
                    return true;
                }
            }
            catch (Exception exception)
            {
                message = UnwrapException(exception).Message;
                return false;
            }

            if (exactSelection)
            {
                message = "The selected host or personal bench is outside the active phantom Mantis room pair.";
                return false;
            }

            MethodInfo fallbackMethod = phantomType.GetMethod(
                "TryGetActivePhantomBenchTarget",
                StaticFlags,
                null,
                new[] { _benchLocationType.MakeByRefType() },
                null);
            if (fallbackMethod == null)
            {
                message = "The selected bench is outside the active phantom-room pair and no safe paired bench is available.";
                return false;
            }

            object[] arguments = { null };
            try
            {
                object result = fallbackMethod.Invoke(null, arguments);
                object fallback = arguments[0];
                if (!(result is bool) || !(bool)result ||
                    fallback == null || !IsBenchLocationValid(fallback))
                {
                    message = "The selected bench is outside the active phantom-room pair and no safe paired bench is available.";
                    return false;
                }

                target = fallback;
                _returnToNormalMantisInstance = false;
                return true;
            }
            catch (Exception exception)
            {
                message = UnwrapException(exception).Message;
                return false;
            }
        }

        private static bool PreparePhantomInstanceForWarp(out string message)
        {
            message = string.Empty;
            if (!_returnToNormalMantisInstance)
            {
                return true;
            }

            Type phantomType = FindType("HKMP.Rounds.Client.PhantomMapClientController");
            if (phantomType == null)
            {
                message = "The active phantom Mantis instance could not be resolved.";
                return false;
            }

            MethodInfo clearPendingMethod = phantomType.GetMethod(
                "ClearPendingPhantomDeathReturn",
                StaticFlags,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo returnToNormalMethod = phantomType.GetMethod(
                "ReturnToNormalMantisInstance",
                StaticFlags,
                null,
                Type.EmptyTypes,
                null);
            if (clearPendingMethod == null || returnToNormalMethod == null)
            {
                message = "HKMP.Rounds does not expose the phantom-instance transition required by this bench.";
                return false;
            }

            try
            {
                clearPendingMethod.Invoke(null, null);
                object returned = returnToNormalMethod.Invoke(null, null);
                if (!(returned is bool) || (!(bool)returned && ReadStaticBoolean(phantomType, "IsActive")))
                {
                    message = "HKMP.Rounds could not leave the active phantom Mantis instance for the selected bench.";
                    return false;
                }

                _returnToNormalMantisInstance = false;
                return true;
            }
            catch (Exception exception)
            {
                message = UnwrapException(exception).Message;
                return false;
            }
        }
    }
}
