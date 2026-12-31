using System;
using MagicUI.Core;
using MagicUI.Elements;
using UnityEngine;
using UnityEngine.UI;
using MagicPanel = MagicUI.Elements.Panel;
using MagicButton = MagicUI.Elements.Button;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private static readonly Color HudText = new Color32(250, 250, 252, 255);
        private static readonly Color HudSecondary = new Color32(205, 210, 222, 255);
        private static readonly Color HudAccent = new Color32(218, 231, 250, 255);
        private static readonly Color FollowAccent = new Color32(255, 218, 162, 255);
        private static readonly Color EmptyMask = new Color32(99, 104, 118, 255);
        private static readonly Color ButtonFill = new Color32(185, 193, 208, 255);
        private static readonly Color ButtonHover = new Color32(255, 226, 182, 255);

        private MagicPanel CreatePanel(
            string name,
            HorizontalAlignment horizontal,
            VerticalAlignment vertical,
            Padding offset,
            Padding borders)
        {
            return new MagicPanel(_spectatorLayout, _panelSprite, name)
            {
                HorizontalAlignment = horizontal,
                VerticalAlignment = vertical,
                Padding = offset,
                Borders = borders,
                MinWidth = 36f,
                MinHeight = 32f
            };
        }

        private TextObject CreateText(string text, int fontSize, Font font, Color color, string name)
        {
            return new TextObject(_spectatorLayout, name)
            {
                Text = text ?? string.Empty,
                Font = font,
                FontSize = fontSize,
                ContentColor = color,
                MaxHeight = 40f,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private MagicButton CreateUiButton(string text, string name, Action clicked)
        {
            MagicButton button = new MagicButton(_spectatorLayout, name)
            {
                Content = text,
                Font = MagicUI.Core.UI.TrajanBold,
                FontSize = 15,
                Margin = 8f,
                MinWidth = 42f,
                MinHeight = 40f,
                ContentColor = Color.white,
                BorderColor = ButtonFill
            };

            var surface = button.GameObject.GetComponent<UnityEngine.UI.Image>();
            surface.overrideSprite = _buttonSprite;
            surface.type = UnityEngine.UI.Image.Type.Sliced;
            ConfigureButtonRaycasts(button);
            button.Click += delegate { clicked?.Invoke(); };
            button.OnHover += delegate { button.BorderColor = ButtonHover; };
            button.OnUnhover += delegate { button.BorderColor = ButtonFill; };

            Selectable selectable = button.GetSelectable();
            if (selectable != null)
            {
                ColorBlock colors = selectable.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = Color.white;
                colors.pressedColor = new Color32(188, 226, 248, 255);
                colors.disabledColor = new Color32(174, 188, 202, 255);
                colors.fadeDuration = 0.08f;
                selectable.colors = colors;
            }

            return button;
        }

        private MagicButton CreateIconUiButton(
            Sprite sprite,
            string fallbackText,
            string name,
            Action clicked,
            bool flipHorizontal = false)
        {
            MagicButton button = CreateUiButton(
                sprite == null ? fallbackText : string.Empty,
                name,
                clicked);
            button.Margin = 4f;
            button.MinWidth = 40f;
            button.MinHeight = 40f;

            if (sprite == null || button.GameObject == null)
            {
                return button;
            }

            UnityEngine.UI.Text[] labels = button.GameObject.GetComponentsInChildren<UnityEngine.UI.Text>(true);
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i].enabled = false;
            }

            GameObject iconObject = new GameObject(
                name + " Icon",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(UnityEngine.UI.Image));
            iconObject.transform.SetParent(button.GameObject.transform, false);
            RectTransform iconRect = iconObject.GetComponent<RectTransform>();
            iconRect.anchorMin = new Vector2(0.5f, 0.5f);
            iconRect.anchorMax = new Vector2(0.5f, 0.5f);
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.sizeDelta = new Vector2(27f, 27f);
            iconRect.anchoredPosition = Vector2.zero;
            iconRect.localScale = new Vector3(flipHorizontal ? -1f : 1f, 1f, 1f);

            UnityEngine.UI.Image iconImage = iconObject.GetComponent<UnityEngine.UI.Image>();
            iconImage.sprite = sprite;
            iconImage.preserveAspect = true;
            iconImage.raycastTarget = false;
            return button;
        }

        private Sprite CreateSprite(Texture2D texture)
        {
            if (texture == null)
            {
                return null;
            }

            return Sprite.Create(texture,
                new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite CreateSurface(string name, Color fill, Color edge)
        {
            const int size = 32;
            const float radius = 8f;
            const float slice = radius + 2f;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "HKMP.Spectator." + name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Abs(x + 0.5f - size / 2f) - (size / 2f - radius);
                    float dy = Mathf.Abs(y + 0.5f - size / 2f) - (size / 2f - radius);
                    float distance = Mathf.Sqrt(Mathf.Max(dx, 0f) * Mathf.Max(dx, 0f) +
                                                Mathf.Max(dy, 0f) * Mathf.Max(dy, 0f)) - radius;
                    Color pixel = Color.Lerp(fill, edge, distance + 1.5f);
                    pixel.a *= Mathf.Clamp01(0.5f - distance);
                    texture.SetPixel(x, y, pixel);
                }
            }

            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(slice, slice, slice, slice));
        }
    }
}
