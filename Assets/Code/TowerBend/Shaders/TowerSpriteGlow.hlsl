#ifndef TOWER_SPRITE_GLOW_INCLUDED
#define TOWER_SPRITE_GLOW_INCLUDED

// Glow for sprites, so characters stay readable against a dark level.
// Include after _MainTex / sampler_MainTex and the UnityPerMaterial CBUFFER
// (needs _SelfIllumination, _GlowColor, _GlowSize). Set per renderer by SpriteGlow.
//
//  - Self-illumination: the lit colour never drops below albedo * _SelfIllumination,
//    so a sprite in total darkness still shows its own colours (values > 1 overbrighten,
//    which feeds Bloom).
//  - Halo: a soft outline of _GlowColor (HDR, alpha = strength) around the silhouette,
//    _GlowSize texels wide. Not lit by anything. It can only draw where the sprite mesh
//    covers transparent pixels: use Mesh Type = Full Rect, or leave transparent padding
//    around the sprite in its texture, or the halo is clipped.

// The halo samples the alpha in rings around the pixel; each ring fades with its distance.
static const int TOWER_GLOW_DIRECTIONS = 8;
static const int TOWER_GLOW_RINGS = 3;

// Never lets the lit colour fall below the sprite's own colour * _SelfIllumination.
half3 TowerApplySelfIllumination(half3 litRGB, half3 albedoRGB)
{
    return max(litRGB, albedoRGB * _SelfIllumination);
}

// Halo coverage (0..1) at uv: highest nearby alpha, weighted by how close it is.
half TowerGlowHalo(float2 uv)
{
    // Texture size read from the texture itself: sprites bind _MainTex per renderer,
    // so a _MainTex_TexelSize in the material CBUFFER could be the material's, not the sprite's.
    uint width, height;
    _MainTex.GetDimensions(width, height);
    float2 texel = _GlowSize / float2(max(width, 1u), max(height, 1u));

    half halo = 0;
    [unroll] for (int ring = 1; ring <= TOWER_GLOW_RINGS; ring++)
    {
        float radius = (float)ring / TOWER_GLOW_RINGS;
        half weight = half(1.0 - (ring - 1.0) / TOWER_GLOW_RINGS);
        [unroll] for (int i = 0; i < TOWER_GLOW_DIRECTIONS; i++)
        {
            // Rings are rotated against each other so the directions interleave.
            float angle = (i + 0.5 * (ring - 1)) * (TWO_PI / TOWER_GLOW_DIRECTIONS);
            float2 offset = float2(cos(angle), sin(angle)) * radius * texel;
            half a = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + offset, 0).a;
            halo = max(halo, a * weight);
        }
    }
    return halo;
}

// Draws the halo behind the (already lit) sprite colour. vertexAlpha fades the halo
// together with the sprite (SpriteRenderer colour alpha).
half4 TowerApplyGlowHalo(half4 color, float2 uv, half vertexAlpha)
{
    // Uniform branch: sprites without glow skip all the samples.
    UNITY_BRANCH
    if (_GlowSize <= 0 || _GlowColor.a <= 0)
        return color;

    half haloAlpha = TowerGlowHalo(uv) * _GlowColor.a * vertexAlpha * (1 - color.a);
    half alpha = color.a + haloAlpha;
    // The pass blends SrcAlpha / OneMinusSrcAlpha, so un-premultiply the mix.
    half3 rgb = (color.rgb * color.a + _GlowColor.rgb * haloAlpha) / max(alpha, half(1e-4));
    return half4(rgb, alpha);
}

#endif // TOWER_SPRITE_GLOW_INCLUDED
