using System.Text;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// The left-side craft bar: one button per item. Click a button to arm it,
    /// then click an edge to place it (that spends the recipe). The armed item is
    /// highlighted, and each button shows its cost and how many you could place.
    ///
    /// A testing UI (IMGUI). Put it on any object; it finds the rest automatically.
    /// Swap it for a real Canvas later — it only calls the public methods.
    /// </summary>
    public class CraftBarUI : MonoBehaviour
    {
        public EdgeItemPlacer placer;
        public ItemCrafting crafting;

        [Tooltip("Left/top position of the bar.")]
        public Vector2 screenOffset = new Vector2(12, 120);

        public float buttonWidth = 170f;
        public float buttonHeight = 52f;

        private GUIStyle _btn, _title;

        private void Awake()
        {
            if (placer == null) placer = FindObjectOfType<EdgeItemPlacer>();
            if (crafting == null) crafting = FindObjectOfType<ItemCrafting>();

            // Recipe papers on the table replace this bar: hide it when there are any.
            if (FindFirstObjectByType<CraftPaper>() != null) enabled = false;
        }

        private void OnGUI()
        {
            if (placer == null || crafting == null || placer.palette == null) return;
            if (InputBlocker.Blocked) return;              // hidden while a popup (tutorial book) is open
            EnsureStyles();

            float x = screenOffset.x;
            float y = screenOffset.y;

            GUI.Label(new Rect(x, y, buttonWidth, 22), "Craft & place", _title);
            y += 26;

            for (int i = 0; i < placer.palette.Count; i++)
            {
                var def = placer.palette[i];
                if (def == null) continue;

                bool affordable = crafting.CanUse(def);
                int usable = crafting.Usable(def);
                bool selected = placer.Selected == def;

                // highlight the armed item
                Color prev = GUI.backgroundColor;
                if (selected) GUI.backgroundColor = new Color(0.4f, 0.8f, 1f);

                var r = new Rect(x, y, buttonWidth, buttonHeight);
                GUI.enabled = affordable;
                if (GUI.Button(r, Label(def, affordable, usable), _btn))
                    placer.Select(def);                    // free: the recipe is spent on placing
                GUI.enabled = true;

                GUI.backgroundColor = prev;
                y += buttonHeight + 6;
            }

            // While building, clicks place instead of harvest; this puts the item away.
            if (placer.Selected != null)
            {
                if (GUI.Button(new Rect(x, y, buttonWidth, 30), "Stop building (harvest)", _btn))
                    placer.Select(null);
                y += 30 + 6;
            }

            GUI.Label(new Rect(x, y + 2, buttonWidth + 60, 56),
                "Left-click an edge to place.\nRight-click to pick back up.", _btn);
        }

        private static string Label(ItemDefinition def, bool affordable, int usable)
        {
            var sb = new StringBuilder();
            sb.Append(def.DisplayName);
            if (usable > 0) sb.Append("  x").Append(usable);
            sb.Append('\n');
            sb.Append(CostText(def));
            if (!affordable) sb.Append("  (need more)");
            return sb.ToString();
        }

        private static string CostText(ItemDefinition def)
        {
            if (def.recipe == null || def.recipe.Count == 0) return "free";
            var sb = new StringBuilder();
            for (int i = 0; i < def.recipe.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(def.recipe[i].amount).Append(' ').Append(def.recipe[i].resource);
            }
            return sb.ToString();
        }

        private void EnsureStyles()
        {
            if (_btn != null) return;
            _btn = new GUIStyle(GUI.skin.button) { fontSize = 12, alignment = TextAnchor.MiddleLeft, wordWrap = true };
            _title = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold };
        }
    }
}
