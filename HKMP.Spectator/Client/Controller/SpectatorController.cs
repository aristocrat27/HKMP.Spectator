using System;
using Hkmp.Api.Client;
using HKMP.Spectator.Shared;
using HKMP.Spectator.UI;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    [DefaultExecutionOrder(32000)]
    internal sealed partial class SpectatorController : MonoBehaviour
    {
        private const float MinimumZoom = 0.25f;
        private const float MaximumZoom = 2.5f;
        private const float FollowCameraSmoothTime = 0.05f;
        private const float CameraZoomSmoothing = 15f;
        private const float CameraStateSendInterval = 0.0333333f;
        private const float TargetSceneGateWaitTimeout = 0.1f;
        private const float FollowSceneTransitionRetryInterval = 0.25f;
        private const int MaximumFollowSceneTransitionRetries = 2;
        private const float TransitionRefreshInterval = 1f;
        private const float SceneTransitionTimeout = 20f;
        private const float SceneTransitionFinalizeTimeout = 4f;
        private const int SceneTransitionReadyFrameLimit = 300;
        private const float HeroControlRestoreTimeout = 3f;
        private const float RoundDeathRespawnGraceSeconds = 2.5f;
        private const float RoundDeathRespawnPollInterval = 0.1f;
        private const float FollowLockFadeOutDuration = 0.08f;
        private const float FollowLockFadeInDuration = 0.10f;
        private const float FollowLockFadeTimeout = SceneTransitionTimeout + 3f;
        private const float ClickTransitionFadeDuration = 0.16f;
        private const float ExitCameraSettleTimeout = 0.25f;
        private const float ExitSceneReloadTimeout = SceneTransitionTimeout;
        private const float ExternalSceneTransitionTimeout = SceneTransitionTimeout + 5f;
        private const int ExternalSceneTransitionReadyFrameLimit = 2;

        private bool CameraOverrideActive;

        private IClientApi _api;
        private Action<SpectatorMode, uint> _sendSpectatorState;
        private Action<SpectatorCameraStatePacket> _sendCameraState;
        private Action<ushort> _requestTargetInfo;
        private Func<ushort, bool> _isRemoteSpectator;
        private uint _stateRequestSequence;
        private uint _latestStateRequestId;
        private uint _lastStateResponseRequestId;
        private bool _lastStateResponseAccepted;
        private bool _spectating;
        private SpectatorMode _mode = SpectatorMode.None;
        private bool _followingTarget;
        private bool _showTransitions;
        private bool _transitionInProgress;
        private bool _externalSceneTransitionInProgress;
        private float _externalSceneTransitionStartedAt;
        private int _externalSceneTransitionReadyFrames;
        private string _externalSceneTransitionDestinationScene = string.Empty;
        private bool _sceneTransitionFinalizeScheduled;
        private bool _beginSpectatingRequested;
        private bool _exitAfterSceneTransition;
        private bool _cursorHookSubscribed;
        private float _sceneTransitionStartedAt;
        private bool _cursorWasVisible;
        private CursorLockMode _cursorWasLocked;
        private string _transitionSourceScene = string.Empty;
        private string _transitionDestinationScene = string.Empty;
        private string _transitionDestinationEntryGateName = string.Empty;
        private bool _isFollowingSceneTransition;
        private Coroutine _sceneTransitionCoroutine;
        private IDisposable _roundsTransitionScope;
        private bool _followTransitionArmed;
        private bool _manualSceneTransitionFade;
        private bool _destroying;

        private float _desiredZoom = 1f;
        private float _nextTransitionRefreshAt;

        private HeroVisualSnapshot _localHeroSnapshot;
        private HeroController _roundDeathControlSuppressedHero;
        private bool _spectatorEntryPointCaptured;
        private string _spectatorEntryScene = string.Empty;
        private string _spectatorEntryGateName = string.Empty;
        private Vector3 _spectatorEntryPosition;
        private bool _spectatorEntryFacingRight = true;
        private readonly SpectatorVisionOverride _visionOverride =
            new SpectatorVisionOverride();
        private readonly SpectatorHudVisibility _hudVisibility =
            new SpectatorHudVisibility();
        private Vector3 _frozenHeroPosition;
        private Quaternion _frozenHeroRotation = Quaternion.identity;
        private TransitionPoint[] _transitionPoints = Array.Empty<TransitionPoint>();

        private void Awake()
        {
            Enemies.Install(gameObject.scene);
            SpectatorFadeOverlay.Initialize();
            InitializeSpectatorUi();
            SubscribeToMapChanger();
            On.CameraController.LateUpdate += OnCameraControllerLateUpdate;
            On.HeroController.Move += OnHeroControllerMove;
            On.HeroController.Attack += OnHeroControllerAttack;
            On.HeroController.TakeDamage += OnHeroControllerTakeDamage;
            On.HeroController.Die += OnHeroControllerDie;
            On.GameManager.BeginSceneTransition += OnGameManagerBeginSceneTransition;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnUnitySceneLoaded;
            UnityEngine.SceneManagement.SceneManager.activeSceneChanged += OnUnityActiveSceneChanged;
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

        public void CaptureRoundDeathVisualBaseline()
        {
            if (_spectating || _roundDeathSpectator)
            {
                return;
            }
            HeroController hero = HeroController.instance;
            if (hero == null)
            {
                return;
            }
            if (_localHeroSnapshot == null || _localHeroSnapshot.Hero != hero)
            {
                if (_localHeroSnapshot != null)
                {
                    _localHeroSnapshot.RestoreOriginal();
                }
                _localHeroSnapshot = new HeroVisualSnapshot(hero);
            }
        }

        internal uint LatestStateRequestId
        {
            get { return _latestStateRequestId; }
        }

        internal bool CanPrepareChatInput
        {
            get
            {
                return _spectating && !_transitionInProgress && !_destroying &&
                       !MapChanger.States.QuickMapOpen && !MapChanger.States.WorldMapOpen;
            }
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
            HandlePauseEntryPointerInput();
            HKMP.Spectator.API.SpectatorAPI.ProcessPendingCommands(this);
            ProcessPendingViewerRoster();
            ProcessPendingRemoteSpectatorStates();
            SpectatorClientAddon.MaintainRemoteSpectatorVisuals();
            SpectatorChatInputHook.EnsureInstalled(this);
            if (_followLockFadeActive || _clickSceneTransitionFadeActive)
            {
                UpdateFollowLockFade();
                UpdateClickSceneTransitionFade();
                UpdateFadeOverlay();
            }
            _hudVisibility.MaintainHidden();
            if (!_spectating)
            {
                UpdateIdle();
                return;
            }

            ForceSpectatorCursorVisible();
            if (SpectatorClientAddon.ExitLocked)
            {
                _exitAfterSceneTransition = false;
                _returnToBenchRequested = false;
            }
            if (_exitRespawnSequenceRunning && !_transitionInProgress) return;
            bool typing = SpectatorChatInputHook.IsChatInputOpen;
            if (!typing) ProcessSpectatorHotkeys();
            UpdateViewerDrawer();
            if (UpdateRoundLifecycle() || !_spectating) return;
            ProcessPinTravel();
            UpdateActiveSpectator(typing);
        }

        private void UpdateIdle()
        {
            if (SpectatorClientAddon.HasSuppressedRoundDeath &&
                !SpectatorClientAddon.IsRoundActive())
            {
                CompleteSuppressedRoundDeath();
            }
            if (Time.unscaledTime >= _nextRoundExitPolicyRefreshAt)
            {
                if (SpectatorClientAddon.IsRoundKnownInactive())
                {
                    SpectatorClientAddon.EnsureRoundExitPolicy(SpectatorMode.None);
                }
                _nextRoundExitPolicyRefreshAt = Time.unscaledTime + 0.25f;
            }
            UpdateRoundDeathControlLock();
            if (_beginSpectatingRequested)
            {
                _beginSpectatingRequested = false;
                StartCoroutine(BeginSpectatingAfterPause());
            }
        }

        private void UpdateActiveSpectator(bool typing)
        {
            if (Time.unscaledTime >= _nextRoundExitPolicyRefreshAt)
            {
                SpectatorClientAddon.EnsureRoundExitPolicy(_mode);
                _nextRoundExitPolicyRefreshAt = Time.unscaledTime + 0.25f;
            }
            if (_transitionInProgress)
            {
                UpdateDuringSceneTransition();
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
            UpdateCameraInput(typing);
        }

        private void UpdateCameraInput(bool typing)
        {
            HeroController hero = HeroController.instance;
            if (hero == null || GameCameras.instance == null ||
                GameCameras.instance.cameraController == null ||
                GameCameras.instance.tk2dCam == null || GameManager.instance == null)
            {
                if (_roundDeathSpectator)
                {
                    return;
                }
                StopSpectating();
                return;
            }
            ProcessPendingTargetInfoPackets();
            if (_transitionInProgress)
            {
                UpdateDuringSceneTransition();
                return;
            }
            if (_roundDeathSpectator)
            {
                MaintainRoundDeathTarget();
            }
            TryBeginPendingFollowSceneTransition();
            if (_transitionInProgress)
            {
                UpdateDuringSceneTransition();
                return;
            }
            MaintainSpectatorHero();
            if (!_spectating) return;
            bool allowInput = !typing && !MapChanger.States.QuickMapOpen && !MapChanger.States.WorldMapOpen;
            if (!_followingTarget) UpdateFreeCamera(allowInput);
            if (allowInput) UpdateZoom();
        }

        private void MaintainSpectatorHero()
        {
            EnsureLocalHeroSuppressed();
            EnforceRoundDeathControlSuppressed();
            if (_mode == SpectatorMode.Free &&
                !_roundDeathSpectator &&
                !_followingTarget &&
                _localHeroSnapshot != null &&
                _localHeroSnapshot.Hero != null)
            {
                Transform root = _localHeroSnapshot.Hero.transform;
                if (root.position != _frozenHeroPosition || root.rotation != _frozenHeroRotation)
                    root.SetPositionAndRotation(_frozenHeroPosition, _frozenHeroRotation);
            }
            if (_localHeroSnapshot != null && _localHeroSnapshot.Hero != null)
            {
                _localHeroSnapshot.Suppress(
                    ShouldDisableHeroColliders(),
                    ShouldSuppressLocalHeroVisuals());
            }
        }
    }
}
