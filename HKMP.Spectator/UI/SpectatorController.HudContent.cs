using System;
using Hkmp.Api.Client;
using HKMP.Spectator.Settings;
using HKMP.Spectator.Shared;
using MagicUI.Core;
using MagicUI.Elements;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private int GetDisplayedViewerCount()
        {
            bool allSpectators = !_followingTarget || !_hasTarget;
            return allSpectators
                ? SpectatorClientAddon.GetViewerCount(ushort.MaxValue)
                : SpectatorClientAddon.GetViewerCount(_targetPlayerId);
        }

        private void UpdateStatusText()
        {
            if (_statusText == null)
            {
                return;
            }

            string mode = _roundDeathSpectator
                ? "ROUND SPECTATOR"
                : (_followingTarget ? "FOLLOWING" : "FREE CAMERA");
            string targetName = string.Empty;
            if (_followingTarget)
            {
                IClientPlayer target = GetTargetPlayer();
                targetName = target != null ? target.Username : "PLAYER " + _targetPlayerId;
            }

            string stateLine = _roundDeathSpectator && !_followingTarget ? "ROUND  •  FREE CAMERA" : mode;
            if (!IsTargetHudEnabled() && !string.IsNullOrWhiteSpace(targetName))
            {
                stateLine += "  •  " + LimitOneLine(targetName, 28);
            }

            if (Time.unscaledTime < _pinNoticeUntil && !_followingTarget)
                stateLine = _pinNotice;
            string instructionLine = _lastExitLocked ? "Exit locked by server" : "";
            if (!_followingTarget && !_roundDeathSpectator && !_lastExitLocked)
            {
                string key = SpectatorInputActions.GetBindingDisplay(SpectatorInputActions.Keybinds?.AddCameraBookmark, "");
                if (key.Length != 0) instructionLine = key + "   Save pin";
            }
            _controlHints.Visibility = Show(instructionLine.Length != 0);
            _statusText.ContentColor = _followingTarget ? FollowAccent : HudAccent;
            _statusText.Text = stateLine;
            _controlHints.Text = instructionLine;
        }

        private void UpdateTargetInfoText()
        {
            if (_targetNameText == null)
            {
                return;
            }

            IClientPlayer target = _followingTarget ? GetTargetPlayer() : null;
            string targetName = target != null
                ? target.Username ?? ("PLAYER " + _targetPlayerId)
                : "PLAYER " + _targetPlayerId;
            int maximumNameCharacters = Mathf.Clamp(
                Mathf.FloorToInt(MagicUI.Core.UI.Screen.width / 55f),
                10,
                24);
            targetName = LimitOneLine(targetName, maximumNameCharacters);

            if (!string.Equals(_lastUiTargetName, targetName, StringComparison.Ordinal))
            {
                _lastUiTargetName = targetName;
                _targetNameText.Text = targetName;
            }

            _healthMasks.Resolve();
            int total = _targetStats.MaxHealth + _targetStats.BlueHealth;
            int capacity = Mathf.Clamp((int)((MagicUI.Core.UI.Screen.width - 440f) / 25f), 8, _targetMasks.Length);
            int blueSlots = Mathf.Min(_targetStats.BlueHealth, capacity - (_targetStats.MaxHealth > 0 ? 1 : 0));
            int normalSlots = Mathf.Min(_targetStats.MaxHealth, capacity - blueSlots);
            bool showCounts = total > capacity;
            for (int i = 0; i < _targetMasks.Length; i++)
            {
                var (slot, graphic) = _targetMasks[i];
                bool blue = i >= normalSlots;
                bool empty = !blue && i >= _targetStats.Health;
                var definition = blue ? _healthMasks.Blue : empty ? _healthMasks.Empty :
                    _targetStats.Joni ? _healthMasks.Joni : _healthMasks.Full;
                bool show = i < normalSlots + blueSlots;
                if (show && definition == null) showCounts = true;
                slot.Visibility = Show(show && definition != null);
                graphic.Set(show ? definition : null, _healthMasks.Full,
                    empty && definition == _healthMasks.Full ? EmptyMask : Color.white);
            }
            _maskOverflow.Visibility = Show(showCounts);
            if (showCounts)
            {
                _maskOverflow.Text = _targetStats.Joni ? (_targetStats.Health + _targetStats.BlueHealth).ToString() :
                    _targetStats.Health + "/" + _targetStats.MaxHealth + (_targetStats.BlueHealth > 0 ? "  +" + _targetStats.BlueHealth : "");
            }
            _targetSoulText.Text = _lastValues.Soul.Current + "/" + _lastValues.Soul.Maximum;
        }

        private void RefreshViewerPanelContent()
        {
            _rosterDirty = false;
            if (_viewerHeadingText == null || _viewerCountText == null)
            {
                return;
            }

            bool allSpectators = !_followingTarget || !_hasTarget;
            int count = GetDisplayedViewerCount();
            _viewerHeadingText.Text = allSpectators ? "ACTIVE SPECTATORS" : "WATCHING PLAYER";
            _viewerCountText.Text = count + (count == 1 ? " VIEWER" : " VIEWERS");

            int pageCount = Math.Max(1, (_viewerRoster.Count + ViewerEntriesPerPage - 1) / ViewerEntriesPerPage);
            _viewerRosterPage = Mathf.Clamp(_viewerRosterPage, 0, pageCount - 1);
            int start = _viewerRosterPage * ViewerEntriesPerPage;

            for (int i = 0; i < _viewerRowTexts.Count; i++)
            {
                int index = start + i;
                TextObject row = _viewerRowTexts[i];
                if (index >= _viewerRoster.Count)
                {
                    row.Text = string.Empty;
                    row.Visibility = Visibility.Collapsed;
                    continue;
                }

                SpectatorRosterEntry entry = _viewerRoster[index];
                string rowText = entry.Username ?? string.Empty;
                if (allSpectators)
                {
                    string watched = entry.Mode == SpectatorMode.Round ? "ROUND" : "FREE CAM";
                    if (entry.TargetPlayerId != ushort.MaxValue && _api != null && _api.ClientManager != null)
                    {
                        IClientPlayer watchedPlayer = _api.ClientManager.GetPlayer(entry.TargetPlayerId);
                        watched = watchedPlayer == null
                            ? "PLAYER " + entry.TargetPlayerId
                            : watchedPlayer.Username ?? ("PLAYER " + entry.TargetPlayerId);
                    }
                    rowText = LimitOneLine(rowText, 17) + "  •  " + LimitOneLine(watched, 17);
                }

                row.Text = LimitOneLine(rowText, 44);
                row.Visibility = Visibility.Visible;
            }

            _viewerPreviousPageButton.Enabled = _viewerRosterPage > 0;
            _viewerNextPageButton.Enabled = _viewerRosterPage + 1 < pageCount;
            _viewerPreviousPageButton.Content = "PREV " + (_viewerRosterPage + 1) + "/" + pageCount;
            _viewerNextPageButton.Content = "NEXT";
        }

        private static string LimitOneLine(string value, int maximumLength)
        {
            if (value != null) value = value.Replace('\r', ' ').Replace('\n', ' ').Replace('<', '‹').Replace('>', '›');
            if (string.IsNullOrEmpty(value) || maximumLength < 2 || value.Length <= maximumLength)
            {
                return value ?? string.Empty;
            }

            return value.Substring(0, maximumLength - 1).TrimEnd() + "…";
        }
    }
}
