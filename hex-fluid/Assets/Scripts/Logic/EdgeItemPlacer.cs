#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Places items on the board. An item's stand on the table (CraftPaper) arms it with
    /// Select(); then left-click near an edge to place one (that's when its recipe is spent),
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

        /// <summary>
        /// Set while a tutorial asks the player to build on one edge: only that edge can be
        /// built on, and it works although the tutorial keeps the rest of the input off.
        /// </summary>
        public bool HasOnlyEdge { get; private set; }
        public HexCoord OnlyA { get; private set; }
        public HexCoord OnlyB { get; private set; }
        private object _allowedBy;

        /// <summary>Is the mouse off for building right now (a popup is open, or a tutorial that isn't about building)?</summary>
        public bool InputOff => InputBlocker.BlockedExceptBy(_allowedBy);

        public void AllowOnlyEdge(object owner, HexCoord a, HexCoord b)
        {
            _allowedBy = owner; OnlyA = a; OnlyB = b; HasOnlyEdge = true;
        }

        public void AllowEveryEdge()
        {
            _allowedBy = null; HasOnlyEdge = false;
        }

        private bool IsOnlyEdge(HexCoord a, HexCoord b) => (a == OnlyA && b == OnlyB) || (a == OnlyB && b == OnlyA);

        private LevelData Level => board != null ? board.Level : null;
        private Transform BoardT => board != null ? board.transform : transform;
        private float HexSize => Level != null ? Level.hexSize : 1f;

        private void Awake()
        {
            if (board == null) board = FindObjectOfType<HexBoard>();
            if (items == null) items = FindObjectOfType<ItemPlacementSystem>();
            if (crafting == null) crafting = FindObjectOfType<ItemCrafting>();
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
            if (!placementEnabled || Level == null || items == null || InputOff) return;
            if (cam == null) return;
            if (Selected is TileMoverItem) return;   // a tile item, not an edge one: TileMoveTool handles its clicks

            if (LeftPressed()) TryPlaceUnderMouse();
            else if (RightPressed() && !HasOnlyEdge) TryPickUpUnderMouse();
        }

        /// <summary>
        /// Where a click right now would try to put the armed item: the same edge (and
        /// direction, for a tunnel) TryPlaceUnderMouse uses. False when nothing is armed,
        /// you can't pay for one, placing is off, or the mouse isn't near an edge.
        /// Doesn't say whether the edge is free: ask items.CanPlace / IsForbidden.
        /// </summary>
        public bool TryGetTargetUnderMouse(out ItemDefinition def, out HexCoord a, out HexCoord b)
        {
            def = Selected; a = default; b = default;
            if (!placementEnabled || def == null || Level == null || items == null || cam == null) return false;
            if (def is TileMoverItem) return false;                            // not placed on an edge (TileMoveTool)
            if (crafting == null || !crafting.CanUse(def)) return false;      // none left and can't pay for one
            if (!PickEdge(out a, out b)) return false;
            if (HasOnlyEdge && !IsOnlyEdge(a, b)) return false;               // the tutorial asks for one edge
            if (def is TunnelItem) RunDownScreen(def, ref a, ref b);
            else if (def is PipeItem) PointUphill(ref a, ref b);
            return true;
        }

        private WaterSimulation _water;

        /// <summary>
        /// A pipe runs from the lower tile of the picked edge up to the upper one (up =
        /// against the water's flow), whichever side was clicked: it always sits on one
        /// of the lower tile's 3 upper edges.
        /// </summary>
        private void PointUphill(ref HexCoord a, ref HexCoord b)
        {
            if (_water == null) _water = FindFirstObjectByType<WaterSimulation>();
            bool bIsLower = _water != null
                ? _water.IsDownhill(a, b)
                : b.ToWorld(HexSize).z < a.ToWorld(HexSize).z;   // no simulation: the default flow runs towards -Z
            if (bIsLower) (a, b) = (b, a);
        }

        private void TryPlaceUnderMouse()
        {
            if (!TryGetTargetUnderMouse(out var def, out var a, out var b)) return;
            if (items.IsForbidden(def, a, b)) { Deny(a, b); return; }
            if (!items.CanPlace(def, a, b)) return;          // an edge it needs is taken / off the board

            var placed = items.PlaceEdge(def, a, b);
            if (placed == null) return;

            crafting.Use(def);                                // now it's paid for
            Sfx.PlayAt(def.placeSound != null ? def.placeSound : placeSound, placed.view.transform.position);
            if (!crafting.CanUse(def)) Select(null);          // can't place another: back to harvesting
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
        private void Deny(HexCoord a, HexCoord b) =>
            DenyAt(BoardT.TransformPoint((a.ToWorld(HexSize) + b.ToWorld(HexSize)) * 0.5f));

        /// <summary>"Can't build there": the denied sound at 'worldPos' and a little screen shake.</summary>
        public void DenyAt(Vector3 worldPos)
        {
            Sfx.PlayAt(deniedSound, worldPos);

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
            if (!PickEdge(out var a, out var b)) return;
            var def = items.EdgeItemDef(a, b);
            if (def == null) return;
            items.RemoveEdge(a, b);
            if (crafting != null) crafting.Add(def);   // return it to the stock
        }

        /// <summary>Finds the edge (between two existing tiles) nearest the mouse.</summary>
        private bool PickEdge(out HexCoord a, out HexCoord b)
        {
            a = default; b = default;

            Ray ray = cam.ScreenPointToRay(MousePosition());
            var plane = new Plane(BoardT.up, BoardT.TransformPoint(new Vector3(0f, surfaceY, 0f)));
            if (!plane.Raycast(ray, out float enter)) return false;

            Vector3 local = BoardT.InverseTransformPoint(ray.GetPoint(enter));
            local.y = 0f;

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