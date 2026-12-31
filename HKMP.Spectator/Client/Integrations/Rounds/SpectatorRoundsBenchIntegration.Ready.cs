using System;
using MonoMod.RuntimeDetour;
using static HKMP.Spectator.Shared.RoundsMod;

namespace HKMP.Spectator.Client
{
    internal static partial class SpectatorRoundsBenchIntegration
    {
        internal static IDisposable BlockReadyHotkey()
        {
            try
            {
                var hud = FindType("HKMP.Rounds.Client.RoundHudStatus");
                var target = hud?.GetMethod("CanToggleReady", InstanceFlags, null, Type.EmptyTypes, null);
                if (target?.ReturnType != typeof(bool)) return null;
                var block = typeof(SpectatorRoundsBenchIntegration)
                    .GetMethod(nameof(RejectReady), StaticFlags).MakeGenericMethod(hud);
                return new Hook(target, block);
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError("[HKMP.Spectator] Could not block the ready hotkey: " + exception);
                return null;
            }
        }

        private static bool RejectReady<THud>(THud self) => false;
    }
}
