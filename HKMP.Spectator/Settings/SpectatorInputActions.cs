using InControl;

namespace HKMP.Spectator.Settings
{
    internal static class SpectatorInputActions
    {
        public static SpectatorKeybinds Keybinds => Spectator.GlobalSettings?.KeyBinds;

        public static string GetBindingDisplay(PlayerAction action, string fallback)
        {
            if (action == null || action.Bindings == null || action.Bindings.Count == 0)
            {
                return fallback;
            }

            try
            {
                string value = action.Bindings[0].Name;
                return string.IsNullOrWhiteSpace(value) ? fallback : value;
            }
            catch
            {
                return fallback;
            }
        }
    }
}
