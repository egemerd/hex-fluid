using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// For resource tiles that stay on the board when harvested (see
    /// ResourceRules.KeepsTileWhenHarvested, e.g. Metal): only the pieces listed here
    /// are broken off, the hex under them stays. HarvestFeedback calls Remove() once
    /// the tile's harvest shake is over.
    ///
    /// Setup: put it on the tile prefab's root and drag the pieces into 'parts'
    /// (e.g. Grid_Metal's two Mountain children). Left empty, every child whose name
    /// contains 'nameContains' is taken. A tile without this component gets one added
    /// at harvest time, using that name rule.
    /// </summary>
    public class HarvestedParts : MonoBehaviour
    {
        [Tooltip("Pieces that disappear when this tile is harvested. The tile itself stays.")]
        public List<GameObject> parts = new List<GameObject>();

        [Tooltip("Used when 'parts' is empty: every child whose name contains this is broken off.")]
        public string nameContains = "Mountain";

        [Tooltip("Seconds the pieces take to shrink away. 0 = gone at once.")]
        [Min(0f)] public float shrinkDuration = 0.25f;

        /// <summary>True once the pieces have been broken off.</summary>
        public bool Removed { get; private set; }

        /// <summary>Breaks the pieces off (shrinks them away, then destroys them). Safe to call twice.</summary>
        public void Remove()
        {
            if (Removed) return;
            Removed = true;

            var targets = new List<GameObject>();
            foreach (var p in parts) if (p != null) targets.Add(p);
            if (targets.Count == 0 && !string.IsNullOrEmpty(nameContains))
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                    if (t != transform && t.name.Contains(nameContains)) targets.Add(t.gameObject);

            if (shrinkDuration <= 0f || !isActiveAndEnabled)
            {
                foreach (var go in targets) Destroy(go);
                return;
            }
            StartCoroutine(ShrinkAway(targets));
        }

        private IEnumerator ShrinkAway(List<GameObject> targets)
        {
            var start = new Vector3[targets.Count];
            for (int i = 0; i < targets.Count; i++) start[i] = targets[i] != null ? targets[i].transform.localScale : Vector3.zero;

            // Unscaled, so the harvest hit-stop doesn't hold it.
            for (float t = 0f; t < shrinkDuration; t += Time.unscaledDeltaTime)
            {
                float k = 1f - t / shrinkDuration;
                k *= k;                                          // quick at first, eases out
                for (int i = 0; i < targets.Count; i++)
                    if (targets[i] != null) targets[i].transform.localScale = start[i] * k;
                yield return null;
            }
            foreach (var go in targets) if (go != null) Destroy(go);
        }
    }
}
