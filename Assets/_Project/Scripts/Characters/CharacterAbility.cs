using UnityEngine;

/// <summary>
/// Base class for everything a character can do with the ability button (right click).
///
/// HOW IT FITS TOGETHER
///   - An ability is a component on the character's object (Edo, Narvaez...), a child of the Player.
///   - AbilitySystem lists them, in the order the components appear on that object,
///     and switches them with Q / E. Only the SELECTED ability is switched on (enabled).
///   - So an ability can simply do its work in Update, OnEnable and OnDisable: it only runs
///     while it is selected, and OnDisable is the place to clean up.
///
/// ADDING A NEW ABILITY
///   1. Write a script that extends CharacterAbility and give it a DefaultName.
///   2. Add it to the character's object. It shows up in the Q / E cycle automatically.
/// </summary>
public abstract class CharacterAbility : MonoBehaviour
{
    [Header("Ability")]
    [Tooltip("Name shown on screen. Leave empty to use the default name.")]
    [SerializeField] private string displayName;

    /// <summary>The name used when no display name is typed in the Inspector.</summary>
    protected abstract string DefaultName { get; }

    public string DisplayName => string.IsNullOrEmpty(displayName) ? DefaultName : displayName;

    /// <summary>
    /// True while the ability is in use (for example, hanging from a web).
    /// The player cannot switch to another ability until it ends.
    /// </summary>
    public virtual bool IsBusy => false;
}