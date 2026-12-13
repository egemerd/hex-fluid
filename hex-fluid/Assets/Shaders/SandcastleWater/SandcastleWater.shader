// Sandcastle-style stylised water for the flood (URP). A second look next to
// FlowingWater.shader: same data (WaterBody's flood map + the shared clock), so it plays
// the same flood; pick it with WaterSimulation > Water Look > Style = Sandcastle.
//
// The water sits INSIDE the hex walls (a small gap at every wall, none where it carries
// on into the next tile) and moves with a real wave simulation (WaterSurfaceSim, C#):
// little disturbances and a gentle swell run across the water, hit the walls and come
// back. The simulated height drives the vertices and the lighting.
//
// Layers (each in its own include, see README.md):
//   1 depth colour (Beer-Lambert)          SandcastleSurface.hlsl
//   2 simulated waves + soft Gerstner      SandcastleWaterCore.hlsl / SandcastleWaves.hlsl
//   3 detail ripples (2 flow layers)       SandcastleWaves.hlsl
//   5 fresnel reflection + highlight       SandcastleSurface.hlsl
//   6 refraction (one Scene Color sample)  SandcastleSurface.hlsl
//   7 glints                               SandcastleSurface.hlsl
//   hex SDF + per-edge wall mask, debi     SandcastleWaterCore.hlsl
//
// Needs URP "Depth Texture" and "Opaque Texture" on (both are on in PC_RPAsset).
Shader "HexFluid/SandcastleWater"
{
    Properties
    {
        [Header(1  Depth Colour)]
        _ShallowColor ("Shallow Color", Color) = (0.55, 0.96, 0.92, 1)
        _DeepColor ("Deep Color", Color) = (0.05, 0.36, 0.58, 1)
        _WaterTint ("Water Tint (multiplies)", Color) = (1, 1, 1, 1)
        _Absorption ("Absorption (per unit of depth)", Float) = 7
        _DepthCap ("Depth Cap (hides seams in the floor)", Float) = 0.14

        [Header(Basin  water inside the hex walls)]
        _WallInset ("Gap To Walls (hex sizes)", Range(0, 0.25)) = 0.07
        _EdgeSoftness ("Edge Softness (hex sizes)", Range(0.001, 0.1)) = 0.012
        _EdgeDarken ("Darken Against Walls", Range(0, 1)) = 0.2

        [Header(2  Simulated Waves  WaterSurfaceSim)]
        _SimHeightScale ("Sim Height Scale", Range(0, 4)) = 1
        _SimNormalStrength ("Sim Normal Strength", Range(0, 4)) = 1.6
        _SimCrestShade ("Crest / Trough Shading", Range(0, 1)) = 0.35
        _SlopeShade ("Slope Shading", Range(0, 1)) = 0.45
        _CrestColor ("Crest Glow Color", Color) = (0.6, 0.92, 1, 1)
        _CrestGlow ("Crest Glow", Range(0, 1)) = 0.35

        [Header(2  Soft Swell  Gerstner)]
        _WaveAmplitude ("Wave Amplitude", Float) = 0.006
        _WaveLength ("Wave Length", Float) = 1.6
        _WaveSpeed ("Wave Speed", Float) = 0.35
        _WaveSteepness ("Wave Steepness", Range(0, 1)) = 0.4
        _WaveA ("Wave A (dir xy, amp z, length w)", Vector) = (1, 0.35, 1, 1)
        _WaveB ("Wave B (dir xy, amp z, length w)", Vector) = (-0.45, 1, 0.65, 0.62)
        _WaveC ("Wave C (dir xy, amp z, length w)", Vector) = (0.6, -0.8, 0.4, 0.37)
        _WallWaveDamp ("Swell Damping At Walls", Range(0, 1)) = 0.75

        [Header(3  Detail Ripples)]
        _NormalStrength ("Ripple Normal Strength", Range(0, 3)) = 0.6
        _DetailScale ("Ripple Scale", Float) = 4.5
        _DetailSpeed ("Ripple Speed", Float) = 0.35
        _FlowCycle ("Flow Cycle (seconds)", Float) = 2

        [Header(Flow  Debi)]
        _FlowRate ("Flow Rate (x tile debi, 0..1)", Range(0, 1)) = 0.6
        _FlowDirection ("Flow Direction (world xz)", Vector) = (0, -1, 0, 0)
        _FlowDirectionBias ("Flow Direction Bias (0 = follow the flood)", Range(0, 2)) = 0

        [Header(5  Reflection and Light)]
        _SkyColor ("Sky Reflection Color", Color) = (0.75, 0.9, 1, 1)
        _ReflectionStrength ("Reflection Strength", Range(0, 1)) = 0.35
        _FresnelPower ("Fresnel Power", Range(0.5, 8)) = 4
        _Gloss ("Gloss", Range(8, 1024)) = 120
        _SpecStrength ("Specular Strength", Range(0, 3)) = 1
        _LightDir ("Stylised Light Direction", Vector) = (0.35, 0.85, 0.4, 0)

        [Header(6  Refraction)]
        _Refraction ("Refraction Strength", Range(0, 0.1)) = 0.04

        [Header(7  Glints)]
        _GlintColor ("Glint Color", Color) = (1, 1, 1, 1)
        _GlintIntensity ("Glint Intensity", Range(0, 3)) = 0.5
        _GlintScale ("Glint Scale", Float) = 26
        _GlintThreshold ("Glint Threshold (higher = fewer)", Range(0.5, 1)) = 0.82
        _GlintSpeed ("Glint Speed", Float) = 0.6

        [Header(Flood Reveal)]
        _FrontSoftness ("Front Softness (tiles)", Range(0.01, 0.5)) = 0.05
        _FrontWobble ("Front Wobble (tiles)", Range(0, 1)) = 0.4
        _FilmFade ("Thin Film Fade (tiles)", Range(0.05, 2)) = 0.7
        _SurgeHeight ("Front Surge Height", Float) = 0.02
        _FillDrop ("Fill Drop (fresh water sits lower)", Float) = 0.08

        // Set by WaterBody / WaterSurfaceSim (MaterialPropertyBlock)
        [HideInInspector] _FloodMap ("Flood Map", 2D) = "black" {}
        [HideInInspector] _HexData ("Hex Data", 2D) = "black" {}
        [HideInInspector] _SimMap ("Sim Map", 2D) = "black" {}
        [HideInInspector] _FloodRect ("Flood Rect", Vector) = (0, 0, 1, 1)
        [HideInInspector] _HexRect ("Hex Rect", Vector) = (0, 0, 1, 1)
        [HideInInspector] _HexSize ("Hex Size", Float) = 1
        [HideInInspector] _SimRect ("Sim Rect", Vector) = (0, 0, 1, 1)
        [HideInInspector] _SimTexel ("Sim Texel", Vector) = (1, 1, 1, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent-10"   // before other transparents: splashes / effects draw on top of the water
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            #include "SandcastleWaterInput.hlsl"
            #include "SandcastleWaterCore.hlsl"
            #include "SandcastleWaves.hlsl"
            #include "SandcastleSurface.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 xzOS : TEXCOORD1;     // undisplaced board position: every lookup uses this
                float eyeDepth : TEXCOORD2;
                float fogFactor : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 pos = v.positionOS.xyz;
                float2 p = pos.xz;
                float4 m = SC_Flood(p);
                float age = SC_Age(m, p);

                // Layer 2: the simulated surface (bounces off the walls) + a soft Gerstner swell.
                SC_HexInfo hex = SC_EvalHex(p);
                float strength = SC_Strength(hex.debi);
                float3 n;
                pos += SC_Waves(p, SC_WaveAmp(strength, hex.wallDist), SC_WaveSpeedMul(strength), n);
                pos.y += SC_SimHeight(p);

                // Flood front: a small surge rides it, fresh water fills up from a bit lower.
                pos.y += _SurgeHeight * exp(-max(age, 0.0) / 0.3) * smoothstep(0.0, 0.1, age);
                pos.y -= _FillDrop * (1.0 - saturate(age / _FilmFade));

                VertexPositionInputs vp = GetVertexPositionInputs(pos);
                o.positionCS = vp.positionCS;
                o.positionWS = vp.positionWS;
                o.xzOS = p;
                o.eyeDepth = -vp.positionVS.z;
                o.fogFactor = ComputeFogFactor(vp.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float2 p = i.xzOS;
                float4 m = SC_Flood(p);
                SC_HexInfo hex = SC_EvalHex(p);

                // ---- Where the water is: inside the wet hexes, a small gap short of every
                // wall (none where it carries on into the next tile), and behind the front.
                float inset = _WallInset * _HexSize;
                float inside = smoothstep(inset, inset + _EdgeSoftness * _HexSize, hex.permWallDist);
                float age = SC_Age(m, p);
                float covered = smoothstep(0.0, _FrontSoftness, age) * inside;
                clip(covered - 0.002);
                float film = saturate(age / _FilmFade);

                float strength = SC_Strength(hex.debi);
                float2 flow = SC_Current(m);

                // ---- Layers 2 + 3: simulated waves, soft swell, flowing detail ripples.
                float3 waveN;
                SC_Waves(p, SC_WaveAmp(strength, hex.wallDist), SC_WaveSpeedMul(strength), waveN);
                float3 simN = SC_SimNormal(p);
                float3 normalOS = normalize(float3(waveN.xz + simN.xz, 1.0).xzy + SC_DetailNormal(p, flow, strength));
                float3 normalWS = TransformObjectToWorldNormal(normalOS);
                float3 viewDirWS = normalize(GetWorldSpaceViewDir(i.positionWS));

                // ---- Layers 6 + 1: what's under the water, tinted by depth.
                SC_Under under = SC_SampleUnder(i.positionCS, i.eyeDepth, normalWS, viewDirWS);
                half3 col = SC_DepthColor(under, film);

                // Against a wall the water reads a little deeper / shaded, like it sits in the hex.
                col *= lerp(1.0 - _EdgeDarken, 1.0, smoothstep(inset, inset + _HexSize * 0.18, hex.permWallDist));

                // Crests catch more light / look shallower, troughs look deeper.
                float crest = clamp(SC_SimHeight(p) / (0.03 * _HexSize), -1.0, 1.0);
                col *= 1.0 + _SimCrestShade * crest;
                // Steep, raised water (a splash, a ring running out, a wave piling up on a wall)
                // catches the light: an additive glow, so it reads even in a dark scene.
                // Idle ripples are too gentle to trigger it; splashes and their rings light up.
                float steep = smoothstep(0.05, 0.3, length(simN.xz));
                col += _CrestColor.rgb * _CrestGlow * steep * lerp(0.55, 1.0, saturate(crest + 0.5));

                // ---- Layers 5 + 7: reflection, highlight, glints.
                float fresnel;
                col = SC_Reflection(col, normalWS, viewDirWS, fresnel);
                col += SC_Glints(p, normalWS, viewDirWS, strength);

                col = MixFog(col, i.fogFactor);
                return half4(col, covered);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
