#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// A buildable item on display on the table (Barricade, Bridge, Tunnel...): the item's
    /// model on a small carved wooden hex stand, and a paper tag saying how many you can
    /// place right now.
    ///   - Hover it: it grows a little and the wood warms up.
    ///   - Left-click: choose it for building. The item lifts off its stand, and the wood
    ///     and the table around it are lit as if by a candle. Choosing is free: the recipe
    ///     is spent when one is placed on the board (EdgeItemPlacer / TileMoveTool).
    ///   - Left-click it again: put it down - you're back to harvesting.
    ///   - Left-click it without enough resources: the screen shakes, like a refused placement.
    /// It's put down automatically when you can't pay for another one. While you can't pay
    /// for one, the item and its stand are in the dark.
    ///
    /// The stand is only on the table once the item is unlocked (ItemUnlocks: a tutorial has
    /// introduced everything it's made of). When a new level unlocks it, it drops in.
    ///
    /// Setup:
    ///   - An object on the table with this on it; assign 'item'.
    ///   - Put the ItemStand prefab (Assets/Prefabs) under it and assign its parts below.
    ///   - Put the item's model under it too, standing on the stand, and assign it to 'model'.
    /// </summary>
    public class CraftPaper : MonoBehaviour
    {
        [Tooltip("The item this stand arms.")]
        public ItemDefinition item;

        [Header("References (auto-found if empty)")]
        public EdgeItemPlacer placer;
        public ItemCrafting crafting;
        public ItemUnlocks unlocks;
        private Camera cam => GameCamera.Current;   // set once on HexBoard ('Game Camera')

        [Header("Parts")]
        [Tooltip("The item's model, standing on the stand.")]
        public Transform model;

        [Tooltip("The hex stand. Its collider is what the mouse hits. Its materials need Emission ticked to light up when chosen.")]
        public Renderer stand;

        [Tooltip("The glow on the table around the stand. Optional.")]
        public Renderer glow;

        [Tooltip("The text on the tag: how many you can place. Optional.")]
        public TMP_Text countText;

        [Header("Hover")]
        [Tooltip("Size while the mouse is over it (1 = no change).")]
        public float hoverScale = 1.06f;

        [Tooltip("Higher = snappier.")]
        public float scaleSpeed = 14f;

        [Tooltip("How much of the chosen light shows on hover (1 = as bright as chosen).")]
        [Range(0f, 1f)] public float hoverGlow = 0.3f;

        [Header("Chosen")]
        [Tooltip("Warm light on the stand's wood.")]
        [ColorUsage(false, true)] public Color standLight = new Color(0.55f, 0.36f, 0.16f);

        [Tooltip("Warm light on the table around it.")]
        public Color glowColor = new Color(1f, 0.62f, 0.25f, 0.35f);

        [Tooltip("How high the item floats above its stand.")]
        public float liftHeight = 0.38f;

        [Tooltip("Seconds to lift off / to settle back.")]
        [Min(0.01f)] public float liftDuration = 0.25f;

        [Header("Can't pay for one")]
        [Tooltip("Tint of the item and its stand.")]
        public Color unavailableTint = new Color(0.35f, 0.33f, 0.33f, 1f);

        [Header("Unlocked by a new level")]
        [Tooltip("How high above the table it starts its fall.")]
        public float dropHeight = 14f;
        [Min(0.01f)] public float dropDuration = 0.9f;

        [Header("Tag")]
        [Tooltip("What's shown; {0} = how many you can place.")]
        public string countFormat = "x{0}";

        [Tooltip("How see-through the number is at zero.")]
        [Range(0f, 1f)] public float zeroAlpha = 0.75f;

        [Tooltip("How much the number swells when it changes (0 = no pop).")]
        public float countPop = 0.4f;

        [Header("Audio")]
        [Tooltip("Played when the item is chosen / put down. Optional.")]
        public SoundSO selectSound;

        [Tooltip("Played when you can't pay for one, on top of the placer's own denied sound. Optional.")]
        public SoundSO deniedSound;

        /// <summary>True while the mouse is over this stand.</summary>
        public bool IsHovered { get; private set; }

        /// <summary>True while this stand's item is the one being built with.</summary>
        public bool IsChosen => placer != null && item != null && placer.Selected == item;

        /// <summary>
        /// The tutorial that is asking the player to take this item (null = none). It can
        /// then be clicked although the tutorial keeps the rest of the input off.
        /// </summary>
        public object AllowedBy { get; set; }

        /// <summary>A tutorial is talking about this item: it's out of the dark even if you can't pay for one yet.</summary>
        public bool Showcased { get; set; }

        /// <summary>False while the item is still locked (its stand isn't on the table).</summary>
        public bool OnTable => _onTable;

        private bool InputOff => InputBlocker.BlockedExceptBy(AllowedBy);

        /// <summary>One material of the model or the stand, and its own colour.</summary>
        private struct Tinted
        {
            public Renderer renderer;
            public int index;
            public Color color;
            public bool lit;         // part of the stand: lights up when chosen
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        private readonly List<Tinted> _tinted = new List<Tinted>();
        private MaterialPropertyBlock _block;
        private Collider _collider;
        private bool _onTable = true;    // false while the item is locked
        private Vector3 _rest;       // the whole stand's local position on the table
        private Vector3 _modelRest;  // the model's local position on the stand
        private Vector3 _baseScale;
        private Vector3 _countScale;
        private int _shownCount = -1;
        private float _pop;          // 1 right after the count changes, fades to 0
        private float _lift;         // 0 = on the stand, 1 = floating
        private float _light;        // 0..1, how lit the stand is
        private float _dim;          // 0..1, how much of unavailableTint shows

        private void Awake()
        {
            _baseScale = transform.localScale;
            _rest = transform.localPosition;
            _block = new MaterialPropertyBlock();

            if (placer == null) placer = FindFirstObjectByType<EdgeItemPlacer>();
            if (crafting == null) crafting = FindFirstObjectByType<ItemCrafting>();
            if (unlocks == null) unlocks = FindFirstObjectByType<ItemUnlocks>();

            if (stand != null)
            {
                _collider = stand.GetComponent<Collider>();
                Collect(stand, lit: true);
            }
            if (_collider == null) Debug.LogWarning("CraftPaper: assign 'stand' (a renderer with a collider), or it can't be clicked.", this);

            if (model != null)
            {
                _modelRest = model.localPosition;
                foreach (var r in model.GetComponentsInChildren<Renderer>()) Collect(r, lit: false);
            }
            if (countText != null) _countScale = countText.transform.localScale;
            _dim = Available ? 0f : 1f;
            Paint();
        }

        /// <summary>Remembers a renderer's own colours, to tint them from.</summary>
        private void Collect(Renderer r, bool lit)
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] != null && mats[i].HasProperty(BaseColorId))
                    _tinted.Add(new Tinted { renderer = r, index = i, color = mats[i].GetColor(BaseColorId), lit = lit });
        }

        private bool Available => item != null && crafting != null && crafting.CanUse(item);

        private bool Unlocked => unlocks == null || unlocks.IsUnlocked(item);

        // Not in Awake: the level manager has to know its first level.
        private void Start()
        {
            if (!Unlocked) SetOnTable(false);
        }

        private void Update()
        {
            if (Unlocked != _onTable)
            {
                SetOnTable(!_onTable);
                if (_onTable) DropIn();
            }
            if (!_onTable) { IsHovered = false; return; }
            if (cam == null) return;

            IsHovered = !InputOff && RaycastHitsSelf();
            if (IsHovered && LeftPressed()) OnLeftClick();
            else if (IsChosen && !Available && !InputOff) placer.Select(null);   // its resources went elsewhere

            // Everything eases on unscaled time, so it still reacts during a hit-stop.
            float dt = Time.unscaledDeltaTime;
            float k = 1f - Mathf.Exp(-scaleSpeed * dt);
            bool chosen = IsChosen;

            transform.localScale = Vector3.Lerp(transform.localScale, _baseScale * (IsHovered ? hoverScale : 1f), k);
            _light = Mathf.Lerp(_light, chosen ? 1f : Showcased || (IsHovered && Available) ? hoverGlow : 0f, k);
            _dim = Mathf.Lerp(_dim, Available || Showcased ? 0f : 1f, k);

            Lift(chosen, dt);
            Paint();
            UpdateCount(dt);
        }

        // ---- Unlocking -----------------------------------------------------------

        /// <summary>
        /// Shows or hides the parts. The object itself stays active, because the main menu
        /// and the boss intro switch it on and off and move it themselves.
        /// </summary>
        private void SetOnTable(bool on)
        {
            _onTable = on;
            if (stand != null) stand.gameObject.SetActive(on);   // the glow and the tag are under it
            if (model != null) model.gameObject.SetActive(on);
        }

        private void DropIn()
        {
            foreach (var old in GetComponents<TileDropAnimator>()) Destroy(old);   // still falling from last time
            gameObject.AddComponent<TileDropAnimator>().Play(_rest, dropHeight, Random.Range(0f, 0.25f), dropDuration, false);
        }

        // ---- Looks ---------------------------------------------------------------

        /// <summary>Chosen: the model rises straight up and stays there. Put down: it settles back.</summary>
        private void Lift(bool chosen, float dt)
        {
            if (model == null) return;
            _lift = Mathf.MoveTowards(_lift, chosen ? 1f : 0f, dt / liftDuration);
            model.position = model.parent.TransformPoint(_modelRest) + Vector3.up * (Mathf.SmoothStep(0f, 1f, _lift) * liftHeight);
        }

        private void Paint()
        {
            Color tint = Color.Lerp(Color.white, unavailableTint, _dim);
            foreach (var t in _tinted)
            {
                if (t.renderer == null) continue;
                _block.Clear();
                _block.SetColor(BaseColorId, t.color * tint);
                if (t.lit) _block.SetColor(EmissionId, standLight * _light);
                t.renderer.SetPropertyBlock(_block, t.index);
            }

            if (glow != null)
            {
                glow.enabled = _light > 0.01f;
                glow.GetPropertyBlock(_block);
                Color c = glowColor;
                c.a *= _light;
                _block.SetColor(BaseColorId, c);
                glow.SetPropertyBlock(_block);
            }
        }

        private void UpdateCount(float dt)
        {
            if (countText == null) return;
            int count = item != null && crafting != null ? crafting.Usable(item) : 0;
            if (count != _shownCount)
            {
                if (_shownCount >= 0) _pop = 1f;                    // not on the first show
                _shownCount = count;
                countText.text = string.Format(countFormat, count);
                countText.alpha = count > 0 ? 1f : zeroAlpha;
            }

            _pop = Mathf.MoveTowards(_pop, 0f, dt * 4f);
            countText.transform.localScale = _countScale * (1f + countPop * _pop * _pop);
        }

        // ---- Click ---------------------------------------------------------------

        /// <summary>Choose it, or put it down if it's already chosen. Refused if you can't pay for one.</summary>
        private void OnLeftClick()
        {
            if (item == null || placer == null || crafting == null) return;

            if (IsChosen) placer.Select(null);                       // put it down: back to harvesting
            else if (crafting.CanUse(item)) placer.Select(item);
            else
            {
                Sfx.Play(deniedSound);
                placer.DenyAt(transform.position);                   // the same screen shake as a refused placement
                TileShake.On(gameObject, placer.deniedShakeDuration, 0.05f);
                return;
            }
            Sfx.Play(selectSound);
        }

        private bool RaycastHitsSelf()
        {
            if (_collider == null) return false;
            Ray ray = cam.ScreenPointToRay(MousePosition());
            return _collider.Raycast(ray, out _, 2000f);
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

        private static bool LeftPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(0);
#endif
        }
    }
}
