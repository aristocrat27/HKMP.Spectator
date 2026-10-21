using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace HKMP.Spectator.Client
{
    internal sealed class SpectatorVisionOverride
    {
        private bool _refreshRequested = true;
        private string _capturedSceneName = string.Empty;

        private const BindingFlags InstanceFlags =
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic;

        private readonly Dictionary<Renderer, bool> _originalRendererStates =
            new Dictionary<Renderer, bool>();

        public void Apply(string currentSceneName)
        {
            if (string.IsNullOrWhiteSpace(currentSceneName))
            {
                Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                currentSceneName = activeScene.IsValid() ? activeScene.name : string.Empty;
            }

            if (!string.Equals(
                    _capturedSceneName,
                    currentSceneName,
                    StringComparison.OrdinalIgnoreCase))
            {
                Restore();
                _capturedSceneName = currentSceneName ?? string.Empty;
                _refreshRequested = true;
            }

            if (_refreshRequested)
            {
                RefreshSpectatorVisionObjects(_capturedSceneName);
                _refreshRequested = false;
            }

            EnforceSpectatorVision();
        }

        public void Invalidate()
        {
            _refreshRequested = true;
        }

        public void Restore()
        {
            foreach (KeyValuePair<Renderer, bool> pair in _originalRendererStates)
            {
                if (pair.Key != null)
                {
                    pair.Key.enabled = pair.Value;
                }
            }

            _originalRendererStates.Clear();
            _capturedSceneName = string.Empty;
            _refreshRequested = true;
        }

        private void RefreshSpectatorVisionObjects(string currentSceneName)
        {
            Transform[] transforms = Object.FindObjectsOfType<Transform>(true);
            if (transforms == null)
            {
                return;
            }

            foreach (Transform item in transforms)
            {
                if (item == null)
                {
                    continue;
                }

                GameObject gameObject = item.gameObject;
                if (gameObject == null ||
                    !gameObject.scene.IsValid() ||
                    !gameObject.scene.isLoaded)
                {
                    continue;
                }

                string objectSceneName = gameObject.scene.name;
                bool isCurrentSceneObject = string.Equals(
                    objectSceneName,
                    currentSceneName,
                    StringComparison.OrdinalIgnoreCase);
                bool hiddenBarrier =
                    isCurrentSceneObject && IsSpectatorHiddenBarrier(item);
                bool darknessOverlay =
                    isCurrentSceneObject &&
                    IsSpectatorDarknessOverlay(gameObject);
                if (!hiddenBarrier && !darknessOverlay)
                {
                    continue;
                }

                Renderer[] renderers =
                    gameObject.GetComponentsInChildren<Renderer>(true);

                foreach (Renderer renderer in renderers)
                {
                    if (renderer == null || _originalRendererStates.ContainsKey(renderer))
                    {
                        continue;
                    }

                    _originalRendererStates.Add(renderer, renderer.enabled);
                }
            }

            RemoveDestroyedRenderers();
        }

        private void EnforceSpectatorVision()
        {
            List<Renderer> destroyed = null;

            foreach (KeyValuePair<Renderer, bool> pair in _originalRendererStates)
            {
                Renderer renderer = pair.Key;
                if (renderer == null)
                {
                    if (destroyed == null)
                    {
                        destroyed = new List<Renderer>();
                    }

                    destroyed.Add(renderer);
                    continue;
                }

                if (renderer.enabled)
                {
                    renderer.enabled = false;
                }
            }

            if (destroyed != null)
            {
                foreach (Renderer renderer in destroyed)
                {
                    _originalRendererStates.Remove(renderer);
                }
            }
        }

        private void RemoveDestroyedRenderers()
        {
            List<Renderer> destroyed = null;

            foreach (Renderer renderer in _originalRendererStates.Keys)
            {
                if (renderer != null)
                {
                    continue;
                }

                if (destroyed == null)
                {
                    destroyed = new List<Renderer>();
                }

                destroyed.Add(renderer);
            }

            if (destroyed == null)
            {
                return;
            }

            foreach (Renderer renderer in destroyed)
            {
                _originalRendererStates.Remove(renderer);
            }
        }

        private static bool IsSpectatorHiddenBarrier(Transform transform)
        {
            if (transform == null)
            {
                return false;
            }

            Transform current = transform;
            int depth = 0;
            while (current != null && depth < 4)
            {
                GameObject gameObject = current.gameObject;
                string objectName = NormalizeName(gameObject.name);
                if (HasExplicitBarrierName(objectName) || HasBreakableFsm(gameObject, objectName))
                {
                    return true;
                }

                current = current.parent;
                depth++;
            }

            return false;
        }

        private static bool HasExplicitBarrierName(string objectName)
        {
            if (string.IsNullOrWhiteSpace(objectName))
            {
                return false;
            }

            bool structuralName =
                objectName.Contains("wall") ||
                objectName.Contains("passage") ||
                objectName.Contains("floor") ||
                objectName.Contains("ceiling") ||
                objectName.Contains("door") ||
                objectName.Contains("barrier") ||
                objectName.Contains("blocker");

            if (!structuralName)
            {
                return false;
            }

            return objectName.Contains("breakable") ||
                   objectName.Contains("secret") ||
                   objectName.Contains("hidden") ||
                   objectName.Contains("unopened") ||
                   objectName.Contains("blocked_passage") ||
                   objectName.Contains("blocked_door") ||
                   objectName.Contains("sealed_passage") ||
                   objectName.Contains("sealed_door");
        }

        private static bool HasBreakableFsm(GameObject gameObject, string objectName)
        {
            Component[] components = gameObject.GetComponents<Component>();
            foreach (Component component in components)
            {
                if (component == null)
                {
                    continue;
                }

                string fsmName = NormalizeName(GetPlayMakerFsmName(component));
                if (string.IsNullOrWhiteSpace(fsmName))
                {
                    continue;
                }

                if (fsmName == "breakable_wall_v2" ||
                    fsmName == "break_floor" ||
                    fsmName == "breakable_floor" ||
                    fsmName == "breakable_ceiling" ||
                    fsmName == "breakable_door" ||
                    fsmName == "breakable_wall" ||
                    fsmName.Contains("breakable_wall") ||
                    fsmName.Contains("breakable_floor") ||
                    fsmName.Contains("breakable_passage"))
                {
                    return true;
                }

                if (fsmName == "fsm" && HasBarrierStructureName(objectName))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasBarrierStructureName(string objectName)
        {
            return objectName.Contains("wall") ||
                   objectName.Contains("passage") ||
                   objectName.Contains("floor") ||
                   objectName.Contains("ceiling") ||
                   objectName.Contains("door") ||
                   objectName.Contains("barrier") ||
                   objectName.Contains("blocker");
        }

        private static bool IsSpectatorDarknessOverlay(GameObject gameObject)
        {
            Transform ancestor = gameObject.transform;
            while (ancestor != null)
            {
                if (ancestor.GetComponent<HeroController>() != null)
                {
                    return false;
                }

                ancestor = ancestor.parent;
            }

            string objectName = NormalizeName(gameObject.name);
            if (objectName == "vignette" ||
                objectName.Contains("vignette_mask") ||
                objectName.Contains("darkness_mask") ||
                objectName.Contains("darkness_overlay") ||
                objectName.Contains("dark_room_mask") ||
                objectName.Contains("darkroom_mask") ||
                objectName.Contains("black_mask") ||
                objectName.Contains("black_overlay") ||
                objectName.Contains("lantern_vignette") ||
                objectName.Contains("camera_darkness"))
            {
                return true;
            }

            Component[] components = gameObject.GetComponents<Component>();
            foreach (Component component in components)
            {
                if (component == null)
                {
                    continue;
                }

                string typeName = component.GetType().Name;
                if (string.Equals(typeName, "Vignette", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(typeName, "DarknessMask", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(typeName, "DarknessOverlay", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string GetPlayMakerFsmName(Component component)
        {
            Type componentType = component.GetType();
            if (!string.Equals(
                    componentType.FullName,
                    "HutongGames.PlayMaker.PlayMakerFSM",
                    StringComparison.Ordinal))
            {
                return null;
            }

            PropertyInfo nameProperty = componentType.GetProperty(
                "FsmName",
                InstanceFlags);

            if (nameProperty != null && nameProperty.PropertyType == typeof(string))
            {
                try
                {
                    return nameProperty.GetValue(component, null) as string;
                }
                catch
                {
                }
            }

            FieldInfo nameField = componentType.GetField(
                "FsmName",
                InstanceFlags);

            if (nameField != null && nameField.FieldType == typeof(string))
            {
                try
                {
                    return nameField.GetValue(component) as string;
                }
                catch
                {
                }
            }

            PropertyInfo fsmProperty = componentType.GetProperty(
                "Fsm",
                InstanceFlags);

            if (fsmProperty == null)
            {
                return null;
            }

            object fsm;
            try
            {
                fsm = fsmProperty.GetValue(component, null);
            }
            catch
            {
                return null;
            }

            if (fsm == null)
            {
                return null;
            }

            PropertyInfo innerNameProperty = fsm.GetType().GetProperty(
                "FsmName",
                InstanceFlags);

            if (innerNameProperty == null || innerNameProperty.PropertyType != typeof(string))
            {
                return null;
            }

            try
            {
                return innerNameProperty.GetValue(fsm, null) as string;
            }
            catch
            {
                return null;
            }
        }

        private static string NormalizeName(string value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? string.Empty
                : value.Trim()
                    .ToLowerInvariant()
                    .Replace(' ', '_')
                    .Replace('-', '_');
        }
    }
}
