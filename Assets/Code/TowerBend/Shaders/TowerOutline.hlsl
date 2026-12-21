#ifndef TOWER_OUTLINE_INCLUDED
#define TOWER_OUTLINE_INCLUDED

// -----------------------------------------------------------------------------
// Toon outline ("inverted hull") for TowerBend/Lit.
//
// The mesh is drawn a second time with front faces culled, and every vertex is
// pushed outwards in SCREEN space by a fixed number of pixels. Only the rim of
// back faces that sticks out past the silhouette stays visible: a solid line of
// constant thickness at any distance.
//
// Hard-edged meshes (boxes) split their normals at corners, so the pushed faces
// would tear apart there. TowerOutlineNormalsPostprocessor.cs bakes a smoothed
// normal into UV3 of every imported model; meshes without it (Unity primitives)
// fall back to the regular normal and can show small gaps at hard corners.
//
// Globals are driven by TowerOutline.cs. When nothing sets them they are zero,
// which means width 0 = no outline.
// Include AFTER LitInput.hlsl (Core.hlsl and the UnityPerMaterial cbuffer) and
// TowerTessellation.hlsl, and BEFORE TowerTessellationStages.hlsl (which needs
// Attributes/Varyings).
// -----------------------------------------------------------------------------

float4 _TowerOutline;       // x: width in pixels at the reference screen height
float4 _TowerOutlineColor;  // rgb: outline colour (linear)

// Screen height the width is authored for. Scaling by the real height keeps the
// line equally thick relative to the picture at any resolution.
#define TOWER_OUTLINE_REFERENCE_HEIGHT 1080.0

#include "TowerSeeThrough.hlsl"

struct Attributes
{
    float4 positionOS       : POSITION;
    float3 normalOS         : NORMAL;
    float3 outlineNormalOS  : TEXCOORD3;
    float2 texcoord         : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS   : SV_POSITION;
    float2 uv           : TEXCOORD0;
    half fogFactor      : TEXCOORD1;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

Varyings TowerOutlineVertex(Attributes input)
{
    Varyings output = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    float widthPx = _TowerOutline.x * (_ScaledScreenParams.y / TOWER_OUTLINE_REFERENCE_HEIGHT);
    if (widthPx <= 0.0)
    {
        // Outlines off: collapse every triangle to one point so nothing is rasterized.
        output.positionCS = float4(0.0, 0.0, 0.0, 1.0);
        return output;
    }

    float3 normalOS = input.outlineNormalOS;
    if (dot(normalOS, normalOS) <= TOWER_OUTLINE_NORMAL_MIN_SQR)
        normalOS = input.normalOS;

    float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
    float3 normalWS = TransformObjectToWorldNormal(normalOS);
    float4 positionCS = TransformWorldToHClip(positionWS);
    float4 normalCS = mul(GetWorldToHClipMatrix(), float4(normalWS, 0.0));

    // Screen direction the vertex moves in when it slides along its normal: the
    // derivative of ndc = xy / w. Under perspective this differs from normalCS.xy
    // (a normal pointing away from the camera still has a sideways screen motion).
    float2 dirNdc = normalCS.xy * positionCS.w - positionCS.xy * normalCS.w;
    float2 dirPx = dirNdc * _ScaledScreenParams.xy; // to pixels, so the width is the same in x and y
    float lenPx = length(dirPx);
    if (lenPx > 1e-6)
    {
        float2 offsetNdc = (dirPx / lenPx) * widthPx * 2.0 / _ScaledScreenParams.xy;
        positionCS.xy += offsetNdc * positionCS.w;
    }

    output.positionCS = positionCS;
    output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    output.fogFactor = ComputeFogFactor(positionCS.z);
    return output;
}

half4 TowerOutlineFragment(Varyings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

#if defined(_SURFACE_TYPE_TRANSPARENT)
    // A hull behind a see-through surface would show through it; transparent materials get no outline.
    clip(-1.0);
#endif

    TowerSeeThroughClipOutline(input.positionCS);

#if defined(_ALPHATEST_ON)
    half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
    clip(alpha - _Cutoff);
#endif

    half3 color = MixFog(_TowerOutlineColor.rgb, input.fogFactor);
    return half4(color, 1.0);
}

#endif // TOWER_OUTLINE_INCLUDED
