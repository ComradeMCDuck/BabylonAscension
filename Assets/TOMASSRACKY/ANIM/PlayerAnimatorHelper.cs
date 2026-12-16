using UnityEngine;
using DYP;

// Attach to the same GameObject that has Animator, BowCombat.
[RequireComponent(typeof(Animator))]
public class PlayerAnimatorHelper : MonoBehaviour
{
    /// <summary>Full path of the jump state inside the InAir sub-state machine of Anim.controller.</summary>
    private static readonly int JumpStateHash = Animator.StringToHash("Base Layer.InAir.Jump");
    private static readonly int IsGroundedHash = Animator.StringToHash("isGrounded");
    private static readonly int IsWallSlidingHash = Animator.StringToHash("isWallSliding");
    private static readonly int IsDrawingInPlaceHash = Animator.StringToHash("isDrawingInPlace");
    private static readonly int IsDashingHash = Animator.StringToHash("isDashing");
    // Slower than this counts as standing still.
    private const float MinMoveSpeed = 0.01f;

    [Header("References")]
    [SerializeField] private BasicMovementController2D movementController;
    [SerializeField] private Animator animator;
    [Tooltip("Supplies the charging state. Found in children when empty.")]
    [SerializeField] private BowCombat bowCombat;

    [Header("Timing")]
    [Tooltip("Seconds the walk cycle keeps playing after the player stops, so quick taps and turns don't flicker to idle.")]
    [SerializeField, Min(0f)] private float idleDelay = 0.1f;
    [Tooltip("Seconds the standing bow pose stays after the shot, so the release is visible and recoil doesn't show as running.")]
    [SerializeField, Min(0f)] private float releaseHoldTime = 0.25f;
    [Tooltip("Seconds the player has to cling to a wall before the wall slide pose shows, so brushing a wall doesn't trigger it. Only the visuals wait; sliding and wall jumping work right away.")]
    [SerializeField, Min(0f)] private float wallSlideDelay = 0.15f;

    private float lastWalkVelocityX;
    private float lastWalkTime = float.NegativeInfinity;
    private float lastChargeTime = float.NegativeInfinity;
    private float wallSlideStartTime;
    private float dashProgress;

    /// <summary>True once the current wall slide has lasted long enough for its pose to show.</summary>
    public bool IsWallSlideShown => movementController != null
        && movementController.IsState(MotorState.WallSliding)
        && Time.time - wallSlideStartTime >= wallSlideDelay;

    private void Awake()
    {
        if (movementController == null)
            movementController = GetComponentInParent<BasicMovementController2D>();

        if (animator == null)
            animator = GetComponent<Animator>();

        if (bowCombat == null)
            bowCombat = GetComponentInChildren<BowCombat>();

        if (movementController == null)
            Debug.LogError("PlayerAnimatorHelper: No BasicMovementController2D found.", this);
        if (animator == null)
            Debug.LogError("PlayerAnimatorHelper: No Animator found.", this);
        if (bowCombat == null)
            Debug.LogError("PlayerAnimatorHelper: No BowCombat found, the standing charge pose won't play.", this);
    }

    private void OnEnable()
    {
        if (movementController != null)
            movementController.OnJump += onJump;
        movementController.OnWallSliding += onWallSlide;

        movementController.OnDash += onDash;
        movementController.OnDashEnd += onDashEnd;
    }

    private void OnDisable()
    {
        if (movementController != null)
            movementController.OnJump -= onJump;
        movementController.OnWallSliding -= onWallSlide;

        movementController.OnDash -= onDash;
        movementController.OnDashEnd -= onDashEnd;
    }

    private void Update()
    {
        if (movementController == null || animator == null) return;

        // Pass velocity floats
        Vector3 vel = movementController.InputVelocity;
        animator.SetFloat("MoveX", GetBufferedMoveX(vel.x));
        animator.SetFloat("MoveY", vel.y);

        // Compute jump/fall booleans from the controller
        bool isJumping = !movementController.IsOnGround() && vel.y > 0f;
        bool isFalling = !movementController.IsOnGround() && vel.y < 0f;
        animator.SetBool("isJumping", isJumping);
        animator.SetBool("isFalling", isFalling);

        // Set grounded state directly from the controller
        bool grounded = movementController.IsOnGround();
        animator.SetBool(IsGroundedHash, grounded);
        animator.SetBool(IsDrawingInPlaceHash, IsDrawingInPlace(grounded));
        animator.SetBool(IsWallSlidingHash, IsWallSlideShown);
    }

    /// <summary>
    /// Velocity for the idle/walk blend. The controller stops dead when the keys are let go, so for a
    /// moment after walking the last walking speed is passed on instead of 0. Only walking by input
    /// starts that delay, not recoil or knockback.
    /// </summary>
    private float GetBufferedMoveX(float velocityX)
    {
        if (Mathf.Abs(velocityX) > MinMoveSpeed)
        {
            if (movementController.MoveInput.x != 0f)
            {
                lastWalkVelocityX = velocityX;
                lastWalkTime = Time.time;
            }
            return velocityX;
        }

        return IsInIdleDelay() ? lastWalkVelocityX : velocityX;
    }

    private bool IsInIdleDelay() => Time.time - lastWalkTime < idleDelay;

    /// <summary>
    /// True while the bow is drawn (and shortly after the shot) with the player standing on the ground.
    /// Goes by input rather than velocity, so the recoil push doesn't cut the pose short.
    /// </summary>
    private bool IsDrawingInPlace(bool grounded)
    {
        bool charging = bowCombat != null && bowCombat.IsCharging;
        if (charging)
            lastChargeTime = Time.time;

        return grounded
            && (charging || Time.time - lastChargeTime < releaseHoldTime)
            && movementController.MoveInput.x == 0f
            && !IsInIdleDelay()
            && !movementController.IsSliding
            && !movementController.IsState(MotorState.Dashing);
    }

    /// <summary>
    /// OnJump fires for every jump (ground, coyote, air, ledge, ladder and wall jump), so the
    /// jump sprites restart from the first frame each time, even when already in the air.
    /// The Jump clip doesn't loop, so it holds its last frame until the player lands.
    /// </summary>
    private void onJump()
    {
        if (animator == null) return;

        // The controller can still report ground contact until its next move; clear it so the
        // Jump state's ground exits don't bounce straight back to MoveBlend or StandCharge.
        animator.SetBool(IsGroundedHash, false);
        animator.SetBool(IsDrawingInPlaceHash, false);
        animator.SetBool(IsWallSlidingHash, false);
        animator.SetBool(IsDashingHash, false);
        animator.Play(JumpStateHash, 0, 0f);
    }

    private void onWallSlide(int Facing)
    {
        wallSlideStartTime = Time.time;
    }

    private void onDash(int facing)
    {
        if (animator == null) return;

        animator.SetBool(IsDashingHash, true);

        // Optional: pass dash direction to the Animator.
        //animator.SetInteger("DashDirection", facing);
    }

    private void onDashEnd()
    {
        if (animator == null) return;

        animator.SetBool(IsDashingHash, false);
        //animator.SetFloat("DashProgress", 0f);

        dashProgress = 0f;
    }
}
