using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// The cut-scene played when the game moves on to a boss level:
    ///   1. The old level's tiles and everything on the table ('Table Props') fly up.
    ///   2. The table flies up too.
    ///   3. The camera turns to look ahead, and the boss appears further back than its
    ///      spawn place ('Spawn Behind').
    ///   4. The boss comes towards the player to its spawn place. The screen shakes,
    ///      harder and harder as it gets closer; a kick when it arrives.
    ///   5. The camera turns back to the table, the table comes down, the props land,
    ///      and the boss level drops in. The same boss object is then started as usual.
    /// Input is blocked the whole time.
    ///
    /// LevelManager starts it (only when the level changes to a boss level, not on a
    /// restart unless 'Play On Restart'). Put it on the board object; the references
    /// are found automatically. Every timing and feel is a field below.
    /// </summary>
    public class BossIntro : MonoBehaviour
    {
        [Header("References (auto-found if empty)")]
        public HexBoard board;
        public BossDirector bosses;

        [Header("When")]
        [Tooltip("Also play it when the boss level is restarted (R, or after a loss). Off = only when arriving at the boss level.")]
        public bool playOnRestart = false;

        [Header("Table")]
        [Tooltip("The table itself. It flies up after the props and comes back down before them.")]
        public Transform table;

        [Tooltip("Everything standing on the table (book, papers, start button, badge spot...). " +
                 "They fly up first and land again last. The level's tiles go by themselves.")]
        public List<Transform> tableProps = new List<Transform>();

        [Tooltip("How far up the props fly (world units). High enough to be out of view.")]
        public float propRiseHeight = 30f;

        [Tooltip("Seconds each prop takes to fly up / to come down.")]
        [Min(0.01f)] public float propRiseDuration = 0.5f;
        [Min(0.01f)] public float propDropDuration = 0.8f;

        [Tooltip("Max random delay between the props (0 = all together).")]
        [Min(0f)] public float propStagger = 0.2f;

        [Tooltip("How far up the table flies (world units).")]
        public float tableRiseHeight = 45f;

        [Tooltip("Seconds the table takes to fly up / to come down.")]
        [Min(0.01f)] public float tableRiseDuration = 0.9f;
        [Min(0.01f)] public float tableDropDuration = 1.1f;

        [Tooltip("Pause after the table is gone, before the camera looks ahead.")]
        [Min(0f)] public float pauseAfterTable = 0.35f;

        [Header("Look ahead")]
        [Tooltip("Seconds the camera takes to turn from the table to the boss's place (and back).")]
        [Min(0.01f)] public float lookDuration = 1.1f;
        [Min(0.01f)] public float lookBackDuration = 0.9f;

        [Tooltip("What the camera looks at. Empty = the middle of the boss's model at its spawn place.")]
        public Transform lookTarget;

        [Tooltip("Moves the aim point (world units), e.g. up towards the boss's face.")]
        public Vector3 aimOffset = Vector3.zero;

        [Tooltip("How much the camera follows the boss while it comes (0 = stays on the spawn place, 1 = right on the boss).")]
        [Range(0f, 1f)] public float followBoss = 0.5f;

        [Header("Boss")]
        [Tooltip("Only for a boss without a BossStage (or one with no Start Point): how much further away than where it stands " +
                 "the boss appears (world units, straight back from the camera).")]
        public float spawnBehind = 30f;

        [Tooltip("Pause after the camera has turned, before the boss appears.")]
        [Min(0f)] public float appearDelay = 0.3f;

        [Tooltip("Seconds the boss grows in from nothing when it appears (0 = just pops in).")]
        [Min(0f)] public float appearDuration = 0.4f;

        [Tooltip("Seconds it takes to come to its spawn place.")]
        [Min(0.05f)] public float approachDuration = 3.5f;

        [Tooltip("How it comes over time. X = time (0..1), Y = how far (0 = where it appeared, 1 = its spawn place).")]
        public AnimationCurve approachCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Tooltip("Up-and-down bob while it comes, like heavy steps (world units). 0 = glides.")]
        public float stepHeight = 0f;

        [Tooltip("Steps per second.")]
        [Min(0f)] public float stepRate = 2f;

        [Tooltip("Seconds the camera stays on the boss after it has arrived.")]
        [Min(0f)] public float holdOnBoss = 1.2f;

        [Header("Shake")]
        [Tooltip("Strongest shake (degrees), reached as the boss arrives.")]
        [Min(0f)] public float maxShake = 2.2f;

        [Tooltip("How the shake grows while the boss comes. X = time (0..1), Y = share of Max Shake.")]
        public AnimationCurve shakeGrowth = new AnimationCurve(
            new Keyframe(0f, 0f, 0f, 0f),
            new Keyframe(1f, 1f, 2f, 0f));

        [Tooltip("How fast the shake jitters.")]
        [Min(0f)] public float shakeFrequency = 22f;

        [Tooltip("Extra jolt when the boss arrives (degrees). 0 = none.")]
        [Min(0f)] public float arrivalKick = 3f;

        [Tooltip("Seconds the arrival jolt (and the shake) takes to die out.")]
        [Min(0.01f)] public float arrivalKickDuration = 0.6f;

        [Header("After")]
        [Tooltip("Start dropping the level this long before the last prop lands (0 = after it lands).")]
        [Min(0f)] public float levelOverlap = 0.3f;

        [Header("Audio (optional)")]
        public SoundSO propsRiseSound;
        public SoundSO tableRiseSound;
        public SoundSO bossAppearSound;
        [Tooltip("Loops while the boss comes (rumble, footsteps...).")]
        public SoundSO approachLoop;
        public SoundSO bossArriveSound;
        public SoundSO tableDropSound;

        /// <summary>True while the intro plays.</summary>
        public bool IsPlaying { get; private set; }

        private class Piece
        {
            public Transform t;
            public Vector3 rest;
            public List<PressableButton3D> buttons = new List<PressableButton3D>();
            public Animator animator;
            public bool animatorWasOn;
        }

        private readonly List<Piece> _pieces = new List<Piece>();
        private Piece _table;
        private Coroutine _run;
        private Camera _cam;
        private Quaternion _home;
        private float _homeFov;
        private bool _homeSaved;
        private BossBehaviour _boss;
        private float _seed;

        private void Awake()
        {
            if (board == null) board = GetComponent<HexBoard>();
            if (board == null) board = FindFirstObjectByType<HexBoard>();
        }

        private void OnDisable() => Cancel();

        /// <summary>Should arriving at 'level' play the intro?</summary>
        public bool ShouldPlay(LevelData level, bool sameLevel) =>
            isActiveAndEnabled && !IsPlaying && level != null && level.isBoss && level.boss != null
            && (!sameLevel || playOnRestart) && Application.isPlaying;

        /// <summary>Plays the intro for 'level'; 'buildLevel' is called at the end to drop the level in.</summary>
        public void Play(LevelData level, Action buildLevel)
        {
            Cancel();
            if (board == null) board = FindFirstObjectByType<HexBoard>();
            if (bosses == null) bosses = FindFirstObjectByType<BossDirector>();
            _run = StartCoroutine(Run(level, buildLevel));
        }

        /// <summary>Stops the intro right now: everything snaps back where it was, the staged boss is removed.</summary>
        public void Cancel()
        {
            StopAllCoroutines();                       // the run and any prop still in the air
            _run = null;
            foreach (var p in _pieces) Land(p);
            _pieces.Clear();
            if (_table != null) Land(_table);
            _table = null;
            if (!IsPlaying) return;

            Sfx.StopLoop(approachLoop);
            if (_homeSaved && _cam != null) { _cam.transform.rotation = _home; _cam.fieldOfView = _homeFov; }
            _homeSaved = false;
            if (bosses != null) bosses.DiscardStaged();
            _boss = null;
            InputBlocker.Unblock(this);
            IsPlaying = false;
        }

        // =====================================================================

        private IEnumerator Run(LevelData level, Action buildLevel)
        {
            IsPlaying = true;
            InputBlocker.Block(this);
            _seed = UnityEngine.Random.value * 100f;

            // 1. The level and the props fly away.
            CollectPieces();
            float wait = board != null ? board.Despawn() : 0f;

            // The board view to come back to. Taken after the unload, which puts back any
            // camera move of the old level (e.g. a tutorial looking at something).
            _cam = GameCamera.Current;
            if (_cam != null) { _home = _cam.transform.rotation; _homeFov = _cam.fieldOfView; _homeSaved = true; }
            Sfx.Play(propsRiseSound);
            foreach (var p in _pieces)
            {
                float delay = UnityEngine.Random.Range(0f, propStagger);
                StartCoroutine(Rise(p, propRiseHeight, delay, propRiseDuration));
                wait = Mathf.Max(wait, delay + propRiseDuration);
            }
            yield return Wait(wait);

            // 2. The table flies away.
            if (_table != null)
            {
                Sfx.Play(tableRiseSound);
                yield return Rise(_table, tableRiseHeight, 0f, tableRiseDuration);
            }
            yield return Wait(pauseAfterTable);

            // 3. Look ahead at where the boss will stand; it appears further back.
            _boss = bosses != null ? bosses.StageBoss(level) : null;
            if (_boss != null && _cam != null)
            {
                Transform cam = _cam.transform;
                Transform b = _boss.transform;
                Vector3 spot = b.position;
                Vector3 scale = b.localScale;
                var stage = BossStage.For(level.boss);

                // What the camera looks at once the boss has arrived (aimSpot), and the same
                // point relative to the boss, so the camera can follow it while it comes.
                Vector3 aimSpot;
                if (stage != null && stage.lookPoint != null) aimSpot = stage.lookPoint.position;
                else if (lookTarget != null) aimSpot = lookTarget.position + aimOffset;
                else aimSpot = ModelCenter(_boss) + aimOffset;
                Vector3 followOffset = aimSpot - spot;

                // Wider view on the boss if its stage asks for one.
                float lookFov = stage != null && stage.lookFieldOfView > 0f ? stage.lookFieldOfView : _homeFov;

                // Where it appears: its BossStage's Start Point, else straight back from the camera.
                Vector3 from;
                if (stage != null && stage.startPoint != null) from = stage.startPoint.position;
                else
                {
                    Vector3 back = spot - cam.position;
                    back.y = 0f;
                    back = back.sqrMagnitude > 1e-4f ? back.normalized : Vector3.forward;
                    from = spot + back * spawnBehind;
                }
                _boss.gameObject.SetActive(false);

                Quaternion lookSpot = LookAt(cam.position, aimSpot);
                yield return Turn(cam, _home, lookSpot, lookDuration, _homeFov, lookFov);
                yield return Wait(appearDelay);

                // 4. It appears and comes; the shake grows.
                b.position = from;
                _boss.gameObject.SetActive(true);
                Sfx.Play(bossAppearSound);
                Sfx.PlayLoop(approachLoop);

                float t = 0f;
                while (t < approachDuration)
                {
                    float k = t / approachDuration;
                    float grow = appearDuration > 0f ? Mathf.SmoothStep(0f, 1f, t / appearDuration) : 1f;
                    b.localScale = scale * Mathf.Max(0.001f, grow);
                    float bob = stepHeight > 0f ? Mathf.Abs(Mathf.Sin(t * stepRate * Mathf.PI)) * stepHeight : 0f;
                    b.position = Vector3.LerpUnclamped(from, spot, approachCurve.Evaluate(k)) + Vector3.up * bob;

                    Vector3 aim = Vector3.Lerp(aimSpot, b.position + followOffset, followBoss);
                    float shake = maxShake * Mathf.Max(0f, shakeGrowth.Evaluate(k));
                    cam.rotation = LookAt(cam.position, aim) * Shake(t, shake);
                    yield return null;
                    t += Time.deltaTime;
                }
                b.position = spot;
                b.localScale = scale;
                Sfx.StopLoop(approachLoop);
                Sfx.Play(bossArriveSound);

                // Arrived: one jolt, the shake dies out, hold on the boss.
                Quaternion onBoss = LookAt(cam.position, aimSpot);
                float peak = maxShake * Mathf.Max(0f, shakeGrowth.Evaluate(1f)) + arrivalKick;
                t = 0f;
                while (t < holdOnBoss || t < arrivalKickDuration)
                {
                    float fade = 1f - Mathf.Clamp01(t / arrivalKickDuration);
                    cam.rotation = onBoss * Shake(approachDuration + t, peak * fade * fade);
                    yield return null;
                    t += Time.deltaTime;
                }

                // 5. Back to the table.
                yield return Turn(cam, cam.rotation, _home, lookBackDuration, lookFov, _homeFov);
            }

            // The table comes down, then the props, then the level.
            if (_table != null)
            {
                Sfx.Play(tableDropSound);
                yield return Drop(_table, tableRiseHeight, 0f, tableDropDuration);
            }
            float props = 0f;
            foreach (var p in _pieces)
            {
                float delay = UnityEngine.Random.Range(0f, propStagger);
                StartCoroutine(Drop(p, propRiseHeight, delay, propDropDuration));
                props = Mathf.Max(props, delay + propDropDuration);
            }
            yield return Wait(Mathf.Max(0f, props - levelOverlap));

            _run = null;
            _homeSaved = false;
            _boss = null;
            IsPlaying = false;
            InputBlocker.Unblock(this);
            buildLevel?.Invoke();                       // the board builds; BossDirector starts the staged boss
            // (the last props keep landing on their own coroutines)
        }

        // ---- Pieces ----------------------------------------------------------

        private void CollectPieces()
        {
            foreach (var p in _pieces) Land(p);        // any left from last time
            _pieces.Clear();
            foreach (var t in tableProps)
                if (t != null && t.gameObject.activeInHierarchy && t != table) _pieces.Add(MakePiece(t));
            _table = table != null && table.gameObject.activeInHierarchy ? MakePiece(table) : null;
        }

        private static Piece MakePiece(Transform t)
        {
            var p = new Piece { t = t, rest = t.position, animator = t.GetComponent<Animator>() };
            foreach (var b in t.GetComponentsInChildren<PressableButton3D>())
                if (b.enabled) { b.enabled = false; p.buttons.Add(b); }   // they move their own Y
            if (p.animator != null) { p.animatorWasOn = p.animator.enabled; p.animator.enabled = false; }
            return p;
        }

        /// <summary>Puts a piece back at rest and gives back what was switched off.</summary>
        private static void Land(Piece p)
        {
            if (p.t == null) return;
            p.t.position = p.rest;
            foreach (var b in p.buttons) if (b != null) b.enabled = true;
            p.buttons.Clear();
            if (p.animator != null) p.animator.enabled = p.animatorWasOn;
        }

        private IEnumerator Rise(Piece p, float height, float delay, float duration)
        {
            yield return Wait(delay);
            Vector3 top = p.rest + Vector3.up * height;
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                if (p.t == null) yield break;
                float k = t / duration;
                p.t.position = Vector3.LerpUnclamped(p.rest, top, k * k * k);     // slow, then away
                yield return null;
            }
            if (p.t != null) p.t.position = top;
        }

        private IEnumerator Drop(Piece p, float height, float delay, float duration)
        {
            if (p.t == null) yield break;
            Vector3 top = p.rest + Vector3.up * height;
            p.t.position = top;
            yield return Wait(delay);
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                if (p.t == null) yield break;
                float u = 1f - t / duration;
                p.t.position = Vector3.LerpUnclamped(top, p.rest, 1f - u * u * u);   // fast, then settles
                yield return null;
            }
            Land(p);
        }

        // ---- Camera ----------------------------------------------------------

        private static Quaternion LookAt(Vector3 from, Vector3 target)
        {
            Vector3 dir = target - from;
            return dir.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.LookRotation(dir, Vector3.up);
        }

        /// <summary>Turns the camera from 'a' to 'b' (and its field of view from fovA to fovB), easing in and out.</summary>
        private IEnumerator Turn(Transform cam, Quaternion a, Quaternion b, float duration, float fovA, float fovB)
        {
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / duration);
                cam.rotation = Quaternion.Slerp(a, b, k);
                if (_cam != null) _cam.fieldOfView = Mathf.Lerp(fovA, fovB, k);
                yield return null;
            }
            cam.rotation = b;
            if (_cam != null) _cam.fieldOfView = fovB;
        }

        /// <summary>A rotational jitter of about 'degrees', from Perlin noise.</summary>
        private Quaternion Shake(float t, float degrees)
        {
            if (degrees <= 0f) return Quaternion.identity;
            float n = t * shakeFrequency;
            float pitch = Mathf.PerlinNoise(_seed, n) * 2f - 1f;
            float yaw = Mathf.PerlinNoise(_seed + 3.1f, n) * 2f - 1f;
            float roll = (Mathf.PerlinNoise(_seed + 7.7f, n) * 2f - 1f) * 0.6f;
            return Quaternion.Euler(new Vector3(pitch, yaw, roll) * degrees);
        }

        /// <summary>Middle of everything the boss renders, or its pivot if it renders nothing.</summary>
        internal static Vector3 ModelCenter(BossBehaviour boss)
        {
            var renderers = boss.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return boss.transform.position;
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b.center;
        }

        private static IEnumerator Wait(float seconds)
        {
            for (float t = 0f; t < seconds; t += Time.deltaTime) yield return null;
        }
    }
}
