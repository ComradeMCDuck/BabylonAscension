using UnityEngine;

/// <summary>
/// Drives the toon outline drawn around every TowerBend/Lit object (the "Outline" pass,
/// TowerOutline.hlsl). The values are global shader properties instead of material properties
/// because URP's Lit cbuffer can't be extended without breaking the SRP Batcher. Put one in the
/// scene (the GameManager prefab, next to TowerBendController). Without it there are no outlines.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class TowerOutline : MonoBehaviour
{
    [Header("Outline")]
    [Tooltip("Colour of the outline. It is not lit, only fogged.")]
    [SerializeField] private Color color = Color.black;
    [Tooltip("Thickness of the outline in pixels at a 1080p screen height; it scales with the resolution, " +
             "so it looks the same at any size. 0 = no outlines.")]
    [SerializeField, Range(0f, 10f)] private float width = 2f;

    static readonly int OutlineId = Shader.PropertyToID("_TowerOutline");
    static readonly int OutlineColorId = Shader.PropertyToID("_TowerOutlineColor");

    /// <summary>Outline thickness in pixels at 1080p. Takes effect at once.</summary>
    public float Width
    {
        get => width;
        set { width = Mathf.Max(0f, value); Apply(); }
    }

    /// <summary>Outline colour. Takes effect at once.</summary>
    public Color Color
    {
        get => color;
        set { color = value; Apply(); }
    }

    private void OnEnable() => Apply();

    private void OnValidate() => Apply();

    private void OnDisable()
    {
        Shader.SetGlobalVector(OutlineId, Vector4.zero);
    }

    private void Apply()
    {
        if (!isActiveAndEnabled)
            return;

        Shader.SetGlobalVector(OutlineId, new Vector4(width, 0f, 0f, 0f));
        // SetGlobalColor converts to linear when the project uses linear colour space.
        Shader.SetGlobalColor(OutlineColorId, color);
    }
}
