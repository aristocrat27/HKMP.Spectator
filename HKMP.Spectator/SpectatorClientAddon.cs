using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Hkmp.Api.Client;
using Hkmp.Api.Client.Networking;
using Hkmp.Networking.Packet;
using HKMP.Spectator.Networking;
using Modding;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed class SpectatorClientAddon : ClientAddon
    {
        private static SpectatorClientAddon _instance;

        private IClientApi _api;
        private IClientAddonNetworkSender<SpectatorServerPacketId> _sender;
        private SpectatorController _controller;

        private readonly Dictionary<ushort, SpectatorMode> _spectatorModes =
            new Dictionary<ushort, SpectatorMode>();

        private readonly Dictionary<ushort, RemoteVisualState> _hiddenRemotePlayers =
            new Dictionary<ushort, RemoteVisualState>();

        private uint _pendingDeathSpectateRound;
        private static bool _roundExitPolicyWarningLogged;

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

        public override void Initialize(IClientApi clientApi)
        {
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

            clientApi.ClientManager.PlayerConnectEvent += OnPlayerConnect;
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
        }

        private static IPacketData InstantiatePacket(SpectatorClientPacketId packetId)
        {
            switch (packetId)
            {
                case SpectatorClientPacketId.PlayerStateChanged:
                    return new PlayerSpectatorStatePacket();
                case SpectatorClientPacketId.TargetInfo:
                    return new TargetInfoPacket();
                case SpectatorClientPacketId.StateResponse:
                    return new SpectatorStateResponsePacket();
                default:
                    return null;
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


        public static void EnsureRoundExitPolicy(SpectatorMode mode)
        {
            try
            {
                Type blockerType = Type.GetType(
                    "HKMP.Rounds.Client.RoundRoomExitBlocker, HKMP.Rounds",
                    false);
                if (blockerType == null)
                {
                    return;
                }

                string methodName = mode == SpectatorMode.None
                    ? "BlockCurrentRoom"
                    : "Release";

                MethodInfo method = blockerType.GetMethod(
                    methodName,
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    Type.EmptyTypes,
                    null);
                if (method == null)
                {
                    if (!_roundExitPolicyWarningLogged)
                    {
                        _roundExitPolicyWarningLogged = true;
                        Modding.Logger.LogError(
                            "[HKMP.Spectator] Could not locate HKMP.Rounds room-exit method " +
                            methodName + ".");
                    }

                    return;
                }

                method.Invoke(null, null);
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

            if (mode == SpectatorMode.None)
            {
                _spectatorModes.Remove(packet.PlayerId);
            }
            else
            {
                _spectatorModes[packet.PlayerId] = mode;
            }

            ApplyRemoteSpectatorState(packet.PlayerId, mode != SpectatorMode.None);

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

            _spectatorModes.Remove(player.Id);
            RestoreRemoteVisuals(player.Id);

            if (_controller != null)
            {
                _controller.OnRemoteSpectatorStateChanged(player.Id, false);
            }
        }

        private bool IsRemoteSpectator(ushort playerId)
        {
            SpectatorMode mode;
            return _spectatorModes.TryGetValue(playerId, out mode) &&
                   mode != SpectatorMode.None;
        }

        private void ApplyRemoteSpectatorState(
            ushort playerId,
            bool isSpectating)
        {
            IClientPlayer player = _api.ClientManager.GetPlayer(playerId);
            if (player == null || player.PlayerContainer == null)
            {
                return;
            }

            if (!isSpectating)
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

        private void OnBeforePlayerDead()
        {
            if (_controller == null ||
                !IsRoundActive() ||
                _controller.IsExternalSpectator ||
                _controller.IsRoundDeathSpectator)
            {
                return;
            }

            uint roundId = GetCurrentRoundId();
            if (roundId == 0 || _pendingDeathSpectateRound == roundId)
            {
                return;
            }

            ushort targetPlayerId = ushort.MaxValue;
            TryGetLastAttacker(out targetPlayerId);
            _pendingDeathSpectateRound = roundId;

            if (GameManager.instance != null)
            {
                GameManager.instance.StartCoroutine(
                    EnterRoundSpectatingAfterDeath(roundId, targetPlayerId));
            }
            else if (HeroController.instance != null)
            {
                HeroController.instance.StartCoroutine(
                    EnterRoundSpectatingAfterDeath(roundId, targetPlayerId));
            }
            else
            {
                _pendingDeathSpectateRound = 0;
            }
        }

        private IEnumerator EnterRoundSpectatingAfterDeath(
            uint roundId,
            ushort targetPlayerId)
        {
            yield return null;
            yield return new WaitForSecondsRealtime(0.12f);

            if (IsRoundActive() &&
                GetCurrentRoundId() == roundId &&
                _controller != null &&
                !_controller.IsExternalSpectator &&
                !_controller.IsRoundDeathSpectator)
            {
                _controller.EnterRoundSpectating(targetPlayerId);
            }

            if (_pendingDeathSpectateRound == roundId)
            {
                _pendingDeathSpectateRound = 0;
            }
        }

        public static bool IsRoundActive()
        {
            try
            {
                Type type = Type.GetType(
                    "HKMP.Rounds.Client.RoundClientManager, HKMP.Rounds",
                    false);
                if (type == null)
                {
                    return false;
                }

                PropertyInfo property = type.GetProperty(
                    "IsRoundActive",
                    BindingFlags.Public | BindingFlags.Static);
                return property != null &&
                       property.PropertyType == typeof(bool) &&
                       (bool)property.GetValue(null, null);
            }
            catch
            {
                return false;
            }
        }

        private static uint GetCurrentRoundId()
        {
            try
            {
                Type type = Type.GetType(
                    "HKMP.Rounds.Client.RoundClientManager, HKMP.Rounds",
                    false);
                if (type == null)
                {
                    return 0;
                }

                PropertyInfo property = type.GetProperty(
                    "CurrentRoundId",
                    BindingFlags.Public | BindingFlags.Static);
                if (property == null || property.PropertyType != typeof(uint))
                {
                    return 0;
                }

                return (uint)property.GetValue(null, null);
            }
            catch
            {
                return 0;
            }
        }

        private static bool TryGetLastAttacker(out ushort playerId)
        {
            playerId = ushort.MaxValue;
            try
            {
                Type type = Type.GetType(
                    "HKMP.Rounds.Client.Combat.LastAttackerTracker, HKMP.Rounds",
                    false);
                if (type == null)
                {
                    return false;
                }

                MethodInfo method = type.GetMethod(
                    "TryGetLastAttacker",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(ushort).MakeByRefType() },
                    null);
                if (method == null || method.ReturnType != typeof(bool))
                {
                    return false;
                }

                object[] arguments = { (ushort)0 };
                bool found = (bool)method.Invoke(null, arguments);
                if (found && arguments[0] is ushort)
                {
                    playerId = (ushort)arguments[0];
                    return true;
                }
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not read the last attacker from HKMP.Rounds: " +
                    exception.Message);
            }

            playerId = ushort.MaxValue;
            return false;
        }

        public static bool IsRoundPlayerDead(ushort playerId)
        {
            try
            {
                Type type = Type.GetType(
                    "HKMP.Rounds.Client.RoundClientManager, HKMP.Rounds",
                    false);
                if (type == null)
                {
                    return false;
                }

                MethodInfo method = type.GetMethod(
                    "IsPlayerDead",
                    BindingFlags.Public | BindingFlags.Static);
                if (method == null)
                {
                    return false;
                }

                object value = method.Invoke(null, new object[] { playerId });
                return value is bool && (bool)value;
            }
            catch
            {
                return false;
            }
        }

        public static void EnterRoundSpectating(ushort targetPlayerId)
        {
            if (_instance != null && _instance._controller != null)
            {
                _instance._controller.EnterRoundSpectating(targetPlayerId);
            }
        }

        public static void OnRoundEnded()
        {
            if (_instance != null)
            {
                _instance._pendingDeathSpectateRound = 0;
                if (_instance._controller != null)
                {
                    _instance._controller.OnRoundEnded();
                }
            }
        }

        private sealed class RemoteVisualState
        {
            public readonly GameObject Container;

            private readonly Renderer[] _renderers;
            private readonly bool[] _rendererStates;
            private readonly Collider2D[] _colliders;
            private readonly bool[] _colliderStates;
            private readonly GameObject[] _nameplateObjects;
            private readonly bool[] _nameplateActiveStates;

            public RemoteVisualState(GameObject container)
            {
                Container = container;
                _renderers = container.GetComponentsInChildren<Renderer>(true);
                _rendererStates = _renderers
                    .Select(x => x != null && x.enabled)
                    .ToArray();
                _colliders = container.GetComponentsInChildren<Collider2D>(true);
                _colliderStates = _colliders
                    .Select(x => x != null && x.enabled)
                    .ToArray();

                _nameplateObjects = container.GetComponentsInChildren<Transform>(true)
                    .Where(transform => transform != null && IsNameplateObjectName(transform.name))
                    .Select(transform => transform.gameObject)
                    .Distinct()
                    .ToArray();
                _nameplateActiveStates = _nameplateObjects
                    .Select(gameObject => gameObject != null && gameObject.activeSelf)
                    .ToArray();
            }

            private static bool IsNameplateObjectName(string name)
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

            public void Suppress()
            {
                for (int i = 0; i < _renderers.Length; i++)
                {
                    if (_renderers[i] != null)
                    {
                        _renderers[i].enabled = false;
                    }
                }

                for (int i = 0; i < _colliders.Length; i++)
                {
                    if (_colliders[i] != null)
                    {
                        _colliders[i].enabled = false;
                    }
                }

                for (int i = 0; i < _nameplateObjects.Length; i++)
                {
                    if (_nameplateObjects[i] != null)
                    {
                        _nameplateObjects[i].SetActive(false);
                    }
                }
            }

            public void Restore()
            {
                for (int i = 0; i < _renderers.Length; i++)
                {
                    if (_renderers[i] != null)
                    {
                        _renderers[i].enabled = _rendererStates[i];
                    }
                }

                for (int i = 0; i < _colliders.Length; i++)
                {
                    if (_colliders[i] != null)
                    {
                        _colliders[i].enabled = _colliderStates[i];
                    }
                }

                for (int i = 0; i < _nameplateObjects.Length; i++)
                {
                    if (_nameplateObjects[i] != null)
                    {
                        _nameplateObjects[i].SetActive(_nameplateActiveStates[i]);
                    }
                }
            }
        }
    }
}
