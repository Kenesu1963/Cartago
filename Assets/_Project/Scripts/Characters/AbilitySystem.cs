using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The ability list of the active character, and the keys to cycle through it.
///
///   E (RB on gamepad) : next ability
///   Q (LB on gamepad) : previous ability
///
/// Slot 0 is always "Empty": no ability, and right click is the normal aim zoom.
/// After it come the abilities of the active character, in the order their components appear
/// on that character's object (Edo, Narvaez...). Only the selected ability is switched on.
///
///   Edo               : Empty (aim zoom), Web Swing (no zoom at all)
///   everyone else     : Empty
///
/// Each character remembers which ability it had selected.
/// You cannot switch away while an ability is busy (for example while hanging from a web).
///
/// ADDING AN ABILITY LATER: write a script that extends CharacterAbility and add it to the
/// character's object. It appears in the cycle automatically.
///
/// SETUP: add this component to the Player. It finds everything else on its own.
/// </summary>
[DisallowMultipleComponent]
public class AbilitySystem : MonoBehaviour
{
    public const string EmptyName = "Empty";

    private const float RefHeight = 1080f;

    [Header("References (auto-found if empty)")]
    [SerializeField] private PlayerInputHandler input;
    [SerializeField] private PlayerCharacterRoster roster;

    [Header("HUD")]
    [Tooltip("Shows the selected ability at the bottom of the screen.")]
    [SerializeField] private bool showHud = true;

    private readonly List<CharacterAbility> abilities = new List<CharacterAbility>();
    private readonly Dictionary<int, int> savedSelection = new Dictionary<int, int>(); // character index -> selected slot
    private int characterIndex = -1;
    private int selected; // 0 = Empty, 1.. = abilities[selected - 1]

    private GUIStyle nameStyle;
    private GUIStyle hintStyle;

    /// <summary>Number of slots for the active character, including Empty.</summary>
    public int AbilityCount => abilities.Count + 1;

    /// <summary>0 = Empty.</summary>
    public int SelectedIndex => selected;

    public string SelectedName => (selected == 0 || selected > abilities.Count || abilities[selected - 1] == null)
        ? EmptyName
        : abilities[selected - 1].DisplayName;

    /// <summary>The selected ability, or null when Empty is selected.</summary>
    public CharacterAbility SelectedAbility => (selected == 0 || selected > abilities.Count) ? null : abilities[selected - 1];

    /// <summary>Fired with (slot, name) when the selection changes, and when the character changes.</summary>
    public event Action<int, string> AbilityChanged;

    // --------------------------------------------------------------- Lifecycle

    private void Awake()
    {
        if (input == null) input = GetComponent<PlayerInputHandler>();
        if (roster == null) roster = GetComponent<PlayerCharacterRoster>();

        if (input == null || roster == null)
        {
            Debug.LogError("AbilitySystem: needs a PlayerInputHandler and a PlayerCharacterRoster on the same object (the Player).", this);
            enabled = false;
        }
    }

    private void OnEnable()
    {
        if (roster != null) roster.CharacterChanged += OnCharacterChanged;
    }

    private void OnDisable()
    {
        if (roster != null) roster.CharacterChanged -= OnCharacterChanged;
    }

    private void Start()
    {
        // The roster picked its first character before this component was listening.
        OnCharacterChanged(roster.ActiveIndex, roster.ActiveCharacter);
    }

    private void Update()
    {
        if (input.NextAbility.WasPressedThisFrame()) Cycle(1);
        if (input.PreviousAbility.WasPressedThisFrame()) Cycle(-1);
    }

    // --------------------------------------------------------------- Selection

    private void OnCharacterChanged(int index, GameObject character)
    {
        // Remember what the character we are leaving had selected.
        if (characterIndex >= 0)
            savedSelection[characterIndex] = selected;

        characterIndex = index;

        // Edo (the one with Web Swing) also gets the Web Shooter, no Inspector setup needed.
        if (character != null && character.GetComponent<WebSwingAbility>() != null
            && character.GetComponent<WebShooterAbility>() == null)
            character.AddComponent<WebShooterAbility>();
        if (character != null && character.GetComponent<WebSwingAbility>() != null
            && character.GetComponent<WebbedShooterAbility>() == null)
            character.AddComponent<WebbedShooterAbility>();

        abilities.Clear();
        if (character != null)
            abilities.AddRange(character.GetComponents<CharacterAbility>());

        selected = savedSelection.TryGetValue(index, out int saved) ? saved : 0;
        selected = Mathf.Clamp(selected, 0, abilities.Count);

        ApplySelection();
    }

    private void Cycle(int direction)
    {
        int count = abilities.Count + 1;
        if (count <= 1) return;   // only Empty: nothing to switch to
        if (IsSelectedBusy) return;

        selected = (((selected + direction) % count) + count) % count;
        ApplySelection();
    }

    private bool IsSelectedBusy
    {
        get
        {
            CharacterAbility current = SelectedAbility;
            return current != null && current.IsBusy;
        }
    }

    /// <summary>Switches on the selected ability and switches the rest off.</summary>
    private void ApplySelection()
    {
        for (int i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] != null)
                abilities[i].enabled = (i + 1 == selected);
        }

        AbilityChanged?.Invoke(selected, SelectedName);
    }

    // --------------------------------------------------------------------- HUD

    private void OnGUI()
    {
        if (!showHud || input == null || !input.GameplayEnabled) return;
        if (Event.current.type != EventType.Repaint) return;

        EnsureStyles();

        float scale = Screen.height / RefHeight;
        float virtualWidth = Screen.width / scale;

        Matrix4x4 previousMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

        const float width = 420f;
        const float height = 74f;
        Rect box = new Rect((virtualWidth - width) * 0.5f, RefHeight - height - 36f, width, height);

        FillRect(box, new Color(0f, 0f, 0f, 0.55f));
        GUI.Label(new Rect(box.x, box.y + 6f, box.width, 38f), SelectedName.ToUpperInvariant(), nameStyle);

        string hint = AbilityCount > 1
            ? $"<    {selected + 1} / {AbilityCount}    >"
            : "no other abilities yet";
        GUI.Label(new Rect(box.x, box.y + 44f, box.width, 24f), hint, hintStyle);

        GUI.matrix = previousMatrix;
    }

    private void EnsureStyles()
    {
        if (nameStyle != null) return;

        nameStyle = MakeStyle(30, FontStyle.Bold, Color.white);
        hintStyle = MakeStyle(20, FontStyle.Normal, new Color(1f, 1f, 1f, 0.6f));
    }

    private static GUIStyle MakeStyle(int size, FontStyle fontStyle, Color color)
    {
        var style = new GUIStyle(GUI.skin.label)
        {
            fontSize = size,
            fontStyle = fontStyle,
            alignment = TextAnchor.MiddleCenter,
            wordWrap = false
        };
        style.normal.textColor = color;
        return style;
    }

    private static void FillRect(Rect rect, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }
}