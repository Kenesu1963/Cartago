using UnityEngine;

/// <summary>
/// Wall crawling (part of PlayerController), for characters with Can Wall Crawl ticked in their CharacterData.
///
/// STICK    Press jump while facing a wall up close (on the ground or in the air).
/// CRAWL    W / S = up / down, A / D = sideways. Goes around inside and outside corners,
///          climbs onto the top of the wall, and steps off when you crawl down to the floor.
///          With run toggled on you crawl faster.
/// UNSTICK  Jump (leap away), crouch (let go and drop) or connect a web.
/// </summary>
public partial class PlayerController
{
    [Header("Wall crawl")]
    [Tooltip("Crawling speed with run toggled off (m/s).")]
    [SerializeField] private float wallCrawlSpeed = 4f;
    [Tooltip("Crawling speed with run toggled on: 0 = walking speed, 0.5 = halfway, 1 = running speed.")]
    [SerializeField, Range(0f, 1f)] private float wallSprintBlend = 0.5f;
    [Tooltip("How close to the wall you must be to stick (meters from the body's surface).")]
    [SerializeField] private float wallStickDistance = 0.3f;
    [Tooltip("Speed away from the wall when you jump off (m/s).")]
    [SerializeField] private float wallJumpPush = 7f;
    [Tooltip("Speed away from the wall when you leave it with a web (m/s).")]
    [SerializeField] private float wallWebPush = 4f;
    [SerializeField] private LayerMask wallMask = ~0;

    private const float MaxWallTilt = 0.35f; // how far from vertical a surface can be (normal.y)

    private readonly RaycastHit[] wallHits = new RaycastHit[16];
    private bool isOnWall;
    private Vector3 wallNormal; // points from the wall toward the player

    public bool IsOnWall => isOnWall;

    private Vector3 BodyCenter => transform.TransformPoint(controller.center);
    private float WallGap => controller.radius + controller.skinWidth;

    /// <summary>Returns true if wall crawling handled the movement this frame.</summary>
    private bool UpdateWallCrawl(CharacterData data, Vector2 moveInput, float jumpHeight, float currentGravity, float dt)
    {
        bool canCrawl = data != null && data.CanWallCrawl;

        if (!isOnWall)
        {
            if (!canCrawl || IsMovementOverridden || !input.Jump.WasPressedThisFrame()) return false;
            if (!TryStickToWall()) return false;
        }
        else
        {
            if (!canCrawl) { LeaveWall(Vector3.zero); return false; }

            if (IsMovementOverridden) // a web connected: push off and let the swing take over
            {
                LeaveWall(wallNormal * wallWebPush);
                return false;
            }

            if (input.Jump.WasPressedThisFrame())
            {
                float up = Mathf.Sqrt(2f * Mathf.Abs(currentGravity) * jumpHeight);
                LeaveWall(wallNormal * wallJumpPush + Vector3.up * up);
                return false;
            }

            if (input.Crouch.WasPressedThisFrame())
            {
                LeaveWall(wallNormal * 1.5f);
                return false;
            }
        }

        return Crawl(moveInput, currentGravity, dt);
    }

    private bool TryStickToWall()
    {
        float reach = WallGap + wallStickDistance;
        if (!ProbeWall(BodyCenter, transform.forward, reach, out RaycastHit hit)) return false;
        if ((isCrouching || isSliding) && !CanStand()) return false;

        isOnWall = true;
        wallNormal = hit.normal;
        isRunning = false;
        isCrouching = false;
        isSliding = false;
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;
        jumpBufferTimer = 0f;
        coyoteTimer = 0f;
        jumpsUsed = 0;
        return true;
    }

    private void LeaveWall(Vector3 velocity)
    {
        isOnWall = false;
        SetVelocity(velocity);
        jumpBufferTimer = 0f;
        jumpsUsed = 1; // the wall counts as the first jump, air jumps are still available
    }

    private bool Crawl(Vector2 moveInput, float currentGravity, float dt)
    {
        // Lost the wall (for example it moved or disappeared): fall.
        if (!ProbeWall(BodyCenter, -wallNormal, WallGap + 0.5f, out RaycastHit wall))
        {
            LeaveWall(Vector3.zero);
            return false;
        }
        wallNormal = wall.normal;

        float speed = runToggled
            ? Mathf.Lerp(moveSpeed, moveSpeed * runSpeedMultiplier, wallSprintBlend)
            : wallCrawlSpeed;

        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, wallNormal).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, -wallNormal).normalized;
        float step = speed * dt;

        // Sideways: turn at inside corners, wrap around outside corners.
        if (Mathf.Abs(moveInput.x) > 0.1f)
        {
            Vector3 side = right * Mathf.Sign(moveInput.x);

            if (ProbeWall(BodyCenter, side, WallGap + 0.05f, out RaycastHit inside))
            {
                wallNormal = inside.normal;
                return true;
            }

            if (!ProbeWall(BodyCenter + side * step, -wallNormal, WallGap + 0.5f, out _))
            {
                WrapCorner(side, step);
                return true;
            }
        }

        // Top edge: hop up and over onto the surface above.
        if (moveInput.y > 0.1f && !ProbeWall(BodyCenter + up * step, -wallNormal, WallGap + 0.5f, out _))
        {
            float rise = controller.height * 0.5f + 0.3f;
            LeaveWall(-wallNormal * 3f + Vector3.up * Mathf.Sqrt(2f * Mathf.Abs(currentGravity) * rise));
            return false;
        }

        Vector3 move = Vector3.ClampMagnitude(right * moveInput.x + up * moveInput.y, 1f) * step;
        Vector3 keepClose = -wallNormal * (wall.distance - WallGap); // hold the body against the surface
        CollisionFlags flags = controller.Move(move + keepClose);

        // Crawled down to the floor: stand on it.
        if (moveInput.y < -0.1f && (flags & CollisionFlags.Below) != 0)
        {
            LeaveWall(Vector3.zero);
            jumpsUsed = 0;
        }
        return true;
    }

    /// <summary>Moves around an outside corner onto the next face of the wall.</summary>
    private void WrapCorner(Vector3 side, float step)
    {
        // Look back from just past the edge to find the face around the corner.
        Vector3 behindEdge = BodyCenter + side * step - wallNormal * (WallGap + 0.2f);
        if (!ProbeWall(behindEdge, -side, step + WallGap, out RaycastHit face)) return; // no next face: stop at the edge

        Vector3 target = face.point + face.normal * WallGap;
        Vector3 delta = target - BodyCenter;
        Vector3 clearEdge = side * Vector3.Dot(delta, side);

        controller.Move(clearEdge);         // first out past the edge
        controller.Move(delta - clearEdge); // then in alongside the new face
        wallNormal = face.normal;
    }

    /// <summary>Nearest steep surface along a ray, ignoring the player's own colliders.</summary>
    private bool ProbeWall(Vector3 origin, Vector3 direction, float distance, out RaycastHit nearest)
    {
        nearest = default;
        float best = float.MaxValue;

        int count = Physics.RaycastNonAlloc(origin, direction, wallHits, distance, wallMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = wallHits[i];
            if (hit.distance >= best || hit.collider.transform.IsChildOf(transform)) continue;
            if (Mathf.Abs(hit.normal.y) > MaxWallTilt) continue; // floor, ceiling or slope

            best = hit.distance;
            nearest = hit;
        }
        return best < float.MaxValue;
    }
}