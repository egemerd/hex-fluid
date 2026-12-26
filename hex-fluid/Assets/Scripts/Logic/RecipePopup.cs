#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HexFluid
{
    /// <summary>
    /// Reminds the player how an item is made. Keep the mouse on an item's stand
    /// (CraftPaper) for a moment: a small ring appears at the cursor and fills up, and
    /// when it's full a card opens next to the paper with the item's recipe (a picture
    /// and an amount per resource). Moving off the paper closes it.
    ///
    /// The recipe is read from the ItemDefinition, so changing a recipe or adding a new
    /// paper needs nothing here. A new RESOURCE needs a picture in 'icons'.
    ///
    /// Setup: one in the scene (it is in SampleScene, under UI). It finds the papers itself.
    /// </summary>
    public class RecipePopup : MonoBehaviour
    {
        [Serializable]
        public struct ResourceIcon
        {
            public ResourceType resource;
            public Sprite icon;
        }

        [Tooltip("The picture of each resource.")]
        public List<ResourceIcon> icons = new List<ResourceIcon>();

        [Header("Timing")]
        [Tooltip("Seconds the mouse rests on a paper before the ring appears.")]
        [Min(0f)] public float waitBeforeRing = 1f;

        [Tooltip("Seconds the ring takes to fill; the recipe opens when it's full.")]
        [Min(0f)] public float ringDuration = 0.6f;

        [Tooltip("Seconds the card takes to open / close.")]
        [Min(0.01f)] public float openDuration = 0.14f;

        [Header("Ring (sizes in pixels at 1080p)")]
        public float ringSize = 44f;
        public Vector2 ringOffset = new Vector2(34f, 30f);
        public Color ringColor = new Color(0.886f, 0.741f, 0.302f, 1f);
        public Color ringBackColor = new Color(0f, 0f, 0f, 0.6f);

        [Header("Card (sizes in pixels at 1080p)")]
        [Tooltip("Size of the whole card, everything on it included (1 = the sizes below).")]
        [Range(0.3f, 2f)] public float cardScale = 0.75f;

        [Tooltip("Empty = the TMP default.")]
        public TMP_FontAsset font;
        public Color paperColor = new Color(0.93f, 0.88f, 0.78f, 1f);
        public Color inkColor = new Color(0.07f, 0.05f, 0.04f, 1f);
        public Vector2 iconSize = new Vector2(170f, 92f);
        public float titleFontSize = 30f;
        public float amountFontSize = 40f;

        [Tooltip("Space between the paper and the card.")]
        public float gap = 18f;

        [Tooltip("The card lies a little crooked, like the papers.")]
        public float tilt = -2f;

        private const float Padding = 18f, TitleHeight = 40f, AmountWidth = 76f, RowGap = 10f, Border = 4f;

        private class Row
        {
            public RectTransform rect;
            public Image icon;
            public TextMeshProUGUI amount;
        }

        private CraftPaper[] _papers;
        private CraftPaper _hovered;     // the paper being timed
        private CraftPaper _shown;       // the paper the card belongs to (stays set while it closes)
        private float _time;             // how long the mouse has been on _hovered
        private float _open;             // 0 = closed, 1 = open

        private Canvas _canvas;
        private RectTransform _ring, _card;
        private Image _ringFill;
        private CanvasGroup _cardGroup;
        private TextMeshProUGUI _title;
        private readonly List<Row> _rows = new List<Row>();
        private Texture2D _ringTexture;
        private Sprite _ringSprite;

        private void Start()
        {
            _papers = FindObjectsByType<CraftPaper>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Build();
        }

        private void OnDisable()
        {
            _hovered = _shown = null;
            _time = _open = 0f;
            if (_canvas != null) _canvas.enabled = false;
        }

        private void OnDestroy()
        {
            if (_ringSprite != null) Destroy(_ringSprite);
            if (_ringTexture != null) Destroy(_ringTexture);
        }

        // LateUpdate: the papers have worked out IsHovered (and their size) for this frame.
        private void LateUpdate()
        {
            if (_canvas == null) return;
            float dt = Time.unscaledDeltaTime;

            CraftPaper paper = HoveredPaper();
            if (paper != _hovered) { _hovered = paper; _time = 0f; }
            else if (paper != null) _time += dt;

            bool full = _hovered != null && _time >= waitBeforeRing + ringDuration;
            if (full && _shown != _hovered) { Fill(_hovered.item); _shown = _hovered; _open = 0f; }

            _open = Mathf.MoveTowards(_open, full ? 1f : 0f, dt / openDuration);
            if (_open <= 0f && !full) _shown = null;

            bool ringOn = _hovered != null && !full && _time >= waitBeforeRing;
            _canvas.enabled = ringOn || _shown != null;

            _ring.gameObject.SetActive(ringOn);
            if (ringOn)
            {
                _ringFill.fillAmount = Mathf.Clamp01((_time - waitBeforeRing) / Mathf.Max(ringDuration, 1e-3f));
                _ring.position = MousePosition() + (Vector3)(ringOffset * _canvas.scaleFactor);
            }

            _card.gameObject.SetActive(_shown != null);
            if (_shown != null)
            {
                _cardGroup.alpha = _open;
                _card.localScale = Vector3.one * cardScale * Mathf.Lerp(0.85f, 1f, 1f - (1f - _open) * (1f - _open));
                PlaceCard(_shown);
            }
        }

        private CraftPaper HoveredPaper()
        {
            foreach (var p in _papers)
                if (p != null && p.isActiveAndEnabled && p.IsHovered && p.item != null) return p;
            return null;
        }

        // ---- Card --------------------------------------------------------------

        private void Fill(ItemDefinition item)
        {
            _title.text = item.DisplayName;

            int count = item.recipe != null ? item.recipe.Count : 0;
            while (_rows.Count < count) _rows.Add(NewRow());
            for (int i = 0; i < _rows.Count; i++)
            {
                Row row = _rows[i];
                row.rect.gameObject.SetActive(i < count);
                if (i >= count) continue;

                ResourceCost cost = item.recipe[i];
                Sprite icon = IconFor(cost.resource);
                row.icon.sprite = icon;
                row.icon.enabled = icon != null;
                row.amount.text = icon != null ? "x" + cost.amount : cost.resource + " x" + cost.amount;
                // No picture for this resource: its name takes the picture's place.
                row.amount.rectTransform.offsetMin = new Vector2(icon != null ? iconSize.x : 0f, 0f);
                row.rect.anchoredPosition = new Vector2(0f, -(Padding + TitleHeight + RowGap + i * (iconSize.y + RowGap)));
            }

            float width = Mathf.Max(iconSize.x + AmountWidth, _title.GetPreferredValues(_title.text).x) + Padding * 2f;
            float height = Padding * 2f + TitleHeight + count * (iconSize.y + RowGap);
            _card.sizeDelta = new Vector2(width, height);
        }

        private Sprite IconFor(ResourceType resource)
        {
            foreach (var i in icons) if (i.resource == resource) return i.icon;
            return null;
        }

        /// <summary>Right of the paper; on its left if there's no room. Never over its count, always fully on screen.</summary>
        private void PlaceCard(CraftPaper paper)
        {
            Camera cam = GameCamera.Current;
            if (cam == null) return;

            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            Encapsulate(cam, paper.stand, ref min, ref max);
            if (min.x > max.x) return;                // no stand: nowhere to put it
            float middle = (min.y + max.y) * 0.5f;
            if (paper.countText != null) Encapsulate(cam, paper.countText.GetComponent<Renderer>(), ref min, ref max);

            float scale = _canvas.scaleFactor;
            Vector2 half = _card.sizeDelta * (0.5f * scale * cardScale);
            float space = gap * scale;

            float x = max.x + space + half.x;
            if (x + half.x + space > Screen.width) x = min.x - space - half.x;
            x = Mathf.Clamp(x, half.x + space, Mathf.Max(half.x + space, Screen.width - half.x - space));
            float y = Mathf.Clamp(middle, half.y + space, Mathf.Max(half.y + space, Screen.height - half.y - space));
            _card.position = new Vector3(x, y, 0f);
        }

        private static void Encapsulate(Camera cam, Renderer r, ref Vector2 min, ref Vector2 max)
        {
            if (r == null) return;
            Bounds b = r.localBounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                Vector2 s = cam.WorldToScreenPoint(r.transform.TransformPoint(corner));
                min = Vector2.Min(min, s);
                max = Vector2.Max(max, s);
            }
        }

        // ---- Building the UI ---------------------------------------------------

        private void Build()
        {
            var root = new GameObject("RecipePopupCanvas", typeof(RectTransform));
            root.transform.SetParent(transform, false);
            _canvas = root.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 500;              // under the tutorial (900)
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Card: ink edge, paper on top of it.
            _card = NewRect("Card", root.transform);
            _card.localRotation = Quaternion.Euler(0f, 0f, tilt);
            _cardGroup = _card.gameObject.AddComponent<CanvasGroup>();
            NewImage("Edge", _card, inkColor, 0f);
            NewImage("Paper", _card, paperColor, Border);

            _title = NewText("Title", _card, titleFontSize, TextAlignmentOptions.Center);
            _title.textWrappingMode = TextWrappingModes.NoWrap;
            var t = _title.rectTransform;
            t.anchorMin = new Vector2(0f, 1f);
            t.anchorMax = Vector2.one;
            t.pivot = new Vector2(0.5f, 1f);
            t.sizeDelta = new Vector2(0f, TitleHeight);
            t.anchoredPosition = new Vector2(0f, -Padding);

            // Ring.
            _ringTexture = RingTexture();
            _ringSprite = Sprite.Create(_ringTexture, new Rect(0, 0, _ringTexture.width, _ringTexture.height), new Vector2(0.5f, 0.5f));
            _ring = NewRect("Ring", root.transform);
            _ring.sizeDelta = Vector2.one * ringSize;
            NewImage("Back", _ring, ringBackColor, 0f).sprite = _ringSprite;
            _ringFill = NewImage("Fill", _ring, ringColor, 0f);
            _ringFill.sprite = _ringSprite;
            _ringFill.type = Image.Type.Filled;
            _ringFill.fillMethod = Image.FillMethod.Radial360;
            _ringFill.fillOrigin = (int)Image.Origin360.Top;
            _ringFill.fillClockwise = true;

            _ring.gameObject.SetActive(false);
            _card.gameObject.SetActive(false);
            _canvas.enabled = false;
        }

        private Row NewRow()
        {
            var row = new Row { rect = NewRect("Ingredient", _card) };
            row.rect.anchorMin = new Vector2(0f, 1f);
            row.rect.anchorMax = Vector2.one;
            row.rect.pivot = new Vector2(0.5f, 1f);
            row.rect.sizeDelta = new Vector2(-Padding * 2f, iconSize.y);

            row.icon = NewImage("Icon", row.rect, Color.white, 0f);
            row.icon.preserveAspect = true;
            var i = row.icon.rectTransform;
            i.anchorMin = i.anchorMax = i.pivot = new Vector2(0f, 0.5f);
            i.sizeDelta = iconSize;
            i.anchoredPosition = Vector2.zero;

            row.amount = NewText("Amount", row.rect, amountFontSize, TextAlignmentOptions.Center);
            Stretch(row.amount.rectTransform, 0f);
            return row;
        }

        private TextMeshProUGUI NewText(string name, Transform parent, float size, TextAlignmentOptions align)
        {
            var t = NewRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            else if (TMP_Settings.defaultFontAsset == null) t.font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            t.fontSize = size;
            t.color = inkColor;
            t.alignment = align;
            t.raycastTarget = false;
            return t;
        }

        private static Image NewImage(string name, Transform parent, Color color, float inset)
        {
            var img = NewRect(name, parent).gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            Stretch(img.rectTransform, inset);
            return img;
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static void Stretch(RectTransform r, float inset)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.one * inset;
            r.offsetMax = Vector2.one * -inset;
        }

        /// <summary>A white ring with soft edges.</summary>
        private static Texture2D RingTexture()
        {
            const int size = 96;
            const float outer = 46f, inner = 29f;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "RecipeRing",
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude;
                float a = Mathf.Clamp01(outer - d) * Mathf.Clamp01(d - inner);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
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
    }
}
