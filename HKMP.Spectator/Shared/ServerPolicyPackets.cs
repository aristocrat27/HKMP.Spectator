using Hkmp.Networking.Packet;

namespace HKMP.Spectator.Shared
{
    internal enum ServerPolicyAction : byte
    {
        Query,
        Lock,
        Unlock,
        ShowTargetInfo,
        HideTargetInfo
    }

    internal sealed class ServerPolicyRequestPacket : IPacketData
    {
        public ServerPolicyAction Action;
        public bool IsReliable => true;
        public bool DropReliableDataIfNewerExists => false;

        public void WriteData(IPacket packet) => packet.Write((byte)Action);
        public void ReadData(IPacket packet) => Action = (ServerPolicyAction)packet.ReadByte();
    }

    internal sealed class ServerPolicyPacket : IPacketData
    {
        public bool Locked;
        public bool CanManage;
        public bool AllowTargetHud;
        public bool IsReliable => true;
        public bool DropReliableDataIfNewerExists => true;

        public void WriteData(IPacket packet)
        {
            packet.Write(Locked);
            packet.Write(CanManage);
            packet.Write(AllowTargetHud);
        }

        public void ReadData(IPacket packet)
        {
            Locked = packet.ReadBool();
            CanManage = packet.ReadBool();
            AllowTargetHud = packet.ReadBool();
        }
    }
}
