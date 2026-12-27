#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Owns the list of levels and which one is being played. It's the only thing
    /// that knows about more than one level: it hands the current one to the
    /// HexBoard, and the board tells everyone else (harvester, hover, water, items)
    /// through HexBoard.LevelLoaded, so none of them reference a LevelData directly.
    ///
    /// When the water settles without reaching a city (WaterSimulation.WonEvent) it
    /// waits a moment, despawns the level and drops the next one in. When the water
    /// reaches a city (LostEvent) it plays the same level again.
    ///
    /// Keys: R = restart this level, Esc = back to the first level, right / left arrow =
    /// next / previous level (these also work during a tutorial, and end it). F1 lists
    /// every level to pick one from (see LevelSelect).
    /// Every change is the same in-scene animation: the old tiles fly up, the new
    /// ones drop in (see HexBoard). No scene is ever reloaded.
    ///
    /// Setup:
    ///   - Put this on your board object (or any object). Everything is auto-found.
    ///   - Fill 'levels' in play order (FirstLevel, SecondLevel, ...).
    ///   - Hook buttons to NextLevel() / RestartLevel() / LoadLevel(index) if you want.
    /// </summary>
    public class LevelManager : MonoBehaviour
    {
        [Header("References (auto-found if empty)")]
        public HexBoard board;
        public WaterSimulation water;
        public PlayerInventory inventory;
        public ItemCrafting crafting;

        [Tooltip("Runs the boss of boss levels. Added to this object automatically if the scene has none.")]
        public BossDirector bosses;

        [Tooltip("Cut-scene played when the game moves on to a boss level (table away, the boss arrives). Optional; auto-found.")]
        public BossIntro bossIntro;

        [Header("Levels")]
        [Tooltip("Levels in play order. Mark a level as a boss level on the level asset itself (Is Boss + Boss).")]
        public List<LevelData> levels = new List<LevelData>();

        [Tooltip("Index of the level to start on (0 = the first).")]
        [Min(0)] public int startLevel = 0;

        [Header("Flow")]
        [Tooltip("Go to the next level automatically when the player wins.")]
        public bool autoAdvanceOnWin = true;

        [Tooltip("Seconds to wait after a win before the next level loads (enjoy the result first).")]
        [Min(0f)] public float nextLevelDelay = 2.5f;

        [Tooltip("Play the same level again when the water reaches a city.")]
        public bool restartOnFail = true;

        [Tooltip("Seconds to wait after a loss before the level restarts (see the water hit the city first).")]
        [Min(0f)] public float restartDelay = 2f;

        [Header("Sounds")]
        [Tooltip("Played once when the level is solved.")]
        public SoundSO solveSound;

        [Tooltip("Played once when the level is failed, or restarted with R.")]
        public SoundSO unsolveSound;

        [Tooltip("Quiet background loop while the player builds (from the level drop-in until Start is pressed).")]
        public SoundSO buildLoop;

        [Tooltip("Played when the flood starts. Cut off when the level is solved or failed.")]
        public SoundSO floodStartSound;

        [Header("Keys")]
        [Tooltip("R restarts the current level, Esc goes back to the first level.")]
        public bool keyboardShortcuts = true;

        [Tooltip("Right arrow goes to the next level, left arrow to the previous one, without having to win.")]
        public bool arrowKeysChangeLevel = true;

        [Tooltip("Empty the resources and crafted items when a level starts, so each level is played from scratch.")]
        public bool resetInventoryEachLevel = true;

        public int CurrentIndex { get; private set; } = -1;
        public LevelData CurrentLevel => CurrentIndex >= 0 && CurrentIndex < levels.Count ? levels[CurrentIndex] : null;
        public bool HasNextLevel => CurrentIndex + 1 < levels.Count;
        public bool HasPreviousLevel => CurrentIndex > 0;

        /// <summary>True if the level being played is marked as a boss level.</summary>
        public bool IsBossLevel => CurrentLevel != null && CurrentLevel.isBoss;

        /// <summary>Fires when a level has been built: (index, level asset).</summary>
        public event Action<int, LevelData> LevelStarted;

        /// <summary>Fires when the last level is won.</summary>
        public event Action AllLevelsCompleted;

        private Coroutine _advance;
        private bool _anyLevelLoaded;
        private TutorialDirector _tutorial;

        private void Awake()
        {
            _tutorial = FindFirstObjectByType<TutorialDirector>();
            if (board == null) board = GetComponent<HexBoard>();
            if (board == null) board = FindFirstObjectByType<HexBoard>();
            if (water == null) water = FindFirstObjectByType<WaterSimulation>();
            if (inventory == null) inventory = FindFirstObjectByType<PlayerInventory>();
            if (crafting == null) crafting = FindFirstObjectByType<ItemCrafting>();
            if (bosses == null) bosses = FindFirstObjectByType<BossDirector>();
            if (bosses == null) bosses = gameObject.AddComponent<BossDirector>();
            if (bossIntro == null) bossIntro = FindFirstObjectByType<BossIntro>();
            if (bossIntro != null && bossIntro.bosses == null) bossIntro.bosses = bosses;

            // Hand the board its first level before anything Starts, so it builds
            // that one (once) instead of whatever is assigned on it in the scene.
            if (board != null && levels.Count > 0)
            {
                CurrentIndex = Mathf.Clamp(startLevel, 0, levels.Count - 1);
                board.level = levels[CurrentIndex];
            }
        }

        private void OnEnable()
        {
            if (board != null) board.LevelLoaded += OnLevelLoaded;
            if (water != null) { water.WonEvent += OnWon; water.LostEvent += OnLost; water.StageChanged += OnStageChanged; }
        }

        private void OnDisable()
        {
            if (board != null) board.LevelLoaded -= OnLevelLoaded;
            if (water != null) { water.WonEvent -= OnWon; water.LostEvent -= OnLost; water.StageChanged -= OnStageChanged; }
            Sfx.StopLoop(buildLoop);
        }

        private void Update()
        {
            if (levels.Count == 0) return;
            if (arrowKeysChangeLevel && ArrowKeys()) return;
            if (!keyboardShortcuts || InputBlocker.Blocked) return;
            if (RestartPressed())
            {
                // A pending fail-restart already played its sound.
                if (_advance == null) Sfx.Play(unsolveSound);
                RestartLevel();
            }
            else if (FirstLevelPressed()) LoadLevel(0);
        }

        /// <summary>
        /// Right / left arrow: next / previous level. A running tutorial doesn't stop them
        /// (loading a level ends it), but the menu, the book and cut-scenes do. Ignored while
        /// the old tiles are still flying off, so a change always finishes before the next.
        /// </summary>
        private bool ArrowKeys()
        {
            if (InputBlocker.BlockedExceptBy(_tutorial) || board == null || board.IsChangingLevel) return false;
            if (NextLevelPressed() && HasNextLevel) LoadLevel(CurrentIndex + 1);
            else if (PreviousLevelPressed() && HasPreviousLevel) LoadLevel(CurrentIndex - 1);
            else return false;
            return true;
        }

        // ---- Control -----------------------------------------------------------

        /// <summary>Despawns the current level and loads the one at 'index'.</summary>
        public void LoadLevel(int index)
        {
            if (board == null || index < 0 || index >= levels.Count || levels[index] == null)
            {
                Debug.LogError($"LevelManager: no level at index {index}.", this);
                return;
            }

            if (_advance != null) StopCoroutine(_advance);
            _advance = null;
            if (bossIntro != null) bossIntro.Cancel();   // a load mid-intro wins

            bool sameLevel = index == CurrentIndex && board.Level != null;
            CurrentIndex = index;
            if (resetInventoryEachLevel)
            {
                if (inventory != null) inventory.Clear();
                if (crafting != null) crafting.Clear();
            }

            LevelData next = levels[index];
            if (bossIntro != null && bossIntro.ShouldPlay(next, sameLevel))
            {
                // Table away, the boss arrives, table back; then the level drops in.
                bossIntro.Play(next, () => { if (CurrentLevel == next) board.LoadLevel(next); });
                return;
            }
            board.LoadLevel(next);   // board despawns the old tiles, builds the new ones, fires LevelLoaded
        }

        public void NextLevel()
        {
            if (HasNextLevel) LoadLevel(CurrentIndex + 1);
            else
            {
                Debug.Log("LevelManager: all levels complete.", this);
                AllLevelsCompleted?.Invoke();
            }
        }

        public void RestartLevel() => LoadLevel(Mathf.Max(0, CurrentIndex));

        // ---- Events ------------------------------------------------------------

        private void OnLevelLoaded(LevelData level)
        {
            _anyLevelLoaded = true;
            Sfx.PlayLoop(buildLoop);
            LevelStarted?.Invoke(CurrentIndex, CurrentLevel);
        }

        /// <summary>The build loop runs until Start floods the board, then the riser takes over.</summary>
        private void OnStageChanged(FloodStage stage)
        {
            switch (stage)
            {
                case FloodStage.Flooding:
                    Sfx.StopLoop(buildLoop);
                    Sfx.Play(floodStartSound);
                    break;
                case FloodStage.Calm:          // the level is changing (or restarting)
                case FloodStage.Cloudburst:
                    Sfx.Stop(floodStartSound);
                    if (_anyLevelLoaded) Sfx.PlayLoop(buildLoop);   // stay quiet behind the main menu
                    break;
            }
        }

        private void OnWon()
        {
            Sfx.Stop(floodStartSound);
            Sfx.Play(solveSound);
            if (autoAdvanceOnWin) After(nextLevelDelay, NextLevel);
        }

        private void OnLost()
        {
            Sfx.Stop(floodStartSound);
            Sfx.Play(unsolveSound);
            if (restartOnFail) After(restartDelay, RestartLevel);
        }

        /// <summary>Runs 'then' after a delay. Any level load in between (R, Esc...) cancels it.</summary>
        private void After(float delay, Action then)
        {
            if (_advance != null) StopCoroutine(_advance);
            _advance = StartCoroutine(Wait(delay, then));
        }

        private IEnumerator Wait(float delay, Action then)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            _advance = null;
            then();
        }

        // ---- Input (old Input Manager or new Input System) --------------------

        private static bool RestartPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.R);
#endif
        }

        private static bool NextLevelPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.rightArrowKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.RightArrow);
#endif
        }

        private static bool PreviousLevelPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.leftArrowKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.LeftArrow);
#endif
        }

        private static bool FirstLevelPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }
    }
}
