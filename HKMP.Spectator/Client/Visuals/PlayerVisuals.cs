using System;

namespace HKMP.Spectator.Client
{
    internal static class PlayerVisuals
    {
        internal static bool IsNameplate(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            return string.Equals(name, "Username", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "PlayerName", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "Player Name", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "NameTag", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "Name Tag", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "Nameplate", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "Name Plate", StringComparison.OrdinalIgnoreCase);
        }
    }
}
