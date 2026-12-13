// SandcastleWater - layers 1, 5, 6, 7: depth colour (Beer-Lambert), refraction,
// fresnel reflection + specular, and the small sparkling glints.
#ifndef SANDCASTLE_SURFACE_INCLUDED
#define SANDCASTLE_SURFACE_INCLUDED

struct SC_Under
{
    half3 color;        // the (refracted) scene behind the water
    float depth;        // water depth there, board-ish units (view thickness x verticality)
    float contactDepth; // un-refracted water depth (shoreline mask for the refraction)
};

// Layer 6: one Scene Color sample, distorted by the normal. The distortion fades out
// in very shallow water so the shoreline doesn't smear, and is thrown away where the
// distorted sample lands on something in front of the water.
SC_Under SC_SampleUnder(float4 positionCS, float eyeDepth, float3 normalWS, float3 viewDirWS)
{
    SC_Under o;
    float vertical = max(0.25, viewDirWS.y);
    float2 suv = GetNormalizedScreenSpaceUV(positionCS);
    float sceneZ = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
    o.contactDepth = max(0.0, sceneZ - eyeDepth) * vertical;

    float shoreMask = saturate(o.contactDepth / 0.09);
    float2 ruv = suv + normalWS.xz * _Refraction * shoreMask;
    float sceneZR = LinearEyeDepth(SampleSceneDepth(ruv), _ZBufferParams);
    if (sceneZR < eyeDepth) { ruv = suv; sceneZR = sceneZ; }

    o.color = SampleSceneColor(ruv);
    o.depth = max(0.0, sceneZR - eyeDepth) * vertical;
    return o;
}

// Layer 1: clear water. Light is absorbed exponentially with depth (Beer-Lambert), so
// the shallows show the tile through a turquoise tint and the deep parts go sea blue.
half3 SC_DepthColor(SC_Under under, float film)
{
    float depth = min(under.depth, _DepthCap) * lerp(0.35, 1.0, film);
    float transmittance = saturate(exp(-depth * _Absorption));
    half3 col = lerp(_DeepColor.rgb, under.color * _ShallowColor.rgb, transmittance);
    return col * _WaterTint.rgb;
}

// Layer 5: soft sky / probe reflection at grazing angles, plus a stylised highlight.
// Uses its own light direction so it looks right even when the scene has no sun.
half3 SC_Reflection(half3 col, float3 normalWS, float3 viewDirWS, out float fresnel)
{
    float3 l = normalize(_LightDir.xyz);
    // Light slides over the waves: slopes facing the light brighten, the far sides darken.
    // Seen from above this is what makes the moving water read.
    float slope = dot(normalWS.xz, normalize(l.xz + 1e-4));
    col *= saturate(1.0 + _SlopeShade * clamp(slope * 4.0, -1.0, 1.0));

    fresnel = pow(1.0 - saturate(dot(normalWS, viewDirWS)), _FresnelPower);
    half3 env = GlossyEnvironmentReflection(reflect(-viewDirWS, normalWS), 0.1, 1.0);
    col += lerp(_SkyColor.rgb, max(env, _SkyColor.rgb * 0.5), 0.5) * (0.04 + fresnel) * _ReflectionStrength;

    Light mainLight = GetMainLight();
    float spec = pow(saturate(dot(normalWS, normalize(l + viewDirWS))), _Gloss)
               + pow(saturate(dot(normalWS, normalize(mainLight.direction + viewDirWS))), _Gloss) * Luminance(mainLight.color);
    return col + spec * _SpecStrength;
}

// Layer 7: tiny sparkles. Two drifting noise fields multiplied and thresholded, so a
// point only flashes where both line up. Brighter with more debi.
half3 SC_Glints(float2 p, float3 normalWS, float3 viewDirWS, float strength)
{
    if (_GlintIntensity <= 0.0) return 0;
    float t = _Time.y * _GlintSpeed;
    float g = SC_Noise(p * _GlintScale + t * float2(0.31, 0.73))
            * SC_Noise(p * _GlintScale * 1.73 - t * float2(0.62, -0.21) + 3.7);
    float sparkle = smoothstep(_GlintThreshold, _GlintThreshold + 0.04, g);
    float facing = saturate(dot(normalWS, normalize(normalize(_LightDir.xyz) + viewDirWS)));
    return _GlintColor.rgb * sparkle * _GlintIntensity * lerp(0.4, 1.0, strength) * (0.3 + 0.7 * facing);
}

#endif
