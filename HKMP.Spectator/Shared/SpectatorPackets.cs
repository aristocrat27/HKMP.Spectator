using Hkmp.Networking.Packet;
using System;
using System.Collections;
using System.Collections.Generic;

namespace HKMP.Spectator.Shared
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
        StateResponse = 2,
        ViewerRoster = 3,
        ViewerCount = 4,
        EnemyFrame = 5,
        Capture = 6,
        Policy = 7
    }

    internal enum SpectatorServerPacketId : byte
    {
        SetSpectatorState = 0,
        RequestTargetInfo = 1,
        CameraState = 2,
        RequestViewerRoster = 3,
        RequestPolicy = 4,
        EnemyFrame = 5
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
        public bool StatsAvailable { get; private set; }
        public int Health { get; private set; }
        public int MaxHealth { get; private set; }
        public int BlueHealth { get; private set; }
        public bool Joni { get; private set; }
        public bool SpellTwister { get; private set; }
        public int Soul { get; private set; }
        public int MaxSoul { get; private set; }
        public bool IsReliable { get { return false; } }
        public bool DropReliableDataIfNewerExists { get { return true; } }
        public SpectatorCameraStatePacket()
        {
            SceneName = string.Empty;
            EntryGateName = string.Empty;
            ZoomFactor = 1f;
            WaitForSceneTransitionCameraFade = true;
        }

        public SpectatorCameraStatePacket(string sceneName, float zoomFactor, string entryGateName)
        : this(sceneName, zoomFactor, !string.IsNullOrWhiteSpace(entryGateName),
            entryGateName, 0, false, true, false)
        {
        }

        public SpectatorCameraStatePacket(
            string sceneName,
            float zoomFactor,
            bool entryGateKnown,
            string entryGateName)
        : this(sceneName, zoomFactor, entryGateKnown, entryGateName,
            0, false, true, false)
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
        : this(sceneName, zoomFactor, entryGateKnown, entryGateName,
            sceneLoadVisualization, preventCameraFadeOut, waitForSceneTransitionCameraFade,
            alwaysUnloadUnusedAssets, false, 0, 0, 0, 0)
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
            bool alwaysUnloadUnusedAssets,
            bool statsAvailable,
            int health,
            int maxHealth,
            int soul,
            int maxSoul,
            int blueHealth = 0,
            bool joni = false,
            bool spellTwister = false)
        {
            SceneName = sceneName ?? string.Empty;
            ZoomFactor = IsFinite(zoomFactor) ? zoomFactor : 1f;
            EntryGateKnown = entryGateKnown && !string.IsNullOrWhiteSpace(entryGateName);
            EntryGateName = entryGateName ?? string.Empty;
            SceneLoadVisualization = sceneLoadVisualization;
            PreventCameraFadeOut = preventCameraFadeOut;
            WaitForSceneTransitionCameraFade = waitForSceneTransitionCameraFade;
            AlwaysUnloadUnusedAssets = alwaysUnloadUnusedAssets;
            StatsAvailable = statsAvailable;
            MaxHealth = StatsAvailable ? Clamp(maxHealth, 0, 99) : 0;
            Health = StatsAvailable ? Clamp(health, 0, MaxHealth) : 0;
            BlueHealth = StatsAvailable ? Clamp(blueHealth, 0, 99) : 0;
            Joni = StatsAvailable && joni;
            SpellTwister = StatsAvailable && spellTwister;
            MaxSoul = StatsAvailable ? Clamp(maxSoul, 33, 198) : 0;
            Soul = StatsAvailable ? Clamp(soul, 0, MaxSoul) : 0;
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
            packet.Write((byte)((StatsAvailable ? 1 : 0) | (SpellTwister ? 2 : 0)));
            packet.Write(Health);
            packet.Write(MaxHealth);
            packet.Write((byte)(BlueHealth | (Joni ? 128 : 0)));
            packet.Write(Soul);
            packet.Write(MaxSoul);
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
            byte stats = packet.ReadByte();
            StatsAvailable = (stats & 1) != 0;
            SpellTwister = StatsAvailable && (stats & 2) != 0;
            Health = Clamp(packet.ReadInt(), 0, 99);
            MaxHealth = Clamp(packet.ReadInt(), 0, 99);
            byte blue = packet.ReadByte();
            BlueHealth = StatsAvailable ? Clamp(blue & 127, 0, 99) : 0;
            Joni = StatsAvailable && (blue & 128) != 0;
            Soul = Clamp(packet.ReadInt(), 0, 198);
            MaxSoul = Clamp(packet.ReadInt(), 33, 198);
            if (!StatsAvailable)
            {
                Health = 0;
                MaxHealth = 0;
                Soul = 0;
                MaxSoul = 0;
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

    internal sealed class RequestViewerRosterPacket : IPacketData
    {
        public ushort TargetPlayerId { get; private set; }
        public bool AllSpectators { get; private set; }
        public bool IsReliable { get { return true; } }
        public bool DropReliableDataIfNewerExists { get { return true; } }
        public RequestViewerRosterPacket()
        {
        }

        public RequestViewerRosterPacket(ushort targetPlayerId, bool allSpectators)
        {
            TargetPlayerId = targetPlayerId;
            AllSpectators = allSpectators;
        }

        public void WriteData(IPacket packet)
        {
            packet.Write(TargetPlayerId);
            packet.Write(AllSpectators);
        }

        public void ReadData(IPacket packet)
        {
            TargetPlayerId = packet.ReadUShort();
            AllSpectators = packet.ReadBool();
        }
    }

    internal sealed class SpectatorRosterEntry
    {
        public ushort PlayerId;
        public ushort TargetPlayerId;
        public SpectatorMode Mode;
        public string Username;
    }

    internal sealed class SpectatorRosterPacket : IPacketData
    {
        private const int MaximumEntries = 96;
        private SpectatorRosterEntry[] _entries = new SpectatorRosterEntry[0];
        public bool AllSpectators { get; private set; }
        public ushort TargetPlayerId { get; private set; }
        public IReadOnlyList<SpectatorRosterEntry> Entries { get { return _entries; } }
        public bool IsReliable { get { return true; } }
        public bool DropReliableDataIfNewerExists { get { return true; } }
        public SpectatorRosterPacket()
        {
        }

        public SpectatorRosterPacket(bool allSpectators, ushort targetPlayerId, IList entries)
        {
            AllSpectators = allSpectators;
            TargetPlayerId = targetPlayerId;
            int count = entries == null ? 0 : Math.Min(entries.Count, MaximumEntries);
            _entries = new SpectatorRosterEntry[count];
            for (int i = 0; i < count; i++)
            {
                SpectatorRosterEntry source = entries[i] as SpectatorRosterEntry;
                _entries[i] = source ?? new SpectatorRosterEntry();
                if (_entries[i].Username == null)
                {
                    _entries[i].Username = string.Empty;
                }
                else if (_entries[i].Username.Length > 32)
                {
                    _entries[i].Username = _entries[i].Username.Substring(0, 32);
                }
            }
        }

        public void WriteData(IPacket packet)
        {
            packet.Write(AllSpectators);
            packet.Write(TargetPlayerId);
            packet.Write((byte)_entries.Length);
            for (int i = 0; i < _entries.Length; i++)
            {
                SpectatorRosterEntry entry = _entries[i];
                packet.Write(entry.PlayerId);
                packet.Write(entry.TargetPlayerId);
                packet.Write((byte)entry.Mode);
                packet.Write(entry.Username ?? string.Empty);
            }
        }

        public void ReadData(IPacket packet)
        {
            AllSpectators = packet.ReadBool();
            TargetPlayerId = packet.ReadUShort();
            int count = Math.Min((int)packet.ReadByte(), MaximumEntries);
            _entries = new SpectatorRosterEntry[count];
            for (int i = 0; i < count; i++)
            {
                ushort playerId = packet.ReadUShort();
                ushort targetPlayerId = packet.ReadUShort();
                SpectatorMode mode = (SpectatorMode)packet.ReadByte();
                _entries[i] = new SpectatorRosterEntry
                {
                    PlayerId = playerId,
                    TargetPlayerId = targetPlayerId,
                    Mode = mode == SpectatorMode.Free || mode == SpectatorMode.Round
                ? mode
                : SpectatorMode.None,
                    Username = packet.ReadString() ?? string.Empty
                };
                if (_entries[i].Username.Length > 32)
                {
                    _entries[i].Username = _entries[i].Username.Substring(0, 32);
                }
            }
        }
    }

    internal sealed class SpectatorViewerCountPacket : IPacketData
    {
        public ushort TargetPlayerId { get; private set; }
        public ushort ViewerCount { get; private set; }
        public bool IsReliable { get { return false; } }
        public bool DropReliableDataIfNewerExists { get { return true; } }
        public SpectatorViewerCountPacket()
        {
        }

        public SpectatorViewerCountPacket(ushort targetPlayerId, int viewerCount)
        {
            TargetPlayerId = targetPlayerId;
            ViewerCount = (ushort)Math.Max(0, Math.Min(ushort.MaxValue, viewerCount));
        }

        public void WriteData(IPacket packet)
        {
            packet.Write(TargetPlayerId);
            packet.Write(ViewerCount);
        }

        public void ReadData(IPacket packet)
        {
            TargetPlayerId = packet.ReadUShort();
            ViewerCount = packet.ReadUShort();
        }
    }
}
