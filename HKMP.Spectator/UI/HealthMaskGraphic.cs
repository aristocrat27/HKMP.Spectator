using UnityEngine;
using UnityEngine.UI;

namespace HKMP.Spectator.Client
{
    internal sealed class HealthMaskAtlas
    {
        private GameObject _canvas;
        public tk2dSpriteDefinition Full { get; private set; }
        public tk2dSpriteDefinition Empty { get; private set; }
        public tk2dSpriteDefinition Blue { get; private set; }
        public tk2dSpriteDefinition Joni { get; private set; }

        public void Resolve()
        {
            var cameras = GameCameras.instance;
            if (cameras == null) return;
            var root = cameras.hudCamera != null ? cameras.hudCamera.gameObject : cameras.hudCanvas;
            if (root == null || _canvas == root) return;
            _canvas = root;
            Full = Empty = Blue = Joni = null;
            ReadHud(root);
            if (cameras.hudCanvas != null && !cameras.hudCanvas.transform.IsChildOf(root.transform))
                ReadHud(cameras.hudCanvas);
            if (Full == null || Blue == null || Empty == null)
            {
                foreach (var atlas in Resources.FindObjectsOfTypeAll<tk2dSpriteCollectionData>())
                {
                    if (atlas == null || atlas.spriteDefinitions == null) continue;
                    foreach (var def in atlas.spriteDefinitions)
                    {
                        if (def == null || def.name != "health_backboard") continue;
                        ReadAtlas(atlas.inst);
                        break;
                    }
                    if (Full != null && Blue != null && Empty != null) break;
                }
            }
            Empty ??= Full;
            Joni ??= Blue;
        }

        private void ReadHud(GameObject root)
        {
            foreach (var animator in root.GetComponentsInChildren<tk2dSpriteAnimator>(true))
            {
                var library = animator.Library;
                if (library == null) continue;
                Full ??= FirstFrame(library, "Health Idle");
                Empty ??= FirstFrame(library, "Health Empty");
                Blue ??= FirstFrame(library, "Blue Idle");
                if (Full != null && Empty != null && Blue != null) break;
            }
            foreach (var sprite in root.GetComponentsInChildren<tk2dBaseSprite>(true))
            {
                ReadAtlas(sprite.Collection);
                if (Full != null && Empty != null && Blue != null && Joni != null) break;
            }
        }

        private void ReadAtlas(tk2dSpriteCollectionData atlas)
        {
            if (atlas == null || atlas.spriteDefinitions == null) return;
            var backboard = atlas.GetSpriteDefinition("health_backboard");
            if (backboard == null) return;
            Full ??= atlas.GetSpriteDefinition("idle_v020000");
            Empty ??= backboard;
            Blue ??= atlas.GetSpriteDefinition("idle0000");
            Joni ??= atlas.GetSpriteDefinition("blue_health_display_joni");
        }

        private static tk2dSpriteDefinition FirstFrame(tk2dSpriteAnimation library, string name)
        {
            var frames = library.GetClipByName(name)?.frames;
            if (frames == null || frames.Length == 0) return null;
            var frame = frames[0];
            if (frame?.spriteCollection == null) return null;
            var atlas = frame.spriteCollection.inst;
            return atlas != null && atlas.IsValidSpriteId(frame.spriteId)
                ? atlas.spriteDefinitions[frame.spriteId] : null;
        }
    }

    internal sealed class HealthMaskGraphic : MaskableGraphic
    {
        private tk2dSpriteDefinition _frame;
        private tk2dSpriteDefinition _reference;
        public override Texture mainTexture
        {
            get
            {
                var source = _frame?.materialInst;
                if (source == null) source = _frame?.material;
                return source == null ? null : source.mainTexture;
            }
        }

        internal static HealthMaskGraphic Attach(Transform parent)
        {
            var root = new GameObject("Mask", typeof(RectTransform), typeof(CanvasRenderer));
            var rect = (RectTransform)root.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var graphic = root.AddComponent<HealthMaskGraphic>();
            graphic.raycastTarget = false;
            return graphic;
        }

        internal void Set(tk2dSpriteDefinition frame, tk2dSpriteDefinition reference, Color tint)
        {
            color = tint;
            if (_frame == frame && _reference == reference) return;
            _reference = reference;
            _frame = frame;
            SetAllDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var points = _frame?.positions;
            if (points == null || points.Length == 0 || _frame.uvs == null ||
                _frame.uvs.Length != points.Length || _frame.indices == null || mainTexture == null) return;
            var reference = _reference?.positions;
            if (reference == null || reference.Length == 0) reference = points;
            var bounds = new Bounds(reference[0], Vector3.zero);
            foreach (var point in reference) bounds.Encapsulate(point);
            var rect = GetPixelAdjustedRect();
            if (bounds.size.x <= 0f || bounds.size.y <= 0f) return;
            float scale = Mathf.Min(rect.width / bounds.size.x, rect.height / bounds.size.y);
            for (int i = 0; i < points.Length; i++)
            {
                Vector2 p = points[i] - bounds.center;
                mesh.AddVert(rect.center + p * scale, color, _frame.uvs[i]);
            }
            var indices = _frame.indices;
            for (int i = 0; i + 2 < indices.Length; i += 3)
                mesh.AddTriangle(indices[i], indices[i + 1], indices[i + 2]);
        }
    }
}
