using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal static class SpectatorAssets
    {
        public static Texture2D Binoculars { get; private set; }

        public static Texture2D CursorArrow { get; private set; }

        public static void Initialize()
        {
            if (Binoculars == null)
            {
                Binoculars = LoadEmbeddedTexture(
                    "HKMP.Spectator.Resources.binoculars.png") ??
                    CreateBinocularsIcon();
            }

            if (CursorArrow == null)
            {
                CursorArrow = LoadEmbeddedTexture(
                    "HKMP.Spectator.Resources.arrow_cursor.png") ??
                    CreateFallbackArrow();
            }
        }

        private static Texture2D LoadEmbeddedTexture(string resourceName)
        {
            try
            {
                using (Stream stream =
                       Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                    {
                        return null;
                    }

                    byte[] bytes = new byte[stream.Length];
                    int offset = 0;

                    while (offset < bytes.Length)
                    {
                        int read = stream.Read(
                            bytes,
                            offset,
                            bytes.Length - offset);

                        if (read <= 0)
                        {
                            return null;
                        }

                        offset += read;
                    }

                    Texture2D texture =
                        new Texture2D(2, 2, TextureFormat.RGBA32, false);

                    if (!texture.LoadImage(bytes))
                    {
                        UnityEngine.Object.Destroy(texture);
                        return null;
                    }

                    texture.name = "HKMP.Spectator.CursorArrow";
                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.filterMode = FilterMode.Bilinear;
                    return texture;
                }
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not load cursor texture: " +
                    ex.Message);
                return null;
            }
        }

        private static Texture2D CreateBinocularsIcon()
        {
            const int width = 128;
            const int height = 96;

            Color clear = new Color(0f, 0f, 0f, 0f);
            Color outline = new Color(0.015f, 0.09f, 0.14f, 1f);
            Color ivory = new Color(0.98f, 0.97f, 0.88f, 1f);
            Color lens = new Color(0.07f, 0.34f, 0.42f, 1f);
            Color lensLight = new Color(0.25f, 0.62f, 0.67f, 1f);

            Texture2D texture =
                new Texture2D(width, height, TextureFormat.RGBA32, false);

            Color[] pixels = new Color[width * height];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = clear;
            }

            texture.SetPixels(pixels);

            DrawCircle(texture, 43, 43, 28, outline);
            DrawCircle(texture, 85, 43, 28, outline);
            DrawCircle(texture, 43, 43, 23, ivory);
            DrawCircle(texture, 85, 43, 23, ivory);
            DrawCircle(texture, 43, 43, 18, lens);
            DrawCircle(texture, 85, 43, 18, lens);
            DrawCircle(texture, 38, 49, 7, lensLight);
            DrawCircle(texture, 80, 49, 7, lensLight);

            DrawRectangle(texture, 48, 47, 80, 62, outline);
            DrawRectangle(texture, 53, 50, 75, 59, ivory);
            DrawRectangle(texture, 58, 51, 70, 56, lens);
            DrawRectangle(texture, 26, 63, 55, 71, outline);
            DrawRectangle(texture, 73, 63, 102, 71, outline);
            DrawRectangle(texture, 31, 65, 51, 68, ivory);
            DrawRectangle(texture, 77, 65, 97, 68, ivory);

            texture.Apply(false, false);
            texture.name = "HKMP.Spectator.Binoculars";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            return texture;
        }

        private static void DrawCircle(
            Texture2D texture,
            int centerX,
            int centerY,
            int radius,
            Color color)
        {
            int radiusSquared = radius * radius;

            for (int y = -radius; y <= radius; y++)
            {
                for (int x = -radius; x <= radius; x++)
                {
                    if (x * x + y * y <= radiusSquared)
                    {
                        int px = centerX + x;
                        int py = centerY + y;

                        if (px >= 0 && px < texture.width &&
                            py >= 0 && py < texture.height)
                        {
                            texture.SetPixel(px, py, color);
                        }
                    }
                }
            }
        }

        private static void DrawRectangle(
            Texture2D texture,
            int left,
            int bottom,
            int right,
            int top,
            Color color)
        {
            int x1 = Mathf.Clamp(left, 0, texture.width - 1);
            int x2 = Mathf.Clamp(right, 0, texture.width - 1);
            int y1 = Mathf.Clamp(bottom, 0, texture.height - 1);
            int y2 = Mathf.Clamp(top, 0, texture.height - 1);

            for (int y = y1; y <= y2; y++)
            {
                for (int x = x1; x <= x2; x++)
                {
                    texture.SetPixel(x, y, color);
                }
            }
        }

        private static Texture2D CreateFallbackArrow()
        {
            Texture2D texture =
                new Texture2D(32, 32, TextureFormat.RGBA32, false);

            Color clear = new Color(0f, 0f, 0f, 0f);
            Color fill = new Color(0.98f, 0.97f, 0.88f, 1f);
            Color border = new Color(0.015f, 0.09f, 0.14f, 1f);
            Color[] pixels = new Color[32 * 32];

            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = clear;
            }

            texture.SetPixels(pixels);

            for (int y = 3; y < 29; y++)
            {
                int maxX = y < 17 ? 10 : 10 + (y - 17) / 2;
                for (int x = 3; x <= maxX && x < 29; x++)
                {
                    texture.SetPixel(x, y, border);
                }
            }

            for (int y = 5; y < 26; y++)
            {
                int maxX = y < 16 ? 7 : 7 + (y - 16) / 2;
                for (int x = 5; x <= maxX && x < 27; x++)
                {
                    texture.SetPixel(x, y, fill);
                }
            }

            texture.Apply(false, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            return texture;
        }
    }
}
