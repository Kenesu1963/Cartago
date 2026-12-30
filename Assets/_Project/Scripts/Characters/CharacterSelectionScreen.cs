using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Character selection prompt shown when the game starts.
/// Shows one card per character (name and colour) and lets the player pick one.
///
/// Controls (fixed for now, they do not use the rebindable gameplay keys):
///   Browse : A / D, Left / Right arrows, D-Pad, left stick, or hover with the mouse
///   Select : Enter, Space, A button, Start, or click a card
///
/// It opens at game start, and again whenever the player presses R (Y on gamepad)
/// to switch character. The game is frozen while it is open.
///
/// SETUP: create an empty GameObject (e.g. "CharacterSelection") and add this component.
/// It finds the roster and input handler on its own.
///
/// While the screen is open, gameplay input is switched off and the cursor is free.
/// This is a simple code-drawn placeholder UI; the selection logic is separate from the
/// drawing code at the bottom, so the look can be replaced later without touching it.
/// </summary>
[DefaultExecutionOrder(10)]
public class CharacterSelectionScreen : MonoBehaviour
{
    // The screen is laid out for a 1080-pixel-tall canvas and scaled to the real resolution.
    private const float RefHeight = 1080f;
    private const float MaxCardWidth = 300f;
    private const float CardHeight = 310f;
    private const float CardGap = 30f;
    private const float SideMargin = 60f;
    private const float CardTop = 640f;

    [Header("References (auto-found if empty)")]
    [SerializeField] private PlayerCharacterRoster roster;
    [SerializeField] private PlayerInputHandler input;

    [Header("Behaviour")]
    [Tooltip("Untick to skip the screen while testing. The roster's Starting Character is used instead.")]
    [SerializeField] private bool showOnStart = true;
    [Tooltip("Shows the highlighted character on the player behind the menu.")]
    [SerializeField] private bool previewHighlighted = true;
    [Tooltip("Freezes the game (Time.timeScale = 0) while the screen is open, so you do not keep falling or moving behind it.")]
    [SerializeField] private bool pauseGameWhileOpen = true;

    private bool isOpen;
    private int highlighted;
    private bool stickNeutral = true;
    private float previousTimeScale = 1f;

    private GUIStyle titleStyle;
    private GUIStyle nameStyle;
    private GUIStyle letterStyle;
    private GUIStyle hintStyle;

    public bool IsOpen => isOpen;

    /// <summary>Fired when the player confirms a character: (index, stats or null).</summary>
    public event Action<int, CharacterData> CharacterChosen;

    // --------------------------------------------------------------- Lifecycle

    private void Start()
    {
        if (roster == null) roster = FindFirstObjectByType<PlayerCharacterRoster>();
        if (input == null) input = FindFirstObjectByType<PlayerInputHandler>();

        if (roster == null)
        {
            Debug.LogError("CharacterSelectionScreen: no PlayerCharacterRoster found in the scene. " +
                           "Select your Player object and check it has the PlayerCharacterRoster component. " +
                           "A 'Missing (Mono Script)' entry means the script link was lost: remove it and add PlayerCharacterRoster again.", this);
            enabled = false;
            return;
        }

        if (roster.Characters.Count == 0)
        {
            Debug.LogError($"CharacterSelectionScreen: the PlayerCharacterRoster on '{roster.name}' has no characters. " +
                           "That object needs child objects named Edo, Narvaez, Santiago, Wyatt and Jaider " +
                           "(right-click the roster component header > Create Character Children).", this);
            enabled = false;
            return;
        }

        if (showOnStart) Open();
    }

    private void OnDisable()
    {
        if (isOpen && pauseGameWhileOpen)
            Time.timeScale = previousTimeScale;
    }

    /// <summary>Opens the screen. Called at game start and when the player presses R.</summary>
    public void Open()
    {
        if (isOpen) return;

        isOpen = true;
        highlighted = Mathf.Max(0, roster.ActiveIndex);

        if (pauseGameWhileOpen)
        {
            previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
        }
        stickNeutral = false; // the stick must return to centre before it can move the highlight

        if (input != null) input.SetGameplayInputEnabled(false);
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void Update()
    {
        if (!isOpen)
        {
            // R (Y on gamepad) brings the screen back. This is false while gameplay input is off.
            if (input != null && input.SwitchCharacter.WasPressedThisFrame())
                Open();
            return;
        }

        Keyboard keyboard = Keyboard.current;
        Gamepad pad = Gamepad.current;
        Mouse mouse = Mouse.current;

        // ---- Browse (keyboard + gamepad)
        int step = 0;

        if (keyboard != null)
        {
            if (keyboard.leftArrowKey.wasPressedThisFrame || keyboard.aKey.wasPressedThisFrame) step--;
            if (keyboard.rightArrowKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame) step++;
        }

        if (pad != null)
        {
            if (pad.dpad.left.wasPressedThisFrame) step--;
            if (pad.dpad.right.wasPressedThisFrame) step++;

            float x = pad.leftStick.x.ReadValue();
            if (stickNeutral && Mathf.Abs(x) > 0.6f)
            {
                step += x > 0f ? 1 : -1;
                stickNeutral = false;
            }
            else if (Mathf.Abs(x) < 0.3f)
            {
                stickNeutral = true;
            }
        }

        if (step != 0)
            Highlight(highlighted + (step > 0 ? 1 : -1));

        // ---- Mouse: hovering highlights (only when the mouse actually moves), click selects
        if (mouse != null)
        {
            int hovered = CardAt(ScreenToVirtual(mouse.position.ReadValue()));
            if (hovered >= 0)
            {
                if (mouse.delta.ReadValue().sqrMagnitude > 0.01f)
                    Highlight(hovered);

                if (mouse.leftButton.wasPressedThisFrame)
                {
                    Choose(hovered);
                    return;
                }
            }
        }

        // ---- Confirm
        bool confirm = false;

        if (keyboard != null)
        {
            confirm |= keyboard.enterKey.wasPressedThisFrame
                    || keyboard.numpadEnterKey.wasPressedThisFrame
                    || keyboard.spaceKey.wasPressedThisFrame;
        }

        if (pad != null)
            confirm |= pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame;

        if (confirm)
            Choose(highlighted);
    }

    // --------------------------------------------------------------- Selection

    private void Highlight(int index)
    {
        int count = roster.Characters.Count;
        index = ((index % count) + count) % count; // wrap around

        if (index == highlighted) return;

        highlighted = index;
        if (previewHighlighted)
            roster.SetActiveCharacter(index);
    }

    private void Choose(int index)
    {
        isOpen = false;
        if (pauseGameWhileOpen) Time.timeScale = previousTimeScale;

        roster.SetActiveCharacter(index);

        if (input != null) input.SetGameplayInputEnabled(true); // locks the cursor again

        CharacterChosen?.Invoke(index, roster.ActiveData);
    }

    // ----------------------------------------------------------------- Layout

    private static Rect CardRect(int index, int count, float virtualWidth)
    {
        float cardWidth = Mathf.Min(MaxCardWidth, (virtualWidth - 2f * SideMargin - (count - 1) * CardGap) / count);
        float totalWidth = count * cardWidth + (count - 1) * CardGap;
        float startX = (virtualWidth - totalWidth) * 0.5f;

        return new Rect(startX + index * (cardWidth + CardGap), CardTop, cardWidth, CardHeight);
    }

    private int CardAt(Vector2 virtualPoint)
    {
        float virtualWidth = Screen.width / (Screen.height / RefHeight);
        int count = roster.Characters.Count;

        for (int i = 0; i < count; i++)
        {
            if (CardRect(i, count, virtualWidth).Contains(virtualPoint))
                return i;
        }
        return -1;
    }

    // Input System mouse position has its origin at the bottom-left, IMGUI at the top-left.
    private static Vector2 ScreenToVirtual(Vector2 screenPoint)
    {
        float scale = Screen.height / RefHeight;
        return new Vector2(screenPoint.x / scale, (Screen.height - screenPoint.y) / scale);
    }

    // ---------------------------------------------------------------- Drawing
    // Pure drawing: no input is read here.

    private void OnGUI()
    {
        if (!isOpen || Event.current.type != EventType.Repaint) return;

        GUI.depth = -1000; // draw on top of everything else
        EnsureStyles();

        float scale = Screen.height / RefHeight;
        float virtualWidth = Screen.width / scale;

        Matrix4x4 previousMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

        FillRect(new Rect(0f, 0f, virtualWidth, RefHeight), new Color(0f, 0f, 0f, 0.6f));
        GUI.Label(new Rect(0f, 70f, virtualWidth, 110f), "SELECT YOUR CHARACTER", titleStyle);

        int count = roster.Characters.Count;
        for (int i = 0; i < count; i++)
            DrawCard(i, CardRect(i, count, virtualWidth), i == highlighted);

        GUI.Label(new Rect(0f, 1010f, virtualWidth, 40f),
            "A / D or Arrow keys to browse   |   Enter, Space or Click to select   |   Gamepad: D-Pad + A", hintStyle);

        GUI.matrix = previousMatrix;
    }

    private void DrawCard(int index, Rect rect, bool isHighlighted)
    {
        CharacterData data = roster.GetData(index);
        string displayName = data != null ? data.DisplayName : roster.Characters[index].name;
        Color accent = data != null ? data.AccentColor : Color.white;

        Rect card = isHighlighted ? Inflate(rect, 10f) : rect;

        if (isHighlighted)
            FillRect(Inflate(card, 4f), accent);                        // border
        FillRect(card, new Color(0.08f, 0.09f, 0.12f, 0.96f));          // body
        FillRect(new Rect(card.x, card.y, card.width, 10f), accent);    // top strip

        // Portrait placeholder: the first letter of the name until real portraits exist.
        Rect portrait = new Rect(card.x + 20f, card.y + 30f, card.width - 40f, 190f);
        FillRect(portrait, new Color(accent.r, accent.g, accent.b, 0.35f));
        letterStyle.normal.textColor = accent;
        string letter = displayName.Length > 0 ? displayName.Substring(0, 1).ToUpperInvariant() : "?";
        GUI.Label(portrait, letter, letterStyle);

        GUI.Label(new Rect(card.x, card.y + 230f, card.width, 50f), displayName.ToUpperInvariant(), nameStyle);

        // Dim the cards that are not highlighted.
        if (!isHighlighted)
            FillRect(card, new Color(0f, 0f, 0f, 0.4f));
    }

    private void EnsureStyles()
    {
        if (titleStyle != null) return;

        titleStyle = MakeStyle(72, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
        nameStyle = MakeStyle(40, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
        letterStyle = MakeStyle(130, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
        hintStyle = MakeStyle(24, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.6f));
    }

    private static GUIStyle MakeStyle(int size, FontStyle fontStyle, TextAnchor anchor, Color color)
    {
        var style = new GUIStyle(GUI.skin.label)
        {
            fontSize = size,
            fontStyle = fontStyle,
            alignment = anchor,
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

    private static Rect Inflate(Rect rect, float amount)
    {
        return new Rect(rect.x - amount, rect.y - amount, rect.width + amount * 2f, rect.height + amount * 2f);
    }
}