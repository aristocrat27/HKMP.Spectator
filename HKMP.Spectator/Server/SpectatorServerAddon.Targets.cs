using System;
using System.Collections.Generic;
using Hkmp.Api.Server;
using HKMP.Spectator.Shared;

namespace HKMP.Spectator.Server
{
    internal sealed partial class SpectatorServerAddon
    {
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
                AlwaysUnloadUnusedAssets = packet.AlwaysUnloadUnusedAssets,
                StatsAvailable = packet.StatsAvailable,
                Health = packet.Health,
                MaxHealth = packet.MaxHealth,
                BlueHealth = packet.BlueHealth,
                Joni = packet.Joni,
                SpellTwister = packet.SpellTwister,
                Soul = packet.Soul,
                MaxSoul = packet.MaxSoul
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
                RemoveSubscription(requesterId);
                return;
            }
            if (!_spectators.ContainsKey(requesterId) || packet.TargetPlayerId == ushort.MaxValue)
            {
                RemoveSubscription(requesterId);
                return;
            }

            var target = _api.ServerManager.GetPlayer(packet.TargetPlayerId);
            if (target == null || target.Id == requesterId || _spectators.ContainsKey(target.Id))
            {
                RemoveSubscription(requesterId);
                SendTargetInfo(requesterId, new TargetInfoPacket(packet.TargetPlayerId, false, string.Empty));
                return;
            }

            _targetSubscriptions.TryGetValue(requesterId, out var previous);
            if (previous?.TargetPlayerId != target.Id)
            {
                _targetSubscriptions[requesterId] = new TargetSubscription { TargetPlayerId = target.Id };
                if (previous != null) BroadcastViewerCount(previous.TargetPlayerId);
                BroadcastViewerCount(target.Id);
            }

            if (_cameraStates.TryGetValue(target.Id, out var camera) &&
                string.Equals(camera.SceneName, target.CurrentScene, StringComparison.OrdinalIgnoreCase))
            {
                SendTargetInfo(requesterId, CreateTargetInfoPacket(target.Id, camera));
                return;
            }

            var position = target.Position;
            SendTargetInfo(requesterId, new TargetInfoPacket(target.Id, true, target.CurrentScene,
                position?.X ?? float.NaN, position?.Y ?? float.NaN));
        }

        private List<ushort> CollectSubscribers(ushort targetId)
        {
            _subscriberBuffer.Clear();
            foreach (var pair in _targetSubscriptions)
                if (pair.Value?.TargetPlayerId == targetId) _subscriberBuffer.Add(pair.Key);
            return _subscriberBuffer;
        }

        private void SendTargetInfoToSubscribers(ushort targetPlayerId, CameraStateSnapshot snapshot)
        {
            if (_targetSubscriptions.Count == 0) return;
            TargetInfoPacket outgoing = null;
            bool removed = false;
            foreach (var id in CollectSubscribers(targetPlayerId))
            {
                if (_api.ServerManager.GetPlayer(id) == null ||
                    !_spectators.TryGetValue(id, out var mode) || mode == SpectatorMode.None)
                {
                    removed |= _targetSubscriptions.Remove(id);
                    continue;
                }
                SendTargetInfo(id, outgoing ??= CreateTargetInfoPacket(targetPlayerId, snapshot));
            }
            if (removed) BroadcastViewerCount(targetPlayerId);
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
                snapshot.AlwaysUnloadUnusedAssets,
                AllowTargetHud && snapshot.StatsAvailable,
                snapshot.Health,
                snapshot.MaxHealth,
                snapshot.Soul,
                snapshot.MaxSoul,
                snapshot.BlueHealth,
                snapshot.Joni,
                snapshot.SpellTwister);
        }

        private void NotifyTargetUnavailable(ushort targetPlayerId)
        {
            var subscribers = CollectSubscribers(targetPlayerId);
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

        private void RemoveSubscription(ushort playerId)
        {
            TargetSubscription existing;
            if (!_targetSubscriptions.TryGetValue(playerId, out existing) || existing == null)
            {
                _targetSubscriptions.Remove(playerId);
                return;
            }
            _targetSubscriptions.Remove(playerId);
            BroadcastViewerCount(existing.TargetPlayerId);
        }
    }
}
