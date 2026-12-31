using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using MagicButton = MagicUI.Elements.Button;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private void EnsureSpectatorEventSystem()
        {
            EventSystem current = EventSystem.current;
            if (current == null && _spectatorEventSystem != null)
            {
                current = _spectatorEventSystem;
                if (!current.gameObject.activeSelf)
                {
                    current.gameObject.SetActive(true);
                }
                if (!current.enabled)
                {
                    current.enabled = true;
                }
            }

            if (current == null)
            {
                current = UnityEngine.Object.FindObjectOfType<EventSystem>();
            }

            if (current != null)
            {
                if (_spectatorEventSystem != current)
                {
                    if (_spectatorEventSystem != null || _spectatorInputModule != null)
                    {
                        DestroySpectatorEventSystem();
                    }

                    _spectatorEventSystem = current;
                    _ownsSpectatorEventSystem = false;
                }

                EnsureSpectatorInputModule(current);
                return;
            }

            GameObject eventSystemObject = new GameObject("HKMP.Spectator.EventSystem");
            UnityEngine.Object.DontDestroyOnLoad(eventSystemObject);
            _spectatorEventSystem = eventSystemObject.AddComponent<EventSystem>();
            _spectatorInputModule = eventSystemObject.AddComponent<StandaloneInputModule>();
            _spectatorInputModule.forceModuleActive = true;
            _ownsSpectatorEventSystem = true;
        }

        private void EnsureSpectatorInputModule(EventSystem eventSystem)
        {
            if (eventSystem == null)
            {
                return;
            }

            var inputModules = _inputModules;
            eventSystem.GetComponents(inputModules);
            for (int i = 0; i < inputModules.Count; i++)
            {
                BaseInputModule inputModule = inputModules[i];
                if (inputModule != null && inputModule.isActiveAndEnabled)
                {
                    if (_spectatorInputModule != null && _spectatorInputModule != inputModule)
                    {
                        UnityEngine.Object.Destroy(_spectatorInputModule);
                        _spectatorInputModule = null;
                    }
                    return;
                }
            }

            for (int i = 0; i < inputModules.Count; i++)
            {
                BaseInputModule inputModule = inputModules[i];
                if (inputModule != null)
                {
                    if (_spectatorInputModule != null && _spectatorInputModule != inputModule)
                    {
                        UnityEngine.Object.Destroy(_spectatorInputModule);
                        _spectatorInputModule = null;
                    }
                    inputModule.enabled = true;
                    return;
                }
            }

            _spectatorInputModule = eventSystem.gameObject.AddComponent<StandaloneInputModule>();
            _spectatorInputModule.forceModuleActive = true;
        }

        private void ConfigureSpectatorCanvasRaycasts()
        {
            if (_spectatorLayout == null || _spectatorLayout.Canvas == null)
            {
                return;
            }

            Canvas canvas = _spectatorLayout.Canvas.GetComponent<Canvas>();
            if (canvas != null)
            {
                GraphicRaycaster raycaster = canvas.GetComponent<GraphicRaycaster>();
                if (raycaster == null)
                {
                    raycaster = canvas.gameObject.AddComponent<GraphicRaycaster>();
                }

                raycaster.enabled = true;
                raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;
            }

            Graphic[] graphics = _spectatorLayout.Canvas.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                Graphic graphic = graphics[i];
                if (graphic == null)
                {
                    continue;
                }

                graphic.raycastTarget = graphic.GetComponent<Selectable>() != null;
            }
        }

        private static void ConfigureButtonRaycasts(MagicButton button)
        {
            if (button == null || button.GameObject == null)
            {
                return;
            }

            Graphic[] graphics = button.GameObject.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                Graphic graphic = graphics[i];
                if (graphic == null)
                {
                    continue;
                }

                graphic.raycastTarget = graphic.GetComponent<Selectable>() != null;
            }
        }

        private void DestroySpectatorEventSystem()
        {
            if (_ownsSpectatorEventSystem && _spectatorEventSystem != null)
            {
                UnityEngine.Object.Destroy(_spectatorEventSystem.gameObject);
            }
            else if (_spectatorInputModule != null)
            {
                UnityEngine.Object.Destroy(_spectatorInputModule);
            }

            _spectatorEventSystem = null;
            _spectatorInputModule = null;
            _ownsSpectatorEventSystem = false;
        }
    }
}
