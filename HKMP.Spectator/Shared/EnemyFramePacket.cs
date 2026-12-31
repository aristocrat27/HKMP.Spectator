using System;
using System.IO;
using Hkmp.Networking.Packet;

namespace HKMP.Spectator.Shared
{
    internal sealed class CapturePacket : IPacketData
    {
        public bool Enabled;
        public bool IsReliable => true;
        public bool DropReliableDataIfNewerExists => true;
        public void WriteData(IPacket packet) => packet.Write(Enabled);
        public void ReadData(IPacket packet) => Enabled = packet.ReadBool();
    }

    internal enum EnemyShape : byte
    {
        Sprite, Native, Tiled, Sliced, Clipped, Mesh, Line, Particles, Spirit
    }

    internal struct EnemyParticle
    {
        public float X, Y;
        public short Depth;
        public ushort Size;
        public byte Angle;
        public uint Color;
    }

    internal struct EnemyPose
    {
        public int Id;
        public uint Collection;
        public ushort Sprite;
        public float X, Y;
        public short Depth, ScaleX, ScaleY;
        public byte Angle;
        public uint Tint;
        public short Order;
        public EnemyShape Shape;
        public int SortingLayer;
        public ushort Width, Height, Left, Bottom;
        public byte Anchor;
        public float[] Points;
        public EnemyParticle[] Particles;
        public bool NativeSprite
        {
            get => Shape == EnemyShape.Native;
            set => Shape = value ? EnemyShape.Native : EnemyShape.Sprite;
        }

        public bool SameAs(in EnemyPose other) =>
            Id == other.Id && Collection == other.Collection && Sprite == other.Sprite &&
            X == other.X && Y == other.Y && Depth == other.Depth && ScaleX == other.ScaleX &&
            ScaleY == other.ScaleY && Angle == other.Angle && Tint == other.Tint &&
            Order == other.Order && Shape == other.Shape && SortingLayer == other.SortingLayer &&
            Width == other.Width && Height == other.Height && Anchor == other.Anchor &&
            Left == other.Left && Bottom == other.Bottom && Points == null && other.Points == null &&
            Particles == null && other.Particles == null;

        public bool Valid => X >= -4096 && X <= 4096 && Y >= -4096 && Y <= 4096 &&
            Math.Abs((int)ScaleX) <= 32767 && Math.Abs((int)ScaleY) <= 32767 &&
            (byte)Shape <= (byte)EnemyShape.Spirit && Anchor <= 8 &&
            (Shape != EnemyShape.Tiled && Shape != EnemyShape.Sliced || Width > 0 && Height > 0) &&
            (Shape != EnemyShape.Tiled || (long)Width * Height <= 16777216) &&
            (Shape != EnemyShape.Line || ValidLine()) && (Shape != EnemyShape.Particles || ValidParticles());

        private bool ValidParticles()
        {
            if (Particles == null || Particles.Length == 0 || Particles.Length > EnemyFramePacket.PerEmitter) return false;
            foreach (var p in Particles)
                if (!(p.X >= -4096f && p.X <= 4096f && p.Y >= -4096f && p.Y <= 4096f)) return false;
            return true;
        }

        private bool ValidLine()
        {
            if (Points == null || Points.Length < 4 || Points.Length > 64 || Points.Length % 2 != 0) return false;
            foreach (float coordinate in Points)
                if (!(coordinate >= -4096f && coordinate <= 4096f)) return false;
            return true;
        }
    }

    internal sealed class EnemyFramePacket : IPacketData
    {
        public const int Limit = 384;
        public const int MaxLineFloats = 1024;
        public const int PerEmitter = 64;
        public const int MaxParticles = 256;
        public ushort Target;
        public uint Scene;
        public uint Sequence;
        public bool Truncated;
        public EnemyPose[] Poses = Array.Empty<EnemyPose>();
        public bool IsReliable => false;
        public bool DropReliableDataIfNewerExists => true;

        public static uint Key(string value)
        {
            uint result = 2166136261;
            if (value != null)
                foreach (char c in value) result = unchecked((result ^ c) * 16777619);
            return result;
        }

        public static bool Newer(uint sequence, uint last) => unchecked((int)(sequence - last)) > 0;

        public void WriteData(IPacket packet)
        {
            if (Poses == null || Poses.Length > Limit) throw new InvalidDataException("Too many enemy poses");
            packet.Write(Target);
            packet.Write(Scene);
            packet.Write(Sequence);
            packet.Write(Truncated);
            packet.Write((ushort)Poses.Length);
            foreach (var pose in Poses)
            {
                packet.Write(pose.Id);
                packet.Write(pose.Collection);
                packet.Write(pose.Sprite);
                packet.Write(pose.X);
                packet.Write(pose.Y);
                packet.Write(pose.Depth);
                packet.Write(pose.ScaleX);
                packet.Write(pose.ScaleY);
                packet.Write(pose.Angle);
                byte flags = (byte)(((byte)pose.Shape << 3) | (pose.Tint != uint.MaxValue ? 2 : 0) |
                    (pose.Order != 0 ? 4 : 0) | (pose.SortingLayer != 0 ? 1 : 0));
                packet.Write(flags);
                if ((flags & 2) != 0) packet.Write(pose.Tint);
                if ((flags & 4) != 0) packet.Write(pose.Order);
                if ((flags & 1) != 0) packet.Write(pose.SortingLayer);
                if (pose.Shape == EnemyShape.Tiled || pose.Shape == EnemyShape.Sliced)
                {
                    packet.Write(pose.Width);
                    packet.Write(pose.Height);
                    packet.Write(pose.Anchor);
                }
                else if (pose.Shape == EnemyShape.Clipped)
                {
                    packet.Write(pose.Left);
                    packet.Write(pose.Bottom);
                    packet.Write(pose.Width);
                    packet.Write(pose.Height);
                }
                else if (pose.Shape == EnemyShape.Line)
                {
                    packet.Write(pose.Width);
                    packet.Write(pose.Height);
                    packet.Write((byte)pose.Points.Length);
                    foreach (float coordinate in pose.Points) packet.Write(coordinate);
                }
                else if (pose.Shape == EnemyShape.Particles)
                {
                    packet.Write((byte)pose.Particles.Length);
                    foreach (var p in pose.Particles)
                    {
                        packet.Write(p.X);
                        packet.Write(p.Y);
                        packet.Write(p.Depth);
                        packet.Write(p.Size);
                        packet.Write(p.Angle);
                        packet.Write(p.Color);
                    }
                }
            }
        }

        public void ReadData(IPacket packet)
        {
            Target = packet.ReadUShort();
            Scene = packet.ReadUInt();
            Sequence = packet.ReadUInt();
            Truncated = packet.ReadBool();
            int count = packet.ReadUShort();
            int lineFloats = 0, particles = 0;
            if (count > Limit) throw new InvalidDataException("Too many enemy poses");
            Poses = count == 0 ? Array.Empty<EnemyPose>() : new EnemyPose[count];
            for (int i = 0; i < count; i++)
            {
                Poses[i] = new EnemyPose
                {
                    Id = packet.ReadInt(),
                    Collection = packet.ReadUInt(),
                    Sprite = packet.ReadUShort(),
                    X = packet.ReadFloat(),
                    Y = packet.ReadFloat(),
                    Depth = packet.ReadShort(),
                    ScaleX = packet.ReadShort(),
                    ScaleY = packet.ReadShort(),
                    Angle = packet.ReadByte()
                };
                byte flags = packet.ReadByte();
                ref var pose = ref Poses[i];
                pose.Shape = (EnemyShape)(flags >> 3);
                if ((byte)pose.Shape > (byte)EnemyShape.Spirit) throw new InvalidDataException("Invalid enemy shape");
                Poses[i].Tint = (flags & 2) != 0 ? packet.ReadUInt() : uint.MaxValue;
                pose.Order = (flags & 4) != 0 ? packet.ReadShort() : (short)0;
                if ((flags & 1) != 0) pose.SortingLayer = packet.ReadInt();
                if (pose.Shape == EnemyShape.Tiled || pose.Shape == EnemyShape.Sliced)
                {
                    pose.Width = packet.ReadUShort();
                    pose.Height = packet.ReadUShort();
                    pose.Anchor = packet.ReadByte();
                }
                else if (pose.Shape == EnemyShape.Clipped)
                {
                    pose.Left = packet.ReadUShort();
                    pose.Bottom = packet.ReadUShort();
                    pose.Width = packet.ReadUShort();
                    pose.Height = packet.ReadUShort();
                }
                else if (pose.Shape == EnemyShape.Line)
                {
                    pose.Width = packet.ReadUShort();
                    pose.Height = packet.ReadUShort();
                    int length = packet.ReadByte();
                    lineFloats += length;
                    if (length < 4 || length > 64 || (length & 1) != 0 || lineFloats > MaxLineFloats)
                        throw new InvalidDataException("Invalid enemy beam");
                    pose.Points = new float[length];
                    for (int j = 0; j < length; j++) pose.Points[j] = packet.ReadFloat();
                }
                else if (pose.Shape == EnemyShape.Particles)
                {
                    int length = packet.ReadByte();
                    particles += length;
                    if (length == 0 || length > PerEmitter || particles > MaxParticles)
                        throw new InvalidDataException("Invalid attack particles");
                    pose.Particles = new EnemyParticle[length];
                    for (int j = 0; j < length; j++)
                        pose.Particles[j] = new EnemyParticle
                        {
                            X = packet.ReadFloat(), Y = packet.ReadFloat(), Depth = packet.ReadShort(),
                            Size = packet.ReadUShort(), Angle = packet.ReadByte(), Color = packet.ReadUInt()
                        };
                }
            }
        }
    }
}
