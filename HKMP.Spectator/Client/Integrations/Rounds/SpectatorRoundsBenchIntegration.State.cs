using System;
using System.Reflection;

namespace HKMP.Spectator.Client
{
    internal static partial class SpectatorRoundsBenchIntegration
    {
        public static bool IsAtRoundsReturnBench()
        {
            HeroController hero = HeroController.instance;
            Type policyType = FindType("HKMP.Rounds.Client.BenchPolicyController");
            Type warpType = FindType("HKMP.Rounds.Client.EmergencyBenchWarpController");
            Type phantomType = FindType("HKMP.Rounds.Client.PhantomMapClientController");
            Type preparationType = FindType("HKMP.Rounds.Client.RoundPreparation");
            Type benchType = FindType("HKMP.Rounds.Settings.BenchLocation");
            if (hero == null || (hero.cState != null && hero.cState.dead) ||
                policyType == null || warpType == null || benchType == null)
            {
                return false;
            }

            MethodInfo nearBenchMethod = warpType.GetMethod(
                "IsHeroNearBench",
                StaticFlags,
                null,
                new[] { typeof(HeroController), benchType },
                null);
            if (nearBenchMethod == null)
            {
                return false;
            }

            try
            {
                object target = null;
                bool exactSelection = false;
                bool allowRoundEndFallback = true;
                MethodInfo resolveMethod = policyType.GetMethod(
                    "TryResolveWarpTarget",
                    StaticFlags);
                if (resolveMethod != null)
                {
                    object[] arguments = { null, false, string.Empty };
                    object resolved = resolveMethod.Invoke(null, arguments);
                    exactSelection = arguments[1] is bool && (bool)arguments[1];
                    allowRoundEndFallback = !exactSelection;
                    if (resolved is bool && (bool)resolved)
                    {
                        target = arguments[0];
                    }
                }

                if (target == null && allowRoundEndFallback && phantomType != null)
                {
                    MethodInfo phantomTargetMethod = phantomType.GetMethod(
                        "TryGetActivePhantomBenchTarget",
                        StaticFlags,
                        null,
                        new[] { benchType.MakeByRefType() },
                        null);
                    if (phantomTargetMethod != null)
                    {
                        object[] arguments = { null };
                        object resolved = phantomTargetMethod.Invoke(null, arguments);
                        if (resolved is bool && (bool)resolved)
                        {
                            target = arguments[0];
                            exactSelection = true;
                            allowRoundEndFallback = false;
                        }
                    }
                }

                if (target == null && allowRoundEndFallback && preparationType != null)
                {
                    MethodInfo fallbackMethod = preparationType.GetMethod(
                        "ResolveRoundEndFallbackBench",
                        StaticFlags,
                        null,
                        new[] { benchType },
                        null);
                    if (fallbackMethod != null)
                    {
                        target = fallbackMethod.Invoke(null, new object[] { null });
                    }
                }

                if (target == null)
                {
                    return false;
                }

                MethodInfo canUseMethod = policyType.GetMethod(
                    "CanUseBenchLocation",
                    StaticFlags,
                    null,
                    new[] { benchType },
                    null);
                if (canUseMethod != null)
                {
                    object canUse = canUseMethod.Invoke(null, new[] { target });
                    if (!(canUse is bool) || !(bool)canUse)
                    {
                        return false;
                    }
                }

                object nearBench = nearBenchMethod.Invoke(
                    null,
                    new[] { (object)hero, target });
                if (nearBench is bool && (bool)nearBench)
                {
                    return true;
                }

                if (exactSelection || !allowRoundEndFallback || preparationType == null)
                {
                    return false;
                }

                MethodInfo retryFallbackMethod = preparationType.GetMethod(
                    "ResolveRoundEndFallbackBench",
                    StaticFlags,
                    null,
                    new[] { benchType },
                    null);
                if (retryFallbackMethod == null)
                {
                    return false;
                }

                object fallbackTarget = retryFallbackMethod.Invoke(null, new[] { target });
                if (fallbackTarget == null)
                {
                    return false;
                }

                object fallbackNearBench = nearBenchMethod.Invoke(
                    null,
                    new[] { (object)hero, fallbackTarget });
                return fallbackNearBench is bool && (bool)fallbackNearBench;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsWaitingForAuthoritativeBenchState(Type policyType, out string message)
        {
            message = string.Empty;
            MethodInfo method = policyType.GetMethod(
                "TryResolveWarpTarget",
                StaticFlags);
            if (method == null)
            {
                return false;
            }

            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length != 3 || !parameters[0].IsOut ||
                !parameters[1].IsOut || !parameters[2].IsOut)
            {
                return false;
            }

            object[] arguments = { null, false, string.Empty };
            try
            {
                object result = method.Invoke(null, arguments);
                bool exactSelection = arguments[1] is bool && (bool)arguments[1];
                bool resolved = result is bool && (bool)result;
                if (!resolved && exactSelection)
                {
                    message = arguments[2] as string ?? string.Empty;
                    return message.IndexOf(
                        "Waiting for authoritative bench settings",
                        StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch (Exception exception)
            {
                message = UnwrapException(exception).Message;
                return true;
            }

            return false;
        }

        private static bool IsPolicyConnected(Type policyType)
        {
            return ReadStaticBoolean(policyType, "IsConnected");
        }

        private static bool TryGetPersonalBench(Type preferencesType, out object target)
        {
            target = null;
            MethodInfo method = preferencesType.GetMethod(
                "TryGetPersonalBench",
                StaticFlags,
                null,
                new[] { _benchLocationType.MakeByRefType() },
                null);
            if (method == null)
            {
                return false;
            }

            object[] arguments = { null };
            try
            {
                object result = method.Invoke(null, arguments);
                target = arguments[0];
                return result is bool && (bool)result && target != null;
            }
            catch
            {
                target = null;
                return false;
            }
        }

        private static bool TryGetLastRealBench(Type preferencesType, out object target)
        {
            target = null;
            MethodInfo method = preferencesType.GetMethod(
                "TryGetLastRealBench",
                StaticFlags,
                null,
                new[]
                {
                    typeof(string).MakeByRefType(),
                    typeof(string).MakeByRefType(),
                    typeof(int).MakeByRefType(),
                    typeof(int).MakeByRefType()
                },
                null);
            bool includesPhantomMapId = method != null;
            if (method == null)
            {
                method = preferencesType.GetMethod(
                    "TryGetLastRealBench",
                    StaticFlags,
                    null,
                    new[]
                    {
                        typeof(string).MakeByRefType(),
                        typeof(string).MakeByRefType(),
                        typeof(int).MakeByRefType()
                    },
                    null);
            }

            if (method == null)
            {
                return false;
            }

            object[] arguments = includesPhantomMapId
                ? new object[] { string.Empty, string.Empty, 0, 0 }
                : new object[] { string.Empty, string.Empty, 0 };
            try
            {
                object result = method.Invoke(null, arguments);
                if (!(result is bool) || !(bool)result)
                {
                    return false;
                }

                int phantomMapId = includesPhantomMapId && arguments[3] is int
                    ? (int)arguments[3]
                    : 0;
                target = CreateBenchLocation(
                    arguments[0] as string,
                    arguments[1] as string,
                    arguments[2] is int ? (int)arguments[2] : 0,
                    "Last real bench",
                    phantomMapId);
                return target != null;
            }
            catch
            {
                target = null;
                return false;
            }
        }

        private static bool TryGetPlayerRespawnBench(out object target)
        {
            target = null;
            PlayerData data = PlayerData.instance;
            if (data == null || data.respawnType != 1 ||
                string.IsNullOrWhiteSpace(data.respawnScene) ||
                string.IsNullOrWhiteSpace(data.respawnMarkerName))
            {
                return false;
            }

            Type phantomType = FindType("HKMP.Rounds.Client.PhantomMapClientController");
            int phantomMapId = GetPhantomMapIdForScene(phantomType, data.respawnScene);
            target = CreateBenchLocation(
                data.respawnScene,
                data.respawnMarkerName,
                (int)data.mapZone,
                "Saved respawn bench",
                phantomMapId);
            return target != null;
        }

        private static int GetPhantomMapIdForScene(Type phantomType, string sceneName)
        {
            if (phantomType == null || string.IsNullOrWhiteSpace(sceneName))
            {
                return 0;
            }

            MethodInfo method = phantomType.GetMethod(
                "GetPhantomMapIdForScene",
                StaticFlags,
                null,
                new[] { typeof(string) },
                null);
            if (method == null)
            {
                return 0;
            }

            try
            {
                object result = method.Invoke(null, new object[] { sceneName });
                return result is int ? Math.Max(0, (int)result) : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static object CreateBenchLocation(
            string sceneName,
            string markerName,
            int mapZone,
            string benchName,
            int phantomMapId = 0)
        {
            if (_benchLocationType == null ||
                string.IsNullOrWhiteSpace(sceneName) ||
                string.IsNullOrWhiteSpace(markerName))
            {
                return null;
            }

            try
            {
                ConstructorInfo constructor = _benchLocationType.GetConstructor(
                    new[] { typeof(string), typeof(string), typeof(int), typeof(string), typeof(int) });
                if (constructor != null)
                {
                    return constructor.Invoke(new object[]
                    {
                        sceneName,
                        markerName,
                        mapZone,
                        benchName ?? string.Empty,
                        Math.Max(0, phantomMapId)
                    });
                }

                if (phantomMapId > 0)
                {
                    return null;
                }

                constructor = _benchLocationType.GetConstructor(
                    new[] { typeof(string), typeof(string), typeof(int), typeof(string) });
                if (constructor != null)
                {
                    return constructor.Invoke(new object[]
                    {
                        sceneName,
                        markerName,
                        mapZone,
                        benchName ?? string.Empty
                    });
                }

                constructor = _benchLocationType.GetConstructor(
                    new[] { typeof(string), typeof(string), typeof(int) });
                return constructor == null
                    ? null
                    : constructor.Invoke(new object[] { sceneName, markerName, mapZone });
            }
            catch
            {
                return null;
            }
        }

        private static bool IsBenchLocationValid(object target)
        {
            object value = ReadInstanceMember(target, "IsValid");
            return value is bool && (bool)value;
        }

        private static bool CanUseBenchLocation(Type policyType, object target)
        {
            MethodInfo method = policyType.GetMethod(
                "CanUseBenchLocation",
                StaticFlags,
                null,
                new[] { _benchLocationType },
                null);
            if (method == null)
            {
                return false;
            }

            try
            {
                object result = method.Invoke(null, new[] { target });
                return result is bool && (bool)result;
            }
            catch
            {
                return false;
            }
        }

        private static bool ReadStaticBoolean(Type type, string name)
        {
            object value = ReadStaticMember(type, name);
            return value is bool && (bool)value;
        }

        private static string ReadStaticString(Type type, string name)
        {
            return ReadStaticMember(type, name) as string ?? string.Empty;
        }

        private static int ReadStaticInt32(Type type, string name)
        {
            object value = ReadStaticMember(type, name);
            return value is int ? (int)value : 0;
        }

        private static bool HasMethod(Type type, string name, params Type[] parameterTypes)
        {
            return type != null && type.GetMethod(
                name,
                StaticFlags,
                null,
                parameterTypes ?? Type.EmptyTypes,
                null) != null;
        }

        private static bool InvokeStaticVoidMethod(Type type, string methodName)
        {
            MethodInfo method = type == null
                ? null
                : type.GetMethod(methodName, StaticFlags, null, Type.EmptyTypes, null);
            if (method == null)
            {
                return false;
            }

            try
            {
                method.Invoke(null, null);
                return true;
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Failed to complete HKMP.Rounds suppressed-death callback " +
                    methodName + ": " + UnwrapException(exception).Message);
                return false;
            }
        }

        private static object ReadStaticMember(Type type, string name)
        {
            if (type == null)
            {
                return null;
            }

            try
            {
                FieldInfo field = type.GetField(name, StaticFlags);
                if (field != null)
                {
                    return field.GetValue(null);
                }

                PropertyInfo property = type.GetProperty(name, StaticFlags);
                return property != null && property.CanRead
                    ? property.GetValue(null, null)
                    : null;
            }
            catch
            {
                return null;
            }
        }

        private static object ReadInstanceMember(object instance, string name)
        {
            if (instance == null)
            {
                return null;
            }

            try
            {
                Type type = instance.GetType();
                FieldInfo field = type.GetField(name, InstanceFlags);
                if (field != null)
                {
                    return field.GetValue(instance);
                }

                PropertyInfo property = type.GetProperty(name, InstanceFlags);
                return property != null && property.CanRead
                    ? property.GetValue(instance, null)
                    : null;
            }
            catch
            {
                return null;
            }
        }

        private static string ReadInstanceString(object instance, string name)
        {
            return ReadInstanceMember(instance, name) as string ?? string.Empty;
        }

        private static Type FindType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName))
            {
                return null;
            }

            lock (TypeCacheSync)
            {
                Type cachedType;
                if (TypeCache.TryGetValue(fullName, out cachedType))
                {
                    return cachedType;
                }

                if (_roundsAssembly == null)
                {
                    Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                    for (int i = 0; i < assemblies.Length; i++)
                    {
                        Assembly candidate = assemblies[i];
                        if (candidate != null && string.Equals(
                                candidate.GetName().Name,
                                "HKMP.Rounds",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            _roundsAssembly = candidate;
                            break;
                        }
                    }
                }

                Type resolvedType = _roundsAssembly == null
                    ? null
                    : _roundsAssembly.GetType(fullName, false);
                if (resolvedType != null)
                {
                    TypeCache.Add(fullName, resolvedType);
                }

                return resolvedType;
            }
        }

        private static Exception UnwrapException(Exception exception)
        {
            TargetInvocationException invocationException = exception as TargetInvocationException;
            return invocationException != null && invocationException.InnerException != null
                ? invocationException.InnerException
                : exception;
        }
    }
}
