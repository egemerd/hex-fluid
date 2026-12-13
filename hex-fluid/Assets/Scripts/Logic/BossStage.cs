using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// Where ONE boss stands, set in the scene. Make one per boss:
    ///   - 'Boss' = the boss prefab this stage is for (e.g. Jester).
    ///   - 'Start Point' = where it appears in the boss intro (BossIntro).
    ///   - 'Arrival Point' = where it walks to and stands for the whole level. Its
    ///     rotation is the boss's rotation (turn it to face the table).
    /// Both points are child objects you drag around in the Scene view; a line with an
    /// arrow shows the boss's path. Adding the component makes the two children for you.
    ///
    /// A boss without a stage falls back to BossDirector's 'Spawn Point' or the prefab's
    /// own position, and the intro starts it 'Spawn Behind' units further back.
    /// </summary>
    public class BossStage : MonoBehaviour
    {
        [Tooltip("The boss prefab these points are for.")]
        public BossBehaviour boss;

        [Tooltip("Where the boss appears in the intro. Empty = 'Spawn Behind' units behind the arrival point (BossIntro).")]
        public Transform startPoint;

        [Tooltip("Where the boss ends up and stands during the level. Its rotation is the boss's rotation.")]
        public Transform arrivalPoint;

        [Header("Camera (boss intro)")]
        [Tooltip("What the camera looks at when it turns to the boss (e.g. its face). Moves with the boss while it comes. " +
                 "Empty = the middle of the boss's model (+ BossIntro's Aim Offset).")]
        public Transform lookPoint;

        [Tooltip("Field of view while looking at the boss (degrees). Higher = sees more of it. 0 = keep the camera's own.")]
        [Range(0f, 120f)] public float lookFieldOfView = 0f;

        [Tooltip("Gizmo colour in the Scene view.")]
        public Color gizmoColor = new Color(1f, 0.35f, 0.2f, 1f);

        /// <summary>The stage in the open scene(s) for this boss prefab, or null.</summary>
        public static BossStage For(BossBehaviour prefab)
        {
            if (prefab == null) return null;
            foreach (var s in FindObjectsByType<BossStage>(FindObjectsSortMode.None))
                if (s.isActiveAndEnabled && s.boss == prefab) return s;
            return null;
        }

        private void Reset()
        {
            startPoint = MakeChild("Start Point", new Vector3(0f, 0f, -30f));
            arrivalPoint = MakeChild("Arrival Point", Vector3.zero);
            lookPoint = MakeChild("Look Point", new Vector3(0f, 10f, 0f));
        }

        private Transform MakeChild(string childName, Vector3 localPos)
        {
            var existing = transform.Find(childName);
            if (existing != null) return existing;
            var t = new GameObject(childName).transform;
            t.SetParent(transform, false);
            t.localPosition = localPos;
#if UNITY_EDITOR
            UnityEditor.Undo.RegisterCreatedObjectUndo(t.gameObject, "Create " + childName);
#endif
            return t;
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = gizmoColor;
            if (arrivalPoint != null)
            {
                Gizmos.DrawWireSphere(arrivalPoint.position, 1.5f);
                Gizmos.DrawLine(arrivalPoint.position, arrivalPoint.position + arrivalPoint.forward * 5f);   // the way it faces
            }
            if (startPoint != null)
            {
                Gizmos.color = new Color(gizmoColor.r, gizmoColor.g, gizmoColor.b, 0.5f);
                Gizmos.DrawWireSphere(startPoint.position, 1f);
            }
            if (startPoint != null && arrivalPoint != null)
            {
                Vector3 a = startPoint.position, b = arrivalPoint.position;
                Gizmos.DrawLine(a, b);
                Vector3 dir = b - a;
                if (dir.sqrMagnitude > 1e-4f)
                {
                    Quaternion q = Quaternion.LookRotation(dir.normalized, Vector3.up);
                    Vector3 tip = Vector3.Lerp(a, b, 0.6f);
                    Gizmos.DrawLine(tip, tip + q * new Vector3(1.2f, 0f, -2f));
                    Gizmos.DrawLine(tip, tip + q * new Vector3(-1.2f, 0f, -2f));
                }
            }
            if (lookPoint != null)
            {
                Gizmos.color = new Color(0.3f, 0.8f, 1f, 1f);
                Gizmos.DrawWireCube(lookPoint.position, Vector3.one * 1.5f);
                if (arrivalPoint != null) Gizmos.DrawLine(arrivalPoint.position, lookPoint.position);
            }
#if UNITY_EDITOR
            if (lookPoint != null)
                UnityEditor.Handles.Label(lookPoint.position + Vector3.up * 2f, "camera looks here");
            if (arrivalPoint != null)
                UnityEditor.Handles.Label(arrivalPoint.position + Vector3.up * 2f, (boss != null ? boss.name : "Boss") + " arrives");
            if (startPoint != null)
                UnityEditor.Handles.Label(startPoint.position + Vector3.up * 2f, (boss != null ? boss.name : "Boss") + " appears");
#endif
        }
    }
}
