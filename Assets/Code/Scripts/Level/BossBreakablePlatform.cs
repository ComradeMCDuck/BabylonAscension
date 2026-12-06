using System.Collections.Generic;
using DYP;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// A platform in a boss arena that punishes camping: while the boss fight is on, it times how long the player stands
/// on it. Once that reaches Stand Time To Mark, the platform is marked, and the boss's next attack destroys it.
/// The platform breaks when a hitbox of that attack touches it, or at the latest when the attack lands (the start of
/// its Recovery phase, e.g. when the bite's head arrives). An attack that is cancelled (boss stunned or killed) doesn't
/// count; the attack after it does. The timer never resets: leaving the platform only pauses it, so the time adds up
/// over every visit during the fight.
/// Setup: put it on the platform object with its (non-trigger) Collider2D. Breaking deactivates this object.
/// </summary>
public class BossBreakablePlatform : MonoBehaviour
{
    [Header("Standing")]
    [Tooltip("The platform's solid collider the player stands on. If empty, the first non-trigger Collider2D on this object or its children.")]
    [SerializeField] private Collider2D platformCollider;
    [Tooltip("Total seconds the player has to stand on the platform (while the boss fights, added up over every visit) before the boss's next attack destroys it.")]
    [Min(0f)]
    [SerializeField] private float standTimeToMark = 5f;
    [Tooltip("How far the player's feet may be from the platform's top and still count as standing on it, in world units.")]
    [Min(0f)]
    [SerializeField] private float footTolerance = 0.1f;

    [Header("Breaking")]
    [Tooltip("The boss whose attacks break the platform. If empty, the first BossBrain in the scene.")]
    [SerializeField] private BossBrain boss;
    [Tooltip("Break as soon as one of the attack's hitboxes touches the platform. Off = always break when the attack lands (start of its Recovery).")]
    [SerializeField] private bool breakOnHitboxTouch = true;
    [Tooltip("Optional prefab spawned at the platform's center when it breaks (debris, dust).")]
    [SerializeField] private GameObject breakEffectPrefab;
    [Tooltip("Raised when the player has stood here long enough and the next attack will break the platform. Use it for a warning (shake, cracks, sound).")]
    [SerializeField] private UnityEvent onMarked = new UnityEvent();
    [Tooltip("Raised right before the platform is deactivated.")]
    [SerializeField] private UnityEvent onBroken = new UnityEvent();
    [Tooltip("Logs when the platform is marked and broken.")]
    [SerializeField] private bool logEvents;

    private Collider2D playerCollider;
    private BasicMovementController2D playerMovement;
    private readonly List<Collider2D> bossHitboxColliders = new List<Collider2D>();
    private readonly List<DamageHitbox> bossHitboxes = new List<DamageHitbox>();

    private float standTime;
    private bool marked;
    // The attack that will break the platform: the first one the boss starts after the platform was marked.
    private BossAttack armedAttack;

    /// <summary>Seconds the player has stood here so far (stops counting once marked).</summary>
    public float StandTime => standTime;
    /// <summary>True once the boss's next attack will break the platform.</summary>
    public bool IsMarked => marked;

    private void Awake()
    {
        if (platformCollider == null)
            foreach (Collider2D c in GetComponentsInChildren<Collider2D>())
                if (!c.isTrigger) { platformCollider = c; break; }

        if (platformCollider == null)
        {
            Debug.LogError($"{name}: BossBreakablePlatform needs a non-trigger Collider2D on this object or a child. Disabling.", this);
            enabled = false;
        }
    }

    private void Start()
    {
        if (boss == null) boss = FindFirstObjectByType<BossBrain>();
        if (boss == null)
        {
            Debug.LogError($"{name}: BossBreakablePlatform found no BossBrain in the scene. Disabling.", this);
            enabled = false;
            return;
        }

        boss.GetComponentsInChildren(true, bossHitboxes);
        foreach (DamageHitbox hitbox in bossHitboxes)
            bossHitboxColliders.Add(hitbox.GetComponent<Collider2D>());

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            playerCollider = player.GetComponentInParent<Collider2D>();
            playerMovement = player.GetComponentInParent<BasicMovementController2D>();
        }

        if (playerCollider == null)
        {
            Debug.LogError($"{name}: BossBreakablePlatform found no player (tag \"Player\") with a Collider2D. Disabling.", this);
            enabled = false;
        }
    }

    private void OnDisable()
    {
        // Also runs when the platform breaks; start fresh if it is ever turned back on.
        if (boss != null) boss.AttackStarted -= OnAttackStarted;
        Disarm();
        marked = false;
        standTime = 0f;
    }

    private void FixedUpdate()
    {
        if (boss == null || playerCollider == null) return;

        if (!marked)
        {
            UpdateStandTime();
            return;
        }

        if (breakOnHitboxTouch && armedAttack != null && armedAttack.Phase == BossAttackPhase.Active && TouchesBossHitbox())
            Break();
    }

    private void UpdateStandTime()
    {
        // The time adds up over every visit; stepping off only pauses it.
        if (!boss.IsFighting || !IsPlayerStandingOnPlatform()) return;

        standTime += Time.fixedDeltaTime;
        if (standTime >= standTimeToMark) Mark();
    }

    /// <summary>Grounded, overlapping the platform on X, and with the feet at its top.</summary>
    private bool IsPlayerStandingOnPlatform()
    {
        if (playerMovement != null && !playerMovement.IsOnGround()) return false;

        Bounds player = playerCollider.bounds;
        Bounds platform = platformCollider.bounds;
        return player.max.x > platform.min.x && player.min.x < platform.max.x
            && Mathf.Abs(player.min.y - platform.max.y) <= footTolerance;
    }

    private bool TouchesBossHitbox()
    {
        for (int i = 0; i < bossHitboxes.Count; i++)
        {
            Collider2D hitCollider = bossHitboxColliders[i];
            if (bossHitboxes[i] == null || !bossHitboxes[i].IsActive) continue;
            if (hitCollider == null || !hitCollider.enabled || !hitCollider.gameObject.activeInHierarchy) continue;
            if (platformCollider.Distance(hitCollider).isOverlapped) return true;
        }
        return false;
    }

    private void Mark()
    {
        marked = true;
        boss.AttackStarted += OnAttackStarted;
        if (logEvents) Debug.Log($"{name}: player stood here {standTimeToMark:0.#} s, the boss's next attack breaks the platform.", this);
        onMarked.Invoke();
    }

    private void OnAttackStarted(BossAttack attack)
    {
        if (armedAttack != null || attack == null) return;
        armedAttack = attack;
        armedAttack.PhaseChanged += OnArmedAttackPhaseChanged;
    }

    private void OnArmedAttackPhaseChanged(BossAttack attack, BossAttackPhase phase)
    {
        // Recovery = the attack has landed. Finished without a recovery = it was cancelled, so wait for the next one.
        if (phase == BossAttackPhase.Recovery) Break();
        else if (phase == BossAttackPhase.Finished) Disarm();
    }

    private void Disarm()
    {
        if (armedAttack != null) armedAttack.PhaseChanged -= OnArmedAttackPhaseChanged;
        armedAttack = null;
    }

    private void Break()
    {
        if (logEvents) Debug.Log($"{name}: broken by {(armedAttack != null ? armedAttack.GetType().Name : "an attack")}.", this);
        if (breakEffectPrefab != null) Instantiate(breakEffectPrefab, platformCollider.bounds.center, Quaternion.identity);
        onBroken.Invoke();
        gameObject.SetActive(false); // OnDisable unsubscribes.
    }
}
