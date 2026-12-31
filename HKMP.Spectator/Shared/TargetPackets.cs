using System;
using System.Collections.Generic;
using Hkmp.Networking.Packet;

namespace HKMP.Spectator.Shared
{
    internal sealed class TargetInfoRequestPacket : IPacketData
    {
        public ushort TargetPlayerId { get; private set; }

        public bool IsReliable
        {
            get { return true; }
        }

        public bool DropReliableDataIfNewerExists
        {
            get { return true; }
        }

        public TargetInfoRequestPacket()
        {
        }

        public TargetInfoRequestPacket(ushort targetPlayerId)
        {
            TargetPlayerId = targetPlayerId;
        }

        public void WriteData(IPacket packet)
        {
            packet.Write(TargetPlayerId);
        }

        public void ReadData(IPacket packet)
        {
            TargetPlayerId = packet.ReadUShort();
        }
    }

    internal sealed class TargetInfoPacket : IPacketData
    {
        public ushort TargetPlayerId { get; private set; }
        public bool Exists { get; private set; }
        public string SceneName { get; private set; }
        public bool CameraStateAvailable { get; private set; }
        public bool EntryGateKnown { get; private set; }
        public float ZoomFactor { get; private set; }
        public string EntryGateName { get; private set; }
        public float X { get; private set; }
        public float Y { get; private set; }
        public int SceneLoadVisualization { get; private set; }
        public bool PreventCameraFadeOut { get; private set; }
        public bool WaitForSceneTransitionCameraFade { get; private set; }
        public bool AlwaysUnloadUnusedAssets { get; private set; }
        public bool HasStats { get; private set; }
        public int Health { get; private set; }
        public int MaxHealth { get; private set; }
        public int BlueHealth { get; private set; }
        public bool Joni { get; private set; }
        public bool SpellTwister { get; private set; }
        public int Soul { get; private set; }
        public int MaxSoul { get; private set; }

        public bool IsReliable { get { return false; } }
        public bool DropReliableDataIfNewerExists { get { return true; } }

        internal (int Current, int Maximum) SoulValues(bool showCasts)
        {
            int cost = SpellTwister ? 24 : 33;
            return showCasts ? (Soul / cost, MaxSoul / cost) : (Soul, MaxSoul);
        }

        public TargetInfoPacket()
        {
            SceneName = string.Empty;
            EntryGateName = string.Empty;
            ZoomFactor = 1f;
            WaitForSceneTransitionCameraFade = true;
        }

        public TargetInfoPacket(ushort targetPlayerId, bool exists, string sceneName)
            : this(targetPlayerId, exists, sceneName, false, false, 1f, string.Empty,
                0f, 0f, 0, false, true, false)
        {
        }

        public TargetInfoPacket(
            ushort targetPlayerId,
            bool exists,
            string sceneName,
            bool cameraStateAvailable,
            float zoomFactor,
            string entryGateName)
            : this(targetPlayerId, exists, sceneName, cameraStateAvailable,
                cameraStateAvailable && !string.IsNullOrWhiteSpace(entryGateName),
                zoomFactor, entryGateName, 0f, 0f, 0, false, true, false)
        {
        }

        public TargetInfoPacket(
            ushort targetPlayerId,
            bool exists,
            string sceneName,
            bool cameraStateAvailable,
            bool entryGateKnown,
            float zoomFactor,
            string entryGateName)
            : this(targetPlayerId, exists, sceneName, cameraStateAvailable,
                entryGateKnown, zoomFactor, entryGateName, 0f, 0f, 0, false, true, false)
        {
        }

        public TargetInfoPacket(
            ushort targetPlayerId,
            bool exists,
            string sceneName,
            float x,
            float y)
            : this(targetPlayerId, exists, sceneName, false, false, 1f, string.Empty,
                x, y, 0, false, true, false)
        {
        }

        public TargetInfoPacket(
            ushort targetPlayerId,
            bool exists,
            string sceneName,
            bool cameraStateAvailable,
            bool entryGateKnown,
            float zoomFactor,
            string entryGateName,
            float x,
            float y,
            int sceneLoadVisualization,
            bool preventCameraFadeOut,
            bool waitForSceneTransitionCameraFade,
            bool alwaysUnloadUnusedAssets)
            : this(targetPlayerId, exists, sceneName, cameraStateAvailable,
                entryGateKnown, zoomFactor, entryGateName, x, y, sceneLoadVisualization,
                preventCameraFadeOut, waitForSceneTransitionCameraFade, alwaysUnloadUnusedAssets,
                false, 0, 0, 0, 0)
        {
        }

        public TargetInfoPacket(
            ushort targetPlayerId,
            bool exists,
            string sceneName,
            bool cameraStateAvailable,
            bool entryGateKnown,
            float zoomFactor,
            string entryGateName,
            float x,
            float y,
            int sceneLoadVisualization,
            bool preventCameraFadeOut,
            bool waitForSceneTransitionCameraFade,
            bool alwaysUnloadUnusedAssets,
            bool hasStats,
            int health,
            int maxHealth,
            int soul,
            int maxSoul,
            int blueHealth = 0,
            bool joni = false,
            bool spellTwister = false)
        {
            TargetPlayerId = targetPlayerId;
            Exists = exists;
            SceneName = sceneName ?? string.Empty;
            CameraStateAvailable = cameraStateAvailable;
            EntryGateKnown = cameraStateAvailable && entryGateKnown;
            ZoomFactor = IsFinite(zoomFactor) ? zoomFactor : 1f;
            EntryGateName = entryGateName ?? string.Empty;
            X = x;
            Y = y;
            SceneLoadVisualization = sceneLoadVisualization;
            PreventCameraFadeOut = preventCameraFadeOut;
            WaitForSceneTransitionCameraFade = waitForSceneTransitionCameraFade;
            AlwaysUnloadUnusedAssets = alwaysUnloadUnusedAssets;
            HasStats = exists && hasStats;
            MaxHealth = HasStats ? Clamp(maxHealth, 0, 99) : 0;
            Health = HasStats ? Clamp(health, 0, MaxHealth) : 0;
            BlueHealth = HasStats ? Clamp(blueHealth, 0, 99) : 0;
            Joni = HasStats && joni;
            SpellTwister = HasStats && spellTwister;
            MaxSoul = HasStats ? Clamp(maxSoul, 33, 198) : 0;
            Soul = HasStats ? Clamp(soul, 0, MaxSoul) : 0;
        }

        public void WriteData(IPacket packet)
        {
            packet.Write(TargetPlayerId);
            packet.Write(Exists);
            packet.Write(SceneName ?? string.Empty);
            packet.Write(CameraStateAvailable);
            packet.Write(EntryGateKnown);
            packet.Write(ZoomFactor);
            packet.Write(EntryGateName ?? string.Empty);
            packet.Write(X);
            packet.Write(Y);
            packet.Write(SceneLoadVisualization);
            packet.Write(PreventCameraFadeOut);
            packet.Write(WaitForSceneTransitionCameraFade);
            packet.Write(AlwaysUnloadUnusedAssets);
            packet.Write((byte)((HasStats ? 1 : 0) | (SpellTwister ? 2 : 0)));
            packet.Write(Health);
            packet.Write(MaxHealth);
            packet.Write((byte)(BlueHealth | (Joni ? 128 : 0)));
            packet.Write(Soul);
            packet.Write(MaxSoul);
        }

        public void ReadData(IPacket packet)
        {
            TargetPlayerId = packet.ReadUShort();
            Exists = packet.ReadBool();
            SceneName = packet.ReadString();
            CameraStateAvailable = packet.ReadBool();
            EntryGateKnown = packet.ReadBool();
            ZoomFactor = packet.ReadFloat();
            EntryGateName = packet.ReadString();
            X = packet.ReadFloat();
            Y = packet.ReadFloat();
            SceneLoadVisualization = packet.ReadInt();
            PreventCameraFadeOut = packet.ReadBool();
            WaitForSceneTransitionCameraFade = packet.ReadBool();
            AlwaysUnloadUnusedAssets = packet.ReadBool();
            byte stats = packet.ReadByte();
            HasStats = Exists && (stats & 1) != 0;
            SpellTwister = HasStats && (stats & 2) != 0;
            Health = Clamp(packet.ReadInt(), 0, 99);
            MaxHealth = Clamp(packet.ReadInt(), 0, 99);
            byte blue = packet.ReadByte();
            BlueHealth = HasStats ? Clamp(blue & 127, 0, 99) : 0;
            Joni = HasStats && (blue & 128) != 0;
            Soul = Clamp(packet.ReadInt(), 0, 198);
            int receivedMaxSoul = Clamp(packet.ReadInt(), 0, 198);
            MaxSoul = HasStats ? Clamp(receivedMaxSoul, 33, 198) : 0;
            if (!HasStats)
            {
                Health = 0;
                MaxHealth = 0;
                Soul = 0;
                return;
            }

            Health = Clamp(Health, 0, MaxHealth);
            Soul = Clamp(Soul, 0, MaxSoul);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static int Clamp(int value, int minimum, int maximum)
        {
            return value < minimum ? minimum : value > maximum ? maximum : value;
        }
    }

    internal sealed class SpectatorStateResponsePacket : IPacketData
    {
        public uint RequestId { get; private set; }
        public bool Accepted { get; private set; }
        public SpectatorMode CurrentMode { get; private set; }
        public bool IsReliable { get { return true; } }
        public bool DropReliableDataIfNewerExists { get { return true; } }
        public SpectatorStateResponsePacket()
        {
            CurrentMode = SpectatorMode.None;
        }

        public SpectatorStateResponsePacket(
            uint requestId,
            bool accepted,
            SpectatorMode currentMode)
        {
            RequestId = requestId;
            Accepted = accepted;
            CurrentMode = currentMode == SpectatorMode.Free || currentMode == SpectatorMode.Round
            ? currentMode
            : SpectatorMode.None;
        }

        public void WriteData(IPacket packet)
        {
            packet.Write(RequestId);
            packet.Write(Accepted);
            packet.Write((byte)CurrentMode);
        }

        public void ReadData(IPacket packet)
        {
            RequestId = packet.ReadUInt();
            Accepted = packet.ReadBool();
            SpectatorMode mode = (SpectatorMode)packet.ReadByte();
            CurrentMode = mode == SpectatorMode.Free || mode == SpectatorMode.Round
            ? mode
            : SpectatorMode.None;
        }
    }
}
