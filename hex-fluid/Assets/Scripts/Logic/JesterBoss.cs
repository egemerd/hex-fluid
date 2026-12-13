using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HexFluid
{
    /// <summary>
    /// The Jester. The level's Boss Tiles (picked in order in the Level Editor, Boss tab)
    /// get swapped round when the player presses Start.
    ///
    /// While planning:
    ///   - each Boss Tile has two coloured rings: the inner one is its own colour, the
    ///     outer one is the colour of the spot its tile will move to;
    ///   - every move the player makes (a harvest, an item placed, a Tile Mover move)
    ///     turns the swap one more place round, so the outer rings change colour.
    ///   With no moves the swap is 'Start Shift' places: with 1, the 1st picked tile goes
    ///   to the last one's spot, the 2nd to the 1st's, and so on.
    ///
    /// On Start: the camera whips round to the Jester (the flood waits), his face wheel
    /// spins fast, slows down and stops on a random face, then the tiles swap while the
    /// camera is still on him. The flood is worked out again on the new board, and it
    /// is already running when the camera is back on the board.
    ///
    /// The camera feel is in 'Camera Look' (see BossCameraLook).
    /// </summary>
    public class JesterBoss : BossBehaviour
    {
        /// <summary>Ring colours by pick order, used when 'Tile Colors' is empty (also by the Level Editor).</summary>
        public static readonly Color[] DefaultTileColors =
        {
            new Color(0.95f, 0.25f, 0.25f),   // red
            new Color(0.25f, 0.55f, 1f),      // blue
            new Color(1f, 0.85f, 0.2f),       // yellow
            new Color(0.3f, 0.9f, 0.4f),      // green
            new Color(0.75f, 0.35f, 1f),      // purple
            new Color(1f, 0.55f, 0.15f),      // orange
            new Color(0.2f, 0.9f, 0.9f),      // cyan
            new Color(1f, 0.45f, 0.75f),      // pink
        };

        [Header("Jester")]
        [Tooltip("The camera turn to the Jester and back. Tweak the feel here.")]
        public BossCameraLook cameraLook = new BossCameraLook();

        [Header("Swapping tiles")]
        [Tooltip("How many places round the tiles move with no moves made. 1 = the 1st picked goes to the last one's spot, the 2nd to the 1st's...")]
        public int startShift = 1;

        [Tooltip("Places added to the swap by each move the player makes.")]
        public int shiftPerMove = 1;

        [Tooltip("What counts as a move.")]
        public bool countHarvests = true;
        public bool countItemPlacements = true;
        [Tooltip("Moving a tile with the Tile Mover.")]
        public bool countTileMoves = true;

        [Tooltip("Played when a move turns the swap round (the outer rings change). Optional.")]
        public SoundSO moveCountedSound;

        [Header("Rings")]
        [Tooltip("Colour of each Boss Tile, by the order they were picked. Empty = a built-in set.")]
        public List<Color> tileColors = new List<Color>(DefaultTileColors);

        [Tooltip("Inner ring (the tile's own colour), as fractions of the hex size: from, to.")]
        public Vector2 innerRing = new Vector2(0.62f, 0.76f);

        [Tooltip("Outer ring (the colour of where it goes), as fractions of the hex size: from, to.")]
        public Vector2 outerRing = new Vector2(0.80f, 0.95f);

        [Tooltip("How far above the tile's top the rings float.")]
        public float ringLift = 0.03f;

        [Tooltip("How long a ring takes to show / change colour.")]
        [Min(0.01f)] public float ringAnimDuration = 0.3f;

        [Header("Face wheel")]
        [Tooltip("The face wheel that spins. Empty = the active child named 'face'.")]
        public Transform faces;

        [Tooltip("The camera looks at the face wheel while it spins (unless Camera Look has its own Look Target).")]
        public bool aimAtFaces = true;

        [Tooltip("Moves that aim point (world units), e.g. a little up to get the hat in.")]
        public Vector3 faceAimOffset = new Vector3(0f, 1.5f, 0f);

        [Tooltip("How many faces the wheel has, evenly spaced. At its own rotation the first face is in front.")]
        [Min(1)] public int faceCount = 5;

        [Tooltip("The axis it spins around, in its own space (the wheel's up). Negative = the other way.")]
        public Vector3 spinAxis = Vector3.forward;

        [Tooltip("How long the spin takes, fast start to a stop.")]
        [Min(0.1f)] public float spinDuration = 2.4f;

        [Tooltip("Full turns before it stops.")]
        [Min(0)] public int spinTurns = 5;

        [Tooltip("How sharply it slows down (higher = faster at first, longer crawl at the end).")]
        [Range(1f, 6f)] public float spinSlowdown = 3.5f;

        [Tooltip("Seconds on the face before the tiles swap.")]
        [Min(0f)] public float holdOnFace = 0.5f;

        [Tooltip("Seconds after the swap before the camera turns back.")]
        [Min(0f)] public float holdAfterSwap = 0.35f;

        [Tooltip("Played as the wheel starts spinning / when it stops / when the tiles swap. Optional.")]
        public SoundSO spinSound;
        public SoundSO faceSound;
        public SoundSO swapSound;

        /// <summary>Moves counted since the level started.</summary>
        public int Moves { get; private set; }

        /// <summary>The face the wheel last stopped on (0 = the first), -1 before any spin.</summary>
        public int LastFace { get; private set; } = -1;

        /// <summary>The level's Boss Tiles, in pick order.</summary>
        public IReadOnlyList<HexCoord> Spots => _spots;

        private readonly List<HexCoord> _spots = new List<HexCoord>();
        private Coroutine _look, _ringsIn;
        private bool _swapped;
        private Quaternion _facesRest;
        private bool _facesRestSaved;

        // Rings
        private Transform _ringRoot;
        private readonly List<Ring> _inner = new List<Ring>(), _outer = new List<Ring>();
        private Mesh _innerMesh, _outerMesh;

        private class Ring
        {
            public MeshRenderer renderer;
            public MaterialPropertyBlock block = new MaterialPropertyBlock();
            public Color from, to;
            public float t = 1f;   // colour blend 0..1
            public float pop;      // 1 right after a change, fades to 0
        }

        // =====================================================================
        // Lifecycle
        // =====================================================================

        protected override void OnBossBegin()
        {
            Moves = 0;
            _swapped = false;
            LastFace = -1;
            _spots.Clear();
            if (Level != null && Level.bossTiles != null)
                foreach (var c in Level.bossTiles)
                    if (!_spots.Contains(c)) _spots.Add(c);

            FindFaces();
            AimCameraAtFaces();
            if (Context.Board != null) Context.Board.TileMoved += OnTileMoved;
            _ringsIn = StartCoroutine(ShowRingsWhenLanded());
        }

        protected override void OnBossEnd()
        {
            StopLook();
            if (Context != null && Context.Board != null) Context.Board.TileMoved -= OnTileMoved;
            DestroyRings();
        }

        private void OnDisable() => StopLook();

        private void OnDestroy()
        {
            DestroyRings();
            if (_innerMesh != null) Destroy(_innerMesh);
            if (_outerMesh != null) Destroy(_outerMesh);
        }

        // ---- Moves -------------------------------------------------------------

        protected override void OnHarvested(HexCoord tile, ResourceType resource, int amount)
        {
            if (countHarvests) CountMove();
        }

        protected override void OnItemPlaced(PlacedItem item)
        {
            if (countItemPlacements) CountMove();
        }

        private void OnTileMoved(HexCoord from, HexCoord to)
        {
            if (countTileMoves) CountMove();
        }

        private void CountMove()
        {
            if (_swapped || (Context.Water != null && Context.Water.Running)) return;   // the swap is done / under way
            Moves++;
            if (_spots.Count > 1) Sfx.Play(moveCountedSound);
            RefreshRings(true);
        }

        /// <summary>How many places round the swap goes right now.</summary>
        public int Shift => startShift + Moves * shiftPerMove;

        /// <summary>Where the tile on spot 'i' (pick order) goes: the spot index it lands on.</summary>
        public int DestinationOf(int i)
        {
            int n = _spots.Count;
            if (n == 0) return i;
            return (((i - Shift) % n) + n) % n;
        }

        // =====================================================================
        // Start: look at the Jester, spin the faces, swap
        // =====================================================================

        protected override void OnFloodStarted()
        {
            StopLook();
            _look = StartCoroutine(cameraLook.Play(this, BoardEffect));
        }

        /// <summary>Runs while the camera is on the Jester (the flood waits).</summary>
        private IEnumerator BoardEffect()
        {
            yield return SpinFaces();
            yield return WaitUnscaled(holdOnFace);
            SwapTiles();
            yield return WaitUnscaled(holdAfterSwap);
        }

        private IEnumerator SpinFaces()
        {
            if (faces == null) yield break;
            if (!_facesRestSaved) { _facesRest = faces.localRotation; _facesRestSaved = true; }

            int n = Mathf.Max(1, faceCount);
            LastFace = Random.Range(0, n);
            Vector3 axis = spinAxis.sqrMagnitude > 1e-6f ? spinAxis.normalized : Vector3.forward;
            float total = spinTurns * 360f + LastFace * 360f / n;

            Sfx.Play(spinSound);
            for (float t = 0f; t < spinDuration; t += Time.unscaledDeltaTime)
            {
                float k = 1f - Mathf.Pow(1f - t / spinDuration, spinSlowdown);    // fast, then slows to a stop
                faces.localRotation = _facesRest * Quaternion.AngleAxis(total * k, axis);
                yield return null;
            }
            faces.localRotation = _facesRest * Quaternion.AngleAxis(total, axis);
            Sfx.Play(faceSound);
        }

        /// <summary>Moves every Boss Tile to its destination, then works the flood out again on the new board.</summary>
        private void SwapTiles()
        {
            _swapped = true;
            var board = Context.Board;
            if (board == null || _spots.Count < 2) { HideRings(); return; }

            var to = new List<HexCoord>(_spots.Count);
            for (int i = 0; i < _spots.Count; i++) to.Add(_spots[DestinationOf(i)]);

            if (board.PermuteTiles(_spots, to))
            {
                Sfx.Play(swapSound);
                var water = Context.Water;
                if (water != null && water.Running) water.StartSimulation();   // re-plan on the swapped board (still paused by the look)
            }
            HideRings();
        }

        private void FindFaces()
        {
            if (faces != null) return;
            foreach (var t in GetComponentsInChildren<Transform>())
                if (t.name == "face" && t.gameObject.activeInHierarchy) { faces = t; return; }
        }

        /// <summary>A point in the middle of the face wheel for the camera to look at.</summary>
        private void AimCameraAtFaces()
        {
            if (!aimAtFaces || faces == null || cameraLook.lookTarget != null) return;
            var r = faces.GetComponentInChildren<Renderer>();
            if (r == null) return;
            var aim = new GameObject("Face Aim").transform;
            aim.SetParent(transform, true);
            aim.position = r.bounds.center + faceAimOffset;
            cameraLook.lookTarget = aim;
        }

        private void StopLook()
        {
            if (_look != null) StopCoroutine(_look);
            _look = null;
            cameraLook.Cancel();
        }

        private static IEnumerator WaitUnscaled(float seconds)
        {
            for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime) yield return null;
        }

        // =====================================================================
        // Rings
        // =====================================================================

        private Color ColorOf(int i)
        {
            var list = tileColors != null && tileColors.Count > 0 ? (IList<Color>)tileColors : DefaultTileColors;
            return list[i % list.Count];
        }

        private IEnumerator ShowRingsWhenLanded()
        {
            if (_spots.Count == 0) yield break;
            var board = Context.Board;
            // Wait for the board to land (tiles drop in when the level starts).
            for (float t = 0f; t < 8f && board != null && board.GetComponentInChildren<TileDropAnimator>() != null; t += Time.deltaTime)
                yield return null;
            if (board == null || board.Level == null || _swapped) yield break;
            BuildRings();
        }

        private void BuildRings()
        {
            DestroyRings();
            var board = Context.Board;
            float hs = board.Level.hexSize;
            _innerMesh = HexRing(hs * innerRing.x, hs * innerRing.y, "Jester Ring Inner");
            _outerMesh = HexRing(hs * outerRing.x, hs * outerRing.y, "Jester Ring Outer");

            _ringRoot = new GameObject("Jester Rings").transform;
            _ringRoot.SetParent(board.transform, false);
            var mat = RingMaterial();

            for (int i = 0; i < _spots.Count; i++)
            {
                Vector3 p = _spots[i].ToWorld(hs);
                p.y = TileTop(board, _spots[i]) + ringLift;
                _inner.Add(MakeRing($"Ring {i + 1} (own)", _innerMesh, mat, p, ColorOf(i)));
                _outer.Add(MakeRing($"Ring {i + 1} (goes to)", _outerMesh, mat, p + Vector3.up * 0.002f, ColorOf(DestinationOf(i))));
            }
            foreach (var r in _inner) r.pop = 1f;
            foreach (var r in _outer) r.pop = 1f;
        }

        private Ring MakeRing(string ringName, Mesh mesh, Material mat, Vector3 localPos, Color color)
        {
            var go = new GameObject(ringName);
            go.transform.SetParent(_ringRoot, false);
            go.transform.localPosition = localPos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var ring = new Ring { renderer = mr, from = color, to = color };
            Apply(ring, color);
            return ring;
        }

        /// <summary>Outer rings take the colour of their tile's new destination (with a little pop).</summary>
        private void RefreshRings(bool animate)
        {
            for (int i = 0; i < _outer.Count; i++)
            {
                var r = _outer[i];
                Color target = ColorOf(DestinationOf(i));
                if (r.to == target) continue;
                r.from = CurrentColor(r);
                r.to = target;
                r.t = animate ? 0f : 1f;
                if (animate) r.pop = 1f;
            }
        }

        private void Update()
        {
            if (_ringRoot == null) return;
            float dt = Time.unscaledDeltaTime / Mathf.Max(0.01f, ringAnimDuration);
            foreach (var list in new[] { _inner, _outer })
                foreach (var r in list)
                {
                    if (r.renderer == null) continue;
                    r.t = Mathf.Min(1f, r.t + dt);
                    r.pop = Mathf.Max(0f, r.pop - dt);
                    Apply(r, CurrentColor(r));
                    float s = 1f + 0.12f * Mathf.Sin(r.pop * Mathf.PI);   // swells and settles
                    r.renderer.transform.localScale = new Vector3(s, 1f, s);
                }
        }

        private static Color CurrentColor(Ring r) => Color.Lerp(r.from, r.to, Mathf.SmoothStep(0f, 1f, r.t));

        private static void Apply(Ring r, Color c)
        {
            r.block.SetColor("_BaseColor", c);
            r.block.SetColor("_Color", c);
            r.renderer.SetPropertyBlock(r.block);
        }

        private void HideRings() => DestroyRings();

        private void DestroyRings()
        {
            if (_ringsIn != null) StopCoroutine(_ringsIn);
            _ringsIn = null;
            if (_ringRoot != null) Destroy(_ringRoot.gameObject);
            _ringRoot = null;
            _inner.Clear();
            _outer.Clear();
        }

        /// <summary>
        /// The top of the tile's hex (board space): the highest renderer that spans the
        /// whole hex (so trees and rocks on it don't count). No tile = the board plane.
        /// </summary>
        private static float TileTop(HexBoard board, HexCoord c)
        {
            var go = board.GetTileObject(c);
            if (go == null) return 0f;
            float hs = board.Level.hexSize;
            float best = float.MinValue;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                Vector3 min = board.transform.InverseTransformPoint(r.bounds.min);
                Vector3 max = board.transform.InverseTransformPoint(r.bounds.max);
                float w = Mathf.Min(Mathf.Abs(max.x - min.x), Mathf.Abs(max.z - min.z));
                if (w >= hs * 1.4f) best = Mathf.Max(best, Mathf.Max(min.y, max.y));
            }
            return best > float.MinValue ? best : 0f;
        }

        /// <summary>A flat hex ring (flat-topped like the tiles), between two corner radii, facing up.</summary>
        private static Mesh HexRing(float inner, float outer, string meshName)
        {
            var m = new Mesh { name = meshName };
            var v = new Vector3[12];
            var tris = new int[36];
            for (int i = 0; i < 6; i++)
            {
                float a = Mathf.Deg2Rad * 60f * i;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v[i] = d * inner;
                v[i + 6] = d * outer;
            }
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                int k = i * 6;
                // two triangles per side, wound so they face up
                tris[k] = i; tris[k + 1] = j + 6; tris[k + 2] = i + 6;
                tris[k + 3] = i; tris[k + 4] = j; tris[k + 5] = j + 6;
            }
            m.vertices = v;
            m.triangles = tris;
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        private static Material _ringMat;

        private static Material RingMaterial()
        {
            if (_ringMat != null) return _ringMat;
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            _ringMat = new Material(shader) { name = "Jester Ring" };
            if (_ringMat.HasProperty("_Cull")) _ringMat.SetFloat("_Cull", 0f);   // seen from either side
            return _ringMat;
        }
    }
}
