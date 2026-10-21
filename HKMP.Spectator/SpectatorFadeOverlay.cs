using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace HKMP.Spectator.Client
{
    internal static class SpectatorFadeOverlay
    {
        private const int SortingOrder = 32767;
        private static GameObject _root;
        private static Image _image;

        public static void Initialize()
        {
            EnsureCreated();
        }

        public static void SetAlpha(float alpha)
        {
            EnsureCreated();
            if (_root == null || _image == null)
            {
                return;
            }

            float value = Mathf.Clamp01(alpha);
            Color color = _image.color;
            color.r = 0f;
            color.g = 0f;
            color.b = 0f;
            color.a = value;
            _image.color = color;
            _root.SetActive(value > 0.001f);
        }

        private static void EnsureCreated()
        {
            if (_root != null && _image != null)
            {
                return;
            }

            GameObject root = new GameObject("[HKMP.Spectator] Screen Fade");
            Object.DontDestroyOnLoad(root);

            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting = true;
            canvas.sortingOrder = SortingOrder;
            canvas.pixelPerfect = false;

            GameObject overlay = new GameObject(
                "Black Overlay",
                typeof(RectTransform),
                typeof(Image));
            overlay.transform.SetParent(root.transform, false);

            RectTransform rect = overlay.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            Image image = overlay.GetComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0f);
            image.raycastTarget = false;
            image.maskable = false;

            _root = root;
            _image = image;
            _root.SetActive(false);
        }
    }
}
