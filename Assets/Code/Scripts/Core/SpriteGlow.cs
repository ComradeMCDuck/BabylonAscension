using UnityEngine;

/// <summary>
/// Makes the sprites of this object glow so they stand out against the dark level: self-illumination
/// (the sprite never gets darker than a share of its own colour) and a soft coloured halo around its outline.
/// Sets the TowerBend/Sprite-Lit shader's _SelfIllumination, _GlowColor and _GlowSize through a
/// MaterialPropertyBlock on each renderer, so the shared SpriteMaterialCurving stays untouched and only
/// objects with this component glow. Sprites using another shader are left as they are.
/// Works next to <see cref="SpriteFlash"/>: both only change their own values in the block.
/// The halo is drawn inside the sprite's mesh, so give glowing sprites Mesh Type = Full Rect
/// (or transparent padding in the texture), otherwise it is clipped at the silhouette.
/// </summary>
[ExecuteAlways]
public class SpriteGlow : MonoBehaviour
{
    private static readonly int SelfIlluminationId = Shader.PropertyToID("_SelfIllumination");
    private static readonly int GlowColorId = Shader.PropertyToID("_GlowColor");
    private static readonly int GlowSizeId = Shader.PropertyToID("_GlowSize");

    [Header("Self-illumination")]
    [Tooltip("Lowest brightness the sprite can drop to, as a share of its own colour. 0 = fully lit by the scene, " +
             "0.4 = at least 40% bright even in total darkness, above 1 = overbright (feeds Bloom).")]
    [SerializeField, Range(0f, 2f)] private float selfIllumination = 0.4f;

    [Header("Halo")]
    [Tooltip("Colour of the halo around the sprite's outline. Alpha is the halo's strength; HDR intensity above 1 feeds Bloom.")]
    [SerializeField, ColorUsage(true, true)] private Color glowColor = new Color(1f, 0.85f, 0.5f, 0.6f);
    [Tooltip("Width of the halo, in texels of the sprite's texture. 0 = no halo.")]
    [SerializeField, Range(0f, 32f)] private float glowSize = 4f;

    [Header("Targets")]
    [Tooltip("Also make the sprites of child objects glow (e.g. the player's body parts). Off = only this object's own SpriteRenderer.")]
    [SerializeField] private bool includeChildren = true;

    private SpriteRenderer[] renderers;
    private MaterialPropertyBlock block;

    public float SelfIllumination => selfIllumination;
    public Color GlowColor => glowColor;
    public float GlowSize => glowSize;

    /// <summary>Changes the glow at runtime (e.g. pulsing, or a stronger glow while charged).</summary>
    public void SetGlow(float newSelfIllumination, Color newGlowColor, float newGlowSize)
    {
        selfIllumination = Mathf.Max(0f, newSelfIllumination);
        glowColor = newGlowColor;
        glowSize = Mathf.Max(0f, newGlowSize);
        Apply(selfIllumination, glowColor, glowSize);
    }

    /// <summary>Looks up the sprites again, e.g. after sprites were added under this object, and applies the glow to them.</summary>
    public void Refresh()
    {
        renderers = null;
        Apply(selfIllumination, glowColor, glowSize);
    }

    private void OnEnable() => Refresh();

    private void OnValidate()
    {
        if (isActiveAndEnabled) Refresh();
    }

    // Back to no glow (the shader's defaults), so a disabled or removed SpriteGlow leaves the sprites normal.
    private void OnDisable() => Apply(0f, Color.clear, 0f);

    private void Apply(float illumination, Color color, float size)
    {
        if (renderers == null)
        {
            renderers = includeChildren
                ? GetComponentsInChildren<SpriteRenderer>(true)
                : TryGetComponent(out SpriteRenderer own) ? new[] { own } : new SpriteRenderer[0];
            if (renderers.Length == 0)
                Debug.LogWarning($"{nameof(SpriteGlow)} on '{name}' found no SpriteRenderer to make glow.", this);
        }
        if (block == null) block = new MaterialPropertyBlock();

        foreach (SpriteRenderer sprite in renderers)
        {
            if (sprite == null) continue;
            // Keep what the renderer already has in its block (the sprite texture, SpriteFlash), only change the glow.
            sprite.GetPropertyBlock(block);
            block.SetFloat(SelfIlluminationId, illumination);
            block.SetColor(GlowColorId, color);
            block.SetFloat(GlowSizeId, size);
            sprite.SetPropertyBlock(block);
        }
    }
}
