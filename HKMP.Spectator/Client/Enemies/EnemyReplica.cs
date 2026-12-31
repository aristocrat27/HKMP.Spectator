using HKMP.Spectator.Shared;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed class SpectatorSprite : tk2dSprite
    {
        protected override void CreateCollider() { }
        protected override void UpdateCollider() { }
    }

    internal sealed class EnemyReplica
    {
        internal readonly GameObject Root;
        private readonly Transform _transform;
        private readonly Renderer _renderer;
        private readonly tk2dBaseSprite _sprite;
        private readonly MeshFilter _filter;
        private readonly LineRenderer _line;
        private Material _lineFallback;
        private readonly ParticleSystem _emitter;
        private readonly ParticleSystem.Particle[] _particles;
        private readonly SpriteRenderer _image;
        private Vector3 _from, _to;
        private float _angle, _turn;
        private bool _moving;
        internal bool Used;
        internal EnemyShape Shape { get; }

        internal EnemyReplica(EnemyShape shape, tk2dSpriteCollectionData data, ushort spriteId)
        {
            Shape = shape;
            Root = new GameObject("[HKMP.Spectator] Enemy");
            _transform = Root.transform;
            try
            {
                switch (shape)
                {
                    case EnemyShape.Native:
                        _image = Root.AddComponent<SpriteRenderer>();
                        break;
                    case EnemyShape.Mesh:
                        _filter = Root.AddComponent<MeshFilter>();
                        Root.AddComponent<MeshRenderer>();
                        break;
                    case EnemyShape.Particles:
                        _emitter = Root.AddComponent<ParticleSystem>();
                        _emitter.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        var main = _emitter.main;
                        main.playOnAwake = false;
                        main.simulationSpace = ParticleSystemSimulationSpace.World;
                        main.scalingMode = ParticleSystemScalingMode.Shape;
                        main.maxParticles = EnemyFramePacket.PerEmitter;
                        var emission = _emitter.emission;
                        emission.enabled = false;
                        _particles = new ParticleSystem.Particle[EnemyFramePacket.PerEmitter];
                        break;
                    case EnemyShape.Line:
                        _line = Root.AddComponent<LineRenderer>();
                        _line.useWorldSpace = true;
                        break;
                    case EnemyShape.Tiled:
                        _sprite = tk2dBaseSprite.AddComponent<tk2dTiledSprite>(Root, data, spriteId);
                        ((tk2dTiledSprite)_sprite).CreateBoxCollider = false;
                        break;
                    case EnemyShape.Sliced:
                        _sprite = tk2dBaseSprite.AddComponent<tk2dSlicedSprite>(Root, data, spriteId);
                        ((tk2dSlicedSprite)_sprite).CreateBoxCollider = false;
                        break;
                    case EnemyShape.Clipped:
                        _sprite = tk2dBaseSprite.AddComponent<tk2dClippedSprite>(Root, data, spriteId);
                        ((tk2dClippedSprite)_sprite).CreateBoxCollider = false;
                        break;
                    default:
                        _sprite = tk2dBaseSprite.AddComponent<SpectatorSprite>(Root, data, spriteId);
                        break;
                }
                _renderer = Root.GetComponent<Renderer>();
            }
            catch
            {
                Object.Destroy(Root);
                throw;
            }
        }

        internal void Dispose()
        {
            if (_lineFallback != null) Object.Destroy(_lineFallback);
            if (Root == null) return;
            Root.SetActive(false);
            Object.Destroy(Root);
        }

        internal void Set(in EnemyPose pose, tk2dSpriteCollectionData data, Sprite image, EnemyCatalog catalog)
        {
            Used = true;
            var tint = Unpack(pose.Tint);
            if (_emitter != null)
            {
                if (!Root.activeSelf) Root.SetActive(true);
                _renderer.sharedMaterial = catalog.Materials[pose.Collection];
                for (int i = 0; i < pose.Particles.Length; i++)
                {
                    var p = pose.Particles[i];
                    _particles[i] = new ParticleSystem.Particle
                    {
                        position = new Vector3(p.X, p.Y, p.Depth / 100f),
                        startColor = Unpack(p.Color),
                        startSize = p.Size / 256f,
                        rotation = p.Angle * (360f / 256f),
                        startLifetime = 1f,
                        remainingLifetime = 1f
                    };
                }
                if (!_emitter.isPaused)
                {
                    _emitter.Play(false);
                    _emitter.Pause(false);
                }
                _emitter.SetParticles(_particles, pose.Particles.Length);
            }
            else if (_line != null)
            {
                if (!catalog.Materials.TryGetValue(pose.Collection, out var material) || material == null)
                {
                    if (_lineFallback == null) _lineFallback = new Material(Shader.Find("Sprites/Default"));
                    material = _lineFallback;
                }
                _line.sharedMaterial = material;
                _line.positionCount = pose.Points.Length / 2;
                for (int i = 0; i < _line.positionCount; i++)
                    _line.SetPosition(i, new Vector3(pose.Points[i * 2], pose.Points[i * 2 + 1], pose.Depth / 100f));
                _line.startWidth = pose.Width / 256f;
                _line.endWidth = pose.Height / 256f;
                _line.startColor = _line.endColor = tint;
            }
            else if (_filter != null)
            {
                _filter.sharedMesh = catalog.Meshes[pose.Collection];
                _renderer.sharedMaterial = catalog.Materials[pose.Collection];
            }
            else if (_image != null)
            {
                if (_image.sprite != image) _image.sprite = image;
                if (_image.color != (Color)tint) _image.color = tint;
            }
            else
            {
                if (_sprite.Collection != data || _sprite.spriteId != pose.Sprite) _sprite.SetSprite(data, pose.Sprite);
                if (_sprite.color != (Color)tint) _sprite.color = tint;
                if (_sprite is tk2dTiledSprite tiled)
                {
                    tiled.anchor = (tk2dBaseSprite.Anchor)pose.Anchor;
                    tiled.dimensions = new Vector2(pose.Width, pose.Height);
                }
                else if (_sprite is tk2dSlicedSprite sliced)
                {
                    sliced.anchor = (tk2dBaseSprite.Anchor)pose.Anchor;
                    sliced.dimensions = new Vector2(pose.Width, pose.Height);
                }
                else if (_sprite is tk2dClippedSprite clipped)
                    clipped.ClipRect = new Rect(pose.Left / 65535f, pose.Bottom / 65535f,
                        pose.Width / 65535f, pose.Height / 65535f);
            }
            if (_renderer.sortingLayerID != pose.SortingLayer) _renderer.sortingLayerID = pose.SortingLayer;
            if (_renderer.sortingOrder != pose.Order) _renderer.sortingOrder = pose.Order;
            _from = _to = new Vector3(pose.X, pose.Y, pose.Depth / 100f);
            _angle = pose.Angle * (360f / 256f);
            _turn = 0;
            _moving = false;
            var scale = new Vector3(pose.ScaleX / 256f, pose.ScaleY / 256f, 1f);
            if (_transform.localScale != scale) _transform.localScale = scale;
            _transform.SetPositionAndRotation(_from, Quaternion.Euler(0, 0, _angle));
            if (!Root.activeSelf) Root.SetActive(true);
        }

        private static Color32 Unpack(uint tint) =>
            new Color32((byte)tint, (byte)(tint >> 8), (byte)(tint >> 16), (byte)(tint >> 24));

        internal void Aim(in EnemyPose pose)
        {
            if (pose.Shape != Shape || _line != null || _emitter != null) return;
            var destination = new Vector3(pose.X, pose.Y, pose.Depth / 100f);
            if ((destination - _from).sqrMagnitude > 64f) return;
            _to = destination;
            float angle = Mathf.DeltaAngle(_angle, pose.Angle * (360f / 256f));
            _turn = Mathf.Abs(angle) < 120f ? angle : 0f;
            _moving = _from != _to || _turn != 0;
        }

        internal void Render(float progress)
        {
            if (!_moving || _transform == null) return;
            var position = Vector3.LerpUnclamped(_from, _to, progress);
            if (_turn == 0) _transform.position = position;
            else _transform.SetPositionAndRotation(position, Quaternion.Euler(0, 0, _angle + progress * _turn));
        }
    }
}
