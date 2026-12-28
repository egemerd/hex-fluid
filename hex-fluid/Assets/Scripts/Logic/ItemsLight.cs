using UnityEngine;

namespace HexFluid
{
    /// <summary>
    /// The dim lamp over the items (CraftPaper) on the table. It fades in when there is an
    /// item to see and out when there is none (main menu, levels before the first unlock),
    /// and it breathes a little, like the candles.
    ///
    /// Put it on a Light; that light's own intensity is its full brightness.
    /// </summary>
    [RequireComponent(typeof(Light))]
    public class ItemsLight : MonoBehaviour
    {
        [Tooltip("Seconds to fade in / out.")]
        [Min(0.01f)] public float fadeDuration = 0.8f;

        [Tooltip("How much the light wavers (0 = perfectly steady).")]
        [Range(0f, 0.5f)] public float flicker = 0.08f;

        [Tooltip("How fast it wavers.")]
        [Min(0f)] public float flickerSpeed = 1.6f;

        private Light _light;
        private CraftPaper[] _papers;
        private float _full;     // the intensity set in the inspector
        private float _shown;    // 0..1

        private void Awake()
        {
            _light = GetComponent<Light>();
            _full = _light.intensity;
            _papers = FindObjectsByType<CraftPaper>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            _light.intensity = 0f;
        }

        private void Update()
        {
            _shown = Mathf.MoveTowards(_shown, AnyItem() ? 1f : 0f, Time.deltaTime / fadeDuration);
            float waver = 1f + (Mathf.PerlinNoise(Time.time * flickerSpeed, 0.37f) - 0.5f) * 2f * flicker;
            _light.intensity = _full * Mathf.SmoothStep(0f, 1f, _shown) * waver;
        }

        private bool AnyItem()
        {
            foreach (var p in _papers)
                if (p != null && p.isActiveAndEnabled && p.OnTable) return true;
            return false;
        }
    }
}
