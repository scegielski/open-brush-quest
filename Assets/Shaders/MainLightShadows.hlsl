#ifndef OPEN_BRUSH_MAIN_LIGHT_SHADOWS
#define OPEN_BRUSH_MAIN_LIGHT_SHADOWS

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

Light GetOpenBrushMainLight(float3 positionWS)
{
#if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
    return GetMainLight(TransformWorldToShadowCoord(positionWS), positionWS, half4(1, 1, 1, 1));
#else
    return GetMainLight();
#endif
}

half4 _OpenBrushSceneAmbientLight;

half3 OpenBrushAmbientLight()
{
    return max(_OpenBrushSceneAmbientLight.rgb, 0.0h);
}

half3 OpenBrushDiffuseFill(float3 positionWS, half3 normalWS)
{
    half3 fill = 0.0h;
#if defined(_ADDITIONAL_LIGHTS)
    uint lightCount = GetAdditionalLightsCount();
    LIGHT_LOOP_BEGIN(lightCount)
        Light light = GetAdditionalLight(lightIndex, positionWS);
        fill += light.color * (light.distanceAttenuation * saturate(dot(normalWS, light.direction)));
    LIGHT_LOOP_END
#endif
    return fill;
}

#endif
