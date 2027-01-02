using UnityEngine;

/// <summary>
/// Over-the-shoulder third-person camera (Marvel Rivals style framing).
/// Mouse and right stick orbit the camera around the player.
///
/// LOOKING: you can look straight up and straight down. The camera only ORBITS within limits that keep
/// it above the ground; past those limits it keeps its position and just turns its view. So looking up
/// never pushes the camera into the floor and pulls it in close to the player.
///
/// COLLISION: walls only move the camera as much as needed. A wall beside you slides the camera toward
/// the middle first (the shoulder offset shrinks) and keeps the distance. Only a wall behind the camera
/// brings it closer to the player.
///
/// AIM / ZOOM: hold the right mouse button (left trigger on gamepad) to zoom in. The field of view
/// narrows, the camera moves closer and look sensitivity drops a little. All aim settings live on this
/// component, so every character gets the same zoom.
///
/// DISTANCE: the mouse wheel moves the camera closer (scroll up) or farther (scroll down). While you hang
/// from a web the wheel changes the web length instead.
///
/// RUN: while the player runs or slides the camera zooms out slightly (wider view, a bit further back).
/// CROUCH: the camera lowers with the character.
/// Characters that use right click for an ability (Edo's web swing) do not zoom when aiming.
///
/// Put this on the Main Camera. Do NOT parent the camera to the player.
/// </summary>
[DefaultExecutionOrder(-50)] // runs before PlayerController so movement uses this frame's camera yaw
[RequireComponent(typeof(Camera))]
public class ThirdPersonCamera : MonoBehaviour
{
    [Header("References (auto-found if empty)")]
    [SerializeField] private Transform target;
    [SerializeField] private PlayerInputHandler input;

    [Header("Framing")]
    [Tooltip("Height of the point the camera orbits (where the crosshair sits), in meters above the FEET. About 1.9 = head.")]
    [SerializeField] private float headHeight = 1.9f;
    [Tooltip("Sideways offset. Positive = camera sits over the right shoulder.")]
    [SerializeField] private float shoulderOffset = 0.7f;
    [Tooltip("Camera distance when the game starts.")]
    [SerializeField] private float defaultDistance = 2.7f;

    [Header("Mouse wheel zoom")]
    [SerializeField] private float closestDistance = 2f;
    [SerializeField] private float farthestDistance = 4.5f;
    [Tooltip("Distance change per wheel notch (meters).")]
    [SerializeField] private float zoomStep = 0.35f;
    [Tooltip("How fast the camera glides to the new distance.")]
    [SerializeField] private float zoomSmoothing = 12f;

    [Header("Aim / Zoom (hold right mouse / left trigger)")]
    [Tooltip("How much the view zooms in while aiming. 1 = no zoom, 2 = twice as close. Same for every character.")]
    [SerializeField, Range(1f, 4f)] private float aimZoom = 1.6f;
    [Tooltip("Camera distance while aiming (smaller = closer to the character).")]
    [SerializeField] private float aimDistance = 2.2f;
    [Tooltip("Sideways offset while aiming.")]
    [SerializeField] private float aimShoulderOffset = 0.55f;
    [Tooltip("Look sensitivity while aiming, as a fraction of normal. 1 = unchanged.")]
    [SerializeField, Range(0.1f, 1f)] private float aimSensitivity = 0.6f;
    [Tooltip("How fast the camera blends in and out of aiming.")]
    [SerializeField] private float aimBlendSpeed = 12f;

    [Header("Run (zooms out slightly while running or sliding)")]
    [Tooltip("Extra field of view (degrees) while running.")]
    [SerializeField] private float runFieldOfViewBoost = 8f;
    [Tooltip("Extra camera distance (meters) while running.")]
    [SerializeField] private float runDistanceBoost = 0.6f;
    [Tooltip("How fast the camera blends in and out of the run zoom.")]
    [SerializeField] private float runBlendSpeed = 6f;
    [Tooltip("Also zoom out while swinging from a web. Off = no zoom at all while swinging.")]
    [SerializeField] private bool zoomOutWhileSwinging = false;

    [Header("Look")]
    [Tooltip("Degrees per mouse pixel.")]
    [SerializeField] private float mouseSensitivity = 0.1f;
    [Tooltip("Degrees per second at full stick tilt (x = horizontal, y = vertical).")]
    [SerializeField] private Vector2 stickSensitivity = new Vector2(180f, 120f);
    [Tooltip("1 = linear. Higher values give finer aim near the center of the stick.")]
    [SerializeField] private float stickCurve = 1.5f;
    [SerializeField] private bool invertY = false;
    [Tooltip("How far you can look up (degrees). 89 = straight up.")]
    [SerializeField, Range(10f, 89f)] private float lookUpLimit = 89f;
    [Tooltip("How far you can look down (degrees). 89 = straight down.")]
    [SerializeField, Range(10f, 89f)] private float lookDownLimit = 89f;

    [Header("Orbit limits (keep the camera out of the floor)")]
    [Tooltip("The camera will not orbit lower than this height above the player's feet (meters). Past that point it only turns.")]
    [SerializeField] private float minCameraHeight = 0.4f;
    [Tooltip("The camera will not orbit higher than this angle above the player (degrees). Past that point it only turns.")]
    [SerializeField, Range(30f, 89f)] private float maxOrbitPitch = 80f;

    [Header("Collision")]
    [SerializeField] private LayerMask collisionMask = ~0;
    [Tooltip("Size of the camera's 'bumper'. Smaller = the camera gets pushed in less by nearby surfaces.")]
    [SerializeField] private float collisionRadius = 0.25f;
    [Tooltip("How fast the camera glides back out after being pushed in.")]
    [SerializeField] private float zoomOutSpeed = 6f;

    [Header("Crosshair")]
    [SerializeField] private bool showCrosshair = true;
    [SerializeField] private Color crosshairColor = Color.white;

    private Camera cam;
    private float baseFieldOfView;
    private float aimBlend;
    private PlayerController player;
    private CharacterController body;
    private float runBlend;
    private float wantedDistance;   // chosen with the mouse wheel
    private float smoothedDistance;

    private float yaw;
    private float pitch;            // where you LOOK (negative = up)
    private float currentShoulder;  // after collision and easing
    private float currentArm;       // distance behind the shoulder point, after collision and easing

    private readonly RaycastHit[] castBuffer = new RaycastHit[16];

    public float Yaw => yaw;
    public float Pitch => pitch;

    /// <summary>0 = normal view, 1 = fully zoomed in.</summary>
    public float AimAmount => aimBlend;
    public bool IsAiming => aimBlend > 0.5f;

    // --------------------------------------------------------------- Lifecycle

    private void Awake()
    {
        cam = GetComponent<Camera>();
        baseFieldOfView = cam.fieldOfView;

        if (input == null) input = FindFirstObjectByType<PlayerInputHandler>();
        if (target == null && input != null) target = input.transform;
        if (target != null) player = target.GetComponent<PlayerController>();
        if (target != null) body = target.GetComponent<CharacterController>();

        if (target == null || input == null)
            Debug.LogError("ThirdPersonCamera: needs a Target and a PlayerInputHandler in the scene.", this);
    }

    private void Start()
    {
        yaw = target != null ? target.eulerAngles.y : transform.eulerAngles.y;
        pitch = 8f;
        currentShoulder = shoulderOffset;
        wantedDistance = smoothedDistance = Mathf.Clamp(defaultDistance, closestDistance, farthestDistance);
        currentArm = wantedDistance;
    }

    private void OnDisable()
    {
        if (cam != null) cam.fieldOfView = baseFieldOfView;
    }

    private void Update()
    {
        if (input == null) return;

        float dt = Time.deltaTime;

        // Aim blend: 0 = normal view, 1 = fully aiming. Releases by itself if input is switched off (menus).
        // Characters whose right click is an ability (Edo's web) do not get the aim zoom.
        bool aimAllowed = player == null || player.AimAvailable;
        float aimTarget = (aimAllowed && input.Aim.IsPressed()) ? 1f : 0f;
        aimBlend = Mathf.Lerp(aimBlend, aimTarget, 1f - Mathf.Exp(-aimBlendSpeed * dt));
        if (Mathf.Abs(aimBlend - aimTarget) < 0.001f) aimBlend = aimTarget;

        // Run blend: 0 = normal, 1 = fully zoomed out (running or sliding).
        bool zoomOut = player != null && (player.IsMovingFast || (zoomOutWhileSwinging && player.IsMovementOverridden));
        float runTarget = zoomOut ? 1f : 0f;
        runBlend = Mathf.Lerp(runBlend, runTarget, 1f - Mathf.Exp(-runBlendSpeed * dt));
        if (Mathf.Abs(runBlend - runTarget) < 0.001f) runBlend = runTarget;

        ApplyFieldOfView();

        // Mouse wheel: closer or farther. While a web is attached the wheel belongs to the web.
        if (player == null || !player.IsMovementOverridden)
            wantedDistance = Mathf.Clamp(wantedDistance - input.Scroll * zoomStep, closestDistance, farthestDistance);
        smoothedDistance = Mathf.Lerp(smoothedDistance, wantedDistance, 1f - Mathf.Exp(-zoomSmoothing * dt));

        // Slower look while aiming makes small adjustments easier.
        float sensitivityScale = Mathf.Lerp(1f, aimSensitivity, aimBlend);

        // Mouse delta is already "per frame": no deltaTime.
        Vector2 mouse = input.MouseLook * (mouseSensitivity * sensitivityScale);

        // Stick is a rate: apply response curve, then scale by deltaTime.
        Vector2 stick = input.StickLook;
        if (stick.sqrMagnitude > 0.0001f)
            stick = stick.normalized * Mathf.Pow(stick.magnitude, stickCurve);
        stick = Vector2.Scale(stick, stickSensitivity) * (dt * sensitivityScale);

        Vector2 look = mouse + stick;
        float ySign = invertY ? 1f : -1f; // mouse up = look up = pitch decreases

        yaw += look.x;
        pitch = Mathf.Clamp(pitch + ySign * look.y, -lookUpLimit, lookDownLimit);

        // Rotation is set here (not in LateUpdate) so the player reads it this frame.
        transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
    }

    private void LateUpdate()
    {
        if (target == null) return;

        // The camera pivot follows the character's current height (lower when crouching or sliding).
        // Measured from the feet, wherever the object's origin is.
        float feet = body != null ? body.center.y - body.height * 0.5f : 0f;
        float ratio = player != null ? player.HeightRatio : 1f;
        Vector3 offset = new Vector3(0f, feet + headHeight * ratio, 0f);
        Vector3 pivot = target.position + offset;

        // Blend the framing toward the aim framing.
        float wantedShoulder = Mathf.Lerp(shoulderOffset, aimShoulderOffset, aimBlend);
        float wantedArm = Mathf.Lerp(smoothedDistance + runDistanceBoost * runBlend,
            Mathf.Min(aimDistance, smoothedDistance), aimBlend); // aiming never moves the camera farther out

        // Where the camera ORBITS is limited so it stays above the ground and below straight overhead.
        // Where it LOOKS is not: past the orbit limits only the view turns.
        float lowestOrbit = Mathf.Asin(Mathf.Clamp((feet + minCameraHeight - offset.y) / Mathf.Max(0.1f, wantedArm), -1f, 1f)) * Mathf.Rad2Deg;
        float orbitPitch = Mathf.Clamp(pitch, lowestOrbit, maxOrbitPitch);

        Quaternion orbitRotation = Quaternion.Euler(orbitPitch, yaw, 0f);
        Quaternion lookRotation = Quaternion.Euler(pitch, yaw, 0f);

        Vector3 right = orbitRotation * Vector3.right;
        Vector3 back = orbitRotation * Vector3.back;

        float k = 1f - Mathf.Exp(-zoomOutSpeed * Time.deltaTime);

        // Step 1: move sideways to the shoulder. A wall beside you only slides the camera toward the middle.
        float allowedShoulder = wantedShoulder;
        if (Mathf.Abs(wantedShoulder) > 0.001f)
        {
            float side = Mathf.Sign(wantedShoulder);
            if (CastBlocked(pivot, collisionRadius, right * side, Mathf.Abs(wantedShoulder), out float sideHit))
                allowedShoulder = side * Mathf.Max(0f, sideHit - 0.02f);
        }

        if (Mathf.Abs(allowedShoulder) < Mathf.Abs(currentShoulder)) currentShoulder = allowedShoulder; // snap in
        else currentShoulder = Mathf.Lerp(currentShoulder, allowedShoulder, k);                       // glide out

        Vector3 shoulderPoint = pivot + right * currentShoulder;

        // Step 2: move back from the shoulder. Only something behind the camera brings it closer.
        float allowedArm = wantedArm;
        if (CastBlocked(shoulderPoint, collisionRadius, back, wantedArm, out float backHit))
            allowedArm = backHit;

        if (allowedArm < currentArm) currentArm = allowedArm;                    // snap in
        else currentArm = Mathf.Lerp(currentArm, allowedArm, k);                 // glide out

        transform.SetPositionAndRotation(shoulderPoint + back * currentArm, lookRotation);
    }

    // --------------------------------------------------------------- Collision

    /// <summary>Sweeps a sphere and reports how far it can go. The player's own colliders never block it.</summary>
    private bool CastBlocked(Vector3 origin, float radius, Vector3 direction, float maxDistance, out float hitDistance)
    {
        hitDistance = maxDistance;

        int count = Physics.SphereCastNonAlloc(origin, radius, direction, castBuffer, maxDistance,
            collisionMask, QueryTriggerInteraction.Ignore);

        bool blocked = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = castBuffer[i];

            if (hit.distance <= 0f) continue;                          // the sphere started inside it
            if (hit.collider.transform.IsChildOf(target)) continue;     // the player never blocks the camera

            if (hit.distance < hitDistance)
            {
                hitDistance = hit.distance;
                blocked = true;
            }
        }
        return blocked;
    }

    // -------------------------------------------------------------------- View

    private void ApplyFieldOfView()
    {
        if (cam == null) return;

        // Dividing the tangent of the half-angle by the zoom gives a true "Nx" zoom.
        float halfBase = baseFieldOfView * 0.5f * Mathf.Deg2Rad;
        float aimFieldOfView = 2f * Mathf.Atan(Mathf.Tan(halfBase) / aimZoom) * Mathf.Rad2Deg;

        float normalFieldOfView = baseFieldOfView + runFieldOfViewBoost * runBlend;
        cam.fieldOfView = Mathf.Lerp(normalFieldOfView, aimFieldOfView, aimBlend);
    }

    private void OnGUI()
    {
        if (!showCrosshair || (input != null && !input.GameplayEnabled)) return;

        float cx = Screen.width * 0.5f;
        float cy = Screen.height * 0.5f;

        GUI.color = crosshairColor;
        GUI.DrawTexture(new Rect(cx - 2f, cy - 2f, 4f, 4f), Texture2D.whiteTexture);
        GUI.color = Color.white;
    }
}