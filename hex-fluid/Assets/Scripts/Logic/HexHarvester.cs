#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// The harvest phase. At the start of the game the player clicks resource tiles
    /// to collect what's on them. Each tile is read from LevelData (its ResourceType
    /// and resourceAmount), added to the PlayerInventory, and marked harvested so it
    /// can't be taken twice. Nothing is destroyed — the asset is left untouched and
    /// "harvested" is tracked only at runtime.
    ///
    /// Setup:
    ///   - Put this on your board object (or any object), press Play.
    ///   - The level comes from the HexBoard (found automatically). Assign 'board' =
    ///     the transform your tiles are positioned under (empty = the HexBoard).
    ///     It uses the same picking as HexTileHover.
    ///   - Every time the board loads a level the harvest starts over.
    ///   - An inventory is created automatically if you don't assign one.
    ///
    /// Fits the build phase you'll add next:
    ///   - Harvesting only works while HarvestingActive is true.
    ///   - When the last resource is taken (or the limit is hit) it ends the phase
    ///     and fires HarvestPhaseEnded — start your build phase there.
    ///   - Harvested(tile, type, amount) fires per harvest, for the "something happens
    ///     after" you mentioned (VFX, swap the tile model, etc.).
    /// </summary>
    public class HexHarvester : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("The board the level comes from. Empty = found on this object / in the scene.")]
        public HexBoard hexBoard;

        [Tooltip("Transform the tiles are positioned under (coordinate space). Empty = the HexBoard.")]
        public Transform board;

        private Camera cam => GameCamera.Current;   // set once on HexBoard ('Game Camera')

        [Tooltip("Where harvested resources go. Empty = one is found/added on this object.")]
        public PlayerInventory inventory;

        [Tooltip("While this has a build item chosen, clicks place it instead of harvesting. Auto-found if empty.")]
        public EdgeItemPlacer placer;

        [Tooltip("Pickaxes on the table: each harvest sends one to chop the tile, and the harvest lands on the chop. Auto-found if empty; none = harvest instantly.")]
        public PickaxeRack pickaxes;

        [Header("Audio")]
        [Tooltip("Played when you click a resource tile and harvest it.")]
        public SoundSO harvestSound;

        [Header("Board surface")]
        [Tooltip("Hex radius (center to corner). Taken from the board's level when it loads.")]
        public float hexSize = 1f;

        [Tooltip("Height of the tile tops in board space, used for the mouse plane.")]
        public float surfaceY = 0f;

        [Header("Harvest phase")]
        [Tooltip("Harvesting is only allowed while this is true.")]
        public bool harvestingActive = true;

        [Tooltip("End the harvest phase automatically once every resource tile is harvested (or the limit is hit).")]
        public bool autoEndWhenDone = true;

        public bool HarvestingActive => harvestingActive;
        public int HarvestCount { get; private set; }
        public int ResourceTileCount { get; private set; }
        public int HarvestsLeft => MaxHarvests > 0 ? Mathf.Max(0, MaxHarvests - HarvestCount) : int.MaxValue;

        /// <summary>The current level's harvest limit (set on the level asset). 0 = unlimited.</summary>
        public int MaxHarvests => Level != null ? Level.maxHarvests : 0;

        /// <summary>The player chose a tile to harvest: it's taken, but the pickaxe hasn't landed yet (that's Harvested).</summary>
        public event Action<HexCoord> HarvestStarted;

        /// <summary>Per harvest: (tile, resource type, amount added).</summary>
        public event Action<HexCoord, ResourceType, int> Harvested;

        /// <summary>Fires once when the harvest phase ends. Start your build phase here.</summary>
        public event Action HarvestPhaseEnded;

        /// <summary>Convenience: fires whenever a harvest changes state.</summary>
        public event Action Changed;

        private Transform _boardT;
        private readonly HashSet<HexCoord> _harvested = new HashSet<HexCoord>();
        private bool _ended;

        private LevelData Level => hexBoard != null ? hexBoard.Level : null;
        private Transform BoardT => board != null ? board : (hexBoard != null ? hexBoard.transform : transform);

        private void Awake()
        {
            if (hexBoard == null) hexBoard = GetComponent<HexBoard>();
            if (hexBoard == null) hexBoard = FindFirstObjectByType<HexBoard>();
            _boardT = BoardT;
            if (placer == null) placer = FindFirstObjectByType<EdgeItemPlacer>();
            if (pickaxes == null) pickaxes = FindFirstObjectByType<PickaxeRack>();

            if (inventory == null)
            {
                inventory = GetComponent<PlayerInventory>();
                if (inventory == null) inventory = gameObject.AddComponent<PlayerInventory>();
            }

            CountResourceTiles();
        }

        private void OnEnable()
        {
            if (hexBoard != null) { hexBoard.LevelLoaded += OnLevelLoaded; hexBoard.TilesPermuted += OnTilesPermuted; }
        }

        private void OnDisable()
        {
            if (hexBoard != null) { hexBoard.LevelLoaded -= OnLevelLoaded; hexBoard.TilesPermuted -= OnTilesPermuted; }
        }

        /// <summary>Tiles were moved round (e.g. by a boss): a harvested tile stays harvested at its new spot.</summary>
        private void OnTilesPermuted(IReadOnlyList<HexCoord> from, IReadOnlyList<HexCoord> to)
        {
            var was = new bool[from.Count];
            for (int i = 0; i < from.Count; i++) was[i] = _harvested.Remove(from[i]);
            for (int i = 0; i < to.Count; i++) if (was[i]) _harvested.Add(to[i]);
        }

        private void OnValidate()
        {
            if (hexBoard != null && hexBoard.level != null) hexSize = hexBoard.level.hexSize;
        }

        /// <summary>A new level is on the board: nothing harvested yet, start the phase over.</summary>
        private void OnLevelLoaded(LevelData level)
        {
            hexSize = level.hexSize;
            _harvested.Clear();
            HarvestCount = 0;
            CountResourceTiles();
            BeginHarvesting();
        }

        /// <summary>Counts how many resource tiles the level has (for UI / completion).</summary>
        public void CountResourceTiles()
        {
            ResourceTileCount = 0;
            if (Level == null) return;
            foreach (var t in Level.tiles)
                if (t.resource != ResourceType.None) ResourceTileCount++;
        }

        // ---- Phase control ----------------------------------------------------

        /// <summary>(Re)start the harvest phase.</summary>
        public void BeginHarvesting()
        {
            harvestingActive = true;
            _ended = false;
            Changed?.Invoke();
        }

        /// <summary>End the harvest phase. Safe to call once; fires HarvestPhaseEnded.</summary>
        public void FinishHarvesting()
        {
            if (_ended) return;
            _ended = true;
            harvestingActive = false;
            Changed?.Invoke();
            HarvestPhaseEnded?.Invoke();
        }

        // ---- Queries ----------------------------------------------------------

        public bool IsHarvested(HexCoord c) => _harvested.Contains(c);

        /// <summary>
        /// A new tile now stands where a harvested one was (e.g. the Tile Mover put one
        /// there): forget the old harvest so the new tile isn't treated as harvested.
        /// The harvest still counts towards the limit.
        /// </summary>
        public void ForgetHarvest(HexCoord c) => _harvested.Remove(c);

        public bool CanHarvest(HexCoord c)
        {
            if (!harvestingActive) return false;
            if (MaxHarvests > 0 && HarvestCount >= MaxHarvests) return false;
            if (_harvested.Contains(c)) return false;
            var t = Level != null ? Level.GetTile(c) : null;
            return t != null && t.resource != ResourceType.None && t.resourceAmount > 0;
        }

        public bool IsHarvestComplete()
        {
            if (MaxHarvests > 0 && HarvestCount >= MaxHarvests) return true;
            if (Level == null || ResourceTileCount == 0) return false;
            foreach (var t in Level.tiles)
                if (t.resource != ResourceType.None && !_harvested.Contains(t.coord))
                    return false;
            return true; // there were resource tiles and all are harvested
        }

        // ---- Harvesting -------------------------------------------------------

        /// <summary>
        /// Harvest a specific tile. Also called by the click handler. The tile is taken
        /// (and counts toward the limit) right away; if there's a pickaxe on the table
        /// it flies over and chops it first, and the harvest lands on that chop.
        /// </summary>
        public bool TryHarvest(HexCoord c)
        {
            if (!CanHarvest(c)) return false;

            var t = Level.GetTile(c);
            int amount = Mathf.Max(1, t.resourceAmount);
            ResourceType type = t.resource;

            _harvested.Add(c);           // reserved now: can't be clicked twice while the pickaxe flies
            HarvestCount++;
            Changed?.Invoke();
            HarvestStarted?.Invoke(c);

            if (pickaxes == null || !pickaxes.Strike(c, () => CompleteHarvest(c, type, amount)))
                CompleteHarvest(c, type, amount);
            return true;
        }

        /// <summary>The harvest actually happens: resources, sound, and Harvested (feedback, tile breaking).</summary>
        private void CompleteHarvest(HexCoord c, ResourceType type, int amount)
        {
            inventory.Add(type, amount);
            Sfx.PlayAt(harvestSound, BoardT.TransformPoint(c.ToWorld(hexSize)));

            Harvested?.Invoke(c, type, amount);
            Changed?.Invoke();

            if (autoEndWhenDone && IsHarvestComplete()) FinishHarvesting();
        }

        private void Update()
        {
            if (!harvestingActive || InputBlocker.Blocked) return;
            if (placer != null && placer.IsBuilding) return;   // a build item is chosen: the click is for placing
            if (cam == null) return;
            _boardT = BoardT;

            if (!LeftClicked()) return;
            if (TryPickTile(out var c)) TryHarvest(c);
        }

        /// <summary>The tile under the mouse (board plane raycast), if any exists there.</summary>
        public bool TryPickTile(out HexCoord tile)
        {
            tile = default;
            Ray ray = cam.ScreenPointToRay(MousePosition());
            Vector3 planePoint = _boardT.TransformPoint(new Vector3(0f, surfaceY, 0f));
            var plane = new Plane(_boardT.up, planePoint);
            if (!plane.Raycast(ray, out float enter)) return false;

            Vector3 world = ray.GetPoint(enter);
            Vector3 local = _boardT.InverseTransformPoint(world);
            tile = HexCoord.FromWorld(local, hexSize);
            return Level == null || Level.HasTile(tile);
        }

        // ---- Input (old Input Manager or new Input System) --------------------

        private static Vector3 MousePosition()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null) return Vector3.zero;
            Vector2 p = Mouse.current.position.ReadValue();
            return new Vector3(p.x, p.y, 0f);
#else
            return Input.mousePosition;
#endif
        }

        private static bool LeftClicked()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(0);
#endif
        }
    }
}