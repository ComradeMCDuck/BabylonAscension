using UnityEngine;

/// <summary>
/// Plays AudioManager bank sounds without code. Add it to any object, then call
/// <see cref="Play"/> from a UnityEvent (Button OnClick, Event Trigger, etc.) or
/// <see cref="PlaySound(string)"/> from an Animation Event. Sounds play at this object's
/// position, which matters only for 3D sounds.
/// </summary>
public class SoundPlayer : MonoBehaviour
{
    [Tooltip("The sound that Play() plays.")]
    [SerializeField] private SoundId sound;

    [Tooltip("Play the sound automatically whenever this object is enabled.")]
    [SerializeField] private bool playOnEnable;

    private void OnEnable()
    {
        if (playOnEnable) Play();
    }

    /// <summary>Plays the sound chosen in the Inspector.</summary>
    public void Play() => AudioManager.Play(sound, transform.position);

    /// <summary>Plays a sound by its bank name. Handy for Animation Events (footsteps, swings).</summary>
    public void PlaySound(string soundName) => AudioManager.Play(soundName, transform.position);
}
