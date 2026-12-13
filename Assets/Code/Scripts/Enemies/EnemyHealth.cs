using System;
using System.Collections;
using UnityEngine;

public class EnemyHealth : MonoBehaviour, IDamageable, IHazardDamageable
{
    [Header("References")]
    [SerializeField] private EntityData enemyData;
    [SerializeField] private SpriteRenderer spriteRenderer;

    [Header("Runtime Health")]
    [SerializeField] private float currentHealth;

    private bool isDead;
    /// <summary>Raised when hurt by an attack (EnemyBehavior then chases the player). Hazard damage doesn't raise it.</summary>
    public event Action Damaged;
    /// <summary>
    /// Raised when any enemy dies, with the enemy's root object (the one with EnemyBehavior), just before it is destroyed.
    /// Static, so analytics hears every enemy, including ones the DebugMenu respawns. Scene subscribers must unsubscribe in OnDisable.
    /// </summary>
    public static event Action<GameObject> Killed;
    /// <summary>
    /// Raised when any enemy dies (by any cause), with its EnemyHealth. Static so the bow can count kills for the
    /// special arrow without finding every enemy. Subscribers must unsubscribe in OnDisable.
    /// </summary>
    public static event Action<EnemyHealth> AnyKilled;
    private Color originalColor;

    // Statics survive play-mode restarts when domain reload is off.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => AnyKilled = null;
    private Coroutine damageIndication;

    private bool invulnerable;

    public float CurrentHealth => currentHealth;
    /// <summary>While true, all damage (attacks and hazards) is ignored. Set by EnemyBehavior during an ambush leap.</summary>
    public bool IsInvulnerable => invulnerable;

    public void SetInvulnerable(bool value) => invulnerable = value;
    public float MaxHealth => enemyData != null
        ? enemyData.maxHealth
        : 100f;

    private void Awake()
    {
        currentHealth = MaxHealth;

        if (enemyData == null)
        {
            Debug.LogWarning(
                $"{name}: No EntityData assigned to EnemyHealth.",
                this
            );
        }
        spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer == null)
        {
            Debug.LogWarning(
                $"{name}: No SpriteRenderer assigned to EnemyHealth.",
                this
            );
        }
        else
        {
            originalColor = spriteRenderer.color;
        }
    }

    public void TakeDamage(float damage) => ApplyDamage(damage, true);

    /// <summary>Spikes, fire and other level hazards: hurts like an attack, but doesn't alert the enemy.</summary>
    public void TakeHazardDamage(float damage) => ApplyDamage(damage, false);

    private void ApplyDamage(float damage, bool raiseDamaged)
    {
        if (isDead || invulnerable || damage <= 0f)
            return;

        currentHealth = Mathf.Max(0f, currentHealth - damage);
        
        if (spriteRenderer != null)
        {
            // Flash the sprite red to indicate damage. Restart instead of stacking flashes
            // (e.g. poison ticks), so the sprite always returns to its real color.
            if (damageIndication != null)
                StopCoroutine(damageIndication);
            damageIndication = StartCoroutine(DamageIndication());
        }

        if (raiseDamaged) Damaged?.Invoke();

        Debug.Log(
            $"{name} took {damage} damage. " +
            $"Health: {currentHealth}/{MaxHealth}"
        );

        if (currentHealth <= 0f)
            Die();
    }

    public IEnumerator DamageIndication()
    {
        float flashDuration = 1 / enemyData.damageIndicationDuration; // Duration of the flash

        while (spriteRenderer.color != Color.red)
        {
            spriteRenderer.color = new Color(Mathf.MoveTowards(spriteRenderer.color.r, Color.red.r, flashDuration * Time.deltaTime),
                                             Mathf.MoveTowards(spriteRenderer.color.g, Color.red.g, flashDuration * Time.deltaTime),
                                             Mathf.MoveTowards(spriteRenderer.color.b, Color.red.b, flashDuration * Time.deltaTime),
                                             Mathf.MoveTowards(spriteRenderer.color.a, Color.red.a, flashDuration * Time.deltaTime));
            yield return null;
        }
        while (spriteRenderer.color != originalColor)
        {
            spriteRenderer.color = new Color(Mathf.MoveTowards(spriteRenderer.color.r, originalColor.r, flashDuration * Time.deltaTime),
                                             Mathf.MoveTowards(spriteRenderer.color.g, originalColor.g, flashDuration * Time.deltaTime),
                                             Mathf.MoveTowards(spriteRenderer.color.b, originalColor.b, flashDuration * Time.deltaTime),
                                             Mathf.MoveTowards(spriteRenderer.color.a, originalColor.a, flashDuration * Time.deltaTime));
            yield return null;
        }
    }

    private void Die()
    {
        if (isDead)
            return;

        isDead = true;

        // Health sits on a child of the enemy, so remove the whole enemy, not just this object.
        EnemyBehavior enemy = GetComponentInParent<EnemyBehavior>();
        GameObject body = enemy != null ? enemy.gameObject : gameObject;

        Debug.Log($"{body.name} died!");
        AnyKilled?.Invoke(this);

        if (enemyData != null && enemyData.geniiPrefab != null)
            DropGenii(body.transform.position);

        Killed?.Invoke(body);
        Destroy(body);
    }

    // Sideways distance between the two orbs of a double drop, so they don't sit on top of each other.
    private const float DoubleDropSpacing = 0.8f;

    /// <summary>One genii, or two side by side if the player's double genii upgrade rolls it.</summary>
    private void DropGenii(Vector3 position)
    {
        // Looked up on death only (rare), because the player is recreated with every scene load.
        BowCombat bow = FindAnyObjectByType<BowCombat>();
        float doubleChance = bow != null ? bow.Upgrades.Apply(BowStat.DoubleGeniiChance, 0f) : 0f;

        if (doubleChance > 0f && UnityEngine.Random.value < doubleChance)
        {
            Vector3 offset = Vector3.right * (DoubleDropSpacing * 0.5f);
            SpawnGenii(position - offset);
            SpawnGenii(position + offset);
            return;
        }

        SpawnGenii(position);
    }

    /// <summary>Spawns one orb and starts its expiry timer. Only enemy drops expire, not genii placed in the level.</summary>
    private void SpawnGenii(Vector3 position)
    {
        GameObject orb = Instantiate(enemyData.geniiPrefab, position, Quaternion.identity);
        if (orb.TryGetComponent(out Genii genii))
            genii.StartDespawnTimer();
    }
}
