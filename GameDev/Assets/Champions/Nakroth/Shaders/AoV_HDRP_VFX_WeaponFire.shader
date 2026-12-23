Shader "AoV/HDRP VFX WeaponFire"
{
    Properties
    {
        _FireTex ("Fire Mask Tex", 2D) = "white" {}
        _DisplaceMap ("Displace Map", 2D) = "bump" {}
        _DissolveTex ("Dissolve Tex", 2D) = "white" {}
        _Displace_SV ("Displace Tiling/Scroll", Vector) = (2, 1, 0, -1)
        _Dissolve_SV ("Dissolve Tiling/Scroll", Vector) = (10, 5, 0, -3)
        [HDR] _FireColor ("Fire Color", Color) = (0.05, 0.55, 2.2, 1)
        [HDR] _EmissiveColor1 ("Emissive Color 1", Color) = (0, 0.1, 0.8, 1)
        [HDR] _EmissiveColor2 ("Emissive Color 2", Color) = (0, 0, 0, 1)
        [HDR] _GlowColor ("Glow Color", Color) = (0.4, 0.85, 2.5, 1)
        _DisStrength ("Displace Strength", Float) = 0.05
        _DissolveAlpha ("Dissolve Alpha", Float) = 0.89
        _DissolveUVPower ("Dissolve UV Power", Float) = 2.5
        _DissolveGlowPower ("Dissolve Glow Power", Float) = 14.03
        _ColorPower ("Color Power", Float) = 0.64
        _AlphaVal ("Alpha Value", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("Cull Mode", Float) = 0
        [HideInInspector] _SwingLagLeftWS ("Swing Lag Left WS", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SwingLagRightWS ("Swing Lag Right WS", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SwingLagEdgeWS ("Swing Lag Edge WS", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SwingFlow ("Swing Flow Data", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "HDRenderPipeline" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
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

            TEXTURE2D(_FireTex);
            SAMPLER(sampler_FireTex);
            TEXTURE2D(_DisplaceMap);
            SAMPLER(sampler_DisplaceMap);
            TEXTURE2D(_DissolveTex);
            SAMPLER(sampler_DissolveTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _FireTex_ST;
                float4 _DisplaceMap_ST;
                float4 _DissolveTex_ST;
                float4 _Displace_SV;
                float4 _Dissolve_SV;
                float4 _FireColor;
                float4 _EmissiveColor1;
                float4 _EmissiveColor2;
                float4 _GlowColor;
                float _DisStrength;
                float _DissolveAlpha;
                float _DissolveUVPower;
                float _DissolveGlowPower;
                float _ColorPower;
                float _AlphaVal;
                float4 _SwingLagLeftWS;
                float4 _SwingLagRightWS;
                float4 _SwingLagEdgeWS;
                float4 _SwingFlow;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionRWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posRWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(IN.normalOS));

                // Dynamic swing whip, tail trailing & outer-rim flutter driven by AoVWeaponFireSwingDeform
                // Keep the entire inner edge touching the metal blade (V <= 0.54, inner U) 100% pinned
                float uCoord = saturate(IN.uv.x);
                float vCoord = saturate(IN.uv.y);
                float sideT = smoothstep(0.45, 0.55, uCoord);

                // Inner metal seam (0.0 pinned) -> outer air rim (1.0 free) on each wing
                float uInner = lerp(0.345, 0.765, sideT);
                float uOuter = lerp(0.425, 0.865, sideT);
                float outerRim = smoothstep(uInner, uOuter, uCoord);

                // Free flame tails start cleanly past the metal blade tip (V > 0.54) so blade seam never detaches
                float tailWeight = pow(saturate((vCoord - 0.54) / 0.46), 1.35);
                // Only the outer cutting edge (NOT inner metal seam) gently bends & ripples along V = 0.10..0.58
                float edgeWeight = outerRim * smoothstep(0.10, 0.35, vCoord) * (1.0 - tailWeight * 0.60);

                float3 tipLagWS = lerp(_SwingLagLeftWS.xyz, _SwingLagRightWS.xyz, sideT);
                float phaseTime = (_SwingFlow.w > 0.5) ? _SwingFlow.y : _Time.y;
                float flutterAmp = (_SwingFlow.w > 0.5) ? _SwingFlow.z : 0.0;

                float wave1 = sin(phaseTime * 9.5 - vCoord * 7.2 + sideT * 2.3);
                float wave2 = cos(phaseTime * 15.0 - vCoord * 11.5 - uCoord * 4.0);
                float flutterWave = wave1 * 0.68 + wave2 * 0.32;

                float3 deformWS = tipLagWS * tailWeight
                                + _SwingLagEdgeWS.xyz * (edgeWeight * 0.38)
                                + normalWS * (flutterWave * flutterAmp * (tailWeight + edgeWeight * 0.32));

                posRWS += deformWS;

                OUT.positionCS = TransformWorldToHClip(posRWS);
                OUT.positionRWS = posRWS;
                OUT.normalWS = normalWS;
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float flowTime = (_SwingFlow.w > 0.5) ? _SwingFlow.y : _Time.y;
                float swingBoost = (_SwingFlow.w > 0.5) ? saturate(_SwingFlow.x) : 0.0;

                // 1. Centered heat displacement that surges only on outer rim & free tails (keeps inner metal seam locked)
                float sideFrag = smoothstep(0.45, 0.55, IN.uv.x);
                float outerRimFrag = smoothstep(lerp(0.345, 0.765, sideFrag), lerp(0.425, 0.865, sideFrag), IN.uv.x);
                float freeTailFrag = smoothstep(0.50, 0.88, IN.uv.y);
                float freeZoneFrag = max(outerRimFrag, freeTailFrag);

                float2 uvDisp = IN.uv * _Displace_SV.xy + _Displace_SV.zw * (flowTime * 0.75);
                float dispAmp = _DisStrength * (0.84 + swingBoost * 1.15 * freeZoneFrag);
                float2 disp = (SAMPLE_TEXTURE2D(_DisplaceMap, sampler_DisplaceMap, uvDisp).rg * 2.0 - 1.0) * dispAmp;

                // Subtle lateral flame-edge ripple & tail streak only on free outer edge & tails during slashes
                float sideSign = (IN.uv.x < 0.5) ? -1.0 : 1.0;
                float2 swingShear = float2(
                    sideSign * swingBoost * 0.028 * freeZoneFrag * sin(flowTime * 12.0 - IN.uv.y * 8.0),
                    -swingBoost * 0.036 * freeTailFrag
                );

                // Clamp fire UVs strictly inside [0.002, 0.998] so UV distortion never wraps mesh borders
                float2 uvFire = saturate(IN.uv * _FireTex_ST.xy + _FireTex_ST.zw + disp + swingShear);
                uvFire = clamp(uvFire, 0.002, 0.998);

                // Keep fire sample in Linear space so low polygon-edge pixels fade cleanly to zero
                half4 fireSample = SAMPLE_TEXTURE2D(_FireTex, sampler_FireTex, uvFire);
                half fireLin = max(fireSample.r, max(fireSample.g, fireSample.b));

                // 2. High-frequency scrolling anime fire dissolve noise
                float2 uvDiss = IN.uv * (_Dissolve_SV.xy * 0.50) + _Dissolve_SV.zw * (flowTime * 0.50) + disp * 0.72;
                half dissRaw = SAMPLE_TEXTURE2D(_DissolveTex, sampler_DissolveTex, uvDiss).r;
                half dissVal = smoothstep(0.05h, 0.80h, dissRaw);

                // 3. Soft organic silhouette carved strictly inside the mesh boundary (zero rigid polygon cutoff)
                half vCoord = saturate((half)IN.uv.y);
                half hiltSoft = smoothstep(0.03h, 0.12h, vCoord);
                half borderFloor = 0.30h * (1.0h - smoothstep(0.14h, 0.48h, vCoord)) + 0.025h;
                half tightShape = smoothstep(borderFloor, 0.90h, fireLin) * hiltSoft;

                half uvPowExp = max(0.60h, (half)_DissolveUVPower * 0.62h);
                half uvTip = pow(vCoord, uvPowExp);
                half dissCut = dissVal * (0.09h + uvTip * 0.40h + (1.0h - tightShape) * 0.42h) * (half)_DissolveAlpha;
                half carved = saturate(tightShape - dissCut * 0.46h);

                // Gentle grazing-angle attenuation only on outer flame tips so edge-on flat blade never draws a stiff line
                float3 viewDirWS = GetWorldSpaceNormalizeViewDir(IN.positionRWS);
                half ndv = abs(dot(normalize(IN.normalWS), viewDirWS));
                half edgeOnFade = lerp(1.0h, smoothstep(0.03h, 0.20h, ndv), smoothstep(0.28h, 0.58h, vCoord));

                half alpha = smoothstep(0.02h, 0.28h, carved) * (0.97h - uvTip * 0.04h) * edgeOnFade;
                alpha = saturate(alpha * (half)_AlphaVal * IN.color.a);

                if (alpha <= 0.01h)
                    discard;

                // 4. Original AoV color structure driven by _EmissiveColor1, _EmissiveColor2, _FireColor, _GlowColor
                half3 e1 = (half3)_EmissiveColor1.rgb;
                half3 e2 = (half3)_EmissiveColor2.rgb;
                float fireMax = max(1.0, max(_FireColor.r, max(_FireColor.g, _FireColor.b)));
                half3 fHue = (half3)(_FireColor.rgb / fireMax);

                half blueWeight = saturate(fHue.b - fHue.r);
                half redWeight = saturate(fHue.r - fHue.b);

                // A. Both outer ends of the weapon transition into deep dark midnight blue-black
                half3 deepVoidBlack = e2 * 0.90h + e1 * half3(0.01h, 0.025h, 0.045h);
                half3 darkMidnight = e1 * half3(0.03h, 0.14h, 0.26h);
                half3 royalMidnight = e1 * half3(0.05h, 0.30h, 0.58h);

                // Organic flame-licked progression along weapon length (no straight horizontal color band)
                half organicV = saturate(vCoord + (dissVal - 0.50h) * 0.13h - carved * 0.09h);
                half tipBlackT = smoothstep(0.42h, 0.85h, organicV);
                half edgeDarkT = smoothstep(0.03h, 0.38h, carved);
                half3 tipBodyCol = lerp(royalMidnight, deepVoidBlack, tipBlackT * 0.86h);
                half3 outerDarkCol = lerp(deepVoidBlack, lerp(darkMidnight, tipBodyCol, 0.50h), edgeDarkT);

                // Subtle narrow indigo transition right where empowered crimson meets dark midnight blue-black
                half3 indigoBridge = half3(0.06h, 0.005h, 0.22h) * redWeight;
                half bridgeMask = smoothstep(0.26h, 0.40h, organicV) * (1.0h - smoothstep(0.42h, 0.56h, organicV)) * smoothstep(0.08h, 0.50h, carved);
                half3 outerCol = lerp(outerDarkCol, indigoBridge, bridgeMask * 0.60h);

                // B. Middle of weapon: electric cyan-blue on default Form 1, blazing crimson red on empowered Form 2
                half3 midFireCol = fHue * (1.58h * blueWeight + 2.15h * redWeight)
                    + half3(0.02h, 0.78h, 0.48h) * blueWeight
                    + half3(0.82h, 0.005h, 0.075h) * redWeight;

                half midZone = (1.0h - smoothstep(0.18h, 0.46h, organicV)) * smoothstep(0.08h, 0.42h, carved);
                half midMask = pow(saturate(midZone), max(0.25h, (half)_ColorPower));

                // C. Glowing cyan-white core on Form 1 vs crisp thin white rim highlight along empowered Form 2 red edge
                half hotMid = saturate(carved * (1.0h - smoothstep(0.14h, 0.42h, organicV)));
                half blueCoreMask = smoothstep(0.52h, 0.90h, hotMid) * blueWeight;
                half redRimMask = smoothstep(0.18h, 0.42h, carved)
                    * (1.0h - smoothstep(0.56h, 0.80h, carved))
                    * (1.0h - smoothstep(0.16h, 0.42h, organicV))
                    * redWeight;

                half whiteMask = saturate(blueCoreMask + redRimMask);
                half3 whiteCol = half3(2.20h, 3.20h, 3.85h) * blueWeight + half3(3.65h, 2.95h, 3.15h) * redWeight;

                half3 col = lerp(outerCol, midFireCol, midMask);
                col = lerp(col, whiteCol, whiteMask) * IN.color.rgb;

                #if !SHADEROPTIONS_PRE_EXPOSITION
                col *= (half)GetInverseCurrentExposureMultiplier();
                #endif

                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
