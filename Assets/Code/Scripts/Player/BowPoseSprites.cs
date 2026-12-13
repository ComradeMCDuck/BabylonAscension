using System;
using UnityEngine;

/// <summary>
/// Shows the rig's sprite variants for the current bow pose (holding, charging, full draw)
/// and hides the others, based on <see cref="UpperBodyAimRig.DrawAmount"/>, so the sprites
/// change in step with the draw arm, including its spring-back after a shot.
///
/// Only the renderers are toggled, never the GameObjects, so Sprite Skins and bones keep
/// running. List only the layers that change between poses; anything not listed (head,
/// shared arm parts) is left alone. A renderer listed in several poses stays visible in all
/// of them. Animation clips must not key SpriteRenderer.enabled on these sprites, or the
/// Animator and this script will fight over them.
/// </summary>
[DefaultExecutionOrder(ExecutionOrder)]
public class BowPoseSprites : MonoBehaviour
{
    // After UpperBodyAimRig (-50), which updates the draw amount in its LateUpdate.
    private const int ExecutionOrder = -40;

    [Serializable]
    private struct Pose
    {
        [Tooltip("Only for the Inspector, e.g. Holding, Charging, Full Draw.")]
        public string name;
        [Tooltip("This pose shows from this draw amount up, until a pose with a higher value takes over. 0 = resting, 1 = full draw.")]
        [Range(0f, 1f)] public float minDraw;
        [Tooltip("Sprites visible in this pose. They're hidden in every pose that doesn't list them.")]
        public SpriteRenderer[] sprites;
    }

    [Tooltip("Supplies the draw amount. Found on this object or its parents when empty.")]
    [SerializeField] private UpperBodyAimRig aimRig;
    [Tooltip("Bow poses. The one with the highest Min Draw at or below the current draw amount is shown.")]
    [SerializeField] private Pose[] poses =
    {
        new Pose { name = "Holding", minDraw = 0f, sprites = Array.Empty<SpriteRenderer>() },
        new Pose { name = "Charging", minDraw = 0.01f, sprites = Array.Empty<SpriteRenderer>() },
        new Pose { name = "Full Draw", minDraw = 0.66f, sprites = Array.Empty<SpriteRenderer>() },
    };

    // -1 = nothing applied yet, so the first frame always sets every sprite.
    private int currentPose = -1;

    /// <summary>Index of the pose currently shown, or -1 before the first update.</summary>
    public int CurrentPose => currentPose;

    private void Awake()
    {
        if (aimRig == null)
            aimRig = GetComponentInParent<UpperBodyAimRig>();

        if (aimRig == null)
        {
            Debug.LogError("BowPoseSprites needs an UpperBodyAimRig for the draw amount.", this);
            enabled = false;
            return;
        }

        if (poses == null || poses.Length == 0)
        {
            Debug.LogError("BowPoseSprites has no poses set up.", this);
            enabled = false;
        }
    }

    private void OnEnable()
    {
        // Re-apply after being switched off, in case something else changed the sprites meanwhile.
        currentPose = -1;
    }

    private void LateUpdate()
    {
        int pose = PoseFor(aimRig.DrawAmount);
        if (pose == currentPose) return;

        ShowPose(pose);
        currentPose = pose;
    }

    private int PoseFor(float draw)
    {
        int best = 0;
        float bestMin = float.NegativeInfinity;

        for (int i = 0; i < poses.Length; i++)
        {
            float min = poses[i].minDraw;
            if (min <= draw && min > bestMin)
            {
                best = i;
                bestMin = min;
            }
        }

        return best;
    }

    private void ShowPose(int index)
    {
        // Hide everything first, then show the pose's own sprites, so shared sprites end up visible.
        for (int i = 0; i < poses.Length; i++)
            SetVisible(poses[i].sprites, false);

        SetVisible(poses[index].sprites, true);
    }

    private static void SetVisible(SpriteRenderer[] sprites, bool visible)
    {
        if (sprites == null) return;

        foreach (SpriteRenderer sprite in sprites)
        {
            if (sprite != null)
                sprite.enabled = visible;
        }
    }
}
