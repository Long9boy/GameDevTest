Shader "AoV/HDRP VFX DualScroll"
{
    Properties
    {
        _MainTex1 ("Main Tex 1", 2D) = "white" {}
        _MainTex2 ("Main Tex 2", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (1,1,1,1)
        [HDR] _MainTex_Color ("MainTex Color", Color) = (1,1,1,1)
        [HDR] _TintColor ("Tint Color", Color) = (1,1,1,1)
        _ScrollX ("Scroll1 X", Float) = 0
        _ScrollY ("Scroll1 Y", Float) = 0
        _Scroll2X ("Scroll2 X", Float) = 0
        _Scroll2Y ("Scroll2 Y", Float) = 0
        _MainTex_Scroll ("MainTex Scroll", Vector) = (0,0,0,0)
        _MMultiplier ("Multiplier", Float) = 1
        _AlphaIntensity ("Alpha Intensity", Float) = 1
        _Shining ("Shining", Float) = 0
        _UseTex2 ("Use MainTex2", Float) = 1
        _UseLumaAlpha ("Use Luma As Alpha", Float) = 0
        _UseLumaAlpha2 ("Use Luma As Alpha 2", Float) = 0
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

            TEXTURE2D(_MainTex1);
            SAMPLER(sampler_MainTex1);
            TEXTURE2D(_MainTex2);
            SAMPLER(sampler_MainTex2);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex1_ST;
                float4 _MainTex2_ST;
                half4 _Color;
                half4 _MainTex_Color;
                half4 _TintColor;
                float _ScrollX;
                float _ScrollY;
                float _Scroll2X;
                float _Scroll2Y;
                float4 _MainTex_Scroll;
                float _MMultiplier;
                float _AlphaIntensity;
                float _Shining;
                float _UseTex2;
                float _UseLumaAlpha;
                float _UseLumaAlpha2;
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
                float2 uv1 : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                float2 s1 = float2(_ScrollX, _ScrollY) * 0.02 + _MainTex_Scroll.xy * 0.02;
                float2 s2 = float2(_Scroll2X, _Scroll2Y) * 0.02;
                OUT.uv1 = IN.uv * _MainTex1_ST.xy + _MainTex1_ST.zw + s1 * _Time.y;
                OUT.uv2 = IN.uv * _MainTex2_ST.xy + _MainTex2_ST.zw + s2 * _Time.y;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 t1 = SAMPLE_TEXTURE2D(_MainTex1, sampler_MainTex1, IN.uv1);
                half luma1 = LinToSrgb1(max(t1.r, max(t1.g, t1.b)));
                half alpha = lerp(t1.a, luma1, step(0.5h, (half)_UseLumaAlpha));
                half3 col = t1.rgb;

                if (_UseTex2 > 0.5)
                {
                    half4 t2 = SAMPLE_TEXTURE2D(_MainTex2, sampler_MainTex2, IN.uv2);
                    half luma2 = LinToSrgb1(max(t2.r, max(t2.g, t2.b)));
                    col *= t2.rgb * 1.4h;
                    alpha *= lerp(t2.a, luma2, step(0.5h, (half)_UseLumaAlpha2));
                }

                half isAdd = step((half)_DstBlend, 1.5h);
                half3 baseTint = (max(_Color.r, max(_Color.g, _Color.b)) > 0.01h) ? _Color.rgb : half3(1, 1, 1);
                half mult = max(0.0h, (half)_MMultiplier);
                // Compensate for HDRP energy-conserving lerp Bloom on scrolling energy ribbons
                col *= baseTint * _MainTex_Color.rgb * IN.color.rgb * mult * lerp(1.20h, 2.25h, isAdd);
                alpha *= _Color.a * _MainTex_Color.a * IN.color.a * max(0.0h, (half)_AlphaIntensity) * saturate(mult * 4.0h) * lerp(1.22h, 1.35h, isAdd);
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
