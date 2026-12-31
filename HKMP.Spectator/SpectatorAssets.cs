using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal static class SpectatorAssets
    {
        public static Texture2D Binoculars { get; private set; }

        public static Texture2D ArrowCursor { get; private set; }

        public static Texture2D SoulIcon { get; private set; }

        public static void Dispose()
        {
            UnityEngine.Object.Destroy(Binoculars);
            UnityEngine.Object.Destroy(ArrowCursor);
            UnityEngine.Object.Destroy(SoulIcon);
            Binoculars = ArrowCursor = SoulIcon = null;
        }

        public static void Initialize()
        {
            if (Binoculars == null)
            {
                Binoculars = LoadEmbeddedTexture(
                    "HKMP.Spectator.Resources.binoculars.png") ??
                    CreateBinocularsIcon();
            }

            if (ArrowCursor == null)
            {
                ArrowCursor = LoadEmbeddedTexture(
                    "HKMP.Spectator.Resources.arrow_cursor.png");
            }

            if (SoulIcon == null)
            {
                SoulIcon = CreateSoulIcon();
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
                        new Texture2D(2, 2, TextureFormat.RGBA32, true);

                    if (!texture.LoadImage(bytes))
                    {
                        UnityEngine.Object.Destroy(texture);
                        return null;
                    }

                    texture.name = resourceName;
                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.filterMode = FilterMode.Trilinear;
                    return texture;
                }
            }
            catch (Exception ex)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not load embedded texture '" +
                    resourceName + "': " + ex.Message);
                return null;
            }
        }

        private static Texture2D CreateBinocularsIcon()
        {
            const int width = 128;
            const int height = 96;

            Color outline = new Color(0.015f, 0.09f, 0.14f, 1f);
            Color ivory = new Color(0.98f, 0.97f, 0.88f, 1f);
            Color lens = new Color(0.07f, 0.34f, 0.42f, 1f);
            Color lensLight = new Color(0.25f, 0.62f, 0.67f, 1f);

            Texture2D texture =
                new Texture2D(width, height, TextureFormat.RGBA32, true);

            texture.SetPixels(new Color[width * height]);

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

            texture.Apply(true, false);
            texture.name = "HKMP.Spectator.Binoculars";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Trilinear;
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

        private static Texture2D CreateSoulIcon()
        {
            const int size = 64;
            Color outline = new Color(0.015f, 0.09f, 0.17f, 1f);
            Color rim = new Color(0.09f, 0.48f, 0.68f, 1f);
            Color core = new Color(0.57f, 0.86f, 0.95f, 1f);
            Color glint = new Color(0.94f, 1f, 1f, 1f);
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            texture.SetPixels(new Color[size * size]);
            DrawCircle(texture, 32, 32, 28, outline);
            DrawCircle(texture, 32, 32, 24, rim);
            DrawCircle(texture, 32, 32, 18, core);
            DrawEllipse(texture, 25, 41, 5, 8, glint);
            DrawCircle(texture, 40, 23, 3, glint);
            texture.Apply(true, true);
            texture.name = "HKMP.Spectator.SoulIcon";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Trilinear;
            return texture;
        }

        private static void DrawEllipse(
            Texture2D texture,
            int centerX,
            int centerY,
            int radiusX,
            int radiusY,
            Color color)
        {
            int minimumX = Mathf.Max(0, centerX - radiusX);
            int maximumX = Mathf.Min(texture.width - 1, centerX + radiusX);
            int minimumY = Mathf.Max(0, centerY - radiusY);
            int maximumY = Mathf.Min(texture.height - 1, centerY + radiusY);
            float rx = Mathf.Max(1f, radiusX);
            float ry = Mathf.Max(1f, radiusY);
            for (int y = minimumY; y <= maximumY; y++)
            {
                for (int x = minimumX; x <= maximumX; x++)
                {
                    float dx = (x - centerX) / rx;
                    float dy = (y - centerY) / ry;
                    if (dx * dx + dy * dy <= 1f)
                    {
                        texture.SetPixel(x, y, color);
                    }
                }
            }
        }
    }
}
