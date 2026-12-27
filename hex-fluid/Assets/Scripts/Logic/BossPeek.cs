#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// On a boss level the mouse wheel looks up at the boss and back down:
    ///   wheel up   = the camera turns to the boss (framed as in the intro: its BossStage's
    ///                Look Point and Look Field Of View),
    ///   wheel down = back to the board.
    /// Turning the wheel the other way mid-turn just reverses it.
    ///
    /// Rotation only, like the other camera turns. While the camera is off the board the
    /// game's clicks and keys are off (InputBlocker), so nothing gets harvested or placed
    /// by accident. It keeps out of the way of cut-scenes: it doesn't start while input is
    /// blocked or the boss is using the camera itself, and it goes back to the board by
    /// itself when the level is won, lost or left.
    ///
    /// Setup: one in the scene (it is on the HexBoard object). Everything is auto-found.
    /// </summary>
    public class BossPeek : MonoBehaviour
    {
        [Header("References (auto-found if empty)")]
        public HexBoard board;
        public WaterSimulation water;

        [Header("Feel")]
        [Tooltip("Seconds the camera takes to turn to the boss, and back.")]
        [Min(0.01f)] public float turnDuration = 0.6f;

        [Tooltip("Wheel down looks at the boss and wheel up goes back, instead of the other way round.")]
        public bool invertWheel = false;

        [Header("Audio (optional)")]
        public SoundSO lookSound;
        public SoundSO returnSound;

        /// <summary>True while the camera is turned (or turning) away from the board.</summary>
        public bool IsPeeking { get; private set; }

        private BossDirector _bosses;    // LevelManager may add it at runtime
        private Camera _cam;
        private Quaternion _home, _onBoss;
        private float _homeFov, _bossFov;
        private float _k;                // 0 = board, 1 = boss
        private bool _toBoss;

        private void Awake()
        {
            if (board == null) board = FindFirstObjectByType<HexBoard>();
            if (water == null) water = FindFirstObjectByType<WaterSimulation>();
        }

        private void OnEnable()
        {
            if (board != null) board.LevelUnloading += SnapBack;
            if (water != null) { water.WonEvent += LookBack; water.LostEvent += LookBack; }
        }

        private void OnDisable()
        {
            if (board != null) board.LevelUnloading -= SnapBack;
            if (water != null) { water.WonEvent -= LookBack; water.LostEvent -= LookBack; }
            SnapBack();
        }

        private void Update()
        {
            BossBehaviour boss = ActiveBoss();
            if (IsPeeking && (boss == null || boss.UsesCamera || _cam == null)) { SnapBack(); return; }

            float wheel = Wheel() * (invertWheel ? -1f : 1f);
            if (wheel > 0f) LookAtBoss(boss);
            else if (wheel < 0f) LookBack();

            if (IsPeeking) Turn();
        }

        // ---- Control -----------------------------------------------------------

        private void LookAtBoss(BossBehaviour boss)
        {
            if (_toBoss) return;
            if (!IsPeeking)
            {
                if (boss == null || boss.UsesCamera || InputBlocker.Blocked || board.IsChangingLevel) return;
                _cam = GameCamera.Current;
                if (_cam == null) return;

                _home = _cam.transform.rotation;
                _homeFov = _cam.fieldOfView;
                Aim(boss);
                _k = 0f;
                IsPeeking = true;
                InputBlocker.Block(this);
            }
            _toBoss = true;
            Sfx.Play(lookSound);
        }

        /// <summary>Turns the camera back to the board (does nothing if it's already there).</summary>
        public void LookBack()
        {
            if (!_toBoss) return;
            _toBoss = false;
            Sfx.Play(returnSound);
        }

        /// <summary>Back on the board right now, and the player's input is given back.</summary>
        private void SnapBack()
        {
            if (!IsPeeking) return;
            if (_cam != null) { _cam.transform.rotation = _home; _cam.fieldOfView = _homeFov; }
            IsPeeking = _toBoss = false;
            InputBlocker.Unblock(this);
        }

        private void Turn()
        {
            _k = Mathf.MoveTowards(_k, _toBoss ? 1f : 0f, Time.unscaledDeltaTime / turnDuration);
            if (_k <= 0f && !_toBoss) { SnapBack(); return; }     // exactly the view it started from

            float e = Mathf.SmoothStep(0f, 1f, _k);
            _cam.transform.rotation = Quaternion.Slerp(_home, _onBoss, e);
            _cam.fieldOfView = Mathf.Lerp(_homeFov, _bossFov, e);
        }

        // ---- Helpers -----------------------------------------------------------

        private BossBehaviour ActiveBoss()
        {
            if (_bosses == null) _bosses = FindFirstObjectByType<BossDirector>();
            return _bosses != null ? _bosses.ActiveBoss : null;
        }

        /// <summary>The same framing as the intro.</summary>
        private void Aim(BossBehaviour boss)
        {
            var stage = boss.Level != null ? BossStage.For(boss.Level.boss) : null;
            Vector3 target = stage != null && stage.lookPoint != null ? stage.lookPoint.position : BossIntro.ModelCenter(boss);
            Vector3 dir = target - _cam.transform.position;
            _onBoss = dir.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(dir, Vector3.up) : _home;
            _bossFov = stage != null && stage.lookFieldOfView > 0f ? stage.lookFieldOfView : _homeFov;
        }

        /// <summary>Wheel movement this frame: above 0 = up / away from the player.</summary>
        private static float Wheel()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null ? Mouse.current.scroll.ReadValue().y : 0f;
#else
            return Input.mouseScrollDelta.y;
#endif
        }
    }
}
