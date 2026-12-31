using System;
using HKMP.Spectator.Shared;

namespace HKMP.Spectator.Client
{
    internal sealed class EnemyTimeline
    {
        private const int Capacity = 6;
        private const float PlaybackDelay = 0.065f;
        private const float Timeout = 0.65f;
        private readonly (EnemyFramePacket Packet, float Time)[] _frames =
            new (EnemyFramePacket, float)[Capacity];
        private int _head;
        private int _count;

        internal EnemyFramePacket Current => _frames[_head].Packet;
        internal EnemyFramePacket Next => _count > 1 ? _frames[(_head + 1) % Capacity].Packet : null;

        internal void Push(EnemyFramePacket packet, float now)
        {
            if (_count > 0)
            {
                var last = _frames[(_head + _count - 1) % Capacity];
                if (now - last.Time > Timeout || last.Time - now > Timeout) Reset();
                else if (!EnemyFramePacket.Newer(packet.Sequence, last.Packet.Sequence)) return;
                else now = Math.Max(now, last.Time + 0.001f);
            }
            if (_count == Capacity) Pop();
            _frames[(_head + _count) % Capacity] = (packet, now);
            _count++;
        }

        internal float Advance(float now)
        {
            float renderTime = now - PlaybackDelay;
            while (_count > 1)
            {
                float end = _frames[(_head + 1) % Capacity].Time;
                float start = _frames[_head].Time;
                if (end > renderTime && end > start)
                {
                    start = Math.Max(start, end - 0.08f);
                    return Math.Max(0, (renderTime - start) / (end - start));
                }
                Pop();
            }
            if (_count == 1 && now - _frames[_head].Time > Timeout) Reset();
            return 0;
        }

        private void Pop()
        {
            _frames[_head] = default;
            _head = (_head + 1) % Capacity;
            _count--;
        }

        internal void Reset()
        {
            Array.Clear(_frames, 0, Capacity);
            _count = _head = 0;
        }
    }
}
