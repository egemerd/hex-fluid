#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HexFluid
{
    /// <summary>
    /// Uses the Tile Mover item (TileMoverItem) while it is armed on its craft paper:
    ///   1. Hover a tile: a green hex on it = it can be picked up, red = it can't (not a
    ///      Blank tile, has a resource, something is built on its edges, ...).
    ///      Click a green one: it lifts off the board and floats.
    ///   2. Hover a spot: a see-through copy of the tile shows it there (green = fits,
    ///      red = no; 'Show Place Ghost'). Optionally every spot it may go to is marked on
    ///      the table too ('Show Slot Markers', off by default). Click: the tile flies
    ///      over and lands; only now is its recipe spent.
    ///      Right-click, or clicking its old spot, puts it back for free.
    /// A spot fits when:
    ///   - it is empty and touches at least one standing tile, or
    ///   - a tile there was harvested and is gone (e.g. chopped wood): the new tile takes
    ///     its place. A harvested metal tile still stands there, so it doesn't count.
    /// Only before the water starts.
    ///
    /// Put it on the board object; everything is found automatically.
    /// </summary>
    public class TileMoveTool : MonoBehaviour
    {
        [Header("References (auto-found if empty)")]
        public HexBoard board;
        public EdgeItemPlacer placer;
        public ItemCrafting crafting;
        public ItemPlacementSystem items;
        public WaterSimulation water;
        public HexTileHover tileHover;
        public HexHarvester harvester;
        private Camera cam => GameCamera.Current;

        [Header("Lift")]
        [Tooltip("How high the picked-up tile floats above its spot (board units).")]
        public float liftHeight = 0.7f;

        [Tooltip("Seconds to lift off / to put back.")]
        [Min(0.01f)] public float liftDuration = 0.18f;

        [Tooltip("How much the floating tile bobs.")]
        public float bobAmount = 0.06f;

        [Tooltip("Seconds the tile takes to fly to its new spot.")]
        [Min(0.05f)] public float moveDuration = 0.45f;

        [Tooltip("Extra height of the flight's arc (board units).")]
        public float arcHeight = 0.6f;

        [Header("Preview")]
        [Tooltip("While placing: a see-through copy of the lifted tile on the hovered spot (green = fits, red = no).")]
        public bool showPlaceGhost = true;

        [Tooltip("While placing: mark every spot the lifted tile may go to on the table.")]
        public bool showSlotMarkers = false;

        [Tooltip("Hex on a tile that can be picked up / a copy that fits.")]
        public Color validColor = new Color(0.35f, 1f, 0.45f, 0.45f);

        [Tooltip("Hex on a tile that can't be picked up / a copy that doesn't fit.")]
        public Color invalidColor = new Color(1f, 0.25f, 0.25f, 0.45f);

        [Tooltip("Marks every empty spot the lifted tile may go to.")]
        public Color slotColor = new Color(1f, 0.92f, 0.75f, 0.22f);

        [Tooltip("Size of the hex markers (1 = a whole hex).")]
        [Range(0.3f, 1f)] public float markerSize = 0.86f;

        [Header("Audio (optional)")]
        public SoundSO liftSound;
        [Tooltip("Played when it lands. Empty = the item's place sound.")]
        public SoundSO landSound;
        public SoundSO putBackSound;

        /// <summary>True while a tile is picked up (floating) or flying.</summary>
        public bool IsHolding => _holding;

        private bool _holding, _busy;
        private HexCoord _from;
        private Transform _tile;
        private Vector3 _rest;              // the held tile's resting local position
        private float _liftT;               // 0..1, how far it has lifted
        private float _bobClock;
        private float _tileBottom, _tileTop;

        private Transform _root;            // previews live here (NOT under the board: the hover maps the board's children)
        private Mesh _hexMesh;
        private Material _validMat, _invalidMat, _slotMat;
        private MeshRenderer _hoverMarker;
        private readonly List<MeshRenderer> _slotMarkers = new List<MeshRenderer>();
        private readonly HashSet<HexCoord> _slots = new HashSet<HexCoord>();
        private GameObject _ghost;
        private Renderer[] _ghostRenderers;
        private bool _ghostValid;
        private CraftPaper[] _papers;

        private LevelData Level => board != null ? board.Level : null;
        private Transform BoardT => board != null ? board.transform : transform;
        private float HexSize => Level != null ? Level.hexSize : 1f;
        private bool Armed => placer != null && placer.Selected is TileMoverItem && crafting != null && crafting.CanUse(placer.Selected);

        private void Awake()
        {
            if (board == null) board = GetComponent<HexBoard>();
            if (board == null) board = FindFirstObjectByType<HexBoard>();
            if (placer == null) placer = FindFirstObjectByType<EdgeItemPlacer>();
            if (crafting == null) crafting = FindFirstObjectByType<ItemCrafting>();
            if (items == null) items = FindFirstObjectByType<ItemPlacementSystem>();
            if (water == null) water = FindFirstObjectByType<WaterSimulation>();
            if (tileHover == null) tileHover = FindFirstObjectByType<HexTileHover>();
            if (harvester == null) harvester = FindFirstObjectByType<HexHarvester>();
        }

        private void OnEnable()
        {
            if (board == null) return;
            board.LevelLoaded += OnLevelChanged;
            board.LevelUnloading += OnLevelLeaving;
        }

        private void OnDisable()
        {
            if (board != null)
            {
                board.LevelLoaded -= OnLevelChanged;
                board.LevelUnloading -= OnLevelLeaving;
            }
            if (_holding && !_busy) PutBack(instant: true);
            HidePreview();
        }

        private void OnDestroy()
        {
            if (_root != null) Destroy(_root.gameObject);
            foreach (var m in new[] { _validMat, _invalidMat, _slotMat }) if (m != null) Destroy(m);
            if (_hexMesh != null) Destroy(_hexMesh);
        }

        // The old tiles are leaving / new ones arrived: forget whatever was held.
        private void OnLevelLeaving() => ForgetHeld();
        private void OnLevelChanged(LevelData level) { ForgetHeld(); _papers = null; }

        private void ForgetHeld()
        {
            StopAllCoroutines();
            if (_busy) InputBlocker.Unblock(this);
            _holding = _busy = false;
            _tile = null;
            HidePreview();
        }

        // ---- Update ---------------------------------------------------------------

        private void Update()
        {
            if (_busy) return;                                           // flying: nothing else

            bool usable = Armed && Level != null && cam != null && !WaterStarted() && !InputBlocker.Blocked;
            if (!usable)
            {
                if (_holding && (!Armed || WaterStarted() || Level == null)) PutBack(instant: false);
                HidePreview();
                return;
            }

            SyncRoot();
            bool hover = TryGetHovered(out HexCoord c);

            if (!_holding) UpdatePick(hover, c);
            else UpdatePlace(hover, c);
        }

        private bool WaterStarted() => water != null && (water.Running || water.Won || water.Lost);

        /// <summary>Step 1: nothing held yet. Show whether the hovered tile can be picked up; click picks it.</summary>
        private void UpdatePick(bool hover, HexCoord c)
        {
            HideSlots();
            HideGhost();

            bool isTile = hover && Level.HasTile(c) && !IsBroken(c);          // a broken spot shows nothing to pick
            if (!isTile) { HideHoverMarker(); return; }

            bool ok = CanPickUp(c, out var go);
            ShowHoverMarker(c, ok, go);

            if (!LeftPressed() || OverPaper()) return;
            if (ok) PickUp(c, go);
            else placer.DenyAt(BoardT.TransformPoint(c.ToWorld(HexSize)));
        }

        /// <summary>Step 2: a tile is floating. Mark where it may go, preview the hovered spot, click to drop it there.</summary>
        private void UpdatePlace(bool hover, HexCoord c)
        {
            HideHoverMarker();
            AnimateFloating();
            ShowSlots();

            if (RightPressed()) { PutBack(instant: false); return; }   // (not Esc: that's the level menu's key)

            bool nearBoard = hover && (Level.HasTile(c) || TouchesBoard(c, ignore: null));
            if (!showPlaceGhost || !hover || c == _from || !nearBoard) HideGhost();
            else ShowGhost(c, _slots.Contains(c));

            if (!LeftPressed() || OverPaper() || !hover) return;
            if (c == _from) { PutBack(instant: false); return; }
            if (_slots.Contains(c)) { StartCoroutine(Fly(c)); return; }
            if (nearBoard) placer.DenyAt(BoardT.TransformPoint(c.ToWorld(HexSize)));
        }

        // ---- From code (tutorials, tests) -------------------------------------------

        /// <summary>Picks up the tile at 'c', like clicking it. Needs the item armed and affordable.</summary>
        public bool TryPickUp(HexCoord c)
        {
            if (_busy || _holding || !Armed || Level == null || WaterStarted()) return false;
            if (!CanPickUp(c, out var go)) return false;
            PickUp(c, go);
            return true;
        }

        /// <summary>Sends the held tile to the empty spot 'c', like clicking it.</summary>
        public bool TryPutDown(HexCoord c)
        {
            if (_busy || !CanPutDown(c)) return false;
            StartCoroutine(Fly(c));
            return true;
        }

        /// <summary>Puts the held tile back where it was (free), like a right-click.</summary>
        public void Cancel()
        {
            if (_holding && !_busy) PutBack(instant: false);
        }

        // ---- Rules ------------------------------------------------------------------

        /// <summary>Can this tile be picked up? A Blank tile without a resource, at rest, with nothing on its edges.</summary>
        public bool CanPickUp(HexCoord c, out GameObject go)
        {
            go = board.GetTileObject(c);
            if (go == null || !TileMoverItem.IsMovableKind(Level.GetTile(c))) return false;
            if (go.GetComponent<TileDropAnimator>() != null || go.GetComponent<TileRiseAnimator>() != null
                || go.GetComponent<FloodedTile>() != null) return false;

            for (int d = 0; d < 6; d++)
            {
                var n = c.Neighbor(d);
                if (Level.GetEdge(c, n) != EdgeState.Open) return false;            // a wall or a barricade
                if (items != null && items.EdgeItemDef(c, n) != null) return false;  // something built on it
            }
            return true;
        }

        /// <summary>
        /// Can the held tile go to 'c'? An empty spot next to at least one standing tile,
        /// or the spot of a harvested tile that is gone (it takes its place).
        /// </summary>
        public bool CanPutDown(HexCoord c)
        {
            if (!_holding || c == _from || Level == null) return false;
            if (Level.HasTile(c)) return IsBroken(c);
            return TouchesBoard(c, _from);
        }

        /// <summary>
        /// A tile that was harvested and whose model is gone (wood, stone...). A harvested
        /// metal tile keeps standing (only its ore breaks off), so it is not broken.
        /// </summary>
        public bool IsBroken(HexCoord c)
        {
            var t = Level != null ? Level.GetTile(c) : null;
            if (t == null || harvester == null || !harvester.IsHarvested(c)) return false;
            if (ResourceRules.KeepsTileWhenHarvested(t.resource)) return false;
            var go = board.GetTileObject(c);
            return go == null || !go.activeInHierarchy;      // destroyed or hidden: nothing stands there any more
        }

        /// <summary>Next to at least one standing tile (a broken one doesn't count).</summary>
        private bool TouchesBoard(HexCoord c, HexCoord? ignore)
        {
            for (int d = 0; d < 6; d++)
            {
                var n = c.Neighbor(d);
                if (ignore.HasValue && n == ignore.Value) continue;
                if (Level.HasTile(n) && !IsBroken(n)) return true;
            }
            return false;
        }

        // ---- Pick up / put back / fly ---------------------------------------------------

        private void PickUp(HexCoord c, GameObject go)
        {
            if (tileHover != null) tileHover.RebuildTileMap();   // puts down any hover lift first
            _holding = true;
            _from = c;
            _tile = go.transform;
            _rest = c.ToWorld(HexSize);
            _tile.localPosition = _rest;
            _liftT = 0f;
            _bobClock = 0f;
            MeasureTile(_tile);
            CollectSlots();
            Sfx.PlayAt(liftSound, _tile.position);
        }

        private void AnimateFloating()
        {
            if (_tile == null) return;
            _liftT = Mathf.MoveTowards(_liftT, 1f, Time.deltaTime / liftDuration);
            _bobClock += Time.deltaTime;
            float e = 1f - (1f - _liftT) * (1f - _liftT);                       // ease out
            float y = liftHeight * e + Mathf.Sin(_bobClock * 3.2f) * bobAmount * _liftT;
            _tile.localPosition = _rest + Vector3.up * y;
        }

        private void PutBack(bool instant)
        {
            HidePreview();
            if (!_holding) return;
            if (instant || _tile == null || !isActiveAndEnabled)
            {
                if (_tile != null) _tile.localPosition = _rest;
                _holding = false;
                _tile = null;
                return;
            }
            Sfx.PlayAt(putBackSound, _tile.position);
            StartCoroutine(Drop());
        }

        private IEnumerator Drop()
        {
            _busy = true;
            InputBlocker.Block(this);
            Vector3 start = _tile.localPosition;
            for (float t = 0f; t < 1f; t += Time.deltaTime / liftDuration)
            {
                if (_tile == null) break;
                _tile.localPosition = Vector3.Lerp(start, _rest, t * t);
                yield return null;
            }
            if (_tile != null) _tile.localPosition = _rest;
            InputBlocker.Unblock(this);
            _busy = _holding = false;
            _tile = null;
        }

        private IEnumerator Fly(HexCoord to)
        {
            _busy = true;
            InputBlocker.Block(this);
            HidePreview();

            var def = placer.Selected;
            Vector3 start = _tile.localPosition;
            Vector3 end = to.ToWorld(HexSize);
            Vector3 above = end + Vector3.up * liftHeight;

            // Fly over in an arc, still floating...
            for (float t = 0f; t < 1f; t += Time.deltaTime / moveDuration)
            {
                if (_tile == null) break;
                float s = Mathf.SmoothStep(0f, 1f, t);
                Vector3 p = Vector3.Lerp(start, above, s);
                p.y += Mathf.Sin(s * Mathf.PI) * arcHeight;
                _tile.localPosition = p;
                yield return null;
            }

            // ...then drop onto the spot with a small bounce.
            float drop = Mathf.Max(0.05f, liftDuration * 1.3f);
            for (float t = 0f; t < 1f; t += Time.deltaTime / drop)
            {
                if (_tile == null) break;
                float b = 1f - Mathf.Abs(Mathf.Cos(t * Mathf.PI * 1.5f)) * (1f - t);   // lands, hops once, settles
                _tile.localPosition = Vector3.LerpUnclamped(above, end, b);
                yield return null;
            }

            bool ontoBroken = IsBroken(to);                       // takes the place of a harvested tile that's gone
            if (_tile != null && board.MoveTile(_from, to, replaceExisting: ontoBroken))
            {
                if (ontoBroken && harvester != null) harvester.ForgetHarvest(to);   // the new tile isn't harvested
                if (tileHover != null) tileHover.RebuildTileMap();
                Sfx.PlayAt(landSound != null ? landSound : (def != null && def.placeSound != null ? def.placeSound : placer.placeSound), _tile.position);
                if (def != null)
                {
                    crafting.Use(def);                                // moved: now it's paid for
                    if (!crafting.CanUse(def)) placer.Select(null);   // can't pay for another: back to harvesting
                }
            }
            else if (_tile != null) _tile.localPosition = _rest;

            InputBlocker.Unblock(this);
            _busy = _holding = false;
            _tile = null;
        }

        // ---- Preview --------------------------------------------------------------------

        private void CollectSlots()
        {
            _slots.Clear();
            foreach (var t in Level.tiles)
            {
                if (t.coord == _from) continue;
                if (CanPutDown(t.coord)) _slots.Add(t.coord);                 // a broken spot
                for (int d = 0; d < 6; d++)
                {
                    var n = t.coord.Neighbor(d);
                    if (CanPutDown(n)) _slots.Add(n);
                }
            }

            // The table's height under an empty spot (the tile models reach below it), for the markers.
            _tableY = _tileBottom;
            foreach (var c in _slots)
            {
                Vector3 above = BoardT.TransformPoint(c.ToWorld(HexSize, _tileTop + 2f));
                if (Physics.Raycast(above, -BoardT.up, out var hit, 50f, ~0, QueryTriggerInteraction.Ignore))
                    _tableY = BoardT.InverseTransformPoint(hit.point).y;
                break;
            }
        }

        private float _tableY;

        private void ShowSlots()
        {
            if (!showSlotMarkers) { HideSlots(); return; }
            bool hoverOnSlot = TryGetHovered(out var hovered) && _slots.Contains(hovered);
            int i = 0;
            foreach (var c in _slots)
            {
                if (hoverOnSlot && c == hovered) continue;               // the copy of the tile shows there instead
                if (i >= _slotMarkers.Count) _slotMarkers.Add(MakeMarker("Slot", SlotMat));
                var m = _slotMarkers[i++];
                m.transform.localPosition = c.ToWorld(HexSize, _tableY + 0.015f);
                m.gameObject.SetActive(true);
            }
            for (; i < _slotMarkers.Count; i++) _slotMarkers[i].gameObject.SetActive(false);
        }

        private void HideSlots()
        {
            foreach (var m in _slotMarkers) if (m != null) m.gameObject.SetActive(false);
        }

        private void ShowHoverMarker(HexCoord c, bool ok, GameObject tile)
        {
            if (_hoverMarker == null) _hoverMarker = MakeMarker("Hover", ValidMat);
            if (tile != null) MeasureTile(tile.transform);
            _hoverMarker.sharedMaterial = ok ? ValidMat : InvalidMat;
            _hoverMarker.transform.localPosition = c.ToWorld(HexSize, _tileTop + 0.02f);
            _hoverMarker.gameObject.SetActive(true);
        }

        private void HideHoverMarker()
        {
            if (_hoverMarker != null) _hoverMarker.gameObject.SetActive(false);
        }

        /// <summary>A see-through copy of the held tile, resting on spot 'c'.</summary>
        private void ShowGhost(HexCoord c, bool valid)
        {
            if (_ghost == null && _tile != null) MakeGhost();
            if (_ghost == null) return;
            if (valid != _ghostValid || !_ghost.activeSelf) SetGhostMaterial(valid);
            _ghost.transform.localPosition = c.ToWorld(HexSize) + Vector3.up * 0.01f;
            _ghost.SetActive(true);
        }

        private void HideGhost()
        {
            if (_ghost != null) _ghost.SetActive(false);
        }

        private void HidePreview()
        {
            HideHoverMarker();
            HideSlots();
            if (_ghost != null) { Destroy(_ghost); _ghost = null; }
        }

        private void MakeGhost()
        {
            var holder = new GameObject("holder");
            holder.SetActive(false);                                   // so none of the copy's scripts wake up
            holder.transform.SetParent(Root, false);

            _ghost = Instantiate(_tile.gameObject, holder.transform);
            _ghost.name = "Tile Move Ghost";
            foreach (var c in _ghost.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(c);
            foreach (var c in _ghost.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
            foreach (var c in _ghost.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(c);
            foreach (var c in _ghost.GetComponentsInChildren<AudioSource>(true)) DestroyImmediate(c);
            foreach (var c in _ghost.GetComponentsInChildren<ParticleSystem>(true)) c.gameObject.SetActive(false);

            _ghost.SetActive(false);
            _ghost.transform.SetParent(Root, false);
            _ghost.transform.localRotation = _tile.localRotation;
            _ghost.transform.localScale = _tile.localScale;
            Destroy(holder);

            _ghostRenderers = _ghost.GetComponentsInChildren<Renderer>(true);
            foreach (var r in _ghostRenderers)
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            SetGhostMaterial(true);
        }

        private void SetGhostMaterial(bool valid)
        {
            _ghostValid = valid;
            Material mat = valid ? ValidMat : InvalidMat;
            foreach (var r in _ghostRenderers)
            {
                if (r == null) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
            }
        }

        /// <summary>The tile model's bottom and top, in board space (relative to its resting spot).</summary>
        private void MeasureTile(Transform tile)
        {
            bool any = false;
            float lo = 0f, hi = 0f;
            float baseY = tile.localPosition.y;
            foreach (var r in tile.GetComponentsInChildren<Renderer>())
            {
                Bounds b = r.bounds;
                for (int i = 0; i < 2; i++)
                {
                    float y = BoardT.InverseTransformPoint(i == 0 ? b.min : b.max).y - baseY;
                    if (!any) { lo = hi = y; any = true; }
                    lo = Mathf.Min(lo, y);
                    hi = Mathf.Max(hi, y);
                }
            }
            _tileBottom = any ? lo : 0f;
            _tileTop = any ? hi : 0f;
        }

        // ---- Preview objects ----------------------------------------------------------------

        private Transform Root
        {
            get
            {
                if (_root == null)
                {
                    _root = new GameObject("Tile Move Preview").transform;
                    SyncRoot();
                }
                return _root;
            }
        }

        /// <summary>The preview root follows the board (same pose and scale) without being its child.</summary>
        private void SyncRoot()
        {
            if (_root == null) return;
            _root.SetPositionAndRotation(BoardT.position, BoardT.rotation);
            _root.localScale = BoardT.lossyScale;
        }

        private MeshRenderer MakeMarker(string markerName, Material mat)
        {
            var go = new GameObject(markerName);
            go.transform.SetParent(Root, false);
            go.AddComponent<MeshFilter>().sharedMesh = HexMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.SetActive(false);
            return r;
        }

        /// <summary>A flat, flat-topped hex (corner radius = hexSize * markerSize), facing up.</summary>
        private Mesh HexMesh
        {
            get
            {
                float radius = HexSize * markerSize;
                if (_hexMesh != null && Mathf.Approximately(_hexMesh.bounds.extents.x, radius)) return _hexMesh;
                if (_hexMesh == null) _hexMesh = new Mesh { name = "Tile Move Hex" };
                var v = new Vector3[7];
                var tris = new int[18];
                v[0] = Vector3.zero;
                for (int i = 0; i < 6; i++)
                {
                    float a = Mathf.Deg2Rad * 60f * i;
                    v[i + 1] = new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
                    tris[i * 3] = 0;
                    tris[i * 3 + 1] = (i + 1) % 6 + 1;   // clockwise seen from above
                    tris[i * 3 + 2] = i + 1;
                }
                _hexMesh.Clear();
                _hexMesh.vertices = v;
                _hexMesh.triangles = tris;
                _hexMesh.RecalculateNormals();
                _hexMesh.RecalculateBounds();
                return _hexMesh;
            }
        }

        private Material ValidMat => _validMat != null ? _validMat : (_validMat = MakeMaterial(validColor, "Tile Move Valid"));
        private Material InvalidMat => _invalidMat != null ? _invalidMat : (_invalidMat = MakeMaterial(invalidColor, "Tile Move Invalid"));
        private Material SlotMat => _slotMat != null ? _slotMat : (_slotMat = MakeMaterial(slotColor, "Tile Move Slot"));

        private static Material MakeMaterial(Color color, string matName)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var m = new Material(shader) { name = matName };
            PlacementPreview.MakeTransparent(m);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);       // seen from either side
            return m;
        }

        // ---- Input ----------------------------------------------------------------------------

        /// <summary>
        /// Code (a tutorial, a test) can say which hex counts as hovered instead of the
        /// mouse: the preview then shows for that hex. Null = use the mouse.
        /// </summary>
        public HexCoord? HoverOverride { get; set; }

        /// <summary>The hex under the mouse on the tile-top plane (whether or not a tile is there).</summary>
        private bool TryGetHovered(out HexCoord c)
        {
            if (HoverOverride.HasValue) { c = HoverOverride.Value; return true; }
            c = default;
            Ray ray = cam.ScreenPointToRay(MousePosition());
            float surfaceY = placer != null ? placer.surfaceY : 0f;
            var plane = new Plane(BoardT.up, BoardT.TransformPoint(new Vector3(0f, surfaceY, 0f)));
            if (!plane.Raycast(ray, out float enter)) return false;
            Vector3 local = BoardT.InverseTransformPoint(ray.GetPoint(enter));
            local.y = 0f;
            c = HexCoord.FromWorld(local, HexSize);
            return true;
        }

        /// <summary>The click is on a craft paper (choosing / putting down an item), not on the board.</summary>
        private bool OverPaper()
        {
            if (_papers == null) _papers = FindObjectsByType<CraftPaper>(FindObjectsSortMode.None);
            foreach (var p in _papers) if (p != null && p.IsHovered) return true;
            return false;
        }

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
