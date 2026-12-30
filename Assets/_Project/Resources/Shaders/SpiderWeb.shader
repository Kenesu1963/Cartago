Shader "Cartago/SpiderWeb"
{
    Properties
    {
        _Color ("Silk color", Color) = (0.93, 0.95, 1, 0.9)
        _Width ("Thread width (m)", Range(0.003, 0.1)) = 0.02
        _Rings ("Ring count", Float) = 6
        _Sag ("Ring sag", Range(0, 0.3)) = 0.06
        _Gaps ("Broken inner threads", Range(0, 0.6)) = 0.12
        _Shimmer ("Shimmer", Range(0, 1)) = 0.25
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;
            float _Width, _Rings, _Sag, _Gaps, _Shimmer;

            // Each triangle is one slice of the web: center, anchor A, anchor B.
            struct appdata
            {
                float4 vertex : POSITION;
                float2 weights : TEXCOORD0; // how much of A and of B
                float2 spokes : TEXCOORD1;  // heights used to measure meters to the two spokes
                float2 frame : TEXCOORD2;   // x = meters from center to outer edge, y = slice number
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 weights : TEXCOORD0;
                float2 spokes : TEXCOORD1;
                float2 frame : TEXCOORD2;
                float3 world : TEXCOORD3;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.weights = v.weights;
                o.spokes = v.spokes;
                o.frame = v.frame;
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            float thread (float meters, float width)
            {
                float aa = max(fwidth(meters), 0.0001);
                float half_w = max(width * 0.5, aa * 0.5); // never thinner than a pixel
                return 1.0 - smoothstep(half_w - aa * 0.5, half_w + aa * 0.5, meters);
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float wa = i.weights.x;
                float wb = i.weights.y;
                float t = wa + wb;                  // 0 at the center, 1 at the outer edge
                float across = wb / max(t, 0.0001); // 0 at spoke A, 1 at spoke B

                // Spokes and outer frame
                float a = thread(min(wb * i.spokes.y, wa * i.spokes.x), _Width);
                a = max(a, thread((1.0 - t) * i.frame.x, _Width * 2.0));

                // Rings, drooping toward the center between the spokes
                float sagged = t / (1.0 - _Sag * 4.0 * across * (1.0 - across));
                float ring = floor(sagged * _Rings + 0.5);
                float ringMeters = abs(sagged * _Rings - ring) / _Rings * i.frame.x;
                float ringAlpha = thread(ringMeters, _Width * 0.8);

                float random = frac(sin(i.frame.y * 12.9898 + ring * 78.233) * 43758.5453);
                bool broken = ring <= _Rings * 0.5 && random < _Gaps;
                if (ring >= 1.0 && ring < _Rings && !broken)
                    a = max(a, ringAlpha);

                clip(a - 0.01);

                float glint = pow(0.5 + 0.5 * sin(dot(i.world + _WorldSpaceCameraPos * 0.5, float3(5.1, 7.3, 3.7))), 8.0);
                fixed4 col = _Color;
                col.rgb += glint * _Shimmer;
                col.a *= a;
                return col;
            }
            ENDCG
        }
    }
}