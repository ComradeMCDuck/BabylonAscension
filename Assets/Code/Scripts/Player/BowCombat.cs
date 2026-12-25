
using System;
using System.Collections.Generic;
using DYP;
using UnityEngine;
using UnityEngine.InputSystem;

public class BowCombat : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Camera aimCamera;
    [SerializeField] private Transform bowPivot;
    [SerializeField] private Transform arrowSpawn;
    [Tooltip("Where the aim line starts. With UpperBodyAimRig, use the bow arm's shoulder bone so shots follow the same line the arm does. Empty = BowPivot.")]
    [SerializeField] private Transform aimOrigin;
    [Tooltip("Kinematic 2D controller. Recoil is applied through it when assigned.")]
    [SerializeField] private BasicMovementController2D movementController;
    [SerializeField] private Animator animator;


    [Header("Arrows")]
    [Tooltip("The arrow every normal shot fires. Each prefab carries its own ArrowData.")]
    [SerializeField] private GameObject basicArrowPrefab;

    [Header("Special Arrows")]
    [Tooltip("Special arrows on the number keys: the first is picked with 1, the second with 2, and so on. " +
             "A key only works once its arrow is bought at an altar. Hold the right mouse button to fire the picked one.")]
    [SerializeField] private GameObject[] specialArrowSlots = new GameObject[3];
    [Tooltip("Special charges the player can hold. They are shared by all special arrows; each special shot uses one.")]
    [SerializeField, Min(1)] private int maxSpecialCharges = 3;
    [Tooltip("Hits on enemies with the basic arrow needed to get one special charge back.")]
    [SerializeField, Min(1)] private int basicHitsPerCharge = 1;

    [Header("Charge")]
    [Tooltip("Seconds of holding needed to reach full charge.")]
    [SerializeField] private float maxChargeTime = 1.2f;
    [Tooltip("Seconds the bow must be drawn before releasing fires an arrow. Releasing earlier cancels the shot, so spam-clicking doesn't fire.")]
    [SerializeField, Min(0f)] private float minDrawTime = 0.25f;

    [Header("Damage Charge")]
    [Tooltip("Damage multiplier at no charge. The arrow's Base Damage is multiplied by this.")]
    [SerializeField, Min(0f)] private float minDamageMultiplier = 0.2f;
    [Tooltip("Damage multiplier at full charge (Max Charge Time).")]
    [SerializeField, Min(0f)] private float maxDamageMultiplier = 1f;
    [Tooltip("Shape of the climb from the min to the max multiplier. 1 = straight line; higher = slow start that gets steeper toward full charge.")]
    [SerializeField, Min(0.01f)] private float damageCurveExponent = 2.5f;

    [Header("Full Draw Bonus")]
    [Tooltip("Added to the max damage multiplier when the shot is released within Bonus Window after reaching full charge.")]
    [SerializeField, Min(0f)] private float fullDrawBonusMultiplier = 0.5f;
    [Tooltip("Seconds after reaching full charge during which releasing gets the bonus. After that the bonus is gone and the bow starts to sway.")]
    [SerializeField, Min(0f)] private float fullDrawBonusWindow = 0.6f;
    [Tooltip("Optional effect shown on the bow during the bonus window (turned on and off with SetActive). Empty = a placeholder glow is created on BowPivot.")]
    [SerializeField] private GameObject fullDrawBonusEffect;

    [Header("Overdraw Sway")]
    [Tooltip("Sway size (degrees up and down from the aim) when the bonus window ends.")]
    [SerializeField, Min(0f)] private float swayStartAngle = 3f;
    [Tooltip("Degrees the sway size grows per second of holding past the bonus window. 0 = the sway stays the same size.")]
    [SerializeField, Min(0f)] private float swayAngleGrowth = 6f;
    [Tooltip("Largest sway size, in degrees.")]
    [SerializeField, Min(0f)] private float swayMaxAngle = 20f;
    [Tooltip("Full up-and-down swings per second.")]
    [SerializeField, Min(0f)] private float swayFrequency = 1.2f;

    [Header("Arrow Spawn")]
    [SerializeField] private float spawnOffset = 0.15f;

    [Header("Nocked Arrow")]
    [Tooltip("Shows the arrow in the bow while drawing. It appears when the draw starts and slides back with the drawing hand.")]
    [SerializeField] private bool showNockedArrow = true;
    [Tooltip("The nocked arrow uses this sprite's sorting layer and order (plus the offset below), e.g. the bow's sprite. Empty = the character's front-most sprite. Read every frame, so it can be changed in Play mode.")]
    [SerializeField] private SpriteRenderer nockedArrowSortingReference;
    [Tooltip("Added to the sorting reference's order: 1 = just in front of it, -1 = just behind it.")]
    [SerializeField] private int nockedArrowSortingOffset = 1;
    [Tooltip("Slides the nocked arrow along the aim, in world units, so its back end meets the drawing hand. Positive moves it forward.")]
    [SerializeField] private float nockedArrowOffset;


    [Header("Firing")]
    [SerializeField] private float fireCooldown = 0.15f;
    [Tooltip("Fraction of the arrow's recoil applied while standing on the ground. 1 = same as in the air.")]
    [SerializeField, Range(0f, 1f)] private float groundedRecoilMultiplier = 0.8f;
    [Tooltip("Width in degrees of a cone pointing straight down from the player. Grounded shots aimed inside it " +
             "get full recoil (no ground damping), so the player can bow-jump off the ground. 0 = off.")]
    [SerializeField, Range(0f, 180f)] private float downwardFullRecoilAngle = 60f;
    [Tooltip("Extra degrees on each side of the downward cone where grounded recoil fades from full back to " +
             "Grounded Recoil Multiplier. 0 = hard edge.")]
    [SerializeField, Range(0f, 90f)] private float downwardRecoilFalloffAngle = 20f;

    private float nextShotTime;

    private Health playerHealth;

    // Shorter aim vectors than this give no usable direction; the last one is kept.
    private const float MinAimSqrDistance = 0.0001f;

    // Cached by AimAtCursor. Shots use these instead of a transform's rotation, because the
    // spawn point may sit on a mirrored or IK-driven bone whose +X isn't the aim.
    private Vector3 cursorWorld;
    private Vector2 aimDirection = Vector2.right;
    private bool hasCursor;

    // chargeTimer stops at Max Charge Time; holdTime keeps counting for the bonus window and the sway.
    private float chargeTimer;
    private float holdTime;
    private float swayAngle;
    private bool isCharging;
    // True while the current draw is a special shot (right mouse button) rather than a basic one (left).
    private bool chargingSpecial;
    // The picked special arrow (keys 1-3 or an altar), or the basic arrow while none is picked.
    private GameObject currentArrowPrefab;
    private readonly BowUpgrades upgrades = new BowUpgrades();
    // Arrows bought at altars (plus the basic arrow). Switching to an owned arrow is free.
    private readonly HashSet<GameObject> ownedArrows = new HashSet<GameObject>();
    // The arrow shown in the bow while drawing (created in Awake when Show Nocked Arrow is on).
    private NockedArrow nockedArrow;
    // The character's front-most sprite, used while no Nocked Arrow Sorting Reference is assigned.
    private SpriteRenderer nockedArrowFallbackReference;

    // Shared by all special arrows, so switching arrows doesn't refill them. A run starts with all of them.
    private int specialCharges;
    // Basic-arrow hits counted toward the next charge.
    private int basicHits;

    /// <summary>Raised with the new arrow prefab whenever the picked (special) arrow changes.</summary>
    public event Action<GameObject> ArrowChanged;
    /// <summary>Raised when the picked special arrow or the special charges change.</summary>
    public event Action SpecialArrowChanged;
    /// <summary>Raised after an arrow was launched: the arrow prefab and the charge (0..1). Used by analytics.</summary>
    public event Action<GameObject, float> ArrowFired;

    public bool IsCharging => isCharging;
    /// <summary>True while the current draw will fire the special arrow (right mouse button).</summary>
    public bool IsChargingSpecial => isCharging && chargingSpecial;
    /// <summary>The picked special arrow. The basic arrow while no special arrow is picked.</summary>
    public GameObject CurrentArrowPrefab => currentArrowPrefab;
    public GameObject BasicArrowPrefab => basicArrowPrefab;
    /// <summary>True when an arrow other than the basic one is picked, so the right mouse button has something to fire.</summary>
    public bool HasSpecialArrow => currentArrowPrefab != null && currentArrowPrefab != basicArrowPrefab;
    /// <summary>The picked special arrow, or null while only the basic arrow is picked.</summary>
    public GameObject SpecialArrowPrefab => HasSpecialArrow ? currentArrowPrefab : null;
    /// <summary>Special arrows on the number keys (index 0 = key 1). Entries can be empty.</summary>
    public IReadOnlyList<GameObject> SpecialArrowSlots => specialArrowSlots;
    /// <summary>Special shots left. Each special shot uses one; basic-arrow hits on enemies give them back.</summary>
    public int SpecialCharges => specialCharges;
    public int MaxSpecialCharges => maxSpecialCharges;
    /// <summary>True when a special arrow is picked and there is a charge to fire it with.</summary>
    public bool IsSpecialReady => HasSpecialArrow && specialCharges > 0;
    /// <summary>Basic-arrow hits counted toward the next charge (0 while full).</summary>
    public int BasicHitsTowardCharge => basicHits;
    public int BasicHitsPerCharge => basicHitsPerCharge;
    /// <summary>Permanent upgrades picked at altars. PlayerProgress carries them across scene loads and death.</summary>
    public BowUpgrades Upgrades => upgrades;
    /// <summary>Arrows bought at altars, plus the basic arrow.</summary>
    public IReadOnlyCollection<GameObject> OwnedArrows => ownedArrows;
    /// <summary>Max Charge Time with upgrades applied.</summary>
    public float MaxChargeTime => Mathf.Max(0f, upgrades.Apply(BowStat.MaxChargeTime, maxChargeTime));
    /// <summary>Full Draw Bonus Window (the perfect shot window) with upgrades applied.</summary>
    public float FullDrawBonusWindow => Mathf.Max(0f, upgrades.Apply(BowStat.FullDrawBonusWindow, fullDrawBonusWindow));
    public float Charge01 =>
        MaxChargeTime <= 0f
            ? 1f
            : Mathf.Clamp01(chargeTimer / MaxChargeTime);
    /// <summary>Seconds the current draw has been held, including past full charge. 0 when not drawing.</summary>
    public float HoldTime => isCharging ? holdTime : 0f;
    /// <summary>True while releasing would get the full-draw bonus.</summary>
    public bool IsFullDrawBonusActive =>
        isCharging && holdTime >= MaxChargeTime && holdTime < MaxChargeTime + FullDrawBonusWindow;
    /// <summary>True once the draw is held past the bonus window: the bonus is gone and the bow sways.</summary>
    public bool IsOverdrawn => isCharging && holdTime >= MaxChargeTime + FullDrawBonusWindow;
    /// <summary>Degrees the aim is currently turned by overdraw sway (0 when not swaying). UpperBodyAimRig turns the arms by it too.</summary>
    public float SwayAngle => swayAngle;
    /// <summary>Damage multiplier a shot released right now would get.</summary>
    public float CurrentDamageMultiplier => GetDamageMultiplier();

    private void Awake()
    {
        if (movementController == null)
            movementController = GetComponentInParent<BasicMovementController2D>();

        // For the low-health damage upgrade. Health sits on another object of the player.
        Transform character = movementController != null ? movementController.transform : transform;
        playerHealth = character.GetComponentInChildren<Health>(true);

        if (aimCamera == null)
            aimCamera = Camera.main;

        if (aimCamera == null)
            Debug.LogError("BowCombat needs an aim camera.", this);

        if (basicArrowPrefab == null)
            Debug.LogError("Assign the basic arrow prefab to BowCombat.", this);

        // Start on the basic arrow; PlayerProgress restores bought arrows and the last pick after a scene load.
        currentArrowPrefab = basicArrowPrefab;
        if (basicArrowPrefab != null) ownedArrows.Add(basicArrowPrefab);
        specialCharges = maxSpecialCharges;

        // Found before the placeholder glow is added, which would otherwise count as the top sprite.
        SpriteRenderer topSprite = FindTopSprite();

        if (fullDrawBonusEffect == null && bowPivot != null)
            fullDrawBonusEffect = BowBonusGlow.Create(bowPivot, topSprite).gameObject;

        if (fullDrawBonusEffect != null)
            fullDrawBonusEffect.SetActive(false);

        if (showNockedArrow && bowPivot != null)
            CreateNockedArrow(topSprite);
    }

    private void CreateNockedArrow(SpriteRenderer topSprite)
    {
        // The rig sits above BowCombat (it finds BowCombat in its children).
        UpperBodyAimRig aimRig = GetComponentInParent<UpperBodyAimRig>();
        if (aimRig == null && movementController != null)
            aimRig = movementController.GetComponentInChildren<UpperBodyAimRig>(true);

        nockedArrowFallbackReference = topSprite;
        nockedArrow = NockedArrow.Create(this, bowPivot, aimRig);
    }

    /// <summary>The sprite the nocked arrow sorts against: the assigned reference, or else the character's front-most sprite.</summary>
    public SpriteRenderer NockedArrowSortingReference =>
        nockedArrowSortingReference != null ? nockedArrowSortingReference : nockedArrowFallbackReference;
    /// <summary>Added to the sorting reference's order for the nocked arrow.</summary>
    public int NockedArrowSortingOffset => nockedArrowSortingOffset;
    /// <summary>World units the nocked arrow is slid forward along the aim.</summary>
    public float NockedArrowOffset => nockedArrowOffset;

    private void OnDestroy()
    {
        if (nockedArrow != null)
            Destroy(nockedArrow.gameObject);
    }

    /// <summary>The character's front-most sprite, so the placeholder glow can draw above it.</summary>
    private SpriteRenderer FindTopSprite()
    {
        Transform root = movementController != null ? movementController.transform : transform;
        SpriteRenderer top = null;
        foreach (SpriteRenderer sprite in root.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (top == null || sprite.sortingOrder > top.sortingOrder)
                top = sprite;
        }
        return top;
    }

    public bool OwnsArrow(GameObject prefab) => prefab != null && ownedArrows.Contains(prefab);

    /// <summary>Marks an arrow as bought, so picking it later is free. Doesn't select it.</summary>
    public void UnlockArrow(GameObject prefab)
    {
        if (prefab != null) ownedArrows.Add(prefab);
    }

    /// <summary>
    /// Makes the given arrow the special arrow fired with the right mouse button, e.g. when the player picks one
    /// at an altar or presses its number key. Picking the basic arrow leaves the bow without a special arrow.
    /// </summary>
    public void SetArrow(GameObject prefab)
    {
        if (prefab == null)
        {
            Debug.LogWarning("Tried to give BowCombat an empty arrow prefab.", this);
            return;
        }

        if (prefab == currentArrowPrefab)
            return;

        currentArrowPrefab = prefab;

        ArrowChanged?.Invoke(prefab);
        SpecialArrowChanged?.Invoke();
    }

    /// <summary>Restores the special charges, e.g. from PlayerProgress after a scene load.</summary>
    public void SetSpecialCharges(int charges, int hitsTowardCharge)
    {
        specialCharges = Mathf.Clamp(charges, 0, maxSpecialCharges);
        basicHits = specialCharges >= maxSpecialCharges ? 0 : Mathf.Clamp(hitsTowardCharge, 0, basicHitsPerCharge - 1);
        SpecialArrowChanged?.Invoke();
    }

    /// <summary>Fills all special charges (DebugMenu uses it).</summary>
    public void RefillSpecialCharges() => SetSpecialCharges(maxSpecialCharges, 0);

    /// <summary>A basic arrow damaged something: count it toward the next special charge.</summary>
    private void OnBasicArrowHit(ArrowProjectile arrow)
    {
        if (specialCharges >= maxSpecialCharges) return;

        basicHits++;
        if (basicHits >= basicHitsPerCharge)
        {
            basicHits = 0;
            specialCharges++;
        }

        SpecialArrowChanged?.Invoke();
    }

    /// <summary>Number keys 1, 2, 3...: picks the special arrow in that slot, if it has been bought.</summary>
    private void ReadSlotKeys()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return;

        // Key.Digit1 to Key.Digit9 are in order in the Key enum.
        int slots = Mathf.Min(specialArrowSlots.Length, 9);
        for (int i = 0; i < slots; i++)
        {
            if (!keyboard[Key.Digit1 + i].wasPressedThisFrame) continue;

            GameObject slotArrow = specialArrowSlots[i];
            if (OwnsArrow(slotArrow)) SetArrow(slotArrow);
            return;
        }
    }

    private void Update()
    {
        if (Time.timeScale == 0f)
        {
            isCharging = false;
            chargeTimer = 0f;
            holdTime = 0f;
            UpdateSway();
            UpdateBonusEffect();
            return;
        }

        if (Mouse.current == null || aimCamera == null)
            return;

        AimAtCursor();

        ReadSlotKeys();

        // Left draws a basic shot, right a special one (only with a charge). The other button is ignored mid-draw.
        if (Mouse.current.leftButton.wasPressedThisFrame)
            StartCharging(false);
        else if (Mouse.current.rightButton.wasPressedThisFrame && IsSpecialReady)
            StartCharging(true);

        var drawButton = chargingSpecial ? Mouse.current.rightButton : Mouse.current.leftButton;

        if (isCharging && drawButton.isPressed)
        {
            holdTime += Time.deltaTime;
            chargeTimer = Mathf.Min(holdTime, MaxChargeTime);
        }

        if (isCharging && drawButton.wasReleasedThisFrame)
            ReleaseShot();

        // After the release, so the shot used the sway the player saw on the last frame.
        UpdateSway();
        UpdateBonusEffect();

        if (animator != null)
            animator.SetBool("isCharging", IsCharging);
    }

    private void AimAtCursor()
    {
        // Intersect the camera ray with the player's XY movement plane.
        Plane aimPlane = new Plane(
            Vector3.forward,
            new Vector3(0f, 0f, transform.position.z)
        );

        Ray ray = aimCamera.ScreenPointToRay(
            Mouse.current.position.ReadValue()
        );

        if (!aimPlane.Raycast(ray, out float distance))
            return;

        cursorWorld = ray.GetPoint(distance);
        hasCursor = true;

        // Aiming from the shoulder keeps the direction right even when the cursor is
        // closer than the bow hand (which sits on the shoulder-to-cursor line).
        Vector3 origin = aimOrigin != null ? aimOrigin.position : bowPivot.position;
        Vector2 aimVector = cursorWorld - origin;

        if (aimVector.sqrMagnitude < MinAimSqrDistance)
            return;

        aimDirection = aimVector.normalized;

        // Rotate the bow around the Z axis.
        float angle = Mathf.Atan2(
            aimDirection.y,
            aimDirection.x
        ) * Mathf.Rad2Deg;

        bowPivot.rotation = Quaternion.Euler(0f, 0f, angle + swayAngle);
    }

    /// <summary>
    /// Damage multiplier for the current hold: climbs from min to max along a curve until full charge,
    /// gets the bonus during the bonus window, then drops back to max once the bow is overdrawn.
    /// </summary>
    private float GetDamageMultiplier()
    {
        if (holdTime < MaxChargeTime)
            return Mathf.Lerp(minDamageMultiplier, maxDamageMultiplier, Mathf.Pow(Charge01, damageCurveExponent));

        return holdTime < MaxChargeTime + FullDrawBonusWindow
            ? maxDamageMultiplier + fullDrawBonusMultiplier
            : maxDamageMultiplier;
    }

    /// <summary>
    /// Past the bonus window the bow swings up and down around the aim, growing until Sway Max Angle.
    /// Starts at the middle of a swing, so the bow doesn't jump when the sway begins.
    /// </summary>
    private void UpdateSway()
    {
        if (!IsOverdrawn)
        {
            swayAngle = 0f;
            return;
        }

        float swayTime = holdTime - (MaxChargeTime + FullDrawBonusWindow);
        float size = Mathf.Min(swayMaxAngle, swayStartAngle + swayAngleGrowth * swayTime);
        swayAngle = size * Mathf.Sin(swayTime * swayFrequency * 2f * Mathf.PI);
    }

    private void UpdateBonusEffect()
    {
        if (fullDrawBonusEffect == null) return;

        bool show = IsFullDrawBonusActive;
        if (fullDrawBonusEffect.activeSelf != show)
            fullDrawBonusEffect.SetActive(show);
    }


    /// <summary>
    /// Straight from the spawn point to the cursor, so the shot starts on the line through the
    /// cursor even when the spawn point (the bow hand) isn't exactly on the shoulder's aim line.
    /// When the cursor is between the shoulder and the hand, that line would point backward,
    /// so the shoulder's aim direction is used instead.
    /// Overdraw sway turns the result, so the arrow flies where the swaying bow points.
    /// </summary>
    private Vector2 GetShotDirection()
    {
        Vector2 shot = aimDirection;

        if (hasCursor)
        {
            Vector2 fromSpawn = cursorWorld - arrowSpawn.position;
            if (fromSpawn.sqrMagnitude >= MinAimSqrDistance && Vector2.Dot(fromSpawn, aimDirection) > 0f)
                shot = fromSpawn.normalized;
        }

        return Quaternion.Euler(0f, 0f, swayAngle) * shot;
    }

    private void StartCharging(bool special)
    {
        if (isCharging) return;
        if (Time.time < nextShotTime) return;

        isCharging = true;
        chargingSpecial = special;
        chargeTimer = 0f;
        holdTime = 0f;
    }


    /// <summary>
    /// Damage upgrades on top of the draw: the basic arrow damage upgrade (basic shots only), and the low-health
    /// upgrade while the player is close to death (every shot).
    /// </summary>
    private float GetUpgradeDamageMultiplier(bool special)
    {
        float multiplier = special ? 1f : Mathf.Max(0f, upgrades.Apply(BowStat.BasicArrowDamage, 1f));

        if (playerHealth != null && playerHealth.IsCloseToDeath)
            multiplier *= Mathf.Max(0f, upgrades.Apply(BowStat.LowHealthDamage, 1f));

        return multiplier;
    }

    private void ReleaseShot()
    {
        if (!isCharging)
            return;

        float charge = Charge01;
        float damageMultiplier = GetDamageMultiplier();
        bool releasedTooEarly = holdTime < minDrawTime;
        isCharging = false;
        holdTime = 0f;

        // Released too early: cancel the shot instead of firing a weak arrow.
        if (releasedTooEarly)
        {
            chargeTimer = 0f;
            return;
        }

        // Left-button shots always fire the basic arrow; right-button shots the picked special one, if a charge is left.
        bool firesSpecial = chargingSpecial && IsSpecialReady;
        if (chargingSpecial && !firesSpecial)
        {
            chargeTimer = 0f;
            return;
        }

        GameObject arrowPrefab = firesSpecial ? currentArrowPrefab : basicArrowPrefab;
        damageMultiplier *= GetUpgradeDamageMultiplier(firesSpecial);

        if (arrowPrefab == null)
            return;

        nextShotTime = Time.time + fireCooldown;

        Vector3 direction = GetShotDirection();

        Vector3 spawnPosition =
            arrowSpawn.position + direction * spawnOffset;

        GameObject arrowObject = Instantiate(
            arrowPrefab,
            spawnPosition,
            Quaternion.LookRotation(Vector3.forward, Vector3.up)
        );

        ArrowProjectile arrow =
            arrowObject.GetComponent<ArrowProjectile>();

        if (arrow == null)
        {
            Debug.LogError(
                "Arrow prefab needs an ArrowProjectile component.",
                arrowObject
            );
            animator?.SetTrigger("Shoot");

            Destroy(arrowObject);
            return;
        }

        // Each arrow type sets its own recoil in its ArrowData.
        float recoil = arrow.Data != null
            ? Mathf.Lerp(arrow.Data.minRecoil, arrow.Data.maxRecoil, charge)
            : 0f;

        // Use the player root as the owner so the arrow ignores
        // every player collider.
        GameObject shooter = movementController != null
            ? movementController.gameObject
            : gameObject;

        // Meteor shower arrows open their portal where the cursor is.
        Vector2? targetPoint = hasCursor ? (Vector2)cursorWorld : (Vector2?)null;

        arrow.Launch(
            direction,
            charge,
            shooter,
            upgrades.Apply(BowStat.FullChargeArrowSpeed, 1f),
            damageMultiplier,
            targetPoint
        );
        animator?.SetTrigger("Shoot");
        ArrowFired?.Invoke(currentArrowPrefab, charge);

        if (firesSpecial)
        {
            // Basic-arrow hits on enemies give the charge back.
            specialCharges--;
            SpecialArrowChanged?.Invoke();
        }
        else
        {
            arrow.HitTarget += OnBasicArrowHit;
        }

        // Push the player opposite the shot direction; weaker while grounded, none while sliding.
        if (movementController != null && !movementController.IsSliding)
        {
            if (movementController.IsOnGround())
                recoil *= GetGroundedRecoilMultiplier(direction);

            movementController.AddImpulse(-(Vector2)direction * recoil);
        }
    }

    /// <summary>
    /// Grounded recoil is damped, except for shots aimed down into the ground: those keep full
    /// strength so a bow jump off the ground (shoot down, then jump) carries the player as far as in the air.
    /// Inside the downward cone the multiplier is 1; across the falloff band it blends back to
    /// <see cref="groundedRecoilMultiplier"/>.
    /// </summary>
    private float GetGroundedRecoilMultiplier(Vector2 shotDirection)
    {
        if (downwardFullRecoilAngle <= 0f && downwardRecoilFalloffAngle <= 0f)
            return groundedRecoilMultiplier;

        float angleFromDown = Vector2.Angle(shotDirection, Vector2.down);
        float halfCone = downwardFullRecoilAngle * 0.5f;

        if (angleFromDown <= halfCone)
            return 1f;

        if (downwardRecoilFalloffAngle <= 0f)
            return groundedRecoilMultiplier;

        // 0 at the cone's edge, 1 at the outer edge of the falloff band.
        float t = Mathf.InverseLerp(halfCone, halfCone + downwardRecoilFalloffAngle, angleFromDown);
        return Mathf.Lerp(1f, groundedRecoilMultiplier, t);
    }

    private void OnDrawGizmosSelected()
    {
        // Shows the downward full-recoil cone (green) and its falloff band (yellow).
        const float gizmoLength = 1.5f;
        Vector3 origin = movementController != null ? movementController.transform.position : transform.position;
        float halfCone = downwardFullRecoilAngle * 0.5f;
        float outer = halfCone + downwardRecoilFalloffAngle;

        Gizmos.color = Color.green;
        Gizmos.DrawLine(origin, origin + Quaternion.Euler(0f, 0f, halfCone) * Vector3.down * gizmoLength);
        Gizmos.DrawLine(origin, origin + Quaternion.Euler(0f, 0f, -halfCone) * Vector3.down * gizmoLength);

        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(origin, origin + Quaternion.Euler(0f, 0f, outer) * Vector3.down * gizmoLength);
        Gizmos.DrawLine(origin, origin + Quaternion.Euler(0f, 0f, -outer) * Vector3.down * gizmoLength);
    }
}


