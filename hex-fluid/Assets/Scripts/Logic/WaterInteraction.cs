#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Lets the player (and the game) touch the Sandcastle water, like something dropped
    /// into a tank: the water is pushed down where it's hit, springs back up, and rings run
    /// out, hit the hex walls and come back.
    ///
    ///   - Click on the water: a splash (droplets + waves).
    ///   - Move the mouse over the water: a light wake follows it, like a finger in the water.
    ///   - An item placed next to the water splashes it.
    ///   - From code: WaterInteraction.SplashAt(worldPoint, strength).
    ///
    /// Works on the simulated surface (WaterSurfaceSim), so only with Water Style = Sandcastle;
    /// with Classic it does nothing. Put it on any object (it's on the HexBoard).
    /// </summary>
    public class WaterInteraction : MonoBehaviour
    {
        private Camera cam => GameCamera.Current;

        [Header("Click splash")]
        [Tooltip("Click on the water to splash it.")]
        public bool clickToSplash = true;

        [Tooltip("Size of the splash, in hex sizes.")]
        [Range(0.05f, 1f)] public float splashRadius = 0.22f;

        [Tooltip("How hard the click hits the water.")]
        [Range(0f, 0.5f)] public float splashStrength = 0.25f;

        [Header("Mouse wake")]
        [Tooltip("The mouse leaves a wake as it moves over the water.")]
        public bool hoverWake = true;

        [Tooltip("Size of the wake, in hex sizes.")]
        [Range(0.03f, 0.5f)] public float wakeRadius = 0.13f;

        [Tooltip("Depth of the wake per hex the mouse moves, in hex sizes.")]
        [Range(0f, 0.2f)] public float wakeDepth = 0.035f;

        [Header("Items")]
        [Tooltip("Placing an item next to the water splashes it.")]
        public bool itemSplash = true;

        [Range(0f, 0.5f)] public float itemSplashStrength = 0.15f;

        [Header("Look and sound")]
        [Tooltip("Spawned at each splash (droplets). Empty = Resources/WaterSplash.")]
        public GameObject splashPrefab;

        [Tooltip("Played at each splash. Optional.")]
        public SoundSO splashSound;

        private ItemPlacementSystem _items;
        private EdgeItemPlacer _placer;
        private Vector3 _lastMouse;
        private bool _hadLast;

        private static WaterInteraction _instance;

        private void Awake()
        {
            _instance = this;
            if (splashPrefab == null) splashPrefab = Resources.Load<GameObject>("WaterSplash");
            _items = FindFirstObjectByType<ItemPlacementSystem>();
            _placer = FindFirstObjectByType<EdgeItemPlacer>();
        }

        private void OnEnable()
        {
            if (_items != null) _items.ItemPlaced += OnItemPlaced;
        }

        private void OnDisable()
        {
            if (_items != null) _items.ItemPlaced -= OnItemPlaced;
            if (_instance == this) _instance = null;
        }

        /// <summary>
        /// Splash the water at a world point (if there's water there). strength in hex sizes;
        /// negative = this component's click strength. Returns false if there's no water.
        /// </summary>
        public static bool SplashAt(Vector3 world, float strength = -1f)
        {
            var sim = WaterSurfaceSim.At(world);
            if (sim == null) return false;
            var self = _instance;
            float radius = self != null ? self.splashRadius : 0.22f;
            if (strength < 0f) strength = self != null ? self.splashStrength : 0.25f;
            sim.Splash(world, radius, strength);
            if (self != null) self.SpawnSplash(new Vector3(world.x, sim.SurfaceY, world.z), sim.HexSize, strength);
            return true;
        }

        private void OnItemPlaced(PlacedItem item)
        {
            if (!itemSplash || item == null || _items == null || WaterSurfaceSim.All.Count == 0) return;
            Transform board = _items.board != null ? _items.board.transform : _items.transform;
            float hex = WaterSurfaceSim.All[0].HexSize;
            // An edge item sits on the wall between two tiles: splash the water on both sides, near the wall.
            foreach (var e in new[] { (item.a, item.b), (item.b, item.a) })
            {
                Vector3 mine = e.Item1.ToWorld(hex), other = e.Item2.ToWorld(hex);
                Vector3 local = Vector3.Lerp((mine + other) * 0.5f, mine, 0.45f);
                SplashAt(board.TransformPoint(local), itemSplashStrength);
            }
        }

        private void Update()
        {
            if (WaterSurfaceSim.All.Count == 0 || cam == null) { _hadLast = false; return; }
            if (InputBlocker.Blocked || Time.deltaTime <= 0f) { _hadLast = false; return; }

            if (!TryMouseOnWater(out Vector3 world, out WaterSurfaceSim sim)) { _hadLast = false; return; }

            if (hoverWake && _hadLast)
            {
                float moved = Vector3.Distance(world, _lastMouse) / Mathf.Max(sim.HexSize, 1e-4f);
                if (moved > 0.002f)
                {
                    // Spread along the path so a fast swipe leaves a line, not dots.
                    int n = Mathf.Clamp(Mathf.CeilToInt(moved / (wakeRadius * 0.5f)), 1, 8);
                    float depth = wakeDepth * Mathf.Min(moved, 0.6f) / n;
                    for (int k = 1; k <= n; k++)
                        sim.Stir(Vector3.Lerp(_lastMouse, world, k / (float)n), wakeRadius, depth);
                }
            }
            _lastMouse = world;
            _hadLast = true;

            bool building = _placer != null && _placer.IsBuilding;
            if (clickToSplash && !building && LeftClicked()) SplashAt(world);
        }

        /// <summary>The point on the water surface under the mouse, if there's water there.</summary>
        private bool TryMouseOnWater(out Vector3 world, out WaterSurfaceSim sim)
        {
            world = default;
            sim = null;
            Ray ray = cam.ScreenPointToRay(MousePosition());
            foreach (var s in WaterSurfaceSim.All)
            {
                if (s == null) continue;
                var plane = new Plane(s.transform.up, s.transform.position);
                if (!plane.Raycast(ray, out float enter)) continue;
                Vector3 p = ray.GetPoint(enter);
                if (!s.IsWaterAt(p)) continue;
                world = p;
                sim = s;
                return true;
            }
            return false;
        }

        private void SpawnSplash(Vector3 at, float hexSize, float strength)
        {
            Sfx.PlayAt(splashSound, at);
            if (splashPrefab == null) return;
            var go = Instantiate(splashPrefab, at, Quaternion.identity);
            go.transform.localScale = Vector3.one * hexSize * Mathf.Lerp(0.6f, 1.3f, Mathf.InverseLerp(0.05f, 0.4f, strength));
            Destroy(go, 3f);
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
