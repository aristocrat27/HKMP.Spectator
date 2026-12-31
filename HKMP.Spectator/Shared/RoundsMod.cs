using System;
using System.Collections.Generic;
using System.Reflection;
using Modding;

namespace HKMP.Spectator.Shared
{
    internal static class RoundsMod
    {
        private static readonly Dictionary<string, Type> Types = new(StringComparer.Ordinal);
        private static Assembly _assembly;

        internal static Type FindType(string fullName)
        {
            var assembly = ModHooks.GetMod("HKMP.Rounds", onlyEnabled: true)?.GetType().Assembly;
            lock (Types)
            {
                if (_assembly != assembly)
                {
                    Types.Clear();
                    _assembly = assembly;
                }

                if (assembly == null) return null;
                if (!Types.TryGetValue(fullName, out var type))
                {
                    type = assembly.GetType(fullName, false);
                    Types.Add(fullName, type);
                }
                return type;
            }
        }
    }
}
