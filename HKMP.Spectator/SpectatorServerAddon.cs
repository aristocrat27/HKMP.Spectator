using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Api.Server;
using Hkmp.Api.Server.Networking;
using Hkmp.Networking.Packet;
using HKMP.Spectator.Networking;

namespace HKMP.Spectator.Server
{
    internal sealed class SpectatorServerAddon : ServerAddon
    {
        private IServerApi _api;
        private IServerAddonNetworkSender<SpectatorClientPacketId> _sender;
        private IServerAddonNetworkReceiver<SpectatorServerPacketId> _receiver;

        private readonly Dictionary<ushort, SpectatorMode> _spectators =
            new Dictionary<ushort, SpectatorMode>();

        private readonly Dictionary<ushort, CameraStateSnapshot> _cameraStates =
            new Dictionary<ushort, CameraStateSnapshot>();

        private readonly Dictionary<ushort, TargetSubscription> _targetSubscriptions =
            new Dictionary<ushort, TargetSubscription>();

        private sealed class TargetSubscription
        {
            public ushort TargetPlayerId;
        }

        private sealed class CameraStateSnapshot
        {
            public string SceneName;
            public float ZoomFactor;
            public bool EntryGateKnown;
            public string EntryGateName;
            public int SceneLoadVisualization;
            public bool PreventCameraFadeOut;
            public bool WaitForSceneTransitionCameraFade;
            public bool AlwaysUnloadUnusedAssets;
        }

        protected override string Name
        {
            get { return "HKMP.Spectator"; }
        }

        protected override string Version
        {
            get { return "1.0.0.0"; }
        }

        public override bool NeedsNetwork
        {
            get { return true; }
        }

        public override void Initialize(IServerApi serverApi)
        {
            _api = serverApi;
            SpectatorRoundsIntegration.Initialize();

            _sender = serverApi.NetServer.GetNetworkSender<SpectatorClientPacketId>(this);
            _receiver = serverApi.NetServer.GetNetworkReceiver<SpectatorServerPacketId>(
                this,
                InstantiatePacket);

            _receiver.RegisterPacketHandler<SetSpectatorStatePacket>(
                SpectatorServerPacketId.SetSpectatorState,
                OnSetSpectatorState);

            _receiver.RegisterPacketHandler<TargetInfoRequestPacket>(
                SpectatorServerPacketId.RequestTargetInfo,
                OnTargetInfoRequest);

            _receiver.RegisterPacketHandler<SpectatorCameraStatePacket>(
                SpectatorServerPacketId.CameraState,
                OnCameraState);

            serverApi.ServerManager.PlayerConnectEvent += OnPlayerConnect;
            serverApi.ServerManager.PlayerDisconnectEvent += OnPlayerDisconnect;
            serverApi.ServerManager.PlayerEnterSceneEvent += OnPlayerEnterScene;
            serverApi.ServerManager.PlayerLeaveSceneEvent += OnPlayerLeaveScene;
        }

        private static IPacketData InstantiatePacket(SpectatorServerPacketId packetId)
        {
            switch (packetId)
            {
                case SpectatorServerPacketId.SetSpectatorState:
                    return new SetSpectatorStatePacket();
                case SpectatorServerPacketId.RequestTargetInfo:
                    return new TargetInfoRequestPacket();
                case SpectatorServerPacketId.CameraState:
                    return new SpectatorCameraStatePacket();
                default:
                    return null;
            }
        }

        private void OnSetSpectatorState(
            ushort playerId,
            SetSpectatorStatePacket packet)
        {
            IServerPlayer player = _api.ServerManager.GetPlayer(playerId);
            if (packet == null || player == null)
            {
                return;
            }

            SpectatorMode requestedMode = packet.Mode;
            if (requestedMode != SpectatorMode.Free &&
                requestedMode != SpectatorMode.Round)
            {
                requestedMode = SpectatorMode.None;
            }

            SpectatorMode currentMode;
            if (!_spectators.TryGetValue(playerId, out currentMode))
            {
                currentMode = SpectatorMode.None;
            }

            if (!SpectatorRoundsIntegration.CanChangeSpectatorMode(
                    playerId,
                    currentMode,
                    requestedMode))
            {
                _sender.SendSingleData(
                    SpectatorClientPacketId.StateResponse,
                    new SpectatorStateResponsePacket(
                        packet.RequestId,
                        false,
                        currentMode),
                    playerId);
                return;
            }

            bool modeChanged = currentMode != requestedMode;
            if (requestedMode == SpectatorMode.None)
            {
                _spectators.Remove(playerId);
                _targetSubscriptions.Remove(playerId);
            }
            else
            {
                _spectators[playerId] = requestedMode;
            }

            if (modeChanged)
            {
                _cameraStates.Remove(playerId);
            }

            SpectatorRoundsIntegration.SetExternalSpectatorState(
                playerId,
                requestedMode == SpectatorMode.Free,
                player.Username);

            _sender.BroadcastSingleData(
                SpectatorClientPacketId.PlayerStateChanged,
                new PlayerSpectatorStatePacket(playerId, requestedMode));

            _sender.SendSingleData(
                SpectatorClientPacketId.StateResponse,
                new SpectatorStateResponsePacket(
                    packet.RequestId,
                    true,
                    requestedMode),
                playerId);
        }

        private void OnCameraState(
            ushort playerId,
            SpectatorCameraStatePacket packet)
        {
            if (packet == null)
            {
                return;
            }

            SpectatorMode currentMode;
            if (_spectators.TryGetValue(playerId, out currentMode) &&
                currentMode != SpectatorMode.None)
            {
                return;
            }

            IServerPlayer player = _api.ServerManager.GetPlayer(playerId);
            if (player == null ||
                string.IsNullOrWhiteSpace(packet.SceneName) ||
                string.IsNullOrWhiteSpace(player.CurrentScene) ||
                !string.Equals(
                    packet.SceneName,
                    player.CurrentScene,
                    StringComparison.OrdinalIgnoreCase) ||
                !IsFinite(packet.ZoomFactor))
            {
                return;
            }

            CameraStateSnapshot snapshot = new CameraStateSnapshot
            {
                SceneName = packet.SceneName,
                ZoomFactor = UnityEngine.Mathf.Clamp(packet.ZoomFactor, 0.25f, 2.5f),
                EntryGateKnown = packet.EntryGateKnown,
                EntryGateName = NormalizeEntryGate(packet.EntryGateName),
                SceneLoadVisualization = packet.SceneLoadVisualization,
                PreventCameraFadeOut = packet.PreventCameraFadeOut,
                WaitForSceneTransitionCameraFade = packet.WaitForSceneTransitionCameraFade,
                AlwaysUnloadUnusedAssets = packet.AlwaysUnloadUnusedAssets
            };

            _cameraStates[playerId] = snapshot;
            SendTargetInfoToSubscribers(playerId, snapshot);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static string NormalizeEntryGate(string entryGateName)
        {
            if (string.IsNullOrWhiteSpace(entryGateName))
            {
                return string.Empty;
            }

            string value = entryGateName.Trim();
            return value.Length <= 128 ? value : value.Substring(0, 128);
        }

        private void OnTargetInfoRequest(
            ushort requesterId,
            TargetInfoRequestPacket packet)
        {
            if (packet == null || _api.ServerManager.GetPlayer(requesterId) == null)
            {
                _targetSubscriptions.Remove(requesterId);
                return;
            }

            IServerPlayer target = _api.ServerManager.GetPlayer(packet.TargetPlayerId);
            SpectatorMode targetMode;
            if (target == null ||
                target.Id == requesterId ||
                (_spectators.TryGetValue(packet.TargetPlayerId, out targetMode) &&
                 targetMode != SpectatorMode.None))
            {
                _targetSubscriptions.Remove(requesterId);
                SendTargetInfo(
                    requesterId,
                    new TargetInfoPacket(
                        packet.TargetPlayerId,
                        false,
                        string.Empty));
                return;
            }

            TargetSubscription subscription;
            bool subscriptionChanged =
                !_targetSubscriptions.TryGetValue(requesterId, out subscription) ||
                subscription == null ||
                subscription.TargetPlayerId != target.Id;
            _targetSubscriptions[requesterId] = new TargetSubscription
            {
                TargetPlayerId = target.Id
            };

            CameraStateSnapshot cameraState;
            bool cameraStateAvailable =
                _cameraStates.TryGetValue(target.Id, out cameraState) &&
                cameraState != null &&
                string.Equals(
                    cameraState.SceneName,
                    target.CurrentScene,
                    StringComparison.OrdinalIgnoreCase);

            if (cameraStateAvailable)
            {
                if (subscriptionChanged)
                {
                    SendTargetInfo(
                        requesterId,
                        CreateTargetInfoPacket(target.Id, cameraState));
                }

                return;
            }

            Hkmp.Math.Vector2 targetPosition = target.Position;
            SendTargetInfo(
                requesterId,
                new TargetInfoPacket(
                    target.Id,
                    true,
                    target.CurrentScene,
                    targetPosition != null ? targetPosition.X : float.NaN,
                    targetPosition != null ? targetPosition.Y : float.NaN));
        }

        private void SendTargetInfoToSubscribers(
            ushort targetPlayerId,
            CameraStateSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            List<ushort> subscribers = _targetSubscriptions
                .Where(pair =>
                    pair.Value != null &&
                    pair.Value.TargetPlayerId == targetPlayerId)
                .Select(pair => pair.Key)
                .ToList();

            for (int i = 0; i < subscribers.Count; i++)
            {
                ushort subscriberId = subscribers[i];
                TargetSubscription subscription;
                if (!_targetSubscriptions.TryGetValue(subscriberId, out subscription) ||
                    subscription == null)
                {
                    continue;
                }

                IServerPlayer subscriber = _api.ServerManager.GetPlayer(subscriberId);
                SpectatorMode subscriberMode;
                if (subscriber == null)
                {
                    _targetSubscriptions.Remove(subscriberId);
                    continue;
                }

                if (!_spectators.TryGetValue(subscriberId, out subscriberMode) ||
                    subscriberMode == SpectatorMode.None)
                {
                    _targetSubscriptions.Remove(subscriberId);
                    continue;
                }

                SendTargetInfo(
                    subscriberId,
                    CreateTargetInfoPacket(targetPlayerId, snapshot));
            }
        }

        private TargetInfoPacket CreateTargetInfoPacket(
            ushort targetPlayerId,
            CameraStateSnapshot snapshot)
        {
            IServerPlayer target =
                _api.ServerManager.GetPlayer(targetPlayerId);

            if (target == null)
            {
                return new TargetInfoPacket(
                    targetPlayerId,
                    false,
                    string.Empty);
            }

            Hkmp.Math.Vector2 targetPosition = target.Position;
            float x = targetPosition != null ? targetPosition.X : float.NaN;
            float y = targetPosition != null ? targetPosition.Y : float.NaN;
            string currentScene = target.CurrentScene ?? string.Empty;

            if (!string.Equals(
                    currentScene,
                    snapshot.SceneName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return new TargetInfoPacket(
                    targetPlayerId,
                    true,
                    currentScene,
                    x,
                    y);
            }

            return new TargetInfoPacket(
                targetPlayerId,
                true,
                snapshot.SceneName,
                true,
                snapshot.EntryGateKnown,
                snapshot.ZoomFactor,
                snapshot.EntryGateName,
                x,
                y,
                snapshot.SceneLoadVisualization,
                snapshot.PreventCameraFadeOut,
                snapshot.WaitForSceneTransitionCameraFade,
                snapshot.AlwaysUnloadUnusedAssets);
        }

        private void NotifyTargetUnavailable(ushort targetPlayerId)
        {
            List<ushort> subscribers = _targetSubscriptions
                .Where(pair =>
                    pair.Value != null &&
                    pair.Value.TargetPlayerId == targetPlayerId)
                .Select(pair => pair.Key)
                .ToList();

            for (int i = 0; i < subscribers.Count; i++)
            {
                ushort subscriberId = subscribers[i];
                _targetSubscriptions.Remove(subscriberId);
                if (_api.ServerManager.GetPlayer(subscriberId) == null)
                {
                    continue;
                }

                SendTargetInfo(
                    subscriberId,
                    new TargetInfoPacket(
                        targetPlayerId,
                        false,
                        string.Empty));
            }
        }

        private void SendTargetInfo(ushort playerId, TargetInfoPacket packet)
        {
            _sender.SendSingleData(
                SpectatorClientPacketId.TargetInfo,
                packet,
                playerId);
        }

        private void OnPlayerConnect(IServerPlayer player)
        {
            if (player == null)
            {
                return;
            }

            foreach (KeyValuePair<ushort, SpectatorMode> pair in _spectators)
            {
                if (pair.Value == SpectatorMode.None)
                {
                    continue;
                }

                _sender.SendSingleData(
                    SpectatorClientPacketId.PlayerStateChanged,
                    new PlayerSpectatorStatePacket(pair.Key, pair.Value),
                    player.Id);
            }
        }

        private void OnPlayerEnterScene(IServerPlayer player)
        {
            if (player == null)
            {
                return;
            }

            _cameraStates.Remove(player.Id);
            NotifyTargetSceneChanged(player);
        }

        private void NotifyTargetSceneChanged(IServerPlayer target)
        {
            if (target == null || string.IsNullOrWhiteSpace(target.CurrentScene))
            {
                return;
            }

            List<ushort> subscribers = _targetSubscriptions
                .Where(pair =>
                    pair.Value != null &&
                    pair.Value.TargetPlayerId == target.Id)
                .Select(pair => pair.Key)
                .ToList();

            Hkmp.Math.Vector2 position = target.Position;
            TargetInfoPacket packet = new TargetInfoPacket(
                target.Id,
                true,
                target.CurrentScene,
                position != null ? position.X : float.NaN,
                position != null ? position.Y : float.NaN);

            for (int i = 0; i < subscribers.Count; i++)
            {
                ushort subscriberId = subscribers[i];
                IServerPlayer subscriber = _api.ServerManager.GetPlayer(subscriberId);
                SpectatorMode subscriberMode;

                if (subscriber == null ||
                    !_spectators.TryGetValue(subscriberId, out subscriberMode) ||
                    subscriberMode == SpectatorMode.None)
                {
                    _targetSubscriptions.Remove(subscriberId);
                    continue;
                }

                SendTargetInfo(subscriberId, packet);
            }
        }

        private void OnPlayerLeaveScene(IServerPlayer player)
        {
            if (player != null)
            {
                _cameraStates.Remove(player.Id);
            }
        }

        private void OnPlayerDisconnect(IServerPlayer player)
        {
            if (player == null)
            {
                return;
            }

            _cameraStates.Remove(player.Id);
            _targetSubscriptions.Remove(player.Id);
            NotifyTargetUnavailable(player.Id);

            SpectatorMode mode;
            if (!_spectators.TryGetValue(player.Id, out mode))
            {
                return;
            }

            _spectators.Remove(player.Id);
            SpectatorRoundsIntegration.OnPlayerDisconnected(
                player.Id,
                player.Username);

            _sender.BroadcastSingleData(
                SpectatorClientPacketId.PlayerStateChanged,
                new PlayerSpectatorStatePacket(player.Id, SpectatorMode.None));
        }

    }
}
