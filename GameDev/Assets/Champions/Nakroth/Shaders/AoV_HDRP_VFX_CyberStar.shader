Shader "AoV/HDRP VFX CyberStar"
{
    Properties
    {
        _Center ("Center", Vector) = (0.5, 0.5, 0, 0)
        [HDR] _Color ("Color", Color) = (1,1,1,1)
        [HDR] _Color0 ("Color 0", Color) = (0.52, 0.54, 1, 1)
        [HDR] _Color1 ("Color 1", Color) = (0.2, 0.37, 1, 1)
        _Size ("Size", Float) = 0.5
        _StarSize ("Star Size", Float) = 3.0
        _StarThickness ("Star Thickness", Float) = 0.15
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("Cull Mode", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "HDRenderPipeline" "IgnoreProjector" = "True" }
        Blend SrcAlpha One
        Cull [_CullMode]
        ZWrite Off

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Center;
                half4 _Color;
                half4 _Color0;
                half4 _Color1;
                float _Size;
                float _StarSize;
                float _StarThickness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = (IN.uv - _Center.xy) / max(0.05, _Size);
                float dist = length(p);
                float core = saturate(1.0 - dist * 2.2);
                core = core * core * core;

                float thick = max(0.042, _StarThickness * 0.36);
                float rayLen = max(0.58, _StarSize * 0.38);
                float raysX = exp(-abs(p.y) / thick) * pow(saturate(1.0 - abs(p.x) / rayLen), 1.4);
                float raysY = exp(-abs(p.x) / thick) * pow(saturate(1.0 - abs(p.y) / rayLen), 1.4);
                float glowHalo = exp(-dist * 3.8) * 0.32;

                half star = saturate((half)(core * 1.2 + (raysX + raysY) * 1.15));
                half alpha = saturate((star + (half)glowHalo) * _Color.a * IN.color.a);

                // Luminous HDR Additive starlight: electric neon rays -> blazing pure-white core (calibrated for HDRP lerp Bloom)
                half3 rayCol = lerp(_Color1.rgb, _Color0.rgb, saturate(star * 1.3h)) * 3.5h;
                half3 hotCore = half3(4.2h, 4.5h, 5.0h) * _Color.rgb;
                half3 col = lerp(rayCol, hotCore, smoothstep(0.45h, 0.92h, star)) * IN.color.rgb;

                if (alpha <= 0.005h)
                    discard;

                #if !SHADEROPTIONS_PRE_EXPOSITION
                col *= (half)GetInverseCurrentExposureMultiplier();
                #endif

                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
