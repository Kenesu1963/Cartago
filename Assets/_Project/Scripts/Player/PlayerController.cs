using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lets an ability (like web swinging) take over the player's velocity while it is active.
/// The ability registers itself with PlayerController.SetMovementOverride.
/// </summary>
public interface IMovementOverride
{
    /// <summary>While true, PlayerController hands all velocity changes to UpdateVelocity.</summary>
    bool IsActive { get; }

    /// <summary>Returns the new velocity for this frame (replaces normal movement and gravity).</summary>
    Vector3 UpdateVelocity(Vector3 velocity, Vector3 wishDirection, float gravity, float dt);
}

/// <summary>
/// Third-person movement: camera-relative WASD / left stick, run, crouch, slide, multi-jump,
/// weight-based gravity, and Marvel Rivals style facing (the body turns to face where the camera looks).
///
/// RUN      Press Shift (L3 on gamepad) to switch running on or off. Same for every character.
/// WALL     Characters with Can Wall Crawl (Edo) stick to walls and ceilings. See PlayerController.WallCrawl.cs.
/// CROUCH   Hold Ctrl (B on gamepad). Shrinks the collider and the hitbox, slower movement.
///          You only stand up when there is room above your head.
/// SLIDE    Press Ctrl while running (moving fast on the ground). A burst of speed that fades out.
///          Jumping cancels the slide.
/// JUMP     Space (A on gamepad). Your FIRST jump is higher when you jump while running.
///          Max Jumps comes from the character (2 = double jump, 3 = triple jump).
/// WEIGHT   The active character's Weight scales gravity and terminal velocity.
///          Everyone jumps to the same height, so weight changes air time, not height.
/// AIR      You keep your momentum in the air (jumping while running, or letting go of a web).
/// ABILITIES An ability can take over movement (IMovementOverride) and can claim the right mouse
///          button so the aim zoom does not fire at the same time (ClaimAimButton).
///
/// Expected setup: the object's pivot is at the character's FEET, and the
/// CharacterController's Center is (0, 1, 0) for a 2m tall character.
/// </summary>
[RequireComponent(typeof(CharacterController))]
[RequireComponent(typeof(PlayerInputHandler))]
public partial class PlayerController : MonoBehaviour
{
    [Header("References (auto-found if empty)")]
    [SerializeField] private PlayerInputHandler input;
    [SerializeField] private PlayerCharacterRoster roster;
    [SerializeField] private CharacterHitbox hitbox;
    [SerializeField] private Transform cameraTransform;

    [Header("Movement")]
    [SerializeField] private float moveSpeed = 6f;
    [Tooltip("How quickly you reach full speed on the ground (m/s²).")]
    [SerializeField] private float acceleration = 50f;
    [Tooltip("How quickly you stop on the ground when there is no input (m/s²).")]
    [SerializeField] private float deceleration = 60f;

    [Header("Air control")]
    [Tooltip("How quickly input steers you in the air (m/s²). Input never slows you down in the air, so momentum is kept.")]
    [SerializeField] private float airAcceleration = 30f;
    [Tooltip("How quickly you slow down in the air with no input (m/s²). Low = long glides. Set it high (60) for the old stop-instantly feel.")]
    [SerializeField] private float airDrag = 1.5f;

    [Header("Run (press Shift to toggle)")]
    [Tooltip("Walking speed is multiplied by this while running. Same for every character.")]
    [SerializeField] private float runSpeedMultiplier = 1.6f;

    [Header("Crouch (hold Ctrl)")]
    [Tooltip("Collider height while crouched (meters).")]
    [SerializeField] private float crouchHeight = 1.2f;
    [Tooltip("Walking speed is multiplied by this while crouched.")]
    [SerializeField] private float crouchSpeedMultiplier = 0.5f;
    [Tooltip("How fast the collider grows and shrinks (m/s).")]
    [SerializeField] private float heightChangeSpeed = 8f;
    [Tooltip("How fast the camera and placeholder poses blend between stances.")]
    [SerializeField] private float stanceBlendSpeed = 14f;
    [Tooltip("What can stop you from standing up under a low ceiling.")]
    [SerializeField] private LayerMask obstructionMask = ~0;

    [Header("Slide (press Ctrl while running)")]
    [Tooltip("You must be moving at least this fast (m/s) for Ctrl to slide instead of crouch. Walking is 6, running is 9.6.")]
    [SerializeField] private float slideMinSpeed = 7f;
    [Tooltip("Speed at the start of the slide (m/s). Never lower than the speed you had.")]
    [SerializeField] private float slideStartSpeed = 12f;
    [Tooltip("Speed at the end of the slide (m/s). About the crouch walking speed.")]
    [SerializeField] private float slideEndSpeed = 3f;
    [SerializeField] private float slideDuration = 0.9f;
    [Tooltip("Collider height while sliding (meters).")]
    [SerializeField] private float slideHeight = 1f;
    [Tooltip("Seconds before you can slide again.")]
    [SerializeField] private float slideCooldown = 0.3f;

    [Header("Jump")]
    [Tooltip("Jump height used when the character has no CharacterData.")]
    [SerializeField] private float defaultJumpHeight = 1.6f;
    [Tooltip("Your first jump is this many times higher when you jump while running. 1 = no bonus.")]
    [SerializeField] private float runJumpHeightMultiplier = 1.25f;
    [Tooltip("You can still jump this long (seconds) after walking off a ledge.")]
    [SerializeField] private float coyoteTime = 0.1f;
    [Tooltip("A jump pressed this long (seconds) before landing still counts.")]
    [SerializeField] private float jumpBufferTime = 0.1f;

    [Header("Gravity & Weight")]
    [Tooltip("Baseline gravity (must be negative). Multiplied by the weight scale below.")]
    [SerializeField] private float gravity = -25f;
    [Tooltip("Baseline terminal velocity (m/s). Also multiplied by the weight scale.")]
    [SerializeField] private float maxFallSpeed = 30f;
    [Tooltip("Weight used when the character has no CharacterData.")]
    [SerializeField] private float defaultWeight = 5f;
    [Tooltip("Gravity multiplier for the lightest weight (1).")]
    [SerializeField] private float lightestGravityScale = 0.6f;
    [Tooltip("Gravity multiplier for the heaviest weight (10).")]
    [SerializeField] private float heaviestGravityScale = 1.6f;

    [Header("Rotation")]
    [Tooltip("ON: body always faces the camera direction (Rivals style). OFF: body turns toward the movement direction.")]
    [SerializeField] private bool faceCameraDirection = true;
    [Tooltip("Degrees per second.")]
    [SerializeField] private float rotationSpeed = 720f;

    private CharacterController controller;
    private readonly Collider[] overlapBuffer = new Collider[8];

    private Vector3 horizontalVelocity;
    private float verticalVelocity;

    // Jump state
    private float coyoteTimer;
    private float jumpBufferTimer;
    private int jumpsUsed;

    // Stance state
    private float standHeight;
    private Vector3 standCenter;
    private bool isRunning;
    private bool runToggled;
    private bool isCrouching;
    private bool isSliding;
    private float groundSpeedMultiplier = 1f;
    private float slideTimer;
    private float slideSpeedAtStart;
    private float slideCooldownTimer;
    private Vector3 slideDirection = Vector3.forward;
    private float crouchBlend;
    private float slideBlend;
    private float ceilingBlend;

    // Ability hooks
    private IMovementOverride movementOverride;
    private readonly HashSet<object> aimClaims = new HashSet<object>();

    /// <summary>Full velocity in world space (useful for animation and abilities).</summary>
    public Vector3 Velocity => horizontalVelocity + Vector3.up * verticalVelocity;
    public Vector3 HorizontalVelocity => horizontalVelocity;
    public bool IsGrounded => controller.isGrounded;
    public int JumpsUsed => jumpsUsed;

    public bool IsRunning => isRunning;
    public bool IsCrouching => isCrouching;
    public bool IsSliding => isSliding;

    /// <summary>True while an ability (such as web swinging) controls the player's movement.</summary>
    public bool IsMovementOverridden => movementOverride != null && movementOverride.IsActive;

    /// <summary>True while running or sliding. The camera zooms out slightly during this.
    /// Swinging is not included: web swinging has no zoom at all.</summary>
    public bool IsMovingFast => isRunning || isSliding;

    /// <summary>False while an ability uses the right mouse button, so the aim zoom stays off.</summary>
    public bool AimAvailable => aimClaims.Count == 0;

    /// <summary>Current collider height divided by the standing height (1 = standing).</summary>
    public float HeightRatio => standHeight > 0f ? controller.height / standHeight : 1f;

    /// <summary>0..1, smoothed. 1 while crouched or sliding.</summary>
    public float CrouchBlend => crouchBlend;

    /// <summary>0..1, smoothed. 1 while sliding.</summary>
    public float SlideBlend => slideBlend;

    /// <summary>0..1, smoothed. 1 while crawling on a ceiling.</summary>
    public float CeilingBlend => ceilingBlend;

    // ----------------------------------------------------------- Ability hooks

    public void SetMovementOverride(IMovementOverride value)
    {
        movementOverride = value;
    }

    public void ClearMovementOverride(IMovementOverride value)
    {
        if (ReferenceEquals(movementOverride, value))
            movementOverride = null;
    }

    public void ClaimAimButton(object owner)
    {
        aimClaims.Add(owner);
    }

    public void ReleaseAimButton(object owner)
    {
        aimClaims.Remove(owner);
    }

    /// <summary>Replaces the player's current velocity (used by abilities, for example a launch).</summary>
    public void SetVelocity(Vector3 velocity)
    {
        horizontalVelocity = new Vector3(velocity.x, 0f, velocity.z);
        verticalVelocity = velocity.y;
    }

    // --------------------------------------------------------------- Lifecycle

    private void Awake()
    {
        controller = GetComponent<CharacterController>();

        if (input == null) input = GetComponent<PlayerInputHandler>();
        if (roster == null) roster = GetComponent<PlayerCharacterRoster>();
        if (hitbox == null) hitbox = GetComponent<CharacterHitbox>();
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;

        standHeight = controller.height;
        standCenter = controller.center;

        if (cameraTransform == null)
        {
            Debug.LogError("PlayerController: no camera found. Tag your camera 'MainCamera' or assign it.", this);
            enabled = false;
        }
    }

    private void Update()
    {
        float dt = Time.deltaTime;

        if (input.Run.WasPressedThisFrame())
            runToggled = !runToggled;

        // ---- Input (camera-relative)
        Quaternion cameraYaw = Quaternion.Euler(0f, cameraTransform.eulerAngles.y, 0f);
        Vector2 moveInput = Vector2.ClampMagnitude(input.Move, 1f);
        Vector3 wishDirection = cameraYaw * new Vector3(moveInput.x, 0f, moveInput.y);
        bool hasMoveInput = moveInput.sqrMagnitude > 0.01f;

        // ---- Character stats
        CharacterData data = roster != null ? roster.ActiveData : null;
        float weight = data != null ? data.Weight : defaultWeight;
        float jumpHeight = data != null ? data.JumpHeight : defaultJumpHeight;
        int maxJumps = data != null ? data.MaxJumps : 1;

        float weightT = Mathf.InverseLerp(CharacterData.MinWeight, CharacterData.MaxWeight, weight);
        float gravityScale = Mathf.Lerp(lightestGravityScale, heaviestGravityScale, weightT);
        float currentGravity = gravity * gravityScale;
        float currentMaxFall = maxFallSpeed * gravityScale;

        // ---- Ground state, coyote time, jump buffer
        bool grounded = controller.isGrounded;

        if (grounded)
        {
            jumpsUsed = 0;
            coyoteTimer = coyoteTime;
        }
        else
        {
            coyoteTimer = Mathf.Max(0f, coyoteTimer - dt);

            // Walked off a ledge without jumping: the ground jump is gone, air jumps remain.
            if (coyoteTimer <= 0f && jumpsUsed == 0)
                jumpsUsed = 1;
        }

        jumpBufferTimer = input.Jump.WasPressedThisFrame() ? jumpBufferTime : Mathf.Max(0f, jumpBufferTimer - dt);

        // ---- Wall crawl: while on a wall or ceiling it replaces all other movement
        if (UpdateWallCrawl(data, moveInput, cameraYaw, jumpHeight, currentGravity, dt))
        {
            UpdateControllerShape(dt);
            RotateBody(cameraYaw, wishDirection, dt);
            UpdateStanceBlends(dt);
            return;
        }

        // ---- Velocity: either an ability is in control, or normal movement
        bool overridden = IsMovementOverridden;

        if (overridden)
        {
            // No run / crouch / slide while an ability (web swing) has control.
            isRunning = false;
            isCrouching = false;
            isSliding = false;

            Vector3 v = movementOverride.UpdateVelocity(Velocity, wishDirection, currentGravity, dt);
            horizontalVelocity = new Vector3(v.x, 0f, v.z);
            verticalVelocity = v.y;
        }
        else
        {
            UpdateStance(grounded, hasMoveInput, dt);
            UpdateHorizontalVelocity(grounded, wishDirection, dt);
            UpdateVerticalVelocity(grounded, jumpHeight, maxJumps, currentGravity, currentMaxFall, dt);
        }

        // ---- Collider shape, move, rotate
        UpdateControllerShape(dt);

        CollisionFlags flags = controller.Move(Velocity * dt);

        if (overridden && flags != CollisionFlags.None)
        {
            // Hit something while swinging: continue from the speed the controller really achieved.
            Vector3 actual = controller.velocity;
            horizontalVelocity = new Vector3(actual.x, 0f, actual.z);
            verticalVelocity = actual.y;
        }
        else if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f)
        {
            verticalVelocity = 0f; // bumped a ceiling
        }

        RotateBody(cameraYaw, wishDirection, dt);
        UpdateStanceBlends(dt);
    }

    // ---------------------------------------------------------------- Velocity

    private void UpdateHorizontalVelocity(bool grounded, Vector3 wishDirection, float dt)
    {
        if (isSliding)
        {
            // Locked direction, speed fades from the burst to the end speed.
            float t = Mathf.Clamp01(slideTimer / slideDuration);
            float slideSpeed = Mathf.Lerp(slideEndSpeed, slideSpeedAtStart, t);
            horizontalVelocity = slideDirection * slideSpeed;
        }
        else if (grounded)
        {
            Vector3 targetVelocity = wishDirection * (moveSpeed * groundSpeedMultiplier);
            float rate = wishDirection.sqrMagnitude > 0.0001f ? acceleration : deceleration;
            horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, targetVelocity, rate * dt);
        }
        else
        {
            // In the air: input can add speed up to your move speed, but never brakes you,
            // so momentum from running jumps and released webs is kept.
            float inputMagnitude = wishDirection.magnitude;

            if (inputMagnitude > 0.0001f)
            {
                Vector3 wishDir = wishDirection / inputMagnitude;
                float targetAlong = moveSpeed * groundSpeedMultiplier * inputMagnitude;
                float currentAlong = Vector3.Dot(horizontalVelocity, wishDir);
                float add = Mathf.Clamp(targetAlong - currentAlong, 0f, airAcceleration * dt);
                horizontalVelocity += wishDir * add;
            }
            else
            {
                horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, Vector3.zero, airDrag * dt);
            }
        }
    }

    private void UpdateVerticalVelocity(bool grounded, float jumpHeight, int maxJumps,
        float currentGravity, float currentMaxFall, float dt)
    {
        if (grounded && verticalVelocity < 0f)
            verticalVelocity = -2f; // small push keeps the controller glued to the ground

        // One press = one jump. The first comes from the ground (or the coyote window),
        // the rest are air jumps, up to the character's Max Jumps.
        if (jumpBufferTimer > 0f && jumpsUsed < maxJumps)
        {
            bool needsRoomToStand = isCrouching || isSliding;
            if (!needsRoomToStand || CanStand())
            {
                isCrouching = false;
                isSliding = false;

                // The first jump goes higher when you jump while running.
                float height = jumpHeight;
                if (jumpsUsed == 0 && isRunning)
                    height *= runJumpHeightMultiplier;

                // v = sqrt(2 * g * h) reaches exactly the wanted height, whatever the gravity is.
                verticalVelocity = Mathf.Sqrt(2f * Mathf.Abs(currentGravity) * height);
                jumpsUsed++;
                jumpBufferTimer = 0f;
                coyoteTimer = 0f;
            }
        }

        verticalVelocity = Mathf.Max(verticalVelocity + currentGravity * dt, -currentMaxFall);
    }

    // ------------------------------------------------------------------ Stance

    private void UpdateStance(bool grounded, bool hasMoveInput, float dt)
    {
        bool crouchHeld = input.Crouch.IsPressed();
        slideCooldownTimer = Mathf.Max(0f, slideCooldownTimer - dt);

        // Slide: press Crouch while moving fast on the ground.
        if (!isSliding && grounded && slideCooldownTimer <= 0f
            && input.Crouch.WasPressedThisFrame()
            && horizontalVelocity.magnitude >= slideMinSpeed)
        {
            StartSlide();
        }

        if (isSliding)
        {
            slideTimer -= dt;

            bool leftTheGround = !grounded && coyoteTimer <= 0f;
            if (slideTimer <= 0f || leftTheGround)
                EndSlide();
        }

        // Crouch: hold Ctrl. Standing up needs room above your head.
        if (!isSliding)
        {
            if (crouchHeld) isCrouching = true;
            else if (isCrouching && CanStand()) isCrouching = false;
        }

        // Running is decided on the ground and kept while airborne (momentum).
        if (grounded)
        {
            isRunning = runToggled && hasMoveInput && !isCrouching && !isSliding;
            groundSpeedMultiplier = isCrouching ? crouchSpeedMultiplier : (isRunning ? runSpeedMultiplier : 1f);
        }
    }

    private void StartSlide()
    {
        isSliding = true;
        isCrouching = false;
        isRunning = false;

        slideTimer = slideDuration;
        slideDirection = new Vector3(horizontalVelocity.x, 0f, horizontalVelocity.z).normalized;
        slideSpeedAtStart = Mathf.Max(slideStartSpeed, horizontalVelocity.magnitude);
    }

    private void EndSlide()
    {
        isSliding = false;
        slideCooldownTimer = slideCooldown;

        // Come out of the slide crouched; the crouch logic stands you up if Ctrl is released and there is room.
        isCrouching = true;
    }

    /// <summary>True when there is room above the head to return to full standing height.</summary>
    private bool CanStand()
    {
        if (controller.height >= standHeight - 0.01f) return true;

        float radius = controller.radius * 0.95f;
        Vector3 center = transform.position + transform.rotation * new Vector3(standCenter.x, 0f, standCenter.z);
        float feetY = transform.position.y + standCenter.y - standHeight * 0.5f; // stays fixed while the height changes

        // Checks the space between the current head height and the full standing height.
        Vector3 from = new Vector3(center.x, feetY + controller.height, center.z);
        Vector3 to = new Vector3(center.x, feetY + standHeight - radius, center.z);

        int count = Physics.OverlapCapsuleNonAlloc(from, to, radius, overlapBuffer, obstructionMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (!overlapBuffer[i].transform.IsChildOf(transform))
                return false; // something that is not the player is in the way
        }
        return true;
    }

    private void UpdateControllerShape(float dt)
    {
        float targetHeight = isSliding ? slideHeight : (isCrouching ? crouchHeight : standHeight);
        targetHeight = Mathf.Max(targetHeight, controller.radius * 2f + 0.01f);

        if (Mathf.Approximately(controller.height, targetHeight)) return;

        float newHeight = Mathf.MoveTowards(controller.height, targetHeight, heightChangeSpeed * dt);

        // Keep the feet where they are: the center moves by half of the height change.
        Vector3 center = standCenter;
        center.y = standCenter.y - (standHeight - newHeight) * 0.5f;

        controller.height = newHeight;
        controller.center = center;

        if (hitbox != null) hitbox.Fit(); // the cylinder hitbox follows the collider
    }

    private void UpdateStanceBlends(float dt)
    {
        float k = 1f - Mathf.Exp(-stanceBlendSpeed * dt);
        crouchBlend = Mathf.Lerp(crouchBlend, (isCrouching || isSliding) ? 1f : 0f, k);
        slideBlend = Mathf.Lerp(slideBlend, isSliding ? 1f : 0f, k);
        ceilingBlend = Mathf.Lerp(ceilingBlend, isOnCeiling ? 1f : 0f, k);
    }

    // ---------------------------------------------------------------- Rotation

    private void RotateBody(Quaternion cameraYaw, Vector3 wishDirection, float dt)
    {
        Quaternion targetRotation;

        if (isOnCeiling)
            targetRotation = Quaternion.LookRotation(ceilingFacing, Vector3.up); // head leads (see CharacterPoseVisual)
        else if (isOnWall)
            targetRotation = Quaternion.LookRotation(new Vector3(-wallNormal.x, 0f, -wallNormal.z), Vector3.up); // face the wall
        else if (isSliding)
            targetRotation = Quaternion.LookRotation(slideDirection, Vector3.up); // slide feet-first, facing the way you travel
        else if (faceCameraDirection)
            targetRotation = cameraYaw;
        else if (wishDirection.sqrMagnitude > 0.0001f)
            targetRotation = Quaternion.LookRotation(wishDirection, Vector3.up);
        else
            return;

        transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, rotationSpeed * dt);
    }
}