Shader "AoV/HDRP VFX Dissolve"
{
    Properties
    {
        _MainTex ("Main Tex", 2D) = "white" {}
        _DissTex ("Dissolve Tex", 2D) = "white" {}
        _NoiseTex ("Noise Tex", 2D) = "gray" {}
        [HDR] _Color ("Color", Color) = (1,1,1,1)
        [HDR] _TintColor ("Tint Color", Color) = (1,1,1,1)
        [HDR] _MainTex_Color ("MainTex Color", Color) = (1,1,1,1)
        [HDR] _DlvEdgeColor ("Dissolve Edge Color", Color) = (0,0.9,2.5,1)
        _MainTex_Scroll ("MainTex Scroll", Vector) = (0,0,0,0)
        _DissTex_Scroll ("DissTex Scroll", Vector) = (0,0,0,0)
        _NoiseTex_Scroll ("NoiseTex Scroll", Vector) = (0,0,0,0)
        _Noise_Strenght ("Noise Strength", Float) = 0
        _Radius ("Dissolve Progress (_Radius)", Float) = 0
        _EdgeWidth ("Edge Width", Float) = 0.05
        _MMultiplier ("Multiplier", Float) = 1
        _AlphaIntensity ("Alpha Intensity", Float) = 1
        _Shining ("Shining", Float) = 0
        _UseDissTex ("Use Dissolve Tex", Float) = 1
        _UseNoiseTex ("Use Noise Tex", Float) = 0
        _UseLumaAlpha ("Use Luma As Alpha", Float) = 0
        _MainTex_Wrap ("Clamp MainTex UV", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 1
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
            TEXTURE2D(_DissTex);
            SAMPLER(sampler_DissTex);
            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _DissTex_ST;
                float4 _NoiseTex_ST;
                half4 _Color;
                half4 _TintColor;
                half4 _MainTex_Color;
                half4 _DlvEdgeColor;
                float4 _MainTex_Scroll;
                float4 _DissTex_Scroll;
                float4 _NoiseTex_Scroll;
                float _Noise_Strenght;
                float _Radius;
                float _EdgeWidth;
                float _MMultiplier;
                float _AlphaIntensity;
                float _Shining;
                float _UseDissTex;
                float _UseNoiseTex;
                float _UseLumaAlpha;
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
                float2 uvDiss : TEXCOORD1;
                float2 uvNoise : TEXCOORD2;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uvMain = IN.uv * _MainTex_ST.xy + _MainTex_ST.zw + _MainTex_Scroll.xy * (0.02 * _Time.y);
                OUT.uvDiss = IN.uv * _DissTex_ST.xy + _DissTex_ST.zw + _DissTex_Scroll.xy * (0.02 * _Time.y);
                OUT.uvNoise = IN.uv * _NoiseTex_ST.xy + _NoiseTex_ST.zw + _NoiseTex_Scroll.xy * (0.02 * _Time.y);
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 uvMain = IN.uvMain;
                if (_UseNoiseTex > 0.5)
                {
                    half2 nRaw = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, IN.uvNoise).rg;
                    half2 n = half2(LinToSrgb1(nRaw.x), LinToSrgb1(nRaw.y)) * 2.0h - 1.0h;
                    uvMain += n * (_Noise_Strenght * 0.06);
                }

                if (_MainTex_Wrap > 0.5)
                {
                    if (uvMain.x < 0.0 || uvMain.x > 1.0 || uvMain.y < 0.0 || uvMain.y > 1.0)
                        discard;
                }

                half4 mainTex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uvMain);
                half linLuma = max(mainTex.r, max(mainTex.g, mainTex.b));
                half srgbLuma = LinToSrgb1(linLuma);
                half alpha = lerp(mainTex.a, srgbLuma, step(0.5h, (half)_UseLumaAlpha));

                half isAdd = step((half)_DstBlend, 1.5h);
                half mult = max(0.0h, (half)_MMultiplier);
                half3 col = mainTex.rgb * _Color.rgb * _MainTex_Color.rgb * _TintColor.rgb * IN.color.rgb * mult * lerp(1.18h, 2.20h, isAdd);
                alpha *= _Color.a * _MainTex_Color.a * _TintColor.a * IN.color.a * max(0.0h, (half)_AlphaIntensity) * saturate(mult * 4.0h) * lerp(1.18h, 1.35h, isAdd);

                if (_UseDissTex > 0.5)
                {
                    // Convert _DissTex back to exact sRGB before comparing with AoV's _Radius
                    half dissLin = SAMPLE_TEXTURE2D(_DissTex, sampler_DissTex, IN.uvDiss).r;
                    half diss = LinToSrgb1(dissLin);
                    half thresh = (half)_Radius;
                    half edge = (_EdgeWidth > 1.0) ? (1.0h / (half)_EdgeWidth) : clamp((half)_EdgeWidth, 0.04h, 0.25h);

                    half mask = (thresh <= 0.001h) ? 1.0h : smoothstep(thresh - edge * 0.5h, thresh + edge * 0.5h, diss);
                    mask *= saturate((1.02h - thresh) * 16.0h);

                    half edgeBand = smoothstep(thresh - edge, thresh, diss) * (1.0h - smoothstep(thresh, thresh + edge, diss));
                    col += _DlvEdgeColor.rgb * edgeBand * _DlvEdgeColor.a * lerp(2.0h, 2.8h, isAdd) * step(0.01h, thresh);
                    alpha *= mask;
                }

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
