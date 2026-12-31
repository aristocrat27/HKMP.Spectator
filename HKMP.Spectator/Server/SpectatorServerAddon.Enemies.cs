using System.Collections.Generic;
using System.Diagnostics;
using HKMP.Spectator.Shared;

namespace HKMP.Spectator.Server
{
    internal sealed partial class SpectatorServerAddon
    {
        private readonly Dictionary<ushort, (long Time, uint Sequence)> _lastEnemyFrame = new();
        private readonly HashSet<int> _enemyIds = new();

        private void OnEnemyFrame(ushort sender, EnemyFramePacket frame)
        {
            if (frame?.Poses == null || frame.Poses.Length > EnemyFramePacket.Limit ||
                _targetSubscriptions.Count == 0 || _spectators.ContainsKey(sender)) return;
            var source = _api.ServerManager.GetPlayer(sender);
            if (source == null || string.IsNullOrEmpty(source.CurrentScene) ||
                EnemyFramePacket.Key(source.CurrentScene) != frame.Scene) return;

            long now = Stopwatch.GetTimestamp();
            if (_lastEnemyFrame.TryGetValue(sender, out var last) &&
                (now - last.Time < Stopwatch.Frequency / 60 ||
                 !EnemyFramePacket.Newer(frame.Sequence, last.Sequence))) return;
            _enemyIds.Clear();
            foreach (var pose in frame.Poses)
                if (!pose.Valid || !_enemyIds.Add(pose.Id)) return;

            _lastEnemyFrame[sender] = (now, frame.Sequence);
            frame.Target = sender;
            foreach (var pair in _targetSubscriptions)
            {
                if (pair.Value?.TargetPlayerId != sender || !_spectators.TryGetValue(pair.Key, out var mode) ||
                    mode == SpectatorMode.None) continue;
                var viewer = _api.ServerManager.GetPlayer(pair.Key);
                if (viewer != null && viewer.CurrentScene == source.CurrentScene)
                    _sender.SendSingleData(SpectatorClientPacketId.EnemyFrame, frame, pair.Key);
            }
        }
    }
}
