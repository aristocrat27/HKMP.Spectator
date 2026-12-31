using System.Collections.Generic;
using HKMP.Spectator.Shared;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed class EnemyPlayback
    {
        private readonly EnemyTimeline _timeline = new();
        private readonly List<EnemyReplica> _pool = new();
        private readonly Dictionary<EnemyShape, Stack<EnemyReplica>> _available = new();
        private readonly Dictionary<int, EnemyReplica> _byId = new();
        private readonly HashSet<uint> _visibleCollections = new();
        private EnemyFramePacket _shown, _destination;
        private int _revision;

        internal void Accept(EnemyFramePacket packet, float now) => _timeline.Push(packet, now);

        internal void Render(float now, EnemyCatalog catalog)
        {
            float progress = _timeline.Advance(now);
            var current = _timeline.Current;
            if (current == null)
            {
                if (_shown != null) Stop(catalog);
                return;
            }

            if (_shown != current || _revision != catalog.Revision)
            {
                Apply(current, catalog);
                _revision = catalog.Revision;
                _shown = current;
                _destination = null;
            }

            var next = _timeline.Next;
            if (next == null) return;
            if (_destination != next)
            {
                foreach (var pose in next.Poses)
                    if (_byId.TryGetValue(pose.Id, out var replica)) replica.Aim(pose);
                _destination = next;
            }
            foreach (var entry in _pool)
                if (entry.Used) entry.Render(progress);
        }

        private void Apply(EnemyFramePacket frame, EnemyCatalog catalog)
        {
            foreach (var stack in _available.Values) stack.Clear();
            for (int i = _pool.Count - 1; i >= 0; i--)
            {
                var entry = _pool[i];
                if (entry.Root == null)
                {
                    entry.Dispose();
                    _pool.RemoveAt(i);
                    continue;
                }
                entry.Used = false;
                _available[entry.Shape].Push(entry);
            }
            _visibleCollections.Clear();
            _byId.Clear();
            bool complete = !frame.Truncated;
            foreach (var pose in frame.Poses)
            {
                if (pose.Shape == EnemyShape.Spirit && catalog.HasVisibleSpirit(pose)) continue;
                Sprite image = null;
                tk2dSpriteCollectionData data = null;
                if (pose.NativeSprite)
                {
                    if (!catalog.Images.TryGetValue(pose.Collection, out image) || image == null)
                    {
                        catalog.IndexImages();
                        complete = false;
                        continue;
                    }
                }
                else if (pose.Shape == EnemyShape.Mesh)
                {
                    if (!catalog.Meshes.TryGetValue(pose.Collection, out var mesh) || mesh == null ||
                        !catalog.Materials.TryGetValue(pose.Collection, out var material) || material == null)
                    {
                        catalog.IndexMeshes();
                        complete = false;
                        continue;
                    }
                }
                else if (pose.Shape == EnemyShape.Particles || pose.Shape == EnemyShape.Line)
                {
                    if (!catalog.Materials.TryGetValue(pose.Collection, out var fx) || fx == null)
                    {
                        catalog.IndexMaterials();
                        if (pose.Shape == EnemyShape.Particles)
                        {
                            complete = false;
                            continue;
                        }
                    }
                }
                else if (!catalog.Collections.TryGetValue(pose.Collection, out data) || data == null ||
                          !data.IsValidSpriteId(pose.Sprite))
                {
                    catalog.IndexPrefabCollections();
                    complete = false;
                    continue;
                }

                var replica = Rent(pose, data);
                replica.Set(pose, data, image, catalog);
                _byId[pose.Id] = replica;
                _visibleCollections.Add(pose.Collection);
            }

            foreach (var entry in _pool)
                if (!entry.Used && entry.Root != null && entry.Root.activeSelf) entry.Root.SetActive(false);

            foreach (var part in catalog.Parts)
            {
                if (!complete) catalog.RefreshCollection(part);
                part.Hide(complete || _visibleCollections.Contains(part.Key));
            }
        }

        private EnemyReplica Rent(in EnemyPose pose, tk2dSpriteCollectionData data)
        {
            if (!_available.TryGetValue(pose.Shape, out var available))
                _available[pose.Shape] = available = new Stack<EnemyReplica>();
            if (available.Count != 0) return available.Pop();
            var replica = new EnemyReplica(pose.Shape, data, pose.Sprite);
            _pool.Add(replica);
            return replica;
        }

        internal void Stop(EnemyCatalog catalog)
        {
            _timeline.Reset();
            _shown = _destination = null;
            foreach (var part in catalog.Parts) part.Hide(false);
            foreach (var entry in _pool) entry.Dispose();
            _available.Clear();
            _pool.Clear();
            _byId.Clear();
            _visibleCollections.Clear();
        }
    }
}
