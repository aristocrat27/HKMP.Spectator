using System;
using MagicUI.Core;
using MagicUI.Elements;
using UnityEngine;
using MagicImage = MagicUI.Elements.Image;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private const float StatusTop = 52f;
        private const float TargetInfoTop = StatusTop + 72f;

        private void BuildPauseEntryPanel()
        {
            _pauseEntryPanel = CreatePanel("Pause Spectator Entry", HorizontalAlignment.Left,
                VerticalAlignment.Bottom, new Padding(16f, 0f, 0f, 18f), new Padding(10f, 7f, 10f, 7f));
            StackLayout stack = new StackLayout(_spectatorLayout, "Spectate Entry Row")
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8f
            };

            if (_binocularsSprite != null)
            {
                MagicImage icon = new MagicImage(_spectatorLayout, _binocularsSprite, "Spectate Icon")
                {
                    Width = 32f,
                    Height = 28f,
                    Tint = HudAccent,
                    VerticalAlignment = VerticalAlignment.Center,
                    PreserveAspectRatio = true
                };
                stack.Children.Add(icon);
            }

            _pauseEntryButton = CreateUiButton("SPECTATE", "Enter free spectator mode", BeginSpectating);
            stack.Children.Add(_pauseEntryButton);

            _pauseEntryPanel.Child = stack;
        }

        private void BuildSpectatorControls()
        {
            _controlsPanel = CreatePanel("Spectator Controls", HorizontalAlignment.Center,
                VerticalAlignment.Bottom, new Padding(8f, 0f, 8f, 16f), new Padding(10f, 8f, 10f, 8f));
            StackLayout row = new StackLayout(_spectatorLayout, "Spectator Controls")
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8f
            };

            _exitButton = CreateUiButton("EXIT", "Exit spectator mode", RequestSpectatorExit);

            _previousTargetButton = CreateIconUiButton(
                _arrowSprite,
                "PREV",
                "Follow previous player",
                delegate { CycleTarget(-1); });

            _cameraModeButton = CreateUiButton(
                "FOLLOW",
                "Toggle follow and free camera",
                ToggleCameraMode);
            _cameraModeButton.MinWidth = 76f;

            _nextTargetButton = CreateIconUiButton(
                _arrowSprite,
                "NEXT",
                "Follow next player",
                delegate { CycleTarget(1); },
                true);

            _transitionButton = CreateUiButton(
                "PATHS",
                "Show or hide scene transitions",
                delegate
                {
                    _showTransitions = !_showTransitions;
                    if (_showTransitions) _nextTransitionRefreshAt = 0f;
                });

            _saveBookmarkButton = CreateUiButton(
                "+ PIN",
                "Save current camera position as a map pin",
                TryAddCameraBookmark);

            _viewerToggleButton = CreateUiButton(
                "VIEWERS",
                "Show active spectators", ToggleViewerDrawer);

            row.Children.Add(_exitButton);
            row.Children.Add(_previousTargetButton);
            row.Children.Add(_cameraModeButton);
            row.Children.Add(_nextTargetButton);
            row.Children.Add(_transitionButton);
            row.Children.Add(_saveBookmarkButton);
            row.Children.Add(_viewerToggleButton);

            _controlsPanel.Child = row;
        }

        private void BuildStatusPanel()
        {
            _statusPanel = CreatePanel("Spectator Status", HorizontalAlignment.Center,
                VerticalAlignment.Top, new Padding(8f, StatusTop, 8f, 0f), new Padding(16f, 8f, 16f, 8f));
            _statusText = CreateText("FREE CAMERA", 19, MagicUI.Core.UI.TrajanBold,
                HudAccent, "Spectator Status Text");
            _statusText.TextAlignment = HorizontalAlignment.Center;
            _statusText.MaxWidth = Mathf.Max(320f, Mathf.Min(1200f, MagicUI.Core.UI.Screen.width - 64f));
            _statusText.MaxHeight = 66f;

            _controlHints = CreateText("", 18, MagicUI.Core.UI.Perpetua,
                HudSecondary, "Camera shortcuts");
            _controlHints.TextAlignment = HorizontalAlignment.Center;
            var header = new StackLayout(_spectatorLayout, "Camera status")
            {
                Orientation = Orientation.Vertical, Spacing = 4f
            };
            header.Children.Add(_statusText);
            header.Children.Add(_controlHints);
            _statusPanel.Child = header;
        }

        private void BuildMapHint()
        {
            _mapHintPanel = CreatePanel("Map destination", HorizontalAlignment.Center,
                VerticalAlignment.Bottom, new Padding(0f, 0f, 0f, 24f), new Padding(16f, 8f, 16f, 8f));
            _mapHint = CreateText("", 20, MagicUI.Core.UI.Perpetua, HudText, "Pin destination");
            _mapHint.TextAlignment = HorizontalAlignment.Center;
            _mapHint.MaxWidth = Mathf.Max(240f, MagicUI.Core.UI.Screen.width - 64f);
            _mapActions = CreateText("", 18, MagicUI.Core.UI.Perpetua, HudAccent, "Pin controls");
            _mapActions.TextAlignment = HorizontalAlignment.Center;
            var hint = new StackLayout(_spectatorLayout, "Map pin hint")
            {
                Orientation = Orientation.Vertical, Spacing = 4f
            };
            hint.Children.Add(_mapHint);
            hint.Children.Add(_mapActions);
            _mapHintPanel.Child = hint;
            _mapHintPanel.Visibility = Visibility.Collapsed;
        }

        private void BuildTargetInfoPanel()
        {
            _targetInfoPanel = CreatePanel("Target Info HUD", HorizontalAlignment.Center,
                VerticalAlignment.Top, new Padding(8f, TargetInfoTop, 8f, 0f), new Padding(12f, 6f, 12f, 6f));
            StackLayout row = new StackLayout(_spectatorLayout, "Target Health And Soul Row")
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8f
            };

            _targetNameText = CreateText(string.Empty, 17, MagicUI.Core.UI.TrajanBold,
                HudText, "Target Name");
            _targetNameText.MaxWidth = Mathf.Max(140f, Mathf.Min(240f, MagicUI.Core.UI.Screen.width * 0.28f));
            row.Children.Add(_targetNameText);

            var masks = new StackLayout(_spectatorLayout, "Health masks")
            {
                Orientation = Orientation.Horizontal, Spacing = 1f
            };
            for (int i = 0; i < _targetMasks.Length; i++)
            {
                var mask = new MagicImage(_spectatorLayout, _soulIconSprite, "Health mask " + i)
                {
                    Width = 24f,
                    Height = 24f,
                    Tint = Color.clear,
                    VerticalAlignment = VerticalAlignment.Center
                };
                _targetMasks[i] = (mask, HealthMaskGraphic.Attach(mask.GameObject.transform));
                masks.Children.Add(mask);
            }
            row.Children.Add(masks);
            _maskOverflow = CreateText("", 18, MagicUI.Core.UI.Perpetua, HudText, "Extra masks");
            row.Children.Add(_maskOverflow);

            if (_soulIconSprite != null)
            {
                row.Children.Add(new MagicImage(_spectatorLayout, _soulIconSprite, "Target Soul Icon")
                {
                    Width = 22f,
                    Height = 22f,
                    PreserveAspectRatio = true,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            _targetSoulText = CreateText("0/0", 20, MagicUI.Core.UI.Perpetua,
                HudText, "Target Soul Value");
            row.Children.Add(_targetSoulText);

            _targetInfoPanel.Child = row;
        }

        private void BuildViewerPanel()
        {
            _viewerPanel = CreatePanel("Viewer Drawer", HorizontalAlignment.Right,
                VerticalAlignment.Center, new Padding(0f, 0f, 18f, 0f), new Padding(12f, 9f, 12f, 9f));
            StackLayout stack = new StackLayout(_spectatorLayout, "Viewer Drawer Content")
            {
                Orientation = Orientation.Vertical,
                Spacing = 6f
            };

            _viewerHeadingText = CreateText("ACTIVE SPECTATORS", 17, MagicUI.Core.UI.TrajanBold,
                HudAccent, "Viewer Drawer Heading");
            stack.Children.Add(_viewerHeadingText);
            _viewerCountText = CreateText("0 VIEWERS", 18, MagicUI.Core.UI.Perpetua,
                HudSecondary, "Viewer Drawer Count");
            stack.Children.Add(_viewerCountText);

            for (int i = 0; i < ViewerEntriesPerPage; i++)
            {
                TextObject row = CreateText(string.Empty, 18, MagicUI.Core.UI.Perpetua,
                    HudText, "Viewer Row " + i);
                row.MaxWidth = Mathf.Max(180f, Mathf.Min(280f, MagicUI.Core.UI.Screen.width * 0.3f));
                row.Visibility = Visibility.Collapsed;
                _viewerRowTexts.Add(row);
                stack.Children.Add(row);
            }

            StackLayout pager = new StackLayout(_spectatorLayout, "Viewer Page Controls")
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6f
            };
            _viewerPreviousPageButton = CreateUiButton("PREV", "Previous page of viewers", delegate
            {
                _viewerRosterPage = Math.Max(0, _viewerRosterPage - 1);
                RefreshViewerPanelContent();
            });
            _viewerNextPageButton = CreateUiButton("NEXT", "Next page of viewers", delegate
            {
                _viewerRosterPage++;
                RefreshViewerPanelContent();
            });
            pager.Children.Add(_viewerPreviousPageButton);
            pager.Children.Add(_viewerNextPageButton);
            stack.Children.Add(pager);

            _viewerPanel.Child = stack;
            _viewerPanel.Visibility = Visibility.Collapsed;
        }
    }
}
