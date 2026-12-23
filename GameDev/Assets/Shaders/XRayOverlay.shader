Shader "Custom/XRayOverlay"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (1, 1, 1, 1)
        _Progress ("Fill Progress", Range(0, 1)) = 1.0
        _InnerRadius ("Inner Radius", Range(0, 1)) = 0.85
    }
    SubShader
    {
        Tags { "Queue"="Overlay+100" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100

        ZTest Always
        ZWrite Off
        Cull Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct v2f
            {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
                float4 color : COLOR;
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _Color;
            float _Progress;
            float _InnerRadius;

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color * _Color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // Ring SDF calculation
                float2 centered = i.uv - 0.5;
                float dist = length(centered) * 2.0;

                // Circular mask between _InnerRadius and 1.0
                if (dist < _InnerRadius || dist > 1.0)
                    discard;

                // Radial angle for progress fill (0..1 clockwise from top)
                float angle = atan2(centered.x, centered.y); // -PI..PI, top is 0
                if (angle < 0.0) angle += 6.28318530718;
                float angleProgress = angle / 6.28318530718;

                fixed4 col = tex2D(_MainTex, i.uv) * i.color;

                // If past progress, render as faint background ring
                if (angleProgress > _Progress)
                {
                    col.a *= 0.25;
                }
                else
                {
                    // Glowing edge
                    col.rgb *= 1.5;
                }

                // Smooth edges
                float edgeAlpha = smoothstep(0.0, 0.05, 1.0 - dist) * smoothstep(0.0, 0.05, dist - _InnerRadius);
                col.a *= edgeAlpha;

                return col;
            }
            ENDCG
        }
    }
}
