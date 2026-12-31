using System;
using MagicUI.Core;
using UnityEngine;
using MagicButton = MagicUI.Elements.Button;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private sealed class TransitionMarkerElement
        {
            public TransitionPoint Point;
            public MagicButton Button;
            public Vector2 Position = Vector2.negativeInfinity;
        }

        private void UpdateTransitionMarkerUi(bool spectatorUiVisible)
        {
            if (!spectatorUiVisible || !_showTransitions)
            {
                for (int i = 0; i < _transitionMarkerElements.Count; i++)
                {
                    _transitionMarkerElements[i].Button.Visibility = Visibility.Collapsed;
                }
                return;
            }

            EnsureTransitionMarkerElements();
            Camera worldCamera = GetWorldCamera();
            if (worldCamera == null)
            {
                return;
            }

            float width = MagicUI.Core.UI.Screen.width;
            float height = MagicUI.Core.UI.Screen.height;
            float scaleX = width / Mathf.Max(1, UnityEngine.Screen.width);
            float scaleY = height / Mathf.Max(1, UnityEngine.Screen.height);
            float headerWidth = _statusPanel.ContentSize.x;
            float headerBottom = StatusTop + _statusPanel.ContentSize.y;
            if (_targetInfoPanel.Visibility == Visibility.Visible)
            {
                headerWidth = Mathf.Max(headerWidth, _targetInfoPanel.ContentSize.x);
                headerBottom = Mathf.Max(headerBottom, TargetInfoTop + _targetInfoPanel.ContentSize.y);
            }
            for (int i = 0; i < _transitionMarkerElements.Count; i++)
            {
                TransitionMarkerElement entry = _transitionMarkerElements[i];
                TransitionPoint point = entry.Point;
                if (point == null || point.gameObject == null ||
                    !point.gameObject.scene.IsValid() || !point.gameObject.scene.isLoaded)
                {
                    entry.Button.Visibility = Visibility.Collapsed;
                    continue;
                }

                Vector3 screen = worldCamera.WorldToScreenPoint(point.transform.position);
                float x = screen.x * scaleX;
                float y = height - screen.y * scaleY;
                float minY = Mathf.Abs(x - width * 0.5f) < headerWidth * 0.5f + 60f
                    ? headerBottom + 8f : 72f;
                var position = new Vector2(
                    Mathf.Clamp(Mathf.Round(x - 48f), 10f, Mathf.Max(10f, width - 120f)),
                    Mathf.Clamp(Mathf.Round(y - 17f), minY, Mathf.Max(minY, height - 110f)));
                if (position != entry.Position)
                {
                    entry.Position = position;
                    entry.Button.Padding = new Padding(position.x, position.y, 0f, 0f);
                }
                if (entry.Button.Visibility != Visibility.Visible) entry.Button.Visibility = Visibility.Visible;
            }
        }

        private void EnsureTransitionMarkerElements()
        {
            RefreshTransitionCacheIfNeeded();
            if (ReferenceEquals(_lastUiTransitionPoints, _transitionPoints)) return;
            DestroyTransitionMarkerElements();
            _lastUiTransitionPoints = _transitionPoints;
            for (int i = 0; i < _transitionPoints.Length; i++)
            {
                TransitionPoint point = _transitionPoints[i];
                if (point == null)
                {
                    continue;
                }

                TransitionPoint captured = point;
                string label = GetTransitionShortName(point);
                bool canSelect = !string.IsNullOrWhiteSpace(point.targetScene);
                MagicButton marker = CreateUiButton(label, "Transition " + i, delegate
                {
                    if (canSelect)
                    {
                        BeginTransitionFromMarker(captured);
                    }
                });
                marker.FontSize = 14;
                marker.Margin = 8f;
                marker.MinHeight = 34f;
                marker.Enabled = canSelect;
                marker.HorizontalAlignment = HorizontalAlignment.Left;
                marker.VerticalAlignment = VerticalAlignment.Top;
                marker.Visibility = Visibility.Collapsed;
                _transitionMarkerElements.Add(new TransitionMarkerElement
                {
                    Point = point,
                    Button = marker
                });
            }
        }

        private void BeginTransitionFromMarker(TransitionPoint point)
        {
            if (point == null || string.IsNullOrWhiteSpace(point.targetScene) || _transitionInProgress)
            {
                return;
            }

            _roundDeathManualFreeCamera = _roundDeathSpectator;
            LeaveFollow();
            BeginSceneTransition(point.targetScene, point.entryPoint ?? string.Empty, point.name);
        }

        private void DestroyTransitionMarkerElements()
        {
            for (int i = 0; i < _transitionMarkerElements.Count; i++)
            {
                if (_transitionMarkerElements[i].Button != null)
                {
                    _transitionMarkerElements[i].Button.Destroy();
                }
            }
            _transitionMarkerElements.Clear();
            _lastUiTransitionPoints = new TransitionPoint[0];
        }
    }
}
