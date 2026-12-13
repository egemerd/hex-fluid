// SandcastleWater - layer 2 (gentle Gerstner waves) and layer 3 (detail ripples).
#ifndef SANDCASTLE_WAVES_INCLUDED
#define SANDCASTLE_WAVES_INCLUDED

// One Gerstner wave. Adds its offset to 'offset' and its slope to the surface tangents.
//   dirWeights: xy = direction, z = amplitude weight, w = wavelength weight
void SC_Gerstner(float2 p, float4 dirWeights, float amp, float speedMul,
                 inout float3 offset, inout float3 tangent, inout float3 binormal)
{
    float2 d = normalize(dirWeights.xy + 1e-5);
    float a = amp * dirWeights.z;
    float wavelength = max(0.05, _WaveLength * dirWeights.w);
    float k = 6.2831853 / wavelength;
    // Horizontal pinch: steepness, kept under the point where the wave would loop over.
    float h = min(_WaveSteepness * a, 0.3 / k);
    float f = k * (dot(d, p) - _WaveSpeed * speedMul * _Time.y);
    float s, c;
    sincos(f, s, c);

    offset   += float3(h * d.x * c, a * s, h * d.y * c);
    tangent  += float3(-h * d.x * d.x * k * s, a * k * d.x * c, -h * d.x * d.y * k * s);
    binormal += float3(-h * d.x * d.y * k * s, a * k * d.y * c, -h * d.y * d.y * k * s);
}

// The three waves summed. amp already includes the debi scale and the wall damping.
float3 SC_Waves(float2 p, float amp, float speedMul, out float3 normalOS)
{
    float3 offset = 0;
    float3 tangent = float3(1, 0, 0);
    float3 binormal = float3(0, 0, 1);
    SC_Gerstner(p, _WaveA, amp, speedMul, offset, tangent, binormal);
    SC_Gerstner(p, _WaveB, amp, speedMul, offset, tangent, binormal);
    SC_Gerstner(p, _WaveC, amp, speedMul, offset, tangent, binormal);
    normalOS = normalize(cross(binormal, tangent));
    return offset;
}

// Wave amplitude for this spot: livelier with more debi, quieter right at a wall
// ("it hits the wall and dies down"), full where the water carries on into the next tile.
float SC_WaveAmp(float strength, float wallDist)
{
    float wallDamp = lerp(1.0 - _WallWaveDamp, 1.0, smoothstep(0.0, _HexSize * 0.35 + 1e-3, wallDist));
    return _WaveAmplitude * lerp(0.35, 1.6, strength) * wallDamp;
}

float SC_WaveSpeedMul(float strength)
{
    return lerp(0.7, 1.35, strength);
}

// Detail ripples: two flow-advected noise layers (different scale, speed and heading),
// turned into a normal by finite differences. Returns a board-space normal offset.
float SC_DetailHeight(float2 p, float2 flow, float strength)
{
    float speed = _DetailSpeed * lerp(0.6, 1.6, strength);
    float2 flow2 = float2(flow.x * 0.819 - flow.y * 0.574, flow.x * 0.574 + flow.y * 0.819);   // turned 35 degrees
    return SC_FlowNoise(p, flow, _DetailScale, speed) * 0.6
         + SC_FlowNoise(p + 7.3, flow2, _DetailScale * 2.3, speed * 0.6) * 0.4;
}

float3 SC_DetailNormal(float2 p, float2 flow, float strength)
{
    const float e = 0.03;
    float h0 = SC_DetailHeight(p, flow, strength);
    float hx = SC_DetailHeight(p + float2(e, 0), flow, strength);
    float hz = SC_DetailHeight(p + float2(0, e), flow, strength);
    float k = 0.06 * _NormalStrength * lerp(0.7, 1.5, strength);
    return float3((h0 - hx) / e * k, 0, (h0 - hz) / e * k);
}

#endif
