using HKMP.Spectator.Shared;

namespace HKMP.Spectator.Server
{
    internal sealed partial class SpectatorServerAddon
    {
        private static SpectatorServerAddon _localServer;
        private static bool ExitLocked => Spectator.GlobalSettings?.LockSpectatorExit == true;
        private static bool AllowTargetHud => Spectator.GlobalSettings?.AllowTargetHud != false;

        private static bool AllowsSpectatorChange(SpectatorMode current, SpectatorMode requested)
            => !ExitLocked || current != SpectatorMode.Free || requested == SpectatorMode.Free;

        internal static void SetLocalPolicy(ServerPolicyAction action)
        {
            if (_localServer?._api.NetServer.IsStarted == true)
                _localServer.ApplyPolicy(action);
            else
                UpdateSettings(action);
        }

        private static bool UpdateSettings(ServerPolicyAction action)
        {
            var settings = Spectator.GlobalSettings;
            if (settings == null) return false;
            switch (action)
            {
                case ServerPolicyAction.Lock:
                case ServerPolicyAction.Unlock:
                    bool locked = action == ServerPolicyAction.Lock;
                    if (settings.LockSpectatorExit == locked) return false;
                    settings.LockSpectatorExit = locked;
                    return true;
                case ServerPolicyAction.ShowTargetInfo:
                case ServerPolicyAction.HideTargetInfo:
                    bool visible = action == ServerPolicyAction.ShowTargetInfo;
                    if (settings.AllowTargetHud == visible) return false;
                    settings.AllowTargetHud = visible;
                    return true;
                default:
                    return false;
            }
        }

        private void OnPolicyRequest(ushort playerId, ServerPolicyRequestPacket packet)
        {
            var player = _api.ServerManager.GetPlayer(playerId);
            if (player == null || packet == null) return;
            if (!player.IsAuthorized || !ApplyPolicy(packet.Action))
                SendPolicy(playerId);
        }

        private bool ApplyPolicy(ServerPolicyAction action)
        {
            bool previousHud = AllowTargetHud;
            if (!UpdateSettings(action)) return false;
            foreach (var recipient in _api.ServerManager.Players)
                if (recipient != null) SendPolicy(recipient.Id);
            if (previousHud != AllowTargetHud) RefreshTargetHud();
            return true;
        }

        private void SendPolicy(ushort playerId)
        {
            var player = _api.ServerManager.GetPlayer(playerId);
            if (player == null) return;
            _sender.SendSingleData(SpectatorClientPacketId.Policy, new ServerPolicyPacket
            {
                Locked = ExitLocked,
                AllowTargetHud = AllowTargetHud,
                CanManage = player.IsAuthorized
            }, playerId);
        }
    }
}
