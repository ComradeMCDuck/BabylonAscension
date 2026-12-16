using System;
using UnityEngine;

/// <summary>
/// A reference to a sound in the AudioManager's bank, by name. As an Inspector field it shows a
/// dropdown of the bank's sounds, so scripts never hold AudioClips themselves.
/// Strings convert implicitly: <c>AudioManager.Play("UIClick")</c>.
/// </summary>
[Serializable]
public struct SoundId
{
    [SerializeField] private string name;

    public SoundId(string name) { this.name = name; }

    public string Name => name;
    public bool IsSet => !string.IsNullOrWhiteSpace(name);

    public static implicit operator SoundId(string name) => new SoundId(name);
    public override string ToString() => name;
}
