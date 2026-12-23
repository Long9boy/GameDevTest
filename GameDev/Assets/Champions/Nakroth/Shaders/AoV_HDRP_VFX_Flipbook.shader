Shader "AoV/HDRP VFX Flipbook"
{
    Properties
    {
        _MainTex ("Sprite Sheet Tex", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (1,1,1,1)
        [HDR] _Color1 ("Tint Color 1", Color) = (1,1,1,1)
        _tex1_st ("Grid (Cols, Rows, 0, 0)", Vector) = (1, 8, 0, 0)
        _TileCycles ("Tile Cycles", Float) = 1
        _TileOffset ("Tile Offset (0..1)", Float) = 0
        _TexPower ("Tex Power", Float) = 1
        _Alpha1 ("Alpha 1", Float) = 1
        _Emission1 ("Emission 1", Float) = 1
        _MainTex_Wrap ("Clamp Cell UV", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 10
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

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _Color1;
                float4 _tex1_st;
                float _TileCycles;
                float _TileOffset;
                float _TexPower;
                float _Alpha1;
                float _Emission1;
                float _MainTex_Wrap;
                float _DstBlend;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 cellUV = IN.uv * _MainTex_ST.xy + _MainTex_ST.zw;

                if (_MainTex_Wrap > 0.5)
                {
                    if (cellUV.x < 0.0 || cellUV.x > 1.0 || cellUV.y < 0.0 || cellUV.y > 1.0)
                        discard;
                }
                else
                {
                    cellUV = frac(cellUV);
                }

                float cols = max(1.0, floor(_tex1_st.x + 0.5));
                float rows = max(1.0, floor(_tex1_st.y + 0.5));
                float totalFrames = cols * rows;

                float progress = saturate(_TileOffset * max(0.001, _TileCycles));
                float frameIdx = min(totalFrames - 1.0, floor(progress * totalFrames));
                float rowFromTop = floor(frameIdx / cols);
                float col = frameIdx - rowFromTop * cols;
                float rowFromBottom = (rows - 1.0) - rowFromTop;

                float2 atlasUV;
                atlasUV.x = (col + cellUV.x) / cols;
                atlasUV.y = (rowFromBottom + cellUV.y) / rows;

                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, atlasUV);
                half3 rgb = pow(max(tex.rgb, half3(0.0001h, 0.0001h, 0.0001h)), max(0.1h, (half)_TexPower));

                // Preserve crisp anime art colors on Alpha Blend; boost HDR punch on Additive for HDRP lerp Bloom
                half isAdd = step((half)_DstBlend, 1.5h);
                rgb *= _Color.rgb * _Color1.rgb * IN.color.rgb * max(0.0h, (half)_Emission1) * lerp(1.20h, 2.30h, isAdd);

                half alpha = saturate(tex.a * _Color.a * IN.color.a * max(0.0h, (half)_Alpha1) * lerp(1.18h, 1.25h, isAdd));
                if (alpha <= 0.004h)
                    discard;

                #if !SHADEROPTIONS_PRE_EXPOSITION
                rgb *= (half)GetInverseCurrentExposureMultiplier();
                #endif

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
