using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HKMP.Spectator.UI
{
    internal sealed class SpectatorHudVisibility
    {
        private const float RefreshInterval = 0.25f;
        private const int ScanBudgetPerFrame = 64;

        private static readonly NormalizedNameComparer NameComparer =
            new NormalizedNameComparer();

        private static readonly HashSet<string> HudRootNames =
            new HashSet<string>(NameComparer)
            {
                "hud",
                "hudroot",
                "mainhud",
                "mainhudroot",
                "hudcamera",
                "hudcam",
                "hudcanvas",
                "hudcanvasroot",
                "hudcameraroot"
            };

        private static readonly HashSet<string> HudPartNames =
            new HashSet<string>(NameComparer)
            {
                "geo",
                "geocounter",
                "geocount",
                "health",
                "healthbar",
                "healthmeter",
                "healthcontainer",
                "healthicons",
                "mask",
                "maskdisplay",
                "maskcontainer",
                "soul",
                "soulmeter",
                "soulcontainer",
                "soulmetercontainer",
                "soulorb",
                "bluehealth",
                "bluehealthbar",
                "bluehealthcontainer",
                "charm",
                "charmhud",
                "compass",
                "compasshud",
                "nailart",
                "focus",
                "spell"
            };

        private readonly Dictionary<GameObject, bool> _originalActiveStates =
            new Dictionary<GameObject, bool>();
        private readonly Stack<Transform> _scanStack = new Stack<Transform>(256);
        private readonly List<GameObject> _destroyedObjectBuffer =
            new List<GameObject>(16);

        private bool _hidden;
        private Transform _cameraRoot;
        private Transform _canvasRoot;
        private int _children;
        private float _nextDiscovery;
        private bool _scanInProgress;
        private float _nextRefreshAt;
        private static readonly FieldInfo HkmpRootField = typeof(Hkmp.Api.Client.IClientApi).Assembly
            .GetType("Hkmp.Ui.UiManager")?.GetField("UiGameObject",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private Transform _hkmpUiRoot;
        private Transform _scanHkmpUiRoot;

        public void Hide()
        {
            _hidden = true;
            _nextDiscovery = _nextRefreshAt = 0f;
            BeginRefresh();
        }

        public void MaintainHidden()
        {
            if (!_hidden)
            {
                return;
            }

            if (!_scanInProgress && Time.unscaledTime >= _nextRefreshAt)
            {
                BeginRefresh();
            }

            if (_scanInProgress)
            {
                ProcessRefreshBatch();
            }
        }

        public void Restore()
        {
            _hidden = false;

            foreach (KeyValuePair<GameObject, bool> item in _originalActiveStates)
            {
                if (item.Key != null)
                {
                    item.Key.SetActive(item.Value);
                }
            }

            _originalActiveStates.Clear();
            _destroyedObjectBuffer.Clear();
            _scanStack.Clear();
            _scanInProgress = false;
            _cameraRoot = _canvasRoot = _scanHkmpUiRoot = _hkmpUiRoot = null;
            _nextRefreshAt = 0f;
        }

        private void BeginRefresh()
        {
            _scanStack.Clear();
            _scanInProgress = false;
            var cameras = GameCameras.instance;
            if (cameras == null || cameras.hudCamera == null || cameras.hudCanvas == null)
            {
                CompleteRefresh();
                return;
            }

            var camera = cameras.hudCamera.transform;
            var canvas = cameras.hudCanvas.transform;
            int children = camera.childCount + canvas.childCount;
            if (camera == _cameraRoot && canvas == _canvasRoot && children == _children &&
                Time.unscaledTime < _nextDiscovery)
            {
                CompleteRefresh();
                return;
            }

            _cameraRoot = camera;
            _canvasRoot = canvas;
            _children = children;
            _nextDiscovery = Time.unscaledTime + 15f;
            _scanHkmpUiRoot = GetHkmpUiRoot();
            _scanStack.Push(camera);
            if (!canvas.IsChildOf(camera)) _scanStack.Push(canvas);
            _scanInProgress = true;
        }

        private void ProcessRefreshBatch()
        {
            long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 4000;
            int processed = 0;
            while (_scanStack.Count > 0 && processed < ScanBudgetPerFrame)
            {
                if ((processed & 7) == 0 && processed > 0 && Stopwatch.GetTimestamp() >= until) break;
                Transform transform = _scanStack.Pop();
                if (transform == null)
                {
                    continue;
                }

                processed++;
                if (transform == _scanHkmpUiRoot) continue;
                int childCount = transform.childCount;
                for (int childIndex = 0; childIndex < childCount; childIndex++)
                {
                    Transform child = transform.GetChild(childIndex);
                    if (child != null)
                    {
                        _scanStack.Push(child);
                    }
                }

                GameObject gameObject = transform.gameObject;
                if (gameObject != null &&
                    HudPartNames.Contains(gameObject.name) &&
                    HasHudOrUiAncestor(transform))
                {
                    CaptureAndHide(gameObject);
                }
            }

            if (_scanStack.Count == 0)
            {
                CompleteRefresh();
            }
        }

        private void CompleteRefresh()
        {
            _scanInProgress = false;
            _scanHkmpUiRoot = null;
            RemoveDestroyedObjects();

            foreach (KeyValuePair<GameObject, bool> item in _originalActiveStates)
            {
                if (item.Key != null && item.Key.activeSelf)
                {
                    item.Key.SetActive(false);
                }
            }

            _nextRefreshAt = Time.unscaledTime + RefreshInterval;
        }

        private Transform GetHkmpUiRoot()
        {
            if (_hkmpUiRoot != null)
            {
                return _hkmpUiRoot;
            }

            var ui = HkmpRootField?.GetValue(null) as GameObject;
            _hkmpUiRoot = ui != null ? ui.transform : null;
            return _hkmpUiRoot;
        }

        private void CaptureAndHide(GameObject gameObject)
        {
            if (gameObject == null)
            {
                return;
            }

            if (!_originalActiveStates.ContainsKey(gameObject))
            {
                _originalActiveStates.Add(gameObject, gameObject.activeSelf);
            }

            if (gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        private void RemoveDestroyedObjects()
        {
            _destroyedObjectBuffer.Clear();
            foreach (GameObject gameObject in _originalActiveStates.Keys)
            {
                if (gameObject == null)
                {
                    _destroyedObjectBuffer.Add(gameObject);
                }
            }

            for (int i = 0; i < _destroyedObjectBuffer.Count; i++)
            {
                _originalActiveStates.Remove(_destroyedObjectBuffer[i]);
            }

            _destroyedObjectBuffer.Clear();
        }

        private static bool HasHudOrUiAncestor(Transform transform)
        {
            if (transform != null && transform.GetComponent<Canvas>() != null)
            {
                return true;
            }

            Transform current = transform != null ? transform.parent : null;
            int depth = 0;

            while (current != null && depth < 8)
            {
                string objectName = current.name;
                if (HudRootNames.Contains(objectName) ||
                    IsHudRootPrefix(objectName) ||
                    current.GetComponent<Canvas>() != null)
                {
                    return true;
                }

                current = current.parent;
                depth++;
            }

            return false;
        }

        private static bool IsHudRootPrefix(string value)
        {
            return StartsWithNormalized(value, "hudcamera") ||
                   StartsWithNormalized(value, "hudcanvas") ||
                   StartsWithNormalized(value, "hudroot") ||
                   StartsWithNormalized(value, "mainhud");
        }

        private static bool StartsWithNormalized(string value, string prefix)
        {
            if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(prefix))
            {
                return false;
            }

            int prefixIndex = 0;
            for (int i = 0; i < value.Length && prefixIndex < prefix.Length; i++)
            {
                char character = value[i];
                if (!char.IsLetterOrDigit(character))
                {
                    continue;
                }

                if (char.ToLowerInvariant(character) != prefix[prefixIndex])
                {
                    return false;
                }

                prefixIndex++;
            }

            return prefixIndex == prefix.Length;
        }

        private sealed class NormalizedNameComparer : IEqualityComparer<string>
        {
            public bool Equals(string first, string second)
            {
                if (ReferenceEquals(first, second))
                {
                    return true;
                }

                if (first == null || second == null)
                {
                    return false;
                }

                int firstEnd = GetEffectiveLength(first);
                int secondEnd = GetEffectiveLength(second);
                int firstIndex = 0;
                int secondIndex = 0;

                while (true)
                {
                    while (firstIndex < firstEnd && !char.IsLetterOrDigit(first[firstIndex]))
                    {
                        firstIndex++;
                    }

                    while (secondIndex < secondEnd && !char.IsLetterOrDigit(second[secondIndex]))
                    {
                        secondIndex++;
                    }

                    if (firstIndex >= firstEnd || secondIndex >= secondEnd)
                    {
                        return firstIndex >= firstEnd && secondIndex >= secondEnd;
                    }

                    if (char.ToLowerInvariant(first[firstIndex]) !=
                        char.ToLowerInvariant(second[secondIndex]))
                    {
                        return false;
                    }

                    firstIndex++;
                    secondIndex++;
                }
            }

            public int GetHashCode(string value)
            {
                if (value == null)
                {
                    return 0;
                }

                int hash = 17;
                int end = GetEffectiveLength(value);
                for (int i = 0; i < end; i++)
                {
                    char character = value[i];
                    if (char.IsLetterOrDigit(character))
                    {
                        hash = (hash * 31) + char.ToLowerInvariant(character);
                    }
                }

                return hash;
            }

            private static int GetEffectiveLength(string value)
            {
                int alphanumericCount = 0;
                int suffixStart = -1;
                for (int i = value.Length - 1; i >= 0; i--)
                {
                    if (!char.IsLetterOrDigit(value[i]))
                    {
                        continue;
                    }

                    alphanumericCount++;
                    if (alphanumericCount == 5)
                    {
                        suffixStart = i;
                        break;
                    }
                }

                if (suffixStart < 0)
                {
                    return value.Length;
                }

                const string cloneSuffix = "clone";
                int suffixIndex = 0;
                for (int i = suffixStart; i < value.Length; i++)
                {
                    if (!char.IsLetterOrDigit(value[i]))
                    {
                        continue;
                    }

                    if (suffixIndex >= cloneSuffix.Length ||
                        char.ToLowerInvariant(value[i]) != cloneSuffix[suffixIndex])
                    {
                        return value.Length;
                    }

                    suffixIndex++;
                }

                return suffixIndex == cloneSuffix.Length ? suffixStart : value.Length;
            }
        }
    }
}
