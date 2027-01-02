using UnityEngine;

/// <summary>
/// Wall and ceiling crawling (part of PlayerController), for characters with Can Wall Crawl ticked in their CharacterData.
///
/// STICK    Press jump while facing a wall up close (on the ground or in the air).
/// CRAWL    W / S = up / down, A / D = sideways. Goes around inside and outside corners,
///          climbs onto the top of the wall, and steps off when you crawl down to the floor.
///          With run toggled on you crawl faster.
/// CEILING  Keep crawling up into a ceiling and you carry straight on across it. Crawl into a wall and
///          you carry straight on down it. Ledges work too: off the bottom of a wall onto the underside,
///          and off the edge of a ceiling up onto the outer face.
///          On the ceiling WASD is relative to the camera. Keys you were already holding when you went
///          around a corner keep carrying you the same way until you let go.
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

    [Header("Ceiling crawl")]
    [Tooltip("Speed downward when you jump off a ceiling (m/s). You also keep your crawling speed.")]
    [SerializeField] private float ceilingJumpPush = 3f;

    private const float MaxWallTilt = 0.35f; // how far from vertical a surface can be (normal.y)

    private const float MinCeilingDown = 0.65f; // how much a surface must face down to count as a ceiling (-normal.y)
    private const float CameraCatchUpAngle = 45f; // degrees

    private readonly RaycastHit[] wallHits = new RaycastHit[16];
    private bool isOnWall;
    private Vector3 wallNormal; // points from the wall toward the player

    private bool isOnCeiling;
    private Vector3 ceilingFacing = Vector3.forward; // body forward: opposite to travel, so the pose goes head first

    // Keys held while going around a corner keep their meaning until released.
    private Vector2 wallInputX = Vector2.right; // what A / D means on the wall
    private Vector2 wallInputY = Vector2.up;    // what W / S means on the wall
    private bool ceilingLatched;
    private Vector3 latchedRight;               // what A / D means on the ceiling (world space)
    private Vector3 latchedForward;             // what W / S means on the ceiling (world space)

    public bool IsOnWall => isOnWall;
    public bool IsOnCeiling => isOnCeiling;

    private Vector3 BodyCenter => transform.TransformPoint(controller.center);
    private float WallGap => controller.radius + controller.skinWidth;
    private float CeilingGap => controller.height * 0.5f + controller.skinWidth; // body center to ceiling

    private float CrawlSpeed => runToggled
        ? Mathf.Lerp(moveSpeed, moveSpeed * runSpeedMultiplier, wallSprintBlend)
        : wallCrawlSpeed;

    private static Vector3 WallRight(Vector3 normal) => Vector3.Cross(Vector3.up, -normal).normalized;
    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z).normalized;

    /// <summary>Returns true if wall or ceiling crawling handled the movement this frame.</summary>
    private bool UpdateWallCrawl(CharacterData data, Vector2 moveInput, Quaternion cameraYaw, float jumpHeight,
        float currentGravity, float dt)
    {
        bool canCrawl = data != null && data.CanWallCrawl;

        if (!isOnWall && !isOnCeiling)
        {
            if (!canCrawl || IsMovementOverridden || !input.Jump.WasPressedThisFrame()) return false;
            if (!TryStickToWall()) return false;
        }
        else
        {
            if (!canCrawl) { LeaveSurface(Vector3.zero); return false; }

            if (IsMovementOverridden) // a web connected: push off and let the swing take over
            {
                LeaveSurface(isOnCeiling ? Vector3.down : wallNormal * wallWebPush);
                return false;
            }

            if (input.Jump.WasPressedThisFrame())
            {
                if (isOnCeiling)
                {
                    // Drop away from the ceiling, keeping the speed you were crawling at.
                    Vector3 travel = CeilingMove(moveInput, cameraYaw) * CrawlSpeed;
                    LeaveSurface(travel + Vector3.down * ceilingJumpPush);
                }
                else
                {
                    float up = Mathf.Sqrt(2f * Mathf.Abs(currentGravity) * jumpHeight);
                    LeaveSurface(wallNormal * wallJumpPush + Vector3.up * up);
                }
                return false;
            }

            if (input.Crouch.WasPressedThisFrame())
            {
                LeaveSurface(isOnCeiling ? Vector3.down * 1.5f : wallNormal * 1.5f);
                return false;
            }
        }

        if (moveInput.sqrMagnitude < 0.01f)
            ReleaseLatch(); // keys let go: back to the normal controls

        return isOnCeiling
            ? CrawlCeiling(moveInput, cameraYaw, dt)
            : Crawl(moveInput, currentGravity, dt);
    }

    private bool TryStickToWall()
    {
        float reach = WallGap + wallStickDistance;
        if (!ProbeWall(BodyCenter, transform.forward, reach, out RaycastHit hit)) return false;
        if ((isCrouching || isSliding) && !CanStand()) return false;

        isOnWall = true;
        ReleaseLatch();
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

    private void LeaveSurface(Vector3 velocity)
    {
        isOnWall = false;
        isOnCeiling = false;
        ReleaseLatch();
        SetVelocity(velocity);
        jumpBufferTimer = 0f;
        jumpsUsed = 1; // the wall or ceiling counts as the first jump, air jumps are still available
    }

    private void ReleaseLatch()
    {
        wallInputX = Vector2.right;
        wallInputY = Vector2.up;
        ceilingLatched = false;
    }

    private bool Crawl(Vector2 rawInput, float currentGravity, float dt)
    {
        Vector2 moveInput = wallInputX * rawInput.x + wallInputY * rawInput.y;

        // Lost the wall (for example it moved or disappeared): fall.
        if (!ProbeWall(BodyCenter, -wallNormal, WallGap + 0.5f, out RaycastHit wall))
        {
            LeaveSurface(Vector3.zero);
            return false;
        }
        wallNormal = wall.normal;

        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, wallNormal).normalized;
        Vector3 right = WallRight(wallNormal);
        float step = CrawlSpeed * dt;

        // Up into a ceiling: carry on across it, moving away from this wall.
        if (moveInput.y > 0.1f && ProbeCeiling(BodyCenter, CeilingGap + step + 0.1f, out RaycastHit ceiling))
        {
            controller.Move(Vector3.up * Mathf.Max(0f, ceiling.distance - CeilingGap));
            EnterCeiling(Flat(wallNormal));
            return true;
        }

        // Off the bottom edge: wrap underneath.
        if (moveInput.y < -0.1f && !ProbeWall(BodyCenter - up * step, -wallNormal, WallGap + 0.5f, out _)
            && TryWrapUnder(step))
            return true;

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
            LeaveSurface(-wallNormal * 3f + Vector3.up * Mathf.Sqrt(2f * Mathf.Abs(currentGravity) * rise));
            return false;
        }

        Vector3 move = Vector3.ClampMagnitude(right * moveInput.x + up * moveInput.y, 1f) * step;
        Vector3 keepClose = -wallNormal * (wall.distance - WallGap); // hold the body against the surface
        CollisionFlags flags = controller.Move(move + keepClose);

        // Crawled down to the floor: stand on it.
        if (moveInput.y < -0.1f && (flags & CollisionFlags.Below) != 0)
        {
            LeaveSurface(Vector3.zero);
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

    // ----------------------------------------------------------------- Ceiling

    /// <summary>Switches to the ceiling. "away" is the horizontal normal of the wall being left.</summary>
    private void EnterCeiling(Vector3 away)
    {
        // Same keys, same motion: what moved you up the wall now moves you away from it.
        Vector3 right = WallRight(away);
        latchedRight = right * wallInputX.x + away * wallInputX.y;
        latchedForward = right * wallInputY.x + away * wallInputY.y;
        ceilingLatched = true;

        isOnWall = false;
        isOnCeiling = true;
        ceilingFacing = -away;
    }

    /// <summary>Switches from the ceiling to a wall, keeping the held keys going the same way.</summary>
    private void EnterWall(Vector3 normal, Vector3 inputRight, Vector3 inputForward)
    {
        Vector3 flat = Flat(normal);
        Vector3 right = WallRight(flat);

        // Moving toward the wall becomes moving down it. Moving out past an edge becomes moving up it.
        wallInputX = new Vector2(Vector3.Dot(inputRight, right), Vector3.Dot(inputRight, flat));
        wallInputY = new Vector2(Vector3.Dot(inputForward, right), Vector3.Dot(inputForward, flat));
        ceilingLatched = false;

        isOnCeiling = false;
        isOnWall = true;
        wallNormal = normal;
    }

    /// <summary>World-space directions of "right" and "forward" on the ceiling.</summary>
    private void CeilingBasis(Vector2 moveInput, Quaternion cameraYaw, out Vector3 right, out Vector3 forward)
    {
        right = cameraYaw * Vector3.right;
        forward = cameraYaw * Vector3.forward;
        if (!ceilingLatched) return;

        // Once the camera has turned to look roughly where you are going, hand over to camera controls.
        Vector3 held = latchedRight * moveInput.x + latchedForward * moveInput.y;
        Vector3 seen = right * moveInput.x + forward * moveInput.y;
        if (Vector3.Angle(held, seen) < CameraCatchUpAngle)
        {
            ceilingLatched = false;
            return;
        }

        right = latchedRight;
        forward = latchedForward;
    }

    private Vector3 CeilingMove(Vector2 moveInput, Quaternion cameraYaw)
    {
        CeilingBasis(moveInput, cameraYaw, out Vector3 right, out Vector3 forward);
        return Vector3.ClampMagnitude(right * moveInput.x + forward * moveInput.y, 1f);
    }

    private bool CrawlCeiling(Vector2 moveInput, Quaternion cameraYaw, float dt)
    {
        // Lost the ceiling: fall.
        if (!ProbeCeiling(BodyCenter, CeilingGap + 0.5f, out RaycastHit ceiling))
        {
            LeaveSurface(Vector3.zero);
            return false;
        }

        CeilingBasis(moveInput, cameraYaw, out Vector3 right, out Vector3 forward);
        Vector3 move = Vector3.ClampMagnitude(right * moveInput.x + forward * moveInput.y, 1f);
        Vector3 keepClose = Vector3.up * (ceiling.distance - CeilingGap);

        if (move.sqrMagnitude < 0.01f)
        {
            controller.Move(keepClose);
            return true;
        }

        Vector3 direction = move.normalized;
        float step = CrawlSpeed * dt * move.magnitude;
        ceilingFacing = -direction;

        // Into a wall: carry on down it. The long ray and the gap check also catch walls met at an angle.
        if (ProbeWall(BodyCenter, direction, (WallGap + 0.05f) * 3f, out RaycastHit wall))
        {
            float facing = -Vector3.Dot(direction, Flat(wall.normal));
            if (facing > 0.35f && wall.distance * facing <= WallGap + 0.08f)
            {
                EnterWall(wall.normal, right, forward);
                return true;
            }
        }

        // Off the edge: wrap up onto the outer face. If there is none, stop at the edge.
        if (!ProbeCeiling(BodyCenter + direction * step, CeilingGap + 0.5f, out _))
        {
            TryWrapOver(ceiling, direction, step, right, forward);
            return true;
        }

        controller.Move(direction * step + keepClose);
        return true;
    }

    /// <summary>From the underside of a ledge, around its edge and onto its outer face.</summary>
    private void TryWrapOver(RaycastHit ceiling, Vector3 direction, float step, Vector3 right, Vector3 forward)
    {
        // Look back from just past the edge, slightly above the underside.
        Vector3 pastEdge = BodyCenter + direction * (step + 0.05f);
        pastEdge.y = ceiling.point.y + 0.05f;
        if (!ProbeWall(pastEdge, -direction, step + WallGap, out RaycastHit face)) return;

        Vector3 start = BodyCenter;
        Vector3 target = face.point + face.normal * WallGap;
        Vector3 delta = target - start;

        controller.Move(new Vector3(delta.x, 0f, delta.z)); // first out past the edge
        controller.Move(Vector3.up * delta.y);              // then up alongside the face

        if (ProbeWall(BodyCenter, -face.normal, WallGap + 0.5f, out _))
            EnterWall(face.normal, right, forward);
        else
        {
            // Something was in the way: go back the way we came.
            Vector3 back = start - BodyCenter;
            controller.Move(Vector3.up * back.y);
            controller.Move(new Vector3(back.x, 0f, back.z));
        }
    }

    /// <summary>From the face of a raised wall, around its bottom edge and onto the underside.</summary>
    private bool TryWrapUnder(float step)
    {
        Vector3 away = Flat(wallNormal);
        Vector3 belowFace = BodyCenter - away * (WallGap + 0.1f) + Vector3.down * step;
        if (!ProbeCeiling(belowFace, step + 0.1f, out RaycastHit under)) return false;

        Vector3 start = BodyCenter;
        controller.Move(Vector3.up * (under.point.y - CeilingGap - start.y)); // first down below the edge
        controller.Move(-away * (WallGap + 0.1f));                            // then in underneath

        if (!ProbeCeiling(BodyCenter, CeilingGap + 0.5f, out _))
        {
            // Not enough room under there: go back the way we came.
            Vector3 back = start - BodyCenter;
            controller.Move(new Vector3(back.x, 0f, back.z));
            controller.Move(Vector3.up * back.y);
            return false;
        }

        EnterCeiling(away);
        ceilingFacing = away; // travelling back under the ledge
        return true;
    }

    // ------------------------------------------------------------------ Probes

    /// <summary>Nearest downward-facing surface above a point, ignoring the player's own colliders.</summary>
    private bool ProbeCeiling(Vector3 origin, float distance, out RaycastHit nearest)
    {
        nearest = default;
        float best = float.MaxValue;

        int count = Physics.RaycastNonAlloc(origin, Vector3.up, wallHits, distance, wallMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = wallHits[i];
            if (hit.distance >= best || hit.collider.transform.IsChildOf(transform)) continue;
            if (hit.normal.y > -MinCeilingDown) continue; // not facing down enough

            best = hit.distance;
            nearest = hit;
        }
        return best < float.MaxValue;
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