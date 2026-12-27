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
    /// While planning, each Boss Tile has:
    ///   - a thin glowing outline round its hex, in its own colour (it stays put);
    ///   - a hex-shaped column of light rising from it, in the colour of the Boss Tile that
    ///     will come here. So: "the teal light stands where the teal-outlined tile will go".
    /// Every move the player makes (a harvest, an item placed, a Tile Mover move) turns
    /// the swap one more place round: the light columns sink, change colour and rise again.
    /// With no moves the swap is 'Start Shift' places. With 0 (the default) nothing moves
    /// until the first move: every light starts in its own tile's colour. With 1, the 1st
    /// picked tile goes to the last one's spot, the 2nd to the 1st's, and so on.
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
        /// <summary>Colours by pick order, used when 'Tile Colors' is empty (also by the Level Editor).
        /// Dull, cold, faded tones for the gloomy table (no neon), ordered so the first ones
        /// tell apart most easily under the warm light.</summary>
        public static readonly Color[] DefaultTileColors =
        {
            new Color(0.78f, 0.62f, 0.30f),   // tarnished brass
            new Color(0.30f, 0.62f, 0.62f),   // verdigris
            new Color(0.50f, 0.42f, 0.72f),   // faded lavender
            new Color(0.42f, 0.62f, 0.34f),   // moss
            new Color(0.38f, 0.52f, 0.76f),   // steel blue
            new Color(0.66f, 0.34f, 0.38f),   // dried rose
            new Color(0.70f, 0.44f, 0.28f),   // rust
            new Color(0.58f, 0.40f, 0.56f),   // ash plum
        };

        [Header("Jester")]
        [Tooltip("The camera turn to the Jester and back. Tweak the feel here.")]
        public BossCameraLook cameraLook = new BossCameraLook();

        [Header("Swapping tiles")]
        [Tooltip("How many places round the tiles move with no moves made. 0 = they all stay put until the first move. 1 = the 1st picked goes to the last one's spot, the 2nd to the 1st's...")]
        public int startShift = 0;

        [Tooltip("Places added to the swap by each move the player makes.")]
        public int shiftPerMove = 1;

        [Tooltip("What counts as a move.")]
        public bool countHarvests = true;
        public bool countItemPlacements = true;
        [Tooltip("Moving a tile with the Tile Mover.")]
        public bool countTileMoves = true;

        [Tooltip("Played when a move turns the swap round (the light columns change). Optional.")]
        public SoundSO moveCountedSound;

        [Header("Markers")]
        [Tooltip("Colour of each Boss Tile, by the order they were picked: its outline, and the light column on the spot it will move to. Empty = a built-in set.")]
        public List<Color> tileColors = new List<Color>(DefaultTileColors);

        [Tooltip("How far above the tile's top the markers sit.")]
        public float markerLift = 0.03f;

        [Tooltip("How long markers take to fade in when the board lands.")]
        [Min(0.01f)] public float markerFadeDuration = 0.5f;

        [Tooltip("Markers breathe gently: how much (0 = steady) and how fast.")]
        [Range(0f, 0.5f)] public float pulseAmount = 0.06f;
        public float pulseSpeed = 1f;

        [Header("Outline (the tile's own colour)")]
        [Tooltip("Where the bright line of the outline sits, as a fraction of the hex size (1 = the hex's corners).")]
        public float outlineRadius = 0.97f;

        [Tooltip("How far the soft glow spreads either side of the line, as a fraction of the hex size.")]
        [Min(0.01f)] public float outlineGlow = 0.12f;

        [Tooltip("Outline brightness. Over 1 = a little glow (bloom).")]
        [Min(0f)] public float outlineIntensity = 1f;

        [Tooltip("A dark edge round the outline so it reads on light tiles too, without glowing. 0 = none.")]
        [Range(0f, 1f)] public float outlineShade = 0.6f;

        [Header("Light column (colour of the Boss Tile that comes here)")]
        [Tooltip("Column size as a fraction of the hex size (1 = the same as the tile).")]
        public float beamRadius = 0.9f;

        [Tooltip("Column height, as a fraction of the hex size.")]
        [Min(0.1f)] public float beamHeight = 2.4f;

        [Tooltip("How solid the column is (1 = as strong as it gets).")]
        [Range(0f, 1f)] public float beamIntensity = 1f;

        [Tooltip("How solid the pool of light on the tile under the column is.")]
        [Range(0f, 1f)] public float poolIntensity = 0.8f;

        [Tooltip("Colour brightness of the column and pool. Over 1 = a little glow (bloom) on top.")]
        [Min(0f)] public float beamGlow = 1f;

        [Tooltip("Specks of light drifting up inside the column, per second. 0 = none.")]
        [Min(0f)] public float motesPerSecond = 2.5f;

        [Tooltip("When a move changes a column: seconds to sink, then seconds to rise again in its new colour.")]
        public Vector2 beamChangeTimes = new Vector2(0.15f, 0.45f);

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

        public override bool UsesCamera => cameraLook.IsPlaying;

        /// <summary>Moves counted since the level started.</summary>
        public int Moves { get; private set; }

        /// <summary>The face the wheel last stopped on (0 = the first), -1 before any spin.</summary>
        public int LastFace { get; private set; } = -1;

        /// <summary>The level's Boss Tiles, in pick order.</summary>
        public IReadOnlyList<HexCoord> Spots => _spots;

        private readonly List<HexCoord> _spots = new List<HexCoord>();
        private Coroutine _look, _markersIn;
        private bool _swapped;
        private Quaternion _facesRest;
        private bool _facesRestSaved;

        // Markers
        private Transform _markerRoot;
        private readonly List<SpotMarker> _markers = new List<SpotMarker>();
        private Mesh _outlineMesh, _shadeMesh, _beamMesh, _poolMesh;
        private float _fade;

        /// <summary>Everything on one Boss Tile spot.</summary>
        private class SpotMarker
        {
            public Transform root;
            public MeshRenderer outline, shade, beam, pool;
            public ParticleSystem motes;
            public readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
            public Color own;                 // outline colour
            public Color shown, next;         // column colour now / after the change under way
            public float rise = 1f;           // column height 0..1
            public bool sinking;              // going down to change colour
            public float riseT = 1f;          // 0..1 through the rise
            public float phase;               // so they don't all breathe together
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
            _markersIn = StartCoroutine(ShowMarkersWhenLanded());
        }

        protected override void OnBossEnd()
        {
            StopLook();
            if (Context != null && Context.Board != null) Context.Board.TileMoved -= OnTileMoved;
            DestroyMarkers();
        }

        private void OnDisable() => StopLook();

        private void OnDestroy()
        {
            DestroyMarkers();
            if (_outlineMesh != null) Destroy(_outlineMesh);
            if (_shadeMesh != null) Destroy(_shadeMesh);
            if (_beamMesh != null) Destroy(_beamMesh);
            if (_poolMesh != null) Destroy(_poolMesh);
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
            RetargetBeams();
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

        /// <summary>The spot whose tile lands on spot 'k' (the reverse of DestinationOf).</summary>
        public int ArrivingAt(int k)
        {
            int n = _spots.Count;
            if (n == 0) return k;
            return (((k + Shift) % n) + n) % n;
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
            DestroyMarkers();
            var board = Context.Board;
            if (board == null || _spots.Count < 2) return;

            var to = new List<HexCoord>(_spots.Count);
            for (int i = 0; i < _spots.Count; i++) to.Add(_spots[DestinationOf(i)]);

            if (board.PermuteTiles(_spots, to))
            {
                Sfx.Play(swapSound);
                var water = Context.Water;
                if (water != null && water.Running) water.StartSimulation();   // re-plan on the swapped board (still paused by the look)
            }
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
        // Markers: an outline per tile, a light column where each tile will land
        // =====================================================================

        private Color ColorOf(int i)
        {
            var list = tileColors != null && tileColors.Count > 0 ? (IList<Color>)tileColors : DefaultTileColors;
            return list[i % list.Count];
        }

        private IEnumerator ShowMarkersWhenLanded()
        {
            if (_spots.Count == 0) yield break;
            var board = Context.Board;
            // Wait for the board to land (tiles drop in when the level starts).
            for (float t = 0f; t < 8f && board != null && board.GetComponentInChildren<TileDropAnimator>() != null; t += Time.deltaTime)
                yield return null;
            if (board == null || board.Level == null || _swapped) yield break;
            BuildMarkers();
        }

        private void BuildMarkers()
        {
            DestroyMarkers();
            var board = Context.Board;
            float hs = board.Level.hexSize;
            _markerRoot = new GameObject("Jester Markers").transform;
            _markerRoot.SetParent(board.transform, false);
            _fade = 0f;

            if (_outlineMesh == null)
                _outlineMesh = HexBand(hs * (outlineRadius - outlineGlow), hs * outlineRadius, hs * (outlineRadius + outlineGlow), "Jester Outline");
            if (_shadeMesh == null)   // wider, so a dark edge shows either side of the coloured line
                _shadeMesh = HexBand(hs * (outlineRadius - outlineGlow * 1.9f), hs * outlineRadius, hs * (outlineRadius + outlineGlow * 1.9f), "Jester Outline Shade");
            if (_beamMesh == null) _beamMesh = HexPrism(hs * beamRadius, 1f, "Jester Beam");   // height 1, scaled per spot
            if (_poolMesh == null) _poolMesh = HexDisc(hs * beamRadius, "Jester Light Pool");

            for (int i = 0; i < _spots.Count; i++)
            {
                var m = new SpotMarker { own = ColorOf(i), phase = i * 1.7f };
                m.shown = m.next = ColorOf(ArrivingAt(i));             // the colour of the tile that comes here

                m.root = new GameObject($"Boss Tile {i + 1}").transform;
                m.root.SetParent(_markerRoot, false);
                Vector3 p = _spots[i].ToWorld(hs);
                p.y = TileTop(board, _spots[i]) + markerLift;
                m.root.localPosition = p;

                if (outlineShade > 0f)
                {
                    m.shade = MakePiece(m.root, "Outline Shade", _shadeMesh, GlowMaterial(), new Vector3(0f, -0.002f, 0f));
                    m.shade.sortingOrder = -1;                         // under the coloured line
                }
                m.outline = MakePiece(m.root, "Outline", _outlineMesh, GlowMaterial(), Vector3.zero);
                m.pool = MakePiece(m.root, "Light Pool", _poolMesh, PoolMaterial(), new Vector3(0f, 0.005f, 0f));
                m.beam = MakePiece(m.root, "Light Column", _beamMesh, BeamMaterial(), Vector3.zero);
                m.motes = MakeMotes(m.root, hs, m.shown);
                _markers.Add(m);
            }
            ApplyAll(0f);
        }

        /// <summary>After a move: every column sinks, takes the colour of the tile that now comes here, and rises again.</summary>
        private void RetargetBeams()
        {
            for (int i = 0; i < _markers.Count; i++)
            {
                var m = _markers[i];
                Color c = ColorOf(ArrivingAt(i));
                m.next = c;
                m.sinking = true;                 // change it even if it's the same colour: the bounce says "the swap moved"
            }
        }

        private MeshRenderer MakePiece(Transform parent, string pieceName, Mesh mesh, Material mat, Vector3 localPos)
        {
            var go = new GameObject(pieceName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return mr;
        }

        private void Update()
        {
            if (_markerRoot == null) return;
            float dt = Time.unscaledDeltaTime;
            _fade = Mathf.Min(1f, _fade + dt / Mathf.Max(0.01f, markerFadeDuration));

            foreach (var m in _markers)
            {
                if (m.sinking)
                {
                    m.rise -= dt / Mathf.Max(0.01f, beamChangeTimes.x);
                    if (m.rise <= 0f)
                    {
                        m.rise = 0f;
                        m.sinking = false;
                        m.shown = m.next;
                        m.riseT = 0f;
                        SetMotesColor(m.motes, m.shown);
                    }
                }
                else if (m.riseT < 1f)
                {
                    m.riseT = Mathf.Min(1f, m.riseT + dt / Mathf.Max(0.01f, beamChangeTimes.y));
                    m.rise = EaseOutBack(m.riseT);
                }
            }
            ApplyAll(Time.unscaledTime);
        }

        private void ApplyAll(float time)
        {
            float fadeIn = Mathf.SmoothStep(0f, 1f, _fade);
            foreach (var m in _markers)
            {
                float pulse = 1f + pulseAmount * Mathf.Sin(time * pulseSpeed + m.phase);

                // All blended (true colours), with a little over-bright colour for the bloom.
                SetColor(m, m.shade, Color.black, 1f, outlineShade * fadeIn);
                SetColor(m, m.outline, m.own, outlineIntensity * pulse, fadeIn);

                float h = Mathf.Max(0.001f, m.rise) * beamHeight * Context.Board.Level.hexSize;
                m.beam.transform.localScale = new Vector3(1f, h, 1f);
                m.beam.enabled = m.rise > 0.001f;
                SetColor(m, m.beam, m.shown, beamGlow, beamIntensity * pulse * fadeIn);
                SetColor(m, m.pool, m.shown, beamGlow, poolIntensity * pulse * fadeIn * Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(m.rise)));
            }
        }

        private static void SetColor(SpotMarker m, Renderer r, Color c, float rgb, float alpha)
        {
            if (r == null) return;
            var k = new Color(c.r * rgb, c.g * rgb, c.b * rgb, Mathf.Clamp01(alpha));
            m.block.Clear();
            m.block.SetColor("_BaseColor", k);
            m.block.SetColor("_Color", k);
            r.SetPropertyBlock(m.block);
        }

        private static float EaseOutBack(float t)
        {
            const float c1 = 1.4f, c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }

        private void DestroyMarkers()
        {
            if (_markersIn != null) StopCoroutine(_markersIn);
            _markersIn = null;
            _markers.Clear();
            if (_markerRoot != null) Destroy(_markerRoot.gameObject);
            _markerRoot = null;
        }

        /// <summary>
        /// The top of the tile's hex (board space): the highest renderer that spans the
        /// whole hex (so trees and rocks on it don't count). No tile = the board plane.
        /// </summary>
        internal static float TileTop(HexBoard board, HexCoord c)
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

        // ---- Motes (specks of light drifting up the column) ----------------------

        private ParticleSystem MakeMotes(Transform parent, float hs, Color color)
        {
            if (motesPerSecond <= 0f) return null;
            var mat = MoteMaterial();
            if (mat == null) return null;

            var go = new GameObject("Motes");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.duration = 2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.4f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f * hs, 0.08f * hs);
            main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.useUnscaledTime = true;
            main.maxParticles = 40;
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = motesPerSecond;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = beamRadius * hs * 0.8f;
            shape.rotation = new Vector3(90f, 0f, 0f);          // flat on the tile

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = new ParticleSystem.MinMaxCurve(-0.05f * hs, 0.05f * hs);
            vel.y = new ParticleSystem.MinMaxCurve(0.45f * hs, 0.9f * hs);
            vel.z = new ParticleSystem.MinMaxCurve(-0.05f * hs, 0.05f * hs);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0.6f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;

            ps.Play();
            return ps;
        }

        private static void SetMotesColor(ParticleSystem ps, Color c)
        {
            if (ps == null) return;
            var main = ps.main;
            main.startColor = c;
        }

        // ---- Meshes ------------------------------------------------------------

        private static Vector3 Corner(int i, float r)
        {
            float a = Mathf.Deg2Rad * 60f * i;             // flat-topped, like the tiles
            return new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
        }

        /// <summary>A flat hex band facing up: inner edge (v=0), bright line (v=0.5), outer edge (v=1).</summary>
        internal static Mesh HexBand(float inner, float line, float outer, string meshName)
        {
            var v = new Vector3[18];
            var uv = new Vector2[18];
            for (int i = 0; i < 6; i++)
            {
                v[i] = Corner(i, inner);       uv[i] = new Vector2(0f, 0f);
                v[i + 6] = Corner(i, line);    uv[i + 6] = new Vector2(0f, 0.5f);
                v[i + 12] = Corner(i, outer);  uv[i + 12] = new Vector2(0f, 1f);
            }
            var tris = new List<int>();
            for (int ring = 0; ring < 2; ring++)
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                int a = ring * 6 + i, b = ring * 6 + j, c = a + 6, d = b + 6;
                tris.Add(a); tris.Add(d); tris.Add(c);
                tris.Add(a); tris.Add(b); tris.Add(d);
            }
            var m = new Mesh { name = meshName, vertices = v, uv = uv };
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>The six walls of a hex column, open top and bottom. U across each wall, V up it (0..1 for height 'h').</summary>
        internal static Mesh HexPrism(float r, float h, string meshName)
        {
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var tris = new List<int>();
            for (int i = 0; i < 6; i++)
            {
                Vector3 a = Corner(i, r), b = Corner((i + 1) % 6, r);
                int k = v.Count;
                v.Add(a); uv.Add(new Vector2(0f, 0f));
                v.Add(b); uv.Add(new Vector2(1f, 0f));
                v.Add(b + Vector3.up * h); uv.Add(new Vector2(1f, 1f));
                v.Add(a + Vector3.up * h); uv.Add(new Vector2(0f, 1f));
                tris.Add(k); tris.Add(k + 2); tris.Add(k + 1);
                tris.Add(k); tris.Add(k + 3); tris.Add(k + 2);
            }
            var m = new Mesh { name = meshName };
            m.SetVertices(v);
            m.SetUVs(0, uv);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A filled flat hex facing up: centre v=0, corners v=1.</summary>
        internal static Mesh HexDisc(float r, string meshName)
        {
            var v = new Vector3[7];
            var uv = new Vector2[7];
            v[0] = Vector3.zero; uv[0] = Vector2.zero;
            for (int i = 0; i < 6; i++) { v[i + 1] = Corner(i, r); uv[i + 1] = new Vector2(0f, 1f); }
            var tris = new int[18];
            for (int i = 0; i < 6; i++)
            {
                tris[i * 3] = 0;
                tris[i * 3 + 1] = 1 + (i + 1) % 6;
                tris[i * 3 + 2] = 1 + i;
            }
            var m = new Mesh { name = meshName, vertices = v, uv = uv, triangles = tris };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        // ---- Materials (additive, so they glow on the dark table) ------------------

        private static Material _glowMat, _beamMat, _poolMat, _moteMat;

        internal static Material GlowMaterial()
        {
            if (_glowMat != null) return _glowMat;
            // Across the band: a sharp bright line with a soft halo either side.
            // Blended like the columns, so an outline and the light pointing at it show the very same colour.
            _glowMat = GlowMaterial("Jester Outline", false, MakeTexture("Jester Outline Glow", 4, 64, (u, v) =>
            {
                float d = Mathf.Abs(v - 0.5f) * 2f;                       // 0 at the line, 1 at the band's edges
                return Mathf.Clamp01(Mathf.Exp(-d * d * 30f) + 0.5f * Mathf.Pow(1f - d, 2f));
            }));
            return _glowMat;
        }

        internal static Material BeamMaterial()
        {
            if (_beamMat != null) return _beamMat;
            // Up the wall: solid at the foot, fading out at the top. Across: a well-filled wall (so the
            // column reads as a coloured body, not just lines) with a little extra at the corners.
            // Blended, not added: added light over the orange table washes every colour out to white.
            _beamMat = GlowMaterial("Jester Light Column", false, MakeTexture("Jester Light Column", 32, 64, (u, v) =>
            {
                float up = Mathf.Pow(1f - v, 1.1f);
                float edge = Mathf.Pow(Mathf.Abs(u - 0.5f) * 2f, 5f);
                return Mathf.Clamp01(up * (0.6f + 0.35f * edge));
            }));
            return _beamMat;
        }

        internal static Material PoolMaterial()
        {
            if (_poolMat != null) return _poolMat;
            // From the middle out: a soft wash that gets a little brighter towards the walls.
            _poolMat = GlowMaterial("Jester Light Pool", false, MakeTexture("Jester Light Pool", 4, 32, (u, v) =>
                Mathf.Clamp01(0.32f + 0.45f * v * v * v)));
            return _poolMat;
        }

        private static Material MoteMaterial()
        {
            if (_moteMat != null) return _moteMat;
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) return null;
            _moteMat = new Material(shader) { name = "Jester Motes" };
            SetBlend(_moteMat, false);                         // dust, not sparks: no added glow
            var dot = MakeTexture("Jester Mote", 32, 32, (u, v) =>
            {
                float dx = u - 0.5f, dy = v - 0.5f;
                return Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy) * 2f);
            });
            if (_moteMat.HasProperty("_BaseMap")) _moteMat.SetTexture("_BaseMap", dot);
            if (_moteMat.HasProperty("_MainTex")) _moteMat.SetTexture("_MainTex", dot);
            return _moteMat;
        }

        private static Material GlowMaterial(string matName, bool additive, Texture2D tex)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Particles/Additive");
            var m = new Material(shader) { name = matName };
            SetBlend(m, additive);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);      // both sides: the far walls of a column show too
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            return m;
        }

        /// <summary>Transparent: added light (glows, but washes towards white on a bright floor) or blended (keeps its colour).</summary>
        private static void SetBlend(Material m, bool additive)
        {
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);   // Transparent
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);   // Additive / Alpha
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
        }

        /// <summary>A white texture whose alpha is f(u, v).</summary>
        private static Texture2D MakeTexture(string texName, int w, int h, System.Func<float, float, float> alpha)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = texName,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave,
            };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float a = alpha((x + 0.5f) / w, (y + 0.5f) / h);
                px[y * w + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
            }
            t.SetPixels32(px);
            t.Apply(false, false);
            return t;
        }
    }
}
