using UnityEngine;

/// <summary>
/// Scene-wide entry point for one-shot sound effects, using Unity's built-in audio
/// (AudioSource/AudioListener). Replaces the former FMOD wrapper.
/// 2D sounds (UI) go through one shared AudioSource; positional sounds use
/// AudioSource.PlayClipAtPoint, which spawns a temporary source at the position.
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class AudioManager : MonoBehaviour
{
    public static AudioManager instance { get; private set; }

    private AudioSource source;

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Debug.LogError("Multiple instances of AudioManager detected.", this);
        }
        instance = this;

        // RequireComponent only adds the source when the component is added in the Editor,
        // so objects that had AudioManager before the FMOD removal need it added here.
        source = GetComponent<AudioSource>();
        if (source == null)
            source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f; // 2D: UI sounds shouldn't depend on listener position
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    /// <summary>Plays a non-positional (2D) sound, e.g. UI clicks.</summary>
    public void PlayOneShot(AudioClip clip, float volume = 1f)
    {
        if (clip == null) return;
        source.PlayOneShot(clip, volume);
    }

    /// <summary>Plays a 3D sound at a world position.</summary>
    public void PlayOneShot(AudioClip clip, Vector3 position, float volume = 1f)
    {
        if (clip == null) return;
        AudioSource.PlayClipAtPoint(clip, position, volume);
    }
}
