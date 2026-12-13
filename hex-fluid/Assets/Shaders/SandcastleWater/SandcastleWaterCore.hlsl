// SandcastleWater - shared helpers: noise, the flood map (reveal), and the hex SDF with
// the per-edge wall mask. Everything works in BOARD space (the WaterBody's object space),
// so the pattern is continuous across tiles and scales with the board.
#ifndef SANDCASTLE_WATER_CORE_INCLUDED
#define SANDCASTLE_WATER_CORE_INCLUDED

// ---- Noise ---------------------------------------------------------------------------
float SC_Hash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float SC_Noise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = SC_Hash(i);
    float b = SC_Hash(i + float2(1, 0));
    float c = SC_Hash(i + float2(0, 1));
    float d = SC_Hash(i + float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float SC_Fbm(float2 p)
{
    return SC_Noise(p) * 0.55 + SC_Noise(p * 2.07 + 5.2) * 0.30 + SC_Noise(p * 4.31 + 1.7) * 0.15;
}

// Two-phase flowmap: two copies of the pattern slide along 'flow' and take turns, each
// fading out before it would stretch too far. 'speed' in board units per second.
float SC_FlowNoise(float2 p, float2 flow, float scale, float speed)
{
    float cycle = _Time.y / max(_FlowCycle, 0.05);
    float p0 = frac(cycle);
    float p1 = frac(cycle + 0.5);
    float w0 = 1.0 - abs(1.0 - 2.0 * p0);
    float travel = speed * _FlowCycle;
    float a = SC_Fbm((p - flow * (p0 * travel)) * scale);
    float b = SC_Fbm((p - flow * (p1 * travel)) * scale + float2(0.37, 0.71));
    return lerp(b, a, w0);
}

// ---- Flood map (where / when the water is) ---------------------------------------------
float4 SC_Flood(float2 xzOS)
{
    return SAMPLE_TEXTURE2D_LOD(_FloodMap, sampler_FloodMap, (xzOS - _FloodRect.xy) * _FloodRect.zw, 0);
}

// The current at this point (board space), bent towards _FlowDirection by _FlowDirectionBias.
float2 SC_Current(float4 m)
{
    float2 baked = m.zw;
    float2 extra = TransformWorldToObjectDir(float3(_FlowDirection.x, 0, _FlowDirection.y), false).xz;
    float2 d = baked + extra * _FlowDirectionBias;
    float len = length(d);
    return len > 1e-3 ? d / len : float2(0, -1);
}

float SC_Wobble(float2 p)
{
    return (SC_Noise(p * 1.7) - 0.5) * _FrontWobble + (SC_Noise(p * 5.3 + 3.1) - 0.5) * _FrontWobble * 0.4;
}

// Tiles since the water got here (negative = not yet).
float SC_Age(float4 m, float2 p)
{
    return _HexWaterTime - (m.r + SC_Wobble(p));
}

// ---- Hex SDF + per-edge mask -------------------------------------------------------------
// Flat-top layout, same as HexCoord.cs. Direction d: neighbour offset HEX_DIR[d], outward
// edge normal HEX_NRM[d] (board XZ).
static const float SC_SQRT3 = 1.7320508;
static const int2 SC_HEX_DIR[6] = { int2(1, 0), int2(1, -1), int2(0, -1), int2(-1, 0), int2(-1, 1), int2(0, 1) };
static const float2 SC_HEX_NRM[6] = { float2(0.8660254, 0.5), float2(0.8660254, -0.5), float2(0, -1),
                                       float2(-0.8660254, -0.5), float2(-0.8660254, 0.5), float2(0, 1) };

int2 SC_HexAt(float2 p)
{
    float q = (2.0 / 3.0 * p.x) / _HexSize;
    float r = (-1.0 / 3.0 * p.x + SC_SQRT3 / 3.0 * p.y) / _HexSize;
    float s = -q - r;
    float rq = round(q), rr = round(r), rs = round(s);
    float dq = abs(rq - q), dr = abs(rr - r), ds = abs(rs - s);
    if (dq > dr && dq > ds) rq = -rr - rs;
    else if (dr > ds) rr = -rq - rs;
    return int2((int)rq, (int)rr);
}

float2 SC_HexCenter(int2 c)
{
    return float2(_HexSize * 1.5 * c.x, _HexSize * (SC_SQRT3 * 0.5 * c.x + SC_SQRT3 * c.y));
}

float4 SC_HexData(int2 c)
{
    int2 t = c - (int2)_HexRect.xy;
    if (t.x < 0 || t.y < 0 || t.x >= (int)_HexRect.z || t.y >= (int)_HexRect.w) return float4(63, 0, 1e4, 0);
    return LOAD_TEXTURE2D_LOD(_HexData, t, 0);
}

struct SC_HexInfo
{
    float wallDist;      // distance to the nearest edge that is a wall right now (board units)
    float permWallDist;  // distance to the nearest edge that is a wall for good (-1 = not water at all)
    float debi;          // flow rate here, blended with the open neighbour so it has no step
    float apothem;       // centre-to-edge distance of a hex
};

// Hex SDF against only the edges that are walls: closed for good (_EdgeMask bit), or
// leading to a tile the water hasn't reached yet (opens as the front passes through it).
// Edges to water on the other side don't count, so the water reads as continuous there.
SC_HexInfo SC_EvalHex(float2 p)
{
    SC_HexInfo o;
    o.apothem = _HexSize * 0.8660254;

    int2 c = SC_HexAt(p);
    float4 own = SC_HexData(c);
    if (own.a < 0.5)                       // over a dry tile: no water here
    {
        o.wallDist = 0.0;
        o.permWallDist = -1.0;
        o.debi = 0.0;
        return o;
    }

    float2 local = p - SC_HexCenter(c);
    uint mask = (uint)round(own.r);
    float wall = 1e3;
    float perm = 1e3;
    float nearestOpen = 1e3;
    float debiOpen = own.g;

    [unroll]
    for (int d = 0; d < 6; d++)
    {
        float dist = o.apothem - dot(local, SC_HEX_NRM[d]);
        float closed;
        float nbDebi = own.g;
        if ((mask >> d) & 1u) { closed = 1.0; perm = min(perm, dist); }
        else
        {
            float4 nb = SC_HexData(c + SC_HEX_DIR[d]);
            nbDebi = nb.g;
            // Water crosses the shared edge about half a tile before the neighbour's centre.
            closed = 1.0 - smoothstep(nb.b - 0.95, nb.b - 0.45, _HexWaterTime);
        }
        wall = min(wall, dist + (1.0 - closed) * o.apothem * 3.0);   // an open edge is pushed far away
        if (closed < 0.5 && dist < nearestOpen) { nearestOpen = dist; debiOpen = nbDebi; }
    }

    o.wallDist = max(0.0, wall);
    o.permWallDist = perm;
    float k =saturate(1.0 - nearestOpen / (o.apothem * 0.7));
    o.debi = lerp(own.g, 0.5 * (own.g + debiOpen), k);
    return o;
}

// How lively the water is here: _FlowRate x the tile's debi, 0..1.
float SC_Strength(float debi)
{
    return saturate(_FlowRate * debi);
}

// ---- Surface simulation (WaterSurfaceSim) -------------------------------------------------
float2 SC_SimUV(float2 p)
{
    return (p - _SimRect.xy) * _SimRect.zw;
}

// Simulated surface height here (board units).
float SC_SimHeight(float2 p)
{
    return SAMPLE_TEXTURE2D_LOD(_SimMap, sampler_SimMap, SC_SimUV(p), 0).r * _SimHeightScale;
}

// Board-space normal of the simulated surface (central differences over one cell).
float3 SC_SimNormal(float2 p)
{
    float2 uv = SC_SimUV(p);
    float2 t = _SimTexel.xy;
    float hl = SAMPLE_TEXTURE2D_LOD(_SimMap, sampler_SimMap, uv - float2(t.x, 0), 0).r;
    float hr = SAMPLE_TEXTURE2D_LOD(_SimMap, sampler_SimMap, uv + float2(t.x, 0), 0).r;
    float hd = SAMPLE_TEXTURE2D_LOD(_SimMap, sampler_SimMap, uv - float2(0, t.y), 0).r;
    float hu = SAMPLE_TEXTURE2D_LOD(_SimMap, sampler_SimMap, uv + float2(0, t.y), 0).r;
    float k = _SimHeightScale * _SimNormalStrength / max(2.0 * _SimTexel.z, 1e-4);
    return normalize(float3((hl - hr) * k, 1.0, (hd - hu) * k));
}

#endif
