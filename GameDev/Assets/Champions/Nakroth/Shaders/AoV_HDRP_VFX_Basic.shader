Shader "AoV/HDRP VFX Basic"
{
    Properties
    {
        _MainTex ("Main Tex", 2D) = "white" {}
        _AlphaTex ("Alpha Tex", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (1,1,1,1)
        [HDR] _TintColor ("Tint Color", Color) = (1,1,1,1)
        [HDR] _MainTexColor ("MainTex Color", Color) = (1,1,1,1)
        [HDR] _MainTex_Color ("MainTex_Color", Color) = (1,1,1,1)
        [HDR] _Color1 ("Color1", Color) = (1,1,1,1)
        _MainTex_ScrollX ("MainTex Scroll X", Float) = 0
        _MainTex_ScrollY ("MainTex Scroll Y", Float) = 0
        _Mask_ScrollX ("Mask Scroll X", Float) = 0
        _Mask_ScrollY ("Mask Scroll Y", Float) = 0
        _AlphaIntensity ("Alpha Intensity", Float) = 1
        _AlphaMulti ("Alpha Multi", Float) = 1
        _Alpha1 ("Alpha1", Float) = 1
        _Emission1 ("Emission1", Float) = 1
        _Shining ("Shining", Float) = 0
        _Brightness ("Brightness", Float) = 1
        _MMultiplier ("Multiplier", Float) = 1
        _FadeFactor ("Fade Factor", Float) = 1
        _CutOff ("CutOff", Float) = 0
        _VertexColorMix ("Vertex Color Mix", Float) = 1
        _VertexAlphaMix ("Vertex Alpha Mix", Float) = 1
        _UseAlphaTex ("Use Alpha Tex", Float) = 0
        _UseLumaAlpha ("Use Luma As Alpha", Float) = 0
        _UseTintColor ("Use Tint Color", Float) = 1
        _UseMainTexColor ("Use MainTex Color", Float) = 0
        _MainTex_Wrap ("Clamp MainTex UV", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("Cull Mode", Float) = 0
        _ZWriteMode ("ZWrite", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "HDRenderPipeline" "IgnoreProjector" = "True" }
        Blend [_SrcBlend] [_DstBlend]
        Cull [_CullMode]
        ZWrite [_ZWriteMode]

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
            TEXTURE2D(_AlphaTex);
            SAMPLER(sampler_AlphaTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _AlphaTex_ST;
                half4 _Color;
                half4 _TintColor;
                half4 _MainTexColor;
                half4 _MainTex_Color;
                half4 _Color1;
                float _MainTex_ScrollX;
                float _MainTex_ScrollY;
                float _Mask_ScrollX;
                float _Mask_ScrollY;
                float _AlphaIntensity;
                float _AlphaMulti;
                float _Alpha1;
                float _Emission1;
                float _Shining;
                float _Brightness;
                float _MMultiplier;
                float _FadeFactor;
                float _CutOff;
                float _VertexColorMix;
                float _VertexAlphaMix;
                float _UseAlphaTex;
                float _UseLumaAlpha;
                float _UseTintColor;
                float _UseMainTexColor;
                float _MainTex_Wrap;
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
                float2 uvAlpha : TEXCOORD1;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uvMain = IN.uv * _MainTex_ST.xy + _MainTex_ST.zw + float2(_MainTex_ScrollX, _MainTex_ScrollY) * _Time.y;
                OUT.uvAlpha = IN.uv * _AlphaTex_ST.xy + _AlphaTex_ST.zw + float2(_Mask_ScrollX, _Mask_ScrollY) * _Time.y;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                if (_MainTex_Wrap > 0.5)
                {
                    if (IN.uvMain.x < 0.0 || IN.uvMain.x > 1.0 || IN.uvMain.y < 0.0 || IN.uvMain.y > 1.0)
                        discard;
                }

                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uvMain);

                half linLuma = max(tex.r, max(tex.g, tex.b));
                half srgbLuma = LinToSrgb1(linLuma);
                half alpha = lerp(tex.a, srgbLuma, step(0.5h, (half)_UseLumaAlpha));

                if (_UseAlphaTex > 0.5)
                {
                    half4 aTex = SAMPLE_TEXTURE2D(_AlphaTex, sampler_AlphaTex, IN.uvAlpha);
                    half aVal = LinToSrgb1(aTex.r);
                    alpha *= max(aVal, aTex.a * 0.5h);
                }

                half isAdd = step((half)_DstBlend, 1.5h);
                half3 tintSrgb = half3(LinToSrgb1(_TintColor.r), LinToSrgb1(_TintColor.g), LinToSrgb1(_TintColor.b));
                half3 tintScaled = min(tintSrgb * 2.0h, half3(1.05h, 1.05h, 1.05h));
                half3 tintAlpha = tintScaled * tintScaled;
                half3 tintAdd = _TintColor.rgb * 3.95h;
                half3 tintRgb = lerp(half3(1, 1, 1), lerp(tintAlpha, tintAdd, isAdd), step(0.5h, (half)_UseTintColor));
                half tintA = lerp(1.0h, _TintColor.a * lerp(1.25h, 1.40h, isAdd), step(0.5h, (half)_UseTintColor));
                half4 mtCol = lerp(half4(1, 1, 1, 1), _MainTexColor * _MainTex_Color, step(0.5h, (half)_UseMainTexColor));

                half3 vCol = lerp(half3(1, 1, 1), IN.color.rgb, saturate((half)_VertexColorMix));
                half vAlpha = lerp(1.0h, IN.color.a, saturate((half)_VertexAlphaMix));

                half bright = max(0.0h, (half)_Brightness);
                half mult = max(0.0h, (half)_MMultiplier);
                half emis = max(0.0h, (half)_Emission1);

                half3 col = tex.rgb * _Color.rgb * tintRgb * mtCol.rgb * _Color1.rgb * vCol;
                // Compensate for HDRP energy-conserving lerp Bloom attenuation on thin additive cores
                col *= bright * mult * emis * lerp(1.12h, 1.82h, isAdd);

                alpha *= _Color.a * tintA * mtCol.a * vAlpha;
                alpha *= max(0.0h, (half)_AlphaIntensity) * max(0.0h, (half)_AlphaMulti) * max(0.0h, (half)_Alpha1) * max(0.0h, (half)_FadeFactor);
                alpha *= saturate(bright * 4.0h) * saturate(mult * 4.0h);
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
