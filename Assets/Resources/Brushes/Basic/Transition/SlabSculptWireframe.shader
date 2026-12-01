// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

Shader "OpenBrush/SlabSculptWireframe"
{
    Properties
    {
        _Color ("Wire Color", Color) = (0.04, 0.8, 0.92, 0.9)
        [HideInInspector] _Columns ("Grid Columns", Integer) = 1
        [HideInInspector] _TopVertexCount ("Top Vertex Count", Integer) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Blend One OneMinusSrcAlpha
        Cull Back
        ZWrite Off
        ZTest LEqual
        Offset -1, -1

        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            uint _Columns;
            uint _TopVertexCount;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                uint vertexId : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 grid : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                // The top grid comes first and has its own vertices, including the closing seam.
                // Move the separately indexed walls, bottom and coping outside the clip volume.
                output.positionCS = float4(2, 2, 0, 1);
                if (input.vertexId < _TopVertexCount)
                {
                    uint row = input.vertexId / _Columns;
                    uint column = input.vertexId - row * _Columns;
                    output.grid = float2(column, row);
                    output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                }
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                // In each grid cell the diagonal joins (column + 1, row) to (column, row + 1).
                float3 grid = float3(input.grid, input.grid.x + input.grid.y);
                float3 pixel = max(fwidth(grid), 1e-5);
                float3 distancePixels = abs(frac(grid + 0.5) - 0.5) / pixel;
                float3 lines = (1.0 - smoothstep(0.15, 0.95, distancePixels)) *
                    (1.0 - smoothstep(0.4, 0.85, pixel));
                half alpha = max(max(lines.x, lines.y), lines.z) * _Color.a;
                return half4(_Color.rgb * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
