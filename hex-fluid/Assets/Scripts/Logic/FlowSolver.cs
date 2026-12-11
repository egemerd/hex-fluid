using System;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>A directed edge the water crossed: from -> to (to may be 2 tiles away for a tunnel).</summary>
    public struct FlowEdge : IEquatable<FlowEdge>
    {
        public HexCoord from, to;
        public FlowEdge(HexCoord from, HexCoord to) { this.from = from; this.to = to; }
        public bool Equals(FlowEdge o) => from == o.from && to == o.to;
        public override bool Equals(object obj) => obj is FlowEdge o && Equals(o);
        public override int GetHashCode() => from.GetHashCode() * 31 + to.GetHashCode();
        public override string ToString() => $"{from}->{to}";
    }

    /// <summary>How much water crossed one edge, and on which step it first did.</summary>
    public class FlowEdgeInfo
    {
        public FlowEdge edge;
        public float amount;
        public int step;      // the step the water arrives at 'to'
    }

    /// <summary>One batch of water arriving at a tile.</summary>
    public struct FlowDelivery
    {
        public int step;
        public float amount;
        public HexCoord from;
        public bool hasFrom;  // false for a source's own water
    }

    /// <summary>
    /// The "debi" water rules, worked out in one go. Pure logic: no scene, no
    /// visuals, so the simulation, the readout and tests all share it.
    ///
    /// The water is a NUMBER (debi) that is kept as it moves:
    ///   - Every Source gives its debi (LevelData.FlowOf). It moves as one stream
    ///     and never splits on its own.
    ///   - Each tile sends its water on, in this order:
    ///       1. Chute / bridge / tunnel (Force edge): all of it goes that way (shared
    ///          equally if there are several). Ignores the downhill rule.
    ///       2. Divider standing on the tile: straight down is shut, it's halved
    ///          between lower-left and lower-right.
    ///       3. Otherwise straight down; if that's closed, lower-right, then
    ///          lower-left (LevelData.autoTurn). Nothing open = it pools there.
    ///          With spreadToNeighbors on (the old way) it goes to all three open
    ///          downhill neighbours at once instead, shared equally.
    ///   - Closed means: off the board, a map wall / barricade or Block item on the
    ///     edge, or a tile that blocks (standing Stone, rubble).
    ///   - The debi only drops by being divided or by passing standing Wood, which
    ///     soaks up a fixed amount in total. No loss with distance.
    ///   - Streams that meet add up (each batch is routed on its own; since routing is
    ///     linear the totals are the same as merging them).
    ///   - Goal (graveyard) and City (house) take everything that reaches them; the
    ///     water stops there. Whether that wins or loses is for the caller to judge.
    /// </summary>
    public class FlowSolver
    {
        public const float Epsilon = 0.001f;
        private const int MaxSteps = 1000;      // guards against chute loops

        // ---- Inputs ----------------------------------------------------------
        public LevelData level;
        /// <summary>Harvested (broken) tiles. Null = none.</summary>
        public Func<HexCoord, bool> isHarvested;
        /// <summary>What a placed item does on the edge from -> to. Null = no items.</summary>
        public Func<HexCoord, HexCoord, EdgeFlow> edgeFlow;
        /// <summary>Where Force water across from -> to lands (a tunnel goes further). Null = 'to'.</summary>
        public Func<HexCoord, HexCoord, HexCoord> flowTarget;
        /// <summary>What an item standing on a tile does (divider). Null = no tile items.</summary>
        public Func<HexCoord, TileFlow> tileFlow;
        /// <summary>Board-space direction the water runs ("down").</summary>
        public Vector3 downDirection = Vector3.forward;
        /// <summary>Board-space direction that is "right" on screen (picks lower-right before lower-left).</summary>
        public Vector3 rightDirection = Vector3.right;
        /// <summary>
        /// false (new): one stream, straight down, else lower-right, else lower-left.
        /// true  (old): the water spreads to every open downhill neighbour at once
        /// (straight down and both lower diagonals), the debi shared equally between them.
        /// </summary>
        public bool spreadToNeighbors = false;

        // ---- Results ---------------------------------------------------------
        /// <summary>First step water reaches each tile (sources: 0).</summary>
        public readonly Dictionary<HexCoord, int> arrival = new Dictionary<HexCoord, int>();
        /// <summary>Tiles each wet tile got water from.</summary>
        public readonly Dictionary<HexCoord, HashSet<HexCoord>> cameFrom = new Dictionary<HexCoord, HashSet<HexCoord>>();
        /// <summary>Every batch that arrived at each tile, in step order.</summary>
        public readonly Dictionary<HexCoord, List<FlowDelivery>> deliveries = new Dictionary<HexCoord, List<FlowDelivery>>();
        /// <summary>Total water that entered each tile.</summary>
        public readonly Dictionary<HexCoord, float> inflow = new Dictionary<HexCoord, float>();
        /// <summary>Water soaked up by standing wood.</summary>
        public readonly Dictionary<HexCoord, float> absorbed = new Dictionary<HexCoord, float>();
        /// <summary>Water that had nowhere to go and pooled on its tile.</summary>
        public readonly Dictionary<HexCoord, float> pooled = new Dictionary<HexCoord, float>();
        /// <summary>Water that crossed each edge.</summary>
        public readonly Dictionary<FlowEdge, FlowEdgeInfo> edges = new Dictionary<FlowEdge, FlowEdgeInfo>();

        public int LastStep { get; private set; }

        /// <summary>Hex direction indices for straight down / lower-right / lower-left (-1 = none).</summary>
        public int StraightDir { get; private set; } = -1;
        public int RightDir { get; private set; } = -1;
        public int LeftDir { get; private set; } = -1;

        private struct Batch
        {
            public HexCoord tile, from;
            public bool hasFrom;
            public float amount;
            public int step;
        }

        private readonly Dictionary<(HexCoord, HexCoord, bool), Batch> _next = new Dictionary<(HexCoord, HexCoord, bool), Batch>();
        private readonly Dictionary<HexCoord, float> _absorbLeft = new Dictionary<HexCoord, float>();
        private readonly List<(HexCoord target, float share)> _outs = new List<(HexCoord, float)>();

        // ---- Solve -----------------------------------------------------------

        public void Solve()
        {
            Clear();
            if (level == null) return;
            level.BuildLookups();
            ComputeDirections();

            var current = new List<Batch>();
            foreach (var t in level.tiles)
                if (t.role == TileRole.Source)
                    current.Add(new Batch { tile = t.coord, amount = level.FlowOf(t), step = 0 });

            // Step by step. Batches that reach the same tile from the same tile on the
            // same step are merged, so spreading water can't multiply the work.
            int steps = 0;
            while (current.Count > 0 && steps++ < MaxSteps)
            {
                _next.Clear();
                foreach (var b in current) Receive(b);
                current = new List<Batch>(_next.Values);
            }
            if (steps >= MaxSteps)
                Debug.LogWarning("FlowSolver: the water went round in circles (chutes feeding each other); stopped early.");
        }

        private void Push(Batch b)
        {
            var key = (b.tile, b.from, b.hasFrom);
            if (_next.TryGetValue(key, out var have)) { have.amount += b.amount; _next[key] = have; }
            else _next[key] = b;
        }

        public void Clear()
        {
            arrival.Clear(); cameFrom.Clear(); deliveries.Clear(); inflow.Clear();
            absorbed.Clear(); pooled.Clear(); edges.Clear();
            _next.Clear(); _absorbLeft.Clear();
            LastStep = 0;
        }

        private void Receive(Batch b)
        {
            HexTileData td = level.GetTile(b.tile);
            if (td == null) return;

            // Record it.
            if (!arrival.TryGetValue(b.tile, out int first) || b.step < first) arrival[b.tile] = b.step;
            LastStep = Mathf.Max(LastStep, b.step);
            Add(inflow, b.tile, b.amount);
            if (!deliveries.TryGetValue(b.tile, out var list)) deliveries[b.tile] = list = new List<FlowDelivery>();
            list.Add(new FlowDelivery { step = b.step, amount = b.amount, from = b.from, hasFrom = b.hasFrom });
            if (b.hasFrom)
            {
                if (!cameFrom.TryGetValue(b.tile, out var set)) cameFrom[b.tile] = set = new HashSet<HexCoord>();
                set.Add(b.from);
            }

            // Graveyards and houses take it all; the water stops there.
            if (td.role == TileRole.Goal || td.role == TileRole.City) return;

            float amount = b.amount;

            // Standing wood soaks up a fixed amount (in total, across every stream).
            if (ResourceRules.Absorbs(td, Harvested(b.tile)))
            {
                if (!_absorbLeft.TryGetValue(b.tile, out float left)) left = level.FlowOf(td);
                float take = Mathf.Min(left, amount);
                _absorbLeft[b.tile] = left - take;
                amount -= take;
                if (take > 0f) Add(absorbed, b.tile, take);
            }
            if (amount < Epsilon) return;

            Route(b.tile, b.from, b.hasFrom, amount);
            if (_outs.Count == 0) { Add(pooled, b.tile, amount); return; }

            // Copy: Push doesn't touch _outs, but keep it obvious.
            var outs = _outs.ToArray();
            foreach (var (target, share) in outs)
            {
                if (share < Epsilon) continue;
                int step = b.step + 1;
                var key = new FlowEdge(b.tile, target);
                if (!edges.TryGetValue(key, out var info)) edges[key] = info = new FlowEdgeInfo { edge = key, step = step };
                info.amount += share;
                info.step = Mathf.Min(info.step, step);
                Push(new Batch { tile = target, from = b.tile, hasFrom = true, amount = share, step = step });
            }
        }

        /// <summary>Fills _outs with where this tile's water goes. Empty = it pools.</summary>
        private void Route(HexCoord cur, HexCoord from, bool hasFrom, float amount)
        {
            _outs.Clear();

            // 1. Chutes / tunnels: everything goes through them.
            for (int d = 0; d < 6; d++)
            {
                HexCoord n = cur.Neighbor(d);
                if (EdgeAt(cur, n) != EdgeFlow.Force) continue;
                HexCoord t = Target(cur, n);
                if (hasFrom && t == from) continue;              // never straight back where it came from
                if (!level.HasTile(t) || !level.IsEdgeOpen(cur, n) || BlocksTerrain(t)) continue;
                _outs.Add((t, 0f));
            }
            if (_outs.Count > 0) { Share(amount); return; }

            // 2. Divider standing on the tile: straight down is shut, the water is halved
            //    lower-left + lower-right (a closed side's half goes the other way).
            if (TileAt(cur) == TileFlow.Split)
            {
                foreach (int d in new[] { RightDir, LeftDir })
                {
                    if (d < 0) continue;
                    HexCoord s = cur.Neighbor(d);
                    if (hasFrom && s == from) continue;
                    if (Passable(cur, s)) _outs.Add((s, 0f));
                }
                Share(amount);                                   // none open: it pools on the divider
                return;
            }

            // 3a. Old style: every open downhill neighbour at once, shared equally.
            if (spreadToNeighbors)
            {
                foreach (int d in new[] { StraightDir, RightDir, LeftDir })
                {
                    if (d < 0) continue;
                    HexCoord n = cur.Neighbor(d);
                    if (hasFrom && n == from) continue;
                    if (Passable(cur, n)) _outs.Add((n, 0f));
                }
                Share(amount);                                   // none open: it pools
                return;
            }

            // 3b. New style: straight down, else lower-right, else lower-left.
            int[] order = level.autoTurn ? new[] { StraightDir, RightDir, LeftDir } : new[] { StraightDir };
            foreach (int d in order)
            {
                if (d < 0) continue;
                HexCoord n = cur.Neighbor(d);
                if (hasFrom && n == from) continue;
                if (!Passable(cur, n)) continue;
                _outs.Add((n, amount));
                return;
            }
        }

        private void Share(float amount)
        {
            if (_outs.Count == 0) return;
            float share = amount / _outs.Count;
            for (int i = 0; i < _outs.Count; i++) _outs[i] = (_outs[i].target, share);
        }

        /// <summary>Can water walk from cur into its neighbour n on its own?</summary>
        public bool Passable(HexCoord cur, HexCoord n)
        {
            if (!level.HasTile(n)) return false;
            if (!level.IsEdgeOpen(cur, n)) return false;         // map wall / barricade
            EdgeFlow f = EdgeAt(cur, n);
            if (f == EdgeFlow.Block) return false;
            return !BlocksTerrain(n);
        }

        /// <summary>Standing stone, or rubble.</summary>
        public bool BlocksTerrain(HexCoord c) => ResourceRules.BlocksWater(level.GetTile(c), Harvested(c));

        private bool Harvested(HexCoord c) => isHarvested != null && isHarvested(c);
        private EdgeFlow EdgeAt(HexCoord a, HexCoord b) => edgeFlow != null ? edgeFlow(a, b) : EdgeFlow.Default;
        private HexCoord Target(HexCoord a, HexCoord b) => flowTarget != null ? flowTarget(a, b) : b;
        private TileFlow TileAt(HexCoord c) => tileFlow != null ? tileFlow(c) : TileFlow.Default;

        private static void Add(Dictionary<HexCoord, float> d, HexCoord c, float v)
        {
            d.TryGetValue(c, out float cur);
            d[c] = cur + v;
        }

        /// <summary>
        /// Picks the hex directions for straight down (closest to downDirection) and the
        /// two lower diagonals, the one further along rightDirection first.
        /// </summary>
        private void ComputeDirections()
        {
            FindLowerDirections(downDirection, rightDirection, out int s, out int r, out int l);
            StraightDir = s; RightDir = r; LeftDir = l;
        }

        /// <summary>
        /// Hex direction indices (HexCoord.Directions) for straight down, lower-right and
        /// lower-left, given the board-space "down" and the screen's "right". -1 = none.
        /// </summary>
        public static void FindLowerDirections(Vector3 downDirection, Vector3 rightDirection,
                                               out int straight, out int lowerRight, out int lowerLeft)
        {
            Vector3 down = new Vector3(downDirection.x, 0f, downDirection.z);
            if (down.sqrMagnitude < 1e-6f) down = Vector3.forward;
            down.Normalize();
            Vector3 right = new Vector3(rightDirection.x, 0f, rightDirection.z);
            right -= down * Vector3.Dot(right, down);
            if (right.sqrMagnitude < 1e-6f) right = Vector3.Cross(Vector3.up, down);
            right.Normalize();

            float best = float.MinValue;
            straight = lowerRight = lowerLeft = -1;
            for (int d = 0; d < 6; d++)
            {
                float dot = Vector3.Dot(HexCoord.Directions[d].ToWorld(1f).normalized, down);
                if (dot > best) { best = dot; straight = d; }
            }

            var diag = new List<int>();
            for (int d = 0; d < 6; d++)
            {
                if (d == straight) continue;
                if (Vector3.Dot(HexCoord.Directions[d].ToWorld(1f).normalized, down) > 0.01f) diag.Add(d);
            }
            diag.Sort((a, b) => Vector3.Dot(HexCoord.Directions[b].ToWorld(1f), right)
                       .CompareTo(Vector3.Dot(HexCoord.Directions[a].ToWorld(1f), right)));
            if (diag.Count > 0) lowerRight = diag[0];
            if (diag.Count > 1) lowerLeft = diag[1];
        }

        // ---- Queries ---------------------------------------------------------

        public float InflowOf(HexCoord c) => inflow.TryGetValue(c, out float v) ? v : 0f;

        /// <summary>
        /// Every edge that carried water on its way into 'tile', back to the sources:
        /// "where did this house's water come from".
        /// </summary>
        public HashSet<FlowEdge> PathInto(HexCoord tile)
        {
            var result = new HashSet<FlowEdge>();
            var todo = new Stack<HexCoord>();
            var seen = new HashSet<HexCoord> { tile };
            todo.Push(tile);
            while (todo.Count > 0)
            {
                HexCoord c = todo.Pop();
                foreach (var kv in edges)
                {
                    if (kv.Key.to != c || kv.Value.amount < Epsilon) continue;
                    result.Add(kv.Key);
                    if (seen.Add(kv.Key.from)) todo.Push(kv.Key.from);
                }
            }
            return result;
        }

        /// <summary>Short text for a debi amount: whole numbers plain, halves with one decimal.</summary>
        public static string Format(float v)
        {
            float r = Mathf.Round(v);
            return Mathf.Abs(v - r) < 0.05f ? ((int)r).ToString() : v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
