using System;
using System.Collections.Generic;
using System.Linq;
using Hkmp.Api.Server;
using HKMP.Spectator.Shared;

namespace HKMP.Spectator.Server
{
    internal sealed partial class SpectatorServerAddon
    {
        private int GetActiveSpectatorCount()
        {
            int count = 0;
            foreach (KeyValuePair<ushort, SpectatorMode> pair in _spectators)
            {
                if (pair.Value != SpectatorMode.None &&
                    _api.ServerManager.GetPlayer(pair.Key) != null)
                {
                    count++;
                }
            }
            return count;
        }

        private void BroadcastGlobalSpectatorCount()
        {
            if (_sender == null)
            {
                return;
            }
            _sender.BroadcastSingleData(
                SpectatorClientPacketId.ViewerCount,
                new SpectatorViewerCountPacket(ushort.MaxValue, GetActiveSpectatorCount()));
        }

        private int GetViewerCount(ushort targetPlayerId)
        {
            int count = 0;
            foreach (KeyValuePair<ushort, TargetSubscription> pair in _targetSubscriptions)
            {
                SpectatorMode mode;
                if (pair.Value != null &&
                    pair.Value.TargetPlayerId == targetPlayerId &&
                    _spectators.TryGetValue(pair.Key, out mode) &&
                    mode != SpectatorMode.None &&
                    _api.ServerManager.GetPlayer(pair.Key) != null)
                {
                    count++;
                }
            }
            return count;
        }

        private void BroadcastViewerCount(ushort targetPlayerId)
        {
            if (_sender == null || targetPlayerId == ushort.MaxValue)
            {
                return;
            }
            int count = GetViewerCount(targetPlayerId);
            if (count == 0) _cameraStates.Remove(targetPlayerId);
            if (_api.ServerManager.GetPlayer(targetPlayerId) != null)
                _sender.SendSingleData(SpectatorClientPacketId.Capture,
                    new CapturePacket { Enabled = count > 0 }, targetPlayerId);
            _sender.BroadcastSingleData(SpectatorClientPacketId.ViewerCount,
                new SpectatorViewerCountPacket(targetPlayerId, count));
        }

        private void OnRequestViewerRoster(ushort requesterId, RequestViewerRosterPacket packet)
        {
            if (packet == null || _api.ServerManager.GetPlayer(requesterId) == null)
            {
                return;
            }
            DateTime now = DateTime.UtcNow;
            DateTime previousRequest;
            if (_lastRosterRequestAt.TryGetValue(requesterId, out previousRequest) &&
                (now - previousRequest).TotalMilliseconds < 350.0)
            {
                return;
            }
            _lastRosterRequestAt[requesterId] = now;
            SpectatorMode requesterMode;
            if (!_spectators.TryGetValue(requesterId, out requesterMode) ||
                requesterMode == SpectatorMode.None)
            {
                return;
            }
            TargetSubscription requesterSubscription;
            bool hasRequesterSubscription =
                _targetSubscriptions.TryGetValue(requesterId, out requesterSubscription) &&
                requesterSubscription != null;
            if (packet.AllSpectators)
            {
                if (hasRequesterSubscription)
                {
                    return;
                }
            }
            else if (!hasRequesterSubscription ||
                requesterSubscription.TargetPlayerId != packet.TargetPlayerId)
            {
                return;
            }
            List<SpectatorRosterEntry> entries = new List<SpectatorRosterEntry>();
            foreach (KeyValuePair<ushort, SpectatorMode> pair in _spectators.OrderBy(entry => entry.Key))
            {
                if (pair.Value == SpectatorMode.None)
                {
                    continue;
                }
                ushort targetId = ushort.MaxValue;
                TargetSubscription subscription;
                if (_targetSubscriptions.TryGetValue(pair.Key, out subscription) && subscription != null)
                {
                    targetId = subscription.TargetPlayerId;
                }
                if (!packet.AllSpectators && targetId != packet.TargetPlayerId)
                {
                    continue;
                }
                IServerPlayer spectator = _api.ServerManager.GetPlayer(pair.Key);
                if (spectator == null)
                {
                    continue;
                }
                entries.Add(new SpectatorRosterEntry
                {
                    PlayerId = pair.Key,
                    TargetPlayerId = targetId,
                    Mode = pair.Value,
                    Username = spectator.Username ?? string.Empty
                });
                if (entries.Count >= 96)
                {
                    break;
                }
            }
            _sender.SendSingleData(
                SpectatorClientPacketId.ViewerRoster,
                new SpectatorRosterPacket(packet.AllSpectators, packet.TargetPlayerId, entries),
                requesterId);
        }

        private void RefreshTargetHud()
        {
            foreach (KeyValuePair<ushort, TargetSubscription> pair in _targetSubscriptions)
            {
                if (pair.Value == null)
                {
                    continue;
                }
                CameraStateSnapshot snapshot;
                if (_cameraStates.TryGetValue(pair.Value.TargetPlayerId, out snapshot))
                {
                    SendTargetInfo(pair.Key, CreateTargetInfoPacket(pair.Value.TargetPlayerId, snapshot));
                }
            }
        }
    }
}
