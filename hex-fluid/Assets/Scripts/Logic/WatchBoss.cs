using System;
using System.Collections;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// The Watchmaker, the second boss. This file moves his arms and his cane; what he does to
    /// the board (his round of strikes) is in WatchBossStrikes.cs.
    ///   - Before his level starts (the boss intro) he holds the cane upright in one hand
    ///     and keeps the other in front of his waist.
    ///   - When the level starts he reaches over the table, lays the cane on it, lets go,
    ///     and rests both hands on the edge of the table. With 'Strike With Cane' on he keeps
    ///     hold of it instead, and hits the tiles with it (WatchBossCane.cs).
    ///
    /// The arms are bones without an Animator: every frame each arm is bent so that its
    /// sleeve ends at the wrist (two-bone IK). All the poses are fields below. The poses
    /// before the level are in the boss's own space; everything on the table is in WORLD
    /// space, because the table doesn't move with him.
    ///
    /// To see the poses without playing: the component's menu (three dots) has two Previews.
    /// </summary>
    public partial class WatchBoss : BossBehaviour
    {
        [Serializable]
        public class Arm
        {
            [Tooltip("+1 = the arm on the boss's +X side (left on screen), -1 = the other one.")]
            public float side = 1f;
            public Transform upper, fore, hand, fingers, fingerTips;

            [Tooltip("Shoulder, in the boss's space.")]
            public Vector3 shoulder;

            [Tooltip("Lengths the sleeve was modelled with (set when the rig was made).")]
            public float upperRest = 8f, foreRest = 5f;
        }

        [Serializable]
        public struct HandPose
        {
            public Vector3 wrist;
            public Quaternion rotation;   // identity = palm down, fingers towards the player
            public float curl;            // degrees each finger joint is bent
            public float slide;           // where he holds the cane: this far from its usual grip, + towards the knob
            public Vector3 deeper;        // how much deeper in the hand the cane sits than 'grip' (a tight fist)

            public static HandPose Lerp(HandPose a, HandPose b, float k) => new HandPose
            {
                wrist = Vector3.LerpUnclamped(a.wrist, b.wrist, k),
                rotation = Quaternion.SlerpUnclamped(a.rotation, b.rotation, k),
                curl = Mathf.LerpUnclamped(a.curl, b.curl, k),
                slide = Mathf.LerpUnclamped(a.slide, b.slide, k),
                deeper = Vector3.LerpUnclamped(a.deeper, b.deeper, k),
            };
        }

        [Header("Rig")]
        [Tooltip("The arm that holds the cane.")]
        public Arm caneArm = new Arm { side = 1f };
        public Arm otherArm = new Arm { side = -1f };

        [Tooltip("The cane. Its pivot is where he grips it, its up points at the knob.")]
        public Transform cane;

        [Tooltip("Arm lengths used in the game. Longer than modelled so he can reach the table.")]
        [Min(0.1f)] public float upperLength = 9f;
        [Min(0.1f)] public float foreLength = 8.2f;

        [Tooltip("Which way the elbows point (X = away from the body).")]
        public Vector3 elbowHint = new Vector3(1f, -0.35f, -0.15f);

        [Header("Before the level (boss's space)")]
        [Tooltip("Wrist of the hand that holds the cane.")]
        public Vector3 holdWrist = new Vector3(11f, 34.5f, 3f);

        [Tooltip("Wrist of the other hand, in front of his waist (X is on that arm's side).")]
        public Vector3 waistWrist = new Vector3(-7.2f, 33.5f, 5.6f);

        [Tooltip("Where the cane sits in the hand: below the palm (Y) and towards the fingers (Z).")]
        public Vector3 grip = new Vector3(0f, -0.65f, 3.3f);

        [Tooltip("How far the fingers are bent around the cane (degrees per joint).")]
        [Range(0f, 110f)] public float gripCurl = 72f;

        [Header("On the table (world space)")]
        [Tooltip("Where he grips the cane when it lies on the table.")]
        public Vector3 caneOnTable = new Vector3(2.2f, 1.1f, -11.6f);

        [Tooltip("How the cane lies: turned on the table (degrees).")]
        public float caneTurn = 4f;

        [Tooltip("How much the knob end is raised: the knob is thicker than the stick (degrees).")]
        public float caneTilt = 4f;

        [Tooltip("Wrist of the hand resting on the table, on the cane's side. The other hand mirrors it.")]
        public Vector3 restWrist = new Vector3(4.4f, 1.75f, -19f);

        [Tooltip("The X the two hands mirror around (middle of the boss).")]
        public float restMiddle = -0.6f;

        [Tooltip("Resting hands: fingers turned towards the middle, and tipped down (degrees).")]
        public float restTurnIn = 10f;
        public float restTipDown = 2f;
        [Range(0f, 110f)] public float restCurl = 4f;

        [Header("Laying the cane down")]
        [Tooltip("Wait after the level starts (the tiles are still dropping in).")]
        [Min(0f)] public float placeDelay = 0.5f;

        [Tooltip("Seconds the hand takes to bring the cane to the table.")]
        [Min(0.05f)] public float placeDuration = 1.15f;

        [Tooltip("How high the cane is lifted on the way.")]
        public float placeArc = 4f;

        [Tooltip("How high the other hand is lifted on its way: it has to come in over the edge of the table.")]
        public float restArc = 3.2f;

        [Tooltip("Seconds he keeps his hand on it before letting go.")]
        [Min(0f)] public float placeHold = 0.2f;

        [Tooltip("Seconds the hand takes to go back to the edge of the table.")]
        [Min(0.05f)] public float returnDuration = 0.7f;

        [Header("Audio (optional)")]
        [Tooltip("When the cane touches the table.")]
        public SoundSO placeSound;

        /// <summary>True once the cane lies on the table.</summary>
        public bool CaneOnTable { get; private set; }

        private HandPose _cane, _other;
        private bool _posed;

        private void OnEnable()
        {
            if (!_posed) HoldCane();
        }

        private void LateUpdate() => Apply();

        protected override void OnBossBegin()
        {
            HoldCane();
            StartCoroutine(LayCaneDown());
            BeginStrikes();
        }

        protected override void OnBossEnd()
        {
            StopAllCoroutines();
            ResetBlows();
            EndStrikes();
        }

        // ---- Moves -------------------------------------------------------------

        private void HoldCane()
        {
            _posed = true;
            CaneOnTable = false;
            ResetBlows();
            _cane = Hold();
            _other = Waist();
        }

        private IEnumerator LayCaneDown()
        {
            for (float t = 0f; t < placeDelay; t += Time.deltaTime) yield return null;

            HandPose hold = Hold(), waist = Waist(), rest = Rest(otherArm);
            for (float t = 0f; t < placeDuration; t += Time.deltaTime)
            {
                float k = t / placeDuration;
                float e = Mathf.SmoothStep(0f, 1f, k);
                _cane = HandPose.Lerp(hold, strikeWithCane ? Ready() : Placing(), e);
                _cane.wrist.y += Mathf.Sin(e * Mathf.PI) * placeArc;
                // the other hand follows a moment later
                float o = Mathf.SmoothStep(0f, 1f, (k - 0.3f) / 0.7f);
                _other = HandPose.Lerp(waist, rest, o);
                _other.wrist.y += Mathf.Sin(o * Mathf.PI) * restArc;
                yield return null;
            }
            _cane = Placing();
            _other = rest;
            Sfx.Play(placeSound);
            if (strikeWithCane)
            {
                _cane = Ready();                    // it lies there, but he doesn't let go of it
                _caneReady = true;
                yield break;
            }
            CaneOnTable = true;                     // from here the cane stays where it is

            for (float t = 0f; t < placeHold; t += Time.deltaTime) yield return null;

            HandPose from = _cane, to = Rest(caneArm);
            for (float t = 0f; t < returnDuration; t += Time.deltaTime)
            {
                float k = t / returnDuration;
                float e = Mathf.SmoothStep(0f, 1f, k);
                _cane = HandPose.Lerp(from, to, e);
                _cane.wrist.y += Mathf.Sin(e * Mathf.PI) * 1.6f;                       // lifts off the cane
                _cane.curl = Mathf.Lerp(from.curl, to.curl, Mathf.Clamp01(k * 3f));    // opens first
                yield return null;
            }
            _cane = to;
        }

        // ---- Poses (all returned in the boss's space) --------------------------

        /// <summary>Holding the cane upright: palm towards the body, thumb up.</summary>
        private HandPose Hold() => new HandPose
        {
            wrist = holdWrist,
            rotation = Quaternion.LookRotation(new Vector3(-0.25f * caneArm.side, 0f, 1f), new Vector3(caneArm.side, 0f, 0.25f)),
            curl = gripCurl,
        };

        /// <summary>The other hand flat in front of the waist, back of the hand to the player.</summary>
        private HandPose Waist() => new HandPose
        {
            wrist = waistWrist,
            rotation = Quaternion.LookRotation(new Vector3(-otherArm.side, -0.08f, 0.1f), new Vector3(0f, 0.12f, 1f)),
            curl = 12f,
        };

        /// <summary>The hand on the cane as it lies on the table.</summary>
        private HandPose Placing()
        {
            Quaternion world = CaneTurnOnTable();
            return ToLocal(caneOnTable - world * grip, world, 48f);
        }

        private Quaternion CaneTurnOnTable() => Quaternion.Euler(0f, caneTurn, 0f) * Quaternion.Euler(0f, 0f, -caneTilt * caneArm.side);

        /// <summary>A hand resting on the edge of the table.</summary>
        private HandPose Rest(Arm arm)
        {
            Vector3 p = restWrist;
            p.x = restMiddle + (restWrist.x - restMiddle) * (arm.side == caneArm.side ? 1f : -1f);
            return ToLocal(p, Quaternion.Euler(restTipDown, -restTurnIn * arm.side, 0f), restCurl);
        }

        private HandPose ToLocal(Vector3 position, Quaternion rotation, float curl) => new HandPose
        {
            wrist = transform.InverseTransformPoint(position),
            rotation = Quaternion.Inverse(transform.rotation) * rotation,
            curl = curl,
        };

        // ---- Rig ---------------------------------------------------------------

        private void Apply()
        {
            Solve(caneArm, _cane);
            Solve(otherArm, _other);
            if (cane == null) return;

            HandPose h = CaneOnTable ? Placing() : _cane;
            // the knob is on the thumb's side of the hand
            Vector3 along = Vector3.left * caneArm.side;
            cane.localPosition = h.wrist + h.rotation * (grip + h.deeper - along * h.slide);
            cane.localRotation = h.rotation * Quaternion.FromToRotation(Vector3.up, along);
        }

        /// <summary>Bends one arm so its sleeve ends at the wrist. Stretches it only if the wrist is out of reach.</summary>
        private void Solve(Arm arm, HandPose pose)
        {
            if (arm.upper == null || arm.fore == null || arm.hand == null) return;

            Vector3 s = arm.shoulder, w = pose.wrist;
            float d = Mathf.Max(0.01f, Vector3.Distance(s, w));
            float a = upperLength, b = foreLength;
            float reach = (a + b) * 0.995f;
            if (d > reach) { a *= d / reach; b *= d / reach; }
            d = Mathf.Max(d, Mathf.Abs(a - b) * 1.01f);

            Vector3 dir = (w - s).normalized;
            float along = (a * a - b * b + d * d) / (2f * d);
            float off = Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            Vector3 hint = new Vector3(elbowHint.x * arm.side, elbowHint.y, elbowHint.z);
            Vector3 e = s + dir * along + Vector3.ProjectOnPlane(hint, dir).normalized * off;

            Vector3 n = Vector3.Cross(e - s, w - e);
            if (n.sqrMagnitude < 1e-6f) n = Vector3.forward * arm.side;
            SetBone(arm.upper, s, e, n, arm.upperRest);
            SetBone(arm.fore, e, w, n, arm.foreRest);

            arm.hand.localPosition = w;
            arm.hand.localRotation = pose.rotation;
            Quaternion bend = Quaternion.Euler(pose.curl, 0f, 0f);
            if (arm.fingers != null) arm.fingers.localRotation = bend;
            if (arm.fingerTips != null) arm.fingerTips.localRotation = bend;
        }

        private static void SetBone(Transform bone, Vector3 from, Vector3 to, Vector3 normal, float restLength)
        {
            bone.localPosition = from;
            bone.localRotation = Quaternion.LookRotation(to - from, normal);
            bone.localScale = new Vector3(1f, 1f, Vector3.Distance(from, to) / Mathf.Max(0.01f, restLength));
        }

        // ---- Preview -----------------------------------------------------------

        [ContextMenu("Preview: holding the cane")]
        public void PreviewHold()
        {
            HoldCane();
            Apply();
        }

        /// <summary>Only right where the boss stands in its level (the table is in world space).</summary>
        [ContextMenu("Preview: cane on the table")]
        public void PreviewTable()
        {
            _posed = true;
            CaneOnTable = true;
            _cane = Rest(caneArm);
            _other = Rest(otherArm);
            Apply();
        }
    }
}
