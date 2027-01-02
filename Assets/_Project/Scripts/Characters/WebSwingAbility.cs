using UnityEngine;

/// <summary>
/// Spider-Man style web swinging. With this ability selected, hold the right mouse button
/// (left trigger on gamepad) to shoot a web at whatever the crosshair points at.
///
/// TARGET MARKER
///   Little parentheses ( ) appear at the sides of the crosshair when the web can reach the surface
///   you are aiming at (within Web Range). White = you will swing, amber = pull only.
///
/// ANCHOR ABOVE YOU: SWING
///   You stay attached while you hold the button. Let go to launch.
///   - BOOST ONLY ON THE GROUND: if you shoot from the ground you get a yank toward the anchor, and a push
///     along your swing direction while your feet are still on the floor. That is what gets you moving.
///   - In the air there is no boost. The swing is pure momentum and gravity. The rope does not stretch:
///     while it is taut you travel on a circle around the anchor. Catching a slack rope keeps part of your speed.
///   - ATTACH PULL: right after the web connects it gets a bit shorter, which tugs you into the swing.
///   While swinging: gravity swings you like a pendulum, the rope never lets you get further than its
///   length, and WASD steers a little. The rope only reels itself in while your feet are on the ground.
///   MOUSE WHEEL: scroll down to reel in (shorter), scroll up to let out (longer). Once you use the wheel,
///   the ground reel stops for the rest of that swing, so the length you chose stays.
///   Space also lets go (and jumps if you still have a jump). On release you get a speed boost and a
///   small upward kick.
///
/// ANCHOR LEVEL WITH YOU (aiming straight ahead) also swings.
///
/// ANCHOR BELOW YOU: QUICK PULL
///   A quick pull toward the anchor, then the web lets go. You are not left attached.
///
/// ONLY EDO HAS THIS. It is Edo's second ability: Edo's list is Empty (aim zoom), Web Swing.
/// Switch with Q / E (AbilitySystem). While Web Swing is selected the right mouse button is the web
/// and there is NO zoom of any kind.
///
/// WEB RANGE is the stat to change for a longer or shorter web (default 30 m): the slider at the top.
///
/// SETUP: the component sits on Edo's object. Easiest: Tools > Project Setup > Add Web Swing To Edo.
/// </summary>
[DefaultExecutionOrder(-10)] // runs before PlayerController, so a release this frame affects this frame's movement
public class WebSwingAbility : CharacterAbility, IMovementOverride
{
    [Header("Range")]
    [Tooltip("How far the web can reach, in meters, measured from the player. Drag the slider, or change it from code with WebRange.")]
    [SerializeField, Range(5f, 150f)] private float webRange = 30f;

    [Header("References (auto-found if empty)")]
    [SerializeField] private PlayerController player;
    [SerializeField] private PlayerInputHandler input;
    [SerializeField] private Camera aimCamera;

    [Header("Targeting")]
    [Tooltip("Forgiveness: if the crosshair just misses a surface, a fatter ray of this radius (meters) can still catch it. 0 = off.")]
    [SerializeField] private float aimAssistRadius = 0.5f;
    [Tooltip("What the web can stick to. The player is always ignored.")]
    [SerializeField] private LayerMask attachMask = ~0;
    [Tooltip("Seconds before you can shoot again after letting go or missing.")]
    [SerializeField] private float cooldown = 0.15f;
    [Tooltip("Lowest anchor that still starts a swing, in meters relative to where the rope holds you. Lower is a quick pull. Aiming level hits about -0.1.")]
    [SerializeField] private float swingLowestAnchor = -0.45f;

    [Header("Target marker (the parentheses next to the crosshair)")]
    [SerializeField] private bool showMarker = true;
    [Tooltip("Color when you will swing from the surface.")]
    [SerializeField] private Color markerColor = new Color(0.95f, 0.95f, 1f, 0.95f);
    [Tooltip("Color when the surface is below you and the web will only pull.")]
    [SerializeField] private Color pullOnlyMarkerColor = new Color(1f, 0.78f, 0.25f, 0.95f);
    [Tooltip("Distance from the crosshair center to each parenthesis, in pixels (at 1080p).")]
    [SerializeField] private float markerGap = 26f;
    [Tooltip("Size of the parentheses (at 1080p).")]
    [SerializeField] private float markerSize = 46f;

    [Header("Ground boost (only when you are on the ground)")]
    [Tooltip("Yank toward the anchor when the web connects while you stand on the ground (m/s). In the air there is no yank.")]
    [SerializeField] private float attachPull = 8f;
    [Tooltip("Push along your swing direction, but ONLY while your feet are on the ground (m/s²). In the air there is no boost. 0 = off.")]
    [SerializeField] private float boostAcceleration = 12f;

    [Header("Swing feel")]
    [Tooltip("How fast the rope shortens while your feet are on the ground (m/s). This lifts you into the swing. In the air the length stays put.")]
    [SerializeField] private float groundReelSpeed = 3f;
    [Tooltip("The rope never gets shorter than this (meters).")]
    [SerializeField] private float minRopeLength = 3f;
    [Tooltip("Speed the swing eases toward if it gets faster than this (m/s). A soft limit, not a wall.")]
    [SerializeField] private float maxSwingSpeed = 28f;
    [Tooltip("How much WASD steers you while swinging (m/s²).")]
    [SerializeField] private float steerAcceleration = 10f;
    [Tooltip("1 = normal gravity. Lower makes swings floatier.")]
    [SerializeField, Range(0.2f, 1.5f)] private float swingGravityScale = 0.85f;
    [Tooltip("Air resistance while swinging (per second).")]
    [SerializeField] private float swingDrag = 0.1f;
    [Tooltip("When a slack rope snaps tight: 0 = the speed pulling away from the anchor is lost (hardest), 1 = it is turned into swing speed (smoothest).")]
    [SerializeField, Range(0f, 1f)] private float ropeCatchKeep = 0.5f;
    [Tooltip("Height of the point on your body the rope pulls on (meters above the feet).")]
    [SerializeField] private float ropeHeight = 1f;

    [Header("Attach pull (the web shortens right after it connects)")]
    [Tooltip("Fraction of the web length taken in. 0 = off.")]
    [SerializeField, Range(0f, 0.4f)] private float attachShorten = 0.12f;
    [Tooltip("Never takes in more than this (meters), so long webs do not yank too hard.")]
    [SerializeField] private float attachShortenMax = 3f;

    [Header("Mouse wheel reel")]
    [Tooltip("How much one wheel notch changes the rope length (meters). The longest rope is Web Range.")]
    [SerializeField] private float scrollStep = 2f;
    [Tooltip("How fast the rope moves to the new length (m/s).")]
    [SerializeField] private float scrollReelSpeed = 14f;

    [Header("Release")]
    [Tooltip("Speed multiplier when you let go of a swing. 1 = none.")]
    [SerializeField] private float releaseSpeedBoost = 1.15f;
    [Tooltip("Extra upward speed when you let go of a swing (m/s).")]
    [SerializeField] private float releaseUpwardBoost = 4f;
    [Tooltip("Letting go slower than this gives no boost (m/s).")]
    [SerializeField] private float minReleaseSpeed = 3f;

    [Header("Quick pull (anchors below you)")]
    [Tooltip("Speed of the quick pull toward the anchor (m/s).")]
    [SerializeField] private float pullSpeed = 28f;
    [Tooltip("How long the quick pull lasts at most (seconds).")]
    [SerializeField] private float pullDuration = 0.2f;
    [Tooltip("The pull covers at most this fraction of the distance to the anchor.")]
    [SerializeField, Range(0.1f, 0.9f)] private float pullMaxFraction = 0.5f;
    [Tooltip("After the pull the web lets go. This is the fraction of the pull speed you keep.")]
    [SerializeField, Range(0f, 1f)] private float pullExitSpeed = 0.6f;

    [Header("Web line")]
    [Tooltip("Where the line starts, relative to the player (x = right, y = up, z = forward).")]
    [SerializeField] private Vector3 lineOriginOffset = new Vector3(0.25f, 1.35f, 0.3f);
    [SerializeField] private float lineWidth = 0.05f;
    [SerializeField] private Color lineColor = new Color(0.95f, 0.95f, 1f, 0.95f);
    [Tooltip("Seconds for the web to fly out to its target.")]
    [SerializeField] private float shootTime = 0.07f;
    [Tooltip("Seconds for the web to pull back after letting go.")]
    [SerializeField] private float retractTime = 0.12f;

    // Web state
    private bool attached;
    private bool swingMode;           // anchor was above you: swing. Otherwise: quick pull only.
    private bool justAttached;        // the first frame of a swing (the ground yank happens here)
    private bool attachedFromGround;  // were you standing on the ground when the web connected?
    private bool pulling;             // true during the quick pull (anchors below you)
    private float pullTimer;
    private float pullStartDistance;
    private Vector3 anchor;
    private float ropeLength;
    private float cooldownTimer;
    private float pendingReel;        // wheel movement not applied yet (m, negative = shorten)
    private float reelPullSpeed;      // inward speed added by the reel last frame
    private float reelStartInward;    // speed toward the anchor you already had when the reel started
    private bool manualReel;          // the wheel was used on this web: no more ground reel
    private const float MaxRopeCorrection = 12f; // fastest the rope drags you back inside its length (m/s)

    // Crosshair target preview
    private bool hasTarget;
    private bool targetIsSwing;
    private readonly RaycastHit[] hitBuffer = new RaycastHit[32];
    private GUIStyle markerLeftStyle;
    private GUIStyle markerRightStyle;

    // Web line
    private LineRenderer line;
    private Material lineMaterial;
    private bool lineWanted;
    private bool isMissShot;
    private float lineExtend;
    private Vector3 lineTarget;

    // CharacterAbility
    protected override string DefaultName => "Web Swing";
    public override bool IsBusy => attached; // no switching abilities while the web is out

    /// <summary>The web's reach in meters. Can be changed at any time (upgrades, skill trees...).</summary>
    public float WebRange
    {
        get => webRange;
        set => webRange = Mathf.Max(0f, value);
    }

    public bool IsAttached => attached;

    // IMovementOverride
    public bool IsActive => attached;

    private Vector3 RopeOrigin => player.transform.position + Vector3.up * ropeHeight;
    private Vector3 LineOrigin => player.transform.TransformPoint(lineOriginOffset);

    // --------------------------------------------------------------- Lifecycle

    private void Awake()
    {
        if (player == null) player = GetComponentInParent<PlayerController>();
        if (input == null) input = GetComponentInParent<PlayerInputHandler>();
        if (aimCamera == null) aimCamera = Camera.main;

        if (player == null || input == null || aimCamera == null)
        {
            Debug.LogError("WebSwingAbility: needs a PlayerController, a PlayerInputHandler and a camera tagged MainCamera.", this);
            enabled = false;
        }
    }

    // OnEnable / OnDisable run when this ability is selected / deselected (or Edo is picked / left).
    private void OnEnable()
    {
        if (player == null) return;

        player.SetMovementOverride(this);
        player.ClaimAimButton(this); // right click is the web now, so the aim zoom stays off
    }

    private void OnDisable()
    {
        // Deselected: drop the web without a launch.
        attached = false;
        pulling = false;
        justAttached = false;
        hasTarget = false;
        lineWanted = false;
        lineExtend = 0f;
        if (line != null) line.enabled = false;

        if (player != null)
        {
            player.ClearMovementOverride(this);
            player.ReleaseAimButton(this); // right click goes back to the aim zoom
        }
    }

    private void OnDestroy()
    {
        if (lineMaterial != null) Destroy(lineMaterial);
    }

    private void Update()
    {
        if (player == null || input == null) return;

        float dt = Time.deltaTime;
        cooldownTimer = Mathf.Max(0f, cooldownTimer - dt);

        if (!attached)
        {
            UpdateTargetPreview();

            if (input.Aim.WasPressedThisFrame() && cooldownTimer <= 0f)
                Shoot();
        }
        else
        {
            hasTarget = false;

            float scroll = input.Scroll;
            if (!pulling && scroll != 0f)
            {
                manualReel = true;
                if (pendingReel * scroll < 0f) pendingReel = 0f; // changed direction: respond at once
                pendingReel = Mathf.Clamp(pendingReel + scroll * scrollStep, -3f * scrollStep, 3f * scrollStep);
            }

            if (!input.Aim.IsPressed() || input.Jump.WasPressedThisFrame())
            {
                // Let go of the button (or press Space). Letting go during the quick pull gives no launch boost.
                Release(!pulling);
            }
        }

        UpdateLine(dt);
    }

    // ---------------------------------------------------------------- Shooting

    private void Shoot()
    {
        Vector3 origin = RopeOrigin;
        Ray ray = aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)); // through the crosshair

        if (TryFindAnchor(ray, origin, out Vector3 point))
        {
            anchor = point;
            attached = true;
            ResetReel();
            ropeLength = Mathf.Max(minRopeLength, Vector3.Distance(origin, anchor));

            // Above you: swing. Below you (or level): quick pull only.
            swingMode = anchor.y - origin.y >= swingLowestAnchor;

            if (swingMode)
            {
                justAttached = true;
                pendingReel = -Mathf.Min(ropeLength * attachShorten, attachShortenMax); // the attach pull
                attachedFromGround = player.IsGrounded; // the boost only exists when you start from the ground
                pulling = false;
            }
            else
            {
                pulling = true;
                pullTimer = 0f;
                pullStartDistance = Vector3.Distance(origin, anchor);
            }

            lineTarget = anchor;
            lineWanted = true;
            isMissShot = false;
        }
        else
        {
            // Nothing in reach: the web flies out to full length and falls back.
            float cameraToPlayer = Vector3.Distance(ray.origin, origin);
            Vector3 farPoint = ray.origin + ray.direction * (cameraToPlayer + webRange);
            Vector3 direction = (farPoint - origin).normalized;

            lineTarget = origin + direction * webRange;
            lineWanted = true;
            isMissShot = true;
            cooldownTimer = cooldown;
        }
    }

    /// <summary>Checks, every frame, whether the crosshair is on something the web can reach.</summary>
    private void UpdateTargetPreview()
    {
        hasTarget = false;
        if (!showMarker) return;

        Vector3 origin = RopeOrigin;
        Ray ray = aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));

        if (TryFindAnchor(ray, origin, out Vector3 point))
        {
            hasTarget = true;
            targetIsSwing = point.y - origin.y >= swingLowestAnchor;
        }
    }

    private bool TryFindAnchor(Ray ray, Vector3 origin, out Vector3 point)
    {
        float maxDistance = Vector3.Distance(ray.origin, origin) + webRange;

        // First try: straight through the crosshair.
        int count = Physics.RaycastNonAlloc(ray, hitBuffer, maxDistance, attachMask, QueryTriggerInteraction.Ignore);
        if (PickNearestInRange(count, origin, out point))
            return true;

        // Second try: a fatter ray, so the web is forgiving near edges.
        if (aimAssistRadius > 0f)
        {
            count = Physics.SphereCastNonAlloc(ray, aimAssistRadius, hitBuffer, maxDistance, attachMask, QueryTriggerInteraction.Ignore);
            if (PickNearestInRange(count, origin, out point))
                return true;
        }

        point = default;
        return false;
    }

    private bool PickNearestInRange(int count, Vector3 origin, out Vector3 point)
    {
        float best = float.MaxValue;
        point = default;
        bool found = false;

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hitBuffer[i];

            if (hit.distance <= 0.001f) continue;                                  // started inside it, no usable hit point
            if (hit.collider.transform.IsChildOf(player.transform)) continue;       // never stick to yourself
            if (Vector3.Distance(origin, hit.point) > webRange) continue;            // out of reach

            if (hit.distance < best)
            {
                best = hit.distance;
                point = hit.point;
                found = true;
            }
        }
        return found;
    }

    // ------------------------------------------------------------------- Swing

    /// <summary>Called by PlayerController every frame while the web is attached.</summary>
    public Vector3 UpdateVelocity(Vector3 velocity, Vector3 wishDirection, float gravity, float dt)
    {
        Vector3 toAnchor = anchor - RopeOrigin;
        float distance = toAnchor.magnitude;
        Vector3 ropeDir = distance > 0.001f ? toAnchor / distance : Vector3.up; // from you toward the anchor

        // ---- Anchor below you: a quick pull, then the web lets go
        if (pulling)
        {
            pullTimer += dt;

            float stopDistance = Mathf.Max(minRopeLength, pullStartDistance * (1f - pullMaxFraction));
            bool arrived = distance <= stopDistance;
            bool timeUp = pullTimer >= pullDuration;
            bool blocked = pullTimer > 0.06f && velocity.magnitude < pullSpeed * 0.25f; // ran into something

            if (!arrived && !timeUp && !blocked)
                return ropeDir * pullSpeed; // zip toward the anchor, gravity ignored

            // The pull is over: let go and keep flying.
            pulling = false;
            attached = false;
            lineWanted = false;
            cooldownTimer = cooldown;
            return velocity * pullExitSpeed;
        }

        // ---- Anchor above you: the swing
        bool onGround = player.IsGrounded;

        // The yank when the web connects. Only if you shot it from the ground.
        if (justAttached)
        {
            justAttached = false;
            if (attachedFromGround)
                velocity += ropeDir * attachPull;
        }

        // Gravity, a little lighter than normal so swings feel floaty.
        velocity.y += gravity * swingGravityScale * dt;

        // The boost: ONLY while your feet are on the ground. In the air the swing is left alone,
        // so momentum and gravity decide how it flows.
        if (onGround && boostAcceleration > 0f)
        {
            Vector3 swingDir = Vector3.ProjectOnPlane(velocity, ropeDir);
            if (swingDir.sqrMagnitude < 4f)
                swingDir = Vector3.ProjectOnPlane(aimCamera.transform.forward, ropeDir); // nearly still: where the camera looks
            if (swingDir.sqrMagnitude > 0.0001f)
                velocity += swingDir.normalized * (boostAcceleration * dt);
        }

        // Steering with WASD.
        velocity += wishDirection * (steerAcceleration * dt);

        // On the ground the rope reels in to lift you into the swing. The mouse wheel takes over once used.
        if (onGround && !manualReel)
            ropeLength = Mathf.MoveTowards(ropeLength, minRopeLength, groundReelSpeed * dt);

        float reelInSpeed = ApplyReel(distance, dt);
        float inward = Vector3.Dot(velocity, ropeDir);

        if (reelInSpeed > 0f && reelPullSpeed <= 0f)
            reelStartInward = Mathf.Max(0f, inward);

        // A reel just finished: take away the speed toward the anchor that it gave you, but none you had before.
        if (reelInSpeed <= 0f && reelPullSpeed > 0f)
            velocity -= ropeDir * Mathf.Clamp(inward - reelStartInward, 0f, reelPullSpeed);
        reelPullSpeed = reelInSpeed;

        // A touch of air resistance, and a soft speed limit: faster than the limit eases back instead of snapping.
        velocity *= 1f - Mathf.Min(swingDrag * dt, 1f);

        float speed = velocity.magnitude;
        if (speed > maxSwingSpeed)
            velocity *= Mathf.Lerp(1f, maxSwingSpeed / speed, 1f - Mathf.Exp(-4f * dt));

        // The rope goes last, so nothing can carry you past its length.
        return ConstrainToRope(velocity, ropeDir, Mathf.Max(MaxRopeCorrection, reelInSpeed), dt);
    }

    /// <summary>
    /// A rope that does not stretch. If this frame's movement would take you further than the rope length,
    /// you end up on the circle around the anchor instead.
    /// </summary>
    private Vector3 ConstrainToRope(Vector3 velocity, Vector3 ropeDir, float maxCorrection, float dt)
    {
        if (dt <= 0f) return velocity;

        Vector3 origin = RopeOrigin;
        Vector3 fromAnchor = origin + velocity * dt - anchor; // where you would be
        if (fromAnchor.magnitude <= ropeLength) return velocity; // slack: fly freely

        Vector3 target = anchor + fromAnchor.normalized * ropeLength;
        Vector3 corrected = (target - origin) / dt;

        // Split into "toward the anchor" and "around the anchor".
        float toward = Mathf.Min(Vector3.Dot(corrected, ropeDir), maxCorrection); // no snapping if something left you far outside
        Vector3 around = corrected - ropeDir * Vector3.Dot(corrected, ropeDir);

        // Keep the swing speed, so the arc does not bleed momentum.
        float swingSpeed = Vector3.ProjectOnPlane(velocity, ropeDir).magnitude;
        if (swingSpeed > 2f)
        {
            // Only speed pulling AWAY from the anchor can be caught. Speed toward it (reeling) must not add to the swing.
            float away = Mathf.Max(0f, -Vector3.Dot(velocity, ropeDir));
            float caught = Mathf.Min(Mathf.Sqrt(swingSpeed * swingSpeed + away * away), swingSpeed * 1.5f);
            around = around.normalized * Mathf.Lerp(swingSpeed, caught, ropeCatchKeep);
        }

        return around + ropeDir * toward;
    }

    /// <summary>Moves the rope length by the pending amount (attach pull or mouse wheel). Returns how fast you should be pulled in.</summary>
    private float ApplyReel(float distance, float dt)
    {
        if (pendingReel == 0f || dt <= 0f) return 0f;

        // Reeling in a slack web: take up the slack first, so the wheel always does something.
        if (pendingReel < 0f)
            ropeLength = Mathf.Max(minRopeLength, Mathf.Min(ropeLength, distance));

        float change = Mathf.MoveTowards(0f, pendingReel, scrollReelSpeed * dt);
        pendingReel -= change;

        float before = ropeLength;
        ropeLength = Mathf.Clamp(ropeLength + change, minRopeLength, Mathf.Max(minRopeLength, webRange));

        // If something blocks you, do not let the rope wind far past where you are.
        if (change < 0f)
            ropeLength = Mathf.Max(ropeLength, Mathf.Min(before, distance - 1f));

        return Mathf.Max(0f, before - ropeLength) / dt;
    }

    private void ResetReel()
    {
        pendingReel = 0f;
        reelPullSpeed = 0f;
        manualReel = false;
    }

    private void Release(bool launch)
    {
        if (!attached) return;

        attached = false;
        pulling = false;
        justAttached = false;
        lineWanted = false; // the web pulls back
        cooldownTimer = cooldown;

        if (launch && player != null)
        {
            Vector3 velocity = player.Velocity;

            if (velocity.magnitude >= minReleaseSpeed)
            {
                velocity *= releaseSpeedBoost;
                velocity.y += releaseUpwardBoost;

                float cap = maxSwingSpeed * releaseSpeedBoost;
                if (velocity.magnitude > cap)
                    velocity = velocity.normalized * cap;

                player.SetVelocity(velocity);
            }
        }
    }

    // ---------------------------------------------------------------- Web line

    private void UpdateLine(float dt)
    {
        if (line == null)
        {
            if (!lineWanted) return;
            CreateLine();
        }

        if (lineWanted)
            lineExtend = Mathf.MoveTowards(lineExtend, 1f, dt / Mathf.Max(0.01f, shootTime));
        else
            lineExtend = Mathf.MoveTowards(lineExtend, 0f, dt / Mathf.Max(0.01f, retractTime));

        // A missed shot pulls back as soon as it has reached full length.
        if (isMissShot && lineExtend >= 1f)
        {
            lineWanted = false;
            isMissShot = false;
        }

        line.enabled = lineExtend > 0.001f;
        if (!line.enabled) return;

        Vector3 start = LineOrigin;
        line.SetPosition(0, start);
        line.SetPosition(1, Vector3.Lerp(start, lineTarget, lineExtend));
    }

    private void CreateLine()
    {
        var lineObject = new GameObject("Web Line");
        lineObject.transform.SetParent(transform, false);

        line = lineObject.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.startWidth = lineWidth;
        line.endWidth = lineWidth * 0.6f;
        line.numCapVertices = 3;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;

        Shader shader = Shader.Find("Sprites/Default"); // simple unlit shader that works in every render pipeline
        lineMaterial = new Material(shader);
        line.material = lineMaterial;
        line.startColor = lineColor;
        line.endColor = lineColor;
        line.enabled = false;
    }

    // --------------------------------------------------------------- Target marker

    // Only called while this ability is selected (the component is enabled).
    private void OnGUI()
    {
        if (!showMarker || !hasTarget || attached || input == null || !input.GameplayEnabled) return;
        if (Event.current.type != EventType.Repaint) return;

        EnsureMarkerStyles();

        float scale = Screen.height / 1080f;
        int fontSize = Mathf.Max(8, Mathf.RoundToInt(markerSize * scale));
        Color color = targetIsSwing ? markerColor : pullOnlyMarkerColor;

        markerLeftStyle.fontSize = fontSize;
        markerRightStyle.fontSize = fontSize;
        markerLeftStyle.normal.textColor = color;
        markerRightStyle.normal.textColor = color;

        float centerX = Screen.width * 0.5f;
        float centerY = Screen.height * 0.5f;
        float gap = markerGap * scale;
        float box = markerSize * 2f * scale;

        // "(" sits to the left of the crosshair, ")" to the right.
        GUI.Label(new Rect(centerX - gap - box, centerY - box * 0.5f, box, box), "(", markerLeftStyle);
        GUI.Label(new Rect(centerX + gap, centerY - box * 0.5f, box, box), ")", markerRightStyle);
    }

    private void EnsureMarkerStyles()
    {
        if (markerLeftStyle != null) return;

        markerLeftStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleRight,
            fontStyle = FontStyle.Bold,
            wordWrap = false
        };

        markerRightStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontStyle = FontStyle.Bold,
            wordWrap = false
        };
    }
}