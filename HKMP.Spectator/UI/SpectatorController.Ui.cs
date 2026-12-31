using System;
using System.Collections.Generic;
using MagicUI.Core;
using MagicUI.Elements;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using HKMP.Spectator.Shared;
using MagicButton = MagicUI.Elements.Button;
using MagicPanel = MagicUI.Elements.Panel;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private const int ViewerEntriesPerPage = 6;
        private const int SpectatorUiSortingOrder = 32766;

        private LayoutRoot _spectatorLayout;
        private Sprite _panelSprite;
        private Sprite _buttonSprite;
        private Sprite _binocularsSprite;
        private Sprite _arrowSprite;
        private Sprite _soulIconSprite;

        private MagicPanel _controlsPanel;
        private MagicPanel _pauseEntryPanel;
        private MagicPanel _statusPanel;
        private MagicPanel _targetInfoPanel;
        private MagicPanel _viewerPanel;
        private MagicPanel _mapHintPanel;
        private TextObject _mapHint;
        private TextObject _mapActions;
        private MagicButton _pauseEntryButton;
        private MagicButton _exitButton;
        private MagicButton _cameraModeButton;
        private MagicButton _previousTargetButton;
        private MagicButton _nextTargetButton;
        private MagicButton _transitionButton;
        private MagicButton _saveBookmarkButton;
        private MagicButton _viewerToggleButton;
        private MagicButton _viewerPreviousPageButton;
        private MagicButton _viewerNextPageButton;
        private EventSystem _spectatorEventSystem;
        private StandaloneInputModule _spectatorInputModule;
        private bool _ownsSpectatorEventSystem;
        private TextObject _statusText;
        private TextObject _controlHints;
        private TextObject _targetNameText;
        private readonly (MagicUI.Elements.Image Slot, HealthMaskGraphic Graphic)[] _targetMasks = new (MagicUI.Elements.Image, HealthMaskGraphic)[22];
        private readonly HealthMaskAtlas _healthMasks = new();
        private TextObject _maskOverflow;
        private TextObject _targetSoulText;
        private TextObject _viewerHeadingText;
        private TextObject _viewerCountText;
        private readonly List<TextObject> _viewerRowTexts = new List<TextObject>();
        private readonly List<TransitionMarkerElement> _transitionMarkerElements =
            new List<TransitionMarkerElement>();
        private TransitionPoint[] _lastUiTransitionPoints = new TransitionPoint[0];
        private int _viewerRosterPage;
        private string _lastUiTargetName = string.Empty;

        private void InitializeSpectatorUi()
        {
            if (_spectatorLayout != null)
            {
                return;
            }

            SpectatorAssets.Initialize();
            EnsureSpectatorEventSystem();
            _spectatorLayout = new LayoutRoot(true, "[HKMP.Spectator] HUD");
            Canvas spectatorCanvas = _spectatorLayout.Canvas.GetComponent<Canvas>();
            if (spectatorCanvas != null)
            {
                spectatorCanvas.pixelPerfect = true;
                spectatorCanvas.sortingOrder = SpectatorUiSortingOrder;
            }
            _firstUiUpdate = true;
            _spectatorLayout.Interactive = true;
            _spectatorLayout.VisibilityCondition = ShouldDisplaySpectatorUi;

            _panelSprite = CreateSurface("Panel", new Color32(7, 8, 12, 239), new Color32(151, 157, 174, 195));
            _buttonSprite = CreateSurface("Button", new Color32(48, 50, 58, 255), new Color32(177, 182, 194, 255));
            _binocularsSprite = CreateSprite(SpectatorAssets.Binoculars);
            _arrowSprite = CreateSprite(SpectatorAssets.ArrowCursor);
            _soulIconSprite = CreateSprite(SpectatorAssets.SoulIcon);

            BuildPauseEntryPanel();
            BuildSpectatorControls();
            BuildStatusPanel();
            BuildTargetInfoPanel();
            BuildViewerPanel();
            BuildMapHint();
            ConfigureSpectatorCanvasRaycasts();
        }

        private bool ShouldDisplaySpectatorUi()
        {
            if (_destroying)
            {
                return false;
            }

            GameManager manager = GameManager.instance;
            return _spectating ||
                   (manager != null && manager.isPaused && HeroController.instance != null);
        }

        private void HandlePauseEntryPointerInput()
        {
            if (_spectating || _beginSpectatingRequested ||
                _pauseEntryButton == null || !Input.GetMouseButtonDown(0))
            {
                return;
            }

            GameManager manager = GameManager.instance;
            if (manager == null || !manager.isPaused || HeroController.instance == null)
            {
                return;
            }

            GameObject buttonObject = _pauseEntryButton.GameObject;
            if (buttonObject == null)
            {
                return;
            }

            RectTransform buttonRect = buttonObject.GetComponent<RectTransform>();
            if (buttonRect == null ||
                !RectTransformUtility.RectangleContainsScreenPoint(
                    buttonRect, Input.mousePosition, null))
            {
                return;
            }

            BeginSpectating();
        }

        private readonly List<BaseInputModule> _inputModules = new();
        private (bool, bool, bool, bool, bool, bool, bool, bool) _lastUiState;
        private (ushort, string, int, bool) _lastIdentity;
        private (int, int, int, bool, (int Current, int Maximum) Soul) _lastValues;
        private int _lastViewerCount = -1;
        private int _lastStatsWidth;
        private ushort _lastStatsId;
        private string _lastStatsName;
        private float _nextEligibilityCheck;
        private float _nextInputCheck;
        private bool _firstUiUpdate;
        private bool _lastExitLocked;
        private bool _rosterDirty = true;
        private bool _statusDirty = true;

        private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

        private void UpdateSpectatorUi()
        {
            if (_spectatorLayout == null)
            {
                return;
            }

            var manager = GameManager.instance;
            bool paused = manager != null && manager.isPaused;
            bool transitioning = _transitionInProgress || _externalSceneTransitionInProgress;
            bool map = MapChanger.States.WorldMapOpen || MapChanger.States.QuickMapOpen;
            bool visible = _spectating && !_cinemaMode && !transitioning;
            bool hud = visible && !paused && !map;
            bool pins = map && CanTravelToPin;
            bool entry = !_spectating && paused && HeroController.instance != null;
            bool stats = hud && _followingTarget && IsTargetHudEnabled();
            bool drawer = hud && _viewerDrawerOpen;
            var state = (entry, hud, pins, stats, drawer, _followingTarget, _showTransitions, _roundDeathSpectator);
            bool exitLocked = SpectatorClientAddon.ExitLocked;
            bool changed = _firstUiUpdate || _lastExitLocked != exitLocked || !_lastUiState.Equals(state);
            _firstUiUpdate = false;
            if (changed)
            {
                _lastUiState = state;
                _lastExitLocked = exitLocked;
                _pauseEntryPanel.Visibility = Show(entry);
                _pauseEntryButton.Content = exitLocked ? "SPECTATE (EXIT LOCKED)" : "SPECTATE";
                _controlsPanel.Visibility = _statusPanel.Visibility = Show(hud);
                _targetInfoPanel.Visibility = Show(stats);
                _viewerPanel.Visibility = Show(drawer);
                if (!pins)
                {
                    CancelPendingBookmarkMapPins();
                    ClearBookmarkMapPins();
                }
                else if (_openMap != null && _bookmarkPinBuildCoroutine == null && _activePinCount == 0)
                    ScheduleBookmarkMapPins(_openMap, _quickMap, _mapZone);
                _exitButton.Enabled = !exitLocked;
                _exitButton.Content = exitLocked ? "LOCKED" : _roundDeathSpectator ? "BENCH" : "EXIT";
                _cameraModeButton.Content = _followingTarget ? "FREE CAM" : "FOLLOW";
                _transitionButton.Content = _showTransitions ? "HIDE PATHS" : "PATHS";
                _saveBookmarkButton.Visibility = Show(!_followingTarget && !_roundDeathSpectator);
                _nextEligibilityCheck = 0f;
                _statusDirty = _rosterDirty = true;
            }

            if ((entry || hud || pins) && (changed || _spectatorEventSystem == null ||
                EventSystem.current != _spectatorEventSystem || Time.unscaledTime >= _nextInputCheck))
            {
                EnsureSpectatorEventSystem();
                _nextInputCheck = Time.unscaledTime + 1f;
            }

            if (pins) UpdatePinPointer();
            if (changed || hud && _showTransitions) UpdateTransitionMarkerUi(hud);
            if (!hud) return;

            if (Time.unscaledTime >= _nextEligibilityCheck)
            {
                _nextEligibilityCheck = Time.unscaledTime + 0.25f;
                bool available = HasEligiblePlayer();
                _previousTargetButton.Enabled = _nextTargetButton.Enabled = available;
                _cameraModeButton.Enabled = _followingTarget || available;
            }
            int count = GetDisplayedViewerCount();
            if (count != _lastViewerCount)
            {
                _lastViewerCount = count;
                _viewerToggleButton.Content = "VIEWERS  " + count;
                _rosterDirty = true;
            }

            var target = _followingTarget ? GetTargetPlayer() : null;
            var identity = (_targetPlayerId, target?.Username, UnityEngine.Screen.width, Time.unscaledTime < _pinNoticeUntil);
            if (_statusDirty || !_lastIdentity.Equals(identity))
            {
                _lastIdentity = identity;
                _statusDirty = false;
                UpdateStatusText();
            }

            var values = stats ? (_targetStats.Health, _targetStats.MaxHealth, _targetStats.BlueHealth,
                _targetStats.Joni, _targetStats.SoulValues(Spectator.GlobalSettings.ShowSpellCasts)) : default;
            if (stats && (changed || !_lastValues.Equals(values) || _lastStatsName != target?.Username ||
                          _lastStatsWidth != UnityEngine.Screen.width || _lastStatsId != _targetPlayerId))
            {
                _lastValues = values;
                _lastStatsName = target?.Username;
                _lastStatsId = _targetPlayerId;
                _lastStatsWidth = UnityEngine.Screen.width;
                UpdateTargetInfoText();
            }
            if (drawer && _rosterDirty) RefreshViewerPanelContent();
        }

        private void DestroySpectatorUi()
        {
            DestroyTransitionMarkerElements();
            DestroySpectatorEventSystem();
            if (_spectatorLayout != null)
            {
                _spectatorLayout.Destroy();
                _spectatorLayout = null;
            }

            DestroySprite(_binocularsSprite);
            DestroySprite(_arrowSprite);
            DestroySprite(_soulIconSprite);
            DestroySurface(ref _panelSprite);
            DestroySurface(ref _buttonSprite);
        }

        private static void DestroySurface(ref Sprite sprite)
        {
            if (sprite == null) return;
            UnityEngine.Object.Destroy(sprite.texture);
            UnityEngine.Object.Destroy(sprite);
            sprite = null;
        }

        private static void DestroySprite(Sprite sprite)
        {
            if (sprite != null)
            {
                UnityEngine.Object.Destroy(sprite);
            }
        }
    }
}
