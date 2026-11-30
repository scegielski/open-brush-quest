// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

Shader "Hidden/OpenBrush/SkaterOcclusion"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite On
        ZTest LEqual

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        float4x4 _SkaterMaskEyeMatrix;
        struct Attributes
        {
            float4 positionOS : POSITION;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            UNITY_VERTEX_OUTPUT_STEREO
        };
        Varyings Vert(Attributes input)
        {
            UNITY_SETUP_INSTANCE_ID(input);
            Varyings output = (Varyings)0;
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
#if defined(SKATER_EXPLICIT_EYE)
            output.positionCS = mul(_SkaterMaskEyeMatrix, float4(TransformObjectToWorld(input.positionOS.xyz), 1));
#else
            output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
#endif
            return output;
        }
        half4 Black(Varyings input) : SV_Target { return 0; }
        half4 White(Varyings input) : SV_Target { return 1; }
        ENDHLSL

        // Record the nearest skater depth before drawing the track onto the mask.
        Pass
        {
            Name "SkaterDepth"
            Stencil { Ref 1 ReadMask 1 WriteMask 1 Comp Always Pass Replace }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Black
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ SKATER_EXPLICIT_EYE
            ENDHLSL
        }
        Pass
        {
            Name "ShowXRay"
            Stencil { Ref 1 ReadMask 1 Comp Equal }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment White
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ SKATER_EXPLICIT_EYE
            ENDHLSL
        }
        Pass
        {
            Name "HideXRay"
            Stencil { Ref 1 ReadMask 1 Comp Equal }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Black
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ SKATER_EXPLICIT_EYE
            ENDHLSL
        }
    }
}
