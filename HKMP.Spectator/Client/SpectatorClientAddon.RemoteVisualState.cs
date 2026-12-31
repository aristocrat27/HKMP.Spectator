using System;
using System.Collections.Generic;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorClientAddon
    {
        private sealed class RemoteVisualState
        {
            private const float ComponentRefreshInterval = 0.5f;

            public readonly GameObject Container;

            private readonly List<Renderer> _renderers = new List<Renderer>();
            private readonly List<Renderer> _rendererScanBuffer = new List<Renderer>(16);
            private readonly List<bool> _rendererStates = new List<bool>();
            private readonly HashSet<Renderer> _knownRenderers = new HashSet<Renderer>();
            private readonly List<Collider2D> _colliders = new List<Collider2D>();
            private readonly List<Collider2D> _colliderScanBuffer = new List<Collider2D>(8);
            private readonly List<bool> _colliderStates = new List<bool>();
            private readonly HashSet<Collider2D> _knownColliders = new HashSet<Collider2D>();
            private readonly List<Transform> _transformScanBuffer = new List<Transform>(32);
            private readonly List<GameObject> _nameplateObjects = new List<GameObject>();
            private readonly List<bool> _nameplateActiveStates = new List<bool>();
            private readonly HashSet<GameObject> _knownNameplateObjects =
                new HashSet<GameObject>();
            private readonly HashSet<Transform> _inspected = new();
            private float _nextComponentRefreshAt;

            public RemoteVisualState(GameObject container)
            {
                Container = container;
                RefreshSnapshotComponents(true);
            }

            private void RefreshSnapshotComponents(bool force = false)
            {
                if (Container == null ||
                    (!force && Time.unscaledTime < _nextComponentRefreshAt))
                {
                    return;
                }

                _nextComponentRefreshAt = Time.unscaledTime + ComponentRefreshInterval;

                _rendererScanBuffer.Clear();
                Container.GetComponentsInChildren<Renderer>(true, _rendererScanBuffer);
                for (int i = 0; i < _rendererScanBuffer.Count; i++)
                {
                    Renderer renderer = _rendererScanBuffer[i];
                    if (renderer != null && _knownRenderers.Add(renderer))
                    {
                        _renderers.Add(renderer);
                        _rendererStates.Add(renderer.enabled);
                    }
                }

                _colliderScanBuffer.Clear();
                Container.GetComponentsInChildren<Collider2D>(true, _colliderScanBuffer);
                for (int i = 0; i < _colliderScanBuffer.Count; i++)
                {
                    Collider2D collider = _colliderScanBuffer[i];
                    if (collider != null && _knownColliders.Add(collider))
                    {
                        _colliders.Add(collider);
                        _colliderStates.Add(collider.enabled);
                    }
                }

                _transformScanBuffer.Clear();
                Container.GetComponentsInChildren<Transform>(true, _transformScanBuffer);
                for (int i = 0; i < _transformScanBuffer.Count; i++)
                {
                    Transform current = _transformScanBuffer[i];
                    if (current == null || !_inspected.Add(current) || !PlayerVisuals.IsNameplate(current.name))
                    {
                        continue;
                    }

                    GameObject nameplate = current.gameObject;
                    if (_knownNameplateObjects.Add(nameplate))
                    {
                        _nameplateObjects.Add(nameplate);
                        _nameplateActiveStates.Add(nameplate.activeSelf);
                    }
                }

                _transformScanBuffer.Clear();
            }

            public void Suppress()
            {
                RefreshSnapshotComponents();

                for (int i = 0; i < _renderers.Count; i++)
                {
                    Renderer renderer = _renderers[i];
                    if (renderer != null && renderer.enabled)
                    {
                        _rendererStates[i] = true;
                        renderer.enabled = false;
                    }
                }

                for (int i = 0; i < _colliders.Count; i++)
                {
                    Collider2D collider = _colliders[i];
                    if (collider != null && collider.enabled)
                    {
                        _colliderStates[i] = true;
                        collider.enabled = false;
                    }
                }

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

            public void Restore()
            {
                RefreshSnapshotComponents(true);

                for (int i = 0; i < _renderers.Count; i++)
                {
                    Renderer renderer = _renderers[i];
                    if (renderer != null && renderer.enabled != _rendererStates[i])
                    {
                        renderer.enabled = _rendererStates[i];
                    }
                }

                for (int i = 0; i < _colliders.Count; i++)
                {
                    Collider2D collider = _colliders[i];
                    if (collider != null && collider.enabled != _colliderStates[i])
                    {
                        collider.enabled = _colliderStates[i];
                    }
                }

                for (int i = 0; i < _nameplateObjects.Count; i++)
                {
                    GameObject nameplate = _nameplateObjects[i];
                    if (nameplate != null &&
                        nameplate.activeSelf != _nameplateActiveStates[i])
                    {
                        nameplate.SetActive(_nameplateActiveStates[i]);
                    }
                }
            }
        }
    }
}
