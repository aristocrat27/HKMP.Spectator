using Hkmp.Api.Client;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed class SpectatorMotionBuffer
    {
        private const int Capacity = 32;
        private const float InitialSampleInterval = 1f / 30f;
        private const float MinimumSampleInterval = 0.002f;
        private const float MaximumSampleInterval = 0.2f;
        private const float SampleChangeThresholdSquared = 0.0001f;
        private const float TeleportThresholdSquared = 64f;
        private const float MinimumInterpolationDelay = 0.03f;
        private const float MaximumInterpolationDelay = 0.1f;
        private const float InterpolationDelayMultiplier = 2f;
        private const float InitialDelay = InitialSampleInterval * InterpolationDelayMultiplier;

        private readonly Sample[] _samples = new Sample[Capacity];
        private int _sampleCount;
        private int _nextIndex;
        private ushort _playerId = ushort.MaxValue;
        private GameObject _container;
        private string _sceneName = string.Empty;
        private float _averageSampleInterval = InitialSampleInterval;

        private float _delay = InitialDelay;
        private float _desiredDelay = InitialDelay;
        private float _lastRenderTime;

        public void Capture(IClientPlayer player, string sceneName)
        {
            GameObject container = player?.PlayerContainer;
            if (player == null || !player.IsInLocalScene || container == null)
            {
                ClearHistory();
                return;
            }

            Vector3 currentPosition = container.transform.position;
            if (!IsFinite(currentPosition))
            {
                return;
            }

            string resolvedScene = sceneName ?? string.Empty;
            float now = Time.unscaledTime;
            bool resetHistory =
                _sampleCount == 0 ||
                _playerId != player.Id ||
                _container != container ||
                !string.Equals(
                    _sceneName,
                    resolvedScene,
                    System.StringComparison.OrdinalIgnoreCase);

            if (!resetHistory)
            {
                ref Sample latestSample = ref GetSample(_sampleCount - 1);
                if (now >= latestSample.Time && currentPosition.x == latestSample.Position.x &&
                    currentPosition.y == latestSample.Position.y && currentPosition.z == latestSample.Position.z) return;
                float distanceSquared = (currentPosition - latestSample.Position).sqrMagnitude;
                if (!IsFinite(distanceSquared) ||
                    distanceSquared > TeleportThresholdSquared ||
                    now < latestSample.Time)
                {
                    resetHistory = true;
                }
                else if (distanceSquared > SampleChangeThresholdSquared)
                {
                    float sampleInterval = now - latestSample.Time;
                    if (sampleInterval > MaximumSampleInterval)
                    {
                        _sampleCount = 0;
                        AddSample(latestSample.Position, now - _averageSampleInterval);
                    }
                    else if (sampleInterval >= MinimumSampleInterval)
                    {
                        if (_sampleCount > 1 && sampleInterval < _averageSampleInterval * 0.65f)
                        {
                            float previous = GetSample(_sampleCount - 2).Time;
                            float span = now - previous;
                            if (latestSample.Time - previous > _averageSampleInterval * 1.2f &&
                                span <= _averageSampleInterval * 2.5f && previous > now - _delay)
                            {
                                sampleInterval = span * 0.5f;
                                latestSample.Time = previous + sampleInterval;
                            }
                        }
                        _averageSampleInterval = Mathf.Lerp(
                            _averageSampleInterval,
                            sampleInterval,
                            0.2f);
                        _desiredDelay = Mathf.Clamp(_averageSampleInterval * InterpolationDelayMultiplier,
                            MinimumInterpolationDelay, MaximumInterpolationDelay);
                    }

                    AddSample(currentPosition, now);
                }
            }

            if (resetHistory)
            {
                ClearHistory();
                _lastRenderTime = now;
                _playerId = player.Id;
                _container = container;
                _sceneName = resolvedScene;
                AddSample(currentPosition, now);
            }
        }

        public Vector3 GetPosition(Vector3 fallbackPosition)
        {
            if (_sampleCount == 0)
            {
                return fallbackPosition;
            }

            float now = Time.unscaledTime;
            ref Sample newest = ref GetSample(_sampleCount - 1);
            if (_delay != _desiredDelay)
            {
                float change = (now - _lastRenderTime) * 0.12f;
                if (change > 0f) _delay += Mathf.Clamp(_desiredDelay - _delay, -change, change);
            }
            _lastRenderTime = now;
            float renderTime = now - _delay;
            if (renderTime >= newest.Time || _sampleCount == 1) return newest.Position;

            ref Sample next = ref newest;
            for (int i = _sampleCount - 2; i >= 0; i--)
            {
                ref Sample previous = ref GetSample(i);
                if (renderTime >= previous.Time)
                {
                    float duration = next.Time - previous.Time;
                    if (duration <= 0.0001f) return next.Position;
                    float t = (renderTime - previous.Time) / duration;
                    ref var a = ref previous.Position;
                    ref var b = ref next.Position;
                    return new Vector3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
                }
                next = ref previous;
            }
            return next.Position;
        }

        public void Reset()
        {
            ClearHistory();
        }

        private void AddSample(Vector3 position, float sampleTime)
        {
            _samples[_nextIndex] = new Sample
            {
                Time = sampleTime,
                Position = position
            };
            _nextIndex = (_nextIndex + 1) & (Capacity - 1);
            if (_sampleCount < Capacity)
            {
                _sampleCount++;
            }
        }

        private ref Sample GetSample(int chronologicalIndex)
        {
            return ref _samples[(_nextIndex - _sampleCount + chronologicalIndex) & (Capacity - 1)];
        }

        private void ClearHistory()
        {
            _sampleCount = 0;
            _nextIndex = 0;
            _playerId = ushort.MaxValue;
            _container = null;
            _sceneName = string.Empty;
            _averageSampleInterval = InitialSampleInterval;
            _delay = _desiredDelay = InitialDelay;
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private struct Sample
        {
            public float Time;
            public Vector3 Position;
        }
    }
}
