using System;
using System.Collections.Generic;
using UnityEngine;

namespace HexFluid
{
    /// <summary>Tunables for WaterSurfaceSim. Lives on WaterSimulation, so it can be tweaked while playing.</summary>
    [Serializable]
    public class SurfaceSimSettings
    {
        [Tooltip("Simulation cells across one hex. More = finer waves, more CPU.")]
        [Range(4, 20)] public int cellsPerHex = 11;

        [Tooltip("How fast waves travel, in hexes per second.")]
        [Min(0.05f)] public float waveSpeed = 1.8f;

        [Tooltip("How quickly waves die out, per second. Lower = they keep bouncing between the walls longer.")]
        [Min(0f)] public float damping = 0.6f;

        [Header("Idle motion")]
        [Tooltip("Little random disturbances per second, per tile of water. Each one spreads out as a ring and bounces off the walls.")]
        [Min(0f)] public float dropsPerTilePerSecond = 0.6f;

        [Tooltip("Height of one disturbance, in hex sizes.")]
        [Min(0f)] public float dropHeight = 0.03f;

        [Tooltip("Radius of one disturbance, in hex sizes.")]
        [Min(0.01f)] public float dropRadius = 0.26f;

        [Tooltip("A gentle swell pushed along the current. It runs into the walls and bounces back, so the water sloshes. In hex sizes per second squared.")]
        [Min(0f)] public float sloshForce = 0.16f;

        [Tooltip("Seconds per swell.")]
        [Min(0.2f)] public float sloshPeriod = 1.8f;

        [Tooltip("Swell wavelength, in hexes.")]
        [Min(0.1f)] public float sloshWavelength = 1.1f;

        [Header("Flood front")]
        [Tooltip("Bump given to the water where the front reaches it, in hex sizes. It rolls on and splashes back off the walls.")]
        public float frontSurge = 0.035f;

        [Tooltip("Heights are kept within this, in hex sizes. Big splashes need room.")]
        [Min(0.001f)] public float maxHeight = 0.16f;
    }

    /// <summary>
    /// A real (if simple) wave simulation for the Sandcastle water: a height field over the
    /// flood, solved with the 2D wave equation. Cells outside the water (beyond the walls,
    /// short of the wall gap, or not reached by the front yet) are solid and reflect waves,
    /// so ripples run into the hex walls and come back. Energy comes from small random
    /// disturbances, a gentle swell pushed along the current (stronger with more debi), and
    /// a surge wherever the flood front arrives. The heights go to the shader as _SimMap
    /// every frame and move the water's vertices and lighting.
    ///
    /// Created by WaterBody (Sandcastle style only). Runs on the CPU: a few tens of
    /// thousands of cells at most.
    /// </summary>
    public class WaterSurfaceSim : MonoBehaviour
    {
        /// <summary>Every live simulated surface (normally one). Used to find the water under a point.</summary>
        public static readonly List<WaterSurfaceSim> All = new List<WaterSurfaceSim>();

        /// <summary>The surface with water at this world point, if any.</summary>
        public static WaterSurfaceSim At(Vector3 world)
        {
            foreach (var s in All)
                if (s != null && s.IsWaterAt(world)) return s;
            return null;
        }

        private static readonly int SimMapId = Shader.PropertyToID("_SimMap");
        private static readonly int SimRectId = Shader.PropertyToID("_SimRect");
        private static readonly int SimTexelId = Shader.PropertyToID("_SimTexel");
        private static readonly int FlowRateId = Shader.PropertyToID("_FlowRate");

        private SurfaceSimSettings _s;
        private MeshRenderer _renderer;
        private float _hexSize, _cell;
        private int _nx, _ny;
        private Vector2 _min;

        private float[] _h, _v, _openTime, _debi, _upload;
        private Vector2[] _flow;
        private bool[] _open;
        private int[] _byOpenTime;                 // every cell that ever gets water, earliest first
        private int _nextToOpen;
        private readonly List<int> _active = new List<int>();
        private int[] _border;                     // cells that never get water but touch one that does
        private Texture2D _tex;
        private float _dropBudget;

        /// <summary>
        /// openTime per cell: when the flood reaches it (on WaterSimulation's clock, in tiles);
        /// +infinity = never (solid). Cells are square, 'cell' board units, row-major from 'min'.
        /// </summary>
        public void Init(SurfaceSimSettings settings, MeshRenderer renderer, float hexSize, Vector2 min,
                         int nx, int ny, float cell, float[] openTime, Vector2[] flow, float[] debi)
        {
            _s = settings;
            _renderer = renderer;
            _hexSize = hexSize;
            _min = min;
            _nx = nx; _ny = ny; _cell = cell;
            _openTime = openTime;
            _flow = flow;
            _debi = debi;

            int n = nx * ny;
            _h = new float[n];
            _v = new float[n];
            _upload = new float[n];
            _open = new bool[n];

            var cells = new List<int>();
            var border = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (!float.IsInfinity(openTime[i])) { cells.Add(i); continue; }
                int x = i % nx, y = i / nx;
                if (Wet(x - 1, y) || Wet(x + 1, y) || Wet(x, y - 1) || Wet(x, y + 1)) border.Add(i);
            }
            cells.Sort((a, b) => openTime[a].CompareTo(openTime[b]));
            _byOpenTime = cells.ToArray();
            _border = border.ToArray();

            _tex = new Texture2D(nx, ny, TextureFormat.RFloat, false, true)
            {
                name = "WaterSurfaceSim",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            Upload();

            var mpb = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(mpb);
            mpb.SetTexture(SimMapId, _tex);
            mpb.SetVector(SimRectId, new Vector4(min.x, min.y, 1f / (nx * cell), 1f / (ny * cell)));
            mpb.SetVector(SimTexelId, new Vector4(1f / nx, 1f / ny, cell, 0f));
            renderer.SetPropertyBlock(mpb);
        }

        private bool Wet(int x, int y) =>
            x >= 0 && y >= 0 && x < _nx && y < _ny && !float.IsInfinity(_openTime[y * _nx + x]);

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        private void OnDestroy()
        {
            if (_tex != null) Destroy(_tex);
        }

        // ---- Interaction ---------------------------------------------------------------

        /// <summary>The hex size of this water (board units).</summary>
        public float HexSize => _hexSize;

        /// <summary>World height of the resting water surface.</summary>
        public float SurfaceY => transform.position.y;

        /// <summary>Is there water (already reached by the flood) at this world point?</summary>
        public bool IsWaterAt(Vector3 world)
        {
            return CellAt(world, out int i) && _open[i];
        }

        /// <summary>Simulated surface height here (world units above the resting level).</summary>
        public float HeightAt(Vector3 world)
        {
            return CellAt(world, out int i) && _open[i] ? _h[i] * transform.lossyScale.y : 0f;
        }

        /// <summary>
        /// Something hits the water here: the surface is pushed down (a crater), rebounds
        /// into a little column and sends rings out that bounce off the walls.
        /// radius and strength are in hex sizes (strength = how hard it hits).
        /// </summary>
        public void Splash(Vector3 world, float radius, float strength)
        {
            Push(world, radius, -strength * _hexSize * 6f, true);
        }

        /// <summary>
        /// Something moves through the water here (a finger, a wake): a small dent that
        /// travels with it. radius and depth in hex sizes.
        /// </summary>
        public void Stir(Vector3 world, float radius, float depth)
        {
            Push(world, radius, -depth * _hexSize, false);
        }

        /// <summary>A gaussian push on the open cells around a world point: into the velocity (impact) or the height.</summary>
        private void Push(Vector3 world, float radius, float amount, bool velocity)
        {
            if (_h == null) return;
            Vector3 local = transform.InverseTransformPoint(world);
            float cx = (local.x - _min.x) / _cell - 0.5f, cy = (local.z - _min.y) / _cell - 0.5f;
            float rCells = Mathf.Max(1f, radius * _hexSize / _cell);
            int r = Mathf.CeilToInt(rCells * 2f);
            float inv2s2 = 1f / (2f * (rCells * 0.6f) * (rCells * 0.6f));
            int x0 = Mathf.RoundToInt(cx), y0 = Mathf.RoundToInt(cy);
            for (int y = y0 - r; y <= y0 + r; y++)
            for (int x = x0 - r; x <= x0 + r; x++)
            {
                if (x < 0 || y < 0 || x >= _nx || y >= _ny) continue;
                int j = y * _nx + x;
                if (!_open[j]) continue;
                float d2 = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                float g = Mathf.Exp(-d2 * inv2s2) * amount;
                if (velocity) _v[j] += g; else _h[j] += g;
            }
        }

        private bool CellAt(Vector3 world, out int i)
        {
            i = -1;
            if (_h == null) return false;
            Vector3 local = transform.InverseTransformPoint(world);
            int x = Mathf.FloorToInt((local.x - _min.x) / _cell);
            int y = Mathf.FloorToInt((local.z - _min.y) / _cell);
            if (x < 0 || y < 0 || x >= _nx || y >= _ny) return false;
            i = y * _nx + x;
            return true;
        }

        private void Update()
        {
            if (_h == null || _s == null) return;
            float dt = Mathf.Min(Time.deltaTime, 1f / 20f);
            if (dt <= 0f) return;                                   // hit-stop: the water freezes with the game

            OpenReachedCells(Shader.GetGlobalFloat(WaterSimulation.WaterTimeId));
            if (_active.Count == 0) { Upload(); return; }

            float flowRate = _renderer != null && _renderer.sharedMaterial != null && _renderer.sharedMaterial.HasProperty(FlowRateId)
                ? _renderer.sharedMaterial.GetFloat(FlowRateId) : 0.6f;
            Force(dt, flowRate);
            Drops(dt, flowRate);
            Step(dt);
            Upload();
        }

        /// <summary>The flood front got here: these cells become water, arriving with a surge.</summary>
        private void OpenReachedCells(float clock)
        {
            float surge = _s.frontSurge * _hexSize;
            while (_nextToOpen < _byOpenTime.Length && _openTime[_byOpenTime[_nextToOpen]] <= clock)
            {
                int i = _byOpenTime[_nextToOpen++];
                _open[i] = true;
                _h[i] = _openTime[i] > 0f ? surge : 0f;              // sources start calm
                _v[i] = 0f;
                _active.Add(i);
            }
        }

        private float Strength(int i, float flowRate) => Mathf.Clamp01(flowRate * _debi[i]);

        /// <summary>A gentle swell travelling along the current: it reaches the walls and reflects.</summary>
        private void Force(float dt, float flowRate)
        {
            if (_s.sloshForce <= 0f) return;
            float k = Mathf.PI * 2f / (_s.sloshWavelength * _hexSize * 1.7320508f);   // wavelength in tile spacings
            float w = Mathf.PI * 2f / _s.sloshPeriod;
            float t = Time.time;
            float a = _s.sloshForce * _hexSize * dt;
            foreach (int i in _active)
            {
                Vector2 p = CellCenter(i);
                Vector2 d = _flow[i];
                float phase = k * (p.x * d.x + p.y * d.y) - w * t;
                _v[i] += a * Mathf.Lerp(0.45f, 1.3f, Strength(i, flowRate)) * Mathf.Sin(phase);
            }
        }

        /// <summary>Little random disturbances: each one spreads out as a ring.</summary>
        private void Drops(float dt, float flowRate)
        {
            if (_s.dropsPerTilePerSecond <= 0f || _s.dropHeight <= 0f) return;
            float cellsPerTile = 2.598f * (_hexSize / _cell) * (_hexSize / _cell);   // hex area / cell area
            _dropBudget += _s.dropsPerTilePerSecond * (_active.Count / cellsPerTile) * dt;

            int r = Mathf.Max(1, Mathf.CeilToInt(_s.dropRadius * _hexSize / _cell));
            float sigma2 = (r * 0.5f) * (r * 0.5f);
            while (_dropBudget >= 1f)
            {
                _dropBudget -= 1f;
                int c = _active[UnityEngine.Random.Range(0, _active.Count)];
                int cx = c % _nx, cy = c / _nx;
                float amp = _s.dropHeight * _hexSize * Mathf.Lerp(0.5f, 1.2f, Strength(c, flowRate))
                          * UnityEngine.Random.Range(0.5f, 1f) * (UnityEngine.Random.value < 0.5f ? -1f : 1f);
                for (int y = cy - r; y <= cy + r; y++)
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 0 || y < 0 || x >= _nx || y >= _ny) continue;
                    int j = y * _nx + x;
                    if (!_open[j]) continue;
                    float d2 = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                    _h[j] += amp * Mathf.Exp(-d2 / (2f * sigma2));
                }
            }
        }

        /// <summary>
        /// The wave equation, in sub-steps small enough to stay stable. A solid neighbour
        /// counts as the cell's own height (no slope into the wall), which reflects the wave.
        /// </summary>
        private void Step(float dt)
        {
            float c = _s.waveSpeed * _hexSize;
            int steps = Mathf.Clamp(Mathf.CeilToInt(c * dt / (0.4f * _cell)), 1, 12);
            float h = dt / steps;
            float k2 = c * c / (_cell * _cell);
            float keep = Mathf.Max(0f, 1f - _s.damping * h);
            float max = _s.maxHeight * _hexSize;

            for (int s = 0; s < steps; s++)
            {
                foreach (int i in _active)
                {
                    int x = i % _nx, y = i / _nx;
                    float hi = _h[i];
                    float sum = H(x - 1, y, hi) + H(x + 1, y, hi) + H(x, y - 1, hi) + H(x, y + 1, hi);
                    _v[i] = (_v[i] + k2 * (sum - 4f * hi) * h) * keep;
                }
                foreach (int i in _active)
                    _h[i] = Mathf.Clamp(_h[i] + _v[i] * h, -max, max);
            }

            // Keep the mean level where it is (the surges and drops would slowly raise / lower it).
            double total = 0;
            foreach (int i in _active) total += _h[i];
            float drift = (float)(total / _active.Count) * Mathf.Min(1f, dt * 2f);
            foreach (int i in _active) _h[i] -= drift;
        }

        private float H(int x, int y, float self)
        {
            if (x < 0 || y < 0 || x >= _nx || y >= _ny) return self;
            int j = y * _nx + x;
            return _open[j] ? _h[j] : self;
        }

        /// <summary>
        /// Sends the heights to the shader. Cells that aren't water copy their water
        /// neighbours, so the bilinear lookup doesn't sag towards 0 at the walls.
        /// </summary>
        private void Upload()
        {
            foreach (int i in _active) _upload[i] = _h[i];
            for (int k = _nextToOpen; k < _byOpenTime.Length; k++) _upload[_byOpenTime[k]] = Neighbours(_byOpenTime[k]);
            foreach (int i in _border) _upload[i] = Neighbours(i);
            _tex.SetPixelData(_upload, 0);
            _tex.Apply(false, false);
        }

        private float Neighbours(int i)
        {
            int x = i % _nx, y = i / _nx;
            float sum = 0f; int n = 0;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int xx = x + dx, yy = y + dy;
                if (xx < 0 || yy < 0 || xx >= _nx || yy >= _ny) continue;
                int j = yy * _nx + xx;
                if (_open[j]) { sum += _h[j]; n++; }
            }
            return n > 0 ? sum / n : 0f;
        }

        private Vector2 CellCenter(int i) =>
            _min + new Vector2((i % _nx + 0.5f) * _cell, (i / _nx + 0.5f) * _cell);
    }
}
