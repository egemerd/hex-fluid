#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System.Text;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// A simple on-screen panel (IMGUI, for now) to make and place the Divider
    /// (Bolucu) and the Chute (Oluk):
    ///   - Click an item: choose it for building (one is made from your resources if
    ///     you hold none). Click it again to put it down (back to harvesting).
    ///   - "+": make one more.
    ///   - Chute: pick its direction (lower-left / straight / lower-right) first.
    ///   - Then left-click a tile on the board: a divider stands on it; a chute goes
    ///     on that tile's lower edge in the chosen direction. Right-click to pick back up.
    /// While the mouse is over the panel the board ignores clicks.
    ///
    /// Put it on any object and assign the two items. Swap it for a real UI later:
    /// it only calls EdgeItemPlacer / ItemCrafting's public methods.
    /// </summary>
    public class BuildPanelUI : MonoBehaviour
    {
        [Header("Items")]
        public ItemDefinition divider;
        public ItemDefinition chute;

        [Header("References (auto-found if empty)")]
        public EdgeItemPlacer placer;
        public ItemCrafting crafting;

        [Header("Layout")]
        [Tooltip("Top-left corner of the panel, in screen pixels.")]
        public Vector2 screenOffset = new Vector2(12, 120);
        public float width = 210f;
        public float buttonHeight = 48f;

        private GUIStyle _btn, _small, _title, _box;
        private Rect _panel;
        private bool _blocking;

        private void Awake()
        {
            if (placer == null) placer = FindFirstObjectByType<EdgeItemPlacer>();
            if (crafting == null) crafting = FindFirstObjectByType<ItemCrafting>();
        }

        private void OnDisable() => SetBlocking(false);

        private void Update()
        {
            // Mouse over the panel: the board shouldn't see the click (no harvest, no place).
            Vector2 m = MousePosition();
            m.y = Screen.height - m.y;                           // GUI space: y down
            SetBlocking(_panel.width > 0f && _panel.Contains(m) && !InputBlocker.BlockedByOthers(this));
        }

        private void SetBlocking(bool on)
        {
            if (on == _blocking) return;
            _blocking = on;
            if (on) InputBlocker.Block(this); else InputBlocker.Unblock(this);
        }

        private void OnGUI()
        {
            if (placer == null || crafting == null) return;
            if (InputBlocker.BlockedByOthers(this)) { _panel = default; return; }   // a popup is open
            EnsureStyles();

            float x = screenOffset.x, y = screenOffset.y;
            float top = y;
            float pad = 8f;
            float inner = width - pad * 2f;

            // Background (drawn first; its height is known after the rows, so use last frame's).
            if (_panel.height > 0f) GUI.Box(_panel, GUIContent.none, _box);
            x += pad; y += pad;

            GUI.Label(new Rect(x, y, inner, 22), "Yapılar", _title);
            y += 26;

            y = ItemRow(divider, x, y, inner);
            y = ItemRow(chute, x, y, inner);

            // Chute direction.
            if (chute != null)
            {
                GUI.Label(new Rect(x, y, inner, 18), "Oluk yönü:", _small);
                y += 20;
                float w = (inner - 8f) / 3f;
                DirButton(new Rect(x, y, w, 28), "Sol-alt", EdgeItemPlacer.ChuteAim.LowerLeft);
                DirButton(new Rect(x + w + 4f, y, w, 28), "Düz", EdgeItemPlacer.ChuteAim.Straight);
                DirButton(new Rect(x + (w + 4f) * 2f, y, w, 28), "Sağ-alt", EdgeItemPlacer.ChuteAim.LowerRight);
                y += 34;
            }

            if (placer.Selected != null && (placer.Selected == divider || placer.Selected == chute))
            {
                if (GUI.Button(new Rect(x, y, inner, 26), "Bırak (kazmaya dön)", _btn)) placer.Select(null);
                y += 32;
            }

            GUI.Label(new Rect(x, y, inner, 36), "Sol tık: hexe yerleştir\nSağ tık: geri al", _small);
            y += 40;

            _panel = new Rect(screenOffset.x, top, width, y - top + pad - 4f);
        }

        /// <summary>One item: [name xN / cost] [+]. Returns the next row's y.</summary>
        private float ItemRow(ItemDefinition def, float x, float y, float inner)
        {
            if (def == null) return y;
            bool canMake = crafting.CanCraft(def);
            int owned = crafting.Owned(def);
            bool chosen = placer.Selected == def;

            Color prev = GUI.backgroundColor;
            if (chosen) GUI.backgroundColor = new Color(0.4f, 0.8f, 1f);

            float plusW = 34f;
            GUI.enabled = canMake || owned > 0 || chosen;
            if (GUI.Button(new Rect(x, y, inner - plusW - 4f, buttonHeight), Label(def, owned, canMake), _btn))
                Choose(def);
            GUI.enabled = canMake;
            if (GUI.Button(new Rect(x + inner - plusW, y, plusW, buttonHeight), "+", _btn))
                crafting.Craft(def);
            GUI.enabled = true;

            GUI.backgroundColor = prev;
            return y + buttonHeight + 6f;
        }

        /// <summary>Choose it (making one if you hold none), or put it down if it's already chosen.</summary>
        private void Choose(ItemDefinition def)
        {
            if (placer.Selected == def) { placer.Select(null); return; }
            if (crafting.Owned(def) <= 0 && !crafting.Craft(def)) return;
            placer.Select(def);
        }

        private void DirButton(Rect r, string text, EdgeItemPlacer.ChuteAim aim)
        {
            Color prev = GUI.backgroundColor;
            if (placer.ChuteDirection == aim) GUI.backgroundColor = new Color(0.4f, 0.8f, 1f);
            if (GUI.Button(r, text, _btn))
            {
                placer.ChuteDirection = aim;
                if (placer.Selected != chute) Choose(chute);     // picking a direction also takes the chute in hand
            }
            GUI.backgroundColor = prev;
        }

        private static string Label(ItemDefinition def, int owned, bool canMake)
        {
            var sb = new StringBuilder(def.DisplayName);
            if (owned > 0) sb.Append("  x").Append(owned);
            sb.Append('\n').Append(Cost(def));
            if (!canMake && owned == 0) sb.Append("  (yetersiz)");
            return sb.ToString();
        }

        private static string Cost(ItemDefinition def)
        {
            if (def.recipe == null || def.recipe.Count == 0) return "bedava";
            var sb = new StringBuilder();
            for (int i = 0; i < def.recipe.Count; i++)
            {
                if (i > 0) sb.Append(" + ");
                sb.Append(def.recipe[i].amount).Append(' ').Append(ResourceName(def.recipe[i].resource));
            }
            return sb.ToString();
        }

        private static string ResourceName(ResourceType r) =>
            r == ResourceType.Wood ? "Odun" : r == ResourceType.Stone ? "Taş" : r.ToString();

        private void EnsureStyles()
        {
            if (_btn != null) return;
            _btn = new GUIStyle(GUI.skin.button) { fontSize = 13, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true, normal = { textColor = Color.white } };
            _title = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
            _box = new GUIStyle(GUI.skin.box);
        }

        private static Vector2 MousePosition()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#else
            return Input.mousePosition;
#endif
        }
    }
}
