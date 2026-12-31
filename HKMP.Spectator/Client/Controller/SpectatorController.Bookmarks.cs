using System;
using System.Collections.Generic;
using HKMP.Spectator.Settings;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private readonly List<SpectatorCameraBookmark> _sceneBookmarks = new();
        private string _pinNotice;
        private float _pinNoticeUntil;

        private List<SpectatorCameraBookmark> GetCurrentSceneBookmarks()
        {
            _sceneBookmarks.Clear();
            var bookmarks = Spectator.GlobalSettings?.CameraBookmarks;
            if (bookmarks == null) return _sceneBookmarks;
            string scene = SafeCurrentScene();
            foreach (var point in bookmarks)
            {
                if (point != null && point.InRoom(scene))
                    _sceneBookmarks.Add(point);
            }
            return _sceneBookmarks;
        }

        private void TryAddCameraBookmark()
        {
            if (!_spectating || _followingTarget || _roundDeathSpectator || _transitionInProgress ||
                _externalSceneTransitionInProgress || GameCameras.instance == null ||
                GameCameras.instance.cameraController == null)
            {
                return;
            }

            SpectatorGlobalSettings settings = HKMP.Spectator.Spectator.GlobalSettings;
            if (settings == null)
            {
                settings = new SpectatorGlobalSettings();
                HKMP.Spectator.Spectator.GlobalSettings = settings;
            }

            string sceneName = SafeCurrentScene();
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                return;
            }

            Vector3 position = GameCameras.instance.cameraController.transform.position;
            if (float.IsNaN(position.x) || float.IsInfinity(position.x) ||
                float.IsNaN(position.y) || float.IsInfinity(position.y))
            {
                return;
            }

            var points = GetCurrentSceneBookmarks();
            var bookmarks = settings.CameraBookmarks ??= new List<SpectatorCameraBookmark>();
            if (points.Count >= SpectatorGlobalSettings.PerSceneLimit)
            {
                bookmarks.Remove(points[0]);
                points.RemoveAt(0);
            }
            if (bookmarks.Count >= SpectatorGlobalSettings.TotalLimit) bookmarks.RemoveAt(0);

            int number = 1;
            string label;
            do
            {
                label = "Point " + (number++).ToString("00");
            } while (points.Exists(p => p.Label == label));

            bookmarks.Add(new SpectatorCameraBookmark
            {
                SceneName = sceneName, EntryGate = GetBookmarkGate(), X = position.x, Y = position.y, Label = label
            });
            ShowPinNotice("Saved", bookmarks[bookmarks.Count - 1]);
            BookmarksChanged();
        }

        private void BookmarksChanged()
        {
            if (_openMap != null)
                ScheduleBookmarkMapPins(_openMap, _quickMap, _mapZone);
        }

        private string GetBookmarkGate()
        {
            string entry = _lastEntryGateScene == SafeCurrentScene() ? _lastEntryGateName : null;
            try
            {
                entry = GameManager.instance?.GetEntryGateName() ?? entry;
            }
            catch (Exception ex)
            {
                Modding.Logger.LogWarn("[HKMP.Spectator] Using nearest entry gate: " + ex.Message);
            }
            RefreshTransitionCache();
            string nearest = null;
            float best = float.PositiveInfinity;
            foreach (var gate in _transitionPoints)
            {
                if (gate == null) continue;
                if (gate.name == entry) return entry;
                float distance = (gate.transform.position - _frozenHeroPosition).sqrMagnitude;
                if (distance >= best) continue;
                nearest = gate.name;
                best = distance;
            }
            return nearest ?? entry ?? string.Empty;
        }
    }
}
