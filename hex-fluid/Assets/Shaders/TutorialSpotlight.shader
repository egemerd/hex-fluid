// Tutorial spotlight (UI, full screen). Darkens the screen except for up to 8 soft
// holes around what the tutorial points at, with a slowly pulsing ring around each.
// TutorialDirector feeds the holes in screen pixels every frame (_Holes[i] = x, y, radius).
Shader "HexFluid/UI/TutorialSpotlight"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Dim Color", Color) = (0.02, 0.02, 0.05, 0.65)
        _Softness ("Edge Softness (px)", Float) = 70
        _RingColor ("Ring Color", Color) = (1, 0.85, 0.45, 0.9)
        _RingWidth ("Ring Width (px)", Float) = 5
        _RingPulse ("Ring Pulse", Range(0, 0.3)) = 0.06
        _RingSpeed ("Ring Speed", Float) = 2.6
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
            fixed4 _RingColor;
            float _Softness, _RingWidth, _RingPulse, _RingSpeed, _Fade;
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

                // Signed distance to the union of the holes (smoothly blended where
                // they meet), so neighbouring targets share one spotlight and one ring.
                int n = (int)_HoleCount;
                float sdf = 1e5;
                float rAvg = 0.0;
                for (int h = 0; h < 8; h++)
                {
                    if (h >= n) break;
                    float r = _Holes[h].z;
                    float d = length(p - _Holes[h].xy) - r;
                    float k = max(r * 0.6, 1.0);
                    float hh = saturate(0.5 + 0.5 * (d - sdf) / k);
                    sdf = lerp(d, sdf, hh) - k * hh * (1.0 - hh);   // smooth min
                    rAvg += r;
                }
                rAvg /= max(n, 1);

                float inside = n > 0 ? 1.0 - smoothstep(0.0, _Softness, sdf) : 0.0;
                float pulse = _RingPulse * rAvg * (0.5 + 0.5 * sin(_Time.y * _RingSpeed));
                float x = (sdf - pulse) / max(_RingWidth, 0.5);
                float ring = n > 0 ? exp(-x * x) : 0.0;

                float dimA = _Color.a * (1.0 - inside);
                float ringA = _RingColor.a * ring;
                fixed3 col = lerp(_Color.rgb, _RingColor.rgb, saturate(ringA / max(dimA + ringA, 1e-4)));
                float a = saturate(max(dimA, ringA)) * _Fade * i.color.a;
                return fixed4(col, a);
            }
            ENDCG
        }
    }
}
