using Hkmp.Networking.Packet;

namespace HKMP.Spectator.Networking
{
    internal enum SpectatorMode : byte
    {
        None = 0,
        Free = 1,
        Round = 2
    }
    internal enum SpectatorClientPacketId : byte
    {
        PlayerStateChanged = 0,
        TargetInfo = 1,
        StateResponse = 2
    }

    internal enum SpectatorServerPacketId : byte
    {
        SetSpectatorState = 0,
        RequestTargetInfo = 1,
        CameraState = 2
    }

    internal sealed class SetSpectatorStatePacket : IPacketData
    {
        public uint RequestId { get; private set; }

        public SpectatorMode Mode { get; private set; }

        public bool IsSpectating
        {
            get { return Mode != SpectatorMode.None; }
        }

        public bool IsReliable
        {
            get { return true; }
        }

        public bool DropReliableDataIfNewerExists
        {
            get { return true; }
        }

        public SetSpectatorStatePacket()
        {
            RequestId = 0;
            Mode = SpectatorMode.None;
        }

        public SetSpectatorStatePacket(bool isSpectating)
            : this(isSpectating ? SpectatorMode.Free : SpectatorMode.None, 0)
        {
        }

        public SetSpectatorStatePacket(SpectatorMode mode)
            : this(mode, 0)
        {
        }

        public SetSpectatorStatePacket(SpectatorMode mode, uint requestId)
        {
            RequestId = requestId;
            Mode = IsValidMode(mode) ? mode : SpectatorMode.None;
        }

        public void WriteData(IPacket packet)
        {
            packet.Write(RequestId);
            packet.Write((byte)Mode);
        }

        public void ReadData(IPacket packet)
        {
            RequestId = packet.ReadUInt();
            byte value = packet.ReadByte();
            SpectatorMode mode = (SpectatorMode)value;
            Mode = IsValidMode(mode) ? mode : SpectatorMode.None;
        }

        private static bool IsValidMode(SpectatorMode mode)
        {
            return mode == SpectatorMode.None ||
                   mode == SpectatorMode.Free ||
                   mode == SpectatorMode.Round;
        }
    }

    internal sealed class PlayerSpectatorStatePacket : IPacketData
    {
        public ushort PlayerId { get; private set; }

        public SpectatorMode Mode { get; private set; }

        public bool IsSpectating
        {
            get { return Mode != SpectatorMode.None; }
        }

        public bool IsReliable
        {
            get { return true; }
        }

        public bool DropReliableDataIfNewerExists
        {
            get { return true; }
        }

        public PlayerSpectatorStatePacket()
        {
            Mode = SpectatorMode.None;
        }

        public PlayerSpectatorStatePacket(
            ushort playerId,
            bool isSpectating)
            : this(
                playerId,
                isSpectating ? SpectatorMode.Free : SpectatorMode.None)
        {
        }

        public PlayerSpectatorStatePacket(
            ushort playerId,
            SpectatorMode mode)
        {
            PlayerId = playerId;
            Mode = mode == SpectatorMode.Free || mode == SpectatorMode.Round
                ? mode
                : SpectatorMode.None;
        }

        public void WriteData(IPacket packet)
        {
            packet.Write(PlayerId);
            packet.Write((byte)Mode);
        }

        public void ReadData(IPacket packet)
        {
            PlayerId = packet.ReadUShort();
            byte value = packet.ReadByte();
            SpectatorMode mode = (SpectatorMode)value;
            Mode = mode == SpectatorMode.Free || mode == SpectatorMode.Round
                ? mode
                : SpectatorMode.None;
        }
    }

    internal sealed class TargetInfoRequestPacket : IPacketData
    {
        public ushort TargetPlayerId { get; private set; }

        public bool IsReliable
        {
            get { return false; }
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

        public bool IsReliable { get { return false; } }
        public bool DropReliableDataIfNewerExists { get { return true; } }

        public TargetInfoPacket()
        {
            SceneName = string.Empty;
            EntryGateName = string.Empty;
            ZoomFactor = 1f;
            WaitForSceneTransitionCameraFade = true;
        }

        public TargetInfoPacket(
            ushort targetPlayerId,
            bool exists,
            string sceneName)
            : this(
                targetPlayerId,
                exists,
                sceneName,
                false,
                false,
                1f,
                string.Empty,
                0f,
                0f,
                0,
                false,
                true,
                false)
        {
        }

        public TargetInfoPacket(
            ushort targetPlayerId,
            bool exists,
            string sceneName,
            bool cameraStateAvailable,
            float zoomFactor,
            string entryGateName)
            : this(
                targetPlayerId,
                exists,
                sceneName,
                cameraStateAvailable,
                cameraStateAvailable && !string.IsNullOrWhiteSpace(entryGateName),
                zoomFactor,
                entryGateName,
                0f,
                0f,
                0,
                false,
                true,
                false)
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
            : this(
                targetPlayerId,
                exists,
                sceneName,
                cameraStateAvailable,
                entryGateKnown,
                zoomFactor,
                entryGateName,
                0f,
                0f,
                0,
                false,
                true,
                false)
        {
        }

        public TargetInfoPacket(
            ushort targetPlayerId,
            bool exists,
            string sceneName,
            float x,
            float y)
            : this(
                targetPlayerId,
                exists,
                sceneName,
                false,
                false,
                1f,
                string.Empty,
                x,
                y,
                0,
                false,
                true,
                false)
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
        {
            TargetPlayerId = targetPlayerId;
            Exists = exists;
            SceneName = sceneName ?? string.Empty;
            CameraStateAvailable = cameraStateAvailable;
            EntryGateKnown = cameraStateAvailable && entryGateKnown;
            ZoomFactor = zoomFactor;
            EntryGateName = entryGateName ?? string.Empty;
            X = x;
            Y = y;
            SceneLoadVisualization = sceneLoadVisualization;
            PreventCameraFadeOut = preventCameraFadeOut;
            WaitForSceneTransitionCameraFade = waitForSceneTransitionCameraFade;
            AlwaysUnloadUnusedAssets = alwaysUnloadUnusedAssets;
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

    internal sealed class SpectatorCameraStatePacket : IPacketData
    {
        public string SceneName { get; private set; }
        public float ZoomFactor { get; private set; }
        public bool EntryGateKnown { get; private set; }
        public string EntryGateName { get; private set; }
        public int SceneLoadVisualization { get; private set; }
        public bool PreventCameraFadeOut { get; private set; }
        public bool WaitForSceneTransitionCameraFade { get; private set; }
        public bool AlwaysUnloadUnusedAssets { get; private set; }

        public bool IsReliable { get { return false; } }
        public bool DropReliableDataIfNewerExists { get { return true; } }

        public SpectatorCameraStatePacket()
        {
            SceneName = string.Empty;
            EntryGateName = string.Empty;
            ZoomFactor = 1f;
            WaitForSceneTransitionCameraFade = true;
        }

        public SpectatorCameraStatePacket(
            string sceneName,
            float zoomFactor,
            string entryGateName)
            : this(
                sceneName,
                zoomFactor,
                !string.IsNullOrWhiteSpace(entryGateName),
                entryGateName,
                0,
                false,
                true,
                false)
        {
        }

        public SpectatorCameraStatePacket(
            string sceneName,
            float zoomFactor,
            bool entryGateKnown,
            string entryGateName)
            : this(
                sceneName,
                zoomFactor,
                entryGateKnown,
                entryGateName,
                0,
                false,
                true,
                false)
        {
        }

        public SpectatorCameraStatePacket(
            string sceneName,
            float zoomFactor,
            bool entryGateKnown,
            string entryGateName,
            int sceneLoadVisualization,
            bool preventCameraFadeOut,
            bool waitForSceneTransitionCameraFade,
            bool alwaysUnloadUnusedAssets)
        {
            SceneName = sceneName ?? string.Empty;
            ZoomFactor = zoomFactor;
            EntryGateKnown = entryGateKnown && !string.IsNullOrWhiteSpace(entryGateName);
            EntryGateName = entryGateName ?? string.Empty;
            SceneLoadVisualization = sceneLoadVisualization;
            PreventCameraFadeOut = preventCameraFadeOut;
            WaitForSceneTransitionCameraFade = waitForSceneTransitionCameraFade;
            AlwaysUnloadUnusedAssets = alwaysUnloadUnusedAssets;
        }

        public void WriteData(IPacket packet)
        {
            packet.Write(SceneName ?? string.Empty);
            packet.Write(ZoomFactor);
            packet.Write(EntryGateKnown);
            packet.Write(EntryGateName ?? string.Empty);
            packet.Write(SceneLoadVisualization);
            packet.Write(PreventCameraFadeOut);
            packet.Write(WaitForSceneTransitionCameraFade);
            packet.Write(AlwaysUnloadUnusedAssets);
        }

        public void ReadData(IPacket packet)
        {
            SceneName = packet.ReadString();
            ZoomFactor = packet.ReadFloat();
            EntryGateKnown = packet.ReadBool();
            EntryGateName = packet.ReadString();
            SceneLoadVisualization = packet.ReadInt();
            PreventCameraFadeOut = packet.ReadBool();
            WaitForSceneTransitionCameraFade = packet.ReadBool();
            AlwaysUnloadUnusedAssets = packet.ReadBool();
        }
    }

}
