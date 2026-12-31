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

    private const int PerSlice = 6, Rows = 16, Iterations = 12, Steps = 240, Sides = 3;
    private const float Step = 1f / 120f, Gravity = 4f, Damping = 0.9f, Skin = 0.03f, Tightness = 0.98f;

    private Vector3 hand;
    private Vector3[] pos, prev, before, end;
    private Vector3[] hooks, tips;          // where each anchor ends up, and where it is now
    private int[] slices;                   // each point sits between two anchors...
    private float[] across, outward;        // ...this far round from the first, and this far out from the center
    private bool[] pinned;
    private readonly List<Vector2Int> links = new List<Vector2Int>();
    private readonly List<float> rest = new List<float>();
    private readonly List<Vector2Int> threads = new List<Vector2Int>(); // the links you can see
    private Vector3[] vertices;
    private float thickness, speed, travelled, longest, clock;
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
        Quaternion view = Quaternion.LookRotation(aim.direction);
        bool hasTarget = FindTarget(aim, range, radius, view, probe, out Vector3 target, out Vector3 normal);

        for (int i = 0; hasTarget && i < anchorCount; i++)
        {
            float angle = i * Mathf.PI * 2f / anchorCount;
            Vector3 side = view * new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            if (!FindAnchor(hand, target, normal, side, radius, maxReach, range, probe, out Vector3 point)) continue;
            anchors.Add(point);
            angles.Add(angle);
        }

        Attached = anchors.Count >= 3;
        if (!Attached) // nothing to hold: a round web that flies and vanishes
        {
            anchors.Clear();
            angles.Clear();
            for (int i = 0; i < anchorCount; i++)
            {
                float angle = i * Mathf.PI * 2f / anchorCount;
                anchors.Add(target + view * new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius);
                angles.Add(angle);
            }
        }

        Weave(anchors, angles);

        hooks = anchors.ToArray();
        tips = new Vector3[hooks.Length];
        longest = 0.01f;
        foreach (Vector3 hook in hooks) longest = Mathf.Max(longest, Vector3.Distance(hand, hook));
        for (int i = 0; i < pos.Length; i++) pos[i] = prev[i] = hand;

        BuildMesh(mesh, color);
    }

    /// <summary>Flies, then settles. Call every frame until Done.</summary>
    public void Simulate(Mesh mesh, float dt, Probe probe)
    {
        clock += Mathf.Min(dt, Step * 4f); // a slow frame slows the web down instead of exploding it
        while (clock >= Step && !Done)
        {
            clock -= Step;
            if (travelled < longest) Fly(probe);
            else Settle(probe);
        }
        Draw(mesh, i => pos[i]);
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
        Collide(probe); // silk catches on whatever it is dragged into

        if (travelled >= longest && !Attached) Done = true;
    }

    private void Settle(Probe probe)
    {
        steps++;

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

        Collide(probe);
        Done = steps >= Steps;
    }

    // Silk can't pass through anything: it stops on the surface and slides along it.
    private void Collide(Probe probe)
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
                                   float maxReach, float range, Probe probe, out Vector3 point)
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
        return found;
    }

    private void Weave(List<Vector3> anchors, List<float> angles)
    {
        int n = anchors.Count;
        Vector3 center = Vector3.zero;
        foreach (Vector3 a in anchors) center += a / n;

        int columns = n * PerSlice;
        int count = 1 + Rows * columns;
        int Node(int row, int column) => row == 0 ? 0 : 1 + (row - 1) * columns + column % columns;

        pos = new Vector3[count]; prev = new Vector3[count]; before = new Vector3[count];
        end = new Vector3[count]; pinned = new bool[count];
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

        void Link(int a, int b, bool visible)
        {
            links.Add(new Vector2Int(a, b));
            rest.Add(Vector3.Distance(end[a], end[b]) * Tightness);
            if (visible) threads.Add(new Vector2Int(a, b));
        }

        for (int m = 0; m < columns; m++)
        {
            int slice = m / PerSlice;
            float gap = Mathf.Repeat(angles[(slice + 1) % n] - angles[slice], Mathf.PI * 2f);
            bool open = Attached && gap > Mathf.PI * 0.95f; // too much missing to spin across

            for (int k = 1; k <= Rows; k++)
            {
                if (!open || m % PerSlice == 0) Link(Node(k - 1, m), Node(k, m), m % PerSlice == 0);
                if (!open) Link(Node(k, m), Node(k, m + 1), k % 2 == 0);
            }
        }
    }

    private void BuildMesh(Mesh mesh, Color color)
    {
        vertices = new Vector3[threads.Count * Sides * 2];
        var colors = new Color[vertices.Length];
        var triangles = new int[threads.Count * Sides * 6];
        for (int i = 0; i < vertices.Length; i++) { vertices[i] = hand; colors[i] = color; }

        int t = 0;
        for (int thread = 0; thread < threads.Count; thread++)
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

    private void Draw(Mesh mesh, System.Func<int, Vector3> at)
    {
        int v = 0;
        foreach (Vector2Int thread in threads)
        {
            Vector3 a = at(thread.x), b = at(thread.y);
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
        mesh.vertices = vertices;
        mesh.RecalculateBounds();
    }
}