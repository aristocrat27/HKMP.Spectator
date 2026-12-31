using System;
using System.Collections.Generic;
using Modding.Converters;
using Newtonsoft.Json;

namespace HKMP.Spectator.Settings
{
    [Serializable]
    public sealed class SpectatorGlobalSettings
    {
        [JsonConverter(typeof(PlayerActionSetConverter))]
        public SpectatorKeybinds KeyBinds = new SpectatorKeybinds();

        public bool AllowTargetHud = true;
        public bool LockSpectatorExit;
        public bool ShowSpellCasts;
        public int CameraSpeedPreset = 2;
        public int CameraAccelerationPreset = 2;
        public int CameraSmoothingPreset = 1;
        internal const int PerSceneLimit = 32;
        internal const int TotalLimit = 256;
        public List<SpectatorCameraBookmark> CameraBookmarks = new List<SpectatorCameraBookmark>();

        public SpectatorGlobalSettings()
        {
            Normalize();
        }

        public void Normalize()
        {
            if (KeyBinds == null)
            {
                KeyBinds = new SpectatorKeybinds();
            }
            else
            {
                KeyBinds.EnsureActions();
            }

            if (CameraBookmarks == null)
            {
                CameraBookmarks = new List<SpectatorCameraBookmark>();
            }

            CameraSpeedPreset = Clamp(CameraSpeedPreset, 0, 4);
            CameraAccelerationPreset = Clamp(CameraAccelerationPreset, 0, 3);
            CameraSmoothingPreset = Clamp(CameraSmoothingPreset, 0, 3);

            if (CameraBookmarks.Count > TotalLimit)
                CameraBookmarks.RemoveRange(0, CameraBookmarks.Count - TotalLimit);
            var counts = CameraBookmarks.Count > PerSceneLimit
                ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) : null;

            for (int i = CameraBookmarks.Count - 1; i >= 0; i--)
            {
                SpectatorCameraBookmark bookmark = CameraBookmarks[i];
                if (bookmark == null || !bookmark.Valid)
                {
                    CameraBookmarks.RemoveAt(i);
                    continue;
                }

                bookmark.EntryGate = bookmark.EntryGate?.Trim() ?? string.Empty;
                if (bookmark.EntryGate.Length > 128) bookmark.EntryGate = string.Empty;
                bookmark.SceneName = bookmark.SceneName.Trim();
                if (bookmark.SceneName.Length > 128)
                {
                    bookmark.SceneName = bookmark.SceneName.Substring(0, 128);
                }

                if (counts != null)
                {
                    counts.TryGetValue(bookmark.SceneName, out int count);
                    if (count >= PerSceneLimit)
                    {
                        CameraBookmarks.RemoveAt(i);
                        continue;
                    }
                    counts[bookmark.SceneName] = count + 1;
                }

                if (bookmark.Label == null)
                {
                    bookmark.Label = string.Empty;
                }
                else if (bookmark.Label.Length > 48)
                {
                    bookmark.Label = bookmark.Label.Substring(0, 48);
                }
            }

        }

        public static int Clamp(int value, int minimum, int maximum)
        {
            return value < minimum ? minimum : value > maximum ? maximum : value;
        }
    }
}
