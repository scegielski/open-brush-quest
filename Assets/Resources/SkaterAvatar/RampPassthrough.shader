// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

Shader "OpenBrush/Skater/RampPassthrough"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry-10" "RenderType"="Opaque" }
        Cull Off
        ZWrite On
        ZTest LEqual

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            half3 normalWS : TEXCOORD1;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings Vert(Attributes input)
        {
            UNITY_SETUP_INSTANCE_ID(input);
            Varyings output = (Varyings)0;
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
            output.positionCS = positions.positionCS;
            output.positionWS = positions.positionWS;
            output.normalWS = TransformObjectToWorldNormal(input.normalOS);
            return output;
        }

        half4 ClearToPassthrough(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            return 0;
        }
        ENDHLSL

        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One Zero

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment CompositeShadow
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS

            #include "Assets/Shaders/MainLightShadows.hlsl"

            half4 CompositeShadow(Varyings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half shadow = 1.0h - GetOpenBrushMainLight(input.positionWS).shadowAttenuation;
                UNITY_BRANCH
                if (shadow <= 0.0h)
                    return 0;
                half3 normal = NormalizeNormalPerPixel(input.normalWS) * IS_FRONT_VFACE(facing, 1.0h, -1.0h);
                half3 fill = OpenBrushAmbientLight() + OpenBrushDiffuseFill(input.positionWS, normal);
                half opacity = shadow * (1.0h - saturate(Luminance(fill)));
                // Premultiplied black reveals the camera picture in proportion to the fill.
                return half4(0, 0, 0, opacity);
            }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment ClearToPassthrough
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
}
