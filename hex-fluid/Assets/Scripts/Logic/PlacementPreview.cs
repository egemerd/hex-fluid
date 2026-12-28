using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HexFluid
{
    /// <summary>
    /// Placement feedback while an item is armed for building:
    ///   - Ghost: a see-through copy of the item sits on the edge a click would place it
    ///     on (every edge it would cover, e.g. both ends of a tunnel). Green = it fits,
    ///     red = taken / forbidden / off the board.
    ///   - Tile lift: the hovered hex stops rising while you build, so you can see
    ///     where the item goes (HexTileHover keeps tracking the hover, it just doesn't lift).
    ///
    /// Fully optional: put it on the board object (everything is found automatically).
    /// Remove it, or untick either feature, and the game plays exactly as before.
    /// The ghost uses the same edge picking and pose as the real placement
    /// (EdgeItemPlacer.TryGetTargetUnderMouse + ItemPlacementSystem.GetItemPose).
    /// </summary>
    public class PlacementPreview : MonoBehaviour
    {
        [Header("References (auto-found if empty)")]
        public EdgeItemPlacer placer;
        public ItemPlacementSystem items;
        public HexTileHover tileHover;

        [Header("Ghost")]
        [Tooltip("Show a see-through copy of the armed item where it would be placed.")]
        public bool showGhost = true;

        [Tooltip("Material for the ghost. Its colour is replaced by the tints below. Empty = a transparent URP Unlit material made at runtime (assign one if the ghost is missing in a build).")]
        public Material ghostMaterial;

        [Tooltip("Ghost colour when the item fits there (alpha = see-through).")]
        public Color validColor = new Color(0.35f, 1f, 0.45f, 0.45f);

        [Tooltip("Ghost colour when it can't go there (taken, forbidden, off the board).")]
        public Color invalidColor = new Color(1f, 0.25f, 0.25f, 0.45f);

        [Tooltip("Show the ghost even where the item can't go (in red). Off = only where it fits.")]
        public bool showInvalid = true;

        [Tooltip("Extra height above the real placement, so the ghost doesn't z-fight with the board.")]
        public float ghostLift = 0.01f;

        [Header("Tile lift")]
        [Tooltip("While an item is armed, the hovered hex doesn't rise.")]
        public bool suppressTileLiftWhileBuilding = true;

        private class Ghost
        {
            public GameObject go;
            public Renderer[] renderers;
        }

        private readonly Dictionary<ItemDefinition, List<Ghost>> _ghosts = new Dictionary<ItemDefinition, List<Ghost>>();
        private readonly List<EdgePair> _footprint = new List<EdgePair>();
        private readonly List<Ghost> _shown = new List<Ghost>();
        private Transform _root;
        private Material _validMat, _invalidMat;
        private bool _suppressing;

        private void Awake()
        {
            if (placer == null) placer = FindFirstObjectByType<EdgeItemPlacer>();
            if (items == null) items = FindFirstObjectByType<ItemPlacementSystem>();
            if (tileHover == null) tileHover = FindFirstObjectByType<HexTileHover>();
        }

        private void OnEnable()
        {
            if (items != null && items.board != null) items.board.LevelLoaded += OnLevelLoaded;
        }

        private void OnDisable()
        {
            if (items != null && items.board != null) items.board.LevelLoaded -= OnLevelLoaded;
            SetSuppress(false);
            HideAll();
        }

        // A new level may have a different hex size: rebuild the ghosts on demand.
        private void OnLevelLoaded(LevelData level)
        {
            HideAll();
            foreach (var list in _ghosts.Values)
                foreach (var g in list)
                    if (g.go != null) Destroy(g.go);
            _ghosts.Clear();
        }

        private void OnDestroy()
        {
            if (_root != null) Destroy(_root.gameObject);
            if (_validMat != null) Destroy(_validMat);
            if (_invalidMat != null) Destroy(_invalidMat);
        }

        private void LateUpdate()
        {
            bool building = placer != null && placer.Selected != null;
            SetSuppress(suppressTileLiftWhileBuilding && building);

            ItemDefinition def = null;
            HexCoord a = default, b = default;
            bool show = showGhost && building && items != null && !placer.InputOff;
            // A tutorial asks for one edge: the ghost waits there, to show where to click.
            if (show && placer.HasOnlyEdge) { def = placer.Selected; a = placer.OnlyA; b = placer.OnlyB; }
            else if (show) show = placer.TryGetTargetUnderMouse(out def, out a, out b);
            if (!show)
            {
                HideAll();
                return;
            }

            bool valid = items.CanPlace(def, a, b);
            if (!valid && !showInvalid) { HideAll(); return; }

            _footprint.Clear();
            items.GetFootprint(def, a, b, _footprint);
            if (_footprint.Count == 0) { HideAll(); return; }

            var pool = GetPool(def, _footprint.Count);
            HideAll();
            Material mat = valid ? ValidMat : InvalidMat;
            Vector3 up = items.ViewRoot.up * ghostLift;

            for (int i = 0; i < _footprint.Count; i++)
            {
                var g = pool[i];
                if (g.go == null) continue;
                items.GetItemPose(def, _footprint[i].from, _footprint[i].to, out var pos, out var rot);
                g.go.transform.SetPositionAndRotation(pos + up, rot);
                SetMaterial(g, mat);
                g.go.SetActive(true);
                _shown.Add(g);
            }
        }

        private void SetSuppress(bool on)
        {
            if (on == _suppressing || tileHover == null) return;
            _suppressing = on;
            tileHover.SetLiftSuppressed(this, on);
        }

        private void HideAll()
        {
            foreach (var g in _shown)
                if (g.go != null) g.go.SetActive(false);
            _shown.Clear();
        }

        // ---- Ghost models -------------------------------------------------------

        private List<Ghost> GetPool(ItemDefinition def, int count)
        {
            if (!_ghosts.TryGetValue(def, out var list))
                _ghosts[def] = list = new List<Ghost>();
            while (list.Count < count) list.Add(MakeGhost(def));
            return list;
        }

        private Transform Root
        {
            get
            {
                if (_root != null) return _root;
                // Under the items' own root, so the ghost gets the same scale as real items.
                _root = new GameObject("Placement Preview").transform;
                _root.SetParent(items.ViewRoot, false);
                return _root;
            }
        }

        /// <summary>
        /// A copy of the item's model with nothing live left in it: built under an
        /// inactive holder so none of its scripts wake up, then stripped of scripts,
        /// colliders and physics so it can't be clicked, collide or play sounds.
        /// </summary>
        private Ghost MakeGhost(ItemDefinition def)
        {
            Transform root = Root;
            var holder = new GameObject("holder");
            holder.SetActive(false);
            holder.transform.SetParent(root, false);

            var go = items.CreateView(def, holder.transform);
            go.name = $"Ghost {def.DisplayName}";
            Strip(go);

            go.SetActive(false);                 // stays hidden until shown
            go.transform.SetParent(root, true);
            Destroy(holder);

            var rends = go.GetComponentsInChildren<Renderer>(true);
            foreach (var r in rends)
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            return new Ghost { go = go, renderers = rends };
        }

        private static void Strip(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<Joint>(true)) DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<AudioSource>(true)) DestroyImmediate(c);
            foreach (var c in go.GetComponentsInChildren<ParticleSystem>(true)) c.gameObject.SetActive(false);
        }

        private static void SetMaterial(Ghost g, Material mat)
        {
            foreach (var r in g.renderers)
            {
                if (r == null) continue;
                var mats = r.sharedMaterials;
                bool same = true;
                for (int i = 0; i < mats.Length; i++)
                    if (mats[i] != mat) { mats[i] = mat; same = false; }
                if (!same) r.sharedMaterials = mats;
            }
        }

        // ---- Materials ----------------------------------------------------------

        private Material ValidMat => _validMat != null ? _validMat : (_validMat = MakeMaterial(validColor, "Ghost Valid"));
        private Material InvalidMat => _invalidMat != null ? _invalidMat : (_invalidMat = MakeMaterial(invalidColor, "Ghost Invalid"));

        private Material MakeMaterial(Color color, string matName)
        {
            Material m;
            if (ghostMaterial != null)
            {
                m = new Material(ghostMaterial);
            }
            else
            {
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                m = new Material(shader);
                MakeTransparent(m);
            }
            m.name = matName;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            return m;
        }

        /// <summary>Sets a URP Lit/Unlit material to alpha-blended transparent.</summary>
        internal static void MakeTransparent(Material m)
        {
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);   // Transparent
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);       // Alpha
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
        }
    }
}
