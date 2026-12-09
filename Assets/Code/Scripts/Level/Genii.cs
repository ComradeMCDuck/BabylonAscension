using UnityEngine;

/// <summary>
/// A genii orb dropped by a dead enemy. The player collects it by touching it, which adds genii and heals a little.
/// Needs a trigger collider and a layer that touches the player's layer (e.g. "Triggers", like the altar).
/// Orbs dropped by enemies expire (see <see cref="StartDespawnTimer"/>). Orbs placed in the level, such as
/// secret rewards, never do.
/// </summary>
[RequireComponent(typeof(Collider2D))]
public class Genii : MonoBehaviour
{
    [Tooltip("Genii added to the player's inventory when collected.")]
    [SerializeField, Min(1)] private int value = 1;
    [Tooltip("Health given to the player when collected, never above their max. 0 = no healing.")]
    [SerializeField, Min(0f)] private float healAmount = 10f;

    [Header("Hover")]
    [Tooltip("Height above the ground the genii floats at.")]
    [SerializeField, Min(0f)] private float hoverHeight = 0.75f;
    [Tooltip("Speed (units per second) the genii sinks or rises to its hover height after spawning. 0 = jump there instantly.")]
    [SerializeField, Min(0f)] private float settleSpeed = 4f;
    [Tooltip("How far below the spawn point to look for ground. If none is found, the genii stays where it spawned.")]
    [SerializeField, Min(0f)] private float maxGroundDistance = 30f;
    [Tooltip("Layers the genii hovers above. Empty = Environment.")]
    [SerializeField] private LayerMask groundLayers;

    [Header("Despawn (enemy drops only)")]
    [Tooltip("Seconds an enemy-dropped genii lasts before it disappears. Genii placed in the level never expire.")]
    [SerializeField, Min(0.1f)] private float lifetime = 15f;
    [Tooltip("Seconds left on the timer when the genii starts fading in and out as a warning.")]
    [SerializeField, Min(0f)] private float fadeWarningTime = 5f;
    [Tooltip("Lowest alpha reached in each fade (0 = fully invisible, 1 = no fade).")]
    [SerializeField, Range(0f, 1f)] private float fadeMinAlpha = 0.15f;
    [Tooltip("Seconds per fade out-and-in when the warning starts (slowest pulse).")]
    [SerializeField, Min(0.05f)] private float slowestPulsePeriod = 1.2f;
    [Tooltip("Seconds per fade out-and-in at the very end (fastest pulse). The pulse never gets faster than this, so keep it long enough that the genii pulses instead of flashing.")]
    [SerializeField, Min(0.05f)] private float fastestPulsePeriod = 0.35f;

    private bool collected;
    private Vector3 hoverPosition;

    private bool despawning;
    private float timeLeft;
    // Accumulated pulse angle, so a changing pulse speed doesn't make the alpha jump.
    private float pulsePhase;
    private SpriteRenderer[] sprites;
    private float[] baseAlphas;

    public int Value => value;
    public bool IsDespawning => despawning;

    /// <summary>
    /// Starts the expiry countdown. Called by whatever drops the genii (enemies), so genii placed by hand in a
    /// level (secret rewards) stay forever.
    /// </summary>
    public void StartDespawnTimer()
    {
        despawning = true;
        timeLeft = lifetime;
        pulsePhase = 0f;
    }

    private void Awake()
    {
        var trigger = GetComponent<Collider2D>();
        if (!trigger.isTrigger)
        {
            Debug.LogWarning("Genii's collider should be a trigger; making it one.", this);
            trigger.isTrigger = true;
        }

        if (groundLayers.value == 0)
            groundLayers = LayerMask.GetMask("Environment");

        sprites = GetComponentsInChildren<SpriteRenderer>(true);
        baseAlphas = new float[sprites.Length];
        for (int i = 0; i < sprites.Length; i++)
            baseAlphas[i] = sprites[i].color.a;
    }

    private void Start()
    {
        // Find the ground under the spawn point once; enemies dying in the air (e.g. Kilili) drop their genii to it.
        hoverPosition = transform.position;
        RaycastHit2D ground = Physics2D.Raycast(transform.position, Vector2.down, maxGroundDistance, groundLayers);
        if (ground.collider != null)
            hoverPosition.y = ground.point.y + hoverHeight;

        if (settleSpeed <= 0f)
            transform.position = hoverPosition;
    }

    private void Update()
    {
        if (transform.position != hoverPosition)
            transform.position = Vector3.MoveTowards(transform.position, hoverPosition, settleSpeed * Time.deltaTime);

        if (despawning && !collected)
            TickDespawn(Time.deltaTime);
    }

    /// <summary>
    /// Counts down and, in the last <see cref="fadeWarningTime"/> seconds, fades the sprites out and back in.
    /// The pulse speeds up from the slowest to the fastest period as time runs out, but never goes faster than
    /// the fastest period, so it reads as a pulse rather than a flash.
    /// </summary>
    private void TickDespawn(float deltaTime)
    {
        timeLeft -= deltaTime;
        if (timeLeft <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        if (fadeWarningTime <= 0f || timeLeft > fadeWarningTime)
            return;

        // 0 when the warning starts, 1 when the timer runs out.
        float urgency = 1f - timeLeft / fadeWarningTime;
        float period = Mathf.Lerp(slowestPulsePeriod, Mathf.Min(fastestPulsePeriod, slowestPulsePeriod), urgency);
        pulsePhase += deltaTime / period * (2f * Mathf.PI);

        // Cosine starts at 1, so the first fade begins from fully visible instead of popping.
        float visible = 0.5f + 0.5f * Mathf.Cos(pulsePhase);
        float alpha = Mathf.Lerp(fadeMinAlpha, 1f, visible);
        for (int i = 0; i < sprites.Length; i++)
        {
            if (sprites[i] == null) continue;
            Color c = sprites[i].color;
            c.a = baseAlphas[i] * alpha;
            sprites[i].color = c;
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (collected) return;

        var inventory = other.GetComponentInParent<GeniiInventory>();
        if (inventory == null && other.attachedRigidbody != null)
            inventory = other.attachedRigidbody.GetComponent<GeniiInventory>();
        if (inventory == null) return;

        // Several player colliders can enter in the same step; only count the genii once.
        collected = true;
        inventory.Add(value);

        // Health can sit on the player's root or on a child next to the inventory.
        Health health = inventory.GetComponentInParent<Health>();
        if (health == null) health = inventory.GetComponentInChildren<Health>();
        if (health != null) health.Heal(healAmount);

        Destroy(gameObject);
    }
}
