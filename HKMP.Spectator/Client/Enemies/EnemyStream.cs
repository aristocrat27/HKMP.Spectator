using System;
using System.Collections.Generic;
using HKMP.Spectator.Shared;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed class EnemyStream
    {
        private const float Interval = 1f / 30f;
        private readonly EnemyCatalog _catalog = new();
        private readonly EnemyPlayback _playback = new();
        private readonly EnemyPose[] _poses = new EnemyPose[EnemyFramePacket.Limit];
        private readonly ParticleSystem.Particle[] _particles = new ParticleSystem.Particle[EnemyFramePacket.PerEmitter];
        private EnemyPose[] _lastPoses;
        private float _nextHeartbeat;
        private bool _lastTruncated;
        private readonly Queue<EnemyFramePacket> _pending = new(8);
        private readonly Dictionary<int, EnemyPose> _briefAttacks = new();
        private readonly HashSet<int> _previousIds = new();
        private string _scene;
        private uint _sceneKey;
        private uint _sequence;
        private ushort _target;
        private float _nextSend;
        private float _nextPrune;
        private float _retryAt;

        internal bool Running => _scene != null;
        internal void Install(UnityEngine.SceneManagement.Scene persistentScene) => _catalog.Install(persistentScene);
        internal void Dispose()
        {
            Reset();
            _catalog.Dispose();
        }

        internal void Receive(EnemyFramePacket packet)
        {
            if (packet == null) return;
            lock (_pending)
            {
                if (_pending.Count == 8) _pending.Dequeue();
                _pending.Enqueue(packet);
            }
        }

        internal void Reset()
        {
            lock (_pending) _pending.Clear();
            _briefAttacks.Clear();
            _previousIds.Clear();
            if (_scene == null) return;
            _playback.Stop(_catalog);
            _catalog.Stop();
            _scene = null;
            _nextSend = 0f;
            _lastPoses = null;
        }

        internal void Tick(string scene, ushort target, bool capture)
        {
            float now = Time.unscaledTime;
            if (target == ushort.MaxValue && !capture || string.IsNullOrEmpty(scene) || now < _retryAt)
            {
                if (_scene != null) Reset();
                return;
            }
            try
            {
                if (_scene != scene || target != _target)
                {
                    if (Running) Reset();
                    var current = UnityEngine.SceneManagement.SceneManager.GetSceneByName(scene);
                    if (!current.IsValid() || !current.isLoaded) return;
                    _scene = scene;
                    _sceneKey = EnemyFramePacket.Key(scene);
                    _target = target;
                    _catalog.Start(current, capture);
                }
                _catalog.Update();
                if (now >= _nextPrune)
                {
                    _nextPrune = now + 1f;
                    _catalog.Prune();
                }

                if (capture)
                {
                    if (now >= _nextSend)
                    {
                        _nextSend = Mathf.Max(_nextSend + Interval, now + Interval * 0.5f);
                        SendFrame();
                    }
                    else RememberAttacks();
                    return;
                }

                lock (_pending)
                {
                    while (_pending.Count != 0)
                    {
                        var frame = _pending.Dequeue();
                        if (frame.Target == _target && frame.Scene == _sceneKey)
                            _playback.Accept(frame, now - Interval * _pending.Count);
                    }
                }
                _playback.Render(now, _catalog);
            }
            catch (Exception exception)
            {
                _retryAt = now + 5f;
                Reset();
                Modding.Logger.LogWarn("[HKMP.Spectator] Enemy stream suspended: " + exception.Message);
            }
        }

        private static bool Active(EnemyCatalog.Part part) =>
            part.Renderer != null && part.Renderer.enabled && part.Renderer.gameObject.activeInHierarchy &&
            !part.Renderer.forceRenderingOff;

        private void RememberAttacks()
        {
            if (_briefAttacks.Count >= EnemyFramePacket.Limit) return;
            foreach (var part in _catalog.Parts)
            {
                if (!part.Attack || _previousIds.Contains(part.Id) || _briefAttacks.ContainsKey(part.Id) ||
                    !Active(part)) continue;
                _catalog.RefreshCollection(part);
                if (TryCapture(part, out var pose)) _briefAttacks.Add(part.Id, pose);
                if (_briefAttacks.Count == EnemyFramePacket.Limit) break;
            }
        }

        private void SendFrame()
        {
            int count = 0;
            int lineFloats = 0, particles = 0;
            bool truncated = !_catalog.Ready;
            bool prioritize = _catalog.Parts.Count > EnemyFramePacket.Limit;
            _previousIds.Clear();
            for (int pass = 0; pass < (prioritize ? 3 : 1); pass++)
            {
                foreach (var part in _catalog.Parts)
                {
                    if (!Active(part)) continue;
                    if (part.Emitter != null && particles >= EnemyFramePacket.MaxParticles)
                    {
                        truncated = true;
                        continue;
                    }
                    if (prioritize && pass != (part.Renderer.isVisible ? part.Attack ? 0 : 1 : 2)) continue;
                    _catalog.RefreshCollection(part);
                    if (!TryCapture(part, out var pose)) continue;
                    if (count == _poses.Length) { truncated = true; break; }
                    if (lineFloats + (pose.Points?.Length ?? 0) > EnemyFramePacket.MaxLineFloats ||
                        particles + (pose.Particles?.Length ?? 0) > EnemyFramePacket.MaxParticles)
                    {
                        truncated = true;
                        continue;
                    }
                    particles += pose.Particles?.Length ?? 0;
                    lineFloats += pose.Points?.Length ?? 0;
                    _previousIds.Add(part.Id);
                    _poses[count++] = pose;
                }
            }
            foreach (var pair in _briefAttacks)
            {
                if (_previousIds.Contains(pair.Key)) continue;
                var pose = pair.Value;
                if (count == _poses.Length || lineFloats + (pose.Points?.Length ?? 0) > EnemyFramePacket.MaxLineFloats ||
                    particles + (pose.Particles?.Length ?? 0) > EnemyFramePacket.MaxParticles)
                {
                    truncated = true;
                    break;
                }
                particles += pose.Particles?.Length ?? 0;
                lineFloats += pose.Points?.Length ?? 0;
                _poses[count++] = pose;
            }
            _briefAttacks.Clear();
            bool unchanged = _lastPoses?.Length == count && _lastTruncated == truncated && PosesUnchanged(count);
            if (unchanged && Time.unscaledTime < _nextHeartbeat) return;
            _nextHeartbeat = Time.unscaledTime + 0.2f;
            _lastTruncated = truncated;
            if (!unchanged)
            {
                _lastPoses = count == 0 ? Array.Empty<EnemyPose>() : new EnemyPose[count];
                Array.Copy(_poses, _lastPoses, count);
            }
            SpectatorClientAddon.SendEnemyFrame(new EnemyFramePacket
            {
                Scene = _sceneKey, Sequence = ++_sequence, Poses = _lastPoses, Truncated = truncated
            });
        }

        private bool PosesUnchanged(int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (!_poses[i].SameAs(_lastPoses[i])) return false;
            }
            return true;
        }

        private bool TryCapture(EnemyCatalog.Part part, out EnemyPose pose)
        {
            pose = default;
            Color32 tint;
            Vector3 scale;
            if (part.Emitter != null)
            {
                var emitter = part.Emitter;
                if (part.Key == 0 || emitter.particleCount == 0) return false;
                int count = emitter.GetParticles(_particles);
                if (count == 0) return false;
                var main = emitter.main;
                var space = main.simulationSpace == ParticleSystemSimulationSpace.World ? null :
                    main.simulationSpace == ParticleSystemSimulationSpace.Custom ? main.customSimulationSpace :
                    part.Transform;
                pose.Shape = EnemyShape.Particles;
                pose.Particles = new EnemyParticle[count];
                for (int i = 0; i < count; i++)
                {
                    var p = _particles[i];
                    var point = space == null ? p.position : space.TransformPoint(p.position);
                    pose.Particles[i] = new EnemyParticle
                    {
                        X = point.x, Y = point.y, Depth = Quantize(point.z, 100f),
                        Size = Size(p.GetCurrentSize(emitter) * 256f),
                        Angle = (byte)(Mathf.RoundToInt(p.rotation * (256f / 360f)) & 255),
                        Color = Pack(p.GetCurrentColor(emitter))
                    };
                }
                scale = Vector3.one;
                tint = Color.white;
            }
            else if (part.Line != null || part.Trail != null)
            {
                var line = part.Line;
                var trail = part.Trail;
                int length = line != null ? line.positionCount : trail.positionCount;
                if (length < 2 || part.Key == 0) return false;
                int samples = Math.Min(length, 32);
                pose.Shape = EnemyShape.Line;
                pose.Points = new float[2 * samples];
                pose.Width = Size((line != null ? line.startWidth : trail.startWidth) * 256f);
                pose.Height = Size((line != null ? line.endWidth : trail.endWidth) * 256f);
                for (int i = 0; i < samples; i++)
                {
                    int index = i * (length - 1) / (samples - 1);
                    var point = line != null ? line.GetPosition(index) : trail.GetPosition(index);
                    if (line != null && !line.useWorldSpace) point = part.Transform.TransformPoint(point);
                    pose.Points[i * 2] = point.x;
                    pose.Points[i * 2 + 1] = point.y;
                }
                scale = Vector3.one;
                tint = line != null ? line.startColor : trail.startColor;
            }
            else if (part.Mesh != null)
            {
                if (part.Mesh.sharedMesh == null || part.Key == 0) return false;
                pose.Shape = EnemyShape.Mesh;
                scale = Vector3.one;
                tint = Color.white;
            }
            else if (part.Native != null)
            {
                var image = part.Native;
                if (image.sprite == null) return false;
                pose.NativeSprite = true;
                tint = image.color;
                scale = new Vector3(image.flipX ? -1 : 1, image.flipY ? -1 : 1, 1);
            }
            else
            {
                var sprite = part.Sprite;
                if (sprite == null || sprite.Collection == null || sprite.spriteId < 0 ||
                    sprite.spriteId > ushort.MaxValue) return false;
                pose.Sprite = (ushort)sprite.spriteId;
                if (part.Spirit) pose.Shape = EnemyShape.Spirit;
                tint = sprite.color;
                scale = sprite.scale;
                if (sprite is tk2dTiledSprite tiled)
                {
                    pose.Shape = EnemyShape.Tiled;
                    pose.Width = Size(tiled.dimensions.x);
                    pose.Height = Size(tiled.dimensions.y);
                    pose.Anchor = (byte)tiled.anchor;
                }
                else if (sprite is tk2dSlicedSprite sliced)
                {
                    pose.Shape = EnemyShape.Sliced;
                    pose.Width = Size(sliced.dimensions.x);
                    pose.Height = Size(sliced.dimensions.y);
                    pose.Anchor = (byte)sliced.anchor;
                }
                else if (sprite is tk2dClippedSprite clipped)
                {
                    pose.Shape = EnemyShape.Clipped;
                    var rect = clipped.ClipRect;
                    pose.Left = Fraction(rect.x);
                    pose.Bottom = Fraction(rect.y);
                    pose.Width = Fraction(rect.width);
                    pose.Height = Fraction(rect.height);
                }
            }

            var matrix = part.Transform.localToWorldMatrix;
            float sign = matrix.m00 * matrix.m11 - matrix.m10 * matrix.m01 < 0 ? -1 : 1;
            float x = Mathf.Sqrt(matrix.m00 * matrix.m00 + matrix.m10 * matrix.m10);
            float y = Mathf.Sqrt(matrix.m01 * matrix.m01 + matrix.m11 * matrix.m11);
            pose.Id = part.Id;
            pose.Collection = part.Key;
            pose.X = matrix.m03;
            pose.Y = matrix.m13;
            pose.Depth = Quantize(matrix.m23, 100f);
            pose.ScaleX = Quantize(sign * x * scale.x, 256f);
            pose.ScaleY = Quantize(y * scale.y, 256f);
            float angle = Mathf.Atan2(sign * matrix.m10, sign * matrix.m00);
            pose.Angle = (byte)(Mathf.RoundToInt(angle * (128f / Mathf.PI)) & 255);
            pose.Tint = Pack(tint);
            pose.Order = (short)part.Renderer.sortingOrder;
            pose.SortingLayer = part.Renderer.sortingLayerID;
            return pose.Valid;
        }

        private static uint Pack(Color32 tint) => (uint)(tint.r | tint.g << 8 | tint.b << 16 | tint.a << 24);
        private static ushort Size(float value) => (ushort)Mathf.Clamp(Mathf.RoundToInt(value), 1, 65535);
        private static ushort Fraction(float value) => (ushort)Mathf.RoundToInt(Mathf.Clamp01(value) * 65535f);

        private static short Quantize(float value, float factor) =>
            (short)Mathf.Clamp(Mathf.RoundToInt(value * factor), -32767, 32767);
    }
}
