using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Draws a <see cref="SoundId"/> as a dropdown of the AudioManager prefab's sound names, plus a
/// button that opens the bank, so nobody has to type sound names by hand.
/// </summary>
[CustomPropertyDrawer(typeof(SoundId))]
public class SoundIdDrawer : PropertyDrawer
{
    private const string NoneLabel = "(None)";
    private const float ButtonWidth = 40f;

    private static readonly List<string> options = new List<string>();

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        SerializedProperty nameProp = property.FindPropertyRelative("name");
        AudioManager bank = AudioManagerEditorUtil.LoadPrefab();

        EditorGUI.BeginProperty(position, label, property);
        Rect fieldRect = EditorGUI.PrefixLabel(position, label);
        Rect popupRect = new Rect(fieldRect.x, fieldRect.y, fieldRect.width - ButtonWidth - 2f, fieldRect.height);
        Rect buttonRect = new Rect(popupRect.xMax + 2f, fieldRect.y, ButtonWidth, fieldRect.height);

        if (bank == null)
        {
            // No bank to list: fall back to typing the name.
            nameProp.stringValue = EditorGUI.TextField(popupRect, nameProp.stringValue);
            EditorGUI.LabelField(buttonRect, new GUIContent("?", $"No AudioManager prefab at Resources/{AudioManager.ResourcePath}"));
            EditorGUI.EndProperty();
            return;
        }

        options.Clear();
        options.Add(NoneLabel);
        foreach (SoundEntry entry in bank.Sounds)
        {
            if (entry != null && !string.IsNullOrWhiteSpace(entry.Name) && !options.Contains(entry.Name))
                options.Add(entry.Name);
        }

        string current = nameProp.stringValue;
        int index = string.IsNullOrWhiteSpace(current) ? 0 : options.IndexOf(current);
        int missingIndex = -1;
        if (index < 0)
        {
            // Keep a name that is no longer in the bank visible, so it can be noticed and fixed.
            options.Add($"{current} (missing!)");
            index = missingIndex = options.Count - 1;
        }

        EditorGUI.showMixedValue = nameProp.hasMultipleDifferentValues;
        EditorGUI.BeginChangeCheck();
        int picked = EditorGUI.Popup(popupRect, index, options.ToArray());
        if (EditorGUI.EndChangeCheck())
        {
            if (picked == 0) nameProp.stringValue = string.Empty;
            else if (picked != missingIndex) nameProp.stringValue = options[picked];
        }
        EditorGUI.showMixedValue = false;

        if (GUI.Button(buttonRect, new GUIContent("Bank", "Select the AudioManager prefab to edit the sound bank")))
        {
            Selection.activeObject = bank.gameObject;
            EditorGUIUtility.PingObject(bank.gameObject);
        }

        EditorGUI.EndProperty();
    }
}

internal static class AudioManagerEditorUtil
{
    public static AudioManager LoadPrefab() => Resources.Load<AudioManager>(AudioManager.ResourcePath);
}
