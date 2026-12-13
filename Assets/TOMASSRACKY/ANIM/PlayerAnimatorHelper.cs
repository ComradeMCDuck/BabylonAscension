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

    [Header("References")]
    [SerializeField] private BasicMovementController2D movementController;
    [SerializeField] private Animator animator;

    private void Awake()
    {
        if (movementController == null)
            movementController = GetComponentInParent<BasicMovementController2D>();

        if (animator == null)
            animator = GetComponent<Animator>();

        if (movementController == null)
            Debug.LogError("PlayerAnimatorHelper: No BasicMovementController2D found.", this);
        if (animator == null)
            Debug.LogError("PlayerAnimatorHelper: No Animator found.", this);
    }

    private void OnEnable()
    {
        if (movementController != null)
            movementController.OnJump += onJump;
        movementController.OnWallSliding += onWallSlide;
        movementController.OnWallSlidingEnd += onWallSlideEnd;
    }

    private void OnDisable()
    {
        if (movementController != null)
            movementController.OnJump -= onJump;
        movementController.OnWallSliding -= onWallSlide;
        movementController.OnWallSlidingEnd -= onWallSlideEnd;
    }

    private void Update()
    {
        if (movementController == null || animator == null) return;

        // Pass velocity floats
        Vector3 vel = movementController.InputVelocity;
        animator.SetFloat("MoveX", vel.x);
        animator.SetFloat("MoveY", vel.y);

        // Compute jump/fall booleans from the controller
        bool isJumping = !movementController.IsOnGround() && vel.y > 0f;
        bool isFalling = !movementController.IsOnGround() && vel.y < 0f;
        animator.SetBool("isJumping", isJumping);
        animator.SetBool("isFalling", isFalling);

        // Set grounded state directly from the controller
        bool grounded = movementController.IsOnGround();
        animator.SetBool(IsGroundedHash, grounded);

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
        // Jump state's "isGrounded" exit doesn't bounce straight back to MoveBlend.
        animator.SetBool(IsGroundedHash, false);
        animator.Play(JumpStateHash, 0, 0f);
    }

    private void onWallSlide(int Facing)
    {
        if (animator == null) return;
        animator.SetBool(IsWallSlidingHash, true);
    }

    private void onWallSlideEnd()
    {
        if (animator == null) return;
        animator.SetBool(IsWallSlidingHash, false);
    }

}
