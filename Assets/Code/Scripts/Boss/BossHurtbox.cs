using UnityEngine;

/// <summary>
/// Extra hit area of the boss (a neck joint, the head): arrows and explosions that hit a collider on this object
/// damage the boss's BossHealth, optionally scaled (e.g. a weak spot). Needed because these parts move on their own,
/// outside the boss's body collider, and the head's DamageHitbox sits on "Ignore Raycast", which arrows don't hit.
/// Setup: put it next to a Collider2D you shape yourself (e.g. a CircleCollider2D). On Awake it moves the object to
/// the "Enemy" layer (the layer player arrows hit) and makes its colliders triggers, so they never block movement or
/// the boss's own wall checks. The colliders attach to the boss's Rigidbody2D, so an arrow still counts the boss as
/// one target (a piercing arrow hits it once, an explosion damages it once).
/// Copies made with Instantiate (e.g. BossNeck's extra joints) carry it and the collider along.
/// </summary>
public class BossHurtbox : MonoBehaviour, IDamageable
{
    [Tooltip("Damage taken here is multiplied by this before it reaches the boss (e.g. 1.5 for a weak spot on the head).")]
    [SerializeField, Min(0f)] private float damageMultiplier = 1f;

    private BossHealth health;

    public bool IsInvulnerable => health == null || health.IsDead || health.Invulnerable;

    private void Awake()
    {
        BossBrain brain = GetComponentInParent<BossBrain>();
        health = brain != null ? brain.GetComponentInChildren<BossHealth>(true) : null;
        if (health == null)
        {
            Debug.LogError($"{name}: BossHurtbox must be under a boss (a BossBrain) that has a BossHealth. Disabling.", this);
            enabled = false;
            return;
        }

        Collider2D[] colliders = GetComponents<Collider2D>();
        if (colliders.Length == 0)
            Debug.LogWarning($"{name}: BossHurtbox has no Collider2D on its object, so arrows can't hit it. Add one (e.g. a CircleCollider2D).", this);

        int enemyLayer = LayerMask.NameToLayer("Enemy");
        if (enemyLayer >= 0) gameObject.layer = enemyLayer;

        foreach (Collider2D c in colliders) c.isTrigger = true;
    }

    public void TakeDamage(float damage)
    {
        if (!enabled || IsInvulnerable) return;
        health.TakeDamage(damage * damageMultiplier);
    }
}
