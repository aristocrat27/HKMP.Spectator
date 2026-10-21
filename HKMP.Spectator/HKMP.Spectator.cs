using System.Collections.Generic;
using Hkmp.Api.Client;
using Hkmp.Api.Server;
using Modding;
using UnityEngine;
using HKMP.Spectator.Client;
using HKMP.Spectator.Server;

namespace HKMP.Spectator
{
    public sealed class HKMPSpectator : Mod
    {
        public override string GetVersion()
        {
            return "1.0.0.0";
        }

        public override void Initialize(
            Dictionary<string, Dictionary<string, GameObject>> preloadedObjects)
        {
            ClientAddon.RegisterAddon(
                new SpectatorClientAddon());

            ServerAddon.RegisterAddon(
                new SpectatorServerAddon());

            Log("HKMP.Spectator initialized.");
        }
    }
}
