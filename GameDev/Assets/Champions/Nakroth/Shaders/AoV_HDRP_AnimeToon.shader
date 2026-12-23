Shader "AoV/HDRP AnimeToon"
{
    Properties
    {
        [Enum(BodyOrBattle,0,FaceSDF,1,Hair,2,Eye,3)] _ToonMode ("Toon Mode", Float) = 0
        _MainTex ("Albedo / Eye Mask Tex", 2D) = "white" {}
        _MaskTex ("Anime AO / Shadow Mask Tex", 2D) = "white" {}
        _FaceSDFTex ("Face SDF (R=Left G=Right B=BangsAO)", 2D) = "white" {}
        _PupilTex ("Eye Star Glow Tex", 2D) = "black" {}
        [Enum(RedChannel_Show,0,GreenChannel_Battle,1)] _MaskChannel ("AO Mask Channel", Float) = 0

        [Header(Base And 2D Cel Shadow Colors)]
        _Color ("Base Tint", Color) = (1, 1, 1, 1)
        _ShadowColor1 ("2D Shadow Color 1", Color) = (0.58, 0.72, 0.92, 1)
        _ShadowColor2 ("2D Deep Crevice Color", Color) = (0.40, 0.52, 0.78, 1)
        _SkinShdColor ("Face/Skin Shadow Color", Color) = (0.83, 0.72, 0.87, 1)
        _Brightness ("Anime Lit Brightness", Range(0.5, 1.6)) = 1.06
        _MaskAOStrength ("Hand-Painted AO Influence", Range(0, 1)) = 0.55

        [Header(2D Cel Step Control)]
        _ShadowThreshold ("Cel Shadow Threshold", Range(-0.5, 0.9)) = 0.44
        _ShadowFeather ("Cel Edge Softness", Range(0.005, 0.25)) = 0.035
        _CreviceThreshold ("2nd Shadow Threshold", Range(0.0, 0.6)) = 0.20

        [Header(Custom Anime Light Direction)]
        [Toggle] _UseCustomLight ("Use Fixed Studio Anime Light", Float) = 0
        _CustomLightDir ("Studio Anime Light Dir", Vector) = (0.55, 0.42, 0.72, 0)
        _MainLightInfluence ("Scene Light Influence", Range(0, 1)) = 0.75

        [Header(Anime Rim And Specular)]
        [HDR] _RimColor ("Anime Rim Color", Color) = (0.95, 0.36, 0.92, 1)
        _RimPower ("Rim Power", Range(1.0, 10.0)) = 3.2
        _RimThreshold ("Rim Step Threshold", Range(0.1, 0.95)) = 0.52
        _RimStrength ("Rim Strength", Range(0.0, 2.0)) = 0.65
        [HDR] _SpecColor ("Anime Specular Color", Color) = (1, 1, 1, 1)
        _SpecThreshold ("Specular Step Threshold", Range(0.5, 0.99)) = 0.86
        _SpecStrength ("Specular Strength", Range(0.0, 2.0)) = 0.25

        [Header(Eye Custom Colors)]
        [HDR] _EyeIrisColor ("Eye Iris Glow Color", Color) = (0.34, 0.92, 1.0, 1)
        _EyeRingColor ("Eye Outer Ring Color", Color) = (0.04, 0.24, 0.68, 1)
        _EyePupilColor ("Eye Pupil Color", Color) = (0.04, 0.10, 0.28, 1)

        [Header(2D Anime Outline)]
        _OutlineColor ("Outline Color", Color) = (0.12, 0.14, 0.26, 1)
        _OutlineWidth ("Outline Width", Range(0.0, 5.0)) = 1.35
        _OutlineAlbedoMix ("Outline Albedo Tint Mix", Range(0.0, 1.0)) = 0.45

        [HideInInspector] _FaceForwardWS ("Face Forward WS", Vector) = (0, 0, 1, 0)
        [HideInInspector] _FaceRightWS ("Face Right WS", Vector) = (1, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "HDRenderPipeline"
        }

        // =====================================================================
        // PASS 1: 2D ANIME CEL-SHADING (FACE SDF / HAIR / BODY / LUMINOUS EYES)
        // =====================================================================
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_MaskTex);
            SAMPLER(sampler_MaskTex);
            TEXTURE2D(_FaceSDFTex);
            SAMPLER(sampler_FaceSDFTex);
            TEXTURE2D(_PupilTex);
            SAMPLER(sampler_PupilTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _MaskTex_ST;
                float _ToonMode;
                float _MaskChannel;
                half4 _Color;
                half4 _ShadowColor1;
                half4 _ShadowColor2;
                half4 _SkinShdColor;
                float _Brightness;
                float _MaskAOStrength;
                float _ShadowThreshold;
                float _ShadowFeather;
                float _CreviceThreshold;
                float _UseCustomLight;
                float4 _CustomLightDir;
                float _MainLightInfluence;
                half4 _RimColor;
                float _RimPower;
                float _RimThreshold;
                float _RimStrength;
                half4 _SpecColor;
                float _SpecThreshold;
                float _SpecStrength;
                half4 _EyeIrisColor;
                half4 _EyeRingColor;
                half4 _EyePupilColor;
                half4 _OutlineColor;
                float _OutlineWidth;
                float _OutlineAlbedoMix;
                float4 _FaceForwardWS;
                float4 _FaceRightWS;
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

            float3 GetHdrpMainLightDir(float3 fallbackDir)
            {
                if (_DirectionalLightCount > 0u)
                {
                    uint idx = (_DirectionalShadowIndex >= 0 && (uint)_DirectionalShadowIndex < _DirectionalLightCount)
                        ? (uint)_DirectionalShadowIndex
                        : 0u;
                    float3 toLight = -_DirectionalLightDatas[idx].forward;
                    if (dot(toLight, toLight) > 0.0001)
                        return normalize(toLight);
                }
                return normalize(fallbackDir + float3(0.0, 0.0001, 0.0));
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posRWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(posRWS);
                OUT.positionRWS = posRWS;
                OUT.normalWS = normalize(TransformObjectToWorldNormal(IN.normalOS));
                OUT.uv = IN.uv * _MainTex_ST.xy + _MainTex_ST.zw;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 N = normalize(IN.normalWS);
                float3 V = GetWorldSpaceNormalizeViewDir(IN.positionRWS);

                float3 studioL = normalize(_CustomLightDir.xyz + float3(0.0, 0.0001, 0.0));
                float3 sceneL = GetHdrpMainLightDir(studioL);
                float3 L = (_UseCustomLight > 0.5)
                    ? studioL
                    : normalize(lerp(studioL, sceneL, saturate(_MainLightInfluence)));

                half4 mainSample = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                half3 albedo = mainSample.rgb * _Color.rgb;
                half3 finalCol;

                // MODE 3: LUMINOUS 2D ANIME EYES
                if (_ToonMode > 2.5)
                {
                    half4 eyeMask = mainSample;
                    half starGlow = SAMPLE_TEXTURE2D(_PupilTex, sampler_PupilTex, IN.uv).r;

                    half pupilMask = smoothstep(0.32h, 0.72h, eyeMask.r);
                    half catchlight = smoothstep(0.18h, 0.55h, eyeMask.g);
                    half ringMask = smoothstep(0.15h, 0.75h, eyeMask.b) * (1.0h - pupilMask);

                    half3 eyeCol = lerp(_EyeIrisColor.rgb, _EyeRingColor.rgb, ringMask * 0.42h);
                    eyeCol = lerp(eyeCol, _EyePupilColor.rgb, pupilMask * 0.65h);
                    eyeCol += _EyeIrisColor.rgb * (starGlow * 0.55h);
                    eyeCol = lerp(eyeCol, half3(1.5h, 1.8h, 2.0h), catchlight * 0.85h);
                    finalCol = eyeCol * (half)_Brightness;
                }
                // MODE 1: 2D ANIME FACE SDF + BANGS/CHIN SHADOW MASK
                else if (_ToonMode > 0.5 && _ToonMode < 1.5)
                {
                    half4 sdfSample = SAMPLE_TEXTURE2D(_FaceSDFTex, sampler_FaceSDFTex, IN.uv);
                    half isFaceZone = 1.0h - smoothstep(0.35h, 0.65h, IN.color.g);

                    float3 headFwd = normalize(float3(_FaceForwardWS.x, 0.0, _FaceForwardWS.z) + float3(0.0, 0.0, 0.0001));
                    float3 headRight = normalize(float3(_FaceRightWS.x, 0.0, _FaceRightWS.z) + float3(0.0001, 0.0, 0.0));
                    float3 lightXZ = normalize(float3(L.x, 0.0, L.z) + float3(0.0, 0.0, 0.0001));

                    float FdotL = dot(headFwd, lightXZ);
                    float RdotL = dot(headRight, lightXZ);

                    half sdfVal = (RdotL >= 0.0) ? sdfSample.r : sdfSample.g;
                    half sdfThresh = (half)(1.0 - saturate(FdotL * 0.5 + 0.5));
                    half feather = max(0.01h, (half)_ShadowFeather);
                    half faceSdfLit = smoothstep(sdfThresh - feather, sdfThresh + feather, sdfVal);

                    half bangsAO = smoothstep(0.28h, 0.68h, sdfSample.b);
                    half faceLit = faceSdfLit * bangsAO;

                    half halfL = (half)(dot(N, L) * 0.5 + 0.5);
                    half skinCelLit = smoothstep((half)_ShadowThreshold - feather, (half)_ShadowThreshold + feather, halfL);
                    half finalLit = lerp(skinCelLit, faceLit, isFaceZone);

                    half3 litCol = albedo * (half)_Brightness;
                    half3 shdCol = albedo * _SkinShdColor.rgb * (half)(_Brightness * 0.96);
                    finalCol = lerp(shdCol, litCol, finalLit);

                    half ndv = saturate((half)dot(N, V));
                    half rimVal = pow(1.0h - ndv, (half)_RimPower);
                    half rimStep = smoothstep((half)_RimThreshold, (half)_RimThreshold + 0.14h, rimVal);
                    finalCol += _RimColor.rgb * (rimStep * (half)_RimStrength * 0.45h);
                }
                // MODE 0 (BODY / SUIT / BATTLE HERO) & MODE 2 (ANIME HAIR)
                else
                {
                    half4 maskSample = SAMPLE_TEXTURE2D(_MaskTex, sampler_MaskTex, IN.uv);
                    half aoMask = (_MaskChannel > 0.5) ? maskSample.g : maskSample.r;

                    half halfLambert = (half)(dot(N, L) * 0.5 + 0.5);
                    half aoBias = lerp(1.0h, aoMask, (half)_MaskAOStrength);
                    half celInput = saturate(halfLambert * 0.72h + aoBias * 0.42h - 0.12h);

                    half feather = max(0.008h, (half)_ShadowFeather);
                    half litStep = smoothstep((half)_ShadowThreshold - feather, (half)_ShadowThreshold + feather, celInput);
                    half creviceStep = smoothstep((half)_CreviceThreshold - feather, (half)_CreviceThreshold + feather, celInput);

                    half3 litCol = albedo * (half)_Brightness;
                    half3 shdCol1 = albedo * _ShadowColor1.rgb * (half)_Brightness;
                    half3 shdCol2 = albedo * _ShadowColor2.rgb * (half)_Brightness;

                    half3 shadowMix = lerp(shdCol2, shdCol1, creviceStep);
                    finalCol = lerp(shadowMix, litCol, litStep);

                    float3 H = normalize(L + V);
                    half ndh = saturate((half)dot(N, H));
                    if (_ToonMode > 1.5)
                    {
                        half hairSpec = smoothstep((half)_SpecThreshold, (half)_SpecThreshold + 0.05h, ndh) * litStep * smoothstep(0.35h, 0.75h, aoMask);
                        finalCol += _SpecColor.rgb * (hairSpec * (half)_SpecStrength);
                    }
                    else
                    {
                        half specMask = (_MaskChannel > 0.5) ? lerp(0.35h, 1.35h, maskSample.b) : smoothstep(0.45h, 0.85h, aoMask);
                        half celSpec = smoothstep((half)_SpecThreshold, (half)_SpecThreshold + 0.04h, ndh) * litStep * specMask;
                        finalCol += _SpecColor.rgb * (celSpec * (half)_SpecStrength);
                    }

                    half ndv = saturate((half)dot(N, V));
                    half rimRaw = pow(1.0h - ndv, (half)_RimPower);
                    half rimStep = smoothstep((half)_RimThreshold, (half)_RimThreshold + 0.10h, rimRaw);
                    half rimLightGate = lerp(0.55h, 1.0h, halfLambert);
                    finalCol += _RimColor.rgb * (rimStep * rimLightGate * (half)_RimStrength);
                }

                #if !SHADEROPTIONS_PRE_EXPOSITION
                finalCol *= (half)GetInverseCurrentExposureMultiplier();
                #endif

                return half4(finalCol, 1.0h);
            }
            ENDHLSL
        }

        // =====================================================================
        // PASS 2: CRISP 2D ANIME INVERTED-HULL OUTLINE (AUTO-DRAWN BY HDRP)
        // =====================================================================
        Pass
        {
            Name "AnimeOutline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vertOutline
            #pragma fragment fragOutline
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _MaskTex_ST;
                float _ToonMode;
                float _MaskChannel;
                half4 _Color;
                half4 _ShadowColor1;
                half4 _ShadowColor2;
                half4 _SkinShdColor;
                float _Brightness;
                float _MaskAOStrength;
                float _ShadowThreshold;
                float _ShadowFeather;
                float _CreviceThreshold;
                float _UseCustomLight;
                float4 _CustomLightDir;
                float _MainLightInfluence;
                half4 _RimColor;
                float _RimPower;
                float _RimThreshold;
                float _RimStrength;
                half4 _SpecColor;
                float _SpecThreshold;
                float _SpecStrength;
                half4 _EyeIrisColor;
                half4 _EyeRingColor;
                half4 _EyePupilColor;
                half4 _OutlineColor;
                float _OutlineWidth;
                float _OutlineAlbedoMix;
                float4 _FaceForwardWS;
                float4 _FaceRightWS;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vertOutline(Attributes IN)
            {
                Varyings OUT;
                float3 posRWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(IN.normalOS));

                // In HDRP Camera-Relative WS, length(posRWS) is the exact distance to the camera
                float camDist = length(posRWS);
                float distScale = clamp(camDist * 0.22, 0.35, 1.65);
                float extrude = _OutlineWidth * 0.0018 * distScale;

                if (_ToonMode > 2.5 || _OutlineWidth <= 0.001)
                    extrude = 0.0;

                posRWS += normalWS * extrude;
                OUT.positionCS = TransformWorldToHClip(posRWS);

                #if defined(UNITY_REVERSED_Z)
                    OUT.positionCS.z -= 0.00015 * OUT.positionCS.w;
                #else
                    OUT.positionCS.z += 0.00015 * OUT.positionCS.w;
                #endif

                OUT.uv = IN.uv * _MainTex_ST.xy + _MainTex_ST.zw;
                return OUT;
            }

            half4 fragOutline(Varyings IN) : SV_Target
            {
                if (_ToonMode > 2.5 || _OutlineWidth <= 0.001)
                    discard;

                half3 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv).rgb * _Color.rgb;
                half3 darkAlbedo = albedo * albedo * 0.35h;
                half3 lineCol = lerp(_OutlineColor.rgb, darkAlbedo, (half)_OutlineAlbedoMix);

                #if !SHADEROPTIONS_PRE_EXPOSITION
                lineCol *= (half)GetInverseCurrentExposureMultiplier();
                #endif

                return half4(lineCol, 1.0h);
            }
            ENDHLSL
        }

        // =====================================================================
        // PASS 3: HDRP DEPTH PREPASS (ensures accurate fog, SSAO, water & VFX depth)
        // =====================================================================
        Pass
        {
            Name "DepthForwardOnly"
            Tags { "LightMode" = "DepthForwardOnly" }
            Cull Back
            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vertDepth(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            void fragDepth(Varyings IN) {}
            ENDHLSL
        }

        // =====================================================================
        // PASS 4: HDRP SHADOW CASTER
        // =====================================================================
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            Cull Back
            ZWrite On
            ZClip [_ZClip]
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vertShadow(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            void fragShadow(Varyings IN) {}
            ENDHLSL
        }
    }
}
