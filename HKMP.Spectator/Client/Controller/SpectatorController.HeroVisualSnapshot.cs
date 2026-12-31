using System;
using System.Collections.Generic;
using GlobalEnums;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private Camera _renderingCamera;
        private readonly List<Renderer> _hiddenForCamera = new(32);

        private void HideHeroForCamera(Camera camera)
        {
            if (_renderingCamera != null) return;
            _renderingCamera = camera;
            if (_localHeroSnapshot?.Hero != null && ShouldSuppressLocalHeroVisuals())
                _localHeroSnapshot.HideRenderers(camera.cullingMask, _hiddenForCamera);
            _visionOverride.HideRadianceCurtains(camera.cullingMask, _hiddenForCamera);
        }

        private void RestoreHeroAfterCamera(Camera camera)
        {
            if (_renderingCamera != camera) return;
            foreach (var renderer in _hiddenForCamera)
            {
                if (renderer != null) renderer.forceRenderingOff = false;
            }
            _hiddenForCamera.Clear();
            _renderingCamera = null;
        }

        private sealed class HeroVisualSnapshot
        {
            public readonly HeroController Hero;

            private readonly List<Renderer> _activeRenderers = new(32);
            private int _renderFrame = -1;
            private readonly List<Collider2D> _colliders = new List<Collider2D>();
            private readonly List<Collider2D> _colliderScanBuffer = new List<Collider2D>(8);
            private readonly List<bool> _colliderStates = new List<bool>();
            private readonly HashSet<Collider2D> _knownColliders = new HashSet<Collider2D>();
            private readonly List<GameObject> _nameplateObjects = new List<GameObject>();
            private readonly List<Transform> _transformScanBuffer = new List<Transform>(32);
            private readonly List<bool> _nameplateActiveStates = new List<bool>();
            private readonly HashSet<GameObject> _knownNameplateObjects = new HashSet<GameObject>();
            private float _nextComponentRefreshAt;
            private readonly Rigidbody2D _rigidbody;
            public Rigidbody2D Body => _rigidbody;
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

                RefreshSnapshotComponents(true);
            }

            private void RefreshSnapshotComponents(bool force = false)
            {
                if (Hero == null || (!force && Time.unscaledTime < _nextComponentRefreshAt))
                {
                    return;
                }

                _nextComponentRefreshAt = Time.unscaledTime + 0.5f;
                Transform heroRoot = Hero.transform;
                _colliderScanBuffer.Clear();
                Hero.GetComponentsInChildren<Collider2D>(true, _colliderScanBuffer);
                for (int i = 0; i < _colliderScanBuffer.Count; i++)
                {
                    Collider2D collider = _colliderScanBuffer[i];
                    if (collider != null &&
                        !_knownColliders.Contains(collider) && ShouldSnapshotComponent(collider, heroRoot) &&
                        _knownColliders.Add(collider))
                    {
                        _colliders.Add(collider);
                        _colliderStates.Add(collider.enabled);
                    }
                }

                _colliderScanBuffer.Clear();
                _transformScanBuffer.Clear();
                Hero.GetComponentsInChildren<Transform>(true, _transformScanBuffer);
                for (int i = 0; i < _transformScanBuffer.Count; i++)
                {
                    Transform current = _transformScanBuffer[i];
                    if (current == null || current == heroRoot)
                    {
                        continue;
                    }

                    GameObject currentObject = current.gameObject;
                    if (PlayerVisuals.IsNameplate(current.name) &&
                        _knownNameplateObjects.Add(currentObject))
                    {
                        _nameplateObjects.Add(currentObject);
                        _nameplateActiveStates.Add(currentObject.activeSelf);
                    }
                }

                _transformScanBuffer.Clear();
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

            public void HideRenderers(int layers, List<Renderer> hidden)
            {
                if (_renderFrame != Time.frameCount)
                {
                    _renderFrame = Time.frameCount;
                    Hero.GetComponentsInChildren(false, _activeRenderers);
                }

                foreach (var renderer in _activeRenderers)
                {
                    if (renderer == null || !renderer.enabled || renderer.forceRenderingOff ||
                        (layers & (1 << renderer.gameObject.layer)) == 0) continue;
                    renderer.forceRenderingOff = true;
                    hidden.Add(renderer);
                }
            }

            public void Suppress(
                bool disableColliders,
                bool suppressVisuals = true)
            {
                RefreshSnapshotComponents();
                if (_rigidbody != null)
                {
                    if (_rigidbody.velocity != Vector2.zero)
                    {
                        _rigidbody.velocity = Vector2.zero;
                    }

                    if (_rigidbody.angularVelocity != 0f)
                    {
                        _rigidbody.angularVelocity = 0f;
                    }

                    if (disableColliders &&
                        _rigidbody.constraints != RigidbodyConstraints2D.FreezeAll)
                    {
                        _rigidbody.constraints = RigidbodyConstraints2D.FreezeAll;
                    }
                }

                if (suppressVisuals)
                {
                    for (int i = 0; i < _nameplateObjects.Count; i++)
                    {
                        GameObject nameplate = _nameplateObjects[i];
                        if (nameplate != null && nameplate.activeSelf)
                        {
                            _nameplateActiveStates[i] = true;
                            nameplate.SetActive(false);
                        }
                    }
                }

                for (int i = 0; i < _colliders.Count; i++)
                {
                    Collider2D collider = _colliders[i];
                    if (collider != null)
                    {
                        bool wasEnabled = collider.enabled;
                        if (wasEnabled)
                        {
                            _colliderStates[i] = true;
                        }

                        bool enabled = !disableColliders && _colliderStates[i];
                        if (wasEnabled != enabled)
                        {
                            collider.enabled = enabled;
                        }
                    }
                }

            }

            private void RestoreNameplates()
            {
                for (int i = 0; i < _nameplateObjects.Count; i++)
                {
                    GameObject nameplate = _nameplateObjects[i];
                    if (nameplate == null)
                    {
                        continue;
                    }

                    nameplate.SetActive(_nameplateActiveStates[i]);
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

                RefreshSnapshotComponents(true);
                if (_rigidbody != null)
                {
                    _rigidbody.velocity = Vector2.zero;
                    _rigidbody.angularVelocity = 0f;
                    _rigidbody.constraints = disableColliders
                        ? RigidbodyConstraints2D.FreezeAll
                        : _rigidbodyConstraints;
                }

                for (int i = 0; i < _colliders.Count; i++)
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
                RestoreNameplates();
                for (int i = 0; i < _colliders.Count; i++)
                {
                    if (_colliders[i] != null)
                    {
                        _colliders[i].enabled = _colliderStates[i];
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
