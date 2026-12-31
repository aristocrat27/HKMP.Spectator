using System;
using System.Collections.Generic;
using HKMP.Spectator.Settings;
using HKMP.Spectator.Shared;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private bool _cinemaMode;
        private bool _viewerDrawerOpen;
        private float _nextViewerRosterRequestAt;
        private readonly List<SpectatorRosterEntry> _viewerRoster =
            new List<SpectatorRosterEntry>();
        private TargetInfoPacket _targetStats;

        private static readonly float[] CameraMoveSpeeds = { 8f, 12f, 15f, 20f, 25f };
        private static readonly float[] CameraAccelerationMultipliers = { 1.5f, 2f, 2.5f, 3f };
        private static readonly float[] CameraSmoothingTimes = { 0.14f, 0.09f, 0.05f, 0.025f };
        private readonly object _viewerRosterSync = new object();
        private SpectatorRosterPacket _pendingViewerRosterPacket;
        private readonly object _remoteSpectatorStateSync = new object();
        private readonly Dictionary<ushort, bool> _pendingRemoteSpectatorStates =
            new Dictionary<ushort, bool>();

        private void ProcessSpectatorHotkeys()
        {
            var keys = SpectatorInputActions.Keybinds;
            if (keys?.ToggleCinemaMode?.WasPressed == true) _cinemaMode = !_cinemaMode;
            if (keys?.AddCameraBookmark?.WasPressed == true) TryAddCameraBookmark();
        }

        private void ToggleViewerDrawer()
        {
            _viewerDrawerOpen = !_viewerDrawerOpen;
            _viewerRosterPage = 0;
            _nextViewerRosterRequestAt = 0f;
            if (!_viewerDrawerOpen) _viewerRoster.Clear();
        }

        private void UpdateViewerDrawer()
        {
            if (!_spectating || !_viewerDrawerOpen || _cinemaMode ||
                Time.unscaledTime < _nextViewerRosterRequestAt)
            {
                return;
            }

            _nextViewerRosterRequestAt = Time.unscaledTime + 1f;
            bool allSpectators = !_followingTarget || !_hasTarget;
            ushort targetId = allSpectators ? ushort.MaxValue : _targetPlayerId;
            SpectatorClientAddon.RequestViewerRoster(targetId, allSpectators);
        }

        public void OnSpectatorRosterReceived(SpectatorRosterPacket packet)
        {
            if (packet == null)
            {
                return;
            }

            lock (_viewerRosterSync)
            {
                _pendingViewerRosterPacket = packet;
            }
        }

        private void ProcessPendingViewerRoster()
        {
            SpectatorRosterPacket packet;
            lock (_viewerRosterSync)
            {
                packet = _pendingViewerRosterPacket;
                _pendingViewerRosterPacket = null;
            }

            if (packet == null)
            {
                return;
            }

            if (!_viewerDrawerOpen || !_spectating) return;
            bool expectedAll = !_followingTarget || !_hasTarget;
            ushort expectedTarget = expectedAll ? ushort.MaxValue : _targetPlayerId;
            if (packet.AllSpectators != expectedAll ||
                (!expectedAll && packet.TargetPlayerId != expectedTarget))
            {
                return;
            }

            _rosterDirty = true;
            _viewerRoster.Clear();
            IReadOnlyList<SpectatorRosterEntry> entries = packet.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] != null)
                {
                    _viewerRoster.Add(entries[i]);
                }
            }
        }

        private void ProcessPendingRemoteSpectatorStates()
        {
            while (true)
            {
                KeyValuePair<ushort, bool> pending;
                lock (_remoteSpectatorStateSync)
                {
                    if (_pendingRemoteSpectatorStates.Count == 0)
                    {
                        return;
                    }

                    using (Dictionary<ushort, bool>.Enumerator enumerator =
                           _pendingRemoteSpectatorStates.GetEnumerator())
                    {
                        enumerator.MoveNext();
                        pending = enumerator.Current;
                    }
                    _pendingRemoteSpectatorStates.Remove(pending.Key);
                }

                if (_spectating && _followingTarget && _hasTarget &&
                    pending.Key == _targetPlayerId && pending.Value)
                {
                    CycleTarget(1);
                }
            }
        }

        internal void QueueDisconnectedPlayer(ushort playerId)
        {
            if (_followingTarget && _hasTarget && _targetPlayerId == playerId)
                QueueRemoteSpectatorStateChanged(playerId, true);
        }

        internal void QueueRemoteSpectatorStateChanged(ushort playerId, bool isSpectating)
        {
            lock (_remoteSpectatorStateSync)
            {
                _pendingRemoteSpectatorStates[playerId] = isSpectating;
            }
        }

        private float GetCameraMoveSpeed()
        {
            SpectatorGlobalSettings settings = HKMP.Spectator.Spectator.GlobalSettings;
            int preset = settings == null ? 2 : SpectatorGlobalSettings.Clamp(settings.CameraSpeedPreset, 0, 4);
            return CameraMoveSpeeds[preset];
        }

        private float GetCameraAccelerationMultiplier()
        {
            SpectatorGlobalSettings settings = HKMP.Spectator.Spectator.GlobalSettings;
            int preset = settings == null ? 2 : SpectatorGlobalSettings.Clamp(settings.CameraAccelerationPreset, 0, 3);
            return CameraAccelerationMultipliers[preset];
        }

        private float GetFreeCameraSmoothTime()
        {
            SpectatorGlobalSettings settings = HKMP.Spectator.Spectator.GlobalSettings;
            int preset = settings == null ? 1 : SpectatorGlobalSettings.Clamp(settings.CameraSmoothingPreset, 0, 3);
            return CameraSmoothingTimes[preset];
        }

        private bool IsTargetHudEnabled() => _targetStats != null && SpectatorClientAddon.AllowTargetHud;

    }
}
