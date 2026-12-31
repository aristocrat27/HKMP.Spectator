using System;
using System.Linq;
using System.Reflection;
using GlobalEnums;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private readonly System.Collections.Generic.List<TransitionPoint> _sceneTransitions = new();

        private void RefreshTransitionCacheIfNeeded()
        {
            if (Time.unscaledTime >= _nextTransitionRefreshAt)
            {
                RefreshTransitionCache();
            }
        }

        private void RefreshTransitionCache()
        {
            _nextTransitionRefreshAt =
                Time.unscaledTime + TransitionRefreshInterval;

            var registry = TransitionPoint.TransitionPoints;
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByName(SafeCurrentScene());
            if (!scene.IsValid()) scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            _sceneTransitions.Clear();
            if (registry != null && scene.IsValid() && scene.isLoaded)
            {
                foreach (var point in registry)
                {
                    if (point != null && point.gameObject.scene == scene && point.gameObject.activeInHierarchy)
                        _sceneTransitions.Add(point);
                }
            }
            bool changed = _sceneTransitions.Count != _transitionPoints.Length;
            for (int i = 0; !changed && i < _transitionPoints.Length; i++)
                changed = !ReferenceEquals(_sceneTransitions[i], _transitionPoints[i]);
            if (changed) _transitionPoints = _sceneTransitions.ToArray();
            _sceneTransitions.Clear();
        }

        private TransitionPoint FindTransitionToScene(string sceneName)
        {
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                return null;
            }

            RefreshTransitionCacheIfNeeded();
            Vector3 origin = GameCameras.instance != null &&
                             GameCameras.instance.cameraController != null
                ? GameCameras.instance.cameraController.transform.position
                : Vector3.zero;
            TransitionPoint nearest = null;
            float best = float.PositiveInfinity;
            foreach (var point in _transitionPoints)
            {
                if (point == null || string.IsNullOrWhiteSpace(point.entryPoint) ||
                    !string.Equals(point.targetScene, sceneName, StringComparison.OrdinalIgnoreCase)) continue;
                float distance = (point.transform.position - origin).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                nearest = point;
            }
            return nearest;
        }

        private void BeginSceneTransition(
            string sceneName,
            string gateName,
            string transitionObjectName)
        {
            if (string.IsNullOrWhiteSpace(gateName))
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Scene transition was cancelled because its destination entry gate is empty.");
                return;
            }

            TransitionPoint sourcePoint = FindTransitionPointByName(transitionObjectName);
            if (!BeginSceneTransitionState(sceneName))
            {
                return;
            }

            StartManualTransition(sceneName, gateName, transitionObjectName, sourcePoint);
        }

        private void StartManualTransition(string sceneName, string gateName, string transitionObjectName,
            TransitionPoint sourcePoint)
        {
            _transitionDestinationEntryGateName = gateName;
            _isFollowingSceneTransition = false;
            _manualSceneTransitionFade = true;
            BeginClickSceneTransitionFade();
            SubmitGameManagerSceneTransition(
                sceneName,
                gateName,
                transitionObjectName,
                sourcePoint,
                false);
        }

        private bool BeginSceneTransitionState(string sceneName)
        {
            HeroController hero = HeroController.instance;
            if (string.IsNullOrWhiteSpace(sceneName) ||
                GameManager.instance == null ||
                GameManager.instance.IsInSceneTransition ||
                GameManager.instance.IsLoadingSceneTransition ||
                hero == null ||
                _transitionInProgress)
            {
                return false;
            }

            IDisposable roundsTransitionScope = null;
            if (SpectatorClientAddon.IsRoundActive() &&
                !SpectatorRoundsBenchIntegration.TryAcquireProgrammaticTransitionScope(
                    out roundsTransitionScope))
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] HKMP.Rounds did not authorize the spectator scene transition.");
                return false;
            }

            _roundsTransitionScope = roundsTransitionScope;
            if (_localHeroSnapshot != null)
            {
                _localHeroSnapshot.RestoreVignetteState();
            }

            try
            {
                hero.RelinquishControl();
                hero.EnterWithoutInput(true);
            }
            catch (Exception ex)
            {
                ReleaseRoundsTransitionScope();
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not put HeroController into the native scene-transition state: " +
                    ex.Message);
                return false;
            }

            _transitionSourceScene = SafeCurrentScene();
            _transitionDestinationScene = sceneName;
            _transitionInProgress = true;
            _sceneTransitionFinalizeScheduled = false;
            _sceneTransitionStartedAt = Time.unscaledTime;
            CameraOverrideActive = true;

            if (_localHeroSnapshot != null)
            {
                _localHeroSnapshot.PrepareForSceneTransition(
                    ShouldDisableHeroColliders());
            }

            return true;
        }

        private void ReleaseRoundsTransitionScope()
        {
            IDisposable scope = _roundsTransitionScope;
            _roundsTransitionScope = null;
            if (scope == null)
            {
                return;
            }

            try
            {
                scope.Dispose();
            }
            catch (Exception exception)
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Could not release the HKMP.Rounds scene-transition scope: " +
                    exception.Message);
            }
        }

        private void BeginFollowSceneTransition(
            string sceneName,
            string gateName,
            TransitionPoint sourcePoint)
        {
            GameManager gameManager = GameManager.instance;
            HeroController hero = HeroController.instance;
            string currentScene = SafeCurrentScene();

            if (string.IsNullOrWhiteSpace(sceneName) ||
                string.IsNullOrWhiteSpace(gateName) ||
                gameManager == null ||
                hero == null ||
                _transitionInProgress ||
                gameManager.IsInSceneTransition ||
                gameManager.IsLoadingSceneTransition ||
                string.Equals(
                    currentScene,
                    sceneName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            try
            {
                ClearCompletedSceneLoad(gameManager);

                if (PlayerData.instance != null && PlayerData.instance.atBench)
                {
                    PlayerData.instance.atBench = false;
                    gameManager.SetPlayerDataBool(
                        nameof(PlayerData.atBench),
                        false);
                }

                Rigidbody2D body = hero.GetComponent<Rigidbody2D>();
                if (body != null)
                {
                    body.velocity = Vector2.zero;
                    body.angularVelocity = 0f;
                }

                _visionOverride.Restore();

                if (!BeginSceneTransitionState(sceneName))
                {
                    return;
                }

                BeginFollowLockFade(_targetPlayerId);
                _transitionDestinationEntryGateName = gateName;
                _isFollowingSceneTransition = true;
                _followTransitionArmed = true;

                SubmitGameManagerSceneTransition(
                    sceneName,
                    gateName,
                    sourcePoint != null ? sourcePoint.name : gateName,
                    sourcePoint,
                    true);
            }
            catch (Exception ex)
            {
                ReleaseRoundsTransitionScope();
                _followTransitionArmed = false;
                _transitionInProgress = false;
                _sceneTransitionFinalizeScheduled = false;
                _transitionSourceScene = string.Empty;
                _transitionDestinationScene = string.Empty;
                _transitionDestinationEntryGateName = string.Empty;
                _isFollowingSceneTransition = false;
                _sceneTransitionStartedAt = 0f;
                RefreshCameraOverrideMode();
                RefreshTransitionCache();
                RequestFollowLockFadeRelease();
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Native follow transition failed: " +
                    ex.Message);
            }
        }

        private static void ClearCompletedSceneLoad(GameManager gameManager)
        {
            if (gameManager == null ||
                gameManager.IsInSceneTransition ||
                gameManager.IsLoadingSceneTransition)
            {
                return;
            }

            try
            {
                FieldInfo sceneLoadField = typeof(GameManager).GetField(
                    "sceneLoad",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

                if (sceneLoadField == null ||
                    sceneLoadField.GetValue(gameManager) == null)
                {
                    return;
                }

                sceneLoadField.SetValue(gameManager, null);
            }
            catch (Exception ex)
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Could not clear completed scene-load state: " +
                    ex.Message);
            }
        }

        private TransitionPoint FindTransitionPointByName(string transitionObjectName)
        {
            if (string.IsNullOrWhiteSpace(transitionObjectName))
            {
                return null;
            }

            RefreshTransitionCache();
            string currentScene = SafeCurrentScene();
            return _transitionPoints
                .Where(point =>
                    point != null &&
                    point.gameObject != null &&
                    point.gameObject.scene.IsValid() &&
                    point.gameObject.scene.isLoaded &&
                    string.Equals(
                        point.gameObject.scene.name,
                        currentScene,
                        StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(
                        point.name,
                        transitionObjectName,
                        StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault();
        }

        private TransitionPoint CreateCustomTransitionPoint(
            string sceneName,
            string gateName,
            string transitionObjectName,
            TransitionPoint sourcePoint,
            bool followingTarget)
        {
            GameObject transitionObject = new GameObject(
                "[HKMP.Spectator] " +
                (string.IsNullOrWhiteSpace(transitionObjectName)
                    ? "Follow Transition"
                    : transitionObjectName));

            string currentSceneName = SafeCurrentScene();
            Scene sourceScene = string.IsNullOrWhiteSpace(currentSceneName)
                ? default(Scene)
                : UnityEngine.SceneManagement.SceneManager.GetSceneByName(currentSceneName);

            if (!sourceScene.IsValid() || !sourceScene.isLoaded)
            {
                sourceScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            }

            if (sourceScene.IsValid() && sourceScene.isLoaded &&
                transitionObject.scene != sourceScene)
            {
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(
                    transitionObject,
                    sourceScene);
            }

            TransitionPoint transitionPoint =
                transitionObject.AddComponent<TransitionPoint>();

            transitionPoint.isADoor = true;
            transitionPoint.nonHazardGate = true;
            transitionPoint.targetScene = sceneName;
            transitionPoint.entryPoint = gateName;
            transitionPoint.entryDelay = 0f;

            if (sourcePoint != null)
            {
                transitionPoint.sceneLoadVisualization =
                    sourcePoint.sceneLoadVisualization;
            }
            else if (followingTarget && _targetSceneTransitionMetadataAvailable)
            {
                transitionPoint.sceneLoadVisualization =
                    GetTargetSceneLoadVisualization();
            }
            else
            {
                transitionPoint.sceneLoadVisualization =
                    GameManager.SceneLoadVisualizations.Default;
            }

            return transitionPoint;
        }

        private GameManager.SceneLoadVisualizations GetTargetSceneLoadVisualization()
        {
            GameManager.SceneLoadVisualizations visualization =
                (GameManager.SceneLoadVisualizations)_targetSceneLoadVisualization;

            return Enum.IsDefined(
                typeof(GameManager.SceneLoadVisualizations),
                visualization)
                ? visualization
                : GameManager.SceneLoadVisualizations.Default;
        }

        private void SubmitGameManagerSceneTransition(
            string sceneName,
            string gateName,
            string transitionObjectName,
            TransitionPoint sourcePoint,
            bool followingTarget)
        {
            if (GameManager.instance == null ||
                string.IsNullOrWhiteSpace(sceneName) ||
                string.IsNullOrWhiteSpace(gateName))
            {
                CancelStalledSceneTransition();
                return;
            }

            TransitionPoint customTransition = null;
            try
            {
                customTransition = CreateCustomTransitionPoint(
                    sceneName,
                    gateName,
                    transitionObjectName,
                    sourcePoint,
                    followingTarget);

                GatePosition leaveDirection = sourcePoint != null
                    ? sourcePoint.GetGatePosition()
                    : GetGatePosition(transitionObjectName);
                if (leaveDirection == GatePosition.unknown)
                {
                    leaveDirection = GetGatePosition(gateName);
                }

                GameManager.SceneLoadInfo loadInfo = new GameManager.SceneLoadInfo
                {
                    IsFirstLevelForPlayer = false,
                    SceneName = customTransition.targetScene,
                    HeroLeaveDirection = leaveDirection,
                    EntryGateName = customTransition.entryPoint,
                    EntryDelay = customTransition.entryDelay,
                    PreventCameraFadeOut = true,
                    WaitForSceneTransitionCameraFade = false,
                    Visualization = followingTarget && SpectatorVisionOverride.RadianceGate(sceneName) != null
                        ? GameManager.SceneLoadVisualizations.Default : customTransition.sceneLoadVisualization,
                    AlwaysUnloadUnusedAssets = false
                };

                GameManager.instance.BeginSceneTransition(loadInfo);
            }
            catch (Exception ex)
            {
                _followTransitionArmed = false;
                _transitionInProgress = false;
                _sceneTransitionFinalizeScheduled = false;
                _transitionSourceScene = string.Empty;
                _transitionDestinationScene = string.Empty;
                _transitionDestinationEntryGateName = string.Empty;
                _isFollowingSceneTransition = false;
                _sceneTransitionStartedAt = 0f;
                ReleaseRoundsTransitionScope();
                CancelPinTravel();
                bool restoreClickFade = _manualSceneTransitionFade;
                _manualSceneTransitionFade = false;
                RefreshCameraOverrideMode();
                RefreshTransitionCache();
                if (restoreClickFade)
                {
                    BeginClickSceneTransitionFadeIn(false);
                    TryFadeSceneIn();
                }
                RequestFollowLockFadeRelease();
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Scene transition failed: " +
                    ex.Message);
            }
            finally
            {
                if (customTransition != null)
                {
                    Object.Destroy(customTransition.gameObject);
                }
            }
        }

        private static GatePosition GetGatePosition(string name)
        {
            string value = name ?? string.Empty;

            if (value.IndexOf("top", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return GatePosition.top;
            }

            if (value.IndexOf("bot", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return GatePosition.bottom;
            }

            if (value.IndexOf("left", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return GatePosition.left;
            }

            if (value.IndexOf("right", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return GatePosition.right;
            }

            if (value.IndexOf("door", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return GatePosition.door;
            }

            return GatePosition.unknown;
        }

        private Camera GetWorldCamera()
        {
            var cameras = GameCameras.instance;
            return cameras != null && cameras.mainCamera != null ? cameras.mainCamera : Camera.main;
        }

        private string GetTransitionShortName(TransitionPoint point)
        {
            if (point == null)
            {
                return "EXIT";
            }

            string destination = string.IsNullOrWhiteSpace(point.targetScene)
                ? point.name
                : point.targetScene;

            if (string.IsNullOrWhiteSpace(destination))
            {
                destination = "EXIT?";
            }

            if (destination.Length > 14)
            {
                destination = destination.Substring(0, 12) + "..";
            }

            return destination;
        }

        private string SafeCurrentScene()
        {
            try
            {
                return GameManager.instance != null
                    ? GameManager.instance.sceneName
                    : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

    }
}
