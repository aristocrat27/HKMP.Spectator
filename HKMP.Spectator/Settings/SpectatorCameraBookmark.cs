using System;
using System.Collections.Generic;

namespace HKMP.Spectator.Settings
{
    [Serializable]
    public sealed class SpectatorCameraBookmark
    {
        public string SceneName = string.Empty;
        public string EntryGate = string.Empty;
        public float X;
        public float Y;
        public string Label = string.Empty;

        internal bool InRoom(string scene) =>
            string.Equals(SceneName, scene, StringComparison.OrdinalIgnoreCase);

        internal bool Valid => !string.IsNullOrWhiteSpace(SceneName) &&
            X >= -4096f && X <= 4096f && Y >= -4096f && Y <= 4096f;

        internal string ResolveGate(string adjacent, List<SpectatorCameraBookmark> points)
        {
            if (!string.IsNullOrWhiteSpace(EntryGate)) return EntryGate;
            if (!string.IsNullOrWhiteSpace(adjacent)) return adjacent;
            foreach (var other in points)
                if (other != null && other.InRoom(SceneName) && !string.IsNullOrWhiteSpace(other.EntryGate))
                    return other.EntryGate;
            return "door";
        }

        public SpectatorCameraBookmark()
        {
        }

        public SpectatorCameraBookmark(string sceneName, float x, float y, string label)
        {
            SceneName = sceneName ?? string.Empty;
            X = x;
            Y = y;
            Label = label ?? string.Empty;
        }
    }
}
