using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// A web made of real threads.
/// 1. Anchors are shot from the hand and stick to whatever they hit, at whatever depth.
/// 2. The web is strung between those real points, so it spans gaps and is never flattened.
/// 3. Wherever something pokes into it, the threads lie on that surface and stretch tight from there.
/// </summary>
public class SpiderWebDrape
{
    /// <summary>Casts a ray and reports the first surface.</summary>
    public delegate bool Probe(Vector3 origin, Vector3 direction, float distance, out RaycastHit hit);

    private const float Lift = 0.03f;       // keeps threads just in front of surfaces (m)
    private const float MaxGap = 170f;      // no web across a missing section wider than this (degrees)
    private const int ColumnsPerSlice = 5;  // points along each piece of ring
    private const int StepsPerRing = 3;     // points along a spoke between two rings
    private const int Sides = 3;            // a thread is a thin three sided tube

    // How far an anchor may search outward or inward for something to hold (times the wanted radius).
    private static readonly float[] Search = { 1f, 1.2f, 0.8f, 1.4f, 0.6f, 1.6f, 0.4f };

    private Vector3 hand, forward;
    private float growDistance, thickness;
    private Vector3[] nodes;              // final position of every point of the web
    private readonly List<Vector2Int> threads = new List<Vector2Int>(); // pairs of points joined by silk
    private Vector3[] vertices;

    public float Longest { get; private set; }   // how far the web has to fly (m)
    public bool Attached { get; private set; }   // false: it flies and vanishes

    public void Build(Mesh mesh, Vector3 from, Ray aim, float reach, float radius, int anchorCount, float irregularity,
                      float cling, float ringSpacing, float threadWidth, Color color, float grow, Probe probe)
    {
        hand = from;
        thickness = threadWidth * 0.5f;

        Vector3 target = probe(aim.origin, aim.direction, reach, out RaycastHit aimed) ? aimed.point : aim.GetPoint(reach);
        Quaternion view = Quaternion.LookRotation(aim.direction);

        // ---- 1. Shoot the anchors
        var angles = new float[anchorCount];
        var wanted = new float[anchorCount];
        var found = new List<(int index, Vector3 point, float depth)>();

        for (int i = 0; i < anchorCount; i++)
        {
            angles[i] = (i + Random.Range(-irregularity, irregularity)) * Mathf.PI * 2f / anchorCount;
            wanted[i] = radius * (1f + Random.Range(-irregularity, irregularity));
            Vector3 side = view * new Vector3(Mathf.Cos(angles[i]), Mathf.Sin(angles[i]), 0f);

            foreach (float scale in Search)
            {
                Vector3 direction = (target + side * (wanted[i] * scale) - hand).normalized;
                if (!probe(hand, direction, reach, out RaycastHit hit)) continue;

                found.Add((i, hit.point + hit.normal * Lift, Vector3.Dot(hit.point - hand, aim.direction)));
                break;
            }
        }

        // Keep the group of anchors that landed at a similar distance; strays would stretch the web.
        float window = Mathf.Max(2f, radius * 1.5f);
        float bestStart = 0f;
        int bestCount = 0;
        foreach (var first in found)
        {
            int inside = 0;
            foreach (var other in found)
                if (other.depth >= first.depth && other.depth <= first.depth + window) inside++;

            if (inside > bestCount || (inside == bestCount && first.depth < bestStart))
            {
                bestCount = inside;
                bestStart = first.depth;
            }
        }
        found.RemoveAll(a => a.depth < bestStart || a.depth > bestStart + window);

        var anchors = new List<Vector3>();
        var order = new List<float>();
        float depth = 0f;
        foreach (var a in found)
        {
            anchors.Add(a.point);
            order.Add(angles[a.index]);
            depth += a.depth / found.Count;
        }

        Attached = anchors.Count >= 3 && Slices(order) >= 2;

        Vector3 center;
        if (Attached)
        {
            // Under the crosshair, at the depth of the anchors (in mid air when crossing a gap).
            float along = (depth - Vector3.Dot(aim.origin - hand, aim.direction));
            center = aim.GetPoint(along);
        }
        else // nothing to hold: a plain round web that flies on
        {
            center = target;
            anchors.Clear();
            order.Clear();
            for (int i = 0; i < anchorCount; i++)
            {
                anchors.Add(target + view * new Vector3(Mathf.Cos(angles[i]), Mathf.Sin(angles[i]), 0f) * wanted[i]);
                order.Add(angles[i]);
            }
        }

        // ---- 2. String the web between them
        float size = 0f;
        foreach (Vector3 a in anchors) size += Vector3.Distance(a, center) / anchors.Count;
        int rings = Mathf.Clamp(Mathf.RoundToInt(size / Mathf.Max(0.05f, ringSpacing)), 4, 14);
        int rows = rings * StepsPerRing;
        int count = anchors.Count;
        int columns = count * ColumnsPerSlice;

        var point = new List<Vector3> { center };
        var pinned = new List<bool> { false };
        var links = new List<HashSet<int>> { new HashSet<int>() };
        var ids = new Dictionary<(int column, int row), int>();
        threads.Clear();
        var drawn = new HashSet<(int, int)>();

        int Node(int slice, int c, int row)
        {
            if (row == 0) return 0;
            int column = (slice * ColumnsPerSlice + c) % columns;
            if (ids.TryGetValue((column, row), out int id)) return id;

            Vector3 rim = Vector3.Lerp(anchors[slice], anchors[(slice + 1) % count], c / (float)ColumnsPerSlice);
            id = point.Count;
            ids[(column, row)] = id;
            point.Add(Vector3.Lerp(center, rim, row / (float)rows));
            pinned.Add(row == rows && column % ColumnsPerSlice == 0); // an anchor
            links.Add(new HashSet<int>());
            return id;
        }

        void Join(int a, int b, bool visible)
        {
            links[a].Add(b);
            links[b].Add(a);
            if (visible && drawn.Add((Mathf.Min(a, b), Mathf.Max(a, b)))) threads.Add(new Vector2Int(a, b));
        }

        for (int s = 0; s < count; s++)
        {
            if (Attached && !Spans(order, s)) continue;

            for (int c = 0; c <= ColumnsPerSlice; c++)
                for (int k = 1; k <= rows; k++)
                    Join(Node(s, c, k - 1), Node(s, c, k), c == 0 || c == ColumnsPerSlice); // spokes

            for (int c = 0; c < ColumnsPerSlice; c++)
                for (int k = 1; k <= rows; k++)
                    Join(Node(s, c, k), Node(s, c + 1, k), k % StepsPerRing == 0); // rings
        }

        // ---- 3. Wrap around whatever is in the way
        var rays = new Vector3[point.Count];
        var limit = new float[point.Count];
        for (int i = 0; i < point.Count; i++)
        {
            Vector3 offset = point[i] - hand;
            float straight = offset.magnitude;
            rays[i] = offset / straight;
            limit[i] = float.MaxValue;

            if (!Attached || pinned[i] || !probe(hand, rays[i], straight + cling, out RaycastHit hit)) continue;

            // Something is in front of this thread, or just behind it: lie on that surface.
            limit[i] = Mathf.Max(0.05f, hit.distance - Lift);
            point[i] = hand + rays[i] * limit[i];
            pinned[i] = true;
        }

        // Everything not touching something pulls tight between the points that are.
        for (int pass = 0; Attached && pass < 250; pass++)
        {
            for (int i = 0; i < point.Count; i++)
            {
                if (pinned[i] || links[i].Count == 0) continue;

                Vector3 average = Vector3.zero;
                foreach (int n in links[i]) average += point[n];
                average /= links[i].Count;

                point[i] = Vector3.LerpUnclamped(point[i], average, 1.5f);
            }
        }

        nodes = point.ToArray();
        forward = (center - hand).normalized;
        Longest = Vector3.Distance(hand, center);
        growDistance = Mathf.Max(0.1f, Mathf.Min(grow, Longest * 0.8f));

        BuildMesh(mesh, color);
    }

    /// <summary>Shows the web as it is after flying this far.</summary>
    public void Show(Mesh mesh, float travelled)
    {
        float open = Mathf.Min(travelled / growDistance, 1f);
        float along = Mathf.Clamp01(travelled / Longest);

        Vector3 Now(int i)
        {
            Vector3 offset = nodes[i] - hand;
            Vector3 ahead = forward * Vector3.Dot(offset, forward);
            return hand + ahead * along + (offset - ahead) * open;
        }

        int v = 0;
        foreach (Vector2Int thread in threads)
        {
            Vector3 a = Now(thread.x), b = Now(thread.y);
            Vector3 direction = (b - a).normalized;
            Vector3 u = Vector3.Cross(direction, Mathf.Abs(direction.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 w = Vector3.Cross(direction, u);

            for (int s = 0; s < Sides; s++)
            {
                float angle = s * Mathf.PI * 2f / Sides;
                Vector3 out_ = (u * Mathf.Cos(angle) + w * Mathf.Sin(angle)) * thickness;
                vertices[v++] = a + out_;
                vertices[v++] = b + out_;
            }
        }
        mesh.vertices = vertices;
        mesh.RecalculateBounds();
    }

    private static float Gap(List<float> order, int i)
    {
        return Mathf.Repeat(order[(i + 1) % order.Count] - order[i], Mathf.PI * 2f) * Mathf.Rad2Deg;
    }

    private static bool Spans(List<float> order, int i) => Gap(order, i) < MaxGap;

    private static int Slices(List<float> order)
    {
        int total = 0;
        for (int i = 0; i < order.Count; i++)
            if (Spans(order, i)) total++;
        return total;
    }

    private void BuildMesh(Mesh mesh, Color color)
    {
        vertices = new Vector3[threads.Count * Sides * 2];
        for (int i = 0; i < vertices.Length; i++) vertices[i] = hand;

        var colors = new Color[vertices.Length];
        for (int i = 0; i < colors.Length; i++) colors[i] = color;

        var triangles = new int[threads.Count * Sides * 6];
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
        mesh.indexFormat = IndexFormat.UInt32;
        mesh.vertices = vertices;
        mesh.colors = colors;
        mesh.triangles = triangles;
    }
}