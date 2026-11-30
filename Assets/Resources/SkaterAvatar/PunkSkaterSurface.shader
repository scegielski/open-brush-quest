Shader "OpenBrush/Skater/PunkSurface"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0,1)) = 0
        _VertexColors ("Vertex colors", Float) = 0
        [HideInInspector] _SkaterZWrite ("Depth write", Float) = 1
        [HideInInspector] _SkaterZTest ("Depth test", Float) = 4
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_MainTex);
        SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            float4 _MainTex_ST;
            half _Cutoff;
            half _VertexColors;
            float4x4 _SkaterLeftMaskVP;
            float4x4 _SkaterRightMaskVP;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite [_SkaterZWrite]
            ZTest [_SkaterZTest]
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ SKATER_XRAY
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Assets/Shaders/MainLightShadows.hlsl"

            TEXTURE2D(_SkaterLeftMask);
            TEXTURE2D(_SkaterRightMask);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half3 color : COLOR;
                float3 positionWS : TEXCOORD2;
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
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.color = lerp(half3(1, 1, 1), input.color.rgb, _VertexColors);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * _Color;
                clip(color.a - _Cutoff);
                half3 normal = NormalizeNormalPerPixel(input.normalWS);
#if defined(SKATER_XRAY)
                half light = 0.60h + 0.40h * saturate(dot(normal, half3(0.42h, 0.85h, -0.32h)));
                bool rightEye = false;
#if defined(USING_STEREO_MATRICES)
                rightEye = unity_StereoEyeIndex != 0;
#endif
                float4 world = float4(input.positionWS, 1);
                float4 maskPosition = rightEye ? mul(_SkaterRightMaskVP, world) : mul(_SkaterLeftMaskVP, world);
                float2 maskUv = maskPosition.xy / maskPosition.w * 0.5 + 0.5;
#if UNITY_UV_STARTS_AT_TOP
                maskUv.y = 1.0 - maskUv.y;
#endif
                clip(min(maskUv, 1.0 - maskUv));
                half mask = rightEye ? SAMPLE_TEXTURE2D(_SkaterRightMask, sampler_PointClamp, maskUv).r
                    : SAMPLE_TEXTURE2D(_SkaterLeftMask, sampler_PointClamp, maskUv).r;
                clip(mask - 0.5h);
                return half4(half3(0.23h, 0.82h, 1.0h) * light, 0.55h);
#else
                Light mainLight = GetOpenBrushMainLight(input.positionWS);
                half incidence = saturate(dot(normal, mainLight.direction));
                half3 direct = mainLight.color * (0.40h * incidence * mainLight.distanceAttenuation *
                    mainLight.shadowAttenuation);
                half3 fill = 1.20h * OpenBrushAmbientLight() + 0.40h * OpenBrushDiffuseFill(input.positionWS, normal);
                return half4(color.rgb * input.color * (fill + direct), 1.0h);
#endif
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            Cull Off
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            ShadowVaryings ShadowVert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                ShadowVaryings output;
                output.positionCS = GetShadowPositionHClip(input);
                output.uv = TRANSFORM_TEX(input.texcoord, _MainTex);
                return output;
            }

            half4 ShadowFrag(ShadowVaryings input) : SV_Target
            {
                if (_Cutoff > 0.0h)
                    clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).a * _Color.a - _Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }
}
