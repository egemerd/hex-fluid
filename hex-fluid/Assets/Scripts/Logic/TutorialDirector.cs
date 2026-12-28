#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HexFluid
{
    /// <summary>
    /// Plays a level's tutorial (LevelData.tutorial, a TutorialData) when that level
    /// starts. For each step:
    ///   - the camera turns and zooms in on what the step is about (cities, the
    ///     graveyard, chosen tiles, every tile of a resource, an item's recipe paper,
    ///     the Start button, any scene object),
    ///   - the rest of the screen darkens around a soft spotlight (darker the farther away),
    ///   - the step's text types in over a soft shadow (at the bottom, or the top if the
    ///     highlighted thing is down there),
    ///   - and it waits for the player: a left click, harvesting the highlighted tile,
    ///     taking an item from its stand, putting it on the highlighted edge, or pressing
    ///     the Start button.
    /// Then the camera goes back to the board view and the game carries on.
    ///
    /// While a tutorial plays, the game's own input is off (InputBlocker): only what the
    /// step asks for works. Esc skips the whole tutorial (if 'allowSkip').
    ///
    /// Setup: put it on the HexBoard object (it is in SampleScene). Everything is auto-found. Make tutorials with Assets > Create > HexFluid > Tutorial
    /// (or the Tutorial tab of the Level Editor window) and put them on levels.
    /// </summary>
    public class TutorialDirector : MonoBehaviour
    {
        [Header("References (auto-found if empty)")]
        public HexBoard board;
        public HexHarvester harvester;
        public EdgeItemPlacer placer;

        [Tooltip("The Start button. Empty = the 3D button whose On Click calls WaterSimulation.StartSimulation.")]
        public PressableButton3D startButton;

        [Tooltip("What a 'Start Button' step lights up. Empty = the button's parent (the whole machine the knob sits on), if it's a small object.")]
        public Transform startButtonHighlight;

        [Header("When")]
        [Tooltip("Play each tutorial once per game session: restarting the level (after a loss, or R) doesn't play it again.")]
        public bool playOncePerSession = true;

        [Tooltip("Seconds to wait after the level has landed on the table before the tutorial starts.")]
        [Min(0f)] public float startDelay = 0.4f;

        [Tooltip("Esc skips the rest of the tutorial.")]
        public bool allowSkip = true;

        [Header("Camera")]
        [Tooltip("Turn and zoom the camera on what each step is about.")]
        public bool moveCamera = true;

        [Tooltip("How long the camera takes to get to a target (and back at the end).")]
        [Min(0.05f)] public float cameraMoveDuration = 0.75f;

        [Tooltip("How much of the screen height the target fills when a step's Camera Focus is 1.")]
        [Range(0.1f, 0.9f)] public float targetScreenSize = 0.55f;

        [Header("Spotlight")]
        [Tooltip("The spotlight material (shader HexFluid/UI/TutorialSpotlight). Empty = Resources/TutorialSpotlight.")]
        public Material spotlightMaterial;

        [Tooltip("Colour of the darkness; its alpha is how dark it is right next to the spotlight.")]
        public Color dimColor = new Color(0.01f, 0.01f, 0.02f, 0.74f);

        [Tooltip("How dark the screen gets far away from the spotlight.")]
        [Range(0f, 1f)] public float outerDarkness = 0.93f;

        [Tooltip("Over how many pixels (at 1080p) the darkness deepens, going away from the spotlight.")]
        [Min(1f)] public float darknessFalloff = 420f;

        [Tooltip("How much the lit area slowly breathes (0 = still).")]
        [Range(0f, 0.1f)] public float breathing = 0.025f;

        [Tooltip("Spotlight size around a target (1 = just around it).")]
        [Min(0.5f)] public float holePadding = 0.95f;

        [Tooltip("Soft edge of the spotlight, in pixels (at 1080p).")]
        [Min(0f)] public float holeSoftness = 50f;

        [Tooltip("Fade in / out time of the whole overlay.")]
        [Min(0f)] public float fadeDuration = 0.35f;

        [Header("Text")]
        [Tooltip("Font of the tutorial text. Empty = the TMP default. It must contain every letter you write (the typewriter font has no Turkish letters).")]
        public TMP_FontAsset font;

        public float fontSize = 40f;
        public Color textColor = new Color(1f, 0.96f, 0.9f, 1f);
        public Color hintColor = new Color(1f, 0.85f, 0.55f, 1f);

        [Tooltip("The soft shadow behind the text, so it stays readable (alpha = how dark). Fades out at its edges, no box.")]
        public Color textBackdrop = new Color(0f, 0f, 0f, 0.55f);

        [Tooltip("Typing speed of the text. A click while it's typing shows it all at once.")]
        [Min(1f)] public float lettersPerSecond = 55f;

        [Tooltip("Shown under the text, by what the step waits for.")]
        public string clickHint = "Left click to continue";
        public string harvestHint = "Click the highlighted tile";
        public string startHint = "Press the button";
        public string takeHint = "Click the item on the table";
        public string placeHint = "Click the green edge";
        public string skipHint = "Esc: skip tutorial";

        [Header("Audio (optional)")]
        public SoundSO stepSound;
        public SoundSO finishSound;

        /// <summary>True while a tutorial is on screen.</summary>
        public bool IsRunning { get; private set; }

        public event Action<TutorialData> Started, Finished;

        // ---- runtime ----
        private readonly HashSet<TutorialData> _played = new HashSet<TutorialData>();
        private Coroutine _run;
        private bool _blocking;
        private Camera _cam;
        private Quaternion _homeRot;
        private float _homeFov;
        private bool _homeSaved;
        private bool _skip;
        private bool _next;
        private readonly HashSet<HexCoord> _harvestedTiles = new HashSet<HexCoord>();

        // UI
        private GameObject _overlay;
        private Material _spotMat;
        private RectTransform _panel;
        private CanvasGroup _panelGroup;
        private TextMeshProUGUI _text, _hint, _skipText;
        private readonly Vector4[] _holes = new Vector4[8];
        private bool _panelTop;

        private static readonly int HolesId = Shader.PropertyToID("_Holes");
        private static readonly int HoleCountId = Shader.PropertyToID("_HoleCount");
        private static readonly int FadeId = Shader.PropertyToID("_Fade");

        private const float RefHeight = 1080f;
        private const float PanelMargin = 56f;

        // =====================================================================

        private void Awake()
        {
            if (board == null) board = GetComponent<HexBoard>();
            if (board == null) board = FindFirstObjectByType<HexBoard>();
            if (harvester == null) harvester = FindFirstObjectByType<HexHarvester>();
            if (placer == null) placer = FindFirstObjectByType<EdgeItemPlacer>();
        }

        private void OnEnable()
        {
            if (board != null) { board.LevelLoaded += OnLevelLoaded; board.LevelUnloading += Cancel; }
            if (harvester != null) harvester.Harvested += OnHarvested;
        }

        private void OnDisable()
        {
            if (board != null) { board.LevelLoaded -= OnLevelLoaded; board.LevelUnloading -= Cancel; }
            if (harvester != null) harvester.Harvested -= OnHarvested;
            Cancel();
        }

        private void OnDestroy()
        {
            if (_overlay != null) Destroy(_overlay);
            if (_spotMat != null) Destroy(_spotMat);
        }

        private void OnLevelLoaded(LevelData level)
        {
            Cancel();
            if (!Application.isPlaying || level == null || level.tutorial == null) return;
            if (playOncePerSession && _played.Contains(level.tutorial)) return;
            Play(level.tutorial);
        }

        private void OnHarvested(HexCoord c, ResourceType type, int amount) => _harvestedTiles.Add(c);

        private bool HarvestedStepTile(TutorialStep step)
        {
            foreach (var c in StepTiles(step)) if (_harvestedTiles.Contains(c)) return true;
            return false;
        }

        private readonly List<HexCoord> _stepTiles = new List<HexCoord>();

        /// <summary>The tiles a step points at (Tiles: its list; Resource: every tile of that resource).</summary>
        private List<HexCoord> StepTiles(TutorialStep step)
        {
            _stepTiles.Clear();
            step.GetFocusTiles(board != null ? board.Level : null, _stepTiles);
            return _stepTiles;
        }

        // ---- Control -----------------------------------------------------------

        /// <summary>Plays a tutorial now (stops one that's playing).</summary>
        public void Play(TutorialData tutorial)
        {
            Cancel();
            if (tutorial == null) return;
            _run = StartCoroutine(Run(tutorial));
        }

        /// <summary>Skips the rest of the running tutorial (the camera goes back smoothly).</summary>
        public void Skip() => _skip = true;

        /// <summary>Moves on to the next step now, whatever the current one waits for (e.g. from a UI button).</summary>
        public void Next() => _next = true;

        /// <summary>Stops the tutorial at once: camera back, overlay hidden, input released.</summary>
        public void Cancel()
        {
            if (_run != null) StopCoroutine(_run);
            _run = null;
            EndItemStep();
            if (_homeSaved && _cam != null)
            {
                _cam.transform.rotation = _homeRot;
                _cam.fieldOfView = _homeFov;
            }
            _homeSaved = false;
            SetFade(0f);
            if (_overlay != null) _overlay.SetActive(false);
            Release();
            IsRunning = false;
        }

        private void Release()
        {
            if (!_blocking) return;
            InputBlocker.Unblock(this);
            _blocking = false;
        }

        // =====================================================================

        private IEnumerator Run(TutorialData data)
        {
            IsRunning = true;
            _skip = _next = false;
            InputBlocker.Block(this);
            _blocking = true;

            // Let the level land on the table first.
            for (float t = 0f; t < 6f && AnyTileLanding(); t += Time.unscaledDeltaTime) yield return null;
            yield return WaitUnscaled(startDelay);

            _cam = GameCamera.Current;
            if (_cam == null) { Debug.LogWarning("TutorialDirector: no camera (set 'Game Camera' on the HexBoard).", this); Cancel(); yield break; }
            _homeRot = _cam.transform.rotation;
            _homeFov = _cam.fieldOfView;
            _homeSaved = true;

            EnsureOverlay();
            _overlay.SetActive(true);
            _skipText.gameObject.SetActive(allowSkip);
            Started?.Invoke(data);

            bool pressStart = false;
            bool first = true;
            foreach (var step in data.ActiveSteps())
            {
                yield return RunStep(step, first, s => pressStart = s);
                EndItemStep();
                first = false;
                if (_skip || pressStart) break;
            }

            // Back to the board view.
            Sfx.Play(finishSound);
            Quaternion fromRot = _cam.transform.rotation;
            float fromFov = _cam.fieldOfView;
            float dur = pressStart ? Mathf.Min(0.35f, cameraMoveDuration) : cameraMoveDuration;
            for (float t = 0f; t < dur; t += Time.unscaledDeltaTime)
            {
                float k = Ease(t / dur);
                _cam.transform.rotation = Quaternion.Slerp(fromRot, _homeRot, k);
                _cam.fieldOfView = Mathf.Lerp(fromFov, _homeFov, k);
                SetFade(1f - Mathf.Clamp01(t / Mathf.Max(fadeDuration, 1e-3f)));
                UpdateHoles(null);
                yield return null;
            }
            _cam.transform.rotation = _homeRot;
            _cam.fieldOfView = _homeFov;
            _homeSaved = false;
            SetFade(0f);
            _overlay.SetActive(false);

            _played.Add(data);
            Release();
            IsRunning = false;
            _run = null;
            Finished?.Invoke(data);

            if (pressStart && FindStartButton() != null) FindStartButton().onClick.Invoke();
        }

        private IEnumerator RunStep(TutorialStep step, bool first, Action<bool> setPressStart)
        {
            var advance = step.advance;
            if (advance == TutorialAdvance.HarvestFocusedTile && !HasHarvestableTile(step))
            {
                Debug.LogWarning("TutorialDirector: a 'Harvest Focused Tile' step has no harvestable tile (Focus = Tiles or Resource); it waits for a click instead.", this);
                advance = TutorialAdvance.Click;
            }
            if ((advance == TutorialAdvance.TakeItem || advance == TutorialAdvance.PlaceItem) && !BeginItemStep(step, advance))
            {
                Debug.LogWarning($"TutorialDirector: a '{advance}' step can't be done here (it needs an Item the player can pay for by then" +
                                 (advance == TutorialAdvance.PlaceItem ? ", and two neighbouring Tiles with a free edge" : " and a stand for it on the table") +
                                 "); it waits for a click instead.", this);
                advance = TutorialAdvance.Click;
            }

            var shownPaper = step.focus == TutorialFocus.Item ? PaperFor(step.item) : null;
            if (shownPaper != null) shownPaper.Showcased = true;

            Sfx.Play(stepSound);
            var targets = new List<Bounds>();
            CollectTargets(step, targets);

            // Where the camera goes for this step.
            Quaternion fromRot = _cam.transform.rotation;
            float fromFov = _cam.fieldOfView;
            Quaternion toRot = _homeRot;
            float toFov = _homeFov;
            if (moveCamera && targets.Count > 0) Focus(targets, step.cameraFocus, out toRot, out toFov);

            // Text.
            _text.text = step.FormattedText();
            _text.maxVisibleCharacters = 0;
            _text.ForceMeshUpdate();
            int letters = _text.textInfo.characterCount;
            _hint.text = advance switch
            {
                TutorialAdvance.HarvestFocusedTile => harvestHint,
                TutorialAdvance.PressStartButton => startHint,
                TutorialAdvance.TakeItem => takeHint,
                TutorialAdvance.PlaceItem => placeHint,
                _ => clickHint,
            };
            _hint.alpha = 0f;

            float time = 0f;
            float typed = 0f;
            _harvestedTiles.Clear();
            bool waitingHarvest = false;
            float harvestWait = 0f;
            float itemWait = -1f;            // counts up once the item was taken / placed

            while (true)
            {
                float dt = Time.unscaledDeltaTime;
                time += dt;

                // Camera.
                float k = Ease(time / cameraMoveDuration);
                _cam.transform.rotation = Quaternion.Slerp(fromRot, toRot, k);
                _cam.fieldOfView = Mathf.Lerp(fromFov, toFov, k);
                SetFade(first ? Mathf.Clamp01(time / Mathf.Max(fadeDuration, 1e-3f)) : 1f);   // 1: also if the first step was clicked away mid-fade

                // Spotlight follows the targets (the camera moves, tiles may bob).
                targets.Clear();
                CollectTargets(step, targets);
                UpdateHoles(targets);

                // Typewriter.
                bool typing = typed < letters;
                if (typing)
                {
                    typed += lettersPerSecond * dt;
                    _text.maxVisibleCharacters = Mathf.Min(letters, Mathf.FloorToInt(typed));
                }
                else
                {
                    _text.maxVisibleCharacters = letters;
                    _hint.alpha = 0.6f + 0.25f * Mathf.Sin(Time.unscaledTime * 3f);
                }

                // Input (not while another popup, like the level list, is up over the tutorial).
                bool listening = !InputBlocker.BlockedExceptBy(this);
                if (listening && allowSkip && EscPressed()) { _skip = true; yield break; }
                if (_skip) yield break;
                if (_next) { _next = false; yield break; }

                // A step tile got harvested (by the click below, or any other way): let the
                // harvest play out for a moment, then go on.
                if (!waitingHarvest && advance == TutorialAdvance.HarvestFocusedTile && HarvestedStepTile(step))
                {
                    waitingHarvest = true;
                    _hint.text = "";
                }

                // The item's stand and the placer handle their own clicks: just see that it happened.
                if (itemWait < 0f && ItemStepDone(step, advance))
                {
                    EndItemStep();
                    itemWait = 0f;
                    _hint.text = "";
                }

                if (itemWait >= 0f)
                {
                    itemWait += dt;
                    if (itemWait > 0.6f) yield break;               // time to see it lift off / land
                }
                else if (waitingHarvest)
                {
                    harvestWait += dt;
                    if (HarvestedStepTile(step) && harvestWait > 0.6f || harvestWait > 3f) yield break;
                }
                else if (listening && LeftClicked())
                {
                    if (typing && time > 0.1f) typed = letters;            // first click: show the whole text
                    else if (!typing) switch (advance)
                    {
                        case TutorialAdvance.Click:
                            yield break;

                        case TutorialAdvance.HarvestFocusedTile:
                            if (harvester != null && harvester.TryPickTile(out var c) && StepTiles(step).Contains(c) && harvester.TryHarvest(c))
                            {
                                waitingHarvest = true;      // the pickaxe may still be flying: Harvested comes on its chop
                                _hint.text = "";
                            }
                            break;

                        case TutorialAdvance.PressStartButton:
                            if (ClickedStartButton()) { setPressStart(true); yield break; }
                            break;
                    }
                }
                yield return null;
            }
        }

        // ---- Taking and placing an item ----------------------------------------

        /// <summary>Lets the player do just what the step asks: click this item's stand, or build on this one edge.</summary>
        private bool BeginItemStep(TutorialStep step, TutorialAdvance advance)
        {
            if (placer == null || placer.crafting == null || step.item == null || !placer.crafting.CanUse(step.item)) return false;

            if (advance == TutorialAdvance.TakeItem)
            {
                var paper = PaperFor(step.item);
                if (paper == null) return false;
                placer.Select(null);
                paper.AllowedBy = this;
                return true;
            }

            if (step.tiles == null || step.tiles.Count < 2 || placer.items == null
                || !placer.items.CanPlace(step.item, step.tiles[0], step.tiles[1])) return false;
            placer.Select(step.item);                               // normally still in hand from the step before
            placer.AllowOnlyEdge(this, step.tiles[0], step.tiles[1]);
            return true;
        }

        private bool ItemStepDone(TutorialStep step, TutorialAdvance advance) => advance switch
        {
            TutorialAdvance.TakeItem => placer.Selected == step.item,
            TutorialAdvance.PlaceItem => placer.items.EdgeItemDef(step.tiles[0], step.tiles[1]) == step.item,
            _ => false,
        };

        /// <summary>Takes back everything a step allowed or lit up (stands, the one edge).</summary>
        private void EndItemStep()
        {
            if (placer != null && placer.HasOnlyEdge) placer.AllowEveryEdge();
            foreach (var paper in _papers.Values)
                if (paper != null) { paper.AllowedBy = null; paper.Showcased = false; }
        }

        // ---- Targets -----------------------------------------------------------

        private void CollectTargets(TutorialStep step, List<Bounds> into)
        {
            var level = board != null ? board.Level : null;
            switch (step.focus)
            {
                case TutorialFocus.Tiles:
                case TutorialFocus.Resource:
                    foreach (var c in StepTiles(step)) AddTile(c, into);
                    break;
                case TutorialFocus.Item:
                    var paper = PaperFor(step.item);
                    if (paper != null) AddObject(paper.gameObject, into);
                    break;
                case TutorialFocus.Cities:
                    if (level != null) foreach (var t in level.TilesWithRole(TileRole.City)) AddTile(t.coord, into);
                    break;
                case TutorialFocus.Graveyards:
                    if (level != null) foreach (var t in level.TilesWithRole(TileRole.Goal)) AddTile(t.coord, into);
                    break;
                case TutorialFocus.Sources:
                    if (level != null) foreach (var t in level.TilesWithRole(TileRole.Source)) AddTile(t.coord, into);
                    break;
                case TutorialFocus.StartButton:
                    var shown = StartButtonHighlight();
                    if (shown != null) AddObject(shown.gameObject, into);
                    break;
                case TutorialFocus.SceneObject:
                    if (!string.IsNullOrEmpty(step.sceneObjectName))
                    {
                        var go = GameObject.Find(step.sceneObjectName);
                        if (go != null) AddObject(go, into);
                    }
                    break;
            }
            while (into.Count > _holes.Length) into.RemoveAt(into.Count - 1);
        }

        private void AddTile(HexCoord c, List<Bounds> into)
        {
            var go = board != null ? board.GetTileObject(c) : null;
            if (go != null) AddObject(go, into);
        }

        private static void AddObject(GameObject go, List<Bounds> into)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r is ParticleSystemRenderer) continue;
                if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; }
            }
            if (!any) b = new Bounds(go.transform.position, Vector3.one * 0.5f);
            into.Add(b);
        }

        private bool HasHarvestableTile(TutorialStep step)
        {
            if (harvester == null) return false;
            foreach (var c in StepTiles(step)) if (harvester.CanHarvest(c)) return true;
            return false;
        }

        private readonly Dictionary<ItemDefinition, CraftPaper> _papers = new Dictionary<ItemDefinition, CraftPaper>();

        /// <summary>The recipe paper on the table that makes this item.</summary>
        private CraftPaper PaperFor(ItemDefinition item)
        {
            if (item == null) return null;
            if (_papers.TryGetValue(item, out var p) && p != null) return p;
            foreach (var paper in FindObjectsByType<CraftPaper>(FindObjectsSortMode.None))
                if (paper.item == item) { _papers[item] = paper; return paper; }
            return null;
        }

        private PressableButton3D FindStartButton()
        {
            if (startButton != null) return startButton;
            var water = FindFirstObjectByType<WaterSimulation>();
            if (water == null) return null;
            foreach (var b in FindObjectsByType<PressableButton3D>(FindObjectsSortMode.None))
                for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
                    if (b.onClick.GetPersistentTarget(i) == water &&
                        b.onClick.GetPersistentMethodName(i) == nameof(WaterSimulation.StartSimulation))
                        return startButton = b;
            return null;
        }

        /// <summary>The Start button's machine (its parent, unless that's something big), or the button itself.</summary>
        private Transform StartButtonHighlight()
        {
            if (startButtonHighlight != null) return startButtonHighlight;
            var b = FindStartButton();
            if (b == null) return null;
            var parent = b.transform.parent;
            if (parent == null) return b.transform;
            var list = new List<Bounds>();
            AddObject(parent.gameObject, list);
            Vector3 size = list[0].size;
            return Mathf.Max(size.x, size.z) < 6f ? parent : b.transform;
        }

        private bool ClickedStartButton()
        {
            var b = FindStartButton();
            if (b == null || _cam == null) return false;
            Transform area = StartButtonHighlight();
            Ray ray = _cam.ScreenPointToRay(MousePosition());
            return Physics.Raycast(ray, out var hit, 2000f) &&
                   (hit.transform.IsChildOf(b.transform) || (area != null && hit.transform.IsChildOf(area)));
        }

        // ---- Camera ------------------------------------------------------------

        /// <summary>The camera pose that looks at the targets, 'amount' of the way from the board view.</summary>
        private void Focus(List<Bounds> targets, float amount, out Quaternion rot, out float fov)
        {
            Bounds all = targets[0];
            for (int i = 1; i < targets.Count; i++) all.Encapsulate(targets[i]);

            Vector3 camPos = _cam.transform.position;
            Vector3 dir = all.center - camPos;
            float dist = Mathf.Max(0.1f, dir.magnitude);
            Quaternion look = Quaternion.LookRotation(dir, Vector3.up);             // world up: never rolls the view
            // Size on the table (height barely shows from above, and would only shrink the zoom).
            float radius = Mathf.Max(0.3f, new Vector2(all.extents.x, all.extents.z).magnitude);
            float full = 2f * Mathf.Atan(radius / (dist * Mathf.Max(0.05f, targetScreenSize))) * Mathf.Rad2Deg;
            full = Mathf.Clamp(full, 8f, _homeFov);

            rot = Quaternion.Slerp(_homeRot, look, Mathf.Clamp01(amount * 2f));     // centred from Camera Focus 0.5 up
            fov = Mathf.Lerp(_homeFov, full, Mathf.Clamp01(amount));
        }

        // ---- Overlay -----------------------------------------------------------

        private void UpdateHoles(List<Bounds> targets)
        {
            if (_spotMat == null) return;
            int n = 0;
            float lowest = float.MaxValue;
            if (targets != null && _cam != null)
            {
                float scale = Screen.height / RefHeight;
                foreach (var b in targets)
                {
                    if (n >= _holes.Length) break;
                    if (!ScreenRect(b, out Vector2 min, out Vector2 max)) continue;
                    Vector2 c = (min + max) * 0.5f;
                    float r = Mathf.Max(max.x - min.x, max.y - min.y) * 0.5f * holePadding + 8f * scale;
                    _holes[n++] = new Vector4(c.x, c.y, r, 0f);
                    lowest = Mathf.Min(lowest, c.y - r);
                }
            }
            for (int i = n; i < _holes.Length; i++) _holes[i] = Vector4.zero;
            _spotMat.SetVectorArray(HolesId, _holes);
            _spotMat.SetFloat(HoleCountId, n);
            _spotMat.SetFloat("_Softness", holeSoftness * Screen.height / RefHeight);
            _spotMat.SetFloat("_Falloff", darknessFalloff * Screen.height / RefHeight);
            // Set every frame so the look can be tuned in the Inspector while playing.
            _spotMat.SetColor("_Color", dimColor);
            _spotMat.SetFloat("_OuterAlpha", outerDarkness);
            _spotMat.SetFloat("_Breath", breathing);

            // Panel: at the bottom, unless something highlighted is down there.
            if (targets != null) _panelTop = n > 0 && lowest < Screen.height * 0.3f;
            if (_panel != null)
            {
                float a = _panelTop ? 1f : 0f;
                _panel.anchorMin = _panel.anchorMax = new Vector2(0.5f, a);
                _panel.pivot = new Vector2(0.5f, a);
                _panel.anchoredPosition = new Vector2(0f, _panelTop ? -PanelMargin : PanelMargin);
            }
        }

        private bool ScreenRect(Bounds b, out Vector2 min, out Vector2 max)
        {
            min = new Vector2(float.MaxValue, float.MaxValue);
            max = new Vector2(float.MinValue, float.MinValue);
            bool any = false;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x,
                                             (i & 2) == 0 ? b.min.y : b.max.y,
                                             (i & 4) == 0 ? b.min.z : b.max.z);
                Vector3 s = _cam.WorldToScreenPoint(corner);
                if (s.z <= 0f) continue;
                any = true;
                min = Vector2.Min(min, s);
                max = Vector2.Max(max, s);
            }
            return any;
        }

        private void SetFade(float f)
        {
            if (_spotMat != null) _spotMat.SetFloat(FadeId, f);
            if (_panelGroup != null) _panelGroup.alpha = f;
        }

        private void EnsureOverlay()
        {
            if (_overlay != null) return;

            _overlay = new GameObject("TutorialOverlay", typeof(RectTransform));
            var canvas = _overlay.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 900;
            var scaler = _overlay.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, RefHeight);
            scaler.matchWidthOrHeight = 0.5f;

            // Spotlight, full screen.
            var source = spotlightMaterial != null ? spotlightMaterial : Resources.Load<Material>("TutorialSpotlight");
            _spotMat = source != null ? new Material(source) : new Material(Shader.Find("HexFluid/UI/TutorialSpotlight"));
            _spotMat.SetColor("_Color", dimColor);
            _spotMat.SetFloat("_OuterAlpha", outerDarkness);
            _spotMat.SetFloat("_Breath", breathing);
            var spot = NewRect("Spotlight", _overlay.transform);
            Stretch(spot);
            var img = spot.gameObject.AddComponent<RawImage>();
            img.material = _spotMat;
            img.raycastTarget = false;

            // Text: no box, just a soft shadow that fades out at its edges.
            var content = NewRect("Content", _overlay.transform);
            Stretch(content);
            _panelGroup = content.gameObject.AddComponent<CanvasGroup>();
            _panelGroup.blocksRaycasts = false;
            _panelGroup.interactable = false;

            _panel = NewRect("Panel", content);
            _panel.sizeDelta = new Vector2(1240f, 200f);

            var backdrop = NewRect("Backdrop", _panel);
            Stretch(backdrop, new Vector4(-120f, -50f, -120f, -50f));
            var bg = backdrop.gameObject.AddComponent<RawImage>();
            bg.texture = SoftBackdropTexture();
            bg.color = textBackdrop;
            bg.raycastTarget = false;

            _text = NewText("Text", _panel, fontSize, TextAlignmentOptions.Center);
            Stretch(_text.rectTransform, new Vector4(40f, 20f, 40f, 58f));

            _hint = NewText("Hint", _panel, fontSize * 0.5f, TextAlignmentOptions.Bottom);
            Stretch(_hint.rectTransform, new Vector4(40f, 0f, 40f, 14f));
            _hint.color = hintColor;

            // Skip hint: small and faint, in the screen's bottom-right corner.
            _skipText = NewText("Skip", content, fontSize * 0.42f, TextAlignmentOptions.BottomRight);
            Stretch(_skipText.rectTransform, new Vector4(32f, 0f, 32f, 24f));
            _skipText.text = skipHint;
            _skipText.color = new Color(textColor.r, textColor.g, textColor.b, 0.35f);

            SetFade(0f);
            _overlay.SetActive(false);
        }

        private static Texture2D _softBackdrop;

        /// <summary>A soft oval: opaque in the middle, fading smoothly to nothing at every edge.</summary>
        private static Texture2D SoftBackdropTexture()
        {
            if (_softBackdrop != null) return _softBackdrop;
            const int w = 128, h = 32;
            _softBackdrop = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "TutorialTextBackdrop",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave,
            };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w * 2f - 1f;
                float v = (y + 0.5f) / h * 2f - 1f;
                // Flat across most of the width, round at the ends.
                float dx = Mathf.Max(0f, Mathf.Abs(u) - 0.55f) / 0.45f;
                float d = Mathf.Sqrt(dx * dx + v * v);
                float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(d));
                px[y * w + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
            }
            _softBackdrop.SetPixels32(px);
            _softBackdrop.Apply(false, true);
            return _softBackdrop;
        }

        private TextMeshProUGUI NewText(string name, Transform parent, float size, TextAlignmentOptions align)
        {
            var t = NewRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            t.font = font != null ? font : Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            t.fontSize = size;
            t.color = textColor;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.raycastTarget = false;
            return t;
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>Fills the parent, inset by (left, top, right, bottom).</summary>
        private static void Stretch(RectTransform r, Vector4 inset = default)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(inset.x, inset.w);
            r.offsetMax = new Vector2(-inset.z, -inset.y);
        }

        // ---- Helpers -----------------------------------------------------------

        private bool AnyTileLanding() =>
            board != null && board.GetComponentInChildren<TileDropAnimator>() != null;

        private static float Ease(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private static IEnumerator WaitUnscaled(float seconds)
        {
            for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime) yield return null;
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

        private static bool EscPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }
    }
}
