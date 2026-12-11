#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Places items you've already crafted. The craft bar arms an item with
    /// Select(); then left-click near an edge to place one from your stock,
    /// right-click an edge to pick the item back up (returned to your stock).
    ///
    /// Put it on your board object. It finds everything automatically. Fill
    /// 'palette' with your item assets (the craft bar reads this list).
    /// </summary>
    public class EdgeItemPlacer : MonoBehaviour
    {
        [Header("References (auto-found if empty)")]
        public HexBoard board;
        public ItemPlacementSystem items;
        public ItemCrafting crafting;
        private Camera cam => GameCamera.Current;   // set once on HexBoard ('Game Camera')

        [Header("Placement")]
        [Tooltip("Items that can be crafted/placed (the craft bar shows these).")]
        public List<ItemDefinition> palette = new List<ItemDefinition>();

        [Tooltip("Match your tiles' top height.")]
        public float surfaceY = 0f;

        [Tooltip("Turn off while the water flows so the player only builds beforehand.")]
        public bool placementEnabled = true;

        [Header("Audio")]
        [Tooltip("Played when any item is placed on an edge. An item's own placeSound overrides it.")]
        public SoundSO placeSound;

        [Tooltip("Played when you try to build somewhere the rules forbid (e.g. next to the water source). Optional.")]
        public SoundSO deniedSound;

        [Header("Denied placement")]
        [Tooltip("Camera to shake when a placement is refused. Empty = the game camera set on HexBoard (a CameraShake is added to it).")]
        public CameraShake cameraShake;

        [Tooltip("Seconds the screen shakes when you try to build where you can't.")]
        [Min(0f)] public float deniedShakeDuration = 0.25f;

        [Tooltip("How far the camera moves on a refused placement, in world units. 0 = off.")]
        [Min(0f)] public float deniedShakeStrength = 0.15f;

        /// <summary>The item currently armed for placing (set by the craft bar).</summary>
        public ItemDefinition Selected { get; private set; }

        /// <summary>Which of a tile's lower edges a chute goes on, as the player sees it.</summary>
        public enum ChuteAim { LowerLeft, Straight, LowerRight }

        /// <summary>Where the next chute sends the water (set by the build UI).</summary>
        public ChuteAim ChuteDirection { get; set; } = ChuteAim.Straight;

        [Tooltip("Tells which way is down / lower-left / lower-right, to aim chutes. Auto-found if empty.")]
        public WaterSimulation simulation;

        private LevelData Level => board != null ? board.Level : null;
        private Transform BoardT => board != null ? board.transform : transform;
        private float HexSize => Level != null ? Level.hexSize : 1f;

        private void Awake()
        {
            if (board == null) board = FindObjectOfType<HexBoard>();
            if (items == null) items = FindObjectOfType<ItemPlacementSystem>();
            if (crafting == null) crafting = FindObjectOfType<ItemCrafting>();
            if (simulation == null) simulation = FindFirstObjectByType<WaterSimulation>();
        }

        /// <summary>
        /// True while an item is armed: the player is building, so clicks don't harvest.
        /// Stays true for the rest of the frame building stops in, so the click that
        /// placed the last item doesn't also harvest the tile under it.
        /// </summary>
        public bool IsBuilding => Selected != null || Time.frameCount == _stoppedFrame;

        private int _stoppedFrame = -1;

        /// <summary>Arm an item for placing, or pass null to stop building.</summary>
        public void Select(ItemDefinition def)
        {
            if (def == null && Selected != null) _stoppedFrame = Time.frameCount;
            Selected = def;
        }

        private void OnEnable()
        {
            if (board != null) board.LevelLoaded += OnLevelLoaded;
        }

        private void OnDisable()
        {
            if (board != null) board.LevelLoaded -= OnLevelLoaded;
        }

        // A new level starts with nothing armed (the stock is emptied too).
        private void OnLevelLoaded(LevelData level) => Select(null);

        private void Update()
        {
            if (!placementEnabled || Level == null || items == null || InputBlocker.Blocked) return;
            if (cam == null) return;

            if (LeftPressed()) TryPlaceUnderMouse();
            else if (RightPressed()) TryPickUpUnderMouse();
        }

        private void TryPlaceUnderMouse()
        {
            var def = Selected;
            if (def == null) return;
            if (crafting == null || crafting.Owned(def) <= 0) return;   // nothing made to place

            PlacedItem placed;
            if (def.placement == ItemPlacement.Tile)
            {
                // Divider: stands on the clicked tile.
                if (!PickTile(out var c, out _)) return;
                if (items.IsTileForbidden(c)) { Deny(c, c); return; }
                if (!items.CanPlaceTile(def, c)) { Deny(c, c); return; }   // taken, or a chute leaves it
                placed = items.PlaceTile(def, c);
            }
            else if (def is ChuteItem)
            {
                // Chute: on the clicked tile's lower edge in the chosen direction.
                if (!PickTile(out var a, out _)) return;
                if (!ChuteEdge(a, out var b) || items.IsForbidden(def, a, b) || !items.CanPlace(def, a, b)) { Deny(a, a); return; }
                placed = items.PlaceEdge(def, a, b);
            }
            else
            {
                if (!PickEdge(out var a, out var b)) return;
                if (def is TunnelItem) RunDownScreen(def, ref a, ref b);
                if (items.IsForbidden(def, a, b)) { Deny(a, b); return; }
                if (!items.CanPlace(def, a, b)) return;          // an edge it needs is taken / off the board
                placed = items.PlaceEdge(def, a, b);
            }
            if (placed == null) return;

            crafting.Consume(def);
            Sfx.PlayAt(def.placeSound != null ? def.placeSound : placeSound, placed.view.transform.position);
            if (crafting.Owned(def) <= 0) Select(null);       // nothing left to place: back to harvesting
        }

        /// <summary>
        /// A tunnel on the picked edge runs down the screen: under the tile below the
        /// edge, coming out at that tile's lower edge, whichever side of the edge was
        /// clicked. Only when there's no room that way (no tile beyond, or an edge
        /// taken) does it run up instead.
        /// </summary>
        private void RunDownScreen(ItemDefinition def, ref HexCoord a, ref HexCoord b)
        {
            float screenA = cam.WorldToScreenPoint(BoardT.TransformPoint(a.ToWorld(HexSize))).y;
            float screenB = cam.WorldToScreenPoint(BoardT.TransformPoint(b.ToWorld(HexSize))).y;
            if (screenB <= screenA) return;                  // already heading down
            if (!items.CanPlace(def, b, a) && items.CanPlace(def, a, b)) return;
            (a, b) = (b, a);
        }

        /// <summary>The rules say no building on this edge: shake the screen so the player feels it.</summary>
        private void Deny(HexCoord a, HexCoord b)
        {
            Sfx.PlayAt(deniedSound, BoardT.TransformPoint((a.ToWorld(HexSize) + b.ToWorld(HexSize)) * 0.5f));

            if (deniedShakeStrength <= 0f) return;
            if (cameraShake == null)
            {
                if (cam == null) return;
                cameraShake = cam.GetComponent<CameraShake>();
                if (cameraShake == null) cameraShake = cam.gameObject.AddComponent<CameraShake>();
            }
            cameraShake.Shake(deniedShakeDuration, deniedShakeStrength);
        }

        private void TryPickUpUnderMouse()
        {
            // A divider is picked up by clicking near the middle of its tile...
            if (PickTile(out var c, out float fromCentre) && items.HasTileItem(c) && fromCentre < HexSize * 0.6f)
            {
                var tileDef = items.TileItemDef(c);
                items.RemoveTile(c);
                if (crafting != null) crafting.Add(tileDef);
                return;
            }

            // ...anything else by clicking near its edge.
            if (!PickEdge(out var a, out var b)) return;
            var def = items.EdgeItemDef(a, b);
            if (def == null) return;
            items.RemoveEdge(a, b);
            if (crafting != null) crafting.Add(def);   // return it to the stock
        }

        /// <summary>The tile below 'a' in the chosen chute direction. False if there's no such direction.</summary>
        public bool ChuteEdge(HexCoord a, out HexCoord b)
        {
            b = a;
            int straight = -1, right = -1, left = -1;
            if (simulation != null) simulation.GetLowerDirections(out straight, out right, out left);
            else FlowSolver.FindLowerDirections(Vector3.forward, Vector3.right, out straight, out right, out left);

            int d = ChuteDirection == ChuteAim.LowerLeft ? left : ChuteDirection == ChuteAim.LowerRight ? right : straight;
            if (d < 0) return false;
            b = a.Neighbor(d);
            return true;
        }

        /// <summary>The board point under the mouse (board space, y = 0).</summary>
        private bool MouseOnBoard(out Vector3 local)
        {
            local = default;
            Ray ray = cam.ScreenPointToRay(MousePosition());
            var plane = new Plane(BoardT.up, BoardT.TransformPoint(new Vector3(0f, surfaceY, 0f)));
            if (!plane.Raycast(ray, out float enter)) return false;
            local = BoardT.InverseTransformPoint(ray.GetPoint(enter));
            local.y = 0f;
            return true;
        }

        /// <summary>The tile under the mouse, and how far the mouse is from its centre.</summary>
        private bool PickTile(out HexCoord c, out float fromCentre)
        {
            c = default; fromCentre = float.MaxValue;
            if (!MouseOnBoard(out var local)) return false;
            c = HexCoord.FromWorld(local, HexSize);
            if (!Level.HasTile(c)) return false;
            Vector3 centre = c.ToWorld(HexSize);
            centre.y = 0f;
            fromCentre = (centre - local).magnitude;
            return true;
        }

        /// <summary>Finds the edge (between two existing tiles) nearest the mouse.</summary>
        private bool PickEdge(out HexCoord a, out HexCoord b)
        {
            a = default; b = default;
            if (!MouseOnBoard(out var local)) return false;

            HexCoord center = HexCoord.FromWorld(local, HexSize);
            if (!Level.HasTile(center)) return false;

            float best = float.MaxValue;
            bool found = false;
            for (int d = 0; d < 6; d++)
            {
                var n = center.Neighbor(d);
                if (!Level.HasTile(n)) continue;
                Vector3 mid = (center.ToWorld(HexSize) + n.ToWorld(HexSize)) * 0.5f;
                float dist = (mid - local).sqrMagnitude;
                if (dist < best) { best = dist; a = center; b = n; found = true; }
            }
            return found;
        }

        // ---- Input ------------------------------------------------------------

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

        private static bool LeftPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(0);
#endif
        }

        private static bool RightPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(1);
#endif
        }
    }
}