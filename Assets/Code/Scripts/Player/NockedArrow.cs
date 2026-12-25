using UnityEngine;

/// <summary>
/// The arrow shown in the bow while <see cref="BowCombat"/> is drawing: it appears when the draw starts, lies along
/// the bow's aim line with its back end on the drawing hand, and slides back with the hand as the string is pulled.
/// It hides on release (the fired projectile takes over) and on a cancelled draw.
///
/// It copies the look of the arrow that will be fired (sprite, tint, material, scale and <see cref="SpriteGlow"/>),
/// so special shots show their own arrow. BowCombat creates it at runtime; it is a separate object, not a child of
/// the player, so the character's mirroring and bone scales don't touch it.
/// </summary>
[DefaultExecutionOrder(ExecutionOrder)]
public class NockedArrow : MonoBehaviour
{
    // After UpperBodyAimRigPostIK (0), which places BowPivot on the bow hand and finishes the arm pose.
    private const int ExecutionOrder = 5;
    // Without an UpperBodyAimRig: how far the back of the arrow sits behind the bow, resting and at full charge.
    // Same as UpperBodyAimRig's default nock distances.
    private const float FallbackRestPull = 0.35f;
    private const float FallbackFullPull = 1.1f;

    private BowCombat bow;
    private Transform bowPivot;
    private UpperBodyAimRig aimRig;

    private SpriteRenderer spriteRenderer;
    private SpriteGlow glow;
    private GameObject shownPrefab;
    private Vector3 arrowScale = Vector3.one;
    // Length of the arrow sprite in world units, at arrowScale.
    private float arrowLength;

    /// <summary>
    /// Creates the hidden arrow visual for a bow. Its sorting and nock offset are read from the bow every frame
    /// (<see cref="BowCombat.NockedArrowSortingReference"/> and the related properties), so Inspector changes apply at once.
    /// </summary>
    public static NockedArrow Create(BowCombat bow, Transform bowPivot, UpperBodyAimRig aimRig)
    {
        GameObject arrowObject = new GameObject("NockedArrow (" + bow.name + ")");

        SpriteRenderer renderer = arrowObject.AddComponent<SpriteRenderer>();
        renderer.enabled = false;

        NockedArrow nocked = arrowObject.AddComponent<NockedArrow>();
        nocked.bow = bow;
        nocked.bowPivot = bowPivot;
        nocked.aimRig = aimRig;
        nocked.spriteRenderer = renderer;
        return nocked;
    }

    private void LateUpdate()
    {
        if (bow == null || bowPivot == null)
        {
            // The player is gone (e.g. the scene is unloading).
            Destroy(gameObject);
            return;
        }

        if (!bow.isActiveAndEnabled || !bow.IsCharging)
        {
            spriteRenderer.enabled = false;
            return;
        }

        GameObject prefab = bow.IsChargingSpecial ? bow.CurrentArrowPrefab : bow.BasicArrowPrefab;
        if (prefab != shownPrefab)
            CopyLook(prefab);

        if (spriteRenderer.sprite == null)
        {
            spriteRenderer.enabled = false;
            return;
        }

        ApplySorting();

        // BowPivot sits on the bow hand and points along the aim (overdraw sway included).
        Vector3 bowPoint = bowPivot.position;
        Vector2 aim = bowPivot.right;

        // How far the back of the arrow is behind the bow: the drawing hand, measured along the aim line,
        // so the arrow stays on the bow even when the hand sits a little off that line.
        float pull;
        Transform drawHand = aimRig != null && aimRig.isActiveAndEnabled ? aimRig.DrawHand : null;
        if (drawHand != null)
            pull = Mathf.Max(0f, Vector2.Dot(bowPoint - drawHand.position, aim));
        else
            pull = Mathf.Lerp(FallbackRestPull, FallbackFullPull, bow.Charge01);

        // The arrow sprite points right with its pivot in the middle.
        Vector2 back = (Vector2)bowPoint - aim * (pull - bow.NockedArrowOffset);
        Vector2 center = back + aim * (arrowLength * 0.5f);
        float angle = Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg;

        transform.SetPositionAndRotation(new Vector3(center.x, center.y, bowPoint.z),
                                         Quaternion.Euler(0f, 0f, angle));
        transform.localScale = arrowScale;
        spriteRenderer.enabled = true;
    }

    /// <summary>Uses the sorting layer and order of the bow's sorting reference, plus its offset.</summary>
    private void ApplySorting()
    {
        SpriteRenderer reference = bow.NockedArrowSortingReference;
        if (reference == null) return;

        spriteRenderer.sortingLayerID = reference.sortingLayerID;
        spriteRenderer.sortingOrder = reference.sortingOrder + bow.NockedArrowSortingOffset;
    }

    /// <summary>Takes the sprite, tint, material, size and glow of the arrow prefab that will be fired.</summary>
    private void CopyLook(GameObject prefab)
    {
        shownPrefab = prefab;
        SpriteRenderer source = prefab != null ? prefab.GetComponentInChildren<SpriteRenderer>(true) : null;

        if (source == null)
        {
            spriteRenderer.sprite = null;
            return;
        }

        spriteRenderer.sprite = source.sprite;
        spriteRenderer.color = source.color;
        spriteRenderer.sharedMaterial = source.sharedMaterial;
        spriteRenderer.flipX = source.flipX;
        spriteRenderer.flipY = source.flipY;

        // On a prefab asset the lossy scale is the scale the fired arrow gets.
        arrowScale = source.transform.lossyScale;
        arrowLength = source.sprite != null ? source.sprite.bounds.size.x * Mathf.Abs(arrowScale.x) : 0f;

        SpriteGlow sourceGlow = source.GetComponentInParent<SpriteGlow>();
        if (sourceGlow != null)
        {
            if (glow == null) glow = gameObject.AddComponent<SpriteGlow>();
            glow.SetGlow(sourceGlow.SelfIllumination, sourceGlow.GlowColor, sourceGlow.GlowSize);
        }
        else if (glow != null)
        {
            glow.SetGlow(0f, Color.clear, 0f);
        }
    }
}
