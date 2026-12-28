using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace HexFluid
{
    /// <summary>
    /// The Watchmaker's ability: his cane goes round the level's Boss Tiles, in the order
    /// they were picked in the Level Editor (Boss tab), like the hand of a clock.
    ///
    ///   - One tile is the target: it has the light column. Every Boss Tile has an outline
    ///     and a number: 1 = the target, 2 = the target after one more move, and so on.
    ///   - Every move of the player (a harvest, an item placed, a tile moved) sends the cane
    ///     on to the next one. After the last it starts again at the first.
    ///   - As it leaves a tile that still has its resource, he smashes that tile: the
    ///     resource is lost and a hole is left. Harvesting the target yourself is the only
    ///     way to save its resource. A tile without a resource is just passed.
    ///   - Start is a strike too: the tile he is on then is smashed, resource or not, and the
    ///     flood runs on what is left.
    ///   - An item that comes back to the player's hand turns the cane one step back (but
    ///     never repairs a tile), so waiting can't be had for free.
    ///
    /// Source, goal and city tiles are never smashed. Items on a smashed tile's edges are lost.
    /// </summary>
    public partial class WatchBoss
    {
        [Header("Strikes: what counts as a move")]
        public bool countHarvests = true;
        public bool countItemPlacements = true;
        [Tooltip("Moving a tile with the Tile Mover.")]
        public bool countTileMoves = true;

        [Tooltip("An item that is picked up again (or knocked off by a harvest) turns the cane one step back.")]
        public bool stepBackOnPickUp = true;

        [Header("Strikes: markers")]
        [Tooltip("The target when it will be smashed by the next move: it still has its resource.")]
        public Color dangerColor = new Color(0.86f, 0.22f, 0.14f);

        [Tooltip("The target when the next move only passes it (it is smashed only if Start is pressed now).")]
        public Color targetColor = new Color(0.56f, 0.32f, 0.86f);

        [Tooltip("The other tiles on his round.")]
        public Color waitingColor = new Color(0.78f, 0.62f, 0.30f);

        [Tooltip("How strong the outline is on a spot that is a hole already.")]
        [Range(0f, 1f)] public float emptyAlpha = 0.35f;

        [Tooltip("How far above the tile's top the markers sit.")]
        public float markerLift = 0.03f;
        [Min(0.01f)] public float markerFadeDuration = 0.5f;

        [Tooltip("Light column height, as a fraction of the hex size.")]
        [Min(0.1f)] public float beamHeight = 2.4f;

        [Tooltip("Seconds the light column takes to rise on a new target.")]
        [Min(0.01f)] public float beamRiseDuration = 0.35f;

        [Tooltip("Font of the numbers. Empty = the TMP default.")]
        public TMP_FontAsset numberFont;
        public float numberSize = 7f;

        [Tooltip("How far above the tile the number floats, as a fraction of the hex size.")]
        public float numberHeight = 1.1f;

        [Header("Strikes: the hit")]
        [Tooltip("Seconds the tile shakes before it breaks, then seconds it takes to go.")]
        public Vector2 breakTimes = new Vector2(0.25f, 0.2f);
        public float breakShake = 0.12f;
        [Min(0f)] public float cameraShakeDuration = 0.25f;
        [Min(0f)] public float cameraShakeStrength = 0.18f;

        [Tooltip("When Start is pressed: seconds the target shows before he hits it, then seconds before the water runs.")]
        public Vector2 startStrikeWaits = new Vector2(0.35f, 0.7f);

        [Tooltip("When a tile is smashed. Empty = the harvest sound.")]
        public SoundSO strikeSound;
        [Tooltip("When the cane moves on to the next tile. Optional.")]
        public SoundSO tickSound;

        /// <summary>How far the cane has gone on its round (moves made, less the ones taken back).</summary>
        public int Steps { get; private set; }

        /// <summary>The level's Boss Tiles, in the order he visits them.</summary>
        public IReadOnlyList<HexCoord> Spots => _spots;

        /// <summary>Which of the Spots is the target now (-1 = the level has none).</summary>
        public int TargetIndex => _spots.Count == 0 ? -1 : Steps % _spots.Count;

        private readonly List<HexCoord> _spots = new List<HexCoord>();
        private readonly List<Marker> _markers = new List<Marker>();
        private Transform _markerRoot;
        private Coroutine _markersIn, _startStrike;
        private Mesh _outlineMesh, _shadeMesh, _beamMesh, _poolMesh;
        private float _fade;
        private bool _started;               // Start was pressed: the round is over

        private class Marker
        {
            public Transform root;
            public MeshRenderer outline, shade, beam, pool;
            public TextMeshPro number;
            public float rise;               // the light column, 0..1
            public bool struck;              // the tile is lost, but his cane hasn't come down on it yet
            public readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        }

        // =====================================================================
        // The round
        // =====================================================================

        private void BeginStrikes()
        {
            Steps = 0;
            _started = false;
            _spots.Clear();
            if (Level != null && Level.bossTiles != null)
                foreach (var c in Level.bossTiles)
                    if (!_spots.Contains(c)) _spots.Add(c);
            if (_spots.Count == 0) return;

            if (Context.Board != null) Context.Board.TileMoved += OnTileMoved;
            if (Context.Harvester != null) Context.Harvester.HarvestStarted += OnHarvestStarted;
            _markersIn = StartCoroutine(ShowMarkersWhenLanded());
        }

        private void EndStrikes()
        {
            if (Context != null)
            {
                if (Context.Board != null) Context.Board.TileMoved -= OnTileMoved;
                if (Context.Harvester != null) Context.Harvester.HarvestStarted -= OnHarvestStarted;
                if (Context.Water != null) Context.Water.Resume(this);
            }
            DestroyMarkers();
        }

        private void OnDestroy()
        {
            DestroyMarkers();
            foreach (var m in new[] { _outlineMesh, _shadeMesh, _beamMesh, _poolMesh }) if (m != null) Destroy(m);
        }

        // The click counts, not the chop: a second click while the pickaxe is still in the
        // air can't save a tile he was already leaving.
        private void OnHarvestStarted(HexCoord c) { if (countHarvests) Advance(); }

        private void OnTileMoved(HexCoord from, HexCoord to) { if (countTileMoves) Advance(); }

        protected override void OnItemPlaced(PlacedItem item) { if (countItemPlacements) Advance(); }

        protected override void OnItemRemoved(PlacedItem item)
        {
            if (!stepBackOnPickUp || !countItemPlacements || RoundOver || Steps == 0) return;
            if (Context.Items != null && Context.Items.DestroyingItems) return;     // smashed with its tile: the move stays spent
            Steps--;
            RetargetMarkers();
        }

        private bool RoundOver => _started || _spots.Count == 0 || (Context.Water != null && Context.Water.Running);

        /// <summary>The player made a move: he smashes the target if its resource is still there, and goes on.</summary>
        private void Advance()
        {
            if (RoundOver) return;
            HexCoord target = _spots[TargetIndex];
            Steps++;
            if (HasResourceLeft(target)) Smash(target);
            else Sfx.Play(tickSound);
            RetargetMarkers();
        }

        /// <summary>A resource nobody harvested (yet) stands there.</summary>
        private bool HasResourceLeft(HexCoord c)
        {
            var t = Level != null ? Level.GetTile(c) : null;
            return t != null && CanBeSmashed(t) && t.resource != ResourceType.None && !Harvested(c);
        }

        /// <summary>Something he may smash stands there (a harvested tree or rock is gone already).</summary>
        private bool IsStanding(HexCoord c)
        {
            var t = Level != null ? Level.GetTile(c) : null;
            return t != null && CanBeSmashed(t)
                   && (t.resource == ResourceType.None || !Harvested(c) || ResourceRules.KeepsTileWhenHarvested(t.resource));
        }

        private bool Harvested(HexCoord c) => Context.Harvester != null && Context.Harvester.IsHarvested(c);

        private static bool CanBeSmashed(HexTileData t) =>
            t.role != TileRole.Source && t.role != TileRole.Goal && t.role != TileRole.City;

        // =====================================================================
        // The strike
        // =====================================================================

        /// <summary>The tile is off the board at once; it is seen to break when his cane comes down on it.</summary>
        private void Smash(HexCoord c)
        {
            var board = Context.Board;
            if (board == null) return;
            Vector3 top = TopOf(board, c);
            if (!board.BreakTile(c, out var tile)) return;

            int spot = _spots.IndexOf(c);
            Marker marker = spot >= 0 && spot < _markers.Count ? _markers[spot] : null;
            if (marker != null) marker.struck = true;
            StrikeAt(top, () =>
            {
                if (marker != null) marker.struck = false;
                ShowHit(board, c, tile);
            });
        }

        /// <summary>The middle of a tile's top, in the world.</summary>
        private static Vector3 TopOf(HexBoard board, HexCoord c)
        {
            Vector3 p = c.ToWorld(board.Level.hexSize);
            p.y = JesterBoss.TileTop(board, c);
            return board.transform.TransformPoint(p);
        }

        /// <summary>The sound, the shake, and the tile breaking.</summary>
        private void ShowHit(HexBoard board, HexCoord c, GameObject tile)
        {
            if (board == null || board.Level == null) return;
            SoundSO sound = strikeSound != null ? strikeSound : (Context.Harvester != null ? Context.Harvester.harvestSound : null);
            Sfx.PlayAt(sound, board.transform.TransformPoint(c.ToWorld(board.Level.hexSize)));

            Camera cam = GameCamera.Current;
            if (cam != null && cameraShakeStrength > 0f)
            {
                var shake = cam.GetComponent<CameraShake>();
                if (shake == null) shake = cam.gameObject.AddComponent<CameraShake>();
                shake.Shake(cameraShakeDuration, cameraShakeStrength);
            }
            if (tile != null) board.StartCoroutine(Crumble(tile));      // on the board: it finishes even if he leaves
        }

        /// <summary>The smashed tile shakes, then sinks and shrinks away. (A stand-in until the real break effect.)</summary>
        private IEnumerator Crumble(GameObject tile)
        {
            float shake = breakTimes.x, go = Mathf.Max(0.01f, breakTimes.y);
            TileShake.On(tile, shake, breakShake);
            for (float t = 0f; t < shake; t += Time.unscaledDeltaTime) yield return null;
            if (tile == null) yield break;

            Vector3 size = tile.transform.localScale, at = tile.transform.localPosition;
            for (float t = 0f; t < go; t += Time.unscaledDeltaTime)
            {
                if (tile == null) yield break;
                float k = t / go;
                tile.transform.localScale = size * (1f - k * k);
                tile.transform.localPosition = at + Vector3.down * (0.4f * k);
                yield return null;
            }
            if (tile != null) Destroy(tile);
        }

        /// <summary>Start was pressed: the water waits, he hits the target, and the flood is worked out again on what is left.</summary>
        protected override void OnFloodStarted()
        {
            if (_started || _spots.Count == 0) return;
            _started = true;
            if (Context.Water != null) Context.Water.Pause(this);
            _startStrike = StartCoroutine(StrikeOnStart(_spots[TargetIndex]));
        }

        private IEnumerator StrikeOnStart(HexCoord target)
        {
            yield return WaitUnscaled(startStrikeWaits.x);
            bool hit = IsStanding(target);
            if (hit)
            {
                Smash(target);
                while (_blowsLeft > 0) yield return null;       // his cane is still in the air
            }
            DestroyMarkers();
            var water = Context.Water;
            if (hit)
            {
                if (water != null && water.Running) water.StartSimulation();     // plan again without that tile (still paused)
                yield return WaitUnscaled(startStrikeWaits.y);
            }
            if (water != null) water.Resume(this);
            _startStrike = null;
        }

        private static IEnumerator WaitUnscaled(float seconds)
        {
            for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime) yield return null;
        }

        // =====================================================================
        // Markers (the Jester's outline and light column, plus a number)
        // =====================================================================

        private IEnumerator ShowMarkersWhenLanded()
        {
            var board = Context.Board;
            for (float t = 0f; t < 8f && board != null && board.GetComponentInChildren<TileDropAnimator>() != null; t += Time.deltaTime)
                yield return null;
            _markersIn = null;
            if (board == null || board.Level == null || _started) yield break;
            BuildMarkers(board);
        }

        private void BuildMarkers(HexBoard board)
        {
            float hs = board.Level.hexSize;
            const float line = 0.97f, glow = 0.12f, body = 0.9f;                 // the Jester's sizes
            if (_outlineMesh == null) _outlineMesh = JesterBoss.HexBand(hs * (line - glow), hs * line, hs * (line + glow), "Strike Outline");
            if (_shadeMesh == null) _shadeMesh = JesterBoss.HexBand(hs * (line - glow * 1.9f), hs * line, hs * (line + glow * 1.9f), "Strike Outline Shade");
            if (_beamMesh == null) _beamMesh = JesterBoss.HexPrism(hs * body, 1f, "Strike Beam");
            if (_poolMesh == null) _poolMesh = JesterBoss.HexDisc(hs * body, "Strike Light Pool");

            _markerRoot = new GameObject("Watchmaker Markers").transform;
            _markerRoot.SetParent(board.transform, false);
            _fade = 0f;

            for (int i = 0; i < _spots.Count; i++)
            {
                var m = new Marker { root = new GameObject($"Strike {i + 1}").transform };
                m.root.SetParent(_markerRoot, false);
                Vector3 p = _spots[i].ToWorld(hs);
                p.y = JesterBoss.TileTop(board, _spots[i]) + markerLift;
                m.root.localPosition = p;

                m.shade = Piece(m.root, "Outline Shade", _shadeMesh, JesterBoss.GlowMaterial(), -0.002f);
                m.shade.sortingOrder = -1;
                m.outline = Piece(m.root, "Outline", _outlineMesh, JesterBoss.GlowMaterial(), 0f);
                m.pool = Piece(m.root, "Light Pool", _poolMesh, JesterBoss.PoolMaterial(), 0.005f);
                m.beam = Piece(m.root, "Light Column", _beamMesh, JesterBoss.BeamMaterial(), 0f);

                var text = new GameObject("Number").AddComponent<TextMeshPro>();
                text.transform.SetParent(m.root, false);
                text.transform.localPosition = Vector3.up * (numberHeight * hs);
                text.rectTransform.sizeDelta = new Vector2(3f, 2f);
                if (numberFont != null) text.font = numberFont;
                text.fontSize = numberSize;
                text.alignment = TextAlignmentOptions.Center;
                text.raycastTarget = false;
                text.sortingOrder = 1;
                m.number = text;
                _markers.Add(m);
            }
            RetargetMarkers();
            DrawMarkers();
        }

        private static MeshRenderer Piece(Transform parent, string pieceName, Mesh mesh, Material mat, float y)
        {
            var go = new GameObject(pieceName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.up * y;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return r;
        }

        /// <summary>The cane moved: new numbers, and the light column rises on the new target.</summary>
        private void RetargetMarkers()
        {
            int n = _markers.Count;
            for (int i = 0; i < n; i++)
            {
                int wait = ((i - TargetIndex) % n + n) % n;
                _markers[i].number.text = (wait + 1).ToString();
                if (wait == 0) _markers[i].rise = 0f;
            }
        }

        private void Update()
        {
            if (_markerRoot == null) return;
            _fade = Mathf.Min(1f, _fade + Time.unscaledDeltaTime / Mathf.Max(0.01f, markerFadeDuration));
            DrawMarkers();
        }

        private void DrawMarkers()
        {
            Camera cam = GameCamera.Current;
            float hs = Level != null ? Level.hexSize : 1f;
            for (int i = 0; i < _markers.Count; i++)
            {
                var m = _markers[i];
                bool target = i == TargetIndex;
                Color c = m.struck ? dangerColor : !target ? waitingColor : HasResourceLeft(_spots[i]) ? dangerColor : targetColor;
                float alpha = _fade * (target || m.struck || IsStanding(_spots[i]) ? 1f : emptyAlpha);

                Tint(m, m.shade, Color.black, 0.6f * alpha);
                Tint(m, m.outline, c, alpha);

                m.rise = Mathf.MoveTowards(m.rise, target ? 1f : 0f, Time.unscaledDeltaTime / beamRiseDuration);
                float k = Mathf.SmoothStep(0f, 1f, m.rise);
                m.beam.enabled = m.pool.enabled = k > 0.001f;
                m.beam.transform.localScale = new Vector3(1f, Mathf.Max(0.001f, k * beamHeight * hs), 1f);
                Tint(m, m.beam, c, _fade);
                Tint(m, m.pool, c, 0.8f * _fade * k);

                m.number.color = new Color(1f, 0.96f, 0.88f, alpha);
                if (cam != null) m.number.transform.rotation = cam.transform.rotation;      // always readable
            }
        }

        private static void Tint(Marker m, Renderer r, Color c, float alpha)
        {
            c.a = Mathf.Clamp01(alpha);
            m.block.Clear();
            m.block.SetColor("_BaseColor", c);
            m.block.SetColor("_Color", c);
            r.SetPropertyBlock(m.block);
        }

        private void DestroyMarkers()
        {
            if (_markersIn != null) StopCoroutine(_markersIn);
            _markersIn = null;
            _markers.Clear();
            if (_markerRoot != null) Destroy(_markerRoot.gameObject);
            _markerRoot = null;
        }
    }
}
