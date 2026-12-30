using UnityEngine;

/// <summary>
/// Everything that makes one character different from the others.
/// One asset per character, stored in Assets/_Project/Data/Characters/[Name]/.
/// Abilities and skill trees will be added here later.
///
/// Create them all at once with: Tools > Project Setup > Create Character Data
/// (or one by one with: Assets > Create > Characters > Character Data).
/// </summary>
[CreateAssetMenu(fileName = "NewCharacter_Data", menuName = "Characters/Character Data")]
public class CharacterData : ScriptableObject
{
    public const float MinWeight = 1f;
    public const float MaxWeight = 10f;

    [Header("Identity")]
    [Tooltip("Must match the name of the character's child object under the Player (Edo, Narvaez, Santiago, Wyatt, Jaider).")]
    [SerializeField] private string characterId;
    [SerializeField] private string displayName;
    [SerializeField] private Color accentColor = Color.white;

    [Header("Stats")]
    [Range(MinWeight, MaxWeight)]
    [Tooltip("Heavier characters fall faster. 1 = floats down, 10 = drops like a rock.")]
    [SerializeField] private float weight = 5f;

    [Tooltip("Height of the jump in meters. Everyone jumps the same height by default; weight only changes how quickly you rise and fall.")]
    [SerializeField, Min(0.1f)] private float jumpHeight = 1.6f;

    [Range(1, 5)]
    [Tooltip("How many jumps you get before you must land. 1 = normal jump, 2 = double jump, 3 = triple jump.")]
    [SerializeField] private int maxJumps = 1;

    [Tooltip("Press jump while facing a wall up close to stick to it and crawl.")]
    [SerializeField] private bool canWallCrawl = false;

    public bool CanWallCrawl => canWallCrawl;
    public string CharacterId => characterId;
    public string DisplayName => string.IsNullOrEmpty(displayName) ? characterId : displayName;
    public Color AccentColor => accentColor;
    public float Weight => weight;
    public float JumpHeight => jumpHeight;
    public int MaxJumps => maxJumps;
}