using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

/// <summary>
/// Lives on the Player parent (the object with PlayerController).
/// Owns the five character children: Edo, Narvaez, Santiago, Wyatt, Jaider.
/// Only one is active at a time; the parent keeps handling movement, camera and input.
///
/// Each character child is linked to a CharacterData asset (stats) by name:
/// the child called "Edo" uses the CharacterData whose Character Id is "Edo".
/// Fill the data list with: Tools > Project Setup > Create Character Data.
///
/// SETUP: Add this component to the Player. The five children are created
/// automatically (or right-click the component header > "Create Character Children").
/// Existing children are never duplicated, so it is safe to run again.
/// </summary>
[DisallowMultipleComponent]
public class PlayerCharacterRoster : MonoBehaviour
{
    public static readonly string[] CharacterNames = { "Edo", "Narvaez", "Santiago", "Wyatt", "Jaider" };

    [Tooltip("Index into the character list below that is active when the game starts (the selection screen changes it).")]
    [SerializeField] private int startingCharacter = 0;
    [Tooltip("Used only when the children are created.")]
    [SerializeField] private bool createPlaceholderModels = true;
    [SerializeField] private List<GameObject> characters = new List<GameObject>();

    [Header("Stats")]
    [Tooltip("One CharacterData asset per character. Matched to the children by Character Id.")]
    [SerializeField] private List<CharacterData> characterData = new List<CharacterData>();

    public IReadOnlyList<GameObject> Characters => characters;
    public IReadOnlyList<CharacterData> DataAssets => characterData;
    public int ActiveIndex { get; private set; } = -1;
    public GameObject ActiveCharacter => (ActiveIndex >= 0 && ActiveIndex < characters.Count) ? characters[ActiveIndex] : null;

    /// <summary>Stats of the active character. Null if no data asset is assigned to it.</summary>
    public CharacterData ActiveData { get; private set; }

    /// <summary>Fired with (index, character) whenever the active character changes.</summary>
    public event Action<int, GameObject> CharacterChanged;

    // ------------------------------------------------------------------ Runtime

    private void Awake()
    {
        if (characters.Count == 0 || characters.Exists(c => c == null))
            RefreshList();

        if (characterData.Count == 0)
            Debug.LogWarning("PlayerCharacterRoster: no CharacterData assigned, every character will use default stats. " +
                             "Run Tools > Project Setup > Create Character Data.", this);

        SetActiveCharacter(startingCharacter);
    }

    public void SetActiveCharacter(int index)
    {
        if (characters.Count == 0) return;

        index = Mathf.Clamp(index, 0, characters.Count - 1);

        for (int i = 0; i < characters.Count; i++)
        {
            if (characters[i] != null)
                characters[i].SetActive(i == index);
        }

        bool changed = index != ActiveIndex;
        ActiveIndex = index;
        ActiveData = GetData(index);

        if (changed)
            CharacterChanged?.Invoke(index, characters[index]);
    }

    public void SetActiveCharacter(string characterName)
    {
        int index = characters.FindIndex(c => c != null && c.name == characterName);
        if (index >= 0) SetActiveCharacter(index);
        else Debug.LogWarning($"PlayerCharacterRoster: no character named '{characterName}'.", this);
    }

    public void NextCharacter()
    {
        if (characters.Count == 0) return;
        SetActiveCharacter((ActiveIndex + 1) % characters.Count);
    }

    public void PreviousCharacter()
    {
        if (characters.Count == 0) return;
        SetActiveCharacter((ActiveIndex - 1 + characters.Count) % characters.Count);
    }

    /// <summary>The stats asset for the character at this index, or null if none is assigned.</summary>
    public CharacterData GetData(int index)
    {
        if (index < 0 || index >= characters.Count || characters[index] == null) return null;

        string id = characters[index].name;
        return characterData.Find(d => d != null && d.CharacterId == id);
    }

    private void RefreshList()
    {
        characters.Clear();

        foreach (string characterName in CharacterNames)
        {
            Transform child = transform.Find(characterName);
            if (child != null)
                characters.Add(child.gameObject);
            else
                Debug.LogWarning($"PlayerCharacterRoster: child '{characterName}' is missing. " +
                                 "Right-click the component header > Create Character Children.", this);
        }
    }

    // ------------------------------------------------------------------- Setup

    // Called by the editor when the component is added (or Reset is chosen).
    // Delayed so the hierarchy is not changed in the middle of adding the component.
    private void Reset()
    {
#if UNITY_EDITOR
        EditorApplication.delayCall += () =>
        {
            if (this != null) CreateCharacterChildren();
        };
#endif
    }

    [ContextMenu("Create Character Children")]
    public void CreateCharacterChildren()
    {
        foreach (string characterName in CharacterNames)
        {
            if (transform.Find(characterName) != null) continue; // already there

            var slot = new GameObject(characterName);
            slot.transform.SetParent(transform, false);

            if (createPlaceholderModels)
                AddPlaceholderModel(slot.transform);

#if UNITY_EDITOR
            if (!Application.isPlaying)
                Undo.RegisterCreatedObjectUndo(slot, "Create character " + characterName);
#endif
        }

        RefreshList();
        SetActiveCharacter(startingCharacter);

#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            EditorUtility.SetDirty(this);
            EditorSceneManager.MarkSceneDirty(gameObject.scene);
        }
#endif
    }

    private static void AddPlaceholderModel(Transform slot)
    {
        // Feet are at the slot's origin, so the capsule is lifted by half its height.
        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        body.name = "Placeholder Body";
        SafeDestroy(body.GetComponent<Collider>()); // the CharacterController on the parent does the collision
        body.transform.SetParent(slot, false);
        body.transform.localPosition = new Vector3(0f, 1f, 0f);

        // Small cube on the front so you can see which way the character faces.
        GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
        marker.name = "Placeholder Facing Marker";
        SafeDestroy(marker.GetComponent<Collider>());
        marker.transform.SetParent(slot, false);
        marker.transform.localScale = new Vector3(0.3f, 0.3f, 0.5f);
        marker.transform.localPosition = new Vector3(0f, 1.3f, 0.5f);
    }

    private static void SafeDestroy(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }
}
