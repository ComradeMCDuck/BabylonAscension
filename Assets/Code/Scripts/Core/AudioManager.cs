using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// One sound in the AudioManager's bank: a name that scripts refer to, plus the clips and
/// playback settings. Sound designers tune these in the AudioManager prefab; code only
/// knows the name.
/// </summary>
[Serializable]
public class SoundEntry
{
    // "name" is the first string field so Unity uses it as the list element's label.
    [Tooltip("Unique name that scripts and SoundPlayers use to play this sound, e.g. \"UIClick\".")]
    [SerializeField] private string name = "NewSound";

    [Tooltip("One clip is picked at random each time (never the same one twice in a row when there are several).")]
    [SerializeField] private AudioClip[] clips = Array.Empty<AudioClip>();

    [Tooltip("Base volume.")]
    [Range(0f, 1f)] [SerializeField] private float volume = 1f;

    [Tooltip("Random volume change each play, ± this amount.")]
    [Range(0f, 0.5f)] [SerializeField] private float volumeVariation = 0f;

    [Tooltip("Base pitch. 1 = original, 2 = one octave up, 0.5 = one octave down.")]
    [Range(0.1f, 3f)] [SerializeField] private float pitch = 1f;

    [Tooltip("Random pitch change each play, ± this amount. 0.05–0.1 keeps repeated sounds from feeling robotic.")]
    [Range(0f, 1f)] [SerializeField] private float pitchVariation = 0f;

    [Tooltip("0 = 2D (same loudness everywhere: UI, stingers). 1 = 3D (fades with distance from where it is played).")]
    [Range(0f, 1f)] [SerializeField] private float spatialBlend = 0f;

    [Tooltip("3D only: distance at which the sound has faded out completely.")]
    [Min(1f)] [SerializeField] private float maxDistance = 30f;

    [Tooltip("Optional Audio Mixer group (e.g. SFX, UI) so the sound follows that group's volume and effects.")]
    [SerializeField] private AudioMixerGroup mixerGroup;

    [Tooltip("Minimum seconds between two plays of this sound. Extra plays inside this time are skipped (stops hover/footstep spam).")]
    [Min(0f)] [SerializeField] private float cooldown = 0f;

    [NonSerialized] public float LastPlayTime = float.NegativeInfinity;
    [NonSerialized] public int LastClipIndex = -1;

    public string Name => name;
    public AudioClip[] Clips => clips;
    public float Volume => volume;
    public float VolumeVariation => volumeVariation;
    // Guards against a 0 pitch (silent) if an element was added before defaults applied.
    public float Pitch => pitch > 0f ? pitch : 1f;
    public float PitchVariation => pitchVariation;
    public float SpatialBlend => spatialBlend;
    public float MaxDistance => maxDistance;
    public AudioMixerGroup MixerGroup => mixerGroup;
    public float Cooldown => cooldown;
}

/// <summary>
/// The game's sound bank and one-shot player, built on Unity's AudioSource.
/// It lives as a prefab at Resources/AudioManager and creates itself the first time a sound is
/// played, then persists across scenes, so no scene needs to contain it.
/// Play sounds by name: <c>AudioManager.Play("UIClick")</c>, or with a <see cref="SoundId"/>
/// field (shows a dropdown of the bank in the Inspector).
/// </summary>
public class AudioManager : MonoBehaviour
{
    /// <summary>Path of the prefab inside a Resources folder.</summary>
    public const string ResourcePath = "AudioManager";

    /// <summary>Upper bound on simultaneous one-shots; further plays are dropped.</summary>
    private const int MaxVoices = 32;

    [Tooltip("The sound bank. Each entry is one named sound that scripts can play.")]
    [SerializeField] private List<SoundEntry> sounds = new List<SoundEntry>();

    private static AudioManager instance;
    private static bool isQuitting;

    private readonly Dictionary<string, SoundEntry> lookup = new Dictionary<string, SoundEntry>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> warnedMissing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly List<AudioSource> voices = new List<AudioSource>();

    public IReadOnlyList<SoundEntry> Sounds => sounds;

    /// <summary>The running AudioManager, created from the Resources prefab on first use.</summary>
    public static AudioManager Instance
    {
        get
        {
            if (instance == null && !isQuitting)
                CreateInstance();
            return instance;
        }
    }

    // Static state must be reset when Domain Reload is disabled in Enter Play Mode settings.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        isQuitting = false;
    }

    private static void CreateInstance()
    {
        AudioManager prefab = Resources.Load<AudioManager>(ResourcePath);
        if (prefab == null)
        {
            Debug.LogError($"AudioManager: no prefab found at Resources/{ResourcePath}. Sounds will not play.");
            instance = new GameObject("AudioManager (missing prefab)").AddComponent<AudioManager>();
            return;
        }
        Instantiate(prefab).name = prefab.name;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Debug.LogWarning("AudioManager: a second AudioManager was found and removed. It loads itself from Resources; don't place one in a scene.", this);
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);
        Application.quitting += OnQuitting;
        BuildLookup();
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        instance = null;
        Application.quitting -= OnQuitting;
    }

    private static void OnQuitting() => isQuitting = true;

    private void BuildLookup()
    {
        lookup.Clear();
        foreach (SoundEntry entry in sounds)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Name)) continue;
            if (!lookup.TryAdd(entry.Name.Trim(), entry))
                Debug.LogWarning($"AudioManager: duplicate sound name \"{entry.Name}\"; only the first one is used.", this);
        }
    }

    /// <summary>Plays a bank sound. 3D sounds play at the AudioManager's position, so pass a position for those.</summary>
    public static void Play(SoundId sound) => Instance?.PlayInternal(sound, null);

    /// <summary>Plays a bank sound at a world position (only matters when its Spatial Blend is above 0).</summary>
    public static void Play(SoundId sound, Vector3 position) => Instance?.PlayInternal(sound, position);

    /// <summary>True if the bank has a sound with this name.</summary>
    public static bool Has(SoundId sound) => Instance != null && sound.IsSet && instance.lookup.ContainsKey(sound.Name.Trim());

    private void PlayInternal(SoundId sound, Vector3? position)
    {
        if (!sound.IsSet) return;

        if (!lookup.TryGetValue(sound.Name.Trim(), out SoundEntry entry))
        {
            if (warnedMissing.Add(sound.Name))
            {
                string hint = sounds.Count == 0
                    ? $" The bank is empty: the AudioManager prefab was not loaded. It must be named \"{ResourcePath}\" and sit directly inside a folder called Resources."
                    : string.Empty;
                Debug.LogWarning($"AudioManager: no sound named \"{sound.Name}\" in the bank.{hint}", this);
            }
            return;
        }

        AudioClip clip = PickClip(entry);
        if (clip == null) return;

        // Unscaled so cooldowns still work while the game is paused (timeScale 0).
        float now = Time.unscaledTime;
        if (now - entry.LastPlayTime < entry.Cooldown) return;

        AudioSource voice = GetFreeVoice();
        if (voice == null) return;
        entry.LastPlayTime = now;

        voice.transform.position = position ?? transform.position;
        voice.clip = clip;
        voice.outputAudioMixerGroup = entry.MixerGroup;
        voice.volume = Mathf.Clamp01(entry.Volume + UnityEngine.Random.Range(-entry.VolumeVariation, entry.VolumeVariation));
        voice.pitch = Mathf.Max(0.1f, entry.Pitch + UnityEngine.Random.Range(-entry.PitchVariation, entry.PitchVariation));
        voice.spatialBlend = entry.SpatialBlend;
        voice.maxDistance = entry.MaxDistance;
        voice.Play();
    }

    /// <summary>Random clip, avoiding an immediate repeat when there is more than one.</summary>
    private static AudioClip PickClip(SoundEntry entry)
    {
        AudioClip[] clips = entry.Clips;
        if (clips == null || clips.Length == 0) return null;
        if (clips.Length == 1) return clips[0];

        int index;
        if (entry.LastClipIndex < 0 || entry.LastClipIndex >= clips.Length)
        {
            index = UnityEngine.Random.Range(0, clips.Length);
        }
        else
        {
            // Pick among the other clips by skipping over the last one.
            index = UnityEngine.Random.Range(0, clips.Length - 1);
            if (index >= entry.LastClipIndex) index++;
        }
        entry.LastClipIndex = index;
        return clips[index];
    }

    private AudioSource GetFreeVoice()
    {
        foreach (AudioSource voice in voices)
        {
            if (!voice.isPlaying) return voice;
        }
        if (voices.Count >= MaxVoices) return null;

        var child = new GameObject($"Voice {voices.Count}");
        child.transform.SetParent(transform, false);
        AudioSource source = child.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 1f;
        voices.Add(source);
        return source;
    }
}
