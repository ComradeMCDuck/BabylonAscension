using System.Collections;
using UnityEngine;

/// <summary>
/// Mid range attack: the boss stretches its neck from BiteData's start point toward where the player is when the
/// windup ends (or to the fixed end point with Aim At Player off), holds, then pulls back. The aim is fixed once the
/// bite starts, so moving while the head snaps out dodges it. The Recovery phase starts when the head reaches the end
/// point, so the hold and the pull back are part of it. Only the head deals damage, so the player can dash back out of reach or
/// dash under the neck and past the boss. Damages the player at most once per bite.
/// Setup: a child of the boss with a Collider2D (e.g. a CircleCollider2D the size of the head) and a DamageHitbox.
/// Optionally a neck sprite (1x1 unit, pivot in the center) that is stretched between the start point and the head.
/// Keep both out of the Visual Root, because they position themselves.
/// </summary>
public class BiteAttack : BossAttack<BiteData>
{
    [Tooltip("The head: a child of the boss with a Collider2D and DamageHitbox. Moved by this script.")]
    [SerializeField] private DamageHitbox headHitbox;
    [Tooltip("Optional sprite stretched from the start point to the head while biting. Hidden otherwise. It deals no damage.")]
    [SerializeField] private SpriteRenderer neckVisual;

    [Header("Head Visual")]
    [Tooltip("True if the head's sprites (children of the Head Hitbox) are drawn facing right. The head object is mirrored on X to face the way the boss faces, because it sits outside the Visual Root.")]
    [SerializeField] private bool headSpriteFacesRight = true;
    [Tooltip("Between bites, keep the head at the start point on the side the boss faces, so it follows when the boss turns around.")]
    [SerializeField] private bool restHeadAtStart = true;
    [Tooltip("Optional: an empty object under the Visual Root (e.g. a child of the animated body sprite, like the Neck Base). Between bites the whole head (hitbox, sprite and neck attach point) sits on it, so animating this object moves the head. The bite also starts from it. Empty = BiteData's Start Offset.")]
    [SerializeField] private Transform headRest;

    private float headScaleX = 1f;
    // True while Perform places the head (snap out, hold, pull back); otherwise FixedUpdate rests it at the start point.
    private bool biting;

    protected override void Awake()
    {
        base.Awake();

        if (headHitbox == null)
        {
            Debug.LogError($"{name}: BiteAttack needs a Head Hitbox assigned. Disabling.", this);
            enabled = false;
            return;
        }

        headScaleX = Mathf.Abs(headHitbox.transform.localScale.x);
        if (neckVisual != null) neckVisual.enabled = false;
    }

    private void FixedUpdate()
    {
        if (headHitbox == null || Boss == null) return;

        FaceHead();
        // Only while biting does Perform place the head itself. In the windup the head must keep following
        // the body, because the brain turns the boss toward the player right as the attack begins (e.g. after a
        // charge stun with the player behind it); otherwise the head would wait on the old side until the bite.
        RestHead();
    }

    // Again after the Animator has run this frame, so an animated Head Rest moves the head smoothly and without a
    // frame of lag. BossNeck runs after this (DefaultExecutionOrder), so the neck sees the head where it ends up.
    private void LateUpdate()
    {
        if (headHitbox == null || Boss == null) return;
        RestHead();
    }

    private void RestHead()
    {
        if (!restHeadAtStart || biting) return;
        Vector2 rest = RestPoint;
        SetHead(rest, rest);
    }

    /// <summary>Where the head waits between bites and where a bite starts: the Head Rest, or Start Offset.</summary>
    private Vector2 RestPoint => headRest != null ? (Vector2)headRest.position : FromFeet(data.startOffset);

    /// <summary>
    /// Mirrors the head object (sprite, debug sprite and collider) toward the boss's facing. A circle collider is
    /// unaffected by the mirroring; it only matters for the sprites.
    /// </summary>
    private void FaceHead()
    {
        Transform t = headHitbox.transform;
        bool flip = headSpriteFacesRight ? Boss.FacingDirection < 0 : Boss.FacingDirection > 0;
        Vector3 scale = t.localScale;
        scale.x = flip ? -headScaleX : headScaleX;
        t.localScale = scale;
    }

    protected override IEnumerator Perform(BossTargetInfo target)
    {
        // Fixed when the bite starts, so moving the boss (e.g. knockback) can't drag the head around.
        // The player is measured now, after the windup, not when the attack was picked (target.PlayerCenter).
        Vector2 start = RestPoint;
        Vector2 playerCenter = Boss.PlayerCollider != null ? (Vector2)Boss.PlayerCollider.bounds.center : target.PlayerCenter;
        Vector2 end = data.aimAtPlayer ? GetAimedEnd(start, playerCenter) : FromFeet(data.endOffset);

        biting = true;
        FaceHead();
        SetHead(start, start);
        if (neckVisual != null) neckVisual.enabled = true;
        headHitbox.Activate(data.damage, data.knockback, default);

        // Snap out (ease out), hold, then pull back without damage.
        float elapsed = 0f;
        while (elapsed < data.extendTime)
        {
            yield return NextFixedUpdate;
            elapsed += Time.fixedDeltaTime;
            float t = Mathf.Clamp01(elapsed / data.extendTime);
            SetHead(start, Vector2.Lerp(start, end, 1f - (1f - t) * (1f - t)));
            headHitbox.CheckHits();
        }

        // The head has reached the end point: from here on (hold and pull back) it's the recovery.
        BeginRecovery();
        yield return WaitFixed(data.holdTime);
        headHitbox.Deactivate();

        elapsed = 0f;
        while (elapsed < data.retractTime)
        {
            yield return NextFixedUpdate;
            elapsed += Time.fixedDeltaTime;
            float t = Mathf.Clamp01(elapsed / data.retractTime);
            SetHead(start, Vector2.Lerp(end, start, Mathf.SmoothStep(0f, 1f, t)));
        }

        biting = false;
    }

    /// <summary>
    /// End point toward the player's position at the end of the windup: a bit past them, at most maxReach from the
    /// start, and always forward (the way the boss faces) within the allowed angles.
    /// </summary>
    private Vector2 GetAimedEnd(Vector2 start, Vector2 playerPosition)
    {
        int facing = Boss.FacingDirection;
        Vector2 toPlayer = playerPosition - start;

        // Angle measured as if facing right, so the limits mean the same on both sides.
        float angle = Mathf.Atan2(toPlayer.y, Mathf.Max(toPlayer.x * facing, 0.01f)) * Mathf.Rad2Deg;
        angle = Mathf.Clamp(angle, data.minAimAngle, data.maxAimAngle);

        float length = Mathf.Min(toPlayer.magnitude + data.aimOvershoot, data.maxReach);
        float radians = angle * Mathf.Deg2Rad;
        return start + new Vector2(Mathf.Cos(radians) * facing, Mathf.Sin(radians)) * length;
    }

    private void SetHead(Vector2 start, Vector2 head)
    {
        Transform t = headHitbox.transform;
        t.position = new Vector3(head.x, head.y, t.position.z);

        if (neckVisual == null) return;

        Vector2 neck = head - start;
        Transform n = neckVisual.transform;
        n.position = new Vector3((start.x + head.x) * 0.5f, (start.y + head.y) * 0.5f, n.position.z);
        n.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(neck.y, neck.x) * Mathf.Rad2Deg);

        Vector3 parentScale = n.parent != null ? n.parent.lossyScale : Vector3.one;
        n.localScale = new Vector3(
            Mathf.Max(neck.magnitude, 0.01f) / Mathf.Max(Mathf.Abs(parentScale.x), 0.0001f),
            data.neckThickness / Mathf.Max(Mathf.Abs(parentScale.y), 0.0001f),
            1f);
    }

    protected override void Cleanup()
    {
        biting = false;
        if (headHitbox != null) headHitbox.Deactivate();
        if (neckVisual != null) neckVisual.enabled = false;
    }

    private void OnDrawGizmosSelected()
    {
        if (data == null || !TryGetGizmoFrame(out Vector2 feet, out int facing)) return;

        Vector2 start = headRest != null ? (Vector2)headRest.position : FromFeet(data.startOffset, feet, facing);
        Vector2 end = FromFeet(data.endOffset, feet, facing);

        Gizmos.color = new Color(1f, 0.4f, 0f);
        Gizmos.DrawWireSphere(start, 0.15f);

        if (data.aimAtPlayer)
        {
            // The range the head can reach: the two angle limits out to maxReach.
            foreach (float angle in new[] { data.minAimAngle, data.maxAimAngle })
            {
                float radians = angle * Mathf.Deg2Rad;
                Gizmos.DrawLine(start, start + new Vector2(Mathf.Cos(radians) * facing, Mathf.Sin(radians)) * data.maxReach);
            }
            return;
        }

        Gizmos.DrawLine(start, end);
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(end, 0.25f);
    }
}
