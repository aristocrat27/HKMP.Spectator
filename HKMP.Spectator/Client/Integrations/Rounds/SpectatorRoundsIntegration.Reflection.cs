using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace HKMP.Spectator.Server
{
    internal static partial class SpectatorRoundsIntegration
    {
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

            Type type = instance.GetType();
            try
            {
                FieldInfo field = type.GetField(fieldName, InstanceFlags);
                if (field != null)
                {
                    return field.GetValue(instance);
                }

                PropertyInfo property = type.GetProperty(fieldName, InstanceFlags);
                return property != null && property.CanRead
                    ? property.GetValue(instance, null)
                    : null;
            }
            catch (TargetInvocationException exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not read HKMP.Rounds member '" + fieldName + "': " +
                    (exception.InnerException ?? exception));
                return null;
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not read HKMP.Rounds member '" + fieldName + "': " + exception);
                return null;
            }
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
                var result = new HashSet<ushort>();
                foreach (var pair in SpectatorModes)
                    if (pair.Value == Shared.SpectatorMode.Free) result.Add(pair.Key);
                return result;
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
            string methodName,
            string message = null)
        {
            if (instance == null)
            {
                return;
            }

            MethodInfo method = instance.GetType().GetMethod(
                methodName,
                InstanceFlags,
                null,
                message == null ? Type.EmptyTypes : new[] { typeof(string) },
                null);
            if (method == null)
            {
                return;
            }

            try
            {
                method.Invoke(instance, message == null ? null : new object[] { message });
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
