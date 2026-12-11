using System;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Role a tile plays in the puzzle. "Blank" is the default so the
    /// generator can lay tiles first and you assign meaning later.
    /// Add roles here as the design grows.
    /// </summary>
    public enum TileRole
    {
        Blank = 0,
        Source = 1,      // water originates here, with a debi (see HexTileData.flow)
        Goal = 2,        // the graveyard: collects any amount, needs a minimum to win
        City = 3,        // a house: overflows (= LOSE) once enough water gets in
        Resource = 4,    // harvestable (wood, etc.) - see ResourceType
    }

    /// <summary>Harvestable resource on a tile. Extend freely.</summary>
    public enum ResourceType
    {
        None = 0,
        Wood = 1,
        Stone = 2,
    }

    /// <summary>
    /// What a terrain tile does to the water. Every resource tile is two things at
    /// once: standing, it acts on the water; harvested, it gives material and stops
    /// acting. Add a case here when you add a resource.
    ///   Stone: standing, it BLOCKS the water completely (a free natural wall).
    ///          Harvested, water passes through (a channel opens).
    ///   Wood:  standing, water flows through it but it ABSORBS a fixed amount
    ///          (see LevelData.woodAbsorb / HexTileData.flow). Harvested, it's plain
    ///          ground: water passes untouched.
    ///   Rubble: a tile marked 'leavesRubble' keeps blocking after it's harvested,
    ///          whatever it was: a safe harvest that costs the flow nothing.
    /// </summary>
    public static class ResourceRules
    {
        /// <summary>True if water can't enter this tile at all.</summary>
        public static bool BlocksWater(HexTileData tile, bool harvested)
        {
            if (tile == null) return true;
            if (harvested) return tile.leavesRubble;
            return tile.resource == ResourceType.Stone;
        }

        /// <summary>Old signature, kept for callers that only know the type.</summary>
        public static bool BlocksWater(ResourceType type, bool harvested) =>
            !harvested && type == ResourceType.Stone;

        /// <summary>True if this tile soaks up water passing through it (standing wood).</summary>
        public static bool Absorbs(HexTileData tile, bool harvested) =>
            tile != null && !harvested && tile.resource == ResourceType.Wood;
    }

    /// <summary>
    /// Pure data for one tile. This is what the level asset serializes and
    /// what the editor edits. No scene references live here - the runtime
    /// HexBoard turns this into a spawned object.
    /// </summary>
    [Serializable]
    public class HexTileData
    {
        public HexCoord coord;

        [Tooltip("Index into LevelData.tileModels. -1 = use default model.")]
        public int modelIndex = -1;

        public TileRole role = TileRole.Blank;
        public ResourceType resource = ResourceType.None;
        public int resourceAmount = 0;

        [Tooltip("Debi number for this tile. Source: how much water it gives. Goal: how much it needs. " +
                 "City: how much water makes it overflow. Wood: how much it absorbs. 0 = the level's default.")]
        [Min(0)] public int flow = 0;

        [Tooltip("When harvested, leaves rubble that still blocks the water (instead of open ground).")]
        public bool leavesRubble = false;

        // --- Extension point ---
        // Add per-tile gameplay data here (elevation, biome id, custom flags).
        // Keep it serializable so the editor and asset stay in sync.
        [Tooltip("Free-form tag for custom features you add later.")]
        public string customTag = "";

        public HexTileData() { }
        public HexTileData(HexCoord c) { coord = c; }
    }
}