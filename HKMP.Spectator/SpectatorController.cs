using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GlobalEnums;
using Hkmp.Api.Client;
using HKMP.Spectator.Networking;
using Modding;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace HKMP.Spectator.Client
{
    [DefaultExecutionOrder(32000)]
    internal sealed class SpectatorController : MonoBehaviour
    {
        private const float CameraMoveSpeed = 20f;
        private const float MinimumZoom = 0.25f;
        private const float MaximumZoom = 2.5f;
        private const float FreeCameraSmoothTime = 0.075f;
        private const float FollowCameraSmoothTime = 0.045f;
        private const float NativeFollowSmoothTime = 0.045f;
        private const float CameraZoomSmoothing = 15f;
        private const float CameraStateSendInterval = 0.0333333f;
        private const float TargetSceneGateWaitTimeout = 0.1f;
        private const float TransitionRefreshInterval = 1f;
        private const float SceneTransitionTimeout = 20f;
        private const float SceneTransitionFinalizeTimeout = 4f;
        private const int SceneTransitionReadyFrameLimit = 300;
        private const float HeroControlRestoreTimeout = 3f;
        private const float RoundDeathRespawnGraceSeconds = 2.5f;
        private const float FollowLockFadeOutDuration = 0.08f;
        private const float FollowLockFadeInDuration = 0.10f;
        private const float FollowLockFadeTimeout = SceneTransitionTimeout + 3f;
        private const float ClickTransitionFadeDuration = 0.16f;
        private const float ExitCameraSettleTimeout = 0.5f;
        private const float ExitSceneReloadTimeout = SceneTransitionTimeout;

        private static bool CameraOverrideActive;

        private IClientApi _api;
        private Action<SpectatorMode, uint> _sendSpectatorState;
        private Action<SpectatorCameraStatePacket> _sendCameraState;
        private Action<ushort> _requestTargetInfo;
        private Func<ushort, bool> _isRemoteSpectator;
        private uint _stateRequestSequence;
        private uint _latestStateRequestId;
        private float _nextCameraStateSendAt;
        private string _lastEntryGateName = string.Empty;
        private string _lastEntryGateScene = string.Empty;
        private int _lastSceneLoadVisualization;
        private bool _lastPreventCameraFadeOut;
        private bool _lastWaitForSceneTransitionCameraFade = true;
        private bool _lastAlwaysUnloadUnusedAssets;

        private bool _spectating;
        private bool _roundDeathSpectator;
        private bool _roundDeathLocked;
        private bool _roundDeathRespawnCompleted;
        private bool _roundEndedWaitingForRespawn;
        private bool _returnToBenchRequested;
        private bool _roundDeathReturnTransitionRequested;
        private bool _roundDeathReturnTransitionCompleted;
        private bool _roundDeathReturnTransitionAttempted;
        private string _roundDeathRespawnScene = string.Empty;
        private string _roundDeathRespawnMarker = string.Empty;
        private float _nextRoundExitPolicyRefreshAt;
        private float _roundDeathStartedAt;
        private SpectatorMode _mode = SpectatorMode.None;
        private bool _followingTarget;
        private bool _showTransitions;
        private bool _transitionInProgress;
        private bool _sceneTransitionFinalizeScheduled;
        private bool _beginSpectatingRequested;
        private bool _exitInputArmed;
        private bool _exitAfterSceneTransition;
        private bool _cursorHookSubscribed;
        private float _exitInputUnlockAt;
        private float _sceneTransitionStartedAt;
        private bool _cursorWasVisible;
        private CursorLockMode _cursorWasLocked;
        private string _transitionSourceScene = string.Empty;
        private string _transitionDestinationScene = string.Empty;
        private string _transitionDestinationEntryGateName = string.Empty;
        private bool _isFollowingSceneTransition;
        private Coroutine _sceneTransitionCoroutine;
        private bool _followTransitionArmed;
        private bool _manualSceneTransitionFade;
        private bool _followLockFadeActive;
        private bool _followLockFadeReleaseRequested;
        private bool _followLockFadeRevealing;
        private float _followLockFadeStartedAt;
        private float _followLockFadeRevealStartedAt;
        private ushort _followLockFadeTargetPlayerId;
        private bool _clickSceneTransitionFadeActive;
        private bool _clickSceneTransitionFadeRevealing;
        private float _clickSceneTransitionFadeStartedAt;
        private float _clickSceneTransitionFadeRevealStartedAt;
        private float _clickSceneTransitionFadeRevealStartAlpha = 1f;
        private Coroutine _clickTransitionRevealCoroutine;
        private bool _exitRespawnSequenceRunning;
        private bool _exitRespawnAfterReload;
        private bool _exitRespawnPointCaptured;
        private bool _exitRespawnFacingRight;
        private string _exitRespawnScene = string.Empty;
        private string _exitRespawnMarkerName = string.Empty;
        private Vector3 _exitRespawnPosition;
        private bool _destroying;

        private bool _hasTarget;
        private ushort _targetPlayerId;
        private string _targetScene = string.Empty;
        private Vector3 _nativeFollowPosition;
        private bool _nativeFollowPositionInitialized;
        private ushort _nativeFollowSmoothedPlayerId;
        private string _nativeFollowSmoothedScene = string.Empty;
        private string _targetEntryGateName = string.Empty;
        private bool _targetEntryGateKnown;
        private bool _targetSceneTransitionMetadataAvailable;
        private int _targetSceneLoadVisualization;
        private bool _targetPreventCameraFadeOut;
        private bool _targetWaitForSceneTransitionCameraFade = true;
        private string _pendingTargetTransitionScene = string.Empty;
        private int _pendingTargetTransitionSamples;
        private float _pendingTargetTransitionStartedAt = -1f;
        private readonly object _targetInfoSync = new object();
        private readonly Dictionary<ushort, TargetInfoPacket> _pendingTargetInfoPackets =
            new Dictionary<ushort, TargetInfoPacket>();
        private Vector3 _lastTargetPosition;
        private bool _targetZoomInitialized;
        private float _targetZoomFactor = 1f;
        private float _followZoomAdjustment;

        private Vector3 _freeCameraTarget;
        private Vector3 _cameraFollowOffset;
        private Vector3 _freeCameraVelocity;
        private Vector3 _followCameraVelocity;
        private Vector3 _nativeFollowVelocity;

        private float _desiredZoom = 1f;
        private float _nextTransitionRefreshAt;

        private HeroVisualSnapshot _localHeroSnapshot;
        private HeroController _roundDeathControlSuppressedHero;
        private readonly SpectatorVisionOverride _visionOverride =
            new SpectatorVisionOverride();
        private readonly SpectatorHudVisibility _hudVisibility =
            new SpectatorHudVisibility();
        private Vector3 _frozenHeroPosition;
        private Quaternion _frozenHeroRotation = Quaternion.identity;
        private TransitionPoint[] _transitionPoints = new TransitionPoint[0];

        private GUIStyle _buttonStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _smallLabelStyle;

        private void Awake()
        {
            SpectatorAssets.Initialize();
            SpectatorFadeOverlay.Initialize();

            On.CameraController.LateUpdate += OnCameraControllerLateUpdate;
            On.HeroController.Move += OnHeroControllerMove;
            On.HeroController.Attack += OnHeroControllerAttack;
            On.HeroController.TakeDamage += OnHeroControllerTakeDamage;
            On.GameManager.BeginSceneTransition += OnGameManagerBeginSceneTransition;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnUnitySceneLoaded;
            SpectatorChatInputHook.EnsureInstalled(this);
        }

        public bool IsExternalSpectator
        {
            get
            {
                return _spectating &&
                       _mode == SpectatorMode.Free &&
                       !_roundDeathSpectator;
            }
        }

        public bool IsRoundDeathSpectator
        {
            get { return _spectating && _roundDeathSpectator; }
        }

        internal bool CanPrepareChatInput
        {
            get { return _spectating && !_transitionInProgress && !_destroying; }
        }

        public void Initialize(
            IClientApi api,
            Action<SpectatorMode, uint> sendSpectatorState,
            Action<SpectatorCameraStatePacket> sendCameraState,
            Action<ushort> requestTargetInfo,
            Func<ushort, bool> isRemoteSpectator)
        {
            _api = api;
            _sendSpectatorState = sendSpectatorState;
            _sendCameraState = sendCameraState;
            _requestTargetInfo = requestTargetInfo;
            _isRemoteSpectator = isRemoteSpectator;
        }

        private void Update()
        {
            SpectatorChatInputHook.EnsureInstalled(this);
            UpdateFollowLockFade();
            UpdateClickSceneTransitionFade();
            UpdateFadeOverlay();
            _hudVisibility.MaintainHidden();

            if (!_spectating)
            {
                UpdateRoundDeathControlLock();

                if (_beginSpectatingRequested)
                {
                    _beginSpectatingRequested = false;
                    StartCoroutine(BeginSpectatingAfterPause());
                }

                return;
            }

            if (_exitRespawnSequenceRunning && !_transitionInProgress)
            {
                ForceSpectatorCursorVisible();
                return;
            }

            ForceSpectatorCursorVisible();

            if (_roundDeathSpectator &&
                !SpectatorClientAddon.IsRoundActive() &&
                !_roundEndedWaitingForRespawn)
            {
                BeginRoundEndRespawnWait();
            }

            if (Time.unscaledTime >= _nextRoundExitPolicyRefreshAt)
            {
                SpectatorClientAddon.EnsureRoundExitPolicy(_mode);
                _nextRoundExitPolicyRefreshAt = Time.unscaledTime + 0.25f;
            }

            if (_transitionInProgress)
            {
                UpdateDuringSceneTransition();
                HandleExitInputDuringSceneTransition();
                return;
            }

            if (GameManager.instance != null && GameManager.instance.isPaused)
            {
                return;
            }

            if (_exitAfterSceneTransition)
            {
                _exitAfterSceneTransition = false;
                if (!SpectatorClientAddon.IsRoundActive())
                {
                    BeginSafeSpectatorExit();
                    return;
                }
            }

            if (_roundDeathReturnTransitionCompleted)
            {
                if (!SpectatorClientAddon.IsRoundActive())
                {
                    StopSpectating();
                }
                else
                {
                    _roundDeathReturnTransitionCompleted = false;
                }

                return;
            }

            if ((_roundEndedWaitingForRespawn || _returnToBenchRequested) &&
                _roundDeathRespawnCompleted &&
                !SpectatorClientAddon.IsRoundActive() &&
                !_roundDeathReturnTransitionAttempted)
            {
                if (TryBeginRoundDeathReturnTransition())
                {
                    return;
                }
            }

            HeroController hero = HeroController.instance;
            if (hero == null || GameCameras.instance == null ||
                GameCameras.instance.cameraController == null ||
                GameCameras.instance.tk2dCam == null || GameManager.instance == null)
            {
                StopSpectating();
                return;
            }

            ProcessPendingTargetInfoPackets();
            if (_transitionInProgress)
            {
                UpdateDuringSceneTransition();
                HandleExitInputDuringSceneTransition();
                return;
            }

            if (!_exitInputArmed)
            {
                if (Time.unscaledTime >= _exitInputUnlockAt &&
                    !WasJumpPressed() &&
                    !IsJumpHeld())
                {
                    _exitInputArmed = true;
                }
            }
            else if (WasJumpPressed())
            {
                if (_roundDeathSpectator &&
                    (!_roundDeathRespawnCompleted || SpectatorClientAddon.IsRoundActive()))
                {
                    _returnToBenchRequested = true;
                }
                else if (SpectatorClientAddon.IsRoundActive())
                {
                    return;
                }
                else
                {
                    TryStopSpectatingFromUser();
                    return;
                }
            }

            UpdateRoundDeathRespawnState();
            EnsureLocalHeroSuppressed();
            EnforceRoundDeathControlSuppressed();

            if ((_roundEndedWaitingForRespawn || _returnToBenchRequested) &&
                _roundDeathRespawnCompleted &&
                !SpectatorClientAddon.IsRoundActive() &&
                IsAtBench() &&
                string.Equals(
                    SafeCurrentScene(),
                    _roundDeathRespawnScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                StopSpectating();
                return;
            }

            if (_mode == SpectatorMode.Free &&
                !_roundDeathSpectator &&
                !_followingTarget &&
                _localHeroSnapshot != null &&
                _localHeroSnapshot.Hero != null)
            {
                _localHeroSnapshot.Hero.transform.position = _frozenHeroPosition;
                _localHeroSnapshot.Hero.transform.rotation = _frozenHeroRotation;
            }

            if (_localHeroSnapshot != null && _localHeroSnapshot.Hero != null)
            {
                _localHeroSnapshot.Suppress(ShouldDisableHeroColliders());
            }

            if (_mode == SpectatorMode.Free && Input.GetKeyDown(KeyCode.Tab))
            {
                ToggleCameraMode();
            }

            if (!_followingTarget)
            {
                UpdateFreeCamera();
            }

            UpdateZoom();
            if (_showTransitions)
            {
                RefreshTransitionCacheIfNeeded();
            }
        }

        private void OnGUI()
        {
            if (_spectating && GameManager.instance != null && GameManager.instance.isPaused)
            {
                return;
            }

            if (_followLockFadeActive || _clickSceneTransitionFadeActive)
            {
                DrawFollowLockFade();
                return;
            }

            if (GameManager.instance == null || HeroController.instance == null)
            {
                return;
            }

            EnsureGuiStyles();

            if (_spectating && _transitionInProgress)
            {
                return;
            }

            if (!_spectating)
            {
                if (!GameManager.instance.isPaused || SpectatorClientAddon.IsRoundActive())
                {
                    return;
                }

                DrawPauseEntryButton();
                return;
            }

            DrawSpectatorControls();

            if (_showTransitions)
            {
                DrawTransitionMarkers();
            }

            DrawStatus();
            DrawFollowLockFade();
        }

        private void BeginSpectating()
        {
            if (_spectating || _beginSpectatingRequested ||
                SpectatorClientAddon.IsRoundActive())
            {
                return;
            }

            _beginSpectatingRequested = true;
        }

        private IEnumerator BeginSpectatingAfterPause()
        {


            if (!BeginSpectating(SpectatorMode.Free, false, true, true))
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not start free spectator mode. " +
                    "The HeroController or camera is not ready.");
                yield break;
            }

            try
            {
                if (GameManager.instance != null &&
                    GameManager.instance.isPaused)
                {
                    GameManager.instance.ui.TogglePauseGame();
                }
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not close pause menu after activating spectator mode: " +
                    ex.Message);
                StopSpectating();
                yield break;
            }

            _hudVisibility.Hide();
            yield return null;
        }

        private bool BeginSpectating(
            SpectatorMode mode,
            bool closePauseMenu,
            bool notifyServer = true,
            bool deferHudHide = false)
        {
            if (_spectating || HeroController.instance == null ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null ||
                GameCameras.instance.tk2dCam == null ||
                (mode != SpectatorMode.Free && mode != SpectatorMode.Round) ||
                (mode == SpectatorMode.Free &&
                 notifyServer &&
                 SpectatorClientAddon.IsRoundActive()))
            {
                return false;
            }

            HeroController hero = HeroController.instance;
            _cursorWasVisible = Cursor.visible;
            _cursorWasLocked = Cursor.lockState;

            Transform cameraTransform =
                GameCameras.instance.cameraController.transform;

            _freeCameraTarget = cameraTransform.position;
            _freeCameraVelocity = Vector3.zero;
            _followCameraVelocity = Vector3.zero;
            _nativeFollowVelocity = Vector3.zero;
            _frozenHeroPosition = hero.transform.position;
            _frozenHeroRotation = hero.transform.rotation;
            _cameraFollowOffset = cameraTransform.position - _frozenHeroPosition;
            _desiredZoom = Mathf.Clamp(
                GameCameras.instance.tk2dCam.ZoomFactor,
                MinimumZoom,
                MaximumZoom);

            _mode = mode;
            _roundDeathSpectator = false;
            _roundDeathLocked = false;
            _roundDeathRespawnCompleted = false;
            _roundEndedWaitingForRespawn = false;
            _returnToBenchRequested = false;
            _roundDeathReturnTransitionRequested = false;
            _roundDeathReturnTransitionCompleted = false;
            _roundDeathReturnTransitionAttempted = false;
            _roundDeathRespawnScene = string.Empty;
            _roundDeathRespawnMarker = string.Empty;
            _roundDeathStartedAt = 0f;
            _roundDeathControlSuppressedHero = null;
            CaptureAndSuppressLocalHero(mode != SpectatorMode.Round);

            _spectating = true;
            _visionOverride.Invalidate();
            _exitInputArmed = false;
            _exitAfterSceneTransition = false;
            _exitRespawnSequenceRunning = false;
            _exitRespawnAfterReload = false;
            _exitRespawnPointCaptured = false;
            _exitRespawnScene = string.Empty;
            _exitRespawnMarkerName = string.Empty;
            _exitRespawnPosition = Vector3.zero;
            _exitRespawnFacingRight = true;
            _exitInputUnlockAt = Time.unscaledTime + 0.25f;
            _followingTarget = false;
            _showTransitions = false;
            _transitionInProgress = false;
            _sceneTransitionFinalizeScheduled = false;
            _transitionSourceScene = string.Empty;
            _transitionDestinationScene = string.Empty;
            _transitionDestinationEntryGateName = string.Empty;
            _isFollowingSceneTransition = false;
            _hasTarget = false;
            _targetScene = string.Empty;
            _pendingTargetTransitionScene = string.Empty;
            _pendingTargetTransitionSamples = 0;
            _pendingTargetTransitionStartedAt = -1f;
            RefreshCameraOverrideMode();

            BeginCursorOverride();

            try
            {
                if (hero.vignette != null)
                {
                    hero.vignette.gameObject.SetActive(false);
                }

                if (mode == SpectatorMode.Free || mode == SpectatorMode.Round)
                {
                    hero.damageMode = DamageMode.NO_DAMAGE;
                    hero.RelinquishControl();
                }
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not disable local hero control: " +
                    ex.Message);
            }

            if (closePauseMenu)
            {
                try
                {
                    if (GameManager.instance != null && GameManager.instance.isPaused)
                    {
                        GameManager.instance.ui.TogglePauseGame();
                    }
                }
                catch (Exception ex)
                {
                    Modding.Logger.LogError(
                        "[HKMP.Spectator] Could not close pause menu: " +
                        ex.Message);
                }
            }

            if (!deferHudHide)
            {
                _hudVisibility.Hide();
            }

            if (notifyServer)
            {
                NotifySpectatorStateChanged(_mode);
            }

            return true;
        }

        public void EnterRoundSpectating(ushort targetPlayerId)
        {
            if (!_spectating)
            {
                if (!BeginSpectating(SpectatorMode.Round, false))
                {
                    return;
                }
            }
            else
            {
                SetSpectatorMode(SpectatorMode.Round);
            }

            _roundDeathSpectator = true;
            _roundDeathRespawnCompleted = false;
            _roundEndedWaitingForRespawn = false;
            _returnToBenchRequested = false;
            _roundDeathReturnTransitionRequested = false;
            _roundDeathReturnTransitionCompleted = false;
            _roundDeathReturnTransitionAttempted = false;
            CaptureRoundDeathRespawnDestination();
            _roundDeathStartedAt = Time.unscaledTime;
            _roundDeathControlSuppressedHero = null;

            try
            {
                HeroController hero = HeroController.instance;
                if (hero != null)
                {
                    hero.damageMode = DamageMode.NO_DAMAGE;
                    hero.RelinquishControl();
                }
            }
            catch
            {
            }

            List<IClientPlayer> livingPlayers = GetEligiblePlayers();
            if (!HasMultipleRoundSurvivors(livingPlayers))
            {
                _followingTarget = false;
                _hasTarget = false;
                _targetScene = string.Empty;
                RefreshCameraOverrideMode();
                return;
            }

            IClientPlayer target = livingPlayers.FirstOrDefault(
                player => player.Id == targetPlayerId);

            if (target == null)
            {
                target = FindNearestPlayer(livingPlayers);
            }

            if (target != null)
            {
                SetTarget(target);
                _followingTarget = true;
            }

            RefreshCameraOverrideMode();
        }

        public void OnRoundEnded()
        {
            if (_spectating && _roundDeathSpectator)
            {
                BeginRoundEndRespawnWait();
            }
        }

        private void BeginRoundEndRespawnWait()
        {
            _roundEndedWaitingForRespawn = true;
            _followingTarget = false;
            _hasTarget = false;
            _targetScene = string.Empty;
            _showTransitions = false;

            if (GameCameras.instance != null &&
                GameCameras.instance.cameraController != null)
            {
                _freeCameraTarget =
                    GameCameras.instance.cameraController.transform.position;
            }
        }

        private static bool IsAtBench()
        {
            try
            {
                return PlayerData.instance != null &&
                       PlayerData.instance.atBench;
            }
            catch
            {
                return false;
            }
        }

        private void CaptureRoundDeathRespawnDestination()
        {
            _roundDeathRespawnScene = ReadPlayerDataString("respawnScene");
            if (string.IsNullOrWhiteSpace(_roundDeathRespawnScene))
            {
                _roundDeathRespawnScene = ReadPlayerDataString("respawnSceneName");
            }

            if (string.IsNullOrWhiteSpace(_roundDeathRespawnScene))
            {
                _roundDeathRespawnScene = SafeCurrentScene();
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Saved respawn scene was not exposed by PlayerData; " +
                    "using the death scene as the return-scene fallback.");
            }

            _roundDeathRespawnMarker = ReadPlayerDataString("respawnMarkerName");
        }

        private static string ReadPlayerDataString(string memberName)
        {
            try
            {
                PlayerData data = PlayerData.instance;
                if (data == null)
                {
                    return string.Empty;
                }

                Type type = data.GetType();
                FieldInfo field = type.GetField(
                    memberName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null)
                {
                    object fieldValue = field.GetValue(data);
                    string fieldText = fieldValue as string;
                    if (!string.IsNullOrWhiteSpace(fieldText))
                    {
                        return fieldText.Trim();
                    }
                }

                PropertyInfo property = type.GetProperty(
                    memberName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (property != null && property.CanRead)
                {
                    object propertyValue = property.GetValue(data, null);
                    string propertyText = propertyValue as string;
                    if (!string.IsNullOrWhiteSpace(propertyText))
                    {
                        return propertyText.Trim();
                    }
                }
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not read PlayerData." +
                    memberName + ": " + exception.Message);
            }

            return string.Empty;
        }

        private bool TryBeginRoundDeathReturnTransition()
        {
            if (SpectatorClientAddon.IsRoundActive() ||
                !_roundDeathSpectator ||
                !_roundDeathRespawnCompleted ||
                _roundDeathReturnTransitionAttempted ||
                _transitionInProgress)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(_roundDeathRespawnScene))
            {
                _roundDeathReturnTransitionAttempted = true;
                Modding.Logger.LogError(
                    "[HKMP.Spectator] PlayerData does not expose a saved respawn scene. " +
                    "The spectator will stay hidden instead of restoring the player at an arbitrary scene position.");
                return false;
            }

            _roundDeathReturnTransitionAttempted = true;
            if (IsAtBench() && string.Equals(
                    SafeCurrentScene(),
                    _roundDeathRespawnScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                _roundDeathReturnTransitionCompleted = true;
                return true;
            }

            string gate = string.IsNullOrWhiteSpace(_roundDeathRespawnMarker)
                ? "door"
                : _roundDeathRespawnMarker;

            BeginSceneTransition(
                _roundDeathRespawnScene,
                gate,
                gate);

            if (!_transitionInProgress)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not begin the normal return transition to the saved respawn scene '" +
                    _roundDeathRespawnScene + "'. Spectator mode will remain active rather than restoring the player in the wrong room.");
                return false;
            }

            _roundDeathReturnTransitionRequested = true;
            return true;
        }

        private void RequestReturnToBench()
        {
            if (!_roundDeathSpectator)
            {
                TryStopSpectatingFromUser();
                return;
            }

            _returnToBenchRequested = true;
            if (TryBeginRoundDeathReturnTransition())
            {
                return;
            }

            if (_roundDeathRespawnCompleted &&
                !SpectatorClientAddon.IsRoundActive() &&
                IsAtBench())
            {
                StopSpectating();
            }
        }

        private void SetSpectatorMode(SpectatorMode mode, bool notifyServer = true)
        {
            if (!_spectating ||
                (mode != SpectatorMode.Free && mode != SpectatorMode.Round) ||
                _mode == mode)
            {
                return;
            }

            _mode = mode;

            HeroController hero = HeroController.instance;
            if (hero != null)
            {
                if (_mode == SpectatorMode.Free && !_roundDeathSpectator)
                {
                    _frozenHeroPosition = hero.transform.position;
                    _frozenHeroRotation = hero.transform.rotation;
                    try
                    {
                        hero.damageMode = DamageMode.NO_DAMAGE;
                        hero.RelinquishControl();
                    }
                    catch
                    {
                    }
                }

            }

            if (_localHeroSnapshot != null && _localHeroSnapshot.Hero != null)
            {
                _localHeroSnapshot.Suppress(ShouldDisableHeroColliders());
            }

            RefreshCameraOverrideMode();

            if (notifyServer)
            {
                NotifySpectatorStateChanged(_mode);
            }
        }

        private void TogglePolicyMode()
        {
            if (!_spectating || SpectatorClientAddon.IsRoundActive())
            {
                return;
            }

            if (!_roundDeathSpectator)
            {
                TryStopSpectatingFromUser();
                return;
            }

            SetSpectatorMode(
                _mode == SpectatorMode.Free
                    ? SpectatorMode.Round
                    : SpectatorMode.Free);
        }

        private bool ShouldDisableHeroColliders()
        {
            if (!_roundDeathSpectator)
            {
                return true;
            }

            return _roundDeathRespawnCompleted && !_transitionInProgress;
        }

        private void UpdateRoundDeathControlLock()
        {
            if (!_roundDeathLocked)
            {
                return;
            }

            HeroController hero = HeroController.instance;
            if (SpectatorClientAddon.IsRoundActive())
            {
                if (hero != null && hero != _roundDeathControlSuppressedHero)
                {
                    try
                    {
                        hero.RelinquishControl();
                        _roundDeathControlSuppressedHero = hero;
                    }
                    catch
                    {
                        _roundDeathControlSuppressedHero = null;
                    }
                }

                return;
            }

            _roundDeathLocked = false;
            _roundDeathControlSuppressedHero = null;
            if (hero != null)
            {
                try
                {
                    hero.RegainControl();
                }
                catch
                {
                }
            }
        }

        private void UpdateRoundDeathRespawnState()
        {
            if (!_roundDeathSpectator ||
                _roundDeathRespawnCompleted ||
                _transitionInProgress ||
                HeroController.instance == null)
            {
                return;
            }

            bool atBench = IsAtBench();
            if (!atBench ||
                Time.unscaledTime - _roundDeathStartedAt < RoundDeathRespawnGraceSeconds)
            {
                return;
            }

            _roundDeathRespawnCompleted = true;
            try
            {
                HeroController.instance.RelinquishControl();
                _roundDeathControlSuppressedHero = HeroController.instance;
            }
            catch
            {
                _roundDeathControlSuppressedHero = null;
            }

            if (_localHeroSnapshot != null &&
                _localHeroSnapshot.Hero == HeroController.instance)
            {
                _localHeroSnapshot.Suppress(true);
            }
            else
            {
                CaptureAndSuppressLocalHero(true);
            }
        }

        private static bool HasMultipleRoundSurvivors(
            List<IClientPlayer> players)
        {
            if (players == null || players.Count < 2)
            {
                return false;
            }

            if (players.Count != 2)
            {
                return true;
            }

            Hkmp.Game.Team first = players[0].Team;
            Hkmp.Game.Team second = players[1].Team;

            return first == Hkmp.Game.Team.None ||
                   second == Hkmp.Game.Team.None ||
                   first != second;
        }

        private void StopSpectating(
            bool notifyServer = true,
            bool preserveClickFade = false)
        {
            if (!_spectating)
            {
                return;
            }

            bool wasDeathSpectator = _roundDeathSpectator;
            bool keepDeathControlsLocked =
                wasDeathSpectator && SpectatorClientAddon.IsRoundActive();

            _spectating = false;
            _hudVisibility.Restore();
            ClearFollowLockFade();
            if (!preserveClickFade)
            {
                ClearClickSceneTransitionFade();
            }
            UpdateFadeOverlay();
            _exitInputArmed = false;
            _exitAfterSceneTransition = false;
            _followTransitionArmed = false;
            _manualSceneTransitionFade = false;
            _mode = SpectatorMode.None;
            _followingTarget = false;
            _showTransitions = false;
            _transitionInProgress = false;
            _sceneTransitionFinalizeScheduled = false;
            _transitionSourceScene = string.Empty;
            _transitionDestinationScene = string.Empty;
            _transitionDestinationEntryGateName = string.Empty;
            _isFollowingSceneTransition = false;
            _roundDeathSpectator = false;
            _roundDeathRespawnCompleted = false;
            _roundEndedWaitingForRespawn = false;
            _returnToBenchRequested = false;
            _roundDeathReturnTransitionRequested = false;
            _roundDeathReturnTransitionCompleted = false;
            _roundDeathReturnTransitionAttempted = false;
            _roundDeathRespawnScene = string.Empty;
            _roundDeathRespawnMarker = string.Empty;
            _roundDeathLocked = keepDeathControlsLocked;
            _roundDeathStartedAt = 0f;
            _roundDeathControlSuppressedHero = null;
            _exitRespawnSequenceRunning = false;
            _exitRespawnAfterReload = false;
            _exitRespawnPointCaptured = false;
            _exitRespawnScene = string.Empty;
            _exitRespawnMarkerName = string.Empty;
            _exitRespawnPosition = Vector3.zero;
            _exitRespawnFacingRight = true;
            CameraOverrideActive = false;
            _visionOverride.Restore();

            if (_sceneTransitionCoroutine != null)
            {
                StopCoroutine(_sceneTransitionCoroutine);
                _sceneTransitionCoroutine = null;
            }

            HeroVisualSnapshot snapshotToRestore = _localHeroSnapshot;
            HeroController heroToRestore = snapshotToRestore != null
                ? snapshotToRestore.Hero
                : HeroController.instance;

            if (snapshotToRestore != null)
            {
                if (wasDeathSpectator)
                {
                    snapshotToRestore.RestoreCurrent(
                        !keepDeathControlsLocked,
                        true);
                }
                else
                {
                    snapshotToRestore.Restore(
                        _frozenHeroPosition,
                        _frozenHeroRotation,
                        true);
                }

                _localHeroSnapshot = null;
            }

            if (!keepDeathControlsLocked &&
                !_destroying &&
                heroToRestore != null &&
                snapshotToRestore != null &&
                snapshotToRestore.Hero == heroToRestore &&
                gameObject.activeInHierarchy)
            {
                StartCoroutine(
                    RestoreHeroControlWhenReady(
                        heroToRestore,
                        snapshotToRestore));
            }

            if (GameCameras.instance != null && GameCameras.instance.tk2dCam != null)
            {
                StartCoroutine(RestoreZoomSmoothly());
            }

            if (keepDeathControlsLocked && HeroController.instance != null)
            {
                try
                {
                    HeroController.instance.RelinquishControl();
                    _roundDeathControlSuppressedHero = HeroController.instance;
                }
                catch
                {
                    _roundDeathControlSuppressedHero = null;
                }
            }

            EndCursorOverride();
            Cursor.visible = _cursorWasVisible;
            Cursor.lockState = _cursorWasLocked;

            if (notifyServer)
            {
                NotifySpectatorStateChanged(SpectatorMode.None);
            }
        }

        private void CaptureAndSuppressLocalHero(bool disableColliders)
        {
            HeroController hero = HeroController.instance;
            if (hero == null)
            {
                return;
            }

            if (_localHeroSnapshot != null && _localHeroSnapshot.Hero == hero)
            {
                _localHeroSnapshot.Suppress(disableColliders);
                return;
            }

            if (_localHeroSnapshot != null)
            {
                _localHeroSnapshot.RestoreOriginal();
            }

            _localHeroSnapshot = new HeroVisualSnapshot(hero);
            _localHeroSnapshot.Suppress(disableColliders);
        }

        private void EnsureLocalHeroSuppressed()
        {
            HeroController hero = HeroController.instance;
            if (hero == null)
            {
                return;
            }

            if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
            {
                if (_mode == SpectatorMode.Free && !_roundDeathSpectator)
                {
                    _frozenHeroPosition = hero.transform.position;
                    _frozenHeroRotation = hero.transform.rotation;
                }

                CaptureAndSuppressLocalHero(_mode != SpectatorMode.Round && !_roundDeathSpectator);

                try
                {
                    if (_mode == SpectatorMode.Free && !_roundDeathSpectator)
                    {
                        hero.damageMode = DamageMode.NO_DAMAGE;
                        hero.RelinquishControl();
                    }

                }
                catch
                {
                }
            }
        }

        private void EnforceRoundDeathControlSuppressed()
        {
            if (!_roundDeathSpectator ||
                !_roundDeathRespawnCompleted ||
                _transitionInProgress)
            {
                return;
            }

            HeroController hero = HeroController.instance;
            if (hero == null || hero == _roundDeathControlSuppressedHero)
            {
                return;
            }

            try
            {
                hero.RelinquishControl();
                _roundDeathControlSuppressedHero = hero;
            }
            catch
            {
                _roundDeathControlSuppressedHero = null;
            }
        }

        private void UpdateFreeCamera()
        {
            float horizontal = 0f;
            float vertical = 0f;

            try
            {
                if (InputHandler.Instance != null &&
                    InputHandler.Instance.inputActions != null)
                {
                    var actions = InputHandler.Instance.inputActions;
                    if (actions.left.IsPressed) horizontal -= 1f;
                    if (actions.right.IsPressed) horizontal += 1f;
                    if (actions.up.IsPressed) vertical += 1f;
                    if (actions.down.IsPressed) vertical -= 1f;
                }
            }
            catch
            {
            }

            if (Mathf.Abs(horizontal) < 0.01f)
            {
                if (Input.GetKey(KeyCode.A)) horizontal -= 1f;
                if (Input.GetKey(KeyCode.D)) horizontal += 1f;
            }

            if (Mathf.Abs(vertical) < 0.01f)
            {
                if (Input.GetKey(KeyCode.W)) vertical += 1f;
                if (Input.GetKey(KeyCode.S)) vertical -= 1f;
            }

            float zoom = Mathf.Max(0.1f, GameCameras.instance.tk2dCam.ZoomFactor);
            float deltaTime = GetCameraDeltaTime();
            if (horizontal != 0f || vertical != 0f)
            {
                Vector2 direction = new Vector2(horizontal, vertical);
                if (direction.sqrMagnitude > 1f)
                {
                    direction.Normalize();
                }

                _freeCameraTarget += new Vector3(
                    direction.x * deltaTime * CameraMoveSpeed / zoom,
                    direction.y * deltaTime * CameraMoveSpeed / zoom,
                    0f);
            }

            Transform cameraTransform = GameCameras.instance.cameraController.transform;
            Vector3 cameraTarget = _freeCameraTarget;
            cameraTarget.z = cameraTransform.position.z;
            cameraTransform.position = Vector3.SmoothDamp(
                cameraTransform.position,
                cameraTarget,
                ref _freeCameraVelocity,
                FreeCameraSmoothTime,
                Mathf.Infinity,
                Mathf.Max(0.0001f, deltaTime));
        }

        private void UpdateFollowCamera()
        {
            Transform cameraTransform = GameCameras.instance != null &&
                                        GameCameras.instance.cameraController != null
                ? GameCameras.instance.cameraController.transform
                : null;
            if (cameraTransform == null)
            {
                return;
            }

            string currentScene = SafeCurrentScene();
            if (!string.IsNullOrWhiteSpace(_targetScene) &&
                !string.Equals(
                    _targetScene,
                    currentScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                _freeCameraTarget = cameraTransform.position;
                _freeCameraTarget.z = cameraTransform.position.z;
                return;
            }

            IClientPlayer target = GetTargetPlayer();
            if (target != null && target.IsInLocalScene && target.PlayerContainer != null)
            {
                _lastTargetPosition = target.PlayerContainer.transform.position;
                _freeCameraTarget = _lastTargetPosition + _cameraFollowOffset;
            }
            else
            {
                _freeCameraTarget = _lastTargetPosition + _cameraFollowOffset;
            }

            _freeCameraTarget.z = cameraTransform.position.z;
        }

        private bool ShouldUseNativeFollowCamera()
        {
            if (!_spectating ||
                !_followingTarget ||
                !((_mode == SpectatorMode.Free && !_roundDeathSpectator) ||
                  (_roundDeathSpectator && _roundDeathRespawnCompleted)))
            {
                return false;
            }

            string currentScene = SafeCurrentScene();
            if (!string.IsNullOrWhiteSpace(_targetScene) &&
                !string.Equals(
                    _targetScene,
                    currentScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            IClientPlayer target = GetTargetPlayer();
            return target != null &&
                   target.IsInLocalScene &&
                   target.PlayerContainer != null;
        }

        private void RefreshCameraOverrideMode()
        {
            CameraOverrideActive = _spectating && !ShouldUseNativeFollowCamera();
        }

        private void UpdateNativeFollowHero()
        {
            HeroController hero = HeroController.instance;
            if (hero == null)
            {
                return;
            }

            string currentScene = SafeCurrentScene();
            if (!string.IsNullOrWhiteSpace(_targetScene) &&
                !string.Equals(
                    _targetScene,
                    currentScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            IClientPlayer target = GetTargetPlayer();
            if (target == null || !target.IsInLocalScene || target.PlayerContainer == null)
            {
                return;
            }

            Vector3 targetPosition = target.PlayerContainer.transform.position;
            targetPosition.z = hero.transform.position.z;

            string currentSceneForSmoothing = SafeCurrentScene();
            bool resetSmoothing =
                !_nativeFollowPositionInitialized ||
                _nativeFollowSmoothedPlayerId != _targetPlayerId ||
                !string.Equals(
                    _nativeFollowSmoothedScene,
                    currentSceneForSmoothing,
                    StringComparison.OrdinalIgnoreCase);

            if (resetSmoothing)
            {
                _nativeFollowPosition = targetPosition;
                _nativeFollowVelocity = Vector3.zero;
                _nativeFollowPositionInitialized = true;
                _nativeFollowSmoothedPlayerId = _targetPlayerId;
                _nativeFollowSmoothedScene = currentSceneForSmoothing;
            }
            else
            {
                float deltaTime = GetCameraDeltaTime();
                _nativeFollowPosition = Vector3.SmoothDamp(
                    _nativeFollowPosition,
                    targetPosition,
                    ref _nativeFollowVelocity,
                    NativeFollowSmoothTime,
                    Mathf.Infinity,
                    Mathf.Max(0.0001f, deltaTime));
            }

            _nativeFollowPosition.z = targetPosition.z;
            hero.transform.position = _nativeFollowPosition;

            Rigidbody2D body = hero.GetComponent<Rigidbody2D>();
            if (body != null)
            {
                body.velocity = Vector2.zero;
                body.angularVelocity = 0f;
            }
        }

        private void UpdateZoom()
        {
            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.001f)
            {
                if (_followingTarget && _targetZoomInitialized)
                {
                    _followZoomAdjustment += scroll / 20f;
                    _desiredZoom = Mathf.Clamp(
                        _targetZoomFactor + _followZoomAdjustment,
                        MinimumZoom,
                        MaximumZoom);
                }
                else
                {
                    _desiredZoom = Mathf.Clamp(
                        _desiredZoom + scroll / 20f,
                        MinimumZoom,
                        MaximumZoom);
                }
            }

            float current = GameCameras.instance.tk2dCam.ZoomFactor;
            float deltaTime = Mathf.Max(0f, Time.unscaledDeltaTime);
            float blend = 1f - Mathf.Exp(-CameraZoomSmoothing * deltaTime);

            GameCameras.instance.tk2dCam.ZoomFactor = Mathf.Lerp(
                current,
                _desiredZoom,
                blend);
        }

        private void LateUpdate()
        {
            if (!_spectating)
            {
                SendLocalCameraStateIfDue();
                return;
            }

            ForceSpectatorCursorVisible();

            if (!_transitionInProgress)
            {
                _visionOverride.Apply(SafeCurrentScene());
                SuppressSpectatorVignette();
            }

            if (!_spectating || _transitionInProgress ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null)
            {
                return;
            }

            RefreshCameraOverrideMode();

            if (_followingTarget)
            {
                if (ShouldUseNativeFollowCamera())
                {
                    return;
                }

                UpdateFollowCamera();
                Transform followCamera = GameCameras.instance.cameraController.transform;
                Vector3 followPosition = _freeCameraTarget;
                followPosition.z = followCamera.position.z;
                followCamera.position = Vector3.SmoothDamp(
                    followCamera.position,
                    followPosition,
                    ref _followCameraVelocity,
                    FollowCameraSmoothTime,
                    Mathf.Infinity,
                    Mathf.Max(0.0001f, GetCameraDeltaTime()));
                TryCompleteFollowLockFadeIfAttached(false);
                return;
            }

        }

        private static float GetCameraDeltaTime()
        {
            return Mathf.Max(0f, Time.unscaledDeltaTime);
        }

        private void BeginFollowLockFade(ushort targetPlayerId)
        {
            float now = Time.unscaledTime;
            if (_followLockFadeActive)
            {
                _followLockFadeTargetPlayerId = targetPlayerId;
                _followLockFadeReleaseRequested = false;
                if (_followLockFadeRevealing)
                {
                    _followLockFadeRevealing = false;
                    _followLockFadeStartedAt = now - FollowLockFadeOutDuration;
                    _followLockFadeRevealStartedAt = 0f;
                }

                return;
            }

            _followLockFadeActive = true;
            _followLockFadeReleaseRequested = false;
            _followLockFadeRevealing = false;
            _followLockFadeStartedAt = now;
            _followLockFadeRevealStartedAt = 0f;
            _followLockFadeTargetPlayerId = targetPlayerId;
        }

        private void RequestFollowLockFadeRelease()
        {
            if (!_followLockFadeActive)
            {
                return;
            }

            _followLockFadeReleaseRequested = true;
            UpdateFollowLockFade();
        }

        private void UpdateFollowLockFade()
        {
            if (!_followLockFadeActive)
            {
                return;
            }

            float now = Time.unscaledTime;
            if (!_followLockFadeReleaseRequested &&
                now - _followLockFadeStartedAt >= FollowLockFadeTimeout)
            {
                _followLockFadeReleaseRequested = true;
            }

            if (!_followLockFadeRevealing)
            {
                if (_followLockFadeReleaseRequested &&
                    now - _followLockFadeStartedAt >= FollowLockFadeOutDuration)
                {
                    _followLockFadeRevealing = true;
                    _followLockFadeRevealStartedAt = now;
                }

                return;
            }

            if (now - _followLockFadeRevealStartedAt >= FollowLockFadeInDuration)
            {
                ClearFollowLockFade();
            }
        }

        private float GetFollowLockFadeAlpha()
        {
            if (!_followLockFadeActive)
            {
                return 0f;
            }

            if (_followLockFadeRevealing)
            {
                return 1f - Mathf.Clamp01(
                    (Time.unscaledTime - _followLockFadeRevealStartedAt) /
                    FollowLockFadeInDuration);
            }

            return Mathf.Clamp01(
                (Time.unscaledTime - _followLockFadeStartedAt) /
                FollowLockFadeOutDuration);
        }

        private void BeginClickSceneTransitionFade()
        {
            if (_clickTransitionRevealCoroutine != null)
            {
                StopCoroutine(_clickTransitionRevealCoroutine);
                _clickTransitionRevealCoroutine = null;
            }

            _clickSceneTransitionFadeActive = true;
            _clickSceneTransitionFadeRevealing = false;
            _clickSceneTransitionFadeStartedAt = Time.unscaledTime;
            _clickSceneTransitionFadeRevealStartedAt = 0f;
            _clickSceneTransitionFadeRevealStartAlpha = 1f;
        }

        private void BeginClickSceneTransitionFadeIn(bool waitUntilFullyOpaque)
        {
            if (!_clickSceneTransitionFadeActive)
            {
                return;
            }

            bool wasRevealing = _clickSceneTransitionFadeRevealing;
            float currentAlpha = GetClickSceneTransitionFadeAlpha();
            float now = Time.unscaledTime;
            _clickSceneTransitionFadeRevealing = true;

            if (waitUntilFullyOpaque && !wasRevealing)
            {
                _clickSceneTransitionFadeRevealStartAlpha = 1f;
                _clickSceneTransitionFadeRevealStartedAt = Mathf.Max(
                    now,
                    _clickSceneTransitionFadeStartedAt + ClickTransitionFadeDuration);
            }
            else
            {
                _clickSceneTransitionFadeRevealStartAlpha = currentAlpha;
                _clickSceneTransitionFadeRevealStartedAt = now;
            }
        }

        private IEnumerator RevealClickTransitionAfterCameraSettles()
        {
            float deadline = Time.unscaledTime + ExitCameraSettleTimeout;
            int stableFrames = 0;
            Vector3 previousPosition = Vector3.zero;
            bool hasPreviousPosition = false;

            while (_spectating &&
                   _clickSceneTransitionFadeActive &&
                   !_transitionInProgress &&
                   Time.unscaledTime < deadline)
            {
                Transform cameraTransform = GameCameras.instance != null &&
                                            GameCameras.instance.cameraController != null
                    ? GameCameras.instance.cameraController.transform
                    : null;

                if (cameraTransform == null)
                {
                    stableFrames = 0;
                    hasPreviousPosition = false;
                    yield return null;
                    continue;
                }

                Vector3 currentPosition = cameraTransform.position;
                if (hasPreviousPosition &&
                    (currentPosition - previousPosition).sqrMagnitude <= 0.0004f)
                {
                    stableFrames++;
                }
                else
                {
                    stableFrames = 0;
                }

                previousPosition = currentPosition;
                hasPreviousPosition = true;
                if (stableFrames >= 2)
                {
                    break;
                }

                yield return null;
            }

            if (_clickSceneTransitionFadeActive && !_transitionInProgress)
            {
                BeginClickSceneTransitionFadeIn(false);
            }

            _clickTransitionRevealCoroutine = null;
        }

        private void UpdateClickSceneTransitionFade()
        {
            if (_clickSceneTransitionFadeActive &&
                _clickSceneTransitionFadeRevealing &&
                Time.unscaledTime - _clickSceneTransitionFadeRevealStartedAt >=
                ClickTransitionFadeDuration)
            {
                ClearClickSceneTransitionFade();
            }
        }

        private float GetClickSceneTransitionFadeAlpha()
        {
            if (!_clickSceneTransitionFadeActive)
            {
                return 0f;
            }

            if (_clickSceneTransitionFadeRevealing)
            {
                return Mathf.Lerp(
                    _clickSceneTransitionFadeRevealStartAlpha,
                    0f,
                    Mathf.Clamp01(
                        (Time.unscaledTime - _clickSceneTransitionFadeRevealStartedAt) /
                        ClickTransitionFadeDuration));
            }

            return Mathf.Clamp01(
                (Time.unscaledTime - _clickSceneTransitionFadeStartedAt) /
                ClickTransitionFadeDuration);
        }

        private void ClearClickSceneTransitionFade()
        {
            _clickSceneTransitionFadeActive = false;
            _clickSceneTransitionFadeRevealing = false;
            _clickTransitionRevealCoroutine = null;
            _clickSceneTransitionFadeStartedAt = 0f;
            _clickSceneTransitionFadeRevealStartedAt = 0f;
            _clickSceneTransitionFadeRevealStartAlpha = 1f;
        }

        private void DrawFollowLockFade()
        {
            UpdateFadeOverlay();
        }

        private void UpdateFadeOverlay()
        {
            float alpha = Mathf.Max(
                GetFollowLockFadeAlpha(),
                GetClickSceneTransitionFadeAlpha());
            SpectatorFadeOverlay.SetAlpha(alpha);
        }

        private void TryCompleteFollowLockFadeIfAttached(bool nativeCameraUpdated)
        {
            if (!_followLockFadeActive ||
                !_spectating ||
                !_followingTarget ||
                !_hasTarget ||
                _targetPlayerId != _followLockFadeTargetPlayerId ||
                _transitionInProgress)
            {
                return;
            }

            string currentScene = SafeCurrentScene();
            if (string.IsNullOrWhiteSpace(currentScene) ||
                !string.Equals(
                    _targetScene,
                    currentScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            IClientPlayer target = GetTargetPlayer();
            if (target == null ||
                !target.IsInLocalScene ||
                target.PlayerContainer == null)
            {
                return;
            }

            Scene targetScene = target.PlayerContainer.scene;
            if (!targetScene.IsValid() ||
                !targetScene.isLoaded ||
                !string.Equals(
                    targetScene.name,
                    currentScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            Vector3 targetPosition = target.PlayerContainer.transform.position;
            _lastTargetPosition = targetPosition;

            if (!nativeCameraUpdated)
            {
                if (ShouldUseNativeFollowCamera())
                {
                    return;
                }

                Transform cameraTransform = GameCameras.instance != null &&
                                           GameCameras.instance.cameraController != null
                    ? GameCameras.instance.cameraController.transform
                    : null;
                if (cameraTransform == null)
                {
                    return;
                }

                Vector3 cameraPosition = targetPosition + _cameraFollowOffset;
                cameraPosition.z = cameraTransform.position.z;
                cameraTransform.position = cameraPosition;
                _freeCameraTarget = cameraPosition;
            }

            RequestFollowLockFadeRelease();
        }

        private void ClearFollowLockFade()
        {
            _followLockFadeActive = false;
            _followLockFadeReleaseRequested = false;
            _followLockFadeRevealing = false;
            _followLockFadeStartedAt = 0f;
            _followLockFadeRevealStartedAt = 0f;
            _followLockFadeTargetPlayerId = 0;
        }

        private void ToggleCameraMode()
        {
            if (_followingTarget)
            {
                Transform cameraTransform =
                    GameCameras.instance.cameraController.transform;

                _freeCameraTarget = cameraTransform.position;
                _freeCameraVelocity = Vector3.zero;
                _followCameraVelocity = Vector3.zero;
                _followingTarget = false;
                _hasTarget = false;
                RequestFollowLockFadeRelease();
                RefreshCameraOverrideMode();
                return;
            }

            IClientPlayer nearest = FindNearestPlayer();
            if (nearest == null)
            {
                return;
            }

            SetTarget(nearest);
            _followingTarget = true;
            BeginFollowLockFade(nearest.Id);
            RefreshCameraOverrideMode();
        }

        private void CycleTarget(int direction)
        {
            if (!_followingTarget)
            {
                return;
            }

            List<IClientPlayer> players = GetEligiblePlayers();
            if (players.Count == 0)
            {
                _followingTarget = false;
                _hasTarget = false;
                RequestFollowLockFadeRelease();
                RefreshCameraOverrideMode();
                return;
            }

            int currentIndex = players.FindIndex(
                player => player.Id == _targetPlayerId);

            int nextIndex;
            if (currentIndex < 0)
            {
                nextIndex = direction >= 0 ? 0 : players.Count - 1;
            }
            else
            {
                nextIndex = (currentIndex + direction + players.Count) % players.Count;
            }

            IClientPlayer nextTarget = players[nextIndex];
            bool targetIsInLocalScene =
                nextTarget.IsInLocalScene &&
                nextTarget.PlayerContainer != null &&
                nextTarget.PlayerContainer.scene.IsValid() &&
                nextTarget.PlayerContainer.scene.isLoaded &&
                string.Equals(
                    nextTarget.PlayerContainer.scene.name,
                    SafeCurrentScene(),
                    StringComparison.OrdinalIgnoreCase);

            if (!targetIsInLocalScene)
            {
                BeginFollowLockFade(nextTarget.Id);
            }

            SetTarget(nextTarget);
        }

        private IClientPlayer FindNearestPlayer()
        {
            if (_api == null || _api.ClientManager == null)
            {
                return null;
            }

            List<IClientPlayer> players = GetEligiblePlayers();
            return FindNearestPlayer(players);
        }

        private IClientPlayer FindNearestPlayer(List<IClientPlayer> players)
        {
            if (players == null || players.Count == 0 ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null)
            {
                return null;
            }

            Vector3 origin = GameCameras.instance.cameraController.transform.position;
            IClientPlayer localSceneNearest = players
                .Where(player => player.IsInLocalScene && player.PlayerContainer != null)
                .OrderBy(player =>
                    (player.PlayerContainer.transform.position - origin).sqrMagnitude)
                .FirstOrDefault();

            return localSceneNearest ?? players.FirstOrDefault();
        }

        private List<IClientPlayer> GetEligiblePlayers()
        {
            if (_api == null || _api.ClientManager == null)
            {
                return new List<IClientPlayer>();
            }

            return _api.ClientManager.Players
                .Where(player =>
                    player != null &&
                    (_isRemoteSpectator == null || !_isRemoteSpectator(player.Id)) &&
                    (_mode != SpectatorMode.Round ||
                     !SpectatorClientAddon.IsRoundPlayerDead(player.Id)))
                .OrderBy(player => player.Id)
                .ToList();
        }

        private IClientPlayer GetTargetPlayer()
        {
            if (!_hasTarget || _api == null || _api.ClientManager == null)
            {
                return null;
            }

            IClientPlayer player = _api.ClientManager.GetPlayer(_targetPlayerId);
            if (player == null ||
                (_isRemoteSpectator != null && _isRemoteSpectator(player.Id)))
            {
                return null;
            }

            return player;
        }

        private void SetTarget(IClientPlayer player)
        {
            ClearPendingTargetInfoPackets();
            if (player == null)
            {
                _hasTarget = false;
                _followingTarget = false;
                _nativeFollowPositionInitialized = false;
                _nativeFollowSmoothedPlayerId = 0;
                _nativeFollowSmoothedScene = string.Empty;
                RequestFollowLockFadeRelease();
                RefreshCameraOverrideMode();
                return;
            }

            _targetPlayerId = player.Id;
            _followCameraVelocity = Vector3.zero;
            _nativeFollowVelocity = Vector3.zero;
            _nativeFollowSmoothedPlayerId = player.Id;
            _nativeFollowSmoothedScene = SafeCurrentScene();
            _nativeFollowPositionInitialized =
                player.IsInLocalScene &&
                player.PlayerContainer != null;
            if (_nativeFollowPositionInitialized)
            {
                _nativeFollowPosition =
                    player.PlayerContainer.transform.position;
            }
            if (_followLockFadeActive && !_followLockFadeRevealing)
            {
                _followLockFadeTargetPlayerId = player.Id;
            }
            _hasTarget = true;
            _lastTargetPosition = player.IsInLocalScene && player.PlayerContainer != null
                ? player.PlayerContainer.transform.position
                : (GameCameras.instance != null && GameCameras.instance.cameraController != null
                    ? GameCameras.instance.cameraController.transform.position
                    : Vector3.zero);
            _targetScene = SafeCurrentScene();
            _pendingTargetTransitionScene = string.Empty;
            _pendingTargetTransitionSamples = 0;
            _pendingTargetTransitionStartedAt = -1f;
            _targetEntryGateName = string.Empty;
            _targetEntryGateKnown = false;
            _targetSceneTransitionMetadataAvailable = false;
            _targetSceneLoadVisualization = (int)GameManager.SceneLoadVisualizations.Default;
            _targetPreventCameraFadeOut = false;
            _targetWaitForSceneTransitionCameraFade = true;
            _targetZoomInitialized = false;
            _targetZoomFactor = 1f;
            _followZoomAdjustment = 0f;

            RequestTargetInfoImmediately();
        }

        private void RequestTargetInfoImmediately()
        {
            if (_hasTarget && _requestTargetInfo != null)
            {
                _requestTargetInfo(_targetPlayerId);
            }
        }

        public void OnTargetInfoReceived(TargetInfoPacket packet)
        {
            if (packet == null)
            {
                return;
            }

            lock (_targetInfoSync)
            {
                _pendingTargetInfoPackets[packet.TargetPlayerId] = packet;
            }
        }

        private void ProcessPendingTargetInfoPackets()
        {
            TargetInfoPacket packet = null;
            ushort targetPlayerId = _targetPlayerId;

            lock (_targetInfoSync)
            {
                _pendingTargetInfoPackets.TryGetValue(
                    targetPlayerId,
                    out packet);
                _pendingTargetInfoPackets.Clear();
            }

            if (packet != null)
            {
                ProcessTargetInfoPacket(packet);
            }
        }

        private void ClearPendingTargetInfoPackets()
        {
            lock (_targetInfoSync)
            {
                _pendingTargetInfoPackets.Clear();
            }
        }

        private void ProcessTargetInfoPacket(TargetInfoPacket packet)
        {
            if (!_spectating || !_followingTarget || !_hasTarget || packet == null ||
                packet.TargetPlayerId != _targetPlayerId)
            {
                return;
            }

            if (!packet.Exists ||
                (_mode == SpectatorMode.Round &&
                 SpectatorClientAddon.IsRoundPlayerDead(packet.TargetPlayerId)))
            {
                CycleTarget(1);
                return;
            }

            string receivedScene = packet.SceneName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(receivedScene))
            {
                return;
            }

            string currentScene = SafeCurrentScene();
            bool sceneChanged = !string.Equals(
                currentScene,
                receivedScene,
                StringComparison.OrdinalIgnoreCase);

            float cameraZ = GameCameras.instance != null &&
                            GameCameras.instance.cameraController != null
                ? GameCameras.instance.cameraController.transform.position.z
                : _lastTargetPosition.z;

            if (IsFinite(packet.X) && IsFinite(packet.Y))
            {
                _lastTargetPosition = new Vector3(
                    packet.X,
                    packet.Y,
                    cameraZ);
            }

            bool targetEnteredDifferentScene = !string.Equals(
                _targetScene,
                receivedScene,
                StringComparison.OrdinalIgnoreCase);
            if (sceneChanged &&
                _followingTarget &&
                (!_followLockFadeActive || _followLockFadeTargetPlayerId != _targetPlayerId))
            {
                BeginFollowLockFade(_targetPlayerId);
            }
            _targetScene = receivedScene;

            if (targetEnteredDifferentScene && !packet.CameraStateAvailable)
            {
                _targetEntryGateName = string.Empty;
                _targetEntryGateKnown = false;
                _targetSceneTransitionMetadataAvailable = false;
                _targetSceneLoadVisualization = (int)GameManager.SceneLoadVisualizations.Default;
                _targetPreventCameraFadeOut = false;
                _targetWaitForSceneTransitionCameraFade = true;
            }

            if (packet.CameraStateAvailable)
            {
                _targetSceneTransitionMetadataAvailable = true;
                _targetSceneLoadVisualization = packet.SceneLoadVisualization;
                _targetPreventCameraFadeOut = packet.PreventCameraFadeOut;
                _targetWaitForSceneTransitionCameraFade = packet.WaitForSceneTransitionCameraFade;
            }

            if (packet.CameraStateAvailable &&
                IsFinite(packet.ZoomFactor))
            {
                _targetEntryGateName = packet.EntryGateName ?? string.Empty;
                _targetEntryGateKnown = packet.EntryGateKnown;
                _targetZoomFactor = Mathf.Clamp(
                    packet.ZoomFactor,
                    MinimumZoom,
                    MaximumZoom);
                if (!_targetZoomInitialized)
                {
                    _followZoomAdjustment = 0f;
                    _targetZoomInitialized = true;
                }

                _desiredZoom = Mathf.Clamp(
                    _targetZoomFactor + _followZoomAdjustment,
                    MinimumZoom,
                    MaximumZoom);
            }

            IClientPlayer target = GetTargetPlayer();
            if (!sceneChanged && target != null && target.IsInLocalScene &&
                target.PlayerContainer != null)
            {
                _lastTargetPosition = target.PlayerContainer.transform.position;
                _pendingTargetTransitionScene = string.Empty;
                _pendingTargetTransitionSamples = 0;
                _pendingTargetTransitionStartedAt = -1f;
                return;
            }

            if (!sceneChanged)
            {
                _pendingTargetTransitionScene = string.Empty;
                _pendingTargetTransitionSamples = 0;
                _pendingTargetTransitionStartedAt = -1f;
                return;
            }

            if (string.Equals(
                    _pendingTargetTransitionScene,
                    receivedScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                _pendingTargetTransitionSamples++;
            }
            else
            {
                _pendingTargetTransitionScene = receivedScene;
                _pendingTargetTransitionSamples = 1;
                _pendingTargetTransitionStartedAt = Time.unscaledTime;
            }

            if (_transitionInProgress)
            {
                return;
            }

            bool targetGateHasName =
                _targetEntryGateKnown &&
                !string.IsNullOrWhiteSpace(_targetEntryGateName);
            TransitionPoint point = FindTransitionToScene(receivedScene);
            bool sourcePointGateAvailable = point != null &&
                                            !string.IsNullOrWhiteSpace(point.entryPoint);
            bool gateWaitExpired = _pendingTargetTransitionStartedAt >= 0f &&
                                   Time.unscaledTime - _pendingTargetTransitionStartedAt >=
                                   TargetSceneGateWaitTimeout;

            if (!targetGateHasName && !sourcePointGateAvailable)
            {
                if (_pendingTargetTransitionSamples < 2 || !gateWaitExpired)
                {
                    return;
                }

                _pendingTargetTransitionStartedAt = Time.unscaledTime;
                BeginFollowSceneTransition(
                    receivedScene,
                    "door",
                    null);
                return;
            }

            string gate = targetGateHasName
                ? _targetEntryGateName
                : point.entryPoint;
            BeginFollowSceneTransition(receivedScene, gate, point);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        public void OnRemoteSpectatorStateChanged(
            ushort playerId,
            bool isSpectating)
        {
            if (_spectating && _followingTarget &&
                _hasTarget && playerId == _targetPlayerId && isSpectating)
            {
                CycleTarget(1);
            }
        }

        private void DrawPauseEntryButton()
        {
            const float width = 86f;
            const float height = 66f;

            Rect rect = new Rect(
                18f,
                Screen.height - height - 18f,
                width,
                height);

            GUI.Box(rect, GUIContent.none);

            Rect iconRect = new Rect(
                rect.x + 17f,
                rect.y + 5f,
                52f,
                40f);

            if (SpectatorAssets.Binoculars != null)
            {
                GUI.DrawTexture(
                    iconRect,
                    SpectatorAssets.Binoculars,
                    ScaleMode.ScaleToFit,
                    true);
            }

            bool roundActive = SpectatorClientAddon.IsRoundActive();
            GUI.enabled = !roundActive;
            if (GUI.Button(
                    new Rect(rect.x + 4f, rect.y + 46f, rect.width - 8f, 17f),
                    roundActive ? "Round active" : "Spectate",
                    _buttonStyle))
            {
                BeginSpectating();
            }
            GUI.enabled = true;
        }

        private void DrawSpectatorControls()
        {
            const float modeWidth = 48f;
            const float arrowWidth = 56f;
            const float centralWidth = 142f;
            const float exitWidth = 62f;
            const float height = 43f;
            const float spacing = 6f;

            float totalWidth =
                modeWidth + arrowWidth * 2f + centralWidth + exitWidth + spacing * 4f;
            float left = (Screen.width - totalWidth) * 0.5f;
            float top = Screen.height - height - 18f;

            Rect modeRect = new Rect(left, top, modeWidth, height);
            Rect leftRect = new Rect(modeRect.xMax + spacing, top, arrowWidth, height);
            Rect centerRect = new Rect(leftRect.xMax + spacing, top, centralWidth, height);
            Rect rightRect = new Rect(centerRect.xMax + spacing, top, arrowWidth, height);
            Rect transitionRect = new Rect(rightRect.xMax + spacing, top, exitWidth, height);

            if (GUI.Button(modeRect, GUIContent.none, _buttonStyle))
            {
                TogglePolicyMode();
            }

            if (SpectatorAssets.Binoculars != null)
            {
                GUI.DrawTexture(
                    new Rect(modeRect.x + 7f, modeRect.y + 7f, modeRect.width - 14f, modeRect.height - 14f),
                    SpectatorAssets.Binoculars,
                    ScaleMode.ScaleToFit,
                    true);
            }

            bool canCycle = _followingTarget && GetEligiblePlayers().Count > 1;
            GUI.enabled = canCycle;
            if (GUI.Button(leftRect, GUIContent.none, _buttonStyle))
            {
                CycleTarget(-1);
            }
            DrawDirectionCursor(leftRect, 0f);

            GUI.enabled = true;
            string centreText = _mode == SpectatorMode.Round && _roundDeathSpectator
                ? "RETURN TO BENCH"
                : (_followingTarget ? "FREE CAMERA" : "FOLLOW PLAYER");
            if (GUI.Button(centerRect, centreText, _buttonStyle))
            {
                if (_mode == SpectatorMode.Round && _roundDeathSpectator)
                {
                    RequestReturnToBench();
                }
                else
                {
                    ToggleCameraMode();
                }
            }

            GUI.enabled = canCycle;
            if (GUI.Button(rightRect, GUIContent.none, _buttonStyle))
            {
                CycleTarget(1);
            }
            DrawDirectionCursor(rightRect, 180f);

            GUI.enabled = true;
            string transitionText = _showTransitions ? "HIDE EXIT" : "EXITS";
            if (GUI.Button(transitionRect, transitionText, _buttonStyle))
            {
                _showTransitions = !_showTransitions;
                RefreshTransitionCache();
            }
        }

        private void DrawDirectionCursor(Rect rect, float rotation)
        {
            if (SpectatorAssets.CursorArrow == null)
            {
                GUI.Label(rect, rotation < 90f ? "<" : ">", _buttonStyle);
                return;
            }

            const float size = 23f;
            Rect imageRect = new Rect(
                rect.center.x - size * 0.5f,
                rect.center.y - size * 0.5f,
                size,
                size);

            Matrix4x4 previous = GUI.matrix;
            GUIUtility.RotateAroundPivot(rotation, imageRect.center);
            GUI.DrawTexture(imageRect, SpectatorAssets.CursorArrow, ScaleMode.ScaleToFit, true);
            GUI.matrix = previous;
        }

        private void DrawTransitionMarkers()
        {
            RefreshTransitionCacheIfNeeded();
            Camera worldCamera = GetWorldCamera();
            if (worldCamera == null)
            {
                return;
            }

            foreach (TransitionPoint point in _transitionPoints)
            {
                if (point == null || point.gameObject == null ||
                    !point.gameObject.scene.IsValid() ||
                    !point.gameObject.scene.isLoaded)
                {
                    continue;
                }

                Vector3 screen = worldCamera.WorldToScreenPoint(point.transform.position);
                if (screen.z <= 0f)
                {
                    screen.x = Mathf.Clamp(screen.x, 22f, Screen.width - 22f);
                    screen.y = Mathf.Clamp(screen.y, 22f, Screen.height - 90f);
                }

                float x = Mathf.Clamp(screen.x, 28f, Screen.width - 28f);
                float y = Mathf.Clamp(Screen.height - screen.y, 48f, Screen.height - 82f);
                Rect marker = new Rect(x - 34f, y - 18f, 68f, 36f);
                bool hasDestination = !string.IsNullOrWhiteSpace(point.targetScene);
                string label = GetTransitionShortName(point);

                if (!hasDestination)
                {
                    GUI.Box(marker, label, _smallLabelStyle);
                    continue;
                }

                if (GUI.Button(marker, label, _smallLabelStyle))
                {
                    _followingTarget = false;
                    _hasTarget = false;
                    RequestFollowLockFadeRelease();
                    RefreshCameraOverrideMode();

                    BeginSceneTransition(
                        point.targetScene,
                        point.entryPoint ?? string.Empty,
                        point.name);
                    break;
                }
            }
        }

        private void DrawStatus()
        {
            string mode = _mode == SpectatorMode.Round
                ? "ROUND SPECTATOR"
                : (_followingTarget ? "FOLLOWING" : "FREE CAMERA");
            string targetName = string.Empty;

            if (_followingTarget)
            {
                IClientPlayer target = GetTargetPlayer();
                targetName = target != null ? target.Username : ("Player " + _targetPlayerId);
            }

            string controls = _mode == SpectatorMode.Round
                ? "Arrows switch player   •   Center returns"
                : "WASD move   •   Wheel zoom   •   Center follows player";
            if (_roundEndedWaitingForRespawn || _returnToBenchRequested)
            {
                mode = "WAITING FOR BENCH RESPAWN";
                controls = "The character stays hidden until the death respawn completes";
                targetName = string.Empty;
            }

            string text = string.IsNullOrWhiteSpace(targetName)
                ? mode + "   •   " + controls + "   •   Space exit"
                : mode + "  •  " + targetName + "   •   " + controls + "   •   Space exit";

            GUI.Label(
                new Rect(12f, 10f, Screen.width - 24f, 30f),
                text,
                _labelStyle);
        }

        private void EnsureGuiStyles()
        {
            if (_buttonStyle != null)
            {
                return;
            }

            _buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true
            };

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white }
            };

            _smallLabelStyle = new GUIStyle(_buttonStyle)
            {
                fontSize = 10,
                wordWrap = true
            };
        }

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

            TransitionPoint[] found =
                Object.FindObjectsOfType<TransitionPoint>();

            if (found == null || found.Length == 0)
            {
                _transitionPoints = new TransitionPoint[0];
                return;
            }

            Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            string currentSceneName = SafeCurrentScene();
            if (string.IsNullOrWhiteSpace(currentSceneName) && activeScene.IsValid())
            {
                currentSceneName = activeScene.name;
            }

            _transitionPoints = found
                .Where(point =>
                    point != null &&
                    point.gameObject != null &&
                    point.gameObject.scene.IsValid() &&
                    point.gameObject.scene.isLoaded &&
                    string.Equals(
                        point.gameObject.scene.name,
                        currentSceneName,
                        StringComparison.OrdinalIgnoreCase))
                .GroupBy(point => point.GetInstanceID())
                .Select(group => group.First())
                .ToArray();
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
            string currentScene = SafeCurrentScene();
            Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();

            return _transitionPoints
                .Where(point => point != null &&
                                point.gameObject != null &&
                                !string.IsNullOrWhiteSpace(point.entryPoint) &&
                                point.gameObject.scene.IsValid() &&
                                point.gameObject.scene.isLoaded &&
                                (string.IsNullOrWhiteSpace(currentScene)
                                    ? activeScene.IsValid() &&
                                      string.Equals(
                                          point.gameObject.scene.name,
                                          activeScene.name,
                                          StringComparison.OrdinalIgnoreCase)
                                    : string.Equals(
                                        point.gameObject.scene.name,
                                        currentScene,
                                        StringComparison.OrdinalIgnoreCase)) &&
                                string.Equals(
                                    point.targetScene,
                                    sceneName,
                                    StringComparison.OrdinalIgnoreCase))
                .OrderBy(point =>
                    (point.transform.position - origin).sqrMagnitude)
                .FirstOrDefault();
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
                if (!_followLockFadeActive || _followLockFadeTargetPlayerId != _targetPlayerId)
                {
                    BeginFollowLockFade(_targetPlayerId);
                }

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
                    Visualization = customTransition.sceneLoadVisualization,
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
            if (Camera.main != null)
            {
                return Camera.main;
            }

            if (GameCameras.instance != null)
            {
                if (GameCameras.instance.tk2dCam != null)
                {
                    Camera camera =
                        GameCameras.instance.tk2dCam.GetComponent<Camera>();
                    if (camera != null)
                    {
                        return camera;
                    }
                }

                if (GameCameras.instance.cameraController != null)
                {
                    return GameCameras.instance.cameraController.GetComponentInChildren<Camera>();
                }
            }

            return null;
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

        private void SendLocalCameraStateIfDue()
        {
            if (_sendCameraState == null ||
                Time.unscaledTime < _nextCameraStateSendAt ||
                GameManager.instance == null ||
                HeroController.instance == null ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null ||
                GameCameras.instance.tk2dCam == null)
            {
                return;
            }

            _nextCameraStateSendAt = Time.unscaledTime + CameraStateSendInterval;
            string sceneName = SafeCurrentScene();
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                return;
            }

            bool entryGateKnown = string.Equals(
                _lastEntryGateScene,
                sceneName,
                StringComparison.OrdinalIgnoreCase);
            string entryGate = string.Empty;

            if (entryGateKnown && GameManager.instance != null)
            {
                try
                {
                    entryGate = GameManager.instance.GetEntryGateName() ?? string.Empty;
                }
                catch
                {
                    entryGate = string.Empty;
                }

                if (string.IsNullOrWhiteSpace(entryGate))
                {
                    entryGate = _lastEntryGateName ?? string.Empty;
                }

                entryGate = entryGate.Trim();
                entryGateKnown = !string.IsNullOrWhiteSpace(entryGate);
            }

            float zoomFactor = GameCameras.instance.tk2dCam.ZoomFactor;
            if (!IsFinite(zoomFactor))
            {
                return;
            }

            _sendCameraState(new SpectatorCameraStatePacket(
                sceneName,
                Mathf.Clamp(zoomFactor, MinimumZoom, MaximumZoom),
                entryGateKnown,
                entryGate,
                _lastSceneLoadVisualization,
                _lastPreventCameraFadeOut,
                _lastWaitForSceneTransitionCameraFade,
                _lastAlwaysUnloadUnusedAssets));
        }

        private void OnGameManagerBeginSceneTransition(
            On.GameManager.orig_BeginSceneTransition orig,
            GameManager self,
            GameManager.SceneLoadInfo info)
        {
            bool captureLocalTransitionInfo = !_spectating && info != null;
            bool spectatorTransition = _spectating && _transitionInProgress && info != null;
            bool followTransition = spectatorTransition && _followTransitionArmed &&
                                    string.Equals(
                                        info.SceneName,
                                        _transitionDestinationScene,
                                        StringComparison.OrdinalIgnoreCase);
            if (spectatorTransition)
            {
                _visionOverride.Restore();
            }

            orig(self, info);

            if (captureLocalTransitionInfo && info != null)
            {
                _lastEntryGateScene = info.SceneName ?? string.Empty;
                _lastEntryGateName = info.EntryGateName ?? string.Empty;
                _lastSceneLoadVisualization = (int)info.Visualization;
                _lastPreventCameraFadeOut = info.PreventCameraFadeOut;
                _lastWaitForSceneTransitionCameraFade = info.WaitForSceneTransitionCameraFade;
                _lastAlwaysUnloadUnusedAssets = info.AlwaysUnloadUnusedAssets;
            }

            if (spectatorTransition && info != null &&
                !string.IsNullOrWhiteSpace(info.SceneName))
            {
                _transitionDestinationScene = info.SceneName;
                if (!string.IsNullOrWhiteSpace(info.EntryGateName))
                {
                    _transitionDestinationEntryGateName = info.EntryGateName;
                }
            }

            if (followTransition)
            {
                _followTransitionArmed = false;
            }
        }

        private void NotifySpectatorStateChanged(SpectatorMode mode)
        {
            if (_sendSpectatorState == null)
            {
                return;
            }

            unchecked
            {
                _stateRequestSequence++;
                if (_stateRequestSequence == 0)
                {
                    _stateRequestSequence++;
                }
            }

            _latestStateRequestId = _stateRequestSequence;
            _sendSpectatorState(mode, _latestStateRequestId);
        }

        public void OnSpectatorStateResponse(SpectatorStateResponsePacket packet)
        {
            if (packet == null ||
                packet.RequestId == 0 ||
                packet.RequestId != _latestStateRequestId ||
                packet.Accepted)
            {
                return;
            }

            ApplyAuthoritativeSpectatorMode(packet.CurrentMode);
        }

        private void ApplyAuthoritativeSpectatorMode(SpectatorMode mode)
        {
            if (mode != SpectatorMode.Free && mode != SpectatorMode.Round)
            {
                if (_spectating)
                {
                    StopSpectating(false);
                }

                return;
            }

            if (!_spectating)
            {
                Vector3 restorePosition = _frozenHeroPosition;
                Quaternion restoreRotation = _frozenHeroRotation;
                HeroController hero = HeroController.instance;
                if (hero != null)
                {
                    hero.transform.position = restorePosition;
                    hero.transform.rotation = restoreRotation;
                }

                if (BeginSpectating(mode, false, false))
                {
                    _frozenHeroPosition = restorePosition;
                    _frozenHeroRotation = restoreRotation;
                }

                return;
            }

            if (_mode != mode)
            {
                SetSpectatorMode(mode, false);
            }
        }

        private void TryStopSpectatingFromUser()
        {
            if (_roundDeathSpectator)
            {
                if (SpectatorClientAddon.IsRoundActive())
                {
                    _returnToBenchRequested = true;
                    return;
                }

                StopSpectating();
                return;
            }

            if (SpectatorClientAddon.IsRoundActive())
            {
                return;
            }

            BeginSafeSpectatorExit();
        }

        private void BeginSafeSpectatorExit()
        {
            if (!_spectating || _exitRespawnSequenceRunning ||
                SpectatorClientAddon.IsRoundActive())
            {
                return;
            }

            string sceneName = SafeCurrentScene();
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                sceneName = activeScene.IsValid() ? activeScene.name : string.Empty;
            }

            if (string.IsNullOrWhiteSpace(sceneName))
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Cannot exit spectator mode because the active scene is unknown.");
                return;
            }

            HeroController hero = HeroController.instance;
            Vector3 origin = hero != null
                ? hero.transform.position
                : _frozenHeroPosition;

            CaptureExitHazardRespawn(sceneName, origin);

            _exitRespawnSequenceRunning = true;
            _exitRespawnAfterReload = true;
            _exitAfterSceneTransition = false;
            _exitInputArmed = false;
            _exitInputUnlockAt = Time.unscaledTime + 0.25f;
            _exitRespawnScene = sceneName;
            _followingTarget = false;
            _hasTarget = false;
            _targetScene = string.Empty;
            _pendingTargetTransitionScene = string.Empty;
            _pendingTargetTransitionSamples = 0;
            _pendingTargetTransitionStartedAt = -1f;
            if (_followLockFadeActive)
            {
                _followLockFadeRevealing = false;
                _followLockFadeReleaseRequested = false;
                _followLockFadeStartedAt = Time.unscaledTime - FollowLockFadeOutDuration;
                _followLockFadeRevealStartedAt = 0f;
            }

            if (GameCameras.instance != null &&
                GameCameras.instance.cameraController != null)
            {
                _freeCameraTarget =
                    GameCameras.instance.cameraController.transform.position;
            }

            CameraOverrideActive = true;
            if (_clickTransitionRevealCoroutine != null)
            {
                StopCoroutine(_clickTransitionRevealCoroutine);
                _clickTransitionRevealCoroutine = null;
            }

            if (!_clickSceneTransitionFadeActive || _clickSceneTransitionFadeRevealing)
            {
                BeginClickSceneTransitionFade();
            }
            else
            {
                _clickSceneTransitionFadeRevealing = false;
                _clickSceneTransitionFadeStartedAt =
                    Time.unscaledTime - ClickTransitionFadeDuration;
                _clickSceneTransitionFadeRevealStartedAt = 0f;
                _clickSceneTransitionFadeRevealStartAlpha = 1f;
            }

            StartCoroutine(BeginSpectatorExitReload());
        }

        private void CaptureExitHazardRespawn(
            string sceneName,
            Vector3 origin)
        {
            HazardRespawnMarker marker =
                FindNearestHazardRespawnMarker(
                    sceneName,
                    origin,
                    string.Empty,
                    false);

            PlayerData playerData = PlayerData.instance;
            if (marker != null)
            {
                _exitRespawnMarkerName = marker.gameObject.name;
                _exitRespawnPosition = marker.transform.position;
                _exitRespawnFacingRight = marker.respawnFacingRight;
                _exitRespawnPointCaptured = true;

                if (playerData != null)
                {
                    playerData.SetHazardRespawn(marker);
                }

                return;
            }

            HeroController hero = HeroController.instance;
            Vector3 fallbackPosition = IsFiniteVector3(origin)
                ? origin
                : (hero != null ? hero.transform.position : Vector3.zero);
            bool fallbackFacingRight = hero == null || hero.transform.localScale.x >= 0f;

            _exitRespawnMarkerName = string.Empty;
            _exitRespawnPosition = fallbackPosition;
            _exitRespawnFacingRight = fallbackFacingRight;
            _exitRespawnPointCaptured = true;

            if (playerData != null)
            {
                playerData.SetHazardRespawn(
                    _exitRespawnPosition,
                    _exitRespawnFacingRight);
            }

            Modding.Logger.LogWarn(
                "[HKMP.Spectator] This scene contains no active HazardRespawnMarker; " +
                "the exit will use the hidden character's current position as a safe fallback.");
        }

        private HazardRespawnMarker FindNearestHazardRespawnMarker(
            string sceneName,
            Vector3 origin,
            string preferredMarkerName,
            bool preferName)
        {
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                return null;
            }

            HazardRespawnMarker[] markers =
                Resources.FindObjectsOfTypeAll<HazardRespawnMarker>();
            if (markers == null || markers.Length == 0)
            {
                return null;
            }

            IEnumerable<HazardRespawnMarker> candidates = markers
                .Where(marker =>
                    marker != null &&
                    marker.gameObject != null &&
                    marker.enabled &&
                    marker.gameObject.activeInHierarchy &&
                    marker.gameObject.scene.IsValid() &&
                    marker.gameObject.scene.isLoaded &&
                    string.Equals(
                        marker.gameObject.scene.name,
                        sceneName,
                        StringComparison.OrdinalIgnoreCase) &&
                    IsFiniteVector3(marker.transform.position));

            if (preferName && !string.IsNullOrWhiteSpace(preferredMarkerName))
            {
                List<HazardRespawnMarker> named = candidates
                    .Where(marker => string.Equals(
                        marker.gameObject.name,
                        preferredMarkerName,
                        StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (named.Count > 0)
                {
                    return named
                        .OrderBy(marker =>
                            (marker.transform.position - origin).sqrMagnitude)
                        .FirstOrDefault();
                }
            }

            return candidates
                .OrderBy(marker =>
                    (marker.transform.position - origin).sqrMagnitude)
                .FirstOrDefault();
        }

        private static bool IsFiniteVector3(Vector3 value)
        {
            return IsFinite(value.x) &&
                   IsFinite(value.y) &&
                   IsFinite(value.z);
        }

        private string FindSceneReloadGateName(string sceneName)
        {
            RefreshTransitionCache();
            return _transitionPoints
                .Where(point =>
                    point != null &&
                    point.gameObject != null &&
                    point.gameObject.activeInHierarchy &&
                    point.gameObject.scene.IsValid() &&
                    point.gameObject.scene.isLoaded &&
                    string.Equals(
                        point.gameObject.scene.name,
                        sceneName,
                        StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(point.name))
                .OrderBy(point =>
                    (point.transform.position - _exitRespawnPosition).sqrMagnitude)
                .Select(point => point.name)
                .FirstOrDefault() ?? "door";
        }

        private IEnumerator BeginSpectatorExitReload()
        {
            float fadeDeadline = Time.unscaledTime + ClickTransitionFadeDuration + 0.03f;
            while (_spectating &&
                   _exitRespawnSequenceRunning &&
                   Time.unscaledTime < fadeDeadline)
            {
                yield return null;
            }

            if (!_spectating || !_exitRespawnSequenceRunning)
            {
                yield break;
            }

            ClearFollowLockFade();
            float deadline = Time.unscaledTime + ExitSceneReloadTimeout;
            GameManager gameManager = GameManager.instance;
            while (gameManager != null &&
                   (gameManager.IsInSceneTransition || gameManager.IsLoadingSceneTransition) &&
                   Time.unscaledTime < deadline)
            {
                yield return null;
                gameManager = GameManager.instance;
            }

            if (!_spectating || !_exitRespawnSequenceRunning)
            {
                yield break;
            }

            gameManager = GameManager.instance;
            string sceneName = _exitRespawnScene;
            if (gameManager == null || string.IsNullOrWhiteSpace(sceneName))
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] GameManager became unavailable during exit; using the current scene hazard respawn without reloading.");
                _exitRespawnAfterReload = false;
                yield return StartCoroutine(CompleteSpectatorExitAfterReload());
                yield break;
            }

            ClearCompletedSceneLoad(gameManager);
            string gateName = FindSceneReloadGateName(sceneName);
            if (string.IsNullOrWhiteSpace(gateName))
            {
                gateName = "door";
            }

            bool beganTransition = false;
            while (_spectating &&
                   _exitRespawnSequenceRunning &&
                   Time.unscaledTime < deadline)
            {
                if (BeginSceneTransitionState(sceneName))
                {
                    beganTransition = true;
                    break;
                }

                yield return null;
                gameManager = GameManager.instance;
                if (gameManager == null)
                {
                    break;
                }
            }

            if (!_spectating || !_exitRespawnSequenceRunning)
            {
                yield break;
            }

            if (!beganTransition)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not begin the scene reload for spectator exit; completing the hazard respawn under the screen fade.");
                _exitRespawnAfterReload = false;
                yield return StartCoroutine(CompleteSpectatorExitAfterReload());
                yield break;
            }

            _transitionDestinationEntryGateName = gateName;
            _isFollowingSceneTransition = false;
            _followTransitionArmed = false;
            _manualSceneTransitionFade = false;

            TransitionPoint sourcePoint = FindTransitionPointByName(gateName);
            SubmitGameManagerSceneTransition(
                sceneName,
                gateName,
                gateName,
                sourcePoint,
                false);

            if (!_transitionInProgress)
            {
                _exitRespawnAfterReload = false;
                yield return StartCoroutine(CompleteSpectatorExitAfterReload());
            }
        }

        private IEnumerator CompleteSpectatorExitAfterReload()
        {
            int readyFrames = 0;
            int frame = 0;
            while (frame < 180 && _spectating && _exitRespawnSequenceRunning)
            {
                HeroController currentHero = HeroController.instance;
                GameManager gameManager = GameManager.instance;
                bool cameraReady =
                    GameCameras.instance != null &&
                    GameCameras.instance.cameraController != null &&
                    GameCameras.instance.tk2dCam != null;
                bool gameReady = gameManager != null &&
                                 !gameManager.IsInSceneTransition &&
                                 !gameManager.IsLoadingSceneTransition &&
                                 !gameManager.isPaused;

                if (currentHero != null && cameraReady && gameReady)
                {
                    readyFrames++;
                    if (readyFrames >= 2)
                    {
                        break;
                    }
                }
                else
                {
                    readyFrames = 0;
                }

                frame++;
                yield return null;
            }

            if (!_spectating || !_exitRespawnSequenceRunning)
            {
                yield break;
            }

            HeroController hero = HeroController.instance;
            if (hero == null)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HeroController is unavailable after scene reload; ending spectator mode under the fade so input and spectator state do not remain stuck.");
                _exitRespawnSequenceRunning = false;
                _exitRespawnAfterReload = false;
                StopSpectating(true, true);
                yield return StartCoroutine(RevealAfterSpectatorExitCameraSettles());
                yield break;
            }

            string currentScene = SafeCurrentScene();
            HazardRespawnMarker marker = FindNearestHazardRespawnMarker(
                currentScene,
                _exitRespawnPosition,
                _exitRespawnMarkerName,
                true);

            PlayerData playerData = PlayerData.instance;
            if (playerData != null)
            {
                if (marker != null)
                {
                    playerData.SetHazardRespawn(marker);
                    _exitRespawnPosition = marker.transform.position;
                    _exitRespawnFacingRight = marker.respawnFacingRight;
                }
                else
                {
                    playerData.SetHazardRespawn(
                        _exitRespawnPosition,
                        _exitRespawnFacingRight);
                }
            }

            if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
            {
                CaptureAndSuppressLocalHero(false);
            }
            else
            {
                _localHeroSnapshot.PrepareForSceneTransition(false);
            }

            Rigidbody2D body = hero.GetComponent<Rigidbody2D>();
            if (body != null)
            {
                body.velocity = Vector2.zero;
                body.angularVelocity = 0f;
            }

            Coroutine hazardRespawnCoroutine = null;
            try
            {
                hazardRespawnCoroutine = StartCoroutine(hero.HazardRespawn());
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not start the native hazard respawn: " + ex.Message);
            }

            if (hazardRespawnCoroutine != null)
            {
                yield return hazardRespawnCoroutine;
            }
            else
            {
                hero.transform.position = _exitRespawnPosition;
                if (_exitRespawnFacingRight)
                {
                    hero.FaceRight();
                }
                else
                {
                    hero.FaceLeft();
                }
            }

            hero = HeroController.instance;
            if (hero == null)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] HeroController disappeared during hazard respawn; ending spectator mode under the fade.");
                _exitRespawnSequenceRunning = false;
                _exitRespawnAfterReload = false;
                StopSpectating(true, true);
                yield return StartCoroutine(RevealAfterSpectatorExitCameraSettles());
                yield break;
            }

            if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
            {
                CaptureAndSuppressLocalHero(true);
            }

            _frozenHeroPosition = hero.transform.position;
            _frozenHeroRotation = hero.transform.rotation;
            if (_localHeroSnapshot != null && _localHeroSnapshot.Hero == hero)
            {
                _localHeroSnapshot.Suppress(true);
            }

            _followingTarget = false;
            _hasTarget = false;
            _roundDeathSpectator = false;
            _exitRespawnAfterReload = false;
            _exitAfterSceneTransition = false;
            _exitRespawnSequenceRunning = false;
            _exitInputArmed = false;

            StopSpectating(true, true);
            yield return StartCoroutine(RevealAfterSpectatorExitCameraSettles());
        }

        private IEnumerator RevealAfterSpectatorExitCameraSettles()
        {
            float deadline = Time.unscaledTime + ExitCameraSettleTimeout;
            int stableFrames = 0;
            Vector3 previousPosition = Vector3.zero;
            bool hasPreviousPosition = false;

            while (Time.unscaledTime < deadline)
            {
                Transform cameraTransform = GameCameras.instance != null &&
                                            GameCameras.instance.cameraController != null
                    ? GameCameras.instance.cameraController.transform
                    : null;
                if (cameraTransform == null)
                {
                    stableFrames = 0;
                    hasPreviousPosition = false;
                    yield return null;
                    continue;
                }

                Vector3 currentPosition = cameraTransform.position;
                if (hasPreviousPosition &&
                    (currentPosition - previousPosition).sqrMagnitude <= 0.0004f)
                {
                    stableFrames++;
                }
                else
                {
                    stableFrames = 0;
                }

                previousPosition = currentPosition;
                hasPreviousPosition = true;
                if (stableFrames >= 2)
                {
                    break;
                }

                yield return null;
            }

            if (_clickSceneTransitionFadeActive)
            {
                BeginClickSceneTransitionFadeIn(false);
            }
        }

        private void OnUnitySceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (_spectating)
            {
                _hudVisibility.Hide();
            }

            if (!_spectating || !_transitionInProgress ||
                string.IsNullOrWhiteSpace(_transitionDestinationScene))
            {
                if (!_spectating)
                {
                    _nextTransitionRefreshAt = 0f;
                }

                return;
            }

            if (!string.Equals(
                    scene.name,
                    _transitionDestinationScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _visionOverride.Restore();
            BeginSceneTransitionFinalization();
        }

        private void HandleExitInputDuringSceneTransition()
        {
            if (!_exitInputArmed)
            {
                if (Time.unscaledTime >= _exitInputUnlockAt &&
                    !WasJumpPressed() &&
                    !IsJumpHeld())
                {
                    _exitInputArmed = true;
                }

                return;
            }

            if (!WasJumpPressed())
            {
                return;
            }

            if (_roundDeathSpectator &&
                (!_roundDeathRespawnCompleted || SpectatorClientAddon.IsRoundActive()))
            {
                _returnToBenchRequested = true;
                return;
            }

            if (!SpectatorClientAddon.IsRoundActive())
            {
                _exitAfterSceneTransition = true;
            }
        }

        private void UpdateDuringSceneTransition()
        {
            ForceSpectatorCursorVisible();

            HeroController hero = HeroController.instance;
            bool disableColliders = ShouldDisableHeroColliders();

            if (hero != null)
            {
                if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
                {
                    _frozenHeroPosition = hero.transform.position;
                    _frozenHeroRotation = hero.transform.rotation;
                    CaptureAndSuppressLocalHero(disableColliders);
                }
                else
                {
                    _localHeroSnapshot.Suppress(disableColliders);
                }
            }

            bool cameraReady =
                GameCameras.instance != null &&
                GameCameras.instance.cameraController != null &&
                GameCameras.instance.tk2dCam != null;

            if (!_sceneTransitionFinalizeScheduled &&
                hero != null &&
                cameraReady &&
                !string.IsNullOrWhiteSpace(_transitionDestinationScene) &&
                (_roundDeathReturnTransitionRequested ||
                 !string.Equals(
                     _transitionSourceScene,
                     _transitionDestinationScene,
                     StringComparison.OrdinalIgnoreCase)) &&
                string.Equals(
                    SafeCurrentScene(),
                    _transitionDestinationScene,
                    StringComparison.OrdinalIgnoreCase))
            {
                BeginSceneTransitionFinalization();
            }

            if (!_sceneTransitionFinalizeScheduled &&
                Time.unscaledTime - _sceneTransitionStartedAt >= SceneTransitionTimeout)
            {
                CancelStalledSceneTransition();
            }
        }

        private bool IsDestinationEntryGateCustomFade()
        {
            if (string.IsNullOrWhiteSpace(_transitionDestinationScene) ||
                string.IsNullOrWhiteSpace(_transitionDestinationEntryGateName))
            {
                return false;
            }

            TransitionPoint[] points =
                Resources.FindObjectsOfTypeAll<TransitionPoint>();

            if (points == null)
            {
                return false;
            }

            foreach (TransitionPoint point in points)
            {
                if (point == null || point.gameObject == null ||
                    !point.gameObject.scene.IsValid() ||
                    !point.gameObject.scene.isLoaded ||
                    !string.Equals(
                        point.gameObject.scene.name,
                        _transitionDestinationScene,
                        StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(
                        point.name,
                        _transitionDestinationEntryGateName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return point.customFade;
            }

            return false;
        }

        private void BeginSceneTransitionFinalization()
        {
            if (!_spectating || !_transitionInProgress ||
                _sceneTransitionFinalizeScheduled)
            {
                return;
            }

            _sceneTransitionFinalizeScheduled = true;
            _sceneTransitionCoroutine =
                StartCoroutine(FinalizeSceneTransition());
        }

        private IEnumerator FinalizeSceneTransition()
        {
            int frame = 0;
            int consecutiveReadyFrames = 0;
            const int stableFramesRequired = 2;
            float finalizeDeadline = Time.unscaledTime + SceneTransitionFinalizeTimeout;
            bool destinationReady = false;

            while (frame < SceneTransitionReadyFrameLimit &&
                   Time.unscaledTime < finalizeDeadline)
            {
                if (!_spectating || !_transitionInProgress)
                {
                    _sceneTransitionFinalizeScheduled = false;
                    _sceneTransitionCoroutine = null;
                    yield break;
                }

                HeroController hero = HeroController.instance;
                bool cameraReady =
                    GameCameras.instance != null &&
                    GameCameras.instance.cameraController != null &&
                    GameCameras.instance.tk2dCam != null;
                string managerScene = SafeCurrentScene();
                UnityEngine.SceneManagement.Scene destinationScene =
                    UnityEngine.SceneManagement.SceneManager.GetSceneByName(
                        _transitionDestinationScene);
                bool sceneManagerReady =
                    destinationScene.IsValid() && destinationScene.isLoaded;
                bool managerSceneMatches = string.Equals(
                    managerScene,
                    _transitionDestinationScene,
                    StringComparison.OrdinalIgnoreCase);
                GameManager gameManager = GameManager.instance;
                bool nativeTransitionFinished =
                    gameManager != null &&
                    !gameManager.IsInSceneTransition &&
                    !gameManager.IsLoadingSceneTransition;
                bool sceneReady =
                    managerSceneMatches &&
                    (sceneManagerReady || frame >= 12) &&
                    nativeTransitionFinished;

                if (hero != null && cameraReady && sceneReady)
                {
                    consecutiveReadyFrames++;
                    if (consecutiveReadyFrames >= stableFramesRequired)
                    {
                        destinationReady = true;
                        break;
                    }
                }
                else
                {
                    consecutiveReadyFrames = 0;
                }

                frame++;
                yield return null;
            }

            HeroController loadedHero = HeroController.instance;
            if (!destinationReady || loadedHero == null ||
                GameCameras.instance == null ||
                GameCameras.instance.cameraController == null ||
                GameCameras.instance.tk2dCam == null)
            {
                _sceneTransitionCoroutine = null;
                _sceneTransitionFinalizeScheduled = false;
                CancelStalledSceneTransition();
                yield break;
            }

            bool completedClickFade = _manualSceneTransitionFade;
            bool exitRespawnReload = _exitRespawnAfterReload;
            bool exitAfterCurrentTransition =
                _exitAfterSceneTransition && !SpectatorClientAddon.IsRoundActive();

            Vector3 arrivalPosition = loadedHero.transform.position;
            Quaternion arrivalRotation = loadedHero.transform.rotation;
            _frozenHeroPosition = arrivalPosition;
            _frozenHeroRotation = arrivalRotation;

            EnsureLocalHeroSuppressed();
            if (_localHeroSnapshot != null && _localHeroSnapshot.Hero != null)
            {
                _localHeroSnapshot.Suppress(ShouldDisableHeroColliders());
                _localHeroSnapshot.RefreshVignetteState();
            }

            Transform cameraTransform =
                GameCameras.instance.cameraController.transform;
            float cameraZ = cameraTransform.position.z;

            if (_followingTarget && _hasTarget)
            {
                _targetScene = SafeCurrentScene();
                IClientPlayer target = GetTargetPlayer();
                if (target != null && target.IsInLocalScene &&
                    target.PlayerContainer != null)
                {
                    _lastTargetPosition = target.PlayerContainer.transform.position;
                }
                else
                {
                    _lastTargetPosition.z = cameraZ;
                }

                _freeCameraTarget = _lastTargetPosition + _cameraFollowOffset;
            }
            else
            {
                _freeCameraTarget = arrivalPosition + _cameraFollowOffset;
            }

            _freeCameraTarget.z = cameraZ;
            _freeCameraVelocity = Vector3.zero;
            _followCameraVelocity = Vector3.zero;
            _nativeFollowVelocity = Vector3.zero;
            if (!ShouldUseNativeFollowCamera() &&
                !exitRespawnReload)
            {
                cameraTransform.position = _freeCameraTarget;
            }

            bool completedRoundDeathReturn =
                _roundDeathReturnTransitionRequested &&
                string.Equals(
                    _transitionDestinationScene,
                    _roundDeathRespawnScene,
                    StringComparison.OrdinalIgnoreCase);
            bool destinationRequiresFadeIn =
                IsDestinationEntryGateCustomFade();

            _transitionPoints = new TransitionPoint[0];
            _nextTransitionRefreshAt = 0f;
            _visionOverride.Invalidate();
            _followTransitionArmed = false;
            _manualSceneTransitionFade = false;
            _transitionInProgress = false;
            _sceneTransitionFinalizeScheduled = false;
            _transitionSourceScene = string.Empty;
            _transitionDestinationScene = string.Empty;
            _transitionDestinationEntryGateName = string.Empty;
            _isFollowingSceneTransition = false;
            _pendingTargetTransitionScene = string.Empty;
            _pendingTargetTransitionSamples = 0;
            _pendingTargetTransitionStartedAt = -1f;
            if (completedRoundDeathReturn)
            {
                _roundDeathReturnTransitionRequested = false;
                _roundDeathReturnTransitionCompleted = true;
            }
            _sceneTransitionStartedAt = 0f;
            _sceneTransitionCoroutine = null;
            RefreshCameraOverrideMode();

            if (destinationRequiresFadeIn)
            {
                TryFadeSceneIn();
            }

            RefreshTransitionCache();

            if (exitRespawnReload)
            {
                _sceneTransitionCoroutine = null;
                StartCoroutine(CompleteSpectatorExitAfterReload());
                yield break;
            }

            if (exitAfterCurrentTransition)
            {
                _exitAfterSceneTransition = false;
                _sceneTransitionCoroutine = null;
                BeginSafeSpectatorExit();
                yield break;
            }

            if (completedClickFade)
            {
                _clickTransitionRevealCoroutine =
                    StartCoroutine(RevealClickTransitionAfterCameraSettles());
            }

            if (_followingTarget)
            {
                if (_hasTarget &&
                    string.Equals(
                        SafeCurrentScene(),
                        _targetScene,
                        StringComparison.OrdinalIgnoreCase))
                {
                    RequestFollowLockFadeRelease();
                }

                RequestTargetInfoImmediately();
            }
        }

        private void CancelStalledSceneTransition()
        {
            bool wasExitRespawnReload = _exitRespawnAfterReload;
            bool wasClickTransition = _manualSceneTransitionFade;
            bool restoreSceneFade =
                _isFollowingSceneTransition ||
                wasClickTransition ||
                IsDestinationEntryGateCustomFade();

            _followTransitionArmed = false;
            _manualSceneTransitionFade = false;
            RequestFollowLockFadeRelease();
            _transitionInProgress = false;
            _sceneTransitionFinalizeScheduled = false;
            _transitionSourceScene = string.Empty;
            _transitionDestinationScene = string.Empty;
            _transitionDestinationEntryGateName = string.Empty;
            _isFollowingSceneTransition = false;
            _sceneTransitionStartedAt = 0f;
            _pendingTargetTransitionScene = string.Empty;
            _pendingTargetTransitionSamples = 0;
            _pendingTargetTransitionStartedAt = -1f;
            _roundDeathReturnTransitionRequested = false;

            if (_sceneTransitionCoroutine != null)
            {
                StopCoroutine(_sceneTransitionCoroutine);
                _sceneTransitionCoroutine = null;
            }

            HeroController hero = HeroController.instance;
            if (hero != null)
            {
                _frozenHeroPosition = hero.transform.position;
                _frozenHeroRotation = hero.transform.rotation;

                if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
                {
                    CaptureAndSuppressLocalHero(ShouldDisableHeroColliders());
                }
                else
                {
                    _localHeroSnapshot.Suppress(ShouldDisableHeroColliders());
                }
            }

            if (GameCameras.instance != null &&
                GameCameras.instance.cameraController != null)
            {
                Transform cameraTransform =
                    GameCameras.instance.cameraController.transform;
                _freeCameraTarget = cameraTransform.position;
            }

            RefreshCameraOverrideMode();
            _nextTransitionRefreshAt = 0f;
            RefreshTransitionCache();
            if (wasClickTransition)
            {
                _clickTransitionRevealCoroutine =
                    StartCoroutine(RevealClickTransitionAfterCameraSettles());
            }
            if (restoreSceneFade)
            {
                TryFadeSceneIn();
            }

            Modding.Logger.LogError(
                "[HKMP.Spectator] Scene transition did not finish in time; restored spectator camera control.");

            if (wasExitRespawnReload && _spectating && _exitRespawnSequenceRunning)
            {
                _exitRespawnAfterReload = false;
                StartCoroutine(CompleteSpectatorExitAfterReload());
            }
        }

        private IEnumerator RestoreHeroControlWhenReady(
            HeroController hero,
            HeroVisualSnapshot snapshot)
        {
            float deadline = Time.unscaledTime + HeroControlRestoreTimeout;
            float nextAttemptAt = 0f;

            while (Time.unscaledTime < deadline)
            {
                if (hero == null || HeroController.instance != hero || _destroying)
                {
                    yield break;
                }

                GameManager gameManager = GameManager.instance;
                bool sceneTransitioning = gameManager != null &&
                    (gameManager.IsInSceneTransition ||
                     gameManager.IsLoadingSceneTransition ||
                     gameManager.isPaused);

                if (!sceneTransitioning && Time.unscaledTime >= nextAttemptAt)
                {
                    snapshot.RestoreControl();
                    if (gameManager == null || gameManager.gameState == GameState.PLAYING)
                    {
                        yield break;
                    }

                    nextAttemptAt = Time.unscaledTime + 0.1f;
                }

                yield return null;
            }

            if (hero != null &&
                HeroController.instance == hero &&
                !_destroying)
            {
                GameManager gameManager = GameManager.instance;
                if (gameManager == null ||
                    (!gameManager.isPaused &&
                     !gameManager.IsInSceneTransition &&
                     !gameManager.IsLoadingSceneTransition))
                {
                    snapshot.RestoreControl();
                }
            }
        }

        private void TryFadeSceneIn()
        {
            GameManager gameManager = GameManager.instance;
            if (gameManager == null)
            {
                return;
            }

            try
            {
                gameManager.FadeSceneIn();
            }
            catch (Exception ex)
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Could not finish the destination scene fade: " +
                    ex.Message);
            }
        }

        private void BeginCursorOverride()
        {
            if (!_cursorHookSubscribed)
            {
                ModHooks.CursorHook -= OnCursorHook;
                ModHooks.CursorHook += OnCursorHook;
                _cursorHookSubscribed = true;
            }

            ForceSpectatorCursorVisible();
        }

        private void EndCursorOverride()
        {
            if (!_cursorHookSubscribed)
            {
                return;
            }

            ModHooks.CursorHook -= OnCursorHook;
            _cursorHookSubscribed = false;
        }

        private void OnCursorHook()
        {
            ForceSpectatorCursorVisible();
        }

        private void ForceSpectatorCursorVisible()
        {
            if (!_spectating)
            {
                return;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void SuppressSpectatorVignette()
        {
            HeroController hero = HeroController.instance;
            if (hero == null || hero.vignette == null)
            {
                return;
            }

            if (hero.vignette.gameObject.activeSelf)
            {
                hero.vignette.gameObject.SetActive(false);
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus)
            {
                ForceSpectatorCursorVisible();
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused)
            {
                ForceSpectatorCursorVisible();
            }
        }

        private bool WasJumpPressed()
        {
            try
            {
                return InputHandler.Instance != null &&
                       InputHandler.Instance.inputActions != null &&
                       InputHandler.Instance.inputActions.jump.WasPressed;
            }
            catch
            {
                return false;
            }
        }

        private bool IsJumpHeld()
        {
            try
            {
                return InputHandler.Instance != null &&
                       InputHandler.Instance.inputActions != null &&
                       InputHandler.Instance.inputActions.jump.IsPressed;
            }
            catch
            {
                return false;
            }
        }

        private IEnumerator RestoreZoomSmoothly()
        {
            while (GameCameras.instance != null &&
                   GameCameras.instance.tk2dCam != null &&
                   Mathf.Abs(GameCameras.instance.tk2dCam.ZoomFactor - 1f) > 0.001f)
            {
                if (_spectating)
                {
                    yield break;
                }

                GameCameras.instance.tk2dCam.ZoomFactor = Mathf.Lerp(
                    GameCameras.instance.tk2dCam.ZoomFactor,
                    1f,
                    10f * Time.unscaledDeltaTime);
                yield return null;
            }

            if (!_spectating && GameCameras.instance != null &&
                GameCameras.instance.tk2dCam != null)
            {
                GameCameras.instance.tk2dCam.ZoomFactor = 1f;
            }
        }

        private void OnCameraControllerLateUpdate(
            On.CameraController.orig_LateUpdate orig,
            CameraController self)
        {
            if (_spectating &&
                !_transitionInProgress &&
                GameCameras.instance != null &&
                GameCameras.instance.cameraController == self)
            {
                if (ShouldUseNativeFollowCamera())
                {
                    UpdateNativeFollowHero();
                    orig(self);
                    TryCompleteFollowLockFadeIfAttached(true);
                }

                return;
            }

            if (CameraOverrideActive && !_transitionInProgress)
            {
                return;
            }

            orig(self);
        }

        private void OnHeroControllerMove(
            On.HeroController.orig_Move orig,
            HeroController self,
            float moveDir)
        {
            if ((_spectating &&
                 !_transitionInProgress &&
                 (!_roundDeathSpectator || _roundDeathRespawnCompleted)) ||
                _roundDeathLocked)
            {
                return;
            }

            orig(self, moveDir);
        }

        private void OnHeroControllerAttack(
            On.HeroController.orig_Attack orig,
            HeroController self,
            AttackDirection attackDirection)
        {
            if ((_spectating || _roundDeathLocked) &&
                self == HeroController.instance)
            {
                return;
            }

            orig(self, attackDirection);
        }

        private void OnHeroControllerTakeDamage(
            On.HeroController.orig_TakeDamage orig,
            HeroController self,
            GameObject source,
            CollisionSide damageSide,
            int damageAmount,
            int hazardType)
        {
            if ((_spectating || _roundDeathLocked) &&
                self == HeroController.instance)
            {
                return;
            }

            orig(self, source, damageSide, damageAmount, hazardType);
        }

        private void OnDestroy()
        {
            _destroying = true;
            On.CameraController.LateUpdate -= OnCameraControllerLateUpdate;
            On.HeroController.Move -= OnHeroControllerMove;
            On.HeroController.Attack -= OnHeroControllerAttack;
            On.HeroController.TakeDamage -= OnHeroControllerTakeDamage;
            On.GameManager.BeginSceneTransition -= OnGameManagerBeginSceneTransition;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnUnitySceneLoaded;
            SpectatorChatInputHook.Uninstall(this);
            EndCursorOverride();
            _visionOverride.Restore();
            _hudVisibility.Restore();
            UpdateFadeOverlay();
            _followTransitionArmed = false;
            ClearPendingTargetInfoPackets();

            if (_spectating)
            {
                StopSpectating();
            }

            ClearFollowLockFade();
            ClearClickSceneTransitionFade();
            _hudVisibility.Restore();
            SpectatorFadeOverlay.SetAlpha(0f);
        }

        private sealed class HeroVisualSnapshot
        {
            public readonly HeroController Hero;

            private readonly Renderer[] _renderers;
            private readonly bool[] _rendererStates;
            private readonly Collider2D[] _colliders;
            private readonly bool[] _colliderStates;
            private readonly GameObject[] _nameplateObjects;
            private readonly bool[] _nameplateActiveStates;
            private readonly Rigidbody2D _rigidbody;
            private readonly RigidbodyConstraints2D _rigidbodyConstraints;
            private readonly Vector2 _rigidbodyVelocity;
            private readonly float _rigidbodyAngularVelocity;
            private readonly DamageMode _damageMode;
            private bool _vignetteWasActive;
            private readonly Vector3 _originalPosition;
            private readonly Quaternion _originalRotation;

            public HeroVisualSnapshot(HeroController hero)
            {
                Hero = hero;
                _originalPosition = hero.transform.position;
                _originalRotation = hero.transform.rotation;
                _rigidbody = hero.GetComponent<Rigidbody2D>();
                _rigidbodyConstraints = _rigidbody != null
                    ? _rigidbody.constraints
                    : RigidbodyConstraints2D.None;
                _rigidbodyVelocity = _rigidbody != null
                    ? _rigidbody.velocity
                    : Vector2.zero;
                _rigidbodyAngularVelocity = _rigidbody != null
                    ? _rigidbody.angularVelocity
                    : 0f;
                _damageMode = hero.damageMode;
                _vignetteWasActive = hero.vignette != null &&
                                     hero.vignette.gameObject.activeSelf;

                Transform heroRoot = hero.transform;

                _renderers = hero.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => ShouldSnapshotComponent(renderer, heroRoot))
                    .ToArray();
                _rendererStates = _renderers
                    .Select(renderer => renderer != null && renderer.enabled)
                    .ToArray();

                _colliders = hero.GetComponentsInChildren<Collider2D>(true)
                    .Where(collider => ShouldSnapshotComponent(collider, heroRoot))
                    .ToArray();
                _colliderStates = _colliders
                    .Select(collider => collider != null && collider.enabled)
                    .ToArray();

                _nameplateObjects = hero.GetComponentsInChildren<Transform>(true)
                    .Where(transform => transform != null && IsNameplateObjectName(transform.name))
                    .Select(transform => transform.gameObject)
                    .Distinct()
                    .ToArray();
                _nameplateActiveStates = _nameplateObjects
                    .Select(gameObject => gameObject != null && gameObject.activeSelf)
                    .ToArray();
            }

            private static bool ShouldSnapshotComponent(
                Component component,
                Transform heroRoot)
            {
                if (component == null || heroRoot == null)
                {
                    return false;
                }

                Transform current = component.transform;
                while (current != null && current != heroRoot)
                {
                    if (IsHkmpEffectContainerName(current.name))
                    {


                        return component.gameObject.activeInHierarchy;
                    }

                    current = current.parent;
                }

                return true;
            }

            private static bool IsHkmpEffectContainerName(string name)
            {
                return string.Equals(name, "Attacks", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "Effects", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "Spells", StringComparison.OrdinalIgnoreCase);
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

            public void Suppress(bool disableColliders)
            {
                if (disableColliders && _rigidbody != null)
                {
                    _rigidbody.velocity = Vector2.zero;
                    _rigidbody.angularVelocity = 0f;
                    _rigidbody.constraints = RigidbodyConstraints2D.FreezeAll;
                }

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
                        _colliders[i].enabled = disableColliders
                            ? false
                            : _colliderStates[i];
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

            public void RestoreOriginal()
            {
                Restore(_originalPosition, _originalRotation);
            }

            public void Restore(Vector3 restorePosition)
            {
                Restore(restorePosition, _originalRotation);
            }

            public void Restore(
                Vector3 restorePosition,
                Quaternion restoreRotation,
                bool resetMovement = false)
            {
                if (Hero == null)
                {
                    return;
                }

                Hero.transform.position = restorePosition;
                Hero.transform.rotation = restoreRotation;
                RestoreVisualsAndControl(true, resetMovement);
            }

            public void RestoreCurrent(
                bool regainControl,
                bool resetMovement)
            {
                if (Hero == null)
                {
                    return;
                }

                RestoreVisualsAndControl(regainControl, resetMovement);
            }

            public void RefreshVignetteState()
            {
                if (Hero != null && Hero.vignette != null)
                {
                    _vignetteWasActive = Hero.vignette.gameObject.activeSelf;
                }
            }

            public void RestoreVignetteState()
            {
                if (Hero != null && Hero.vignette != null)
                {
                    Hero.vignette.gameObject.SetActive(_vignetteWasActive);
                }
            }

            public void PrepareForSceneTransition(bool disableColliders)
            {
                if (Hero == null)
                {
                    return;
                }

                if (_rigidbody != null)
                {
                    _rigidbody.velocity = Vector2.zero;
                    _rigidbody.angularVelocity = 0f;
                    _rigidbody.constraints = disableColliders
                        ? RigidbodyConstraints2D.FreezeAll
                        : _rigidbodyConstraints;
                }

                for (int i = 0; i < _colliders.Length; i++)
                {
                    if (_colliders[i] != null)
                    {
                        _colliders[i].enabled = disableColliders
                            ? false
                            : _colliderStates[i];
                    }
                }
            }

            public void RestoreControl()
            {
                if (Hero == null)
                {
                    return;
                }

                try
                {
                    Hero.damageMode = _damageMode;
                    if (Hero.vignette != null)
                    {
                        Hero.vignette.gameObject.SetActive(_vignetteWasActive);
                    }

                    Hero.RegainControl();
                }
                catch (Exception ex)
                {
                    Modding.Logger.LogWarn(
                        "[HKMP.Spectator] Hero control restore attempt failed: " +
                        ex.Message);
                }
            }

            private void RestoreVisualsAndControl(
                bool regainControl,
                bool resetMovement)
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

                if (_rigidbody != null)
                {
                    _rigidbody.constraints = _rigidbodyConstraints;
                    _rigidbody.velocity = resetMovement
                        ? Vector2.zero
                        : _rigidbodyVelocity;
                    _rigidbody.angularVelocity = resetMovement
                        ? 0f
                        : _rigidbodyAngularVelocity;
                }

                try
                {
                    Hero.damageMode = _damageMode;
                    if (Hero.vignette != null)
                    {
                        Hero.vignette.gameObject.SetActive(_vignetteWasActive);
                    }

                    if (regainControl)
                    {
                        Hero.RegainControl();
                    }
                }
                catch
                {
                }
            }
        }
    }
}
