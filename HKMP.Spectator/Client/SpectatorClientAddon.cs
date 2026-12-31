using System;
using System.Collections.Generic;
using System.Reflection;
using Hkmp.Api.Client;
using Hkmp.Api.Client.Networking;
using Hkmp.Networking.Packet;
using HKMP.Spectator.Shared;
using Modding;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorClientAddon : ClientAddon
    {
        private static SpectatorClientAddon _instance;

        private IClientApi _api;
        private IClientAddonNetworkSender<SpectatorServerPacketId> _sender;
        private SpectatorController _controller;
        private IClientAddonNetworkReceiver<SpectatorClientPacketId> _receiver;
        private volatile bool _captureRequested;
        internal static bool CaptureRequested => _instance?._captureRequested == true;
        private volatile ServerPolicyPacket _policy;
        internal static ServerPolicyPacket Policy => _instance?._policy;
        internal static bool ExitLocked => Policy?.Locked == true;
        internal static bool AllowTargetHud => Policy?.AllowTargetHud == true;
        internal static bool Connected => _instance?.IsNetClientConnected() == true;

        private readonly Dictionary<ushort, SpectatorMode> _spectatorModes =
            new Dictionary<ushort, SpectatorMode>();
        private readonly object _spectatorModesSync = new object();
        private readonly Dictionary<ushort, bool> _pendingRemoteVisualUpdates =
            new Dictionary<ushort, bool>();

        private readonly Dictionary<ushort, RemoteVisualState> _hiddenRemotePlayers =
            new Dictionary<ushort, RemoteVisualState>();
        private readonly Dictionary<ushort, int> _viewerCounts =
            new Dictionary<ushort, int>();
        private readonly object _viewerCountsSync = new object();
        private readonly List<KeyValuePair<ushort, bool>> _pendingVisuals = new();
        private readonly List<KeyValuePair<ushort, SpectatorMode>> _activeVisuals = new();
        private float _nextRemoteVisualRefreshAt;

        private uint _pendingDeathSpectateRound;
        private uint _suppressedDeathRound;
        private bool _suppressedDeathEntryAccepted;
        private bool _suppressedDeathEntryResolved;
        private bool _suppressedDeathRestored;
        private static MethodInfo _beforePlayerDeadHookMethod;
        private static bool _roundExitPolicyWarningLogged;
        private static Type _roundManagerType;
        private static Func<bool> _isRoundActive;
        private static bool _lastKnownRoundActive;
        private static bool _hasLastKnownRoundActive;
        private static float _nextRoundStateWarningAt;
        private static Func<uint> _getCurrentRoundId;
        private static Func<ushort, bool> _isPlayerDead;
        private static TryGetLastAttackerDelegate _tryGetLastAttacker;
        private static float _nextRoundApiResolveAt;

        private delegate bool TryGetLastAttackerDelegate(out ushort playerId);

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

        public override void Initialize(IClientApi clientApi)
        {
            if (_api != null || _instance != null) return;
            _instance = this;
            _api = clientApi;

            _sender = clientApi.NetClient.GetNetworkSender<SpectatorServerPacketId>(this);

            IClientAddonNetworkReceiver<SpectatorClientPacketId> receiver =
                clientApi.NetClient.GetNetworkReceiver<SpectatorClientPacketId>(
                    this,
                    InstantiatePacket);

            receiver.RegisterPacketHandler<PlayerSpectatorStatePacket>(
                SpectatorClientPacketId.PlayerStateChanged,
                OnPlayerSpectatorStateChanged);

            receiver.RegisterPacketHandler<TargetInfoPacket>(
                SpectatorClientPacketId.TargetInfo,
                OnTargetInfoReceived);

            receiver.RegisterPacketHandler<SpectatorStateResponsePacket>(
                SpectatorClientPacketId.StateResponse,
                OnSpectatorStateResponse);

            receiver.RegisterPacketHandler<SpectatorRosterPacket>(
                SpectatorClientPacketId.ViewerRoster,
                OnSpectatorRosterReceived);

            receiver.RegisterPacketHandler<SpectatorViewerCountPacket>(
                SpectatorClientPacketId.ViewerCount,
                OnViewerCountReceived);

            _receiver = receiver;
            receiver.RegisterPacketHandler<CapturePacket>(SpectatorClientPacketId.Capture,
                packet => _captureRequested = packet?.Enabled == true);
            receiver.RegisterPacketHandler<EnemyFramePacket>(SpectatorClientPacketId.EnemyFrame,
                packet => _controller?.Enemies.Receive(packet));
            receiver.RegisterPacketHandler<ServerPolicyPacket>(SpectatorClientPacketId.Policy,
                packet => _policy = packet);

            clientApi.ClientManager.ConnectEvent += OnClientConnected;
            clientApi.ClientManager.PlayerConnectEvent += OnPlayerConnect;
            clientApi.ClientManager.DisconnectEvent += OnClientDisconnected;
            clientApi.ClientManager.PlayerDisconnectEvent += OnPlayerDisconnect;
            clientApi.ClientManager.PlayerEnterSceneEvent += OnPlayerEnterScene;
            clientApi.ClientManager.PlayerLeaveSceneEvent += OnPlayerLeaveScene;
            ModHooks.BeforePlayerDeadHook += OnBeforePlayerDead;

            GameObject controllerObject = new GameObject("[HKMP.Spectator] Controller");
            UnityEngine.Object.DontDestroyOnLoad(controllerObject);
            _controller = controllerObject.AddComponent<SpectatorController>();
            _controller.Initialize(
                clientApi,
                SendSpectatorState,
                SendCameraState,
                RequestTargetInfo,
                IsRemoteSpectator);
            HKMP.Spectator.API.SpectatorAPI.BindController(_controller);
            SpectatorChatInputHook.EnsureInstalled(_controller);
            Modding.Logger.Log(
                "[HKMP.Spectator] Client-side chat hook initialization requested.");

            foreach (IClientPlayer player in clientApi.ClientManager.Players)
            {
                if (player != null)
                {
                    ApplyRemoteSpectatorState(player.Id, IsRemoteSpectator(player.Id));
                }
            }

            if (IsNetClientConnected())
            {
                OnClientConnected();
            }
        }

        private static IPacketData InstantiatePacket(SpectatorClientPacketId packetId)
        {
            switch (packetId)
            {
                case SpectatorClientPacketId.PlayerStateChanged:
                    return new PlayerSpectatorStatePacket();
                case SpectatorClientPacketId.Capture:
                    return new CapturePacket();
                case SpectatorClientPacketId.EnemyFrame:
                    return new EnemyFramePacket();
                case SpectatorClientPacketId.TargetInfo:
                    return new TargetInfoPacket();
                case SpectatorClientPacketId.StateResponse:
                    return new SpectatorStateResponsePacket();
                case SpectatorClientPacketId.ViewerRoster:
                    return new SpectatorRosterPacket();
                case SpectatorClientPacketId.ViewerCount:
                    return new SpectatorViewerCountPacket();
                case SpectatorClientPacketId.Policy:
                    return new ServerPolicyPacket();
                default:
                    return null;
            }
        }

        public static int GetViewerCount(ushort playerId)
        {
            SpectatorClientAddon instance = _instance;
            if (instance == null)
            {
                return 0;
            }

            lock (instance._viewerCountsSync)
            {
                int count;
                return instance._viewerCounts.TryGetValue(playerId, out count) ? count : 0;
            }
        }

        public static void RequestViewerRoster(ushort targetPlayerId, bool allSpectators)
        {
            SpectatorClientAddon instance = _instance;
            if (instance == null || !instance.IsNetClientConnected())
            {
                return;
            }

            try
            {
                instance._sender.SendSingleData(
                    SpectatorServerPacketId.RequestViewerRoster,
                    new RequestViewerRosterPacket(targetPlayerId, allSpectators));
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Failed to request spectator roster: " + exception.Message);
            }
        }

        internal static void RequestPolicy(ServerPolicyAction action)
        {
            var instance = _instance;
            if (instance == null || !instance.IsNetClientConnected() ||
                (action != ServerPolicyAction.Query && instance._policy?.CanManage != true)) return;
            try
            {
                instance._sender.SendSingleData(SpectatorServerPacketId.RequestPolicy,
                    new ServerPolicyRequestPacket { Action = action });
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError("[HKMP.Spectator] Server policy request failed: " + ex.Message);
            }
        }

        private void OnSpectatorRosterReceived(SpectatorRosterPacket packet)
        {
            if (_controller != null && packet != null)
            {
                _controller.OnSpectatorRosterReceived(packet);
            }
        }

        private void OnViewerCountReceived(SpectatorViewerCountPacket packet)
        {
            if (packet == null)
            {
                return;
            }

            lock (_viewerCountsSync)
            {
                _viewerCounts[packet.TargetPlayerId] = packet.ViewerCount;
            }
        }

        private bool IsNetClientConnected()
        {
            try
            {
                return _api != null &&
                       _api.NetClient != null &&
                       _api.NetClient.IsConnected;
            }
            catch
            {
                return false;
            }
        }

        private void SendSpectatorState(SpectatorMode mode, uint requestId)
        {
            if (!IsNetClientConnected())
            {
                return;
            }

            try
            {
                _sender.SendSingleData(
                    SpectatorServerPacketId.SetSpectatorState,
                    new SetSpectatorStatePacket(mode, requestId));
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Failed to send spectator state: " + ex.Message);
            }
        }

        internal static void SendEnemyFrame(EnemyFramePacket frame)
        {
            var client = _instance;
            if (client != null && client._captureRequested && client.IsNetClientConnected())
                client._sender.SendSingleData(SpectatorServerPacketId.EnemyFrame, frame);
        }

        internal static void Detach(SpectatorController controller)
        {
            var client = _instance;
            if (client == null || !ReferenceEquals(controller, client._controller)) return;
            _instance = null;
            var manager = client._api.ClientManager;
            manager.ConnectEvent -= client.OnClientConnected;
            manager.PlayerConnectEvent -= client.OnPlayerConnect;
            manager.DisconnectEvent -= client.OnClientDisconnected;
            manager.PlayerDisconnectEvent -= client.OnPlayerDisconnect;
            manager.PlayerEnterSceneEvent -= client.OnPlayerEnterScene;
            manager.PlayerLeaveSceneEvent -= client.OnPlayerLeaveScene;
            ModHooks.BeforePlayerDeadHook -= client.OnBeforePlayerDead;
            foreach (SpectatorClientPacketId id in Enum.GetValues(typeof(SpectatorClientPacketId)))
                client._receiver.DeregisterPacketHandler(id);
            client.OnClientDisconnected();
            client._controller = null;
            client._api = null;
        }

        private void SendCameraState(SpectatorCameraStatePacket packet)
        {
            if (packet == null || !IsNetClientConnected())
            {
                return;
            }

            try
            {
                _sender.SendSingleData(
                    SpectatorServerPacketId.CameraState,
                    packet);
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Failed to send camera state: " + ex.Message);
            }
        }

        private void OnSpectatorStateResponse(SpectatorStateResponsePacket packet)
        {
            if (packet == null)
            {
                return;
            }
            EnsureRoundExitPolicy(packet.CurrentMode);
            if (_controller != null)
            {
                _controller.OnSpectatorStateResponse(packet);
            }
        }

        private static Action _blockRoom;
        private static Action _releaseRoom;
        private static float _nextRoomApiLookup;

        private static Action ResolveRoomAction(Type type, string name)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            return method == null ? null : (Action)Delegate.CreateDelegate(typeof(Action), method, false);
        }

        public static void EnsureRoundExitPolicy(SpectatorMode mode)
        {
            try
            {
                if (_blockRoom == null || _releaseRoom == null)
                {
                    if (Time.unscaledTime < _nextRoomApiLookup) return;
                    _nextRoomApiLookup = Time.unscaledTime + 5f;
                    var type = Type.GetType("HKMP.Rounds.Client.RoundRoomExitBlocker, HKMP.Rounds", false);
                    if (type == null) return;
                    _blockRoom = ResolveRoomAction(type, "BlockCurrentRoom");
                    _releaseRoom = ResolveRoomAction(type, "Release");
                }
                bool known = TryGetRoundActive(out bool active) || _hasLastKnownRoundActive;
                var action = mode == SpectatorMode.None && (!known || active) ? _blockRoom : _releaseRoom;
                action?.Invoke();
            }
            catch (Exception exception)
            {
                if (!_roundExitPolicyWarningLogged)
                {
                    _roundExitPolicyWarningLogged = true;
                    Modding.Logger.LogError(
                        "[HKMP.Spectator] Failed to update HKMP.Rounds room-exit policy: " +
                        (exception.InnerException ?? exception));
                }
            }
        }

        private void RequestTargetInfo(ushort targetPlayerId)
        {
            if (!IsNetClientConnected())
            {
                return;
            }
            try
            {
                _sender.SendSingleData(
                    SpectatorServerPacketId.RequestTargetInfo,
                    new TargetInfoRequestPacket(targetPlayerId));
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Failed to request target info: " + ex.Message);
            }
        }

        private void OnPlayerSpectatorStateChanged(PlayerSpectatorStatePacket packet)
        {
            if (packet == null)
            {
                return;
            }
            SpectatorMode mode = packet.Mode;
            if (mode != SpectatorMode.Free && mode != SpectatorMode.Round)
            {
                mode = SpectatorMode.None;
            }
            lock (_spectatorModesSync)
            {
                if (mode == SpectatorMode.None)
                {
                    _spectatorModes.Remove(packet.PlayerId);
                }
                else
                {
                    _spectatorModes[packet.PlayerId] = mode;
                }
                _pendingRemoteVisualUpdates[packet.PlayerId] = mode != SpectatorMode.None;
            }
            HKMP.Spectator.API.SpectatorAPI.PublishRemotePlayerState(packet.PlayerId, mode);
            if (_controller != null)
            {
                _controller.OnRemoteSpectatorStateChanged(
                    packet.PlayerId,
                    mode != SpectatorMode.None);
            }
        }

        private void OnTargetInfoReceived(TargetInfoPacket packet)
        {
            if (_controller != null && packet != null)
            {
                _controller.OnTargetInfoReceived(packet);
            }
        }

        private void OnClientConnected()
        {
            RequestPolicy(ServerPolicyAction.Query);
        }

        private void OnClientDisconnected()
        {
            _policy = null;
            _captureRequested = false;
            List<ushort> playerIds;
            lock (_spectatorModesSync)
            {
                playerIds = new List<ushort>(_spectatorModes.Keys);
                _spectatorModes.Clear();
                _pendingRemoteVisualUpdates.Clear();
            }
            for (int i = 0; i < playerIds.Count; i++)
            {
                HKMP.Spectator.API.SpectatorAPI.RemoveRemotePlayer(playerIds[i]);
            }
            List<ushort> visualPlayerIds = new List<ushort>(_hiddenRemotePlayers.Keys);
            for (int i = 0; i < visualPlayerIds.Count; i++)
            {
                RestoreRemoteVisuals(visualPlayerIds[i]);
            }
            _hiddenRemotePlayers.Clear();
            lock (_viewerCountsSync)
            {
                _viewerCounts.Clear();
            }
            if (_controller != null)
            {
                _controller.OnClientDisconnected();
            }
        }

        private void OnPlayerConnect(IClientPlayer player)
        {
            if (player != null)
            {
                ApplyRemoteSpectatorState(player.Id, IsRemoteSpectator(player.Id));
            }
        }

        private void OnPlayerEnterScene(IClientPlayer player)
        {
            if (player != null)
            {
                ApplyRemoteSpectatorState(player.Id, IsRemoteSpectator(player.Id));
            }
        }

        private void OnPlayerLeaveScene(IClientPlayer player)
        {
            if (player != null)
            {
                RestoreRemoteVisuals(player.Id);
            }
        }

        private void OnPlayerDisconnect(IClientPlayer player)
        {
            if (player == null)
            {
                return;
            }
            lock (_spectatorModesSync)
            {
                _spectatorModes.Remove(player.Id);
                _pendingRemoteVisualUpdates.Remove(player.Id);
            }
            lock (_viewerCountsSync)
            {
                _viewerCounts.Remove(player.Id);
            }
            HKMP.Spectator.API.SpectatorAPI.RemoveRemotePlayer(player.Id);
            RestoreRemoteVisuals(player.Id);
            if (_controller != null)
            {
                _controller.QueueDisconnectedPlayer(player.Id);
            }
        }

        private bool IsRemoteSpectator(ushort playerId)
        {
            lock (_spectatorModesSync)
            {
                SpectatorMode mode;
                return _spectatorModes.TryGetValue(playerId, out mode) &&
                mode != SpectatorMode.None;
            }
        }

        internal static bool IsRemotePlayerVisual(Transform source)
        {
            var manager = _instance?._api?.ClientManager;
            if (manager == null) return false;
            foreach (var player in manager.Players)
            {
                var container = player?.PlayerContainer;
                if (container != null && source.IsChildOf(container.transform)) return true;
            }
            return false;
        }

        private static bool IsRemoteContainer(GameObject container)
        {
            if (container == null) return false;
            var hero = HeroController.instance;
            return hero == null || (!hero.transform.IsChildOf(container.transform) &&
                                    !container.transform.IsChildOf(hero.transform));
        }

        public static void MaintainRemoteSpectatorVisuals()
        {
            SpectatorClientAddon instance = _instance;
            if (instance == null || instance._api == null ||
                instance._api.ClientManager == null)
            {
                return;
            }
            bool refreshActiveVisuals =
                Time.unscaledTime >= instance._nextRemoteVisualRefreshAt;
            List<KeyValuePair<ushort, bool>> pendingUpdates = null;
            List<KeyValuePair<ushort, SpectatorMode>> activeModes = null;
            lock (instance._spectatorModesSync)
            {
                if (instance._pendingRemoteVisualUpdates.Count > 0)
                {
                    pendingUpdates = instance._pendingVisuals;
                    pendingUpdates.Clear();
                    foreach (var item in instance._pendingRemoteVisualUpdates) pendingUpdates.Add(item);
                    instance._pendingRemoteVisualUpdates.Clear();
                }
                if (refreshActiveVisuals)
                {
                    activeModes = instance._activeVisuals;
                    activeModes.Clear();
                    foreach (var item in instance._spectatorModes) activeModes.Add(item);
                }
            }
            if (pendingUpdates != null)
            {
                for (int i = 0; i < pendingUpdates.Count; i++)
                {
                    instance.ApplyRemoteSpectatorState(
                        pendingUpdates[i].Key,
                        pendingUpdates[i].Value);
                }
            }
            if (activeModes == null)
            {
                return;
            }
            instance._nextRemoteVisualRefreshAt = Time.unscaledTime + 0.25f;
            for (int i = 0; i < activeModes.Count; i++)
            {
                KeyValuePair<ushort, SpectatorMode> entry = activeModes[i];
                if (entry.Value == SpectatorMode.None)
                {
                    continue;
                }
                IClientPlayer player = instance._api.ClientManager.GetPlayer(entry.Key);
                if (player == null || !player.IsInLocalScene || !IsRemoteContainer(player.PlayerContainer))
                {
                    instance.RestoreRemoteVisuals(entry.Key);
                    continue;
                }
                RemoteVisualState state;
                if (instance._hiddenRemotePlayers.TryGetValue(entry.Key, out state) &&
                    state.Container == player.PlayerContainer)
                {
                    state.Suppress();
                    continue;
                }
                instance.RestoreRemoteVisuals(entry.Key);
                state = new RemoteVisualState(player.PlayerContainer);
                state.Suppress();
                instance._hiddenRemotePlayers[entry.Key] = state;
            }
        }

        private void ApplyRemoteSpectatorState(
            ushort playerId,
            bool isSpectating)
        {
            IClientPlayer player = isSpectating ? _api.ClientManager.GetPlayer(playerId) : null;
            if (player == null || !IsRemoteContainer(player.PlayerContainer))
            {
                RestoreRemoteVisuals(playerId);
                return;
            }
            RemoteVisualState existing;
            if (_hiddenRemotePlayers.TryGetValue(playerId, out existing) &&
                existing.Container == player.PlayerContainer)
            {
                existing.Suppress();
                return;
            }
            RestoreRemoteVisuals(playerId);
            RemoteVisualState state = new RemoteVisualState(player.PlayerContainer);
            state.Suppress();
            _hiddenRemotePlayers[playerId] = state;
        }

        private void RestoreRemoteVisuals(ushort playerId)
        {
            RemoteVisualState state;
            if (!_hiddenRemotePlayers.TryGetValue(playerId, out state))
            {
                return;
            }
            _hiddenRemotePlayers.Remove(playerId);
            if (state != null)
            {
                state.Restore();
            }
        }
    }
}
