// The Watchmaker's eye: a small glowing almond with a slit pupil and a soft halo that
// shimmers. Drawn on a plain quad, added on top of the black face. Ignores lights and fog.
Shader "HexFluid/WatchEye"
{
    Properties
    {
        [HDR] _CoreColor ("Core Color", Color) = (3.2, 1.6, 5, 1)
        [HDR] _GlowColor ("Glow Color", Color) = (0.75, 0.1, 1.7, 1)
        _Width ("Eye Width", Range(0.05, 0.9)) = 0.42
        _Height ("Eye Height", Range(0.02, 0.6)) = 0.15
        _Pupil ("Pupil Width", Range(0, 0.3)) = 0.05
        _Halo ("Halo Strength", Range(0, 2)) = 0.55
        _ShimmerAmount ("Shimmer Amount", Range(0, 1)) = 0.3
        _ShimmerSpeed ("Shimmer Speed", Range(0, 10)) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+10" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _GlowColor;
                float _Width, _Height, _Pupil, _Halo, _ShimmerAmount, _ShimmerSpeed;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 p : TEXCOORD0; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                o.p = i.uv * 2.0 - 1.0;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.p;
                float t = _Time.y * _ShimmerSpeed;
                // two slow waves and a quick one: alive, never a regular blink
                float wave = 0.5 * sin(t) + 0.3 * sin(t * 2.3 + 1.7) + 0.2 * sin(t * 6.1 + 0.4);
                float shimmer = 1.0 + _ShimmerAmount * wave;

                // almond: the lids are two arcs that meet at the corners
                float x = p.x / _Width;
                float lid = _Height * saturate(1.0 - x * x);
                float inside = smoothstep(0.0, 0.05, lid - abs(p.y)) * step(abs(x), 1.0);

                // slit pupil, and a hotter middle around it
                float slit = smoothstep(_Pupil * 0.5, _Pupil, abs(p.x));
                float hot = exp(-dot(p, p) * 22.0);

                // halo: fades to nothing before the edge of the quad
                float2 q = p * float2(1.0, 1.55);
                float r = length(q);
                float halo = exp(-r * 4.2) * saturate(1.0 - length(p)) * _Halo;

                half3 c = _CoreColor.rgb * inside * lerp(0.12, 1.0, slit) * (0.55 + hot)
                        + _GlowColor.rgb * halo;
                return half4(c * shimmer, 0);
            }
            ENDHLSL
        }
    }
}
