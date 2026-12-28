// An enchantment over a tool: slow light drifting across the metal, with glowing
// edges. Use it as the SECOND material of a renderer: the first one draws the object as
// usual, this one draws the same mesh again and only adds light on top.
//
// Only part of the mesh is enchanted: from 'Mask Start' to 'Mask End' along the mesh's own
// Z axis it fades in (Pickaxe.fbx: Z runs from the handle to the head).
//
// _BaseColor dims it: CraftPaper darkens an item you can't pay for through that property.
Shader "HexFluid/EnchantGlint"
{
    Properties
    {
        [HDR] _GlintColor ("Glint Color", Color) = (0.85, 0.2, 2.1, 1)
        [HDR] _HotColor ("Brightest Streaks", Color) = (2.2, 1.3, 3.2, 1)
        _BaseColor ("Tint (dims the glint)", Color) = (1, 1, 1, 1)
        _Base ("Steady Glow", Range(0, 1)) = 0.1
        _Rim ("Edge Glow", Range(0, 2)) = 0.4
        _Scale ("Pattern Size", Range(0.5, 10)) = 2.6
        _Warp ("Pattern Swirl", Range(0, 3)) = 1.1
        _Speed ("Speed", Range(0, 3)) = 0.55
        _MaskStart ("Mask Start (mesh Z)", Float) = 0.12
        _MaskEnd ("Mask End (mesh Z)", Float) = 0.32
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }
        Blend One One
        ZWrite Off
        ZTest LEqual
        Offset -1, -1
        Cull Back

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _GlintColor;
                half4 _HotColor;
                half4 _BaseColor;
                float _Base, _Rim, _Scale, _Warp, _Speed, _MaskStart, _MaskEnd;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 p : TEXCOORD0;           // mesh space, so the pattern sticks to the tool
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
            };

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.p = i.positionOS.xyz;
                return o;
            }

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            // A soft streak of light that comes round once per unit of x.
            float Streak(float x, float sharpness)
            {
                return pow(0.5 + 0.5 * sin(x * 6.2831853), sharpness);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = _Time.y * _Speed;
                // the height is mixed in, so the sides of the head aren't one flat colour
                float2 p = (i.p.xz + i.p.y * float2(0.6, 0.9)) * _Scale;

                // smoke that bends the streaks: they curl over the metal instead of running straight
                float smoke = Noise(p * 1.4 + float2(t * 0.35, -t * 0.22));
                float smoke2 = Noise(p * 2.7 - float2(t * 0.28, t * 0.4) + 7.3);
                float bend = (smoke + smoke2 * 0.5) * _Warp;

                float a = Streak(dot(p, float2(0.62, 0.45)) + bend - t * 0.5, 3.0);
                float b = Streak(dot(p, float2(-0.38, 0.7)) + bend * 0.8 + t * 0.33, 5.0);
                float light = _Base + a * 0.6 * (0.3 + smoke) + b * 0.35;

                float3 view = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float rim = pow(1.0 - saturate(dot(normalize(i.normalWS), view)), 2.5) * _Rim;

                float mask = smoothstep(_MaskStart, _MaskEnd, i.p.z);
                half3 c = _GlintColor.rgb * (light + rim) + _HotColor.rgb * a * b;
                return half4(c * mask * _BaseColor.rgb, 0);
            }
            ENDHLSL
        }
    }
}
