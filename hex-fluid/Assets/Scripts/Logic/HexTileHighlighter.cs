#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Raises the tile under the mouse on the Y axis, smoothly, and eases it back
    /// down when you move off it. Nothing is drawn or spawned — it only moves the
    /// existing tile objects.
    ///
    /// Plays nicely with TileDropAnimator: while a tile is still falling in, the
    /// hover leaves it alone, and it only records a tile's resting height once the
    /// tile has landed. So hovering during the drop no longer sends tiles flying.
    ///
    /// Setup:
    ///   - Put this on your board GameObject and press Play.
    ///   - The level comes from the HexBoard (found automatically). Assign 'tilesParent'
    ///     = the transform whose direct children are the tile objects (empty = 'board').
    ///   - Remaps itself every time the board loads a level.
    /// </summary>
    public class HexTileHover : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("The board the level comes from (for hexSize + which tiles exist). Empty = found on this object / in the scene.")]
        public HexBoard hexBoard;

        [Tooltip("The transform the tiles sit under for coordinate space. Empty = the HexBoard.")]
        public Transform board;

        [Tooltip("Parent whose direct children are the tile objects. Empty = 'board'.")]
        public Transform tilesParent;

        private Camera cam => GameCamera.Current;   // set once on HexBoard ('Game Camera')

        [Header("Board surface")]
        [Tooltip("Hex radius (center to corner). Taken from the board's level when it loads.")]
        public float hexSize = 1f;

        [Tooltip("Height of the tile tops in board space, used for the mouse plane.")]
        public float surfaceY = 0f;

        [Header("Hover lift")]
        [Tooltip("How far up the hovered tile rises, in world units.")]
        public float liftHeight = 0.25f;

        [Tooltip("Higher = snappier. ~8-15 feels good.")]
        public float liftSpeed = 12f;

        [Tooltip("Only lift tiles that exist in the level. Off = lift wherever the mouse is on a tile.")]
        public bool requireExistingTile = true;

        /// <summary>True when the mouse is over a valid tile this frame.</summary>
        public bool HasHover { get; private set; }

        /// <summary>The tile under the mouse (only meaningful when HasHover is true).</summary>
        public HexCoord HoveredTile { get; private set; }

        /// <summary>Fires when the hovered tile changes (including to/from "no tile").</summary>
        public event Action<bool, HexCoord> HoverChanged;

        // Anything that wants the lift off for now (e.g. PlacementPreview while building).
        // Hover tracking (HasHover / HoveredTile / HoverChanged) keeps working; only the lift stops.
        private readonly HashSet<object> _liftBlockers = new HashSet<object>();

        /// <summary>True while someone has asked for the hover lift to be off.</summary>
        public bool LiftSuppressed => _liftBlockers.Count > 0;

        /// <summary>
        /// Turns the hover lift off (or back on) on behalf of 'owner'. Several owners can
        /// ask at once; the lift returns when none are left. A lifted tile eases back down.
        /// </summary>
        public void SetLiftSuppressed(object owner, bool suppressed)
        {
            if (owner == null) return;
            if (suppressed) _liftBlockers.Add(owner); else _liftBlockers.Remove(owner);
        }

        private Transform _boardT;
        private bool _hadHover;
        private HexCoord _lastTile;

        private readonly Dictionary<HexCoord, Transform> _tileByCoord = new Dictionary<HexCoord, Transform>();
        private readonly Dictionary<Transform, float> _baseY = new Dictionary<Transform, float>();
        private readonly HashSet<Transform> _animating = new HashSet<Transform>();

        private Transform _mappedRoot;
        private int _mappedChildCount = -1;
        private bool _warnedEmpty;

        private LevelData Level => hexBoard != null ? hexBoard.Level : null;
        private Transform BoardT => board != null ? board : (hexBoard != null ? hexBoard.transform : transform);
        private Transform TilesRoot => tilesParent != null ? tilesParent : BoardT;

        private void Awake()
        {
            if (hexBoard == null) hexBoard = GetComponent<HexBoard>();
            if (hexBoard == null) hexBoard = FindFirstObjectByType<HexBoard>();
            _boardT = BoardT;
        }

        private void OnEnable()
        {
            if (hexBoard != null) { hexBoard.LevelLoaded += OnLevelLoaded; hexBoard.TilesPermuted += OnTilesPermuted; }
            RebuildTileMap();
        }

        /// <summary>Tiles were moved round (e.g. by a boss): map them at their new spots.</summary>
        private void OnTilesPermuted(IReadOnlyList<HexCoord> from, IReadOnlyList<HexCoord> to) => RebuildTileMap();

        private void OnDisable()
        {
            if (hexBoard != null) { hexBoard.LevelLoaded -= OnLevelLoaded; hexBoard.TilesPermuted -= OnTilesPermuted; }
            RestoreLifted();
        }

        private void OnValidate()
        {
            if (hexBoard != null && hexBoard.level != null) hexSize = hexBoard.level.hexSize;
        }

        /// <summary>
        /// A new level is on the board. The old tiles are only destroyed at the end of
        /// this frame, so don't map now: forget the old map and remap next Update.
        /// </summary>
        private void OnLevelLoaded(LevelData level)
        {
            hexSize = level.hexSize;
            RestoreLifted();
            _tileByCoord.Clear();
            _baseY.Clear();
            _mappedRoot = null;
        }

        /// <summary>
        /// Is something else moving this tile? Still falling in (drop animator) or
        /// flying away on a level change (rise animator) or flooded and sunk
        /// (FloodedTile) - the hover leaves those alone.
        /// </summary>
        private static bool IsDropping(Transform t) =>
            t != null && (t.GetComponent<TileDropAnimator>() != null || t.GetComponent<TileRiseAnimator>() != null
                           || t.GetComponent<FloodedTile>() != null);

        /// <summary>
        /// Maps each tile object under 'tilesParent' to its hex coord by its X/Z
        /// (ignores Y, so it works even while tiles are mid-fall). Resting heights
        /// are captured lazily once a tile has landed — not here.
        /// </summary>
        public void RebuildTileMap()
        {
            RestoreLifted();           // put back anything we had lifted, then remap
            _tileByCoord.Clear();
            _baseY.Clear();
            _animating.Clear();

            Transform root = TilesRoot;
            if (root == null) return;

            _mappedRoot = root;
            _mappedChildCount = root.childCount;

            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                HexCoord c = HexCoord.FromWorld(child.localPosition, hexSize); // uses X/Z only
                if (!_tileByCoord.ContainsKey(c)) _tileByCoord[c] = child;     // first child wins
            }

            if (_tileByCoord.Count == 0 && !_warnedEmpty && Application.isPlaying)
            {
                _warnedEmpty = true;
                Debug.LogWarning(
                    "HexTileHover found 0 tiles under '" + root.name +
                    "'. Set 'Tiles Parent' to the object your tile GameObjects are direct children of.", this);
            }
            else if (_tileByCoord.Count > 0)
            {
                _warnedEmpty = false;
            }
        }

        private void Update()
        {
            if (cam == null) return;
            _boardT = BoardT;

            Transform root = TilesRoot;
            if (root != _mappedRoot || (root != null && root.childCount != _mappedChildCount))
                RebuildTileMap();

            HexCoord tile = default;
            bool hover = !InputBlocker.Blocked && TryGetTileUnderMouse(out tile);   // a popup is open: no hover
            HasHover = hover;
            HoveredTile = tile;

            UpdateLift(hover && !LiftSuppressed, tile);

            if (hover != _hadHover || (hover && tile != _lastTile))
            {
                _hadHover = hover;
                _lastTile = tile;
                HoverChanged?.Invoke(hover, tile);
            }
        }

        public bool TryGetTileUnderMouse(out HexCoord tile)
        {
            tile = default;

            Ray ray = cam.ScreenPointToRay(MousePosition());
            Vector3 planePoint = _boardT.TransformPoint(new Vector3(0f, surfaceY, 0f));
            var plane = new Plane(_boardT.up, planePoint);
            if (!plane.Raycast(ray, out float enter)) return false;

            Vector3 world = ray.GetPoint(enter);
            Vector3 local = _boardT.InverseTransformPoint(world);
            tile = HexCoord.FromWorld(local, hexSize);

            if (requireExistingTile && Level != null && !Level.HasTile(tile)) return false;
            return true;
        }

        // ---- Lift --------------------------------------------------------------

        private void UpdateLift(bool hover, HexCoord tile)
        {
            Transform hovered = null;
            if (hover) _tileByCoord.TryGetValue(tile, out hovered);

            // Never touch a tile that's still dropping in.
            if (hovered != null && IsDropping(hovered)) hovered = null;

            if (hovered != null)
            {
                // Capture its resting height the first time we lift it (now that it's landed).
                if (!_baseY.ContainsKey(hovered)) _baseY[hovered] = hovered.localPosition.y;
                _animating.Add(hovered);
            }

            if (_animating.Count == 0) return;

            float t = 1f - Mathf.Exp(-liftSpeed * Time.deltaTime);
            var done = new List<Transform>();

            foreach (var tr in _animating)
            {
                if (tr == null || IsDropping(tr) || !_baseY.TryGetValue(tr, out float baseY))
                {
                    done.Add(tr);
                    continue;
                }

                float target = (tr == hovered) ? baseY + liftHeight : baseY;
                Vector3 p = tr.localPosition;
                p.y = Mathf.Lerp(p.y, target, t);

                if (tr != hovered && Mathf.Abs(p.y - baseY) < 0.001f)
                {
                    p.y = baseY;
                    done.Add(tr);
                }
                tr.localPosition = p;
            }

            foreach (var tr in done) _animating.Remove(tr);
        }

        /// <summary>Returns any tiles we lifted to their resting height (skips dropping ones).</summary>
        private void RestoreLifted()
        {
            foreach (var tr in _animating)
            {
                if (tr == null || IsDropping(tr)) continue;
                if (_baseY.TryGetValue(tr, out float y))
                {
                    Vector3 p = tr.localPosition;
                    p.y = y;
                    tr.localPosition = p;
                }
            }
            _animating.Clear();
        }

        // ---- Input -------------------------------------------------------------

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
    }
}