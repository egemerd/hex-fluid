#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace HexFluid
{
    /// <summary>
    /// F1 opens a card with every level on it: click one (or arrows + Enter) to play it.
    /// F1, Esc or a click outside the card closes it again.
    ///
    /// The list is LevelManager's 'levels', read each time the card opens, so a new level
    /// shows up by itself. Works in a level, during a tutorial or a boss intro, and on the
    /// main menu (the menu flies away first, then the chosen level comes instead of the
    /// first one). While the card is up the game ignores the mouse and keys, and running
    /// water waits.
    ///
    /// Setup: one in the scene (it is in SampleScene, under UI). To ship the game without
    /// it, switch this component off.
    /// </summary>
    public class LevelSelect : MonoBehaviour
    {
        [Header("References (auto-found if empty)")]
        public LevelManager levels;
        public MainMenu menu;

        [Header("Card (sizes in pixels at 1080p)")]
        [Tooltip("Empty = the TMP default.")]
        public TMP_FontAsset font;
        [Tooltip("Font of the level names. Empty = LiberationSans, where 1 and l look different (in the typewriter font they don't).")]
        public TMP_FontAsset nameFont;
        [Min(1)] public int columns = 4;
        public Vector2 cellSize = new Vector2(320f, 74f);
        public float spacing = 14f;
        public float fontSize = 28f;

        [Header("Colors")]
        public Color paperColor = new Color(0.93f, 0.88f, 0.78f, 1f);
        public Color inkColor = new Color(0.07f, 0.05f, 0.04f, 1f);
        public Color cellColor = new Color(0.84f, 0.77f, 0.64f, 1f);
        [Tooltip("The level the mouse is on / the arrow keys chose.")]
        public Color chosenColor = new Color(0.886f, 0.741f, 0.302f, 1f);
        [Tooltip("Text of the level being played now.")]
        public Color currentColor = new Color(0.62f, 0.13f, 0.07f, 1f);
        public Color backdropColor = new Color(0f, 0f, 0f, 0.6f);

        [Header("Audio (optional)")]
        public SoundSO openSound;
        public SoundSO chooseSound;

        public bool IsOpen { get; private set; }

        private const float Padding = 34f, TitleHeight = 64f, HintHeight = 40f, Border = 5f;

        private GameObject _canvas;
        private RectTransform _card;
        private TutorialDirector _tutorial;
        private BossPeek _peek;
        private Coroutine _fromMenu;
        private bool _playIgnored, _quitIgnored;

        private void Awake()
        {
            if (levels == null) levels = FindFirstObjectByType<LevelManager>();
            if (menu == null) menu = FindFirstObjectByType<MainMenu>();
            _tutorial = FindFirstObjectByType<TutorialDirector>();
            _peek = FindFirstObjectByType<BossPeek>();
        }

        private void OnDisable()
        {
            Close();
            _fromMenu = null;
        }

        private void Update()
        {
            if (TogglePressed())
            {
                if (IsOpen) Close();
                else if (CanOpen()) Open();
            }
            else if (IsOpen && ClosePressed()) Close();
        }

        // ---- Control -----------------------------------------------------------

        /// <summary>Not while tiles or the menu are flying, or another popup (the book) is up.</summary>
        private bool CanOpen()
        {
            if (levels == null || levels.board == null || levels.board.IsChangingLevel || _fromMenu != null) return false;
            if (menu != null && menu.IsOpen) return true;
            if (levels.bossIntro != null && levels.bossIntro.IsPlaying) return true;    // choosing a level cuts it short
            if (_peek != null && _peek.IsPeeking) return true;
            return !InputBlocker.BlockedExceptBy(_tutorial);
        }

        public void Open()
        {
            if (IsOpen || levels == null) return;
            IsOpen = true;
            InputBlocker.Block(this);
            if (levels.water != null) levels.water.Pause(this);
            if (levels.board != null) levels.board.LevelUnloading += Close;     // the game moved on by itself (a win, a loss)
            HoldMenuButtons(true);
            Build();
            Sfx.Play(openSound);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (levels != null)
            {
                if (levels.board != null) levels.board.LevelUnloading -= Close;
                if (levels.water != null) levels.water.Resume(this);
            }
            HoldMenuButtons(false);
            if (_canvas != null) Destroy(_canvas);
            _canvas = null;
            InputBlocker.Unblock(this);
        }

        /// <summary>Closes the card and plays level 'index' (its place in LevelManager's list).</summary>
        public void Choose(int index)
        {
            if (levels == null || index < 0 || index >= levels.levels.Count || levels.levels[index] == null) return;
            Close();
            Sfx.Play(chooseSound);
            if (menu != null && menu.IsOpen) _fromMenu = StartCoroutine(StartFromMenu(index));
            else levels.LoadLevel(index);
        }

        /// <summary>The menu leaves as if Play was clicked, but without a first level to build; then the chosen one is loaded.</summary>
        private IEnumerator StartFromMenu(int index)
        {
            levels.board.level = null;
            menu.Play();
            yield return null;
            while (InputBlocker.Blocked) yield return null;      // the menu holds the input until its props have landed
            _fromMenu = null;
            levels.LoadLevel(index);
        }

        /// <summary>The menu's 3D buttons work even while input is blocked: not under the card, though.</summary>
        private void HoldMenuButtons(bool hold)
        {
            if (menu == null) return;
            Hold(menu.play3D, hold, ref _playIgnored);
            Hold(menu.quit3D, hold, ref _quitIgnored);
        }

        private static void Hold(PressableButton3D button, bool hold, ref bool was)
        {
            if (button == null) return;
            if (hold) { was = button.ignoreInputBlocker; button.ignoreInputBlocker = false; }
            else button.ignoreInputBlocker = was;
        }

        // ---- Building the UI ---------------------------------------------------

        private void Build()
        {
            EnsureEventSystem();
            int count = levels.levels.Count;
            int cols = Mathf.Clamp(columns, 1, Mathf.Max(1, count));
            int rows = Mathf.CeilToInt(count / (float)cols);

            _canvas = new GameObject("LevelSelectCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvas.transform.SetParent(transform, false);
            var canvas = _canvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;                                  // above the tutorial (900)
            var scaler = _canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Dims the game; a click beside the card closes it.
            var backdrop = NewImage("Backdrop", _canvas.transform, backdropColor, 0f);
            backdrop.raycastTarget = true;
            var outside = backdrop.gameObject.AddComponent<Button>();
            outside.transition = Selectable.Transition.None;
            outside.navigation = new Navigation { mode = Navigation.Mode.None };
            outside.onClick.AddListener(Close);

            // Card: ink edge, paper on top of it. Shrinks when there are more levels than fit.
            _card = NewRect("Card", _canvas.transform);
            var size = new Vector2(Padding * 2f + cols * cellSize.x + (cols - 1) * spacing,
                                   Padding * 2f + TitleHeight + rows * cellSize.y + (rows - 1) * spacing + HintHeight);
            _card.sizeDelta = size;
            _card.localScale = Vector3.one * Mathf.Min(1f, 1800f / size.x, 1000f / size.y);
            NewImage("Edge", _card, inkColor, 0f).raycastTarget = true;   // clicks between the levels stay on the card
            NewImage("Paper", _card, paperColor, Border);

            Bar(NewText("Title", _card, "Levels", fontSize * 1.5f, TextAlignmentOptions.Center), 1f, TitleHeight, -Padding * 0.7f);
            Bar(NewText("Hint", _card, "Click or arrows + Enter: play     F1 / Esc: close", fontSize * 0.68f, TextAlignmentOptions.Center), 0f, HintHeight, Padding * 0.5f);

            Button selected = null;
            for (int i = 0; i < count; i++)
            {
                var at = new Vector2(Padding + (i % cols) * (cellSize.x + spacing), -(Padding + TitleHeight + (i / cols) * (cellSize.y + spacing)));
                var button = NewCell(i, at);
                if (selected == null || i == levels.CurrentIndex) selected = button;
            }
            if (selected != null && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(selected.gameObject);
        }

        private Button NewCell(int index, Vector2 position)
        {
            LevelData level = levels.levels[index];
            bool current = index == levels.CurrentIndex && levels.board != null && levels.board.Level != null;

            var rect = NewRect("Level " + (index + 1), _card);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = cellSize;

            var image = rect.gameObject.AddComponent<Image>();
            image.color = Color.white;                                   // the button's state colors do the painting
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var c = button.colors;
            c.normalColor = cellColor;
            c.highlightedColor = c.selectedColor = chosenColor;
            c.pressedColor = Color.Lerp(chosenColor, inkColor, 0.25f);
            c.disabledColor = Color.Lerp(cellColor, paperColor, 0.6f);
            c.fadeDuration = 0.06f;
            button.colors = c;
            button.interactable = level != null;
            button.onClick.AddListener(() => Choose(index));

            // The mouse and the arrow keys share one choice.
            var hover = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            hover.callback.AddListener(_ => { if (button.interactable) button.Select(); });
            rect.gameObject.AddComponent<EventTrigger>().triggers.Add(hover);

            // Just the asset's name, as in the Project window: a list number beside it reads as part of the name.
            var label = NewText("Name", rect, level != null ? level.name : "(empty)", fontSize, TextAlignmentOptions.Left);
            var plain = nameFont != null ? nameFont : Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            if (plain != null) label.font = plain;
            bool boss = level != null && level.isBoss;
            Column(label.rectTransform, 20f, cellSize.x - 20f - (boss ? 74f : 10f));
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.enableAutoSizing = true;
            label.fontSizeMin = fontSize * 0.5f;
            label.fontSizeMax = fontSize;
            if (current) label.color = currentColor;
            if (boss)
            {
                var tag = NewText("Boss", rect, "BOSS", fontSize * 0.65f, TextAlignmentOptions.Center);
                Column(tag.rectTransform, cellSize.x - 74f, 70f);
                tag.color = currentColor;
            }
            return button;
        }

        /// <summary>A line of text across the card, hung from its top (1) or bottom (0) edge.</summary>
        private static void Bar(TextMeshProUGUI text, float edge, float height, float offset)
        {
            var r = text.rectTransform;
            r.anchorMin = new Vector2(0f, edge);
            r.anchorMax = new Vector2(1f, edge);
            r.pivot = new Vector2(0.5f, edge);
            r.sizeDelta = new Vector2(0f, height);
            r.anchoredPosition = new Vector2(0f, offset);
        }

        /// <summary>A full-height strip of a cell, 'x' from its left side.</summary>
        private static void Column(RectTransform r, float x, float width)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = new Vector2(0f, 1f);
            r.pivot = new Vector2(0f, 0.5f);
            r.sizeDelta = new Vector2(width, 0f);
            r.anchoredPosition = new Vector2(x, 0f);
        }

        private TextMeshProUGUI NewText(string name, Transform parent, string content, float size, TextAlignmentOptions align)
        {
            var t = NewRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            else if (TMP_Settings.defaultFontAsset == null) t.font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            t.fontSize = size;
            t.color = inkColor;
            t.alignment = align;
            t.raycastTarget = false;
            t.text = content;
            return t;
        }

        private static Image NewImage(string name, Transform parent, Color color, float inset)
        {
            var img = NewRect(name, parent).gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            var r = img.rectTransform;
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.one * inset;
            r.offsetMax = Vector2.one * -inset;
            return img;
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>UI buttons need an EventSystem; make one if the scene has none.</summary>
        private static void EnsureEventSystem()
        {
            if (FindFirstObjectByType<EventSystem>() != null) return;
#if ENABLE_INPUT_SYSTEM
            new GameObject("EventSystem", typeof(EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
#else
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
#endif
        }

        // ---- Input (old Input Manager or new Input System) --------------------

        private static bool TogglePressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.F1);
#endif
        }

        private static bool ClosePressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }
    }
}
