using System.Collections.Generic;
using GlobalEnums;
using Modding;
using HKMP.Spectator.Shared;
using UnityEngine;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HKMP.Spectator.Client
{
    internal sealed class EnemyCatalog
    {
        internal sealed class Part
        {
            internal tk2dBaseSprite Sprite;
            internal SpriteRenderer Native;
            internal MeshFilter Mesh;
            internal LineRenderer Line;
            internal TrailRenderer Trail;
            internal ParticleSystem Emitter;
            internal bool Attack;
            internal bool Spirit;
            internal Transform Transform;
            internal Renderer Renderer;
            internal tk2dSpriteCollectionData Collection;
            internal Sprite Image;
            internal uint Key;
            internal int Id;
            private bool _hidden;

            internal void Hide(bool hide)
            {
                if (Renderer == null || _hidden == hide) return;
                if (hide && Renderer.forceRenderingOff) return;
                Renderer.forceRenderingOff = hide;
                _hidden = hide;
            }
        }

        internal readonly List<Part> Parts = new();
        internal readonly Dictionary<uint, tk2dSpriteCollectionData> Collections = new();
        internal readonly Dictionary<uint, Sprite> Images = new();
        internal readonly Dictionary<uint, Mesh> Meshes = new();
        internal readonly Dictionary<uint, Material> Materials = new();
        private readonly Dictionary<int, Part> _known = new();
        private readonly HashSet<string> _elegyBeams = new();
        private readonly List<GameObject> _roots = new();
        private readonly List<HealthManager> _managers = new();
        private readonly List<DamageHero> _attacks = new();
        private readonly List<Renderer> _renderers = new();
        private readonly HashSet<Transform> _owners = new();
        private readonly Queue<Component> _pending = new();
        private readonly HashSet<Component> _queued = new();
        private Scene _scene;
        private Scene _persistentScene;
        private bool _tracking;
        private bool _capturing;
        private bool _radiance;
        private readonly List<Renderer> _remoteSpirits = new();
        private bool _indexedPrefabs;
        private tk2dSpriteCollectionData[] _prefabs;
        private int _nextPrefab;
        private Sprite[] _nativePrefabs;
        private MeshFilter[] _meshPrefabs;
        private bool _indexedImages, _indexedMeshes, _indexedMaterials;
        private Material[] _materialPrefabs;
        private int _nextMaterial;
        private int _nextImage, _nextMesh;
        internal bool Ready => _roots.Count == 0 && _pending.Count == 0;
        internal int Revision { get; private set; }

        internal void Start(Scene scene, bool capture)
        {
            _capturing = capture;
            _radiance = SpectatorVisionOverride.RadianceGate(scene.name) != null;
            _tracking = true;
            _scene = scene;
            scene.GetRootGameObjects(_roots);
            var hero = HeroController.instance;
            if (hero == null) return;
            AddBeam(hero.grubberFlyBeamPrefabL);
            AddBeam(hero.grubberFlyBeamPrefabR);
            AddBeam(hero.grubberFlyBeamPrefabU);
            AddBeam(hero.grubberFlyBeamPrefabD);
            AddBeam(hero.grubberFlyBeamPrefabL_fury);
            AddBeam(hero.grubberFlyBeamPrefabR_fury);
            AddBeam(hero.grubberFlyBeamPrefabU_fury);
            AddBeam(hero.grubberFlyBeamPrefabD_fury);
        }

        private void AddBeam(GameObject prefab)
        {
            if (prefab != null) _elegyBeams.Add(prefab.name + "(Clone)");
        }

        private bool IsPlayerVisual(Component owner)
        {
            var source = owner.transform;
            var hero = HeroController.instance;
            if (hero != null && source.IsChildOf(hero.transform)) return true;
            if (!(owner is HealthManager))
            {
                for (var current = source; current != null; current = current.parent)
                {
                    int layer = current.gameObject.layer;
                    if (layer == (int)PhysLayers.HERO_ATTACK || layer == (int)PhysLayers.PLAYER)
                        return true;
                }
                if (_elegyBeams.Contains(owner.name)) return true;
            }
            return SpectatorClientAddon.IsRemotePlayerVisual(source);
        }

        internal void Install(Scene persistentScene)
        {
            _persistentScene = persistentScene;
            On.HealthManager.OnEnable += OnEnemyEnabled;
            On.DamageHero.OnEnable += OnAttackEnabled;
            On.EnemyBullet.OnEnable += OnBulletEnabled;
            On.tk2dSpriteAnimator.OnEnable += OnAnimatorEnabled;
            ModHooks.ObjectPoolSpawnHook += OnSpawn;
        }

        internal void Dispose()
        {
            On.HealthManager.OnEnable -= OnEnemyEnabled;
            On.DamageHero.OnEnable -= OnAttackEnabled;
            On.EnemyBullet.OnEnable -= OnBulletEnabled;
            On.tk2dSpriteAnimator.OnEnable -= OnAnimatorEnabled;
            ModHooks.ObjectPoolSpawnHook -= OnSpawn;
        }

        private void OnEnemyEnabled(On.HealthManager.orig_OnEnable orig, HealthManager self)
        {
            orig(self);
            if (_tracking) Queue(self);
        }

        private void OnAttackEnabled(On.DamageHero.orig_OnEnable orig, DamageHero self)
        {
            orig(self);
            if (_tracking) Queue(self);
        }

        private void OnBulletEnabled(On.EnemyBullet.orig_OnEnable orig, EnemyBullet self)
        {
            orig(self);
            if (_tracking) Queue(self);
        }

        private static bool IsCombatLayer(int layer) =>
            layer == (int)PhysLayers.PROJECTILES || layer == (int)PhysLayers.ENEMY_ATTACK ||
            layer == (int)PhysLayers.ENEMIES || layer == (int)PhysLayers.DAMAGE_ALL;

        private void OnAnimatorEnabled(On.tk2dSpriteAnimator.orig_OnEnable orig, tk2dSpriteAnimator self)
        {
            orig(self);
            if (!_tracking || !IsTracked(self)) return;
            if (!_capturing && self.gameObject.layer == (int)PhysLayers.HERO_ATTACK && IsSpirit(self.name))
            {
                var renderer = self.GetComponent<Renderer>();
                if (renderer != null && !_remoteSpirits.Contains(renderer)) _remoteSpirits.Add(renderer);
                return;
            }
            var root = self.transform;
            for (var current = root; current != null; current = current.parent)
            {
                if (!_owners.Contains(current) && !IsCombatLayer(current.gameObject.layer)) continue;
                Queue(root);
                return;
            }
            if (self.GetComponentInChildren<DamageHero>(true) != null) Queue(root);
        }

        private static bool IsSpirit(string name) =>
            name == "Fireball(Clone)" || name == "Fireball2 Spiral(Clone)" ||
            name == "Fireball" || name == "Fireball2 Spiral";

        internal bool HasVisibleSpirit(in EnemyPose pose)
        {
            foreach (var renderer in _remoteSpirits)
            {
                if (renderer == null || !renderer.enabled || renderer.forceRenderingOff ||
                    !renderer.gameObject.activeInHierarchy) continue;
                var position = renderer.transform.position;
                if (Mathf.Abs(position.y - pose.Y) > 1f || Mathf.Abs(position.x - pose.X) > 7f) continue;
                var sprite = renderer.GetComponent<tk2dBaseSprite>();
                if (sprite != null && sprite.Collection != null && sprite.color.a > 0f &&
                    CollectionKey(sprite.Collection) == pose.Collection) return true;
            }
            return false;
        }

        private GameObject OnSpawn(GameObject obj)
        {
            if (!_tracking || obj == null || !IsTracked(obj.transform)) return obj;
            if (_capturing && obj.layer == (int)PhysLayers.HERO_ATTACK && IsSpirit(obj.name))
            {
                Register(obj.GetComponent<Renderer>(), true, true);
                return obj;
            }
            if (IsCombatLayer(obj.layer) || obj.GetComponentInChildren<DamageHero>(true) != null ||
                obj.GetComponentInChildren<EnemyBullet>(true) != null)
                Queue(obj.transform);
            return obj;
        }

        private bool IsTracked(Component item)
        {
            if (item == null) return false;
            Scene scene = item.gameObject.scene;
            return scene == _scene || scene == _persistentScene;
        }

        private void Queue(Component item)
        {
            if (!IsTracked(item)) return;
            if (_queued.Add(item)) _pending.Enqueue(item);
        }

        internal void Stop()
        {
            _tracking = _indexedPrefabs = false;
            _prefabs = null;
            _indexedImages = _indexedMeshes = _indexedMaterials = false;
            _materialPrefabs = null;
            _nextMaterial = 0;
            _nativePrefabs = null;
            _meshPrefabs = null;
            _nextImage = _nextMesh = _nextPrefab = 0;
            foreach (var part in Parts) part.Hide(false);
            Parts.Clear();
            Collections.Clear();
            Images.Clear();
            Meshes.Clear();
            Materials.Clear();
            _owners.Clear();
            _roots.Clear();
            _known.Clear();
            _elegyBeams.Clear();
            _remoteSpirits.Clear();
            _pending.Clear();
            _queued.Clear();
            _managers.Clear();
            _attacks.Clear();
            _renderers.Clear();
        }

        internal void Update()
        {
            bool indexing = _prefabs != null || _nativePrefabs != null || _meshPrefabs != null || _materialPrefabs != null;
            if (Ready && !indexing) return;
            long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 2500;
            if (indexing) ScanPrefabs(Ready ? until : until - Stopwatch.Frequency / 5000);
            if (Ready) return;
            do
            {
                if (_pending.Count != 0)
                {
                    var item = _pending.Dequeue();
                    _queued.Remove(item);
                    Register(item);
                }
                else
                {
                    int index = _roots.Count - 1;
                    var root = _roots[index];
                    _roots.RemoveAt(index);
                    if (root == null) continue;
                    root.GetComponentsInChildren(true, _managers);
                    foreach (var manager in _managers) Queue(manager);
                    _managers.Clear();
                    root.GetComponentsInChildren(true, _attacks);
                    foreach (var attack in _attacks) Queue(attack);
                    _attacks.Clear();
                    root.GetComponentsInChildren(true, _renderers);
                    foreach (var renderer in _renderers)
                        if (renderer != null && IsCombatLayer(renderer.gameObject.layer)) Queue(renderer);
                    _renderers.Clear();
                }
            } while (!Ready && Stopwatch.GetTimestamp() < until);
        }

        private void Register(Component owner)
        {
            if (!IsTracked(owner) || IsPlayerVisual(owner)) return;
            var root = owner.transform;
            bool attack = !(owner is HealthManager);
            if (owner is DamageHero || owner is EnemyBullet)
            {
                for (var parent = root.parent; parent != null; parent = parent.parent)
                {
                    if (_owners.Contains(parent) || parent.GetComponent<HealthManager>() != null) break;
                    if (parent.GetComponent<Renderer>() == null && !IsCombatLayer(parent.gameObject.layer) &&
                        parent.GetComponent<PlayMakerFSM>() == null)
                    {
                        if (root == owner.transform && parent.childCount <= 12 &&
                            parent.GetComponentInChildren<tk2dSpriteAnimator>(true) != null)
                            root = parent;
                        break;
                    }
                    root = parent;
                }
            }
            _owners.Add(root);
            if (owner is Renderer single)
            {
                Register(single, attack);
                return;
            }
            root.GetComponentsInChildren(true, _renderers);
            foreach (var renderer in _renderers) Register(renderer, attack);
            _renderers.Clear();
        }

        private void Register(Renderer renderer, bool attack, bool spirit = false)
        {
            if (renderer == null) return;
            if (_radiance && SpectatorVisionOverride.IsRadianceCurtain(renderer.transform)) return;
            if (_known.TryGetValue(renderer.GetInstanceID(), out var known))
            {
                known.Attack |= attack;
                known.Spirit |= spirit;
                return;
            }
            var sprite = renderer.GetComponent<tk2dBaseSprite>();
            if (sprite is SpectatorSprite) return;
            var image = renderer as SpriteRenderer;
            var line = renderer as LineRenderer;
            var trail = renderer as TrailRenderer;
            var emitter = renderer is ParticleSystemRenderer ? renderer.GetComponent<ParticleSystem>() : null;
            var mesh = sprite == null && renderer is MeshRenderer ? renderer.GetComponent<MeshFilter>() : null;
            if (sprite == null && image == null && mesh == null && line == null &&
                trail == null && emitter == null) return;
            var part = new Part
            {
                Sprite = sprite, Native = image, Mesh = mesh, Line = line,
                Renderer = renderer, Transform = renderer.transform, Trail = trail, Emitter = emitter,
                Spirit = spirit,
                Attack = attack || IsCombatLayer(renderer.gameObject.layer) &&
                    renderer.gameObject.layer != (int)PhysLayers.ENEMIES,
                Id = renderer.GetInstanceID()
            };
            _known.Add(part.Id, part);
            RefreshCollection(part);
            Parts.Add(part);
            Revision++;
        }

        private static uint ImageKey(Sprite image) =>
            EnemyFramePacket.Key("sprite|" + image.texture.name + "|" + image.name);

        private static uint MaterialKey(Material material) =>
            EnemyFramePacket.Key("fx|" + material.name.Replace(" (Instance)", "") + "|" +
                                 (material.mainTexture == null ? "" : material.mainTexture.name));

        private static uint MeshKey(Mesh mesh, Material material) =>
            EnemyFramePacket.Key("mesh|" + mesh.name + "|" + material.name.Replace(" (Instance)", ""));

        private static uint CollectionKey(tk2dSpriteCollectionData data)
        {
            string name = string.IsNullOrEmpty(data.spriteCollectionName) ? data.name : data.spriteCollectionName;
            return EnemyFramePacket.Key(data.spriteCollectionGUID + "|" + name);
        }

        internal void IndexPrefabCollections()
        {
            if (_indexedPrefabs) return;
            _indexedPrefabs = true;
            _prefabs = Resources.FindObjectsOfTypeAll<tk2dSpriteCollectionData>();
        }

        internal void IndexImages()
        {
            if (_indexedImages) return;
            _indexedImages = true;
            _nativePrefabs = Resources.FindObjectsOfTypeAll<Sprite>();
        }

        internal void IndexMaterials()
        {
            if (_indexedMaterials) return;
            _indexedMaterials = true;
            _materialPrefabs = Resources.FindObjectsOfTypeAll<Material>();
        }

        internal void IndexMeshes()
        {
            if (_indexedMeshes) return;
            _indexedMeshes = true;
            _meshPrefabs = Resources.FindObjectsOfTypeAll<MeshFilter>();
        }

        private void ScanPrefabs(long until)
        {
            while (_prefabs != null && _nextPrefab < _prefabs.Length)
            {
                var data = _prefabs[_nextPrefab++];
                if (data != null && data.spriteDefinitions != null && data.spriteDefinitions.Length != 0)
                {
                    uint key = CollectionKey(data);
                    if (!Collections.TryGetValue(key, out var previous) || previous == null)
                        Collections[key] = data;
                }
                if ((_nextPrefab & 15) == 0 && Stopwatch.GetTimestamp() >= until) return;
            }
            _prefabs = null;
            while (_nativePrefabs != null && _nextImage < _nativePrefabs.Length)
            {
                var image = _nativePrefabs[_nextImage++];
                if (image != null && image.texture != null) Images[ImageKey(image)] = image;
                if ((_nextImage & 15) == 0 && Stopwatch.GetTimestamp() >= until) return;
            }
            _nativePrefabs = null;
            while (_meshPrefabs != null && _nextMesh < _meshPrefabs.Length)
            {
                var filter = _meshPrefabs[_nextMesh++];
                if (filter != null && filter.sharedMesh != null && filter.GetComponent<tk2dBaseSprite>() == null)
                {
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (renderer != null && renderer.sharedMaterial != null)
                        CacheMesh(filter.sharedMesh, renderer.sharedMaterial);
                }
                if ((_nextMesh & 15) == 0 && Stopwatch.GetTimestamp() >= until) return;
            }
            _meshPrefabs = null;
            while (_materialPrefabs != null && _nextMaterial < _materialPrefabs.Length)
            {
                var material = _materialPrefabs[_nextMaterial++];
                if (material != null && material.HasProperty("_MainTex"))
                    Materials[MaterialKey(material)] = material;
                if ((_nextMaterial & 15) == 0 && Stopwatch.GetTimestamp() >= until) return;
            }
            _materialPrefabs = null;
            Revision++;
        }

        private uint CacheMesh(Mesh mesh, Material material)
        {
            uint key = MeshKey(mesh, material);
            Meshes[key] = mesh;
            Materials[key] = material;
            return key;
        }

        internal void RefreshCollection(Part part)
        {
            if (part.Native != null)
            {
                Sprite image = part.Native.sprite;
                if (image == null || image == part.Image) return;
                part.Image = image;
                part.Key = ImageKey(image);
                Images[part.Key] = image;
                return;
            }
            if (part.Line != null || part.Trail != null || part.Mesh != null || part.Emitter != null)
            {
                var material = part.Renderer.sharedMaterial;
                if (material == null) return;
                if (part.Mesh == null)
                {
                    if (part.Key == 0) part.Key = MaterialKey(material);
                    Materials[part.Key] = material;
                }
                else if (part.Mesh.sharedMesh != null && (part.Key == 0 ||
                         !Meshes.TryGetValue(part.Key, out var mesh) || mesh != part.Mesh.sharedMesh))
                    part.Key = CacheMesh(part.Mesh.sharedMesh, material);
                return;
            }
            if (part.Sprite == null) return;
            var data = part.Sprite.Collection;
            if (data == null || data == part.Collection) return;
            part.Collection = data;
            part.Key = CollectionKey(data);
            Collections[part.Key] = data;
        }

        internal void Prune()
        {
            _owners.RemoveWhere(owner => owner == null);
            _remoteSpirits.RemoveAll(renderer => renderer == null);
            for (int i = Parts.Count - 1; i >= 0; i--)
            {
                var part = Parts[i];
                if (part.Renderer != null && (part.Sprite != null || part.Native != null || part.Line != null || part.Mesh != null)) continue;
                part.Hide(false);
                _known.Remove(part.Id);
                Parts.RemoveAt(i);
                Revision++;
            }
        }
    }
}
