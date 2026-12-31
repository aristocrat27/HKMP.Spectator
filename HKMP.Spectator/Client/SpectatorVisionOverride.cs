using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HKMP.Spectator.Client
{
    internal sealed class SpectatorVisionOverride
    {
        internal static string RadianceGate(string scene) => scene switch
        {
            "Dream_Final_Boss" => "door1",
            "GG_Radiance" => "door_dreamEnter",
            _ => null
        };

        internal static bool IsRadianceCurtain(Transform item) =>
            (item.name == "White Fader" || item.name == "white_solid") &&
            item.parent != null && item.parent.name == "Boss Control";

        private readonly List<Renderer> _radianceCurtains = new(3);

        internal void HideRadianceCurtains(int layers, List<Renderer> hidden)
        {
            foreach (var renderer in _radianceCurtains)
            {
                if (renderer == null || !renderer.enabled || renderer.forceRenderingOff ||
                    (layers & (1 << renderer.gameObject.layer)) == 0) continue;
                renderer.forceRenderingOff = true;
                hidden.Add(renderer);
            }
        }

        private const int SceneScanBudgetPerFrame = 128;
        private const float BarrierEnforcementInterval = 0.1f;

        private bool _refreshRequested = true;
        private bool _scanInProgress;
        private float _nextBarrierEnforcementAt;
        private string _capturedSceneName = string.Empty;

        private readonly List<GameObject> _roots = new List<GameObject>();

        private readonly Dictionary<Renderer, bool> _originalRendererStates =
            new Dictionary<Renderer, bool>();
        private readonly HashSet<Renderer> _hiddenBarrierRenderers =
            new HashSet<Renderer>();
        private readonly HashSet<Renderer> _darknessOverlayRenderers =
            new HashSet<Renderer>();
        private readonly Stack<Transform> _scanStack = new Stack<Transform>(256);
        private readonly List<Component> _componentBuffer = new List<Component>(8);
        private readonly List<Renderer> _rendererCaptureBuffer = new List<Renderer>(16);
        private readonly List<Renderer> _destroyedRendererBuffer =
            new List<Renderer>(16);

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
                _refreshRequested = false;
                RefreshSpectatorVisionObjects(_capturedSceneName);
            }

            if (_scanInProgress)
            {
                ProcessSpectatorVisionScan();
            }

            EnforceSpectatorVision();
        }

        public void Invalidate()
        {
            _refreshRequested = true;
            _scanInProgress = false;
            _scanStack.Clear();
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

            _radianceCurtains.Clear();
            _originalRendererStates.Clear();
            _hiddenBarrierRenderers.Clear();
            _darknessOverlayRenderers.Clear();
            _destroyedRendererBuffer.Clear();
            _componentBuffer.Clear();
            _rendererCaptureBuffer.Clear();
            _scanStack.Clear();
            _scanInProgress = false;
            _nextBarrierEnforcementAt = 0f;
            _capturedSceneName = string.Empty;
            _refreshRequested = true;
        }

        private void RefreshSpectatorVisionObjects(string currentSceneName)
        {
            Scene scene = UnityEngine.SceneManagement.SceneManager.GetSceneByName(currentSceneName);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                _scanInProgress = false;
                return;
            }

            _scanStack.Clear();
            var roots = _roots;
            scene.GetRootGameObjects(roots);
            _radianceCurtains.Clear();
            if (RadianceGate(currentSceneName) != null)
            {
                var cameras = GameCameras.instance;
                if (cameras != null && cameras.hudCamera != null)
                {
                    var blanker = cameras.hudCamera.transform.Find("Blanker White");
                    if (blanker != null)
                    {
                        _radianceCurtains.Add(blanker.GetComponent<Renderer>());
                        foreach (var fsm in blanker.GetComponents<PlayMakerFSM>())
                            if (fsm.FsmName == "Blanker Control" && fsm.isActiveAndEnabled) fsm.SendEvent("RESET");
                    }
                }
                foreach (var root in roots)
                {
                    if (root == null || root.name != "Boss Control") continue;
                    foreach (Transform child in root.transform)
                        if (IsRadianceCurtain(child)) _radianceCurtains.Add(child.GetComponent<Renderer>());
                }
            }
            for (int i = 0; i < roots.Count; i++)
            {
                if (roots[i] != null)
                {
                    _scanStack.Push(roots[i].transform);
                }
            }

            _roots.Clear();
            _scanInProgress = _scanStack.Count > 0;
            _nextBarrierEnforcementAt = 0f;
        }

        private void ProcessSpectatorVisionScan()
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            int processed = 0;
            while (_scanStack.Count > 0 && processed < SceneScanBudgetPerFrame)
            {
                if ((processed & 7) == 0 && processed > 0 &&
                    System.Diagnostics.Stopwatch.GetTimestamp() - start >= System.Diagnostics.Stopwatch.Frequency / 3500)
                    break;
                Transform item = _scanStack.Pop();
                if (item == null)
                {
                    continue;
                }

                processed++;
                GameObject gameObject = item.gameObject;
                string name = gameObject.name;
                gameObject.GetComponents(_componentBuffer);
                bool hiddenBarrier = HasExplicitBarrierName(name) || HasBreakableFsm(name);
                bool darknessOverlay = IsSpectatorDarknessOverlay(name) &&
                                       gameObject.GetComponentInParent<HeroController>() == null;
                if (hiddenBarrier || darknessOverlay)
                {
                    CaptureRenderers(gameObject, hiddenBarrier, darknessOverlay);
                    continue;
                }

                int childCount = item.childCount;
                for (int i = 0; i < childCount; i++)
                {
                    Transform child = item.GetChild(i);
                    if (child != null)
                    {
                        _scanStack.Push(child);
                    }
                }
            }

            if (_scanStack.Count == 0)
            {
                _componentBuffer.Clear();
                _scanInProgress = false;
                RemoveDestroyedRenderers();
            }
        }

        private void CaptureRenderers(
            GameObject gameObject,
            bool hiddenBarrier,
            bool darknessOverlay)
        {
            _rendererCaptureBuffer.Clear();
            gameObject.GetComponentsInChildren<Renderer>(true, _rendererCaptureBuffer);
            for (int i = 0; i < _rendererCaptureBuffer.Count; i++)
            {
                Renderer renderer = _rendererCaptureBuffer[i];
                if (renderer == null)
                {
                    continue;
                }

                if (!_originalRendererStates.ContainsKey(renderer))
                {
                    _originalRendererStates.Add(renderer, renderer.enabled);
                }

                if (hiddenBarrier)
                {
                    _hiddenBarrierRenderers.Add(renderer);
                }

                if (darknessOverlay)
                {
                    _darknessOverlayRenderers.Add(renderer);
                }
            }

            _rendererCaptureBuffer.Clear();
        }

        private void EnforceSpectatorVision()
        {
            EnforceRendererSet(_darknessOverlayRenderers);

            float now = Time.unscaledTime;
            if (now < _nextBarrierEnforcementAt)
            {
                return;
            }

            _nextBarrierEnforcementAt = now + BarrierEnforcementInterval;
            EnforceRendererSet(_hiddenBarrierRenderers);
        }

        private void EnforceRendererSet(HashSet<Renderer> renderers)
        {
            if (renderers.Count == 0)
            {
                return;
            }

            _destroyedRendererBuffer.Clear();
            foreach (Renderer renderer in renderers)
            {
                if (renderer == null)
                {
                    _destroyedRendererBuffer.Add(renderer);
                }
                else if (renderer.enabled)
                {
                    renderer.enabled = false;
                }
            }

            for (int i = 0; i < _destroyedRendererBuffer.Count; i++)
            {
                Renderer renderer = _destroyedRendererBuffer[i];
                renderers.Remove(renderer);
                _originalRendererStates.Remove(renderer);
                _hiddenBarrierRenderers.Remove(renderer);
                _darknessOverlayRenderers.Remove(renderer);
            }

            _destroyedRendererBuffer.Clear();
        }

        private void RemoveDestroyedRenderers()
        {
            _destroyedRendererBuffer.Clear();
            foreach (KeyValuePair<Renderer, bool> pair in _originalRendererStates)
            {
                if (pair.Key == null)
                {
                    _destroyedRendererBuffer.Add(pair.Key);
                }
            }

            for (int i = 0; i < _destroyedRendererBuffer.Count; i++)
            {
                Renderer renderer = _destroyedRendererBuffer[i];
                _originalRendererStates.Remove(renderer);
                _hiddenBarrierRenderers.Remove(renderer);
                _darknessOverlayRenderers.Remove(renderer);
            }

            _destroyedRendererBuffer.Clear();
        }

        private static bool HasExplicitBarrierName(string objectName)
        {
            if (string.IsNullOrWhiteSpace(objectName))
            {
                return false;
            }

            if (!HasBarrierStructureName(objectName))
            {
                return false;
            }

            return ContainsNormalized(objectName, "breakable") ||
                   ContainsNormalized(objectName, "secret") ||
                   ContainsNormalized(objectName, "hidden") ||
                   ContainsNormalized(objectName, "unopened") ||
                   ContainsNormalized(objectName, "blocked_passage") ||
                   ContainsNormalized(objectName, "blocked_door") ||
                   ContainsNormalized(objectName, "sealed_passage") ||
                   ContainsNormalized(objectName, "sealed_door");
        }

        private bool HasBreakableFsm(string objectName)
        {
            for (int i = 0; i < _componentBuffer.Count; i++)
            {
                Component component = _componentBuffer[i];
                if (!(component is PlayMakerFSM fsm) || fsm == null) continue;
                string fsmName = fsm.FsmName;
                if (string.IsNullOrWhiteSpace(fsmName))
                {
                    continue;
                }

                if (EqualsNormalized(fsmName, "breakable_wall_v2") ||
                    EqualsNormalized(fsmName, "break_floor") ||
                    EqualsNormalized(fsmName, "breakable_floor") ||
                    EqualsNormalized(fsmName, "breakable_ceiling") ||
                    EqualsNormalized(fsmName, "breakable_door") ||
                    EqualsNormalized(fsmName, "breakable_wall") ||
                    ContainsNormalized(fsmName, "breakable_wall") ||
                    ContainsNormalized(fsmName, "breakable_floor") ||
                    ContainsNormalized(fsmName, "breakable_passage"))
                {
                    return true;
                }

                if (EqualsNormalized(fsmName, "fsm") &&
                    HasBarrierStructureName(objectName))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasBarrierStructureName(string objectName)
        {
            return ContainsNormalized(objectName, "wall") ||
                   ContainsNormalized(objectName, "passage") ||
                   ContainsNormalized(objectName, "floor") ||
                   ContainsNormalized(objectName, "ceiling") ||
                   ContainsNormalized(objectName, "door") ||
                   ContainsNormalized(objectName, "barrier") ||
                   ContainsNormalized(objectName, "blocker");
        }

        private bool IsSpectatorDarknessOverlay(string objectName)
        {
            if (EqualsNormalized(objectName, "vignette") ||
                ContainsNormalized(objectName, "vignette_mask") ||
                ContainsNormalized(objectName, "darkness_mask") ||
                ContainsNormalized(objectName, "darkness_overlay") ||
                ContainsNormalized(objectName, "dark_room_mask") ||
                ContainsNormalized(objectName, "darkroom_mask") ||
                ContainsNormalized(objectName, "black_mask") ||
                ContainsNormalized(objectName, "black_overlay") ||
                ContainsNormalized(objectName, "lantern_vignette") ||
                ContainsNormalized(objectName, "camera_darkness"))
            {
                return true;
            }

            for (int i = 0; i < _componentBuffer.Count; i++)
            {
                Component component = _componentBuffer[i];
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

        private static bool EqualsNormalized(string value, string expected)
        {
            if (value == null || expected == null)
            {
                return value == expected;
            }

            int valueIndex = 0;
            int valueEnd = value.Length;
            while (valueIndex < valueEnd && char.IsWhiteSpace(value[valueIndex]))
            {
                valueIndex++;
            }

            while (valueEnd > valueIndex && char.IsWhiteSpace(value[valueEnd - 1]))
            {
                valueEnd--;
            }

            if (valueEnd - valueIndex != expected.Length)
            {
                return false;
            }

            for (int i = 0; i < expected.Length; i++)
            {
                char character = value[valueIndex + i];
                if (character == ' ' || character == '-')
                {
                    character = '_';
                }

                if (char.ToLowerInvariant(character) != expected[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool ContainsNormalized(string value, string expected)
        {
            if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(expected) ||
                expected.Length > value.Length)
            {
                return false;
            }

            int lastStart = value.Length - expected.Length;
            for (int start = 0; start <= lastStart; start++)
            {
                bool matches = true;
                for (int i = 0; i < expected.Length; i++)
                {
                    char character = value[start + i];
                    if (character == ' ' || character == '-')
                    {
                        character = '_';
                    }

                    if (char.ToLowerInvariant(character) != expected[i])
                    {
                        matches = false;
                        break;
                    }
                }

                if (matches)
                {
                    return true;
                }
            }

            return false;
        }

    }
}
