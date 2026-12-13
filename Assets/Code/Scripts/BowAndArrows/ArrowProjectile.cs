using System;
using System.Collections.Generic;
using DYP;
using UnityEngine;

/// <summary>
/// 2D projectile shared by the player's bow and ranged enemies (just a sprite, no Rigidbody or Collider needed).
/// It moves itself and sweeps a circle along its path every physics step, so it can't tunnel
/// through thin colliders and also hits kinematic Rigidbody2Ds, which kinematic-vs-kinematic trigger callbacks would miss.
/// Gravity pulls it into an arc. The player launches it with a charge and its ArrowData (gravity scales with the charge);
/// enemies launch it with their EntityData and aim higher to make up for the drop.
/// </summary>
public class ArrowProjectile : MonoBehaviour
{
    // Distance kept from a surface after bouncing, so the next sweep doesn't start inside it.
    private const float BounceSkin = 0.01f;
    // A split copy must leave the wall at least this steeply (dot with the surface normal), or it would hit the
    // same wall on the next step and split again right there.
    private const float MinSplitLeaveDot = 0.1f;

    [Header("Lifetime")]
    [Tooltip("Seconds before the projectile is destroyed when launched by the bow. Enemy launches use EntityData.projectileLifetime.")]
    [SerializeField] private float lifetime = 5f;

    [Header("Arrow Data")]
    [Tooltip("Damage, speed, knockback and bounces for bow shots. Enemy launches only take the bounce count from it (if assigned).")]
    [SerializeField] private ArrowData arrowData;

    [Header("Collision")]
    [Tooltip("Layers a bow shot can hit: its targets and the environment. Defaults to \"Enemy\" and \"Environment\" if left empty.")]
    [SerializeField] private LayerMask hitLayers;
    [Tooltip("Layers an enemy shot can hit, so the same prefab works for both sides. Defaults to \"Player\", \"Triggers\" and \"Environment\" if left empty.")]
    [SerializeField] private LayerMask enemyShotHitLayers;
    [Tooltip("Layers the projectile bounces off (or stops on when out of bounces). Defaults to \"Environment\" if left empty.")]
    [SerializeField] private LayerMask environmentLayers;
    [Tooltip("Extra layers checked only for ArrowTarget components (shootable lamps, switches). Anything else on them is ignored. Defaults to \"Ignore Raycast\" if left empty.")]
    [SerializeField] private LayerMask arrowTargetLayers;
    [Tooltip("Radius of the circle swept along the projectile's path.")]
    [SerializeField] private float radius = 0.1f;
    [Tooltip("Rotate the sprite so its local X axis points along the flight direction.")]
    [SerializeField] private bool alignToDirection = true;

    private Vector2 direction;
    private float speed;
    private float gravity;
    private float damage;
    // The bow's charge multiplier, also applied to explosion damage. 1 for enemy shots.
    private float damageMultiplier = 1f;
    private float knockback;
    private int remainingBounces;
    private int remainingPenetrations;
    // Hydra splits left. While above 0 the arrow pierces every enemy without using penetrations.
    private int remainingSplits;
    // Time.time at which the projectile is destroyed, so split copies get the rest of its lifetime, not a new one.
    private float destroyTime;
    // Characters already hit by this projectile, so a penetrating shot can't hit the same one twice.
    private readonly HashSet<Transform> hitCharacters = new HashSet<Transform>();
    // Armor this projectile pierced, so it isn't hit again while passing through.
    private readonly HashSet<EnemyArmor> ignoredArmor = new HashSet<EnemyArmor>();
    // Armor the arrow was just deflected off. A moving enemy can push its armor over the arrow on the next steps,
    // so starting inside this armor is ignored until the arrow is out; after that it can deflect off it again.
    private EnemyArmor escapingArmor;
    // ArrowTargets this projectile already passed, so one that doesn't stop it isn't hit again on later steps.
    private readonly HashSet<ArrowTarget> hitArrowTargets = new HashSet<ArrowTarget>();
    private GameObject owner;
    private LayerMask activeHitLayers;
    private bool firedByPlayer;
    private bool launched;
    // Meteor shower arrows fly to the aimed point: this is the distance still left to it.
    private bool hasTargetPoint;
    private float distanceToTarget;

    /// <summary>
    /// Raised each time this projectile damages something (a direct hit or an explosion), once per target.
    /// BowCombat uses it to recharge the special arrows when a basic arrow hits. Split copies don't inherit listeners.
    /// </summary>
    public event Action<ArrowProjectile> HitTarget;

    // Reused buffers for explosions, to avoid allocating every time one goes off.
    private static readonly List<Collider2D> s_ExplosionOverlaps = new List<Collider2D>();
    private static readonly Dictionary<Transform, (Collider2D collider, float distance)> s_ExplosionTargets =
        new Dictionary<Transform, (Collider2D collider, float distance)>();

    // Reused buffer for every hit along one physics step.
    private static readonly List<RaycastHit2D> s_StepHits = new List<RaycastHit2D>();

    public ArrowData Data => arrowData;
    public int RemainingBounces => remainingBounces;
    public int RemainingPenetrations => remainingPenetrations;
    public int RemainingSplits => remainingSplits;
    public bool IsExplosive => arrowData != null && arrowData.IsExplosive;

    private void Awake()
    {
        if (hitLayers.value == 0)
            hitLayers = LayerMask.GetMask("Enemy", "Environment");

        if (enemyShotHitLayers.value == 0)
            enemyShotHitLayers = LayerMask.GetMask("Player", "Triggers", "Environment");

        if (environmentLayers.value == 0)
            environmentLayers = LayerMask.GetMask("Environment");

        if (arrowTargetLayers.value == 0)
            arrowTargetLayers = LayerMask.GetMask("Ignore Raycast");
    }

    /// <summary>
    /// Bow shot: speed, knockback and gravity scale with the charge (0..1) between ArrowData's min and max.
    /// Damage is ArrowData's base damage times damageMultiplier, which the bow works out from how long it was held;
    /// explosion damage gets the same multiplier.
    /// maxSpeedMultiplier scales ArrowData's max speed (bow upgrades), so a full charge gets the whole bonus.
    /// targetPoint is where the player aimed; only meteor shower arrows use it (they open their portal there).
    /// </summary>
    public void Launch(
        Vector3 direction,
        float charge,
        GameObject shooter,
        float maxSpeedMultiplier = 1f,
        float damageMultiplier = 1f,
        Vector2? targetPoint = null)
    {
        if (arrowData == null)
        {
            Debug.LogError("ArrowProjectile needs an ArrowData asset assigned.", this);
            Destroy(gameObject);
            return;
        }

        this.damageMultiplier = Mathf.Max(0f, damageMultiplier);
        damage = arrowData.baseDamage * this.damageMultiplier;
        speed = Mathf.Lerp(arrowData.minArrowSpeed, arrowData.maxArrowSpeed * maxSpeedMultiplier, charge);
        knockback = Mathf.Lerp(arrowData.minKnockback, arrowData.maxKnockback, charge);
        gravity = Mathf.Lerp(arrowData.minChargeGravity, arrowData.maxChargeGravity, charge);

        // Copy the count so the shared ArrowData asset is never modified.
        remainingBounces = Mathf.Max(0, arrowData.bounces);
        remainingPenetrations = Mathf.Max(0, arrowData.penetrations);
        remainingSplits = Mathf.Max(0, arrowData.splitBounces);
        activeHitLayers = hitLayers;
        firedByPlayer = true;

        Begin(direction, shooter, lifetime);

        // Measured along the flight line, so a sway-turned shot still opens the portal level with the cursor.
        if (arrowData.IsMeteorShower && targetPoint.HasValue)
        {
            hasTargetPoint = true;
            distanceToTarget = Mathf.Max(0f, Vector2.Dot(targetPoint.Value - (Vector2)transform.position, this.direction));
        }
    }

    /// <summary>
    /// Enemy shot at a target position, using the enemy's attack stats. The speed is fixed, so the enemy
    /// aims higher to make up for projectileGravity.
    /// </summary>
    public void Launch(Vector2 targetPosition, EntityData data, GameObject shooter)
    {
        damage = data.attackDamage;
        damageMultiplier = 1f;
        speed = data.attackSpeed;
        gravity = data.projectileGravity;
        knockback = 0f;
        remainingBounces = arrowData != null ? Mathf.Max(0, arrowData.bounces) : 0;
        remainingPenetrations = arrowData != null ? Mathf.Max(0, arrowData.penetrations) : 0;
        remainingSplits = arrowData != null ? Mathf.Max(0, arrowData.splitBounces) : 0;
        activeHitLayers = enemyShotHitLayers;
        firedByPlayer = false;

        // Direction is fixed once, at launch.
        Begin(GetAimDirection(targetPosition - (Vector2)transform.position), shooter, data.projectileLifetime);
    }

    /// <summary>
    /// Enemy shot with explicit stats, for attacks that keep their tuning outside EntityData (boss attacks).
    /// It flies along launchDirection; with shotGravity 0 that is a straight line.
    /// </summary>
    public void LaunchInDirection(
        Vector2 launchDirection,
        float shotSpeed,
        float shotDamage,
        float lifeSeconds,
        GameObject shooter,
        float shotGravity = 0f)
    {
        damage = shotDamage;
        damageMultiplier = 1f;
        speed = shotSpeed;
        gravity = shotGravity;
        knockback = 0f;
        remainingBounces = arrowData != null ? Mathf.Max(0, arrowData.bounces) : 0;
        remainingPenetrations = arrowData != null ? Mathf.Max(0, arrowData.penetrations) : 0;
        remainingSplits = arrowData != null ? Mathf.Max(0, arrowData.splitBounces) : 0;
        activeHitLayers = enemyShotHitLayers;
        firedByPlayer = false;

        Begin(launchDirection.sqrMagnitude > 0.0001f ? launchDirection : Vector2.right, shooter, lifeSeconds);
    }

    /// <summary>
    /// Launch direction that makes the arc pass through the target offset, using the flatter of the two angles that do.
    /// Out of reach, it shoots at 45 degrees (the farthest-reaching angle) toward the target, so the arrow lands short.
    /// </summary>
    private Vector2 GetAimDirection(Vector2 toTarget)
    {
        if (toTarget.sqrMagnitude < 0.0001f) return Vector2.right;

        float dx = Mathf.Abs(toTarget.x);
        float dy = toTarget.y;
        float side = toTarget.x < 0f ? -1f : 1f;

        // No drop, or straight up/down: aim right at it.
        if (gravity <= 0f || speed <= 0f || dx < 0.0001f) return toTarget;

        // Projectile motion: tan(angle) = (v^2 - sqrt(v^4 - g(g dx^2 + 2 dy v^2))) / (g dx). The minus sign is the flat shot.
        float v2 = speed * speed;
        float discriminant = v2 * v2 - gravity * (gravity * dx * dx + 2f * dy * v2);
        if (discriminant < 0f) return new Vector2(side, 1f);

        float tanAngle = (v2 - Mathf.Sqrt(discriminant)) / (gravity * dx);
        return new Vector2(side, tanAngle);
    }

    private void Begin(Vector2 launchDirection, GameObject shooter, float lifeSeconds)
    {
        owner = shooter;
        direction = launchDirection.normalized;
        hitCharacters.Clear();
        ignoredArmor.Clear();
        hitArrowTargets.Clear();
        escapingArmor = null;

        // Make the projectile's local X axis follow its travel direction.
        if (alignToDirection) transform.right = direction;

        launched = true;
        destroyTime = Time.time + lifeSeconds;
        Destroy(gameObject, lifeSeconds);
    }

    /// <summary>
    /// Turns a fresh copy of this projectile (made by Instantiate in Split) into a flying copy of the source.
    /// Instantiate only copies serialized fields, so the flight state is copied here. The copy has the same splits
    /// left, so each copy keeps splitting on its own. It doesn't copy which enemies the source hit, so it can
    /// hit them again (Split clears that for the source too).
    /// </summary>
    private void BeginAsSplitCopy(ArrowProjectile source, Vector2 newDirection)
    {
        speed = source.speed;
        gravity = source.gravity;
        damage = source.damage;
        damageMultiplier = source.damageMultiplier;
        knockback = source.knockback;
        remainingBounces = source.remainingBounces;
        remainingPenetrations = source.remainingPenetrations;
        remainingSplits = source.remainingSplits;
        activeHitLayers = source.activeHitLayers;
        firedByPlayer = source.firedByPlayer;

        Begin(newDirection, source.owner, Mathf.Max(0.01f, source.destroyTime - Time.time));

        ignoredArmor.UnionWith(source.ignoredArmor);
        hitArrowTargets.UnionWith(source.hitArrowTargets);
    }

    private void FixedUpdate()
    {
        if (!launched)
            return;

        // Half the step's gravity before moving and half after, so the flight follows the exact arc enemies aim with.
        ApplyGravity(Time.fixedDeltaTime * 0.5f);

        Vector2 position = transform.position;
        float step = speed * Time.fixedDeltaTime;

        // A meteor shower arrow stops exactly on the aimed point.
        bool reachesTarget = hasTargetPoint && step >= distanceToTarget;
        if (reachesTarget) step = distanceToTarget;

        // Collect everything along this step (not just the first hit), so a penetrating
        // shot can pass through several targets and still find the wall behind them.
        ContactFilter2D filter = new ContactFilter2D();
        filter.SetLayerMask(activeHitLayers.value | arrowTargetLayers.value);
        filter.useTriggers = Physics2D.queriesHitTriggers;

        s_StepHits.Clear();
        Physics2D.CircleCast(position, radius, direction, filter, s_StepHits, step);
        s_StepHits.Sort((a, b) => a.distance.CompareTo(b.distance));

        // Kept only while this step still starts inside it (set again below), or by a new deflection.
        EnemyArmor escaping = escapingArmor;
        escapingArmor = null;

        foreach (RaycastHit2D hit in s_StepHits)
        {
            if (IsOwner(hit.collider))
                continue;

            if (hit.collider.TryGetComponent(out ArrowTarget arrowTarget) && hitArrowTargets.Add(arrowTarget)
                && arrowTarget.TryHit(this, firedByPlayer) && arrowTarget.StopsArrow)
            {
                StopAt(hit);
                return;
            }

            // Arrow-target layers are only there for ArrowTargets; a target on a normal hit layer
            // (e.g. Environment) still gets the usual bounce or damage below.
            if ((activeHitLayers.value & (1 << hit.collider.gameObject.layer)) == 0)
                continue;

            if (IsEnvironment(hit.collider))
            {
                HandleEnvironmentHit(hit);
                return;
            }

            // Invulnerable (e.g. leaping in from an ambush): fly straight through it, armor included.
            IDamageable passTarget = FindDamageable(hit.collider);
            if (passTarget != null && passTarget.IsInvulnerable)
                continue;

            // A meteor shower arrow that hits an enemy on the way opens its portal there instead of at the aimed point.
            // It deals no damage itself (armor included); the meteors do that.
            if (hasTargetPoint)
            {
                OpenMeteorPortal(hit.centroid);
                return;
            }

            // Checked before hitCharacters: a deflected arrow may come back and hit the same enemy's unarmored side.
            EnemyArmor armor = hit.collider.GetComponent<EnemyArmor>();
            if (armor != null && armor.isActiveAndEnabled)
            {
                if (ignoredArmor.Contains(armor))
                    continue;

                // Still inside the armor it just deflected off (the enemy moved it over the arrow): let it fly out.
                if (armor == escaping && hit.distance <= 0f)
                {
                    escapingArmor = armor;
                    continue;
                }

                if (HandleArmorHit(hit, armor))
                    return;

                continue;
            }

            // Already hit by this projectile (its other colliders, or still overlapping after penetrating it).
            if (hitCharacters.Contains(GetCharacter(hit.collider)))
                continue;

            if (HandleTargetHit(hit))
                return;
        }

        MoveTo(position + direction * step);

        if (hasTargetPoint)
        {
            distanceToTarget -= step;
            if (reachesTarget)
            {
                OpenMeteorPortal(transform.position);
                return;
            }
        }

        ApplyGravity(Time.fixedDeltaTime * 0.5f);
    }

    /// <summary>Ends a meteor shower arrow's flight and opens its portal at the given point.</summary>
    private void OpenMeteorPortal(Vector2 point)
    {
        // Destroy is deferred to the end of the frame; stop here so a second physics step can't open another portal.
        launched = false;
        hasTargetPoint = false;
        MeteorPortal.Open(arrowData, new Vector3(point.x, point.y, transform.position.z), owner, GetComponent<SpriteRenderer>());
        Destroy(gameObject);
    }

    private void ApplyGravity(float time)
    {
        if (gravity <= 0f) return;

        Vector2 velocity = direction * speed + Vector2.down * (gravity * time);
        speed = velocity.magnitude;
        if (speed > 0.0001f) direction = velocity / speed;
        if (alignToDirection) transform.right = direction;
    }

    // The character a collider belongs to: everything under the Rigidbody2D the collider is attached to.
    internal static Transform GetCharacter(Collider2D other)
    {
        return other.attachedRigidbody != null
            ? other.attachedRigidbody.transform
            : other.transform.root;
    }

    internal static IDamageable FindDamageable(Collider2D other)
    {
        // Health can sit on a sibling child of the character (player and enemies both do this),
        // so search the whole character.
        IDamageable target = other.GetComponentInParent<IDamageable>();
        if (target == null)
            target = GetCharacter(other).GetComponentInChildren<IDamageable>();

        return target;
    }

    /// <summary>
    /// Damages and knocks back every target within ArrowData.explosionRadius.
    /// Damage and knockback fall off linearly from the center values to the edge values,
    /// measured to the closest point of each target's collider. Knockback pushes away from the center.
    /// hitArmor is the armor the arrow exploded on, if any; its enemy takes reduced damage.
    /// </summary>
    private void Explode(Vector2 center, EnemyArmor hitArmor = null)
    {
        // Destroy is deferred to the end of the frame; stop here so a second physics step can't explode again.
        launched = false;

        float explosionRadius = arrowData.explosionRadius;

        if (arrowData.explosionEffect != null)
        {
            GameObject effect = Instantiate(
                arrowData.explosionEffect,
                new Vector3(center.x, center.y, transform.position.z),
                Quaternion.identity);

            if (arrowData.explosionEffectDuration > 0f)
                Destroy(effect, arrowData.explosionEffectDuration);
        }

        // Only targets get hurt, never the environment.
        ContactFilter2D filter = new ContactFilter2D();
        filter.SetLayerMask(activeHitLayers.value & ~environmentLayers.value);
        filter.useTriggers = Physics2D.queriesHitTriggers;

        s_ExplosionOverlaps.Clear();
        Physics2D.OverlapCircle(center, explosionRadius, filter, s_ExplosionOverlaps);

        // A character can have several colliders; keep the one closest to the center.
        s_ExplosionTargets.Clear();
        foreach (Collider2D col in s_ExplosionOverlaps)
        {
            if (IsOwner(col))
                continue;

            // Walls shield targets behind them.
            if (IsBlockedFromExplosion(center, col))
                continue;

            float distance = Vector2.Distance(center, col.ClosestPoint(center));
            Transform character = GetCharacter(col);

            if (!s_ExplosionTargets.TryGetValue(character, out var closest) || distance < closest.distance)
                s_ExplosionTargets[character] = (col, distance);
        }

        foreach (var pair in s_ExplosionTargets)
        {
            Collider2D col = pair.Value.collider;
            float falloff = Mathf.Clamp01(pair.Value.distance / explosionRadius);

            IDamageable target = FindDamageable(col);
            // Invulnerable (e.g. leaping in from an ambush): no damage, no knockback, no special charge back.
            if (target != null && target.IsInvulnerable)
                continue;

            if (target != null)
            {
                float armorMultiplier = hitArmor != null && pair.Key == hitArmor.Character ? hitArmor.ExplosionDamageMultiplier : 1f;
                target.TakeDamage(Mathf.Lerp(arrowData.explosionCenterDamage, arrowData.explosionEdgeDamage, falloff)
                                  * armorMultiplier * damageMultiplier, DamageKind.Projectile);
                HitTarget?.Invoke(this);
            }

            float explosionKnockback = Mathf.Lerp(arrowData.explosionCenterKnockback, arrowData.explosionEdgeKnockback, falloff);

            if (explosionKnockback > 0f)
            {
                Vector2 away = (Vector2)pair.Key.position - center;
                Vector2 pushDirection = away.sqrMagnitude > 0.0001f ? away.normalized : direction;

                ApplyKnockback(col, pushDirection * explosionKnockback);
            }
        }

        Destroy(gameObject);
    }

    /// <summary>
    /// True if environment is in the way of both the collider's closest point and its center,
    /// so a target peeking out from behind cover still gets hit.
    /// </summary>
    private bool IsBlockedFromExplosion(Vector2 center, Collider2D col)
    {
        return Physics2D.Linecast(center, col.ClosestPoint(center), environmentLayers).collider != null
            && Physics2D.Linecast(center, col.bounds.center, environmentLayers).collider != null;
    }

    /// <summary>
    /// Damages and knocks back the hit target. Returns true if the projectile stopped
    /// (exploded or out of penetrations), false if it penetrates and keeps flying.
    /// </summary>
    private bool HandleTargetHit(RaycastHit2D hit)
    {
        if (IsExplosive)
        {
            Explode(hit.centroid);
            return true;
        }

        Collider2D other = hit.collider;
        hitCharacters.Add(GetCharacter(other));

        IDamageable target = FindDamageable(other);

        if (target != null)
        {
            target.TakeDamage(damage, DamageKind.Projectile);
            HitTarget?.Invoke(this);
        }

        if (knockback > 0f)
            ApplyKnockback(other, direction * knockback);

        // A splitting arrow pierces every enemy for free until its splits are used up.
        if (remainingSplits > 0)
            return false;

        // Penetrate: use one and keep flying, weaker for the next enemy (Piercing arrow halves it).
        if (remainingPenetrations > 0)
        {
            remainingPenetrations--;
            if (arrowData != null) damage *= arrowData.penetrationDamageMultiplier;
            return false;
        }

        // Destroy is deferred to the end of the frame; stop here so a second physics step can't hit again.
        launched = false;
        Destroy(gameObject);
        return true;
    }

    /// <summary>
    /// Characters move with the same 2D controller as the player, so knockback normally goes through it.
    /// A flying enemy has that controller switched off, so its flight takes the push instead.
    /// A boss decides itself how much of the push it takes (BossData.knockbackMultiplier).
    /// </summary>
    internal static void ApplyKnockback(Collider2D target, Vector2 impulse)
    {
        BossBrain boss = target.GetComponentInParent<BossBrain>();
        if (boss != null)
        {
            boss.ApplyKnockback(impulse);
            return;
        }

        EnemyFlight flight = target.GetComponentInParent<EnemyFlight>();
        if (flight != null && flight.IsFlying)
        {
            flight.ApplyKnockback(impulse);
            return;
        }

        BasicMovementController2D targetMovement = target.GetComponentInParent<BasicMovementController2D>();
        if (targetMovement != null)
            targetMovement.ApplyKnockback(impulse);
    }

    /// <summary>Ends the flight on an ArrowTarget that stops arrows. Explosive arrows explode there.</summary>
    private void StopAt(RaycastHit2D hit)
    {
        if (IsExplosive)
        {
            Explode(hit.centroid);
            return;
        }

        if (hasTargetPoint)
        {
            OpenMeteorPortal(hit.centroid);
            return;
        }

        // Destroy is deferred to the end of the frame; stop here so a second physics step can't hit again.
        launched = false;
        Destroy(gameObject);
    }

    private bool IsOwner(Collider2D other)
    {
        // Ignore the shooter and its children.
        return owner != null &&
            (other.gameObject == owner ||
             other.transform.IsChildOf(owner.transform));
    }

    // Returns true if the collider is on a layer that the projectile should bounce off of.
    private bool IsEnvironment(Collider2D other)
    {
        return (environmentLayers.value & (1 << other.gameObject.layer)) != 0;
    }

    private void HandleEnvironmentHit(RaycastHit2D hit)
    {
        // Splits come first and don't use the normal bounces; those start once the splits run out.
        if (remainingSplits > 0)
        {
            remainingSplits--;
            Split(hit);
            return;
        }

        if (remainingBounces <= 0)
        {
            // Explode (or open the portal) just off the surface, so nothing starts inside the wall that was hit.
            if (IsExplosive)
                Explode(hit.centroid + hit.normal * BounceSkin);
            else if (hasTargetPoint)
                OpenMeteorPortal(hit.centroid + hit.normal * BounceSkin);
            else
                Destroy(gameObject);
            return;
        }

        remainingBounces--;
        Deflect(hit);
    }

    /// <summary>
    /// Player arrow hitting an enemy's armor. Explosive arrows explode (the armored enemy takes reduced damage),
    /// arrows with penetrations left use one to pierce it, and everything else deflects without using a bounce.
    /// Returns true if the projectile stopped or deflected (ending this step), false if it pierced and keeps flying.
    /// </summary>
    private bool HandleArmorHit(RaycastHit2D hit, EnemyArmor armor)
    {
        if (IsExplosive)
        {
            Explode(hit.centroid, armor);
            return true;
        }

        // Splits left pierce armor for free, the same as they pierce enemies.
        if (remainingSplits > 0 || remainingPenetrations > 0)
        {
            if (remainingSplits <= 0) remainingPenetrations--;
            ignoredArmor.Add(armor);
            return false;
        }

        // Started the step inside the armor (e.g. shot point-blank): the cast has no real surface normal,
        // so send the arrow straight back and let it leave the armor instead of bouncing inside it forever.
        if (hit.distance <= 0f)
        {
            direction = -direction;
            if (alignToDirection) transform.right = direction;
            escapingArmor = armor;
            return true;
        }

        Deflect(hit);
        escapingArmor = armor;
        return true;
    }

    private void Deflect(RaycastHit2D hit)
    {
        // Mirror the direction around the surface normal, like a pool ball:
        // Example: hitting the ground at 30 degrees leaves it at 150 degrees.
        direction = Vector2.Reflect(direction, hit.normal).normalized;
        if (alignToDirection) transform.right = direction;

        // Stop just off the surface; the rest of the flight continues next step.
        MoveTo(hit.centroid + hit.normal * BounceSkin);
    }

    /// <summary>
    /// Hydra split: bounces off the wall like Deflect, then Split Count - 1 copies are made. All of them fly out
    /// spread evenly over Split Angle around the mirrored direction. remainingSplits must already count this split.
    /// </summary>
    private void Split(RaycastHit2D hit)
    {
        Vector2 mirrored = Vector2.Reflect(direction, hit.normal).normalized;
        int count = arrowData != null ? Mathf.Max(1, arrowData.splitCount) : 2;
        float halfAngle = arrowData != null ? arrowData.splitAngle * 0.5f : 0f;

        MoveTo(hit.centroid + hit.normal * BounceSkin);

        // After a split every arrow may hit the enemies this one already hit (copies start with an empty list).
        hitCharacters.Clear();

        // This arrow takes the first direction; each copy gets one of the others.
        for (int i = count - 1; i >= 0; i--)
        {
            float angle = count > 1 ? Mathf.Lerp(-halfAngle, halfAngle, i / (float)(count - 1)) : 0f;
            Vector2 splitDirection = GetSplitDirection(mirrored, angle, hit.normal);

            if (i == 0)
            {
                direction = splitDirection;
                if (alignToDirection) transform.right = direction;
                break;
            }

            GameObject copyObject = Instantiate(gameObject, transform.position, transform.rotation);
            copyObject.GetComponent<ArrowProjectile>().BeginAsSplitCopy(this, splitDirection);
        }
    }

    /// <summary>The mirrored direction turned by angle, kept pointing away from the wall.</summary>
    private static Vector2 GetSplitDirection(Vector2 mirrored, float angle, Vector2 normal)
    {
        Vector2 turned = Quaternion.Euler(0f, 0f, angle) * mirrored;

        // Turned into the wall (a grazing hit): mirror it back out.
        if (Vector2.Dot(turned, normal) < MinSplitLeaveDot)
            turned = Vector2.Reflect(turned, normal);

        // Still almost along the wall: push it off so it leaves the surface.
        if (Vector2.Dot(turned, normal) < MinSplitLeaveDot)
            turned += normal * MinSplitLeaveDot;

        return turned.normalized;
    }

    private void MoveTo(Vector2 position)
    {
        transform.position = new Vector3(position.x, position.y, transform.position.z);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, radius);

        if (IsExplosive)
        {
            Gizmos.color = new Color(1f, 0.4f, 0f);
            Gizmos.DrawWireSphere(transform.position, arrowData.explosionRadius);
        }
    }
}
