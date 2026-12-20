#ifndef TOWER_SEE_THROUGH_INCLUDED
#define TOWER_SEE_THROUGH_INCLUDED

// -----------------------------------------------------------------------------
// See-through hole: cuts a soft circle out of geometry that sits between the
// camera and the player, so the avatar stays visible behind walls.
//
// The walls stay opaque. Partial transparency is done with an ordered (Bayer)
// dither and clip(), because real alpha blending would break depth, the depth
// prepass and lighting for level geometry. Every pass that writes depth or color
// calls the same function with the same screen pixel, so they all cut the exact
// same pixels (no "ghost" wall left in the depth buffer).
//
// The shadow caster pass does NOT call it on purpose: walls keep casting shadows.
//
// Globals are driven by TowerSeeThrough.cs. When nothing sets them they are zero,
// which means strength 0 = effect off.
// Include AFTER the URP pass include (needs Core.hlsl).
// -----------------------------------------------------------------------------

float4 _TowerSeeThroughTarget; // xyz: point to reveal (bent world space)  w: strength 0..1 (0 = off)
float4 _TowerSeeThroughShape;  // x: radius (fraction of screen height)  y: edge softness (fraction of radius)
                               // z: wall opacity inside the hole (0 = fully see-through)  w: depth offset (world units)

// Distance over which the cut fades in front of the target, so surfaces right at
// the depth threshold don't flicker between cut and solid.
#define TOWER_SEE_THROUGH_DEPTH_FADE 0.5

// 8x8 ordered dither threshold in (0, 1). 64 levels give a smooth soft edge.
float TowerBayer8(uint2 p)
{
    uint x = p.x & 7u;
    uint y = p.y & 7u;
    uint b = x ^ y;
    uint v = ((b & 1u) << 5) | ((y & 1u) << 4) | ((b & 2u) << 2) | ((y & 2u) << 1) | ((b & 4u) >> 1) | ((y & 4u) >> 2);
    return (v + 0.5) / 64.0;
}

float4 _TowerSeeThroughNoise;  // x: noise amount 0..1 (0 = pure Bayer grid, 1 = pure per-pixel noise)

// Per-pixel white noise in [0, 1) from an integer hash (PCG-style), so there is no
// repeating structure at any scale.
float TowerHashNoise(uint2 p)
{
    uint h = p.x * 1664525u + p.y * 1013904223u;
    h = h * 747796405u + 2891336453u;
    h = ((h >> ((h >> 28u) + 4u)) ^ h) * 277803737u;
    h = (h >> 22u) ^ h;
    return (h & 0x00FFFFFFu) / 16777216.0;
}

// Dither threshold: the Bayer grid shifted by per-pixel noise. Because the Bayer
// values are evenly spread over (0, 1), adding any offset and wrapping keeps the
// thresholds evenly spread, so the average opacity stays the same for any amount;
// only the regular grid look gets broken up.
float TowerSeeThroughThreshold(uint2 p)
{
    return frac(TowerBayer8(p) + saturate(_TowerSeeThroughNoise.x) * TowerHashNoise(p));
}

// Eye (view) depth of a fragment from its SV_Position.
float TowerFragmentEyeDepth(float4 svPosition)
{
    if (unity_OrthoParams.w > 0.5)
    {
    #if UNITY_REVERSED_Z
        float d01 = 1.0 - svPosition.z;
    #else
        float d01 = svPosition.z;
    #endif
        return lerp(_ProjectionParams.y, _ProjectionParams.z, d01);
    }
    return LinearEyeDepth(svPosition.z, _ZBufferParams);
}

// Pixel position the rasterizer gives a world-space point, in the same convention
// as SV_Position.xy (any projection flip is already inside the view-projection matrix).
float2 TowerWorldToPixel(float3 positionWS)
{
    float4 cs = TransformWorldToHClip(positionWS);
    float2 ndc = cs.xy / max(abs(cs.w), 1e-5);
#if UNITY_UV_STARTS_AT_TOP
    ndc.y = -ndc.y;
#endif
    return (ndc * 0.5 + 0.5) * _ScaledScreenParams.xy;
}

// Shared by both entry points below. outlineHull = true for the toon outline's inverted hull.
void TowerSeeThroughClipImpl(float4 svPosition, bool outlineHull)
{
    float strength = _TowerSeeThroughTarget.w;
    if (strength <= 0.0)
        return;

    float3 targetWS = _TowerSeeThroughTarget.xyz;
    float targetDepth = -TransformWorldToView(targetWS).z;
    if (targetDepth <= 0.0)
        return; // target behind the camera

    float fragDepth = TowerFragmentEyeDepth(svPosition);
    float inFront;
    if (outlineHull)
    {
        // The hull is the object's BACK faces, so it lies deeper than the front faces that were cut
        // and would get a weaker cut (or none past the depth offset), filling the hole with outline
        // colour. Cutting it at full strength whenever it is in front of the target makes its cut
        // cover every pixel cut from the front faces (same dither threshold, lower opacity).
        inFront = fragDepth < targetDepth ? 1.0 : 0.0;
    }
    else
    {
        // Only surfaces in front of the target (by at least the depth offset) are cut.
        inFront = saturate((targetDepth - _TowerSeeThroughShape.w - fragDepth) / TOWER_SEE_THROUGH_DEPTH_FADE);
    }
    if (inFront <= 0.0)
        return;

    float radius = max(_TowerSeeThroughShape.x, 1e-4);
    float softness = saturate(_TowerSeeThroughShape.y);
    float dist = length(svPosition.xy - TowerWorldToPixel(targetWS)) / _ScaledScreenParams.y;
    float inside = 1.0 - smoothstep(radius * (1.0 - softness), radius, dist);

    float opacity = lerp(1.0, saturate(_TowerSeeThroughShape.z), inside * inFront * strength);
    clip(opacity - TowerSeeThroughThreshold((uint2)svPosition.xy));
}

// Call first thing in a fragment function with the SV_Position input.
void TowerSeeThroughClip(float4 svPosition)
{
    TowerSeeThroughClipImpl(svPosition, false);
}

// Variant for the toon outline pass (TowerOutline.hlsl), see TowerSeeThroughClipImpl.
void TowerSeeThroughClipOutline(float4 svPosition)
{
    TowerSeeThroughClipImpl(svPosition, true);
}

#endif // TOWER_SEE_THROUGH_INCLUDED
