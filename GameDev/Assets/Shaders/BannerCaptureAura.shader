Shader "Custom/BannerCaptureAura"
{
    Properties
    {
        [HDR] _BaseColor ("Neutral Aura Color", Color) = (1.35, 1.02, 0.12, 0.94)
        [HDR] _FillColor ("Team Aura Color", Color) = (0.15, 0.65, 1.65, 0.98)
        _Progress ("Capture Progress", Range(0, 1)) = 0.0
        _AuraOpacity ("Aura Opacity", Range(0, 1)) = 0.44
        _RiseSpeed ("Rise Speed", Range(0.1, 4.0)) = 0.85
    }

    // Native HDRP SubShader
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent+55" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }

            ZTest LEqual
            ZWrite Off
            Cull Off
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
                float _AuraOpacity;
                float _RiseSpeed;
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

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ComputeRisingMotes(float angle01, float v, float t)
            {
                float cols = 28.0;
                float2 gridUv = float2(angle01 * cols, v * 3.4 - t * 0.65);
                float2 cell = floor(gridUv);
                cell.x = fmod(cell.x, cols);
                if (cell.x < 0.0) cell.x += cols;
                float2 local = frac(gridUv) - 0.5;

                float rnd = Hash21(cell);
                if (rnd < 0.42)
                    return 0.0;

                float2 offset = float2((Hash21(cell + 19.1) - 0.5) * 0.45, (Hash21(cell + 73.7) - 0.5) * 0.45);
                float2 d = local - offset;
                d.y *= 0.65; // Slightly elongated vertically as rising light wisps
                float radius = lerp(0.08, 0.16, Hash21(cell + 31.4));
                float spot = smoothstep(radius, 0.0, length(d));
                float twinkle = 0.55 + 0.45 * sin(t * 4.5 + rnd * 25.0);
                return spot * twinkle;
            }

            float4 frag(Varyings input) : SV_Target
            {
                const float TAU = 6.28318530718;
                float angleProgress = frac(input.uv.x);
                float v = saturate(input.uv.y);
                float t = _Time.y * _RiseSpeed;

                // Clockwise progress fill synchronized with BannerCaptureRing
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

                // Seamless upward-scrolling misty waves around 360 deg (v * freq - t * speed rises upward)
                float w1 = 0.5 + 0.5 * sin(angleProgress * TAU * 8.0 + sin(angleProgress * TAU * 3.0) * 0.85 + v * 5.2 - t * 2.1);
                float w2 = 0.5 + 0.5 * sin(angleProgress * TAU * 15.0 + v * 8.4 - t * 3.3 + 1.7);
                float w3 = 0.5 + 0.5 * sin(angleProgress * TAU * 5.0 + v * 3.1 - t * 1.25);

                float curtain = 0.36 + 0.64 * (w1 * 0.55 + w2 * 0.30 + w3 * 0.15);

                // Vertical rising energy ribbons
                float streakWave = 0.5 + 0.5 * sin(angleProgress * TAU * 18.0 + sin(v * 3.5 - t * 1.8) * 0.55);
                float streaks = pow(streakWave, 3.0) * (0.45 + 0.55 * sin(v * 5.5 - t * 2.6 + angleProgress * TAU * 6.0));

                // Rising soft light motes
                float motes = ComputeRisingMotes(angleProgress, v, t);

                // Vertical profile: soft start at ring base, smooth ethereal fade into air at top
                float baseFade = smoothstep(0.0, 0.07, v);
                float topFade = pow(saturate(1.0 - v), 1.65);
                float baseGlow = exp(-v * 5.0) * 0.45;
                float verticalEnvelope = baseFade * topFade;

                float alphaMask = verticalEnvelope * (curtain * 0.72 + streaks * 0.32 + baseGlow) + verticalEnvelope * motes * 0.55;
                float finalAlpha = saturate(alphaMask * _AuraOpacity * activeCol.a);
                if (finalAlpha <= 0.001)
                    discard;

                float pulse = 0.92 + 0.08 * sin(_Time.y * 3.2);
                float3 finalRgb = activeCol.rgb * (0.95 + 0.45 * streaks + 0.85 * motes + baseGlow) * pulse;

                // Subtle rising vertical highlight at the active clockwise progress frontier
                if (_Progress > 0.001 && _Progress < 0.999)
                {
                    float edgeDist = abs(angleProgress - _Progress);
                    edgeDist = min(edgeDist, 1.0 - edgeDist);
                    float edgeGlow = exp(-edgeDist * 55.0) * verticalEnvelope;
                    finalRgb += _FillColor.rgb * edgeGlow * 0.85;
                    finalAlpha = saturate(finalAlpha + edgeGlow * 0.25);
                }

                #if !SHADEROPTIONS_PRE_EXPOSITION
                finalRgb *= GetInverseCurrentExposureMultiplier();
                #endif

                return float4(finalRgb, finalAlpha);
            }
            ENDHLSL
        }
    }

    // Fallback SubShader for Built-in RP
    SubShader
    {
        Tags { "Queue"="Transparent+55" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100

        ZTest LEqual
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
            };

            struct v2f
            {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
            };

            float4 _BaseColor;
            float4 _FillColor;
            float _Progress;
            float _AuraOpacity;
            float _RiseSpeed;

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ComputeRisingMotes(float angle01, float v, float t)
            {
                float cols = 28.0;
                float2 gridUv = float2(angle01 * cols, v * 3.4 - t * 0.65);
                float2 cell = floor(gridUv);
                cell.x = fmod(cell.x, cols);
                if (cell.x < 0.0) cell.x += cols;
                float2 local = frac(gridUv) - 0.5;

                float rnd = Hash21(cell);
                if (rnd < 0.42)
                    return 0.0;

                float2 offset = float2((Hash21(cell + 19.1) - 0.5) * 0.45, (Hash21(cell + 73.7) - 0.5) * 0.45);
                float2 d = local - offset;
                d.y *= 0.65;
                float radius = lerp(0.08, 0.16, Hash21(cell + 31.4));
                float spot = smoothstep(radius, 0.0, length(d));
                float twinkle = 0.55 + 0.45 * sin(t * 4.5 + rnd * 25.0);
                return spot * twinkle;
            }

            float4 frag(v2f i) : SV_Target
            {
                const float TAU = 6.28318530718;
                float angleProgress = frac(i.uv.x);
                float v = saturate(i.uv.y);
                float t = _Time.y * _RiseSpeed;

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

                float w1 = 0.5 + 0.5 * sin(angleProgress * TAU * 8.0 + sin(angleProgress * TAU * 3.0) * 0.85 + v * 5.2 - t * 2.1);
                float w2 = 0.5 + 0.5 * sin(angleProgress * TAU * 15.0 + v * 8.4 - t * 3.3 + 1.7);
                float w3 = 0.5 + 0.5 * sin(angleProgress * TAU * 5.0 + v * 3.1 - t * 1.25);

                float curtain = 0.36 + 0.64 * (w1 * 0.55 + w2 * 0.30 + w3 * 0.15);
                float streakWave = 0.5 + 0.5 * sin(angleProgress * TAU * 18.0 + sin(v * 3.5 - t * 1.8) * 0.55);
                float streaks = pow(streakWave, 3.0) * (0.45 + 0.55 * sin(v * 5.5 - t * 2.6 + angleProgress * TAU * 6.0));
                float motes = ComputeRisingMotes(angleProgress, v, t);

                float baseFade = smoothstep(0.0, 0.07, v);
                float topFade = pow(saturate(1.0 - v), 1.65);
                float baseGlow = exp(-v * 5.0) * 0.45;
                float verticalEnvelope = baseFade * topFade;

                float alphaMask = verticalEnvelope * (curtain * 0.72 + streaks * 0.32 + baseGlow) + verticalEnvelope * motes * 0.55;
                float finalAlpha = saturate(alphaMask * _AuraOpacity * activeCol.a);
                if (finalAlpha <= 0.001)
                    discard;

                float pulse = 0.92 + 0.08 * sin(_Time.y * 3.2);
                float3 finalRgb = activeCol.rgb * (0.95 + 0.45 * streaks + 0.85 * motes + baseGlow) * pulse;

                if (_Progress > 0.001 && _Progress < 0.999)
                {
                    float edgeDist = abs(angleProgress - _Progress);
                    edgeDist = min(edgeDist, 1.0 - edgeDist);
                    float edgeGlow = exp(-edgeDist * 55.0) * verticalEnvelope;
                    finalRgb += _FillColor.rgb * edgeGlow * 0.85;
                    finalAlpha = saturate(finalAlpha + edgeGlow * 0.25);
                }

                return float4(finalRgb, finalAlpha);
            }
            ENDCG
        }
    }
}
