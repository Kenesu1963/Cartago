using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One physical web. Each anchor flies from the hand and hooks its own thing, towing the silk, and sticks to the world, and the silk between them is simulated:
/// threads only pull (never push), sag a little, and can't pass through colliders, so they
/// hang tight across gaps and wrap around whatever is in the way. The size is fixed by the radius.
/// </summary>
public class SpiderSilk
{
    public delegate bool Probe(Vector3 origin, Vector3 direction, float distance, out RaycastHit hit);

    private const int PerSlice = 5, Rows = 10, Iterations = 12, MaxSteps = 90, Sides = 3;
    private const float Step = 1f / 60f, Gravity = 1.5f, Damping = 0.85f, Skin = 0.03f;
    private const float SpokeTightness = 0.99f;
    private const float RingSag = 0.07f, FrameSag = 0.11f; // how far threads bow inward between spokes
    private const float MarkSize = 0.13f;                 // length of the splat where an anchor hooks (m)
    private const int MarkLines = 3;
    private const float MissDistance = 30f;               // a web that hits nothing is gone after this (m)

    private Vector3 hand;
    private Vector3[] pos, prev, before, end;
    private bool[] follower;                // ring points between two spokes
    private Vector3[] hooks, tips, normals; // where each anchor ends up, where it is now, and the surface it hits
    private int[] slices;                   // each point sits between two anchors...
    private float[] across, outward;        // ...this far round from the first, and this far out from the center
    private bool[] pinned;
    private readonly List<Vector2Int> links = new List<Vector2Int>();
    private readonly List<float> rest = new List<float>();
    private readonly List<Vector2Int> threads = new List<Vector2Int>(); // the links you can see
    private Vector3[] vertices;
    private float thickness, speed, travelled, longest, clock;
    private int columns;
    private int steps;

    public bool Attached { get; private set; }
    public bool Done { get; private set; }

    public void Launch(Mesh mesh, Vector3 from, Ray aim, float range, float radius, float maxReach, int anchorCount,
                       float shotSpeed, float width, Color color, Probe probe)
    {
        hand = from;
        speed = shotSpeed;
        thickness = width * 0.5f;

        var anchors = new List<Vector3>();
        var angles = new List<float>();
        var surfaces = new List<Vector3>();
        Attached = FindHooks(from, aim, range, radius, maxReach, anchorCount, probe,
                             anchors, surfaces, angles, out Vector3 target);

        if (!Attached) // nothing to hold: a round web that flies and vanishes
        {
            anchors.Clear();
            angles.Clear();
            surfaces.Clear();
            Quaternion view = Quaternion.LookRotation(aim.direction);
            for (int i = 0; i < anchorCount; i++)
            {
                float angle = i * Mathf.PI * 2f / anchorCount;
                anchors.Add(target + view * new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius);
                surfaces.Add(-aim.direction);
                angles.Add(angle);
            }
        }

        normals = surfaces.ToArray();
        Weave(anchors, angles);

        hooks = anchors.ToArray();
        tips = new Vector3[hooks.Length];
        longest = 0.01f;
        foreach (Vector3 hook in hooks) longest = Mathf.Max(longest, Vector3.Distance(hand, hook));
        for (int i = 0; i < pos.Length; i++) pos[i] = prev[i] = hand;

        BuildMesh(mesh, color);
    }

    /// <summary>
    /// Works out where the anchors would hook for this aim, without shooting.
    /// Returns false if there is not enough to hold a web.
    /// </summary>
    public static bool FindHooks(Vector3 from, Ray aim, float range, float radius, float maxReach, int anchorCount,
                                 Probe probe, List<Vector3> points, List<Vector3> surfaces, List<float> angles,
                                 out Vector3 target)
    {
        points.Clear();
        surfaces.Clear();
        angles.Clear();

        Quaternion view = Quaternion.LookRotation(aim.direction);
        if (!FindTarget(aim, range, radius, view, probe, out target, out Vector3 normal)) return false;

        for (int i = 0; i < anchorCount; i++)
        {
            float angle = i * Mathf.PI * 2f / anchorCount;
            Vector3 side = view * new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            if (!FindAnchor(from, target, normal, side, radius, maxReach, range, probe,
                            out Vector3 point, out Vector3 surface)) continue;
            points.Add(point);
            surfaces.Add(surface);
            angles.Add(angle);
        }
        return points.Count >= 3;
    }

    /// <summary>Flies, then settles. Call every frame until Done.</summary>
    public void Simulate(Mesh mesh, float dt, Probe probe)
    {
        clock += Mathf.Min(dt, Step * 2f); // a slow frame slows the web down instead of exploding it
        while (clock >= Step && !Done)
        {
            clock -= Step;
            if (travelled < longest) Fly(probe);
            else Settle(probe);
        }
        Draw(mesh);
    }

    /// <summary>Settles the rest of the way at once (used when the ability is put away mid-shot).</summary>
    public void Finish(Mesh mesh, Probe probe)
    {
        while (!Done)
        {
            if (travelled < longest) Fly(probe);
            else Settle(probe);
        }
        Draw(mesh);
    }

    /// <summary>Every anchor flies its own way and stops when it arrives. The silk is towed between them.</summary>
    private void Fly(Probe probe)
    {
        travelled += speed * Step;

        Vector3 center = Vector3.zero;
        for (int i = 0; i < hooks.Length; i++)
        {
            float length = Mathf.Max(Vector3.Distance(hand, hooks[i]), 0.01f);
            tips[i] = Vector3.Lerp(hand, hooks[i], travelled / length);
            center += tips[i] / hooks.Length;
        }

        for (int i = 0; i < pos.Length; i++)
        {
            before[i] = pos[i];
            Vector3 rim = Vector3.Lerp(tips[slices[i]], tips[(slices[i] + 1) % tips.Length], across[i]);
            pos[i] = Vector3.Lerp(center, rim, outward[i]);
            prev[i] = pos[i];
        }
        CollidePoints(probe); // silk catches on whatever it is dragged into

        if (!Attached && travelled >= Mathf.Min(longest, MissDistance)) Done = true;
    }

    private void Settle(Probe probe)
    {
        steps++;

        float moved = 0f;

        for (int i = 0; i < pos.Length; i++)
        {
            before[i] = pos[i];
            if (pinned[i]) continue;

            Vector3 velocity = (pos[i] - prev[i]) * Damping;
            prev[i] = pos[i];
            pos[i] += velocity + Vector3.down * (Gravity * Step * Step);
        }

        for (int pass = 0; pass < Iterations; pass++)
        {
            for (int l = 0; l < links.Count; l++)
            {
                int a = links[l].x, b = links[l].y;
                Vector3 d = pos[b] - pos[a];
                float length = d.magnitude;
                if (length <= rest[l] || (pinned[a] && pinned[b])) continue; // slack silk doesn't push

                Vector3 pull = d * ((length - rest[l]) / length);
                if (pinned[a]) pos[b] -= pull;
                else if (pinned[b]) pos[a] += pull;
                else { pos[a] += pull * 0.5f; pos[b] -= pull * 0.5f; }
            }
        }

        Follow(0.25f);
        CollidePoints(probe);
        CollideThreads(probe);

        for (int i = 0; i < pos.Length; i++) moved = Mathf.Max(moved, (pos[i] - before[i]).sqrMagnitude);

        // Stop as soon as the silk is still.
        Done = steps >= MaxSteps || (steps > 20 && moved < 0.004f * 0.004f);
        if (Done)
            for (int pass = 0; pass < 4; pass++) CollideThreads(probe, true); // nothing is left poking through
    }

    // Ring points hang between their two spokes, bowing toward the center.
    private void Follow(float strength)
    {
        int n = hooks.Length;
        for (int i = 1; i < pos.Length; i++)
        {
            if (!follower[i]) continue;

            int row = (i - 1) / columns;
            int slice = slices[i];
            Vector3 a = pos[1 + row * columns + slice * PerSlice];
            Vector3 b = pos[1 + row * columns + (slice + 1) % n * PerSlice];
            float t = across[i];

            Vector3 chord = a + (b - a) * t;
            float sag = row == Rows - 1 ? FrameSag : RingSag;
            Vector3 goal = chord + (pos[0] - chord).normalized * ((b - a).magnitude * sag * 4f * t * (1f - t));

            pos[i] += (goal - pos[i]) * strength;
            prev[i] = pos[i];
        }
    }

    // A point can't pass through anything: it stops on the surface and stays there.
    private void CollidePoints(Probe probe)
    {
        for (int i = 0; i < pos.Length; i++)
        {
            if (pinned[i]) continue;
            Vector3 move = pos[i] - before[i];
            float length = move.magnitude;
            if (length < 0.0001f || !probe(before[i], move / length, length + Skin, out RaycastHit hit)) continue;

            float depth = Vector3.Dot(hit.point - pos[i], hit.normal) + Skin;
            if (depth <= 0f) continue;
            pos[i] += hit.normal * depth;
            prev[i] = pos[i]; // sticky
        }
    }

    // The thread between two points can't cut through anything either: it wraps around edges.
    private void CollideThreads(Probe probe, bool bothEnds = false)
    {
        foreach (Vector2Int thread in threads)
        {
            int a = thread.x, b = thread.y;
            Vector3 d = pos[b] - pos[a];
            float length = d.magnitude;
            if (length < 0.001f) continue;
            Vector3 direction = d / length;

            bool fromA = probe(pos[a], direction, length, out RaycastHit first);
            RaycastHit second = default;
            bool fromB = (fromA || bothEnds) && probe(pos[b], -direction, length, out second);

            if (fromA && fromB)
            {
                Vector3 n1 = first.normal, n2 = second.normal;
                float k = Vector3.Dot(n1, n2);
                if (k < -0.95f) { StepAround(a, b, n1, probe); continue; } // straight through: no shared edge

                Vector3 middle = (first.point + second.point) * 0.5f;
                Vector3 push;
                if (k > 0.95f) push = n1 * Skin; // grazing a curved surface
                else
                {
                    // The edge between the two faces the thread cuts through.
                    float r1 = Vector3.Dot(n1, first.point - middle);
                    float r2 = Vector3.Dot(n2, second.point - middle);
                    Vector3 edge = n1 * ((r1 - k * r2) / (1f - k * k)) + n2 * ((r2 - k * r1) / (1f - k * k));
                    push = edge + (n1 + n2).normalized * Skin;
                }

                float t = Mathf.Clamp01(Vector3.Dot(middle - pos[a], direction) / length);
                float wa = pinned[a] ? 0f : 1f - t, wb = pinned[b] ? 0f : t;
                float total = wa * (1f - t) + wb * t;
                if (total < 0.01f) continue;

                push = Vector3.ClampMagnitude(push, 0.6f);
                Move(a, push * (wa / total));
                Move(b, push * (wb / total));
            }
            else if (fromA) Lift(b, first); // the far end is inside something
            else if (fromB) Lift(a, second);
        }
    }

    // A thread running right through something (front to back of a pillar) slips off its nearest side.
    private void StepAround(int a, int b, Vector3 face, Probe probe)
    {
        Vector3 u = Vector3.Cross(face, Mathf.Abs(face.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 w = Vector3.Cross(face, u);
        Vector3 d = pos[b] - pos[a];
        float length = d.magnitude;

        for (float distance = 0.1f; distance <= 0.6f; distance += 0.1f)
            for (int side = 0; side < 4; side++)
            {
                Vector3 offset = (side < 2 ? u : w) * (side % 2 == 0 ? distance : -distance);
                if (probe(pos[a] + offset, d / length, length, out _) ||
                    probe(pos[b] + offset, -d / length, length, out _)) continue;

                if (!pinned[a]) Move(a, offset);
                if (!pinned[b]) Move(b, offset);
                return;
            }
    }

    private void Lift(int i, RaycastHit surface)
    {
        float depth = Vector3.Dot(surface.point - pos[i], surface.normal) + Skin;
        if (!pinned[i] && depth > 0f) Move(i, surface.normal * depth);
    }

    private void Move(int i, Vector3 offset)
    {
        offset = Vector3.ClampMagnitude(offset, 0.6f);
        pos[i] += offset;
        prev[i] = pos[i];
    }

    private static bool FindTarget(Ray aim, float range, float radius, Quaternion view, Probe probe,
                                   out Vector3 target, out Vector3 normal)
    {
        if (probe(aim.origin, aim.direction, range, out RaycastHit hit))
        {
            target = hit.point;
            normal = hit.normal;
            return true;
        }

        // Aiming through a gap: use the distance of whatever is around the crosshair.
        normal = -aim.direction;
        var depths = new List<float>();
        for (int i = 0; i < 16; i++)
        {
            float angle = i * Mathf.PI / 8f;
            Vector3 side = view * new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius;
            for (float scale = 0.4f; scale <= 1f; scale += 0.3f)
                if (probe(aim.origin + side * scale, aim.direction, range, out hit)) depths.Add(hit.distance);
        }
        depths.Sort();
        target = aim.GetPoint(depths.Count > 0 ? depths[depths.Count / 2] + 0.3f : range);
        return depths.Count > 0;
    }

    private static bool FindAnchor(Vector3 hand, Vector3 target, Vector3 normal, Vector3 side, float radius,
                                   float maxReach, float range, Probe probe, out Vector3 point, out Vector3 surface)
    {
        float reach = Mathf.Min(maxReach, radius * 1.8f);
        bool Holds(RaycastHit h) => Vector3.Distance(h.point, target) <= reach;

        // 1. The anchor's own shot: from the hand toward the tip of its spoke.
        Vector3 shot = (target + side * radius - hand).normalized;
        bool found = probe(hand, shot, range, out RaycastHit hit) && Holds(hit);

        // 2. It flew past: catch something standing out to that side (the inner face of a pillar).
        Vector3 from = target + normal * 0.3f;
        Vector3 along = Vector3.ProjectOnPlane(side, normal).normalized;
        if (!found) found = probe(from, along, radius * 1.3f, out hit) && Holds(hit);

        // 3. The surface under the tip of the spoke.
        if (!found) found = probe(from + along * radius + normal * 1.5f, -normal, 3.5f, out hit) && Holds(hit);

        point = found ? hit.point + hit.normal * Skin : Vector3.zero;
        surface = found ? hit.normal : Vector3.zero;
        return found;
    }

    private void Weave(List<Vector3> anchors, List<float> angles)
    {
        int n = anchors.Count;
        Vector3 center = Vector3.zero;
        foreach (Vector3 a in anchors) center += a / n;

        columns = n * PerSlice;
        int count = 1 + Rows * columns;
        int Node(int row, int column) => row == 0 ? 0 : 1 + (row - 1) * columns + column % columns;

        pos = new Vector3[count]; prev = new Vector3[count]; before = new Vector3[count];
        end = new Vector3[count]; pinned = new bool[count]; follower = new bool[count];
        end[0] = center;
        slices = new int[count]; across = new float[count]; outward = new float[count];

        for (int m = 0; m < columns; m++)
        {
            int slice = m / PerSlice;
            Vector3 rim = Vector3.Lerp(anchors[slice], anchors[(slice + 1) % n], (m % PerSlice) / (float)PerSlice);
            for (int k = 1; k <= Rows; k++)
            {
                int node = Node(k, m);
                end[node] = Vector3.Lerp(center, rim, k / (float)Rows);
                slices[node] = slice;
                across[node] = (m % PerSlice) / (float)PerSlice;
                outward[node] = k / (float)Rows;
            }
            if (m % PerSlice == 0) pinned[Node(Rows, m)] = true;
        }

        void Link(int a, int b, float tightness)
        {
            links.Add(new Vector2Int(a, b));
            rest.Add(Vector3.Distance(end[a], end[b]) * tightness);
            threads.Add(new Vector2Int(a, b));
        }

        for (int m = 0; m < columns; m++)
        {
            int slice = m / PerSlice;
            float gap = Mathf.Repeat(angles[(slice + 1) % n] - angles[slice], Mathf.PI * 2f);
            bool open = Attached && gap > Mathf.PI * 0.95f; // too much missing to spin across

            for (int k = 1; k <= Rows; k++)
            {
                if (m % PerSlice == 0) Link(Node(k - 1, m), Node(k, m), SpokeTightness); // spoke
                if (!open)
                {
                    Link(Node(k, m), Node(k, m + 1), 1f); // ring
                    if (m % PerSlice != 0) follower[Node(k, m)] = true;
                }
            }
        }
    }

    private void BuildMesh(Mesh mesh, Color color)
    {
        int segments = threads.Count + hooks.Length * MarkLines;
        vertices = new Vector3[segments * Sides * 2];
        var colors = new Color[vertices.Length];
        var triangles = new int[segments * Sides * 6];
        for (int i = 0; i < vertices.Length; i++) { vertices[i] = hand; colors[i] = color; }

        int t = 0;
        for (int thread = 0; thread < segments; thread++)
        {
            int first = thread * Sides * 2;
            for (int s = 0; s < Sides; s++)
            {
                int a = first + s * 2, b = first + (s + 1) % Sides * 2;
                triangles[t++] = a; triangles[t++] = a + 1; triangles[t++] = b + 1;
                triangles[t++] = a; triangles[t++] = b + 1; triangles[t++] = b;
            }
        }

        mesh.Clear();
        mesh.vertices = vertices;
        mesh.colors = colors;
        mesh.triangles = triangles;
    }

    private void Draw(Mesh mesh)
    {
        int v = 0;

        // Points with no thread (the inside of a missing slice) are never drawn.
        foreach (Vector2Int thread in threads) Segment(ref v, pos[thread.x], pos[thread.y]);

        for (int i = 0; i < hooks.Length; i++)
        {
            // A small star on the surface, once this anchor has arrived.
            bool landed = Attached && travelled >= Vector3.Distance(hand, hooks[i]);
            Vector3 n = normals[i];
            Vector3 u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 w = Vector3.Cross(n, u);

            for (int m = 0; m < MarkLines; m++)
            {
                float angle = (m + i * 0.37f) * Mathf.PI / MarkLines;
                Vector3 half = landed ? (u * Mathf.Cos(angle) + w * Mathf.Sin(angle)) * (MarkSize * 0.5f) : Vector3.zero;
                Vector3 at = landed ? hooks[i] : tips[i];
                Segment(ref v, at - half, at + half);
            }
        }

        mesh.vertices = vertices;
        mesh.RecalculateBounds();
    }

    private void Segment(ref int v, Vector3 a, Vector3 b)
    {
        Vector3 direction = (b - a).normalized;
        Vector3 u = Vector3.Cross(direction, Mathf.Abs(direction.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 w = Vector3.Cross(direction, u);

        for (int s = 0; s < Sides; s++)
        {
            float angle = s * Mathf.PI * 2f / Sides;
            Vector3 offset = (u * Mathf.Cos(angle) + w * Mathf.Sin(angle)) * thickness;
            vertices[v++] = a + offset;
            vertices[v++] = b + offset;
        }
    }
}
