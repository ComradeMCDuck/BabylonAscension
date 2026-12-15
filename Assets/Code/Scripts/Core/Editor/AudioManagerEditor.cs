using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// AudioManager Inspector: the normal sound list, plus warnings for common bank mistakes
/// (empty or duplicate names, sounds without clips) and, in Play mode, a button to test a sound.
/// </summary>
[CustomEditor(typeof(AudioManager))]
public class AudioManagerEditor : Editor
{
    private static readonly HashSet<string> seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> problems = new List<string>();
    private SoundId testSound;

    public override void OnInspectorGUI()
    {
        var manager = (AudioManager)target;

        // The game finds the bank with Resources.Load, so a prefab that was moved or renamed
        // out of a Resources folder silently stops working. Say so loudly.
        if (EditorUtility.IsPersistent(manager) && AudioManagerEditorUtil.LoadPrefab() != manager)
        {
            EditorGUILayout.HelpBox(
                $"The game can't load this prefab, so no sounds will play. It must be named \"{AudioManager.ResourcePath}\" " +
                "and sit directly inside a folder called \"Resources\" (for example Assets/Prefabs/Resources).",
                MessageType.Error);
        }

        EditorGUILayout.HelpBox(
            "Sound bank. Each entry is a sound that scripts and SoundPlayers play by name. " +
            "This prefab loads itself automatically; don't put it in a scene.",
            MessageType.Info);

        DrawDefaultInspector();
        DrawProblems(manager);

        if (Application.isPlaying)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Test", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            testSound = DrawSoundPopup(manager, testSound);
            if (GUILayout.Button("Play", GUILayout.Width(60f)))
                AudioManager.Play(testSound);
            EditorGUILayout.EndHorizontal();
        }
    }

    private static void DrawProblems(AudioManager manager)
    {
        seen.Clear();
        problems.Clear();
        for (int i = 0; i < manager.Sounds.Count; i++)
        {
            SoundEntry entry = manager.Sounds[i];
            if (entry == null) continue;
            string label = string.IsNullOrWhiteSpace(entry.Name) ? $"Element {i}" : $"\"{entry.Name}\"";

            if (string.IsNullOrWhiteSpace(entry.Name))
                problems.Add($"{label} has no name, so nothing can play it.");
            else if (!seen.Add(entry.Name.Trim()))
                problems.Add($"{label} is used more than once; only the first one plays.");

            if (entry.Clips == null || entry.Clips.Length == 0)
                problems.Add($"{label} has no clips.");
            else if (System.Array.Exists(entry.Clips, c => c == null))
                problems.Add($"{label} has an empty clip slot.");
        }

        foreach (string problem in problems)
            EditorGUILayout.HelpBox(problem, MessageType.Warning);
    }

    private static SoundId DrawSoundPopup(AudioManager manager, SoundId current)
    {
        var names = new List<string>();
        foreach (SoundEntry entry in manager.Sounds)
        {
            if (entry != null && !string.IsNullOrWhiteSpace(entry.Name)) names.Add(entry.Name);
        }
        if (names.Count == 0) return current;

        int index = Mathf.Max(0, names.IndexOf(current.Name));
        index = EditorGUILayout.Popup(index, names.ToArray());
        return names[index];
    }
}
