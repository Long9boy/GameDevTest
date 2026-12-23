Shader "AoV/HDRP VFX FXMask"
{
    Properties
    {
        _MainTex ("Main Tex", 2D) = "white" {}
        _FXTex ("FX Dissolve/Mask Tex", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (1,1,1,1)
        [HDR] _TintColor ("Tint Color", Color) = (1,1,1,1)
        _AlphaIntensity ("Alpha Intensity", Float) = 1
        _AlphaMulti ("Alpha Multi", Float) = 1
        _Shining ("Dissolve Threshold (_Shining)", Float) = 0
        _EdgeWidth ("Dissolve Sharpness (_EdgeWidth)", Float) = 10
        _FadeFactor ("Fade Factor", Float) = 1
        _VertexColorMix ("Vertex Color Mix", Float) = 1
        _VertexAlphaMix ("Vertex Alpha Mix", Float) = 1
        _UseFXTex ("Use FX Tex", Float) = 1
        _UseLumaAlpha ("Use Luma As Alpha", Float) = 0
        _DarkEdge ("Dark Comic Edge", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 10
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("Cull Mode", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "HDRenderPipeline" "IgnoreProjector" = "True" }
        Blend [_SrcBlend] [_DstBlend]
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

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_FXTex);
            SAMPLER(sampler_FXTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _FXTex_ST;
                half4 _Color;
                half4 _TintColor;
                float _AlphaIntensity;
                float _AlphaMulti;
                float _Shining;
                float _EdgeWidth;
                float _FadeFactor;
                float _VertexColorMix;
                float _VertexAlphaMix;
                float _UseFXTex;
                float _UseLumaAlpha;
                float _DarkEdge;
                float _DstBlend;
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
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uvMain : TEXCOORD0;
                float2 uvFX : TEXCOORD1;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uvMain = IN.uv * _MainTex_ST.xy + _MainTex_ST.zw;
                OUT.uvFX = IN.uv * _FXTex_ST.xy + _FXTex_ST.zw;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 mainTex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uvMain);
                half linLuma = max(mainTex.r, max(mainTex.g, mainTex.b));
                half srgbLuma = LinToSrgb1(linLuma);
                half alpha = lerp(mainTex.a, srgbLuma, step(0.5h, (half)_UseLumaAlpha));
                half3 col = mainTex.rgb;

                half fxDiff = 1.0h;
                if (_UseFXTex > 0.5)
                {
                    half4 fxTex = SAMPLE_TEXTURE2D(_FXTex, sampler_FXTex, IN.uvFX);
                    half fxLin = max(fxTex.r, max(fxTex.g, fxTex.b));
                    half fxVal = LinToSrgb1(fxLin);
                    fxDiff = fxVal - (half)_Shining;
                    half sharpness = max(1.0h, (half)_EdgeWidth);
                    half dissolveMask = saturate(fxDiff * sharpness);
                    alpha *= dissolveMask;
                }
                else
                {
                    half dissolveMask = saturate((1.0h - (half)_Shining) * max(1.0h, (half)_EdgeWidth));
                    alpha *= dissolveMask;
                }

                half3 vCol = lerp(half3(1, 1, 1), IN.color.rgb, saturate((half)_VertexColorMix));
                half vAlpha = lerp(1.0h, IN.color.a, saturate((half)_VertexAlphaMix));

                half isAdd = step((half)_DstBlend, 1.5h);
                // Compensate for HDRP energy-conserving lerp Bloom while keeping comic dark-edge alpha blend crisp
                col *= _Color.rgb * _TintColor.rgb * vCol * lerp(1.18h, 2.25h, isAdd);

                if (_DarkEdge > 0.5)
                {
                    half edgeInner = smoothstep(0.015h, 0.14h, fxDiff);
                    col *= lerp(0.06h, 1.0h, edgeInner);
                }

                alpha *= _Color.a * _TintColor.a * vAlpha * max(0.0h, (half)_AlphaIntensity) * max(0.0h, (half)_AlphaMulti) * max(0.0h, (half)_FadeFactor) * lerp(1.20h, 1.35h, isAdd);
                alpha = saturate(alpha);

                if (alpha <= 0.002h)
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
