using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed class SpectatorHudVisibility
    {
        private const float RefreshInterval = 0.25f;

        private static readonly HashSet<string> HudRootNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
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
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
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
                "inventory",
                "inventoryhud",
                "charm",
                "charmhud",
                "map",
                "maphud",
                "compass",
                "compasshud",
                "nailart",
                "focus",
                "spell"
            };

        private readonly Dictionary<GameObject, bool> _originalActiveStates =
            new Dictionary<GameObject, bool>();

        private bool _hidden;
        private float _nextRefreshAt;
        private Transform _hkmpUiRoot;

        public void Hide()
        {
            _hidden = true;
            _nextRefreshAt = 0f;
            RefreshAndHide();
        }

        public void MaintainHidden()
        {
            if (!_hidden || Time.unscaledTime < _nextRefreshAt)
            {
                return;
            }

            RefreshAndHide();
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
            _nextRefreshAt = 0f;
        }

        private void RefreshAndHide()
        {
            Transform hkmpUiRoot = GetHkmpUiRoot();
            Transform[] transforms = Resources.FindObjectsOfTypeAll<Transform>();

            if (transforms != null)
            {
                foreach (Transform transform in transforms)
                {
                    if (transform == null)
                    {
                        continue;
                    }

                    GameObject gameObject = transform.gameObject;
                    if (gameObject == null ||
                        IsInsideHkmpUi(transform, hkmpUiRoot) ||
                        !gameObject.scene.IsValid() ||
                        !gameObject.scene.isLoaded ||
                        !HudPartNames.Contains(NormalizeName(gameObject.name)) ||
                        !HasHudOrUiAncestor(transform))
                    {
                        continue;
                    }

                    Capture(gameObject);
                }
            }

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

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type uiManagerType = assemblies[i].GetType("Hkmp.Ui.UiManager", false);
                if (uiManagerType == null)
                {
                    continue;
                }

                FieldInfo uiGameObjectField = uiManagerType.GetField(
                    "UiGameObject",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (uiGameObjectField == null)
                {
                    continue;
                }

                GameObject uiGameObject = uiGameObjectField.GetValue(null) as GameObject;
                if (uiGameObject == null)
                {
                    continue;
                }

                _hkmpUiRoot = uiGameObject.transform;
                return _hkmpUiRoot;
            }

            return null;
        }

        private static bool IsInsideHkmpUi(Transform transform, Transform hkmpUiRoot)
        {
            return transform != null &&
                   hkmpUiRoot != null &&
                   (transform == hkmpUiRoot || transform.IsChildOf(hkmpUiRoot));
        }

        private void Capture(GameObject gameObject)
        {
            if (gameObject == null || _originalActiveStates.ContainsKey(gameObject))
            {
                return;
            }

            _originalActiveStates.Add(gameObject, gameObject.activeSelf);
        }

        private void RemoveDestroyedObjects()
        {
            List<GameObject> destroyed = null;
            foreach (GameObject gameObject in _originalActiveStates.Keys)
            {
                if (gameObject != null)
                {
                    continue;
                }

                if (destroyed == null)
                {
                    destroyed = new List<GameObject>();
                }

                destroyed.Add(gameObject);
            }

            if (destroyed == null)
            {
                return;
            }

            foreach (GameObject gameObject in destroyed)
            {
                _originalActiveStates.Remove(gameObject);
            }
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
                string normalizedName = NormalizeName(current.name);
                if (HudRootNames.Contains(normalizedName) ||
                    IsHudRootPrefix(normalizedName) ||
                    current.GetComponent<Canvas>() != null)
                {
                    return true;
                }

                current = current.parent;
                depth++;
            }

            return false;
        }

        private static bool IsHudRootPrefix(string normalizedName)
        {
            return normalizedName.StartsWith("hudcamera", StringComparison.OrdinalIgnoreCase) ||
                   normalizedName.StartsWith("hudcanvas", StringComparison.OrdinalIgnoreCase) ||
                   normalizedName.StartsWith("hudroot", StringComparison.OrdinalIgnoreCase) ||
                   normalizedName.StartsWith("mainhud", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeName(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            char[] result = new char[value.Length];
            int length = 0;
            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
                if (char.IsLetterOrDigit(character))
                {
                    result[length++] = char.ToLowerInvariant(character);
                }
            }

            if (length >= 5 &&
                result[length - 5] == 'c' &&
                result[length - 4] == 'l' &&
                result[length - 3] == 'o' &&
                result[length - 2] == 'n' &&
                result[length - 1] == 'e')
            {
                length -= 5;
            }

            return new string(result, 0, length);
        }
    }
}
