using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// The Watchmaker's blow: with 'Strike With Cane' on he never lets go of his cane. It
    /// lies ready in his hand, and when he smashes a tile he swings it up and brings the
    /// knob down on that tile.
    ///
    /// Only the look waits for the blow. The rules (WatchBossStrikes.cs) take the tile off
    /// the board the moment the player moves; the tile just stands there until it is hit.
    /// Quick moves queue up, and he hits one tile after the other.
    ///
    /// Off = as before: he lays the cane down and the tiles break by themselves.
    /// </summary>
    public partial class WatchBoss
    {
        [Header("Striking with the cane")]
        [Tooltip("On = he keeps the cane in his hand and hits the tiles with it. Off = he lays it on the table and the tiles break by themselves.")]
        public bool strikeWithCane = true;

        [Tooltip("Distance from his hand to the knob while he strikes. His hand slides along the cane to get there.")]
        [Min(1f)] public float strikeLength = 9f;

        [Tooltip("How high his hand is above the tile when the knob hits it.")]
        public float strikeHandHeight = 2.4f;

        [Tooltip("His fist around the cane: where the cane sits in it, and how far each finger joint is bent.")]
        public Vector3 fistGrip = new Vector3(0f, -0.72f, 2.6f);
        [Range(0f, 110f)] public float fistCurl = 96f;

        [Tooltip("The knob: how far along the cane its middle is from the usual grip (X), and its radius (Y).")]
        public Vector2 knob = new Vector2(6f, 0.6f);

        [Tooltip("Before the blow: how steeply the cane points up (degrees).")]
        [Range(0f, 90f)] public float raiseAngle = 13f;

        [Tooltip("Before the blow: how far his hand goes back (X) and up (Y).")]
        public Vector2 raiseHand = new Vector2(0.3f, 0.6f);

        [Tooltip("Seconds to raise the cane, to bring it down, to stay on the broken tile, and to go back.")]
        [Min(0.01f)] public float raiseDuration = 0.42f;
        [Min(0.01f)] public float swingDuration = 0.13f;
        [Min(0f)] public float hitHold = 0.18f;
        [Min(0.01f)] public float settleDuration = 0.6f;

        [Tooltip("While he waits: where he holds the cane, this far from its usual grip (minus = away from the knob, clear of the pickaxes).")]
        public float readySlide = -2.8f;

        [Tooltip("While he waits (world heights): the cane in his fist (X), high enough for his fingers to stay above the table, and the middle of the knob, which lies on the table (Y).")]
        public Vector2 readyHeight = new Vector2(1.7f, 1.25f);

        private struct Blow
        {
            public Vector3 at;        // world, the top of the tile
            public Action hit;
        }

        private readonly Queue<Blow> _blows = new Queue<Blow>();
        private Coroutine _striking;
        private int _blowsLeft;       // asked for, but the knob hasn't landed yet
        private bool _caneReady;      // the cane is on the table side, in his hand

        private void ResetBlows()
        {
            if (_striking != null) StopCoroutine(_striking);
            _striking = null;
            _blows.Clear();
            _blowsLeft = 0;
            _caneReady = false;
        }

        /// <summary>He hits the spot with his cane; 'hit' is called as the knob lands (right now if he doesn't use the cane).</summary>
        private void StrikeAt(Vector3 at, Action hit)
        {
            if (!strikeWithCane || cane == null) { hit(); return; }
            _blows.Enqueue(new Blow { at = at, hit = hit });
            _blowsLeft++;
            if (_striking == null) _striking = StartCoroutine(Strike());
        }

        private IEnumerator Strike()
        {
            while (!_caneReady) yield return null;      // still bringing the cane to the table

            while (_blows.Count > 0)
            {
                Blow blow = _blows.Dequeue();
                SwingPoses(blow.at, out HandPose raised, out HandPose down);

                HandPose from = _cane;
                for (float t = 0f; t < raiseDuration; t += Time.deltaTime)
                {
                    _cane = HandPose.Lerp(from, raised, Mathf.SmoothStep(0f, 1f, t / raiseDuration));
                    yield return null;
                }
                for (float t = 0f; t < swingDuration; t += Time.deltaTime)
                {
                    float k = t / swingDuration;
                    _cane = HandPose.Lerp(raised, down, k * k);          // faster and faster
                    yield return null;
                }
                _cane = down;
                _blowsLeft--;
                blow.hit();

                for (float t = 0f; t < hitHold; t += Time.deltaTime) yield return null;

                HandPose ready = Ready();
                for (float t = 0f; t < settleDuration && _blows.Count == 0; t += Time.deltaTime)
                {
                    float e = Mathf.SmoothStep(0f, 1f, t / settleDuration);
                    _cane = HandPose.Lerp(down, ready, e);
                    _cane.wrist.y += Mathf.Sin(e * Mathf.PI) * 1.2f;     // lifts it over the tiles
                    yield return null;
                }
                if (_blows.Count == 0) _cane = ready;
            }
            _striking = null;
        }

        /// <summary>Between blows: his fist rests on the table around the cane, and the knob lies on the table.</summary>
        private HandPose Ready()
        {
            Vector3 side = Quaternion.Euler(0f, caneTurn, 0f) * (Vector3.left * caneArm.side);
            Vector3 hand = caneOnTable + side * readySlide;
            hand.y = readyHeight.x;
            Vector3 along = side * (knob.x - readySlide);
            along.y = readyHeight.y - readyHeight.x;
            return Gripping(hand, along.normalized, Vector3.up, readySlide);
        }

        /// <summary>The cane raised over a tile, and with its knob on it. He swings straight from his shoulder.</summary>
        private void SwingPoses(Vector3 at, out HandPose raised, out HandPose down)
        {
            Vector3 hit = at + Vector3.up * knob.y;
            Vector3 ahead = hit - transform.TransformPoint(caneArm.shoulder);
            ahead.y = 0f;
            ahead.Normalize();

            float drop = Mathf.Min(strikeHandHeight, strikeLength * 0.9f);
            Vector3 hand = hit - ahead * Mathf.Sqrt(strikeLength * strikeLength - drop * drop) + Vector3.up * drop;
            Vector3 outwards = transform.right * caneArm.side;
            float slide = knob.x - strikeLength;
            down = Gripping(hand, (hit - hand) / strikeLength, outwards, slide);

            float a = raiseAngle * Mathf.Deg2Rad;
            raised = Gripping(hand - ahead * raiseHand.x + Vector3.up * raiseHand.y, ahead * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a), outwards, slide);
        }

        /// <summary>His fist around the cane at a point, with the knob in the direction 'along' and the back of the hand towards 'back' (all world).</summary>
        private HandPose Gripping(Vector3 hand, Vector3 along, Vector3 back, float slide)
        {
            back = Vector3.ProjectOnPlane(back, along).normalized;
            Quaternion rotation = Quaternion.LookRotation(Vector3.Cross(-along * caneArm.side, back), back);
            HandPose p = ToLocal(hand - rotation * fistGrip, rotation, fistCurl);
            p.slide = slide;
            p.deeper = fistGrip - grip;
            return p;
        }
    }
}
