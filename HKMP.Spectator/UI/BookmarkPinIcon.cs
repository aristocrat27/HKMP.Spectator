using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal static class BookmarkPinIcon
    {
        internal static Sprite Create()
        {
            const int size = 128;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "HKMP.Spectator.CameraBookmarkPin",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };

            Color outline = new Color32(12, 14, 20, 255);
            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float height = y + 0.5f - 8f;
                float dy = height - 74f;
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - 64f;
                    float radius = Mathf.Sqrt(dx * dx + dy * dy);
                    float edge = height < 49f
                        ? Mathf.Abs(dx) * 0.814f - height * 0.581f
                        : radius - 43f;
                    float fill = Mathf.Clamp01(-edge - 8f) * Mathf.Clamp01(radius - 13f);
                    Color color = Color.Lerp(outline, Color.white, fill);
                    color.a = Mathf.Clamp01(0.5f - edge);
                    pixels[y * size + x] = color;
                }
            }

            texture.SetPixels(pixels);
            texture.Apply(true, true);
            return Sprite.Create(
                texture,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.0625f),
                100f, 0, SpriteMeshType.FullRect);
        }
    }
}
