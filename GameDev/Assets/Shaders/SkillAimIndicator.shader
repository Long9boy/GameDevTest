Shader "Custom/SkillAimIndicator"
{
    Properties
    {
        [HDR] _Color ("Primary Color", Color) = (0.14, 1.48, 2.20, 0.96)
        [HDR] _FillColor ("Fill Color", Color) = (0.06, 0.82, 1.45, 0.26)
        _ShapeMode ("Shape Mode (0=Circle, 1=RangeRing, 2=Arrow)", Float) = 0
        _Opacity ("Opacity", Range(0, 1)) = 1.0
        _Aspect ("Aspect Ratio (Length / Width)", Float) = 2.5
        _PulseSpeed ("Pulse Speed", Float) = 3.2
    }

    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent+60" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }

            ZTest LEqual
            ZWrite Off
            Cull Off
            Offset -2, -2
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float4 _FillColor;
                float _ShapeMode;
                float _Opacity;
                float _Aspect;
                float _PulseSpeed;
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

            float SdSegment(float2 p, float2 a, float2 b)
            {
                float2 pa = p - a;
                float2 ba = b - a;
                float h = saturate(dot(pa, ba) / max(0.00001, dot(ba, ba)));
                return length(pa - ba * h);
            }

            float4 EvalGroundCircle(float2 uv)
            {
                float2 p = (uv - 0.5) * 2.0;
                float r = length(p);
                if (r > 1.0)
                    discard;

                float aa = max(0.008, fwidth(r) * 1.35);

                // Crisp outer glowing ring
                float outerMask = 1.0 - smoothstep(1.0 - aa * 2.0, 1.0, r);
                float ringOuter = smoothstep(0.905 - aa, 0.93 + aa, r) * outerMask;
                float ringCore = smoothstep(0.93 - aa, 0.955, r) * (1.0 - smoothstep(0.97, 0.995, r));

                // Subtle secondary tech ring & center focus reticle
                float midRing = (1.0 - smoothstep(0.008, 0.016 + aa, abs(r - 0.62))) * 0.34;
                float centerRing = (1.0 - smoothstep(0.010, 0.018 + aa, abs(r - 0.095))) * 0.72;
                float centerDot = (1.0 - smoothstep(0.024, 0.038 + aa, r)) * 0.85;

                // Animated subtle expanding energy wave
                float waveR = frac(_Time.y * 0.65);
                float waveBand = exp(-pow((r - waveR) * 12.0, 2.0)) * (1.0 - waveR) * 0.22 * outerMask;

                // Soft translucent fill stronger near outer border
                float fillGrad = lerp(0.45, 1.0, pow(saturate(r), 1.55)) * outerMask;
                float fillAlpha = _FillColor.a * fillGrad + waveBand;

                float lineMask = saturate(max(ringOuter, max(midRing, max(centerRing, centerDot))));
                float pulse = 0.93 + 0.07 * sin(_Time.y * _PulseSpeed);

                float3 col = lerp(_FillColor.rgb, _Color.rgb * (1.0 + 0.45 * ringCore), lineMask) * pulse;
                col += _Color.rgb * waveBand * 0.55;
                float alpha = saturate(max(fillAlpha, lineMask * _Color.a)) * _Opacity;
                return float4(col, alpha);
            }

            float4 EvalRangeRing(float2 uv)
            {
                float2 p = (uv - 0.5) * 2.0;
                float r = length(p);
                if (r > 1.0 || r < 0.88)
                    discard;

                float aa = max(0.006, fwidth(r) * 1.35);
                float outerFade = 1.0 - smoothstep(1.0 - aa * 2.0, 1.0, r);
                float thinRing = smoothstep(0.972 - aa, 0.985 + aa, r) * outerFade;
                float innerAura = smoothstep(0.89, 0.985, r) * outerFade * 0.16;

                float alpha = saturate(max(thinRing * 0.68, innerAura)) * _Color.a * _Opacity;
                float3 col = lerp(_FillColor.rgb, _Color.rgb, thinRing);
                return float4(col, alpha);
            }

            float4 EvalDirectionArrow(float2 uv)
            {
                // Symmetric coordinates: x in [0, 1] from center to outer wingtip; y in [0, 1] from tail to apex
                float ax = abs(uv.x - 0.5) * 2.0;
                float v = uv.y;

                // Proportions modeled after AoV directional chevron skillshot
                float railX = 0.72;
                float wingY = 0.73;
                float apexY = 1.00;

                // Upper outer diagonal edge from wingtip (1.0, wingY) to apex (0.0, apexY)
                float outerTopY = apexY - (apexY - wingY) * ax;
                // Inner underside of chevron head from rail shoulder (railX, 0.71) to inner apex (0.0, 0.87)
                float innerHeadY = 0.87 - (0.87 - 0.71) * (ax / railX);

                // Aspect-corrected 2D space so diagonal lines have uniform visual thickness
                float aspect = max(1.0, _Aspect);
                float2 pA = float2(ax, v * aspect);
                float aa = max(0.012, fwidth(ax) * 1.5);

                // 1. Exterior arrowhead silhouette mask
                float insideTop = 1.0 - smoothstep(outerTopY - 0.012, outerTopY + 0.008, v);
                float insideBodyWidth = 1.0 - smoothstep(railX - 0.01, railX + 0.015, ax);
                float insideBarb = step(wingY - 0.015, v) * insideTop * (1.0 - smoothstep(0.985, 1.005, ax));

                // Translucent energy corridor fill between rails & under arrowhead
                float tailFade = smoothstep(0.02, 0.16, v);
                float headBright = lerp(0.75, 1.35, smoothstep(0.45, 0.95, v));
                float corridorFill = insideBodyWidth * insideTop * tailFade;
                corridorFill = max(corridorFill, insideBarb * 0.75);

                // Forward energy flow shimmer along corridor
                float flowWave = 0.5 + 0.5 * sin((v * 5.0 - _Time.y * 2.4) * 6.2831853);
                float fillAlpha = corridorFill * (_FillColor.a * headBright + 0.07 * flowWave * tailFade);

                // 2. Side outer rails: sharp tapered tail (v: 0.02..0.28) -> bold cyber rail (v: 0.28..0.74)
                float railHalfW = lerp(0.010, 0.048, smoothstep(0.02, 0.34, v));
                // Subtle tech step widening at v >= 0.34
                railHalfW += 0.016 * smoothstep(0.32, 0.38, v);
                float railDist = abs(ax - railX);
                float railYMask = smoothstep(0.01, 0.05, v) * (1.0 - smoothstep(0.73, 0.76, v));
                float sideRail = (1.0 - smoothstep(railHalfW - aa, railHalfW + aa, railDist)) * railYMask;

                // Small inward cyber tick notches near shoulder (v ~ 0.65..0.71)
                float shoulderTick = (1.0 - smoothstep(0.008, 0.024, abs(v - 0.67)))
                    * smoothstep(0.56, 0.60, ax) * (1.0 - smoothstep(railX - 0.01, railX + 0.01, ax));

                // 3. Crisp central spine beam running from tail into chevron apex
                float spineHalfW = lerp(0.008, 0.032, smoothstep(0.02, 0.76, v));
                float spineYMask = smoothstep(0.01, 0.06, v) * (1.0 - smoothstep(0.84, 0.90, v));
                float centerSpine = (1.0 - smoothstep(spineHalfW - aa, spineHalfW + aa, ax)) * spineYMask;

                // 4. Bold chevron arrowhead (thick bright wings meeting at crisp point)
                float dOuterEdge = SdSegment(pA, float2(0.0, apexY * aspect), float2(0.985, wingY * aspect));
                float dWingBase = SdSegment(pA, float2(0.985, wingY * aspect), float2(railX, 0.71 * aspect));
                float headBand = insideTop * smoothstep(innerHeadY - 0.012, innerHeadY + 0.012, v)
                    * smoothstep(wingY - 0.025, wingY + 0.005, v);
                float headOutline = 1.0 - smoothstep(0.038, 0.062 + aa, min(dOuterEdge, dWingBase));

                // Stylistic dark tech slit inside chevron wings (like AoV arrow accent)
                float slitY = 0.925 - (0.925 - 0.765) * ax;
                float techSlit = (1.0 - smoothstep(0.006, 0.016, abs(v - slitY)))
                    * smoothstep(0.16, 0.22, ax) * (1.0 - smoothstep(0.52, 0.60, ax));
                float chevronSolid = saturate(max(headBand, headOutline) - techSlit * 0.72);

                // Combine bright glowing strokes
                float beamMask = saturate(max(max(sideRail, centerSpine), max(chevronSolid, shoulderTick * 0.85)));

                // Soft bloom halo tightly hugging the beams
                float railHalo = exp(-pow(railDist / 0.11, 2.0)) * railYMask * 0.26;
                float spineHalo = exp(-pow(ax / 0.09, 2.0)) * spineYMask * 0.22;
                float headHalo = exp(-pow(dOuterEdge / 0.14, 2.0)) * insideTop * 0.34;
                float halo = saturate(railHalo + spineHalo + headHalo);

                float totalAlpha = saturate(max(fillAlpha + halo * 0.45, beamMask * _Color.a)) * _Opacity;
                if (totalAlpha < 0.005)
                    discard;

                float pulse = 0.94 + 0.06 * sin(_Time.y * _PulseSpeed);
                float3 beamColor = _Color.rgb * (1.0 + 0.38 * chevronSolid) * pulse;
                float3 fillRgb = _FillColor.rgb + _Color.rgb * (halo * 0.65 + flowWave * 0.12);
                float3 finalRgb = lerp(fillRgb, beamColor, beamMask);

                return float4(finalRgb, totalAlpha);
            }

            float4 frag(Varyings input) : SV_Target
            {
                float4 result;
                if (_ShapeMode < 0.5)
                    result = EvalGroundCircle(input.uv);
                else if (_ShapeMode < 1.5)
                    result = EvalRangeRing(input.uv);
                else
                    result = EvalDirectionArrow(input.uv);

                #if !SHADEROPTIONS_PRE_EXPOSITION
                result.rgb *= GetInverseCurrentExposureMultiplier();
                #endif

                return result;
            }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags { "Queue"="Transparent+60" "RenderType"="Transparent" "IgnoreProjector"="True" }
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

            float4 _Color;
            float4 _FillColor;
            float _ShapeMode;
            float _Opacity;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                if (_ShapeMode < 1.5)
                {
                    float r = length((i.uv - 0.5) * 2.0);
                    if (r > 1.0) discard;
                    float ring = smoothstep(0.90, 0.96, r);
                    return fixed4(lerp(_FillColor.rgb, _Color.rgb, ring), max(_FillColor.a, ring * _Color.a) * _Opacity);
                }
                return fixed4(_Color.rgb, _Color.a * _Opacity * 0.65);
            }
            ENDCG
        }
    }
}
