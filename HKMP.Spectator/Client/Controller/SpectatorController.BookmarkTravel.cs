using System;
using GlobalEnums;
using HKMP.Spectator.Settings;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private SpectatorCameraBookmark _queuedPin;
        private SpectatorCameraBookmark _arrivalPin;
        private float _pinDeadline;

        private bool CanTravelToPin => _spectating && !_roundDeathSpectator && !_followingTarget &&
            !_transitionInProgress && !_externalSceneTransitionInProgress && !_exitRespawnSequenceRunning &&
            !_cinemaMode && !_destroying && !_returnToBenchRequested;

        private void TeleportToBookmark(SpectatorCameraBookmark point)
        {
            var manager = GameManager.instance;
            if (!CanTravelToPin || _queuedPin != null || point == null || !point.Valid || manager == null ||
                Spectator.GlobalSettings?.CameraBookmarks?.Contains(point) != true) return;

            if (!point.InRoom(SafeCurrentScene()) && !Application.CanStreamedLevelBeLoaded(point.SceneName))
            {
                ShowPinNotice("Room unavailable", point);
                return;
            }

            _queuedPin = point;
            _pinDeadline = Time.unscaledTime + 4f;
            try
            {
                if (manager.inventoryFSM != null)
                    manager.inventoryFSM.SendEvent("INVENTORY CANCEL");
            }
            catch (Exception ex)
            {
                _queuedPin = null;
                ShowPinNotice("Cannot close map", point);
                Modding.Logger.LogWarn("[HKMP.Spectator] " + ex.Message);
            }
        }

        private static void RestoreMenuInput()
        {
            var manager = GameManager.instance;
            var input = InputHandler.Instance;
            if (manager == null || manager.gameState != GameState.PLAYING || manager.isPaused ||
                input == null || SpectatorChatInputHook.IsChatInputOpen) return;

            input.StartAcceptingInput();
            input.AllowPause();
        }

        private void ProcessPinTravel()
        {
            var point = _queuedPin;
            if (point == null) return;
            var manager = GameManager.instance;
            if (!CanTravelToPin || manager == null || Time.unscaledTime > _pinDeadline ||
                Spectator.GlobalSettings?.CameraBookmarks?.Contains(point) != true)
            {
                _queuedPin = null;
                ShowPinNotice("Jump cancelled", point);
                return;
            }
            if (manager.gameState != GameState.PLAYING || manager.isPaused || manager.IsInSceneTransition || manager.IsLoadingSceneTransition ||
                MapChanger.States.WorldMapOpen || MapChanger.States.QuickMapOpen ||
                GameCameras.instance == null || GameCameras.instance.cameraController == null) return;

            _queuedPin = null;
            RestoreMenuInput();
            if (point.InRoom(SafeCurrentScene()))
            {
                Transform camera = GameCameras.instance.cameraController.transform;
                _freeCameraVelocity = _followCameraVelocity = Vector3.zero;
                camera.position = _freeCameraTarget = new Vector3(point.X, point.Y, camera.position.z);
                ShowPinNotice("At", point);
                return;
            }

            string adjacent = string.IsNullOrWhiteSpace(point.EntryGate)
                ? FindTransitionToScene(point.SceneName)?.entryPoint : null;
            string gate = point.ResolveGate(adjacent, Spectator.GlobalSettings.CameraBookmarks);
            if (BeginSceneTransitionState(point.SceneName))
            {
                _arrivalPin = point;
                StartManualTransition(point.SceneName, gate, gate, null);
            }
            else ShowPinNotice("Jump unavailable", point);
        }

        private TransitionPoint FindPinEntry(On.GameManager.orig_FindTransitionPoint orig,
            GameManager manager, string entry, UnityEngine.SceneManagement.Scene scene, bool fallback)
        {
            bool arriving = _arrivalPin != null && _transitionInProgress && scene.IsValid() &&
                _arrivalPin.InRoom(scene.name) && entry == _transitionDestinationEntryGateName;
            var gate = orig(manager, entry, scene, fallback || arriving);
            if (arriving && gate != null && gate.gameObject.scene == scene)
            {
                _arrivalPin.EntryGate = gate.name;
                _transitionDestinationEntryGateName = gate.name;
            }
            return gate;
        }

        private void ShowPinNotice(string action, SpectatorCameraBookmark point)
        {
            _pinNotice = action + "  " + LimitOneLine(point.Label, 18) + "  •  " + LimitOneLine(point.SceneName, 26);
            _pinNoticeUntil = Time.unscaledTime + 2f;
            _statusDirty = true;
        }

        private void CancelPinTravel()
        {
            if (_arrivalPin != null) ShowPinNotice("Jump cancelled", _arrivalPin);
            _arrivalPin = _queuedPin = null;
        }
    }
}
