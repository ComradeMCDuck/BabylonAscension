using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// The one place that changes scenes: level exits, death respawns and menu buttons all go through here, so every
/// switch looks the same: freeze time, fade to black, load, then in the new scene run time again while still
/// black (so the player lands), and fade in with time running. It lives on
/// the GameManager prefab in levels; menu scenes can use it on its own. The new scene's loader picks up the black
/// screen from static state, because this object is destroyed with the old scene.
/// UI buttons: wire OnClick to <see cref="LoadScene"/>, <see cref="ReloadScene"/>, <see cref="LoadNextScene"/>,
/// <see cref="LoadMainMenu"/> or <see cref="QuitGame"/>.
/// </summary>
// Before GameManager (-2000), so the arriving black screen and frozen time are set before anything else wakes.
[DefaultExecutionOrder(-2100)]
public class SceneLoader : MonoBehaviour
{
    [Header("Scenes")]
    [Tooltip("Scene name loaded by LoadMainMenu (e.g. a pause menu's \"Main Menu\" button). Must be in the Build Profiles scene list.")]
    [SerializeField] private string mainMenuScene = "MainMenu";

    [Header("Fade")]
    [Tooltip("Full-screen black Image used for the fade. Empty = the GameManager's black panel on this object. No panel at all = scenes switch without a fade.")]
    [SerializeField] private Image fadePanel;
    [Tooltip("Seconds to fade out before loading and to fade in after loading. Uses real time, so it works while paused.")]
    [SerializeField, Min(0f)] private float fadeDuration = 0.5f;
    [Tooltip("Seconds the screen stays fully black before the next scene loads.")]
    [SerializeField, Min(0f)] private float blackScreenDuration = 0.25f;

    [Header("Arrival")]
    [Tooltip("Seconds the new scene runs, with time going, behind the black screen before it fades in. Lets the player land on the ground before being seen.")]
    [SerializeField, Min(0f)] private float arrivalHoldDuration = 0.2f;

    /// <summary>The loader of the current scene, or null if the scene has none.</summary>
    public static SceneLoader Instance { get; private set; }
    /// <summary>
    /// True from the start of a fade-out until the next scene has faded back in. Time is frozen while leaving, and
    /// runs again during the arrival (behind the black screen and through the fade-in).
    /// </summary>
    public static bool IsTransitioning { get; private set; }
    /// <summary>
    /// True from the start of a fade-out until the new scene has started. Objects destroyed meanwhile are being
    /// unloaded, not removed by the player.
    /// </summary>
    public static bool IsLeavingScene { get; private set; }
    /// <summary>
    /// The <see cref="SpawnPoint"/> id the player should appear at in the current scene, or null for the scene's
    /// default spawn. It is kept when the scene reloads, so dying respawns the player where they entered the level.
    /// </summary>
    public static string ArrivalSpawnId { get; private set; }

    /// <summary>Raised when a scene change starts, before the fade-out. GameManager uses it to close the pause menu.</summary>
    public event Action TransitionStarted;

    // Time scale to restore after the next scene fades in (e.g. a debug slow-motion value).
    private static float restoreTimeScale = 1f;

    private GameManager gameManager;
    private Coroutine routine;
    // True while this scene is arriving (black hold and fade-in). A new load may interrupt it, e.g. a death.
    private bool arriving;
    // Set once SceneManager.LoadScene is called. From then on this object is about to be destroyed and must
    // leave the static transition state alone for the next scene's loader.
    private bool loadIssued;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        IsTransitioning = false;
        IsLeavingScene = false;
        ArrivalSpawnId = null;
        restoreTimeScale = 1f;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    /// <summary>
    /// Safety net: if a scene without a SceneLoader is loaded mid-transition, nothing would ever unfreeze time.
    /// sceneLoaded runs after the new scene's Awake, so its loader (if any) has already registered.
    /// </summary>
    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        // A fresh scene starts with nothing removed yet. Covers scenes loaded without a SceneLoader, and objects
        // that scripts switch off in Awake while the scene sets itself up.
        LevelMemory.DiscardPending();

        if (!IsTransitioning) return;
        if (Instance != null && Instance.gameObject.scene == scene) return;

        Debug.LogWarning($"Scene '{scene.name}' has no SceneLoader, so it was shown without a fade-in. Add the GameManager prefab or a SceneLoader to it.");
        IsTransitioning = false;
        IsLeavingScene = false;
        Time.timeScale = restoreTimeScale;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this && Instance.gameObject.scene == gameObject.scene)
        {
            Debug.LogError($"More than one SceneLoader in the scene; disabling the one on {name}.", this);
            enabled = false;
            return;
        }
        Instance = this;

        gameManager = GetComponent<GameManager>();
        if (fadePanel == null && gameManager != null) fadePanel = gameManager.OverlayPanel;
        if (fadePanel != null) fadePanel.gameObject.SetActive(true);

        if (IsTransitioning)
        {
            // Arriving from another scene: stay black and frozen until Start has placed everything.
            Time.timeScale = 0f;
            SetFade(1f);
        }
    }

    private void Start()
    {
        if (IsTransitioning) routine = StartCoroutine(FinishArrival());
    }

    // ---- Public API (UI buttons call the void methods) ----

    /// <summary>Loads a scene by name and puts the player at its default spawn. For UI buttons.</summary>
    public void LoadScene(string sceneName) => TryLoadScene(sceneName, null);

    /// <summary>
    /// Restarts the current level, as after dying: the player appears where they entered it, and what they
    /// removed during this visit comes back (DontRespawn).
    /// </summary>
    public void ReloadScene() => TryLoadScene(gameObject.scene.path, ArrivalSpawnId, true);

    /// <summary>Loads the scene after this one in the Build Profiles scene list.</summary>
    public void LoadNextScene()
    {
        int next = gameObject.scene.buildIndex + 1;
        if (gameObject.scene.buildIndex < 0 || next >= SceneManager.sceneCountInBuildSettings)
        {
            Debug.LogError($"'{gameObject.scene.name}' has no next scene in the Build Profiles scene list.", this);
            return;
        }
        TryLoadScene(SceneUtility.GetScenePathByBuildIndex(next), null);
    }

    /// <summary>Goes to the main menu and forgets the run's progress, so starting again begins fresh.</summary>
    public void LoadMainMenu()
    {
        // Cleared after TryLoadScene, because its TransitionStarted makes GameManager capture the progress.
        if (TryLoadScene(mainMenuScene, null, true))
        {
            PlayerProgress.Clear();
            LevelMemory.Clear();
        }
    }

    public void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    /// <summary>
    /// Fades out and loads <paramref name="scene"/> (a name or an asset path from the Build Profiles list).
    /// <paramref name="spawnId"/> names the <see cref="SpawnPoint"/> to arrive at; null = the default spawn.
    /// Returns false, and does nothing, if a transition is already running or the scene can't be loaded.
    /// This counts as leaving the level alive, so what the player removed in it stays removed (DontRespawn),
    /// even when <paramref name="scene"/> is the current one (a door to another spot in the same level).
    /// </summary>
    public bool TryLoadScene(string scene, string spawnId) => TryLoadScene(scene, spawnId, false);

    /// <param name="dropRemovals">True for a death, a restart or the main menu: this visit's removals are dropped instead of kept.</param>
    private bool TryLoadScene(string scene, string spawnId, bool dropRemovals)
    {
        // An arrival can be cut short (dying while fading in); any other transition can't.
        if (!isActiveAndEnabled || (IsTransitioning && !arriving)) return false;
        if (string.IsNullOrEmpty(scene) || !Application.CanStreamedLevelBeLoaded(scene))
        {
            Debug.LogError($"Can't load scene '{scene}'. Check the name and that it is in File > Build Profiles > Scene List.", this);
            return false;
        }

        if (arriving)
        {
            // restoreTimeScale still holds the value from the previous transition; the fade continues from where it is.
            if (routine != null) StopCoroutine(routine);
            arriving = false;
        }
        else
        {
            // Read before TransitionStarted, which makes GameManager drop its paused state.
            restoreTimeScale = gameManager != null ? gameManager.GameplayTimeScale : Time.timeScale;
            if (restoreTimeScale <= 0f) restoreTimeScale = 1f;
        }

        IsTransitioning = true;
        IsLeavingScene = true;
        Time.timeScale = 0f;
        TransitionStarted?.Invoke();
        routine = StartCoroutine(FadeOutAndLoad(scene, spawnId, dropRemovals));
        return true;
    }

    // ---- Transition ----

    private IEnumerator FadeOutAndLoad(string scene, string spawnId, bool dropRemovals)
    {
        yield return FadeTo(1f);
        if (blackScreenDuration > 0f)
            yield return new WaitForSecondsRealtime(blackScreenDuration);

        // Leaving the level alive, by any exit, keeps what the player removed in it (DontRespawn), so routes that
        // loop back (a secret door to an earlier level) don't refill it. Dying drops it, so the level is full again.
        // Objects set to "When Reaching Later Level" are only kept when moving forward in the build list.
        if (dropRemovals) LevelMemory.DiscardPending();
        else LevelMemory.Commit(IsLaterInBuildList(scene));

        ArrivalSpawnId = string.IsNullOrEmpty(spawnId) ? null : spawnId;
        loadIssued = true;
        SceneManager.LoadScene(scene, LoadSceneMode.Single);
    }

    /// <summary>
    /// True if <paramref name="scene"/> (a name or an asset path) comes after the current scene in the Build
    /// Profiles scene list, i.e. the player is moving forward through the game.
    /// </summary>
    private bool IsLaterInBuildList(string scene)
    {
        int current = gameObject.scene.buildIndex;
        if (current < 0) return false;

        int target = SceneUtility.GetBuildIndexByScenePath(scene);
        // Given a bare scene name: match it against the file names in the list.
        for (int i = 0; target < 0 && i < SceneManager.sceneCountInBuildSettings; i++)
        {
            string path = SceneUtility.GetScenePathByBuildIndex(i);
            if (System.IO.Path.GetFileNameWithoutExtension(path) == scene) target = i;
        }

        return target > current;
    }

    private IEnumerator FinishArrival()
    {
        arriving = true;
        // Let the new scene's objects finish Start (GameManager moves the player to the spawn) before time runs.
        yield return null;
        // The old scene is gone by now, so from here on a destroyed object was removed in play.
        IsLeavingScene = false;
        // Time runs behind the black screen and through the fade-in, so the player is already standing when seen.
        Time.timeScale = restoreTimeScale;

        if (arrivalHoldDuration > 0f)
            yield return new WaitForSecondsRealtime(arrivalHoldDuration);

        yield return FadeTo(0f);
        routine = null;
        arriving = false;
        IsTransitioning = false;
    }

    private IEnumerator FadeTo(float target)
    {
        if (fadePanel == null) yield break;
        float start = fadePanel.color.a;
        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            SetFade(Mathf.Lerp(start, target, elapsed / fadeDuration));
            yield return null;
        }
        SetFade(target);
    }

    private void SetFade(float alpha)
    {
        if (fadePanel == null) return;
        fadePanel.color = new Color(0f, 0f, 0f, alpha);
        // Block clicks while black so menu buttons can't start a second load.
        fadePanel.raycastTarget = alpha > 0f;
    }

    private void OnDisable()
    {
        // Interrupted before the load was issued (object disabled mid-fade): don't leave the game frozen.
        if (routine != null && !loadIssued)
        {
            StopCoroutine(routine);
            IsTransitioning = false;
            IsLeavingScene = false;
            arriving = false;
            Time.timeScale = restoreTimeScale;
            SetFade(0f);
        }
        routine = null;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }
}
