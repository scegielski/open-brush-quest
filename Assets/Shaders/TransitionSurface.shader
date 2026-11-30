// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

Shader "Brush/TransitionSurface"
{
    Properties
    {
        _MainTex ("Concrete diffuse", 2D) = "white" {}
        [Normal] _BumpMap ("Concrete normal", 2D) = "bump" {}
        _BumpScale ("Concrete normal strength", Range(0, 16)) = 12
        _RoughnessMap ("Concrete roughness", 2D) = "white" {}
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Cull Off

        Pass
        {
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/MainLightShadows.hlsl"
            #include_with_pragmas "Packages/com.icosa.open-brush-unity-tools/Runtime/Shaders/0_Subgraphs/OpenBrushSelection.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_RoughnessMap);
            SAMPLER(sampler_RoughnessMap);
            TEXTURECUBE(_CapturedEnvironment);
            SAMPLER(sampler_CapturedEnvironment);
            TEXTURECUBE(_CapturedDiffuseEnvironment);
            SAMPLER(sampler_CapturedDiffuseEnvironment);
            half _CapturedEnvironmentWeight;
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half _BumpScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half3 normalOS : NORMAL;
                half4 tangentOS : TANGENT;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 surface : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half fog : TEXCOORD2;
                half4 tangentWS : TEXCOORD3;
                float3 positionWS : TEXCOORD4;
                half3 surface : TEXCOORD5;
                nointerpolation half4 tileColor : TEXCOORD6;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.tangentWS = half4(TransformObjectToWorldDir(input.tangentOS.xyz),
                    input.tangentOS.w * GetOddNegativeScale());
                output.fog = ComputeFogFactor(output.positionCS.z);
                output.color = input.color;
                output.uv = input.uv;
                output.surface = input.surface.xyz;
                // A negative repeat identifies vertices carrying per-stroke tile settings.
                // The +1 encoding leaves zero available for the original tint.
                output.tileColor = 0.0h;
                if (input.surface.z < 0.0 && input.surface.w >= 1.0)
                {
                    uint rgb = (uint)input.surface.w - 1u;
                    output.tileColor = half4((rgb >> 16) & 255u, (rgb >> 8) & 255u, rgb & 255u, 255u) / 255.0h;
                }
                return output;
            }

            half Joint(float distance, float halfWidth, float footprint)
            {
                float antialias = max(footprint * 0.5, 0.001);
                float joint = 1.0 - smoothstep(halfWidth - antialias, halfWidth + antialias, distance);
                return lerp(joint, 2.0 * halfWidth, saturate(footprint - 0.5));
            }

            void AccumulateLight(Light light, half3 normal, half3 view, half glossPower, half specularStrength,
                inout half3 diffuse, inout half3 specular)
            {
                half3 radiance = light.color * (light.distanceAttenuation * light.shadowAttenuation);
                half incidence = dot(normal, light.direction);
                diffuse += radiance * saturate((incidence + 0.15h) / 1.15h);
                half3 halfDirection = SafeNormalize(light.direction + view);
                half gloss = pow(saturate(dot(normal, halfDirection)), glossPower);
                specular += radiance * gloss * specularStrength * saturate(incidence);
            }

            void SurfaceLighting(float3 positionWS, half3 normal, half3 view, half glossPower, half strength,
                out half3 diffuse, out half3 specular)
            {
                diffuse = 0.0h;
                specular = 0.0h;
                AccumulateLight(GetOpenBrushMainLight(positionWS), normal, view, glossPower, strength, diffuse, specular);
                #if defined(_ADDITIONAL_LIGHTS)
                    uint lightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(lightCount)
                        AccumulateLight(GetAdditionalLight(lightIndex, positionWS),
                            normal, view, glossPower, strength, diffuse, specular);
                    LIGHT_LOOP_END
                #endif
            }

            half3 SteelEnvironmentReflection(half3 directionWS, float3 positionWS)
            {
                const half roughness = 0.18h;
                half coverage = 0.0h;
                half3 reflection = 0.0h;
                half captureWeight = saturate(_CapturedEnvironmentWeight);
                UNITY_BRANCH
                if (captureWeight > 0.0h)
                {
                    half mip = PerceptualRoughnessToMipmapLevel(roughness);
                    half4 captured = SAMPLE_TEXTURECUBE_LOD(_CapturedEnvironment, sampler_CapturedEnvironment,
                        directionWS, mip);
                    coverage = saturate(captured.a) * captureWeight;
                    half3 radiance = captured.rgb / max(captured.a, 0.0001h);
#ifdef UNITY_COLORSPACE_GAMMA
                    radiance = LinearToSRGB(radiance);
#endif
                    reflection = radiance * coverage;
                }
                UNITY_BRANCH
                if (coverage < 1.0h)
                    reflection += GlossyEnvironmentReflection(directionWS, positionWS, roughness, 1.0h) *
                        (1.0h - coverage);
                return reflection;
            }

            half3 CapturedConcreteLightGain(half3 normalWS)
            {
                half captureWeight = saturate(_CapturedEnvironmentWeight);
                UNITY_BRANCH
                if (captureWeight <= 0.0h)
                    return 1.0h;

                // The captured diffuse map is already cosine-convolved in linear space.
                half4 irradiance = SAMPLE_TEXTURECUBE_LOD(_CapturedDiffuseEnvironment, sampler_CapturedDiffuseEnvironment,
                    normalWS, 0);
                half3 radiance = irradiance.rgb / max(irradiance.a, 0.0001h);
                half3 gain = clamp(1.0h + 0.45h * (radiance - 0.35h), 0.85h, 1.25h);
                gain = lerp(1.0h, gain, saturate(irradiance.a) * captureWeight);
#ifdef UNITY_COLORSPACE_GAMMA
                // A relative light gain uses the gamma exponent without the sRGB offset.
                gain = LinearToGamma22(gain);
#endif
                return gain;
            }

            half4 FinishSurfaceColor(half3 color, half fog)
            {
                // The selection canvas uses the same per-eye emission as the stock brush shaders.
                float3 highlighted;
                AddSelectionEmission_float(color, highlighted);
                return half4(MixFog(highlighted, fog), 1.0h);
            }

            half4 Frag(Varyings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                // The app's default mid-grey preserves the material's original tone.
                half3 tint = lerp(0.25h, 1.75h, input.color.rgb);
                // Some pixel quads straddle the tile band. Capture gradients before branching so
                // the concrete maps and procedural joints retain the correct mip and edge coverage.
                float2 uvDx = ddx(input.uv);
                float2 uvDy = ddy(input.uv);
                UNITY_BRANCH
                if (input.surface.z > 0.5h)
                {
                    half3 normal = NormalizeNormalPerPixel(input.normalWS) * IS_FRONT_VFACE(facing, 1.0h, -1.0h);
                    half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                    half3 reflection = SteelEnvironmentReflection(reflect(-view, normal), input.positionWS);
                    half3 unused, highlights;
                    SurfaceLighting(input.positionWS, normal, view, 96.0h, 0.95h, unused, highlights);
                    half3 environmentLight = (half3(0.10h, 0.11h, 0.13h) + reflection * half3(0.92h, 0.95h, 1.0h)) *
                        (2.0h * OpenBrushAmbientLight());
                    half3 steel = environmentLight + highlights;
                    return FinishSurfaceColor(steel * tint, input.fog);
                }
                bool deck = input.surface.x > 0.5h;
                bool coping = !deck && input.uv.y < 0.0;
                // UVs describe a 3 m repeat. Whole multiples keep grout and coping joints continuous on closed loops.
                bool tileBand = !deck && !coping && input.surface.y < 0.5h && input.uv.y * 60.0 < 3.0;
                half2 slope;
                half glossPower;
                half specularStrength;
                half3 color;
                UNITY_BRANCH
                if (tileBand)
                {
                    float repeat = input.surface.z < 0.0h ? -input.surface.z : 60.0;
                    float2 tileOffset = frac(input.uv * repeat + 0.5) - 0.5;
                    float2 tileDistance = abs(tileOffset);
                    float2 footprint = (abs(uvDx) + abs(uvDy)) * repeat;
                    half grout = max(Joint(tileDistance.x, 0.032, footprint.x),
                        Joint(tileDistance.y, 0.032, footprint.y));
                    // Grout mutes the bevel and direct specular together.
                    half glaze = 1.0h - grout;
                    float2 bevel = smoothstep(0.032, 0.058, tileDistance) *
                        (1.0 - smoothstep(0.058, 0.13, tileDistance));
                    half bevelVisibility = saturate(1.0 - 3.0 * max(footprint.x, footprint.y));
                    slope = -sign(tileOffset) * bevel * (0.52h * glaze * bevelVisibility);
                    glossPower = 50.0h;
                    specularStrength = 0.85h * glaze;
                    half3 glazeColor = lerp(half3(0.62h, 0.78h, 0.88h) * tint, input.tileColor.rgb, input.tileColor.a);
                    color = lerp(glazeColor, half3(0.43h, 0.49h, 0.52h), grout);
                }
                else
                {
                    float2 concreteUV = TRANSFORM_TEX(input.uv, _MainTex);
                    float2 concreteDx = uvDx * _MainTex_ST.xy;
                    float2 concreteDy = uvDy * _MainTex_ST.xy;
                    slope = UnpackNormalScale(
                        SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, concreteUV, concreteDx, concreteDy),
                        _BumpScale).xy;
                    slope *= coping ? 0.55h : 1.0h;
                    half roughness = SAMPLE_TEXTURE2D_GRAD(_RoughnessMap, sampler_RoughnessMap,
                        concreteUV, concreteDx, concreteDy).r;
                    glossPower = lerp(32.0h, 4.0h, roughness);
                    specularStrength = 0.15h * (1.0h - roughness);
                    half3 concrete = SAMPLE_TEXTURE2D_GRAD(_MainTex, sampler_MainTex,
                        concreteUV, concreteDx, concreteDy).rgb;
                    UNITY_BRANCH
                    if (coping)
                    {
                        float jointDistance = abs(frac(input.uv.x * 6.0 + 0.5) - 0.5);
                        float jointFootprint = (abs(uvDx.x) + abs(uvDy.x)) * 6.0;
                        half joint = Joint(jointDistance, 0.004, jointFootprint);
                        color = lerp(concrete * 0.68h * tint, half3(0.60h, 0.58h, 0.53h), joint * 0.72h);
                    }
                    else if (deck)
                        color = tint * (concrete * 0.87h + 0.10h);
                    else if (input.surface.y > 1.5h)
                        color = half3(0.67h, 0.64h, 0.58h) * (0.86h + 0.14h * concrete.r);
                    else
                        color = tint * concrete;
                }

                half3 baseNormal = NormalizeNormalPerPixel(input.normalWS);
                half3 tangent = SafeNormalize(input.tangentWS.xyz -
                    baseNormal * dot(input.tangentWS.xyz, baseNormal));
                half3 bitangent = cross(baseNormal, tangent) * input.tangentWS.w;
                // Bring out shallow pits after mip filtering while limiting the steepest slopes to 45 degrees.
                // The final normalization cancels the common scale on all three normal components.
                half perpendicular = sqrt(1.0h + dot(slope, slope));
                half3 normal = NormalizeNormalPerPixel(
                    tangent * slope.x + bitangent * slope.y + baseNormal * perpendicular) *
                    IS_FRONT_VFACE(facing, 1.0h, -1.0h);
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half3 diffuse, specular;
                SurfaceLighting(input.positionWS, normal, view, glossPower, specularStrength, diffuse, specular);

                // Compress bright direct light smoothly to preserve contrast in the normal map.
                half peak = Max3(diffuse.r, diffuse.g, diffuse.b);
                half3 lighting = 0.76h * OpenBrushAmbientLight() + diffuse * (0.85h / (0.75h + peak));
                UNITY_BRANCH
                if (!tileBand && !coping)
                    lighting *= CapturedConcreteLightGain(normal);
                return FinishSurfaceColor(color * lighting + specular, input.fog);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half _BumpScale;
            CBUFFER_END
            ENDHLSL
        }
    }
}
