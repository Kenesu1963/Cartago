using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Single source of truth for player input (keyboard + mouse + gamepad).
/// Actions are built in code, so there is no .inputactions asset to wire up.
/// Other scripts read from here and never touch Keyboard/Gamepad directly.
///
/// GAMEPLAY USE
///   input.Move                        -> Vector2 (WASD / left stick)
///   input.NextAbility.WasPressedThisFrame() -> true on the frame E / RB is pressed
///   input.Run.IsPressed()             -> true while held
///   input.Jump.performed += ctx => ...      -> event style
///
/// REBINDING (for the future settings menu)
///   foreach (var entry in input.RebindEntries)    // one entry per rebindable key/button
///   {
///       label.text  = entry.Label;                // "Q", "Move Up", ...
///       button.text = entry.DisplayString;        // "Q", "W", "Left Shoulder", ...
///       button.onClick += () => input.StartRebind(entry, e => button.text = e.DisplayString);
///   }
///   input.ResetBinding(entry);  input.ResetAllBindings();
///   input.SetGameplayInputEnabled(false);         // call when the menu opens, true when it closes
///
/// Every action has exactly ONE keyboard/mouse binding and ONE gamepad binding,
/// so a menu can show two columns: entry.Group == KeyboardMouseGroup / GamepadGroup.
/// If the player picks a key that is already used in the same group, the two swap.
/// Esc cancels a rebind, so Esc itself cannot be bound.
/// Changes are saved automatically (PlayerPrefs) and loaded on start.
/// </summary>
[DefaultExecutionOrder(-100)]
public class PlayerInputHandler : MonoBehaviour
{
    public const string KeyboardMouseGroup = "Keyboard&Mouse";
    public const string GamepadGroup = "Gamepad";
    private const string SaveKey = "PlayerInput.Bindings";

    // ------------------------------------------------------------ Rebind types

    /// <summary>One rebindable slot: e.g. "Q on keyboard" or "Q on gamepad".</summary>
    public sealed class RebindEntry
    {
        public string Label { get; }
        public string Group { get; }
        public InputAction Action { get; }
        public int BindingIndex { get; }
        public string SaveId { get; }

        /// <summary>Human readable current binding, e.g. "Q" or "Left Shoulder".</summary>
        public string DisplayString => Action.GetBindingDisplayString(BindingIndex);
        public string EffectivePath => Action.bindings[BindingIndex].effectivePath;
        public bool IsOverridden => !string.IsNullOrEmpty(Action.bindings[BindingIndex].overridePath);

        public RebindEntry(string label, string group, InputAction action, int bindingIndex, string partName)
        {
            Label = label;
            Group = group;
            Action = action;
            BindingIndex = bindingIndex;
            SaveId = $"{action.name}|{group}|{partName}";
        }
    }

    [Serializable] private class SavedBinding { public string id; public string path; }
    [Serializable] private class SavedBindings { public List<SavedBinding> items = new List<SavedBinding>(); }

    // ---------------------------------------------------------------- Settings

    [Header("Cursor")]
    [Tooltip("Locks and hides the mouse cursor. Press Esc to release it, click to lock again.")]
    [SerializeField] private bool lockCursor = true;

    [Header("Debug")]
    [Tooltip("Logs every button press to the Console. Handy for checking your bindings.")]
    [SerializeField] private bool logButtonPresses = false;

    // ------------------------------------------------------------------ State

    private InputActionMap map;
    private InputAction moveAction;
    private InputAction mouseLookAction;
    private InputAction stickLookAction;
    private InputAction scrollAction;

    private readonly List<RebindEntry> rebindEntries = new List<RebindEntry>();
    private InputActionRebindingExtensions.RebindingOperation activeRebind;
    private bool gameplayEnabled = true;

    // ------------------------------------------------------------------ Events

    public event Action<RebindEntry> RebindStarted;    // show "Press a key..."
    public event Action<RebindEntry> RebindCancelled;
    public event Action<RebindEntry> BindingChanged;   // refresh that row's label

    // -------------------------------------------------------------------- Axes

    /// <summary>WASD / left stick.</summary>
    public Vector2 Move => moveAction.ReadValue<Vector2>();

    /// <summary>Mouse movement this frame, in pixels. Do NOT multiply by deltaTime.</summary>
    public Vector2 MouseLook => (!lockCursor || CursorLocked) ? mouseLookAction.ReadValue<Vector2>() : Vector2.zero;

    /// <summary>Right stick, -1..1. This is a rate, so multiply by deltaTime.</summary>
    public Vector2 StickLook => stickLookAction.ReadValue<Vector2>();

    /// <summary>Mouse wheel movement this frame, in notches. Positive = scrolled up.</summary>
    public float Scroll
    {
        get
        {
            if (lockCursor && !CursorLocked) return 0f;

            float y = scrollAction.ReadValue<Vector2>().y;
            if (Mathf.Abs(y) >= 20f) y /= 120f; // some platforms report 120 per notch, others 1
            return Mathf.Clamp(y, -3f, 3f);
        }
    }

    public bool CursorLocked => Cursor.lockState == CursorLockMode.Locked;

    // ----------------------------------------------------------------- Buttons
    //                                         Keyboard / Mouse      Gamepad

    public InputAction PreviousAbility { get; private set; } // Q                  LB
    public InputAction NextAbility { get; private set; }  // E                     RB
    public InputAction F { get; private set; }            // F                     X (west)
    public InputAction SwitchCharacter { get; private set; } // R                  Y (north)
    public InputAction LeftClick { get; private set; }    // Left mouse            RT
    public InputAction Aim { get; private set; }          // Right mouse           LT
    public InputAction ScrollPress { get; private set; }  // Mouse wheel press     R3
    public InputAction Jump { get; private set; }         // Space                 A (south)
    public InputAction Crouch { get; private set; }       // Left Ctrl             B (east)
    public InputAction Enter { get; private set; }        // Enter                 Start
    public InputAction Run { get; private set; }          // Left Shift            L3
    public InputAction ArrowUp { get; private set; }      // Up arrow              D-pad up
    public InputAction ArrowDown { get; private set; }    // Down arrow            D-pad down
    public InputAction ArrowLeft { get; private set; }    // Left arrow            D-pad left
    public InputAction ArrowRight { get; private set; }   // Right arrow           D-pad right

    // --------------------------------------------------------------- Public API

    public IReadOnlyList<RebindEntry> RebindEntries => rebindEntries;
    public bool IsRebinding => activeRebind != null;

    /// <summary>False while a menu (character selection, settings...) has gameplay input switched off.</summary>
    public bool GameplayEnabled => gameplayEnabled;

    /// <summary>
    /// Call with false when a menu opens (stops gameplay input and frees the cursor),
    /// and true when it closes.
    /// </summary>
    public void SetGameplayInputEnabled(bool active)
    {
        CancelRebind();
        gameplayEnabled = active;

        if (active) map.Enable();
        else map.Disable();

        if (lockCursor) SetCursorLocked(active);
    }

    /// <summary>Waits for the next key/button press and binds it to this entry.</summary>
    public void StartRebind(RebindEntry entry, Action<RebindEntry> onFinished = null)
    {
        if (entry == null) return;
        CancelRebind();

        string oldPath = entry.EffectivePath;
        bool mapWasEnabled = map.enabled;
        map.Disable(); // actions must be disabled while they are being rebound

        var operation = entry.Action.PerformInteractiveRebinding(entry.BindingIndex)
            .WithCancelingThrough("<Keyboard>/escape")
            .OnMatchWaitForAnother(0.1f);

        if (entry.Group == GamepadGroup)
        {
            operation
                .WithControlsHavingToMatchPath("<Gamepad>")
                .WithControlsExcluding("<Gamepad>/leftStick")
                .WithControlsExcluding("<Gamepad>/rightStick");
        }
        else
        {
            operation
                .WithControlsHavingToMatchPath("<Keyboard>")
                .WithControlsHavingToMatchPath("<Mouse>")
                .WithControlsExcluding("<Mouse>/position")
                .WithControlsExcluding("<Mouse>/delta")
                .WithControlsExcluding("<Mouse>/scroll")
                .WithControlsExcluding("<Keyboard>/anyKey");
        }

        operation.OnComplete(op =>
        {
            EndRebind(mapWasEnabled);
            SwapIfDuplicate(entry, oldPath);
            SaveBindings();
            BindingChanged?.Invoke(entry);
            onFinished?.Invoke(entry);
        });

        operation.OnCancel(op =>
        {
            EndRebind(mapWasEnabled);
            RebindCancelled?.Invoke(entry);
        });

        RebindStarted?.Invoke(entry);
        activeRebind = operation.Start();
    }

    public void CancelRebind()
    {
        activeRebind?.Cancel(); // triggers the OnCancel callback, which cleans up
    }

    public void ResetBinding(RebindEntry entry)
    {
        if (entry == null) return;
        entry.Action.RemoveBindingOverride(entry.BindingIndex);
        SaveBindings();
        BindingChanged?.Invoke(entry);
    }

    public void ResetAllBindings()
    {
        CancelRebind();
        foreach (RebindEntry entry in rebindEntries)
            entry.Action.RemoveBindingOverride(entry.BindingIndex);

        SaveBindings();
        foreach (RebindEntry entry in rebindEntries)
            BindingChanged?.Invoke(entry);
    }

    // --------------------------------------------------------------- Lifecycle

    private void Awake()
    {
        map = new InputActionMap("Player");

        // Movement: WASD (rebindable parts) + left stick
        moveAction = map.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
        moveAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w", KeyboardMouseGroup)
            .With("Down", "<Keyboard>/s", KeyboardMouseGroup)
            .With("Left", "<Keyboard>/a", KeyboardMouseGroup)
            .With("Right", "<Keyboard>/d", KeyboardMouseGroup);
        moveAction.AddBinding("<Gamepad>/leftStick", groups: GamepadGroup);

        // Look: two actions because mouse delta (per frame) and stick (per second)
        // must be scaled differently. These are not rebindable to keys.
        mouseLookAction = map.AddAction("MouseLook", InputActionType.Value, "<Mouse>/delta", expectedControlLayout: "Vector2");
        stickLookAction = map.AddAction("StickLook", InputActionType.Value, "<Gamepad>/rightStick", expectedControlLayout: "Vector2");

        // Mouse wheel (web reel). Not rebindable, like the look actions.
        scrollAction = map.AddAction("Scroll", InputActionType.Value, "<Mouse>/scroll", expectedControlLayout: "Vector2");

        // Buttons: name, keyboard/mouse default, gamepad default
        PreviousAbility = AddButton("PreviousAbility", "<Keyboard>/q",   "<Gamepad>/leftShoulder");
        NextAbility = AddButton("NextAbility", "<Keyboard>/e",           "<Gamepad>/rightShoulder");
        F           = AddButton("F",           "<Keyboard>/f",           "<Gamepad>/buttonWest");
        SwitchCharacter = AddButton("SwitchCharacter", "<Keyboard>/r",   "<Gamepad>/buttonNorth");
        LeftClick   = AddButton("LeftClick",   "<Mouse>/leftButton",     "<Gamepad>/rightTrigger");
        Aim         = AddButton("Aim",         "<Mouse>/rightButton",    "<Gamepad>/leftTrigger");
        ScrollPress = AddButton("ScrollPress", "<Mouse>/middleButton",   "<Gamepad>/rightStickPress");
        Jump        = AddButton("Jump",        "<Keyboard>/space",       "<Gamepad>/buttonSouth");
        Crouch      = AddButton("Crouch",      "<Keyboard>/leftCtrl",    "<Gamepad>/buttonEast");
        Enter       = AddButton("Enter",       "<Keyboard>/enter",       "<Gamepad>/start");
        Run         = AddButton("Run",         "<Keyboard>/leftShift",   "<Gamepad>/leftStickPress");
        ArrowUp     = AddButton("ArrowUp",     "<Keyboard>/upArrow",     "<Gamepad>/dpad/up");
        ArrowDown   = AddButton("ArrowDown",   "<Keyboard>/downArrow",   "<Gamepad>/dpad/down");
        ArrowLeft   = AddButton("ArrowLeft",   "<Keyboard>/leftArrow",   "<Gamepad>/dpad/left");
        ArrowRight  = AddButton("ArrowRight",  "<Keyboard>/rightArrow",  "<Gamepad>/dpad/right");

        BuildRebindEntries();
        LoadBindings();
    }

    private void OnEnable()
    {
        gameplayEnabled = true;
        map.Enable();
        if (lockCursor) SetCursorLocked(true);
    }

    private void OnDisable()
    {
        CancelRebind();
        map.Disable();
        if (lockCursor) SetCursorLocked(false);
    }

    private void OnDestroy()
    {
        activeRebind?.Dispose();
        map?.Dispose();
    }

    private void Update()
    {
        if (!lockCursor || !gameplayEnabled || IsRebinding) return;

        // Esc releases the cursor, a click grabs it again.
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            SetCursorLocked(false);
        else if (!CursorLocked && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            SetCursorLocked(true);
    }

    // ----------------------------------------------------------------- Helpers

    private InputAction AddButton(string actionName, string keyboardMousePath, string gamepadPath)
    {
        InputAction action = map.AddAction(actionName, InputActionType.Button, expectedControlLayout: "Button");
        action.AddBinding(keyboardMousePath, groups: KeyboardMouseGroup);
        action.AddBinding(gamepadPath, groups: GamepadGroup);
        action.performed += LogPress;
        return action;
    }

    private void BuildRebindEntries()
    {
        rebindEntries.Clear();

        foreach (InputAction action in map.actions)
        {
            if (action == mouseLookAction || action == stickLookAction || action == scrollAction) continue;

            var bindings = action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                InputBinding binding = bindings[i];

                if (binding.isComposite) continue;                              // the container itself
                if (action == moveAction && !binding.isPartOfComposite) continue; // a stick can't become a key

                string partName = binding.isPartOfComposite ? binding.name : string.Empty;
                string label = binding.isPartOfComposite ? $"{action.name} {binding.name}" : action.name;

                rebindEntries.Add(new RebindEntry(label, binding.groups, action, i, partName));
            }
        }
    }

    private void EndRebind(bool restoreMap)
    {
        activeRebind?.Dispose();
        activeRebind = null;
        if (restoreMap) map.Enable();
    }

    /// <summary>If the new key is already used by another entry in the same group, give that entry our old key.</summary>
    private void SwapIfDuplicate(RebindEntry changed, string oldPath)
    {
        string newPath = changed.EffectivePath;

        foreach (RebindEntry other in rebindEntries)
        {
            if (other == changed || other.Group != changed.Group) continue;
            if (other.EffectivePath != newPath) continue;

            other.Action.ApplyBindingOverride(other.BindingIndex, oldPath);
            BindingChanged?.Invoke(other);
        }
    }

    // Saving is done by (action, group, part) instead of Unity's JSON helper, because
    // bindings created in code get new random IDs every run and would never match.
    private void SaveBindings()
    {
        var data = new SavedBindings();
        foreach (RebindEntry entry in rebindEntries)
        {
            if (!entry.IsOverridden) continue;
            data.items.Add(new SavedBinding
            {
                id = entry.SaveId,
                path = entry.Action.bindings[entry.BindingIndex].overridePath
            });
        }

        PlayerPrefs.SetString(SaveKey, JsonUtility.ToJson(data));
        PlayerPrefs.Save();
    }

    private void LoadBindings()
    {
        string json = PlayerPrefs.GetString(SaveKey, string.Empty);
        if (string.IsNullOrEmpty(json)) return;

        SavedBindings data = JsonUtility.FromJson<SavedBindings>(json);
        if (data == null) return;

        foreach (SavedBinding item in data.items)
        {
            RebindEntry entry = rebindEntries.Find(e => e.SaveId == item.id);
            if (entry != null)
                entry.Action.ApplyBindingOverride(entry.BindingIndex, item.path);
        }
    }

    private void LogPress(InputAction.CallbackContext ctx)
    {
        if (!logButtonPresses) return;
        Debug.Log($"[Input] {ctx.action.name} pressed ({ctx.control.device.displayName})");
    }

    private static void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}