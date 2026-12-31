using HKMP.Spectator.Shared;
using Satchel.BetterMenus;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed class ServerPolicyMenu : MonoBehaviour
    {
        private HorizontalOption[] _options;
        private ServerPolicyPacket _lastPolicy;
        private bool _connected;

        internal void Bind(params HorizontalOption[] options)
        {
            _options = options;
            if (isActiveAndEnabled) OnEnable();
        }

        private void OnEnable()
        {
            if (_options == null) return;
            SpectatorClientAddon.RequestPolicy(ServerPolicyAction.Query);
            Refresh();
        }

        private void Update()
        {
            if (_options != null && (_lastPolicy != SpectatorClientAddon.Policy ||
                                     _connected != SpectatorClientAddon.Connected))
                Refresh();
        }

        private void Refresh()
        {
            _connected = SpectatorClientAddon.Connected;
            _lastPolicy = SpectatorClientAddon.Policy;
            foreach (var option in _options)
            {
                if (_connected && _lastPolicy?.CanManage != true) option.Hide();
                else if (!option.isVisible) option.Show();
                else option.Update();
            }
        }
    }
}
