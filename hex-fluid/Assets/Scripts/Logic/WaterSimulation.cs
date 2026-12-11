using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// The water flow, as a DEBI: an amount of water that moves as one stream.
    ///
    /// Rules (worked out by FlowSolver, judged here):
    ///   - Every Source gives its debi (e.g. 6). It runs straight down the board
    ///     (flowDirection); if that's closed it turns lower-right, then lower-left;
    ///     with nowhere to go it pools. It never splits by itself.
    ///   - Edge items act through their edge (GetEdgeFlow): Block (wall) closes the
    ///     edge, Force (chute / bridge / tunnel) takes all the water that way. A fixed
    ///     map wall always blocks. A divider stands on a tile (GetTileFlow): straight
    ///     down is shut and the water is halved lower-left + lower-right.
    ///   - Terrain (see ResourceRules): standing Stone blocks, standing Wood soaks up a
    ///     fixed amount. Harvested, both let water through untouched (rubble still blocks).
    ///   - Streams that meet add up. No loss with distance.
    ///   - A City (house) overflows once LevelData.cityOverflow water gets in = LOSE,
    ///     the moment the visible water brings it there.
    ///   - A Goal (graveyard) takes any amount. When the water has settled: every goal
    ///     holds at least its requirement (and no house overflowed) = WIN, otherwise
    ///     LOSE (goal not reached). A level with no Goal wins by keeping houses dry.
    ///
    /// How it plays: StartSimulation() works the whole flood out up front with the
    /// rules above (which tile gets water on which step, and from where), then plays
    /// it back on one continuous clock, WaterTime, measured in tiles. The water
    /// front sweeps smoothly across the board like a baked fluid simulation instead
    /// of jumping one ring of tiles at a time. LOSE fires when the visible water
    /// reaches a city; WIN (or LOSE, goal not reached) when it has settled.
    ///
    /// Look: every tile the water will reach gets a FloodedTile, which sinks it just
    /// ahead of the front. The water is one continuous 3D surface (WaterBody) over the
    /// whole flood; its shader reveals it per pixel from the shared clock, so the
    /// flood reads as one body.
    ///
    /// Stage: the flood moves through FloodStage (Cloudburst -> Flooding ->
    /// Contained / CityFlooded) and announces each change on StageChanged. A
    /// FloodStageBadge written on the table shows it; one is created automatically
    /// if the scene has none.
    ///
    /// Setup:
    ///   - Put this on your board object (or any object) and assign 'board' (your HexBoard).
    ///   - Call StartSimulation() to begin — wire your Start button's onClick to it.
    ///     (Turn on 'autoStart' to test without the button.)
    /// </summary>
    /// <summary>Where the flood is at, for HUD / sound / anything that wants to react.</summary>
    public enum FloodStage
    {
        Calm,           // nothing yet (the board is still landing)
        Cloudburst,     // the source has burst: water is welling up, waiting for Start
        Flooding,       // the water is running across the board
        Contained,      // reached the goal and settled without reaching a city: WIN
        CityFlooded,    // the water reached a city: LOSE
        GoalMissed,     // settled without ever reaching the goal: LOSE
    }

    /// <summary>Why a level was lost.</summary>
    public enum LoseReason
    {
        None,
        CityFlooded,    // the water reached a city
        GoalNotReached, // the water settled without reaching every goal tile
    }

    public class WaterSimulation : MonoBehaviour
    {
        /// <summary>Shader global holding WaterTime, read by FlowingWater.shader.</summary>
        public static readonly int WaterTimeId = Shader.PropertyToID("_HexWaterTime");

        /// <summary>Arrival time used for sources: wet long before the clock starts.</summary>
        public const float AlwaysWet = -10f;

        [Header("References")]
        [Tooltip("Your HexBoard — provides the level, hexSize, and coordinate space.")]
        public HexBoard board;

        [Tooltip("Placed items (barricades/bridges). Auto-found if empty. Optional.")]
        public ItemPlacementSystem items;

        [Tooltip("Knows which resource tiles were harvested (harvested wood blocks the water). Auto-found if empty.")]
        public HexHarvester harvester;

        [Header("Stage badge")]
        [Tooltip("Show the flood stage (Cloudburst, Flooding commenced...) etched onto the table beside the board. Created automatically if the scene has no FloodStageBadge.")]
        public bool showStageBadge = true;

        [Tooltip("Show the debi numbers on the board (what each terrain does, how much crossed each edge, graveyard fill). Adds a FlowReadout if the scene has none.")]
        public bool showFlowNumbers = true;

        [Header("Per-tile indicator (old)")]
        [Tooltip("Also mark each tile the water reaches with the prefab / blue plane below. Off by default: the stage badge replaces it.")]
        public bool showTileIndicators = false;

        [Tooltip("Per-tile indicator prefab. Empty = a generated blue plane.")]
        public GameObject waterPlanePrefab;

        [Tooltip("How high above the tiles the per-tile indicator sits.")]
        public float waterYOffset = 2f;

        public Color waterColor = new Color(0.2f, 0.5f, 1f, 1f);

        [Tooltip("Blue plane size as a multiple of hexSize.")]
        public float planeSizeFactor = 1.8f;

        [Header("Flooded tiles")]
        [Tooltip("Sink flooded tiles and show flowing water on them.")]
        public bool floodVisuals = true;

        [Tooltip("Flowing water material. Empty = Resources/FlowingWater.")]
        public Material flowMaterial;

        [Tooltip("How far a flooded tile sinks (board units). More = deeper, bluer water over it.")]
        public float sinkDepth = 0.22f;

        [Tooltip("Seconds a tile takes to sink. It finishes just as the water front reaches it.")]
        [Min(0.01f)] public float sinkDuration = 0.4f;

        [Tooltip("ON = measure the tile model and put the water just below the top of the unsunk tiles around it. OFF = use Flow Surface Height.")]
        public bool autoSurfaceHeight = true;

        [Tooltip("Auto mode: how far below the unsunk tile tops the water surface sits.")]
        public float waterBelowGround = 0.04f;

        [Tooltip("Manual mode: height of the water above a sunk tile's pivot (board units).")]
        public float flowSurfaceHeight = 0.12f;

        [Tooltip("Show source tiles already flooded (sunk, with water) as soon as the board lands.")]
        public bool floodSourcesOnLoad = true;

        [Header("Flow")]
        [Tooltip("Seconds the water front takes to advance one tile.")]
        [Min(0.05f)] public float stepInterval = 1.2f;

        [Tooltip("Local direction that counts as 'down' the board. Default -Z. Flip it if your source ends up at the bottom.")]
        public Vector3 flowDirection = new Vector3(0f, 0f, -1f);

        [Tooltip("OFF (new): the water moves as one stream, one tile at a time: straight down, else lower-right, else lower-left. ON (old): it spreads to every open downhill neighbour at once, the debi shared equally between them.")]
        public bool spreadToNeighbors = false;

        [Tooltip("Start as soon as each level is built (for testing). Normally the Start button calls StartSimulation().")]
        public bool autoStart = false;

        public bool Running { get; private set; }
        public bool Won { get; private set; }
        public bool Lost { get; private set; }

        /// <summary>Why the level was lost (None while not lost).</summary>
        public LoseReason LostBecause { get; private set; }

        /// <summary>How many goal tiles hold enough water so far / the level has.</summary>
        public int GoalsReached { get; private set; }
        public int GoalCount { get; private set; }

        /// <summary>Water the visible flood has brought to the goals so far / how much they need in total.</summary>
        public float GoalFill { get; private set; }
        public int GoalNeed { get; private set; }

        /// <summary>The house that overflowed (when LostBecause == CityFlooded).</summary>
        public HexCoord? FloodedCity { get; private set; }

        /// <summary>The worked-out flow of the current run (amounts per edge / tile). Null before the first run.</summary>
        public FlowSolver Flow => _planned ? _solver : null;

        /// <summary>Water the visible flood has brought into this tile so far.</summary>
        public float RevealedInflow(HexCoord c) => _revealedFill.TryGetValue(c, out float v) ? v : 0f;

        /// <summary>True once the visible water has crossed this edge.</summary>
        public bool IsRevealed(FlowEdgeInfo e) => e != null && WaterTime >= e.step - 0.5f;

        /// <summary>Fires when a run's flow has been worked out (right after Start).</summary>
        public event Action FlowPlanned;

        /// <summary>The playback clock, in tiles: water reaches a tile's centre at its arrival step.</summary>
        public float WaterTime { get; private set; }

        /// <summary>Where the flood is at right now.</summary>
        public FloodStage Stage { get; private set; } = FloodStage.Calm;

        /// <summary>
        /// True while anyone holds the flood paused (see Pause). The water front, the
        /// sinking tiles and the win / lose checks all wait; the surface keeps rippling.
        /// </summary>
        public bool Paused => _pausers.Count > 0;

        private readonly HashSet<object> _pausers = new HashSet<object>();

        /// <summary>
        /// Holds the flood where it is (e.g. while the camera looks at a boss). Pass
        /// yourself as 'owner' and call Resume(owner) when done; the flood runs again
        /// once every owner has resumed. A level change clears all pauses.
        /// </summary>
        public void Pause(object owner)
        {
            if (owner != null) _pausers.Add(owner);
        }

        /// <summary>Lets go of a Pause(owner). Safe to call when that owner isn't pausing.</summary>
        public void Resume(object owner)
        {
            if (owner != null) _pausers.Remove(owner);
        }

        /// <summary>Fires once when the player wins.</summary>
        public event Action WonEvent;
        /// <summary>Fires once when the player loses.</summary>
        public event Action LostEvent;
        /// <summary>Fires whenever the flood moves to a new stage.</summary>
        public event Action<FloodStage> StageChanged;

        private LevelData Level => board != null ? board.Level : null;
        private Transform Root => board != null ? board.transform : transform;
        private float HexSize => Level != null ? Level.hexSize : 1f;

        // The planned flood: every tile the water will reach, and on which step.
        private readonly HashSet<HexCoord> _flooded = new HashSet<HexCoord>();
        private readonly Dictionary<HexCoord, int> _arrival = new Dictionary<HexCoord, int>();
        // For each flooded tile, the neighbours its water came in from.
        private readonly Dictionary<HexCoord, HashSet<HexCoord>> _cameFrom = new Dictionary<HexCoord, HashSet<HexCoord>>();
        // Tiles the visible water has actually reached so far.
        private readonly HashSet<HexCoord> _reached = new HashSet<HexCoord>();

        // The debi plan, and how much of each tile's water the visible flood has brought so far.
        private readonly FlowSolver _solver = new FlowSolver();
        private bool _planned;
        private readonly Dictionary<HexCoord, float> _revealedFill = new Dictionary<HexCoord, float>();
        private readonly Dictionary<HexCoord, int> _revealedCount = new Dictionary<HexCoord, int>();

        private readonly Dictionary<HexCoord, GameObject> _waterViews = new Dictionary<HexCoord, GameObject>();
        private readonly Dictionary<HexCoord, FloodedTile> _tileViews = new Dictionary<HexCoord, FloodedTile>();
        private readonly Dictionary<Mesh, float> _meshTop = new Dictionary<Mesh, float>();
        private Transform _waterRoot;
        private WaterBody _waterBody;
        private Coroutine _run;
        private Coroutine _sourcesRun;
        private float _endTime;      // the result is decided here
        private float _visualEnd;    // the water has fully settled here (a little later)

        private void OnEnable()
        {
            if (board == null) return;
            board.LevelLoaded += OnLevelLoaded;
            board.LevelUnloading += ResetFlood;
        }

        private void OnDisable()
        {
            if (board == null) return;
            board.LevelLoaded -= OnLevelLoaded;
            board.LevelUnloading -= ResetFlood;
        }

        private void Start()
        {
            SetWaterTime(0f);
            if (showStageBadge && FindFirstObjectByType<FloodStageBadge>() == null)
                new GameObject("FloodStageBadge").AddComponent<FloodStageBadge>().simulation = this;
            if (showFlowNumbers && FindFirstObjectByType<FlowReadout>() == null)
                gameObject.AddComponent<FlowReadout>().simulation = this;
        }

        /// <summary>
        /// A new level was built (the first one, or the next after a win): throw away
        /// the old flood and start over on the fresh board.
        /// </summary>
        private void OnLevelLoaded(LevelData level)
        {
            ResetFlood();
            if (autoStart) StartSimulation();
            else if (floodSourcesOnLoad) _sourcesRun = StartCoroutine(FloodSourcesWhenBoardReady());
        }

        /// <summary>
        /// Waits for HexBoard to spawn the source tiles AND for them to finish dropping
        /// in, then shows them flooded, so the water never hangs over an empty table.
        /// </summary>
        private IEnumerator FloodSourcesWhenBoardReady()
        {
            if (Level == null || board == null) yield break;

            float giveUp = Time.time + 10f;
            while (!Running && !SourcesLanded() && Time.time < giveUp) yield return null;
            if (Running || !SourcesLanded()) yield break;       // the simulation got there first

            ClearWater();
            Level.BuildLookups();
            SeedSources();
            CreateWaterRoot();
            SpawnPlannedViews();
            SetStage(FloodStage.Cloudburst);
        }

        /// <summary>Every source tile exists and has finished its drop-in animation.</summary>
        private bool SourcesLanded()
        {
            foreach (var t in Level.tiles)
            {
                if (t.role != TileRole.Source) continue;
                var tile = board.GetTileObject(t.coord);
                if (tile == null || tile.GetComponent<TileDropAnimator>() != null) return false;
            }
            return true;
        }

        private void CreateWaterRoot()
        {
            _waterRoot = new GameObject("WaterSim").transform;
            _waterRoot.SetParent(Root, false);
        }

        // =====================================================================
        // Control
        // =====================================================================

        /// <summary>Stops and removes the current flood (the level is leaving, or a new one just arrived).</summary>
        private void ResetFlood()
        {
            StopSimulation();
            if (_sourcesRun != null) StopCoroutine(_sourcesRun);
            _sourcesRun = null;
            ClearWater();
            ResetResult();
            SetWaterTime(0f);
            _pausers.Clear();
            SetStage(FloodStage.Calm);
        }

        private void ResetResult()
        {
            Won = Lost = false;
            LostBecause = LoseReason.None;
            FloodedCity = null;
            GoalsReached = 0;
            GoalCount = 0;
            GoalFill = 0f;
            GoalNeed = 0;
            if (Level != null)
                foreach (var t in Level.tiles)
                    if (t.role == TileRole.Goal) { GoalCount++; GoalNeed += Level.FlowOf(t); }
        }

        /// <summary>Begin the water flow from the start. Hook your Start button to this.</summary>
        public void StartSimulation()
        {
            if (board != null && board.IsChangingLevel) return;  // between levels: nothing to flood yet
            if (Level == null)
            {
                // A level is assigned but not built yet (e.g. still on the main menu): nothing to flood.
                if (board == null || board.level == null)
                    Debug.LogError("WaterSimulation: assign a HexBoard that has a LevelData.", this);
                return;
            }

            StopSimulation();
            ClearWater();
            Level.BuildLookups();
            if (items == null) items = FindFirstObjectByType<ItemPlacementSystem>();
            if (harvester == null) harvester = FindFirstObjectByType<HexHarvester>();
            ResetResult();

            int lastStep = PlanFlood();
            _endTime = lastStep + 0.5f;                          // the last tiles are full

            CreateWaterRoot();
            SpawnPlannedViews();
            // Keep the clock running past the result until the far corners are full and the foam has faded.
            _visualEnd = Mathf.Max(_endTime, (_waterBody != null ? _waterBody.MaxArrival : _endTime) + 1.5f);

            SetWaterTime(0f);
            Running = true;
            SetStage(FloodStage.Flooding);
            FlowPlanned?.Invoke();
            RevealReached();                                     // the sources' own water
            _run = StartCoroutine(RunFlow());
        }

        public void StopSimulation()
        {
            if (_run != null) StopCoroutine(_run);
            _run = null;
            Running = false;
        }

        /// <summary>Plays the planned flood back on one smooth clock.</summary>
        private IEnumerator RunFlow()
        {
            bool decided = false;
            while (true)
            {
                if (!decided && WaterTime >= _endTime)
                {
                    decided = true;
                    RevealAll();                                 // count every last drop before judging
                    if (!Lost)                                   // settled and no house overflowed...
                    {
                        if (GoalsReached >= GoalCount) Win();    // ...and every graveyard got enough
                        else Lose(LoseReason.GoalNotReached);
                    }
                }
                if (WaterTime >= _visualEnd) break;

                yield return null;
                if (Paused) continue;                            // held (e.g. a boss cutscene): the clock waits
                SetWaterTime(Mathf.Min(_visualEnd, WaterTime + Time.deltaTime / Mathf.Max(0.05f, stepInterval)));
                RevealReached();
            }

            Running = false;
            _run = null;
        }

        private void SetWaterTime(float t)
        {
            WaterTime = t;
            Shader.SetGlobalFloat(WaterTimeId, t);
        }

        /// <summary>
        /// A batch of water counts as arrived once the front crosses into its tile (half
        /// a tile before the centre). That's when a tile's indicator appears, a house
        /// fills (and overflows) and a graveyard's count goes up.
        /// </summary>
        private void RevealReached() => Reveal(WaterTime);

        private void RevealAll() => Reveal(float.MaxValue);

        private void Reveal(float time)
        {
            foreach (var kv in _arrival)
            {
                if (_reached.Contains(kv.Key) || time < kv.Value - 0.5f) continue;
                _reached.Add(kv.Key);
                if (showTileIndicators) _waterViews[kv.Key] = SpawnWater(kv.Key);
            }
            if (!_planned) return;

            foreach (var kv in _solver.deliveries)
            {
                _revealedCount.TryGetValue(kv.Key, out int done);
                if (done >= kv.Value.Count) continue;
                _revealedFill.TryGetValue(kv.Key, out float fill);
                while (done < kv.Value.Count && time >= kv.Value[done].step - 0.5f)
                    fill += kv.Value[done++].amount;
                _revealedCount[kv.Key] = done;
                _revealedFill[kv.Key] = fill;

                HexTileData td = Level.GetTile(kv.Key);
                if (!Lost && td.role == TileRole.City && fill >= Level.FlowOf(td) - FlowSolver.Epsilon)
                {
                    FloodedCity = kv.Key;
                    Lose(LoseReason.CityFlooded);
                }
            }
            UpdateGoals();
        }

        private void UpdateGoals()
        {
            GoalFill = 0f;
            GoalsReached = 0;
            foreach (var t in Level.tiles)
            {
                if (t.role != TileRole.Goal) continue;
                float fill = RevealedInflow(t.coord);
                GoalFill += fill;
                if (fill >= Level.FlowOf(t) - FlowSolver.Epsilon) GoalsReached++;
            }
        }

        // =====================================================================
        // Flow rules (worked out up front, by FlowSolver)
        // =====================================================================

        private void SeedSources()
        {
            _flooded.Clear();
            _arrival.Clear();
            _cameFrom.Clear();
            _reached.Clear();
            foreach (var t in Level.tiles)
                if (t.role == TileRole.Source) { _flooded.Add(t.coord); _arrival[t.coord] = 0; }
        }

        /// <summary>
        /// Works out the whole run with FlowSolver: how much water crosses every edge
        /// and when it gets everywhere. Fills the tile plan the visuals read. Returns
        /// the last step.
        /// </summary>
        private int PlanFlood()
        {
            SeedSources();
            _solver.level = Level;
            _solver.isHarvested = harvester != null ? (Func<HexCoord, bool>)harvester.IsHarvested : null;
            _solver.edgeFlow = items != null ? (Func<HexCoord, HexCoord, EdgeFlow>)items.GetEdgeFlow : null;
            _solver.flowTarget = items != null ? (Func<HexCoord, HexCoord, HexCoord>)items.GetFlowTarget : null;
            _solver.tileFlow = items != null ? (Func<HexCoord, TileFlow>)items.GetTileFlow : null;
            _solver.downDirection = DownDirection;
            _solver.rightDirection = ScreenRight();
            _solver.spreadToNeighbors = spreadToNeighbors;
            _solver.Solve();
            _planned = true;

            foreach (var kv in _solver.arrival)
            {
                _flooded.Add(kv.Key);
                _arrival[kv.Key] = kv.Value;
            }
            foreach (var kv in _solver.cameFrom)
                _cameFrom[kv.Key] = new HashSet<HexCoord>(kv.Value);
            return _solver.LastStep;
        }

        /// <summary>Board-space direction the water runs.</summary>
        public Vector3 DownDirection => flowDirection.sqrMagnitude > 0.0001f ? flowDirection : Vector3.back;

        /// <summary>
        /// Hex direction indices for straight down, lower-right and lower-left as the
        /// player sees them now (-1 = none). Used to aim a chute.
        /// </summary>
        public void GetLowerDirections(out int straight, out int lowerRight, out int lowerLeft) =>
            FlowSolver.FindLowerDirections(DownDirection, ScreenRight(), out straight, out lowerRight, out lowerLeft);

        /// <summary>
        /// The board direction that shows as "right" through the game camera, so
        /// water that turns goes lower-right on screen first. Board +X without a camera.
        /// </summary>
        public Vector3 ScreenRight()
        {
            Camera cam = GameCamera.Current;
            if (cam == null) return Vector3.right;
            Vector3 r = Root.InverseTransformDirection(cam.transform.right);
            r.y = 0f;
            return r.sqrMagnitude > 1e-6f ? r.normalized : Vector3.right;
        }

        // =====================================================================
        // Visuals
        // =====================================================================

        /// <summary>
        /// Sets up the whole run's look: a FloodedTile on every tile in the plan (sinks
        /// it just ahead of the front) and one WaterBody surface over all of them.
        /// </summary>
        private void SpawnPlannedViews()
        {
            if (!floodVisuals) return;
            Material mat = FlowMaterial();
            if (mat == null) return;

            var flows = new List<WaterBody.TileFlow>();
            float level = float.NaN;
            float sinkLength = sinkDuration / Mathf.Max(0.05f, stepInterval);

            foreach (var c in _flooded)
            {
                bool source = !_cameFrom.ContainsKey(c);
                int arrival = _arrival[c];
                flows.Add(new WaterBody.TileFlow
                {
                    coord = c,
                    arrival = arrival,
                    parents = source ? new HexCoord[0] : new List<HexCoord>(_cameFrom[c]).ToArray(),
                    flow = FlowOf(c),
                });

                GameObject tile = board != null ? board.GetTileObject(c) : null;
                if (tile == null) continue;

                float restY = c.ToWorld(HexSize).y;
                if (float.IsNaN(level)) level = SurfaceLevelFor(tile, restY);

                var old = tile.GetComponent<FloodedTile>();
                if (old != null) DestroyImmediate(old);           // left over from a previous run

                float sinkEnd = source ? AlwaysWet : arrival - 0.35f;
                var view = tile.AddComponent<FloodedTile>();
                view.Init(this, restY, sinkDepth, sinkEnd - sinkLength, sinkEnd);
                _tileViews[c] = view;
            }
            if (float.IsNaN(level)) return;

            var go = new GameObject("WaterBody");
            go.transform.SetParent(_waterRoot, false);
            go.transform.localPosition = new Vector3(0f, level, 0f);   // one level everywhere
            _waterBody = go.AddComponent<WaterBody>();
            var boardTiles = new HashSet<HexCoord>();               // banks only where water meets dry tiles, not the board's outside
            foreach (var t in Level.tiles) boardTiles.Add(t.coord);
            _waterBody.Build(mat, HexSize, flows, boardTiles);
        }

        /// <summary>
        /// Points a tile's water downstream: towards the tiles it feeds, or onward from
        /// where it came in, or the board's flow direction for a lone source.
        /// </summary>
        private Vector2 FlowOf(HexCoord cur)
        {
            Vector3 sum = Vector3.zero;
            foreach (var kv in _cameFrom)                            // every tile this one feeds (a tunnel's may be 2 away)
                if (kv.Value.Contains(cur))
                    sum += (kv.Key.ToWorld(HexSize) - cur.ToWorld(HexSize)).normalized;

            Vector2 dir = new Vector2(sum.x, sum.z);
            if (dir.sqrMagnitude < 1e-6f && _cameFrom.TryGetValue(cur, out var inflow))
            {
                foreach (var f in inflow) sum += cur.ToWorld(HexSize) - f.ToWorld(HexSize);
                dir = new Vector2(sum.x, sum.z);
            }
            if (dir.sqrMagnitude < 1e-6f)
            {
                Vector3 d = flowDirection.sqrMagnitude > 0.0001f ? flowDirection : Vector3.back;
                dir = new Vector2(d.x, d.z);
            }
            return dir.normalized;
        }

        /// <summary>Board-space height of the water surface over a tile resting at restY.</summary>
        private float SurfaceLevelFor(GameObject tile, float restY)
        {
            float manual = restY - sinkDepth + flowSurfaceHeight;
            if (!autoSurfaceHeight) return manual;
            float top = TileTopAbovePivot(tile);
            if (float.IsNaN(top) || float.IsInfinity(top) || Mathf.Abs(top) > 100f) return manual; // bad measurement
            return restY + top - waterBelowGround;              // just under the dry tiles' tops
        }

        /// <summary>
        /// How far the top of the tile's base hex is above its pivot, in board units.
        /// Uses the tile's own mesh (the first one), so houses / trees on it don't count.
        /// </summary>
        private float TileTopAbovePivot(GameObject tile)
        {
            var mf = tile.GetComponent<MeshFilter>();
            if (mf == null) mf = tile.GetComponentInChildren<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return float.NaN;

            if (!_meshTop.TryGetValue(mf.sharedMesh, out float top))
            {
                // Mesh bounds work even when the model isn't Read/Write enabled (vertices don't, at runtime).
                Bounds b = mf.sharedMesh.bounds;
                top = float.MinValue;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    top = Mathf.Max(top, Root.InverseTransformPoint(mf.transform.TransformPoint(corner)).y - tile.transform.localPosition.y);
                }
                _meshTop[mf.sharedMesh] = top;
            }
            return top;
        }

        private Material FlowMaterial()
        {
            if (flowMaterial == null) flowMaterial = Resources.Load<Material>("FlowingWater");
            if (flowMaterial == null && floodVisuals)
            {
                floodVisuals = false;
                Debug.LogWarning("WaterSimulation: no flowing water material. Assign 'flowMaterial' or keep Resources/FlowingWater.mat.", this);
            }
            return flowMaterial;
        }

        /// <summary>The old per-tile indicator above a tile the water reached: the prefab, else a blue plane.</summary>
        private GameObject SpawnWater(HexCoord c)
        {
            GameObject go = waterPlanePrefab != null ? Instantiate(waterPlanePrefab, _waterRoot) : MakeBluePlane(_waterRoot);
            go.name = $"Water {c}";
            go.transform.localPosition = c.ToWorld(HexSize, waterYOffset);
            go.transform.localRotation = Quaternion.identity;
            return go;
        }

        private GameObject MakeBluePlane(Transform parent)
        {
            // Unity's Plane primitive lies flat (faces up) and is 10x10 units.
            var go = GameObject.CreatePrimitive(PrimitiveType.Plane);
            var col = go.GetComponent<Collider>();
            if (col != null) DestroySafe(col);

            go.transform.SetParent(parent, false);
            float s = (HexSize * planeSizeFactor) / 10f;
            go.transform.localScale = new Vector3(s, 1f, s);

            go.GetComponent<MeshRenderer>().sharedMaterial = new Material(BorrowBaseMaterial()) { color = waterColor };
            return go;
        }

        private static Material BorrowBaseMaterial()
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var mat = tmp.GetComponent<MeshRenderer>().sharedMaterial;
            DestroySafe(tmp);
            return mat;
        }

        public void ClearWater()
        {
            foreach (var w in _waterViews.Values) if (w) DestroySafe(w);
            _waterViews.Clear();
            foreach (var v in _tileViews.Values) if (v) v.Restore();
            _tileViews.Clear();
            _flooded.Clear();
            _arrival.Clear();
            _cameFrom.Clear();
            _reached.Clear();
            _solver.Clear();
            _planned = false;
            _revealedFill.Clear();
            _revealedCount.Clear();
            if (_waterRoot) DestroySafe(_waterRoot.gameObject);  // takes the WaterBody with it
            _waterRoot = null;
            _waterBody = null;
        }

        private void SetStage(FloodStage stage)
        {
            if (stage == Stage) return;
            Stage = stage;
            StageChanged?.Invoke(stage);
        }

        private void Win()
        {
            Won = true;
            Debug.Log($"WIN — the graveyard got {FlowSolver.Format(GoalFill)}/{GoalNeed} and no house overflowed.", this);
            SetStage(FloodStage.Contained);
            WonEvent?.Invoke();
        }

        /// <summary>The water keeps flowing to the end of the plan; the result is already decided.</summary>
        private void Lose(LoseReason reason)
        {
            Lost = true;
            LostBecause = reason;
            if (reason == LoseReason.GoalNotReached)
            {
                Debug.Log($"LOSE — the water settled with too little in the graveyard ({FlowSolver.Format(GoalFill)}/{GoalNeed}).", this);
                SetStage(FloodStage.GoalMissed);
            }
            else
            {
                Debug.Log($"LOSE — the house at {FloodedCity} overflowed ({FlowSolver.Format(FloodedCity.HasValue ? RevealedInflow(FloodedCity.Value) : 0f)} water got in).", this);
                SetStage(FloodStage.CityFlooded);
            }
            LostEvent?.Invoke();
        }

        private static void DestroySafe(UnityEngine.Object o)
        {
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }
    }
}
