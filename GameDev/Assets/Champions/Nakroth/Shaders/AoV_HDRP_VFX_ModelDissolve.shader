Shader "AoV/HDRP VFX ModelDissolve"
{
    Properties
    {
        _MainTex ("Main Tex", 2D) = "white" {}
        _NoiseTex ("Noise Tex", 2D) = "gray" {}
        [HDR] _BaseColor ("Base Color", Color) = (1,1,1,1)
        [HDR] _Color ("Color", Color) = (1,1,1,1)
        [HDR] _DlvEdgeColor ("Dissolve Edge Color", Color) = (0.03, 0.9, 2.67, 1)
        _NoiseTex_Scroll ("Noise Scroll", Vector) = (1, 0.6, 0, 0)
        _Radius ("Dissolve Progress (_Radius)", Float) = -1.15
        _EdgeWidth ("Edge Width", Float) = 0.1
        _Noise_Strenght ("Noise Strength", Float) = 0.5
        _DissolveInv ("Dissolve Invert", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("Cull Mode", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "RenderPipeline" = "HDRenderPipeline" }
        Cull [_CullMode]
        ZWrite On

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

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _NoiseTex_ST;
                half4 _BaseColor;
                half4 _Color;
                half4 _DlvEdgeColor;
                float4 _NoiseTex_Scroll;
                float _Radius;
                float _EdgeWidth;
                float _Noise_Strenght;
                float _DissolveInv;
            CBUFFER_END

            inline half LinToSrgb1(half lin)
            {
                lin = max(lin, 0.0h);
                return (lin <= 0.0031308h) ? (lin * 12.92h) : (1.055h * pow(lin, 0.4166667h) - 0.055h);
            }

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
                return normalize(fallbackDir);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionRWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uvMain : TEXCOORD2;
                float2 uvNoise : TEXCOORD3;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posRWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(posRWS);
                OUT.positionRWS = posRWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uvMain = IN.uv * _MainTex_ST.xy + _MainTex_ST.zw;
                OUT.uvNoise = IN.uv * _NoiseTex_ST.xy + _NoiseTex_ST.zw + _NoiseTex_Scroll.xy * (_Time.y * 0.25);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uvMain);
                half noiseLin = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, IN.uvNoise).r;
                // Convert noise back to exact sRGB for accurate AoV _Radius dissolve timing
                half noise = LinToSrgb1(noiseLin);

                half nVal = lerp(noise, 1.0h - noise, step(0.5h, (half)_DissolveInv));
                half val = nVal * 0.65h + saturate((half)IN.uvMain.y) * 0.55h - 0.15h;
                half diff = val - (half)_Radius;
                if (diff < 0.0h)
                    discard;

                half3 nWS = normalize((half3)IN.normalWS);
                half3 vWS = (half3)GetWorldSpaceNormalizeViewDir(IN.positionRWS);
                half3 lWS = (half3)GetHdrpMainLightDir(float3(0.45, 0.78, 0.42));
                half ndl = saturate(dot(nWS, lWS)) * 0.5h + 0.55h;
                half3 col = tex.rgb * _BaseColor.rgb * _Color.rgb * ndl * 1.35h;

                // Electric cyber rim glow on hologram clone/motorcycle
                half ndv = 1.0h - saturate(dot(nWS, vWS));
                half fresnel = ndv * ndv * sqrt(ndv + 0.0001h);
                col += _DlvEdgeColor.rgb * fresnel * 0.35h;

                half edgeW = clamp((half)_EdgeWidth, 0.05h, 0.28h);
                if (diff < edgeW)
                {
                    half t = 1.0h - saturate(diff / edgeW);
                    col = lerp(col, _DlvEdgeColor.rgb * 1.4h, t);
                }

                #if !SHADEROPTIONS_PRE_EXPOSITION
                col *= (half)GetInverseCurrentExposureMultiplier();
                #endif

                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthForwardOnly"
            Tags { "LightMode" = "DepthForwardOnly" }
            Cull [_CullMode]
            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _NoiseTex_ST;
                half4 _BaseColor;
                half4 _Color;
                half4 _DlvEdgeColor;
                float4 _NoiseTex_Scroll;
                float _Radius;
                float _EdgeWidth;
                float _Noise_Strenght;
                float _DissolveInv;
            CBUFFER_END

            inline half LinToSrgb1(half lin)
            {
                lin = max(lin, 0.0h);
                return (lin <= 0.0031308h) ? (lin * 12.92h) : (1.055h * pow(lin, 0.4166667h) - 0.055h);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uvMain : TEXCOORD0;
                float2 uvNoise : TEXCOORD1;
            };

            Varyings vertDepth(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uvMain = IN.uv * _MainTex_ST.xy + _MainTex_ST.zw;
                OUT.uvNoise = IN.uv * _NoiseTex_ST.xy + _NoiseTex_ST.zw + _NoiseTex_Scroll.xy * (_Time.y * 0.25);
                return OUT;
            }

            void fragDepth(Varyings IN)
            {
                half noise = LinToSrgb1(SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, IN.uvNoise).r);
                half nVal = lerp(noise, 1.0h - noise, step(0.5h, (half)_DissolveInv));
                half val = nVal * 0.65h + saturate((half)IN.uvMain.y) * 0.55h - 0.15h;
                if (val - (half)_Radius < 0.0h)
                    discard;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            Cull [_CullMode]
            ZWrite On
            ZClip [_ZClip]
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _NoiseTex_ST;
                half4 _BaseColor;
                half4 _Color;
                half4 _DlvEdgeColor;
                float4 _NoiseTex_Scroll;
                float _Radius;
                float _EdgeWidth;
                float _Noise_Strenght;
                float _DissolveInv;
            CBUFFER_END

            inline half LinToSrgb1(half lin)
            {
                lin = max(lin, 0.0h);
                return (lin <= 0.0031308h) ? (lin * 12.92h) : (1.055h * pow(lin, 0.4166667h) - 0.055h);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uvMain : TEXCOORD0;
                float2 uvNoise : TEXCOORD1;
            };

            Varyings vertShadow(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uvMain = IN.uv * _MainTex_ST.xy + _MainTex_ST.zw;
                OUT.uvNoise = IN.uv * _NoiseTex_ST.xy + _NoiseTex_ST.zw + _NoiseTex_Scroll.xy * (_Time.y * 0.25);
                return OUT;
            }

            void fragShadow(Varyings IN)
            {
                half noise = LinToSrgb1(SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, IN.uvNoise).r);
                half nVal = lerp(noise, 1.0h - noise, step(0.5h, (half)_DissolveInv));
                half val = nVal * 0.65h + saturate((half)IN.uvMain.y) * 0.55h - 0.15h;
                if (val - (half)_Radius < 0.0h)
                    discard;
            }
            ENDHLSL
        }
    }
}
