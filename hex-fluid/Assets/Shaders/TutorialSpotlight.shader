// Tutorial spotlight (UI, full screen). Darkens the screen except for up to 8 soft
// holes around what the tutorial points at. No outline: the darkness itself does the
// pointing. It is lightest right around the spotlight and gets deeper the farther away
// a pixel is, so the eye is pulled to the lit area. The lit area breathes very slightly.
// TutorialDirector feeds the holes in screen pixels every frame (_Holes[i] = x, y, radius).
Shader "HexFluid/UI/TutorialSpotlight"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Dim Color (alpha = darkness next to the spotlight)", Color) = (0.01, 0.01, 0.02, 0.74)
        _OuterAlpha ("Darkness Far Away", Range(0, 1)) = 0.93
        _Falloff ("Darkness Falloff (px)", Float) = 420
        _Softness ("Edge Softness (px)", Float) = 50
        _Breath ("Breathing", Range(0, 0.1)) = 0.025
        _BreathSpeed ("Breathing Speed", Float) = 1.8
        _Fade ("Fade", Range(0, 1)) = 1

        // UI boilerplate
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "True" }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float4 screenPos : TEXCOORD0;
                float4 color : COLOR;
            };

            fixed4 _Color;
            float _OuterAlpha, _Falloff, _Softness, _Breath, _BreathSpeed, _Fade;
            float4 _Holes[8];
            float _HoleCount;

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.screenPos = ComputeScreenPos(o.vertex);
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Pixel position, bottom-left origin (same as Camera.WorldToScreenPoint).
                float2 p = i.screenPos.xy / max(i.screenPos.w, 1e-5) * _ScreenParams.xy;

                int n = (int)_HoleCount;
                if (n <= 0)
                    return fixed4(_Color.rgb, _Color.a * _Fade * i.color.a);

                // Signed distance to the union of the holes (smoothly blended where
                // they meet), so neighbouring targets share one spotlight.
                float breath = 1.0 + _Breath * sin(_Time.y * _BreathSpeed);
                float sdf = 1e5;
                for (int h = 0; h < 8; h++)
                {
                    if (h >= n) break;
                    float r = _Holes[h].z * breath;
                    float d = length(p - _Holes[h].xy) - r;
                    float k = max(r * 0.25, 1.0);   // small: far-apart targets stay separate spots
                    float hh = saturate(0.5 + 0.5 * (d - sdf) / k);
                    sdf = lerp(d, sdf, hh) - k * hh * (1.0 - hh);   // smooth min
                }

                // Soft edge: lit inside, then the darkness eases in over _Softness pixels.
                float lit = 1.0 - smoothstep(-_Softness * 0.35, _Softness, sdf);
                // Deeper the farther from the spotlight.
                float far = smoothstep(0.0, max(_Falloff, 1.0), sdf);
                float dark = lerp(_Color.a, _OuterAlpha, far);

                float a = dark * (1.0 - lit) * _Fade * i.color.a;
                return fixed4(_Color.rgb, a);
            }
            ENDCG
        }
    }
}
