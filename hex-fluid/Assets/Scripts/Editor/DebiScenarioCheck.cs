#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace HexFluid.EditorTools
{
    /// <summary>
    /// Checks the debi rules against the design brief's example level, without
    /// playing: Window > HexFluid > Check Debi Rules. Prints PASS / FAIL per case.
    ///
    /// The example (water runs +Z, like the scene's WaterSimulation):
    ///
    ///     Source(0,0)=6 -> Rock(0,1) below it; to its side (1,0) -> (1,1) empty
    ///     -> Wood(1,2) absorbs 3 -> House(1,3).   Below the rock: (0,2) -> Graveyard(0,3) needs 4.
    ///
    ///   - break nothing:     rock blocks, water turns, tree takes 3, 3 reach the house  -> LOSE
    ///   - break the rock:    6 run straight down into the graveyard, house dry          -> WIN
    ///   - break the tree:    rock blocks, water turns, all 6 reach the house            -> LOSE (worse)
    /// Plus the pieces: a divider halves, streams that meet add up, a wall turns the water.
    /// </summary>
    public static class DebiScenarioCheck
    {
        private static readonly HexCoord Source = new HexCoord(0, 0);
        private static readonly HexCoord Rock = new HexCoord(0, 1);
        private static readonly HexCoord Side = new HexCoord(1, 0);
        private static readonly HexCoord Empty = new HexCoord(1, 1);
        private static readonly HexCoord Tree = new HexCoord(1, 2);
        private static readonly HexCoord House = new HexCoord(1, 3);
        private static readonly HexCoord Center = new HexCoord(0, 2);
        private static readonly HexCoord Grave = new HexCoord(0, 3);

        [MenuItem("Window/HexFluid/Check Debi Rules")]
        public static void RunFromMenu()
        {
            string report = Run(out bool ok);
            if (ok) Debug.Log(report); else Debug.LogError(report);
        }

        /// <summary>Runs every case; returns the report and whether all passed.</summary>
        public static string Run(out bool allPassed)
        {
            var sb = new StringBuilder("Debi rules check\n");
            allPassed = true;

            LevelData level = ExampleLevel();
            try
            {
                allPassed &= Case(sb, level, "break nothing", new HexCoord[0], null, null,
                    expectWin: false, houseIn: 3, graveIn: 0, extra: s => Near(s.absorbed, Tree, 3));
                allPassed &= Case(sb, level, "break the rock", new[] { Rock }, null, null,
                    expectWin: true, houseIn: 0, graveIn: 6, extra: null);
                allPassed &= Case(sb, level, "break the tree", new[] { Tree }, null, null,
                    expectWin: false, houseIn: 6, graveIn: 0, extra: null);

                // A divider under the source (rock broken): 3 go to each lower side.
                // (1,0) runs on to the house -> lose with 3; (-1,1) is off the board here,
                // so its half goes the other way: all 6 to (1,0). Checks "closed side's
                // half goes the other way".
                allPassed &= Case(sb, level, "divider, one side closed", new[] { Rock },
                    null, c => c == Source ? TileFlow.Split : TileFlow.Default,
                    expectWin: false, houseIn: 3, graveIn: 0, extra: s => Near(s.InflowOf(Side), 6));

                // A chute on the empty tile (1,1), aimed lower-left: all 6 go to (0,2) and
                // on into the graveyard. Nothing broken, nothing lost -> WIN.
                allPassed &= Case(sb, level, "chute turns the water lower-left", new HexCoord[0],
                    (a, b) => a == Empty && b == Center ? EdgeFlow.Force : EdgeFlow.Default, null,
                    expectWin: true, houseIn: 0, graveIn: 6, extra: s => Near(s.InflowOf(Center), 6));
            }
            finally { UnityEngine.Object.DestroyImmediate(level); }

            // Divider with both sides open, and the halves meeting again (merge = sum).
            LevelData diamond = DiamondLevel();
            try
            {
                allPassed &= Case(sb, diamond, "divider halves, streams merge", new HexCoord[0],
                    null, c => c == new HexCoord(0, 0) ? TileFlow.Split : TileFlow.Default,
                    expectWin: true, houseIn: 0, graveIn: 6,
                    extra: s => Near(s.InflowOf(new HexCoord(1, 0)), 3) && Near(s.InflowOf(new HexCoord(-1, 1)), 3)
                             && Near(s.InflowOf(new HexCoord(0, 1)), 6));
            }
            finally { UnityEngine.Object.DestroyImmediate(diamond); }

            sb.Insert(0, allPassed ? "ALL PASSED - " : "SOME FAILED - ");
            return sb.ToString();
        }

        private static bool Case(StringBuilder sb, LevelData level, string name, HexCoord[] broken,
                                 Func<HexCoord, HexCoord, EdgeFlow> items, Func<HexCoord, TileFlow> tileItems,
                                 bool expectWin, float houseIn, float graveIn, Func<FlowSolver, bool> extra)
        {
            var harvested = new HashSet<HexCoord>(broken);
            var s = new FlowSolver
            {
                level = level,
                isHarvested = harvested.Contains,
                edgeFlow = items,
                tileFlow = tileItems,
                downDirection = Vector3.forward,
                rightDirection = Vector3.right,
            };
            s.Solve();

            float house = 0f, grave = 0f;
            bool overflow = false, goalsMet = true;
            foreach (var t in level.tiles)
            {
                float inn = s.InflowOf(t.coord);
                if (t.role == TileRole.City) { house += inn; overflow |= inn >= level.FlowOf(t) - FlowSolver.Epsilon; }
                if (t.role == TileRole.Goal) { grave += inn; goalsMet &= inn >= level.FlowOf(t) - FlowSolver.Epsilon; }
            }
            bool win = !overflow && goalsMet;

            bool pass = win == expectWin && Near(house, houseIn) && Near(grave, graveIn) && (extra == null || extra(s));
            sb.AppendLine($"  [{(pass ? "PASS" : "FAIL")}] {name}: house got {FlowSolver.Format(house)}, " +
                          $"graveyard got {FlowSolver.Format(grave)} -> {(win ? "WIN" : "LOSE")} " +
                          $"(expected house {houseIn}, graveyard {graveIn}, {(expectWin ? "WIN" : "LOSE")})");
            if (!pass)
                foreach (var e in s.edges.Values)
                    sb.AppendLine($"        {e.edge}: {FlowSolver.Format(e.amount)} (step {e.step})");
            return pass;
        }

        private static bool Near(float a, float b) => Mathf.Abs(a - b) < 0.01f;
        private static bool Near(Dictionary<HexCoord, float> d, HexCoord c, float v) =>
            Near(d.TryGetValue(c, out float x) ? x : 0f, v);

        /// <summary>The brief's example level (see the class summary).</summary>
        public static LevelData ExampleLevel()
        {
            var l = ScriptableObject.CreateInstance<LevelData>();
            l.name = "DebiExample (check)";
            l.sourceFlow = 6; l.goalRequired = 4; l.cityOverflow = 1; l.woodAbsorb = 3; l.autoTurn = true;
            l.tiles.Add(new HexTileData(Source) { role = TileRole.Source });
            l.tiles.Add(new HexTileData(Rock) { role = TileRole.Resource, resource = ResourceType.Stone, resourceAmount = 1 });
            l.tiles.Add(new HexTileData(Side));
            l.tiles.Add(new HexTileData(Empty));
            l.tiles.Add(new HexTileData(Tree) { role = TileRole.Resource, resource = ResourceType.Wood, resourceAmount = 1 });
            l.tiles.Add(new HexTileData(House) { role = TileRole.City });
            l.tiles.Add(new HexTileData(Center));
            l.tiles.Add(new HexTileData(Grave) { role = TileRole.Goal });
            l.BuildLookups();
            return l;
        }

        /// <summary>Source on top, a diamond of two side tiles, joining again above a graveyard.</summary>
        private static LevelData DiamondLevel()
        {
            var l = ScriptableObject.CreateInstance<LevelData>();
            l.name = "DebiDiamond (check)";
            l.sourceFlow = 6; l.goalRequired = 6;
            // The divider stands on (0,0). Neither side tile has a tile straight
            // below it, so each turns back in under it, into (0,1): 3 + 3 = 6.
            l.tiles.Add(new HexTileData(new HexCoord(0, 0)) { role = TileRole.Source });
            l.tiles.Add(new HexTileData(new HexCoord(0, 1)));                // under the divider: the halves meet here
            l.tiles.Add(new HexTileData(new HexCoord(1, 0)));                // lower-right
            l.tiles.Add(new HexTileData(new HexCoord(-1, 1)));               // lower-left
            l.tiles.Add(new HexTileData(new HexCoord(0, 2)));
            l.tiles.Add(new HexTileData(new HexCoord(0, 3)) { role = TileRole.Goal });
            l.BuildLookups();
            return l;
        }
    }
}
#endif
