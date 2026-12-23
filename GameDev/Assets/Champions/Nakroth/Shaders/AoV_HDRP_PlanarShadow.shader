Shader "AoV/HDRP PlanarShadow"
{
    Properties
    {
        _ShadowColor ("Shadow Color", Color) = (0.03, 0.05, 0.11, 0.46)
        _ShadowPlane ("Shadow Plane (nx, ny, nz, d)", Vector) = (0, 1, 0, 0)
        _ShadowLightDir ("Shadow Light Direction", Vector) = (0.50, -1.0, -0.32, 0)
        _ShadowOriginWS ("Shadow Origin WS", Vector) = (0, 0, 0, 0)
        _GroundBias ("Ground Lift Bias", Float) = 0.015
        _FalloffStrength ("Distance Falloff", Range(0, 0.35)) = 0.045
        _StencilRef ("Stencil Ref", Int) = 77
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-50"
            "RenderPipeline" = "HDRenderPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode" = "ForwardOnly" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -2

            Stencil
            {
                Ref [_StencilRef]
                Comp NotEqual
                Pass Replace
                Fail Keep
                ZFail Keep
            }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShadowColor;
                float4 _ShadowPlane;
                float4 _ShadowLightDir;
                float4 _ShadowOriginWS;
                float _GroundBias;
                float _FalloffStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float shadowDist : TEXCOORD0;
                float heightFade : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                // Convert HDRP Camera-Relative WS to Absolute WS to match AoVPlanarShadow's world-space plane & origin
                float3 posRWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 posWS = GetAbsolutePositionWS(posRWS);

                float3 planeN = normalize(_ShadowPlane.xyz);
                float planeD = _ShadowPlane.w;
                float3 lightDir = normalize(_ShadowLightDir.xyz);

                float heightAbove = dot(posWS, planeN) - planeD;

                float3 shadowWS;
                if (heightAbove >= 0.0)
                {
                    float denom = min(-0.18, dot(lightDir, planeN));
                    float t = -heightAbove / denom;
                    shadowWS = posWS + lightDir * t + planeN * _GroundBias;
                }
                else
                {
                    shadowWS = posWS + planeN * (-heightAbove + _GroundBias);
                }

                float3 originOnPlane = _ShadowOriginWS.xyz;
                OUT.shadowDist = length(shadowWS - originOnPlane);
                OUT.heightFade = saturate(1.0 - max(0.0, heightAbove - 2.4) * 0.14);

                float3 shadowRWS = GetCameraRelativePositionWS(shadowWS);
                OUT.positionCS = TransformWorldToHClip(shadowRWS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half falloff = saturate(1.0h - (half)IN.shadowDist * (half)_FalloffStrength);
                half4 col = _ShadowColor;
                col.a *= falloff * (half)IN.heightFade;
                if (col.a <= 0.004h)
                    discard;

                #if !SHADEROPTIONS_PRE_EXPOSITION
                col.rgb *= (half)GetInverseCurrentExposureMultiplier();
                #endif

                return col;
            }
            ENDHLSL
        }
    }
}
