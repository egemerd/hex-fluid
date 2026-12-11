using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Puts the debi numbers on the board, so the player can read the water:
    ///   - Before the run, what each tile does: the source's debi ("6"), how much a
    ///     tree soaks up ("-3"), a rock / rubble that blocks ("X"), what a graveyard
    ///     needs ("0/4") and, if more than 1, how much a house can take ("<2").
    ///   - During the run, how much water crossed each edge ("4"), shown as the water
    ///     gets there; water that pooled ("~3"); the graveyard filling up ("3/4", green
    ///     once it's enough) and water in a house (red once it overflows).
    ///   - On a loss by a house: the house's number pulses and every edge that fed it
    ///     turns red, back to the source - failure shows where it went wrong.
    ///
    /// WaterSimulation adds one automatically (showFlowNumbers). Labels live under the
    /// board, face the game camera and draw on top of the models when possible.
    /// </summary>
    public class FlowReadout : MonoBehaviour
    {
        [Header("References (auto-found if empty)")]
        public WaterSimulation simulation;
        public HexHarvester harvester;

        [Header("Look")]
        [Tooltip("Font for the numbers. Empty = TMP default.")]
        public TMP_FontAsset font;

        [Tooltip("Height of the numbers above the tiles (board units).")]
        public float labelHeight = 0.7f;

        [Tooltip("Extra height for numbers over houses and graveyards (their models are taller).")]
        public float roleLabelExtra = 0.6f;

        [Tooltip("Size of tile numbers (TextMeshPro 3D font size; ~10 = 1 unit tall).")]
        public float tileFontSize = 4.5f;

        [Tooltip("Size of the numbers on edges (water that crossed).")]
        public float edgeFontSize = 3.6f;

        [Tooltip("Draw the numbers over the models instead of hiding behind them (if the overlay shader is available).")]
        public bool drawOnTop = true;

        [Range(0f, 0.5f)] public float outlineWidth = 0.25f;

        public Color plainColor = Color.white;
        public Color waterColor = new Color(0.55f, 0.85f, 1f);
        public Color terrainColor = new Color(1f, 0.85f, 0.45f);
        public Color goodColor = new Color(0.45f, 1f, 0.45f);
        public Color badColor = new Color(1f, 0.3f, 0.25f);
        public Color blockColor = new Color(0.8f, 0.8f, 0.8f);

        private Transform _root;
        private Material _mat;
        private readonly Dictionary<HexCoord, TextMeshPro> _tileLabels = new Dictionary<HexCoord, TextMeshPro>();
        private readonly Dictionary<FlowEdge, TextMeshPro> _edgeLabels = new Dictionary<FlowEdge, TextMeshPro>();
        private HashSet<FlowEdge> _blame;

        private HexBoard Board => simulation != null ? simulation.board : null;
        private LevelData Level => Board != null ? Board.Level : null;
        private float HexSize => Level != null ? Level.hexSize : 1f;

        private void Awake()
        {
            if (simulation == null) simulation = FindFirstObjectByType<WaterSimulation>();
            if (harvester == null) harvester = FindFirstObjectByType<HexHarvester>();
        }

        private void OnEnable()
        {
            if (Board != null) { Board.LevelLoaded += OnLevelLoaded; Board.LevelUnloading += ClearAll; }
            if (simulation != null) simulation.FlowPlanned += ClearFlowLabels;
        }

        private void OnDisable()
        {
            if (Board != null) { Board.LevelLoaded -= OnLevelLoaded; Board.LevelUnloading -= ClearAll; }
            if (simulation != null) simulation.FlowPlanned -= ClearFlowLabels;
        }

        private void Start()
        {
            if (Level != null) OnLevelLoaded(Level);
        }

        private void OnLevelLoaded(LevelData level)
        {
            ClearAll();
            _root = new GameObject("FlowNumbers").transform;
            _root.SetParent(Board.transform, false);
            foreach (var t in level.tiles)
            {
                bool tall = t.role == TileRole.City || t.role == TileRole.Goal;
                _tileLabels[t.coord] = MakeLabel($"n {t.coord}", t.coord.ToWorld(HexSize, labelHeight + (tall ? roleLabelExtra : 0f)), tileFontSize);
            }
        }

        private void ClearAll()
        {
            if (_root != null) Destroy(_root.gameObject);
            _root = null;
            _tileLabels.Clear();
            _edgeLabels.Clear();
            _blame = null;
        }

        /// <summary>A new run: the previous run's edge numbers go.</summary>
        private void ClearFlowLabels()
        {
            foreach (var l in _edgeLabels.Values) if (l) Destroy(l.gameObject);
            _edgeLabels.Clear();
            _blame = null;
        }

        // ---- Per frame -------------------------------------------------------

        private void LateUpdate()
        {
            if (Level == null || _root == null || simulation == null) return;
            FlowSolver flow = simulation.Flow;

            // Where the lost house's water came from.
            if (_blame == null && flow != null && simulation.Lost && simulation.FloodedCity.HasValue)
                _blame = flow.PathInto(simulation.FloodedCity.Value);

            foreach (var kv in _tileLabels) UpdateTile(kv.Key, kv.Value, flow);

            if (flow != null)
            {
                foreach (var info in flow.edges.Values)
                {
                    if (info.amount < FlowSolver.Epsilon || !simulation.IsRevealed(info)) continue;
                    if (!_edgeLabels.TryGetValue(info.edge, out var label))
                    {
                        Vector3 mid = (info.edge.from.ToWorld(HexSize) + info.edge.to.ToWorld(HexSize)) * 0.5f;
                        mid.y = labelHeight;
                        _edgeLabels[info.edge] = label = MakeLabel($"e {info.edge}", mid, edgeFontSize);
                    }
                    bool blamed = _blame != null && _blame.Contains(info.edge);
                    Set(label, FlowSolver.Format(info.amount), blamed ? badColor : waterColor, blamed ? 1.35f : 1f);
                }
            }

            FaceCamera();
        }

        private void UpdateTile(HexCoord c, TextMeshPro label, FlowSolver flow)
        {
            // Hidden while the tile is still dropping in (or gone).
            GameObject tile = Board.GetTileObject(c);
            bool landed = tile != null && tile.GetComponent<TileDropAnimator>() == null;
            label.gameObject.SetActive(landed);
            if (!landed) return;

            HexTileData t = Level.GetTile(c);
            bool harvested = harvester != null && harvester.IsHarvested(c);
            int n = Level.FlowOf(t);
            float inflow = simulation.RevealedInflow(c);

            switch (t.role)
            {
                case TileRole.Source:
                    Set(label, n.ToString(), waterColor);
                    return;

                case TileRole.Goal:
                    Set(label, $"{FlowSolver.Format(inflow)}/{n}", inflow >= n - FlowSolver.Epsilon ? goodColor : plainColor);
                    return;

                case TileRole.City:
                    bool lostHere = simulation.FloodedCity.HasValue && simulation.FloodedCity.Value == c;
                    if (inflow > FlowSolver.Epsilon)
                    {
                        float pulse = lostHere ? 1.3f + 0.25f * Mathf.Sin(Time.time * 8f) : 1f;
                        Set(label, lostHere ? FlowSolver.Format(inflow) + "!" : $"{FlowSolver.Format(inflow)}/{n}",
                            inflow >= n - FlowSolver.Epsilon ? badColor : terrainColor, pulse);
                    }
                    else Set(label, n > 1 ? $"<{n}" : "", plainColor);
                    return;
            }

            // Terrain.
            if (ResourceRules.BlocksWater(t, harvested)) { Set(label, "X", blockColor); return; }
            if (ResourceRules.Absorbs(t, harvested))
            {
                Set(label, $"-{n}", terrainColor);
                return;
            }

            // Water that pooled here, once the flood has got here.
            if (flow != null && flow.pooled.TryGetValue(c, out float pool) && inflow > FlowSolver.Epsilon)
            {
                Set(label, "~" + FlowSolver.Format(pool), waterColor);
                return;
            }
            Set(label, "", plainColor);
        }

        private static void Set(TextMeshPro label, string text, Color color, float scale = 1f)
        {
            if (label.text != text) label.text = text;
            label.color = color;
            label.transform.localScale = Vector3.one * scale;
        }

        /// <summary>Every number turns to face the camera, so it reads straight on.</summary>
        private void FaceCamera()
        {
            Camera cam = GameCamera.Current;
            if (cam == null) return;
            Quaternion rot = cam.transform.rotation;
            foreach (var l in _tileLabels.Values) if (l) l.transform.rotation = rot;
            foreach (var l in _edgeLabels.Values) if (l) l.transform.rotation = rot;
        }

        // ---- Making labels ---------------------------------------------------

        private TextMeshPro MakeLabel(string name, Vector3 localPos, float size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            go.transform.localPosition = localPos;

            var text = go.AddComponent<TextMeshPro>();
            TMP_FontAsset f = LabelFont();
            if (f != null)
            {
                text.font = f;
                Material m = LabelMaterial(f);
                if (m != null) text.fontSharedMaterial = m;
            }
            text.fontSize = size;
            text.fontStyle = FontStyles.Bold;
            text.alignment = TextAlignmentOptions.Center;
            text.overflowMode = TextOverflowModes.Overflow;
            text.rectTransform.sizeDelta = new Vector2(4f, 1f);
            text.text = "";
            return text;
        }

        private TMP_FontAsset LabelFont()
        {
            if (font != null) return font;
            if (TMP_Settings.defaultFontAsset != null) return TMP_Settings.defaultFontAsset;
            font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            return font;
        }

        /// <summary>One shared material: outlined, and drawn over the models if the overlay shader exists.</summary>
        private Material LabelMaterial(TMP_FontAsset f)
        {
            if (_mat != null) return _mat;
            if (f.material == null) return null;
            _mat = new Material(f.material) { name = "FlowNumbers" };
            if (drawOnTop)
            {
                Shader overlay = Shader.Find("TextMeshPro/Distance Field Overlay");
                if (overlay != null) _mat.shader = overlay;
            }
            _mat.EnableKeyword("OUTLINE_ON");
            _mat.SetFloat("_OutlineWidth", outlineWidth);
            _mat.SetColor("_OutlineColor", Color.black);
            return _mat;
        }

        private void OnDestroy()
        {
            if (_mat != null) Destroy(_mat);
        }
    }
}
