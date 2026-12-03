using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Connects the boss's behaviour to its Animator(s), so animations can be set up in the Animator window alone,
/// without touching BossBrain or the attacks. Put it on the boss root (next to BossBrain). It listens to the brain's,
/// the attacks' and BossHealth's events and writes Animator parameters. A parameter is only written when the
/// Animator has one with that exact name and type, so add only the ones you need.
///
/// Parameters (create them in the Animator's Parameters tab):
///   Every frame:
///     Float   Speed        horizontal speed, 0 = standing, 1 = full walk speed
///     Bool    IsWalking    Speed above a small threshold
///     Bool    IsGrounded
///     Bool    IsAttacking  an attack is running (windup, active or recovery)
///     Bool    IsStunned
///     Bool    IsDead
///     Int     State        0 Idle, 1 Repositioning, 2 Attacking, 3 Stunned, 4 Dead
///     Int     AttackPhase  0 Windup, 1 Active, 2 Recovery, 3 Finished (not attacking)
///   Once, when something happens:
///     Trigger BeginFight   the fight starts (player walked into the BossEncounter trigger)
///     Trigger Hit          the boss took damage
///     Trigger Stunned      the boss got stunned
///     Trigger Die          the boss died
///     Trigger AttackEnd    any attack finished
///   Per attack, named after the attack (Bite, Flamethrow, Slash, Charge, BlazingRoar):
///     Trigger Bite          windup starts (the telegraph; usually the start of the attack animation)
///     Trigger BiteActive    the attack itself starts (hitbox out)
///     Trigger BiteRecovery  the attack is over, the boss is recovering
/// Durations come from each attack's data asset (windup, recovery), so time the clips to match those.
/// </summary>
[RequireComponent(typeof(BossBrain))]
public class BossAnimationController : MonoBehaviour
{
    // Speed below which the boss counts as standing (fraction of full walk speed).
    private const float WalkThreshold = 0.05f;

    private static readonly int s_Speed = Animator.StringToHash("Speed");
    private static readonly int s_IsWalking = Animator.StringToHash("IsWalking");
    private static readonly int s_IsGrounded = Animator.StringToHash("IsGrounded");
    private static readonly int s_IsAttacking = Animator.StringToHash("IsAttacking");
    private static readonly int s_IsStunned = Animator.StringToHash("IsStunned");
    private static readonly int s_IsDead = Animator.StringToHash("IsDead");
    private static readonly int s_State = Animator.StringToHash("State");
    private static readonly int s_AttackPhase = Animator.StringToHash("AttackPhase");

    [Tooltip("Animators to drive. Every one gets the same parameters (each only those it has). If empty, all Animators under the boss are used.")]
    [SerializeField] private Animator[] animators;
    [Tooltip("Logs every trigger sent, and in Awake which parameters each Animator is missing. Handy while setting up the Animator.")]
    [SerializeField] private bool logEvents;

    private BossBrain brain;
    private BossHealth health;
    private readonly List<BossAttack> attacks = new List<BossAttack>();
    private readonly Dictionary<BossAttack, string> attackNames = new Dictionary<BossAttack, string>();
    // Per animator: name hash -> parameter type, so missing parameters are skipped without warnings.
    private readonly List<Dictionary<int, AnimatorControllerParameterType>> parameters = new List<Dictionary<int, AnimatorControllerParameterType>>();
    private BossBrain.BossState previousState = BossBrain.BossState.Idle;
    private BossAttackPhase attackPhase = BossAttackPhase.Finished;

    private void Reset()
    {
        animators = GetComponentsInChildren<Animator>(true);
    }

    private void Awake()
    {
        brain = GetComponent<BossBrain>();
        if (animators == null || animators.Length == 0) animators = GetComponentsInChildren<Animator>(true);
        if (animators.Length == 0)
        {
            Debug.LogError($"{name}: BossAnimationController found no Animator on the boss or its children. Disabling.", this);
            enabled = false;
            return;
        }

        foreach (Animator animator in animators)
        {
            var table = new Dictionary<int, AnimatorControllerParameterType>();
            if (animator != null && animator.runtimeAnimatorController != null)
                foreach (AnimatorControllerParameter parameter in animator.parameters)
                    table[parameter.nameHash] = parameter.type;
            else if (animator != null)
                Debug.LogWarning($"{name}: Animator on {animator.name} has no Animator Controller assigned.", animator);
            parameters.Add(table);
        }

        brain.StateChanged += OnStateChanged;

        GetComponentsInChildren(true, attacks);
        foreach (BossAttack attack in attacks)
        {
            attackNames[attack] = GetAttackName(attack);
            attack.PhaseChanged += OnAttackPhaseChanged;
        }

        health = GetComponentInChildren<BossHealth>();
        if (health != null) health.Damaged += OnDamaged;

        if (logEvents) LogMissingParameters();
    }

    private void OnDestroy()
    {
        if (brain != null) brain.StateChanged -= OnStateChanged;
        foreach (BossAttack attack in attacks)
            if (attack != null) attack.PhaseChanged -= OnAttackPhaseChanged;
        if (health != null) health.Damaged -= OnDamaged;
    }

    private void Update()
    {
        BossBrain.BossState state = brain.CurrentState;
        float speed = brain.Movement != null ? Mathf.Abs(brain.Movement.InputVelocity.x) / brain.MoveSpeed : 0f;

        SetFloat(s_Speed, speed);
        SetBool(s_IsWalking, speed > WalkThreshold && state != BossBrain.BossState.Dead);
        SetBool(s_IsGrounded, brain.IsOnGround);
        SetBool(s_IsAttacking, attackPhase != BossAttackPhase.Finished);
        SetBool(s_IsStunned, state == BossBrain.BossState.Stunned);
        SetBool(s_IsDead, state == BossBrain.BossState.Dead);
        SetInt(s_State, (int)state);
        SetInt(s_AttackPhase, (int)attackPhase);
    }

    private void OnStateChanged(BossBrain.BossState state)
    {
        if (previousState == BossBrain.BossState.Idle && state != BossBrain.BossState.Idle && state != BossBrain.BossState.Dead) Trigger("BeginFight");
        if (state == BossBrain.BossState.Stunned) Trigger("Stunned");
        if (state == BossBrain.BossState.Dead) Trigger("Die");
        previousState = state;
    }

    private void OnAttackPhaseChanged(BossAttack attack, BossAttackPhase phase)
    {
        attackPhase = phase;
        string attackName = attackNames[attack];

        switch (phase)
        {
            case BossAttackPhase.Windup:
                Trigger(attackName);
                break;
            case BossAttackPhase.Active:
                ResetTrigger(attackName);
                Trigger(attackName + "Active");
                break;
            case BossAttackPhase.Recovery:
                ResetTrigger(attackName + "Active");
                Trigger(attackName + "Recovery");
                break;
            case BossAttackPhase.Finished:
                // Clear leftovers, e.g. after the attack was cancelled, so they don't fire a transition later.
                ResetTrigger(attackName);
                ResetTrigger(attackName + "Active");
                ResetTrigger(attackName + "Recovery");
                Trigger("AttackEnd");
                break;
        }
    }

    private void OnDamaged(float damage)
    {
        if (brain.CurrentState != BossBrain.BossState.Dead) Trigger("Hit");
    }

    /// <summary>"BossSlashAttack" -> "Slash", "FlamethrowAttack" -> "Flamethrow".</summary>
    private static string GetAttackName(BossAttack attack)
    {
        string typeName = attack.GetType().Name;
        if (typeName.StartsWith("Boss")) typeName = typeName.Substring(4);
        if (typeName.EndsWith("Attack")) typeName = typeName.Substring(0, typeName.Length - 6);
        return typeName;
    }

    private void Trigger(string parameterName)
    {
        int hash = Animator.StringToHash(parameterName);
        bool sent = false;
        for (int i = 0; i < animators.Length; i++)
        {
            if (!Has(i, hash, AnimatorControllerParameterType.Trigger)) continue;
            animators[i].SetTrigger(hash);
            sent = true;
        }

        if (logEvents) Debug.Log($"{name}: trigger '{parameterName}'{(sent ? "" : " (no Animator has it)")}", this);
    }

    private void ResetTrigger(string parameterName)
    {
        int hash = Animator.StringToHash(parameterName);
        for (int i = 0; i < animators.Length; i++)
            if (Has(i, hash, AnimatorControllerParameterType.Trigger)) animators[i].ResetTrigger(hash);
    }

    private void SetFloat(int hash, float value)
    {
        for (int i = 0; i < animators.Length; i++)
            if (Has(i, hash, AnimatorControllerParameterType.Float)) animators[i].SetFloat(hash, value);
    }

    private void SetBool(int hash, bool value)
    {
        for (int i = 0; i < animators.Length; i++)
            if (Has(i, hash, AnimatorControllerParameterType.Bool)) animators[i].SetBool(hash, value);
    }

    private void SetInt(int hash, int value)
    {
        for (int i = 0; i < animators.Length; i++)
            if (Has(i, hash, AnimatorControllerParameterType.Int)) animators[i].SetInteger(hash, value);
    }

    private bool Has(int index, int hash, AnimatorControllerParameterType type) =>
        animators[index] != null && animators[index].isActiveAndEnabled
        && parameters[index].TryGetValue(hash, out AnimatorControllerParameterType found) && found == type;

    private void LogMissingParameters()
    {
        var names = new List<string> { "Speed", "IsWalking", "IsGrounded", "IsAttacking", "IsStunned", "IsDead", "State",
            "AttackPhase", "BeginFight", "Hit", "Stunned", "Die", "AttackEnd" };
        foreach (string attackName in attackNames.Values)
        {
            names.Add(attackName);
            names.Add(attackName + "Active");
            names.Add(attackName + "Recovery");
        }

        for (int i = 0; i < animators.Length; i++)
        {
            if (animators[i] == null) continue;
            var missing = names.FindAll(n => !parameters[i].ContainsKey(Animator.StringToHash(n)));
            Debug.Log($"{name}: Animator on '{animators[i].name}' can use these parameters but doesn't have them: {string.Join(", ", missing)}", animators[i]);
        }
    }
}
