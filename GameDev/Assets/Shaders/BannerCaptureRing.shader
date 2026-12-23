Shader "Custom/BannerCaptureRing"
{
    Properties
    {
        [HDR] _BaseColor ("Neutral Ring Color", Color) = (1.35, 1.02, 0.12, 0.94)
        [HDR] _FillColor ("Team Fill Color", Color) = (0.15, 0.65, 1.65, 0.98)
        _Progress ("Capture Progress", Range(0, 1)) = 0.0
        _InnerRadius ("Ring Inner Radius", Range(0, 1)) = 0.92
        _AuraInnerRadius ("Inner Aura Radius", Range(0, 1)) = 0.78
        _AuraAlpha ("Inner Aura Alpha", Range(0, 1)) = 0.24
    }

    // Native HDRP SubShader (exposure-compensated so the ground ring glows properly at any EV)
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent+50" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }

            ZTest LEqual
            ZWrite Off
            Cull Off
            Offset -1, -1
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _FillColor;
                float _Progress;
                float _InnerRadius;
                float _AuraInnerRadius;
                float _AuraAlpha;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                return output;
            }

            float4 frag(Varyings input) : SV_Target
            {
                float2 centered = input.uv - 0.5;
                float dist = length(centered) * 2.0;

                if (dist < _AuraInnerRadius || dist > 1.0)
                    discard;

                // Clockwise angle from North (+Z / top UV): 0..1
                float angle = atan2(centered.x, centered.y);
                if (angle < 0.0)
                    angle += 6.28318530718;
                float angleProgress = angle / 6.28318530718;

                float fillMask = 0.0;
                if (_Progress >= 0.9999)
                {
                    fillMask = 1.0;
                }
                else if (_Progress > 0.0001)
                {
                    float lo = max(0.0, _Progress - 0.004);
                    float hi = min(1.0, _Progress + 0.004);
                    fillMask = 1.0 - smoothstep(lo, hi, angleProgress);
                }

                float4 activeCol = lerp(_BaseColor, _FillColor, fillMask);

                float outerFade = smoothstep(1.0, 0.965, dist);
                float bandInnerFade = smoothstep(_InnerRadius - 0.025, _InnerRadius + 0.02, dist);
                float bandStrength = bandInnerFade * outerFade;

                float auraT = saturate((dist - _AuraInnerRadius) / max(0.001, _InnerRadius - _AuraInnerRadius));
                float auraStrength = auraT * auraT * _AuraAlpha * outerFade;

                float totalAlpha = max(bandStrength, auraStrength);

                float midRadius = (_InnerRadius + 1.0) * 0.5;
                float halfBand = max(0.001, (1.0 - _InnerRadius) * 0.5);
                float coreGlow = saturate(1.0 - abs(dist - midRadius) / halfBand);
                float pulse = 0.92 + 0.08 * sin(_Time.y * 3.5);

                float3 finalRgb = activeCol.rgb * (1.0 + 0.5 * coreGlow * bandStrength) * pulse;

                // Subtle highlight along the active clockwise frontier while capturing / reverting
                if (_Progress > 0.001 && _Progress < 0.999)
                {
                    float edgeDist = abs(angleProgress - _Progress);
                    edgeDist = min(edgeDist, 1.0 - edgeDist);
                    float edgeGlow = exp(-edgeDist * 55.0) * bandStrength;
                    finalRgb += _FillColor.rgb * edgeGlow * 0.75;
                }

                // HDRP renders pre-exposed by default (SHADEROPTIONS_PRE_EXPOSITION = 1), so finalRgb is already
                // in post-exposure HDR units. Only compensate when pre-exposition is disabled.
                #if !SHADEROPTIONS_PRE_EXPOSITION
                finalRgb *= GetInverseCurrentExposureMultiplier();
                #endif

                return float4(finalRgb, activeCol.a * totalAlpha);
            }
            ENDHLSL
        }
    }

    // Fallback SubShader for Built-in RP
    SubShader
    {
        Tags { "Queue"="Transparent+50" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100

        ZTest LEqual
        ZWrite Off
        Cull Off
        Offset -1, -1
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
            };

            struct v2f
            {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
            };

            float4 _BaseColor;
            float4 _FillColor;
            float _Progress;
            float _InnerRadius;
            float _AuraInnerRadius;
            float _AuraAlpha;

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 centered = i.uv - 0.5;
                float dist = length(centered) * 2.0;

                if (dist < _AuraInnerRadius || dist > 1.0)
                    discard;

                float angle = atan2(centered.x, centered.y);
                if (angle < 0.0)
                    angle += 6.28318530718;
                float angleProgress = angle / 6.28318530718;

                float fillMask = 0.0;
                if (_Progress >= 0.9999)
                {
                    fillMask = 1.0;
                }
                else if (_Progress > 0.0001)
                {
                    float lo = max(0.0, _Progress - 0.004);
                    float hi = min(1.0, _Progress + 0.004);
                    fillMask = 1.0 - smoothstep(lo, hi, angleProgress);
                }

                float4 activeCol = lerp(_BaseColor, _FillColor, fillMask);

                float outerFade = smoothstep(1.0, 0.965, dist);
                float bandInnerFade = smoothstep(_InnerRadius - 0.025, _InnerRadius + 0.02, dist);
                float bandStrength = bandInnerFade * outerFade;

                float auraT = saturate((dist - _AuraInnerRadius) / max(0.001, _InnerRadius - _AuraInnerRadius));
                float auraStrength = auraT * auraT * _AuraAlpha * outerFade;

                float totalAlpha = max(bandStrength, auraStrength);

                float midRadius = (_InnerRadius + 1.0) * 0.5;
                float halfBand = max(0.001, (1.0 - _InnerRadius) * 0.5);
                float coreGlow = saturate(1.0 - abs(dist - midRadius) / halfBand);
                float pulse = 0.92 + 0.08 * sin(_Time.y * 3.5);

                float3 finalRgb = activeCol.rgb * (1.0 + 0.5 * coreGlow * bandStrength) * pulse;

                if (_Progress > 0.001 && _Progress < 0.999)
                {
                    float edgeDist = abs(angleProgress - _Progress);
                    edgeDist = min(edgeDist, 1.0 - edgeDist);
                    float edgeGlow = exp(-edgeDist * 55.0) * bandStrength;
                    finalRgb += _FillColor.rgb * edgeGlow * 0.75;
                }

                return float4(finalRgb, activeCol.a * totalAlpha);
            }
            ENDCG
        }
    }
}
