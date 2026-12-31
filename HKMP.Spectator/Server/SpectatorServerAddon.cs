using System;
using System.Collections.Generic;
using Hkmp.Api.Server;
using Hkmp.Api.Server.Networking;
using Hkmp.Networking.Packet;
using HKMP.Spectator.Shared;

namespace HKMP.Spectator.Server
{
    internal sealed partial class SpectatorServerAddon : ServerAddon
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
        private readonly List<ushort> _subscriberBuffer = new List<ushort>();
        private readonly Dictionary<ushort, DateTime> _lastRosterRequestAt =
            new Dictionary<ushort, DateTime>();

        private sealed class TargetSubscription
        {
            public ushort TargetPlayerId;
        }

        private struct CameraStateSnapshot
        {
            public string SceneName;
            public float ZoomFactor;
            public bool EntryGateKnown;
            public string EntryGateName;
            public int SceneLoadVisualization;
            public bool PreventCameraFadeOut;
            public bool WaitForSceneTransitionCameraFade;
            public bool AlwaysUnloadUnusedAssets;
            public bool StatsAvailable;
            public int Health;
            public int MaxHealth;
            public int BlueHealth;
            public bool Joni;
            public bool SpellTwister;
            public int Soul;
            public int MaxSoul;
        }

        protected override string Name
        {
            get { return "HKMP.Spectator"; }
        }

        protected override string Version
        {
            get { return Spectator.ReleaseVersion; }
        }

        public override bool NeedsNetwork
        {
            get { return true; }
        }

        public override void Initialize(IServerApi serverApi)
        {
            if (_api != null)
            {
                if (ReferenceEquals(_api, serverApi)) return;
                DetachServer();
            }
            _api = serverApi;
            _localServer = this;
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

            _receiver.RegisterPacketHandler<RequestViewerRosterPacket>(
                SpectatorServerPacketId.RequestViewerRoster,
                OnRequestViewerRoster);

            _receiver.RegisterPacketHandler<EnemyFramePacket>(SpectatorServerPacketId.EnemyFrame, OnEnemyFrame);
            _receiver.RegisterPacketHandler<ServerPolicyRequestPacket>(
                SpectatorServerPacketId.RequestPolicy, OnPolicyRequest);

            serverApi.ServerManager.PlayerConnectEvent += OnPlayerConnect;
            serverApi.ServerManager.PlayerDisconnectEvent += OnPlayerDisconnect;
            serverApi.ServerManager.PlayerEnterSceneEvent += OnPlayerEnterScene;
            serverApi.ServerManager.PlayerLeaveSceneEvent += OnPlayerLeaveScene;
        }

        private void DetachServer()
        {
            if (_localServer == this) _localServer = null;
            var manager = _api.ServerManager;
            manager.PlayerConnectEvent -= OnPlayerConnect;
            manager.PlayerDisconnectEvent -= OnPlayerDisconnect;
            manager.PlayerEnterSceneEvent -= OnPlayerEnterScene;
            manager.PlayerLeaveSceneEvent -= OnPlayerLeaveScene;
            foreach (SpectatorServerPacketId id in Enum.GetValues(typeof(SpectatorServerPacketId)))
                _receiver.DeregisterPacketHandler(id);
            foreach (ushort id in _spectators.Keys)
                SpectatorRoundsIntegration.OnPlayerDisconnected(id, null);
            _spectators.Clear();
            _targetSubscriptions.Clear();
            _cameraStates.Clear();
            _lastEnemyFrame.Clear();
            _lastRosterRequestAt.Clear();
            _subscriberBuffer.Clear();
        }

        private static IPacketData InstantiatePacket(SpectatorServerPacketId packetId)
        {
            switch (packetId)
            {
                case SpectatorServerPacketId.SetSpectatorState:
                    return new SetSpectatorStatePacket();
                case SpectatorServerPacketId.RequestTargetInfo:
                    return new TargetInfoRequestPacket();
                case SpectatorServerPacketId.EnemyFrame:
                    return new EnemyFramePacket();
                case SpectatorServerPacketId.CameraState:
                    return new SpectatorCameraStatePacket();
                case SpectatorServerPacketId.RequestViewerRoster:
                    return new RequestViewerRosterPacket();
                case SpectatorServerPacketId.RequestPolicy:
                    return new ServerPolicyRequestPacket();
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

            if (!AllowsSpectatorChange(currentMode, requestedMode) ||
                !SpectatorRoundsIntegration.CanChangeSpectatorMode(
                    playerId,
                    currentMode,
                    requestedMode,
                    ExitLocked))
            {
                SendPolicy(playerId);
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
            ushort previousTargetId = ushort.MaxValue;
            TargetSubscription previousSubscription;
            if (_targetSubscriptions.TryGetValue(playerId, out previousSubscription) &&
                previousSubscription != null)
            {
                previousTargetId = previousSubscription.TargetPlayerId;
            }

            if (requestedMode == SpectatorMode.None)
            {
                _spectators.Remove(playerId);
                _targetSubscriptions.Remove(playerId);
            }
            else
            {
                _spectators[playerId] = requestedMode;
            }

            if (previousTargetId != ushort.MaxValue)
            {
                BroadcastViewerCount(previousTargetId);
            }

            if (currentMode == SpectatorMode.None && requestedMode != SpectatorMode.None)
            {
                NotifyTargetUnavailable(playerId);
                BroadcastViewerCount(playerId);
            }

            if (modeChanged)
            {
                _cameraStates.Remove(playerId);
                BroadcastGlobalSpectatorCount();
            }

            SpectatorRoundsIntegration.SetSpectatorState(
                playerId,
                requestedMode,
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
            SendPolicy(player.Id);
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
            HashSet<ushort> targets = new HashSet<ushort>();
            foreach (TargetSubscription subscription in _targetSubscriptions.Values)
            {
                if (subscription != null)
                {
                    targets.Add(subscription.TargetPlayerId);
                }
            }
            foreach (ushort targetId in targets)
            {
                _sender.SendSingleData(
                    SpectatorClientPacketId.ViewerCount,
                    new SpectatorViewerCountPacket(targetId, GetViewerCount(targetId)),
                    player.Id);
            }
            _sender.SendSingleData(
                SpectatorClientPacketId.ViewerCount,
                new SpectatorViewerCountPacket(ushort.MaxValue, GetActiveSpectatorCount()),
                player.Id);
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
            var subscribers = CollectSubscribers(target.Id);
            if (subscribers.Count == 0) return;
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
                    RemoveSubscription(subscriberId);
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
            _lastRosterRequestAt.Remove(player.Id);
            _lastEnemyFrame.Remove(player.Id);
            RemoveSubscription(player.Id);
            NotifyTargetUnavailable(player.Id);
            BroadcastViewerCount(player.Id);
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
            BroadcastGlobalSpectatorCount();
        }
    }
}
