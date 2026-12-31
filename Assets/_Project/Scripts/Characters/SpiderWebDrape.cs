using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A web that drapes over geometry and stays tight across empty space.
///
/// The web is a fine grid. Each grid point flies along its own line from the hand, so it can't end up behind
/// whatever that line hits. Within that limit every point is pulled flat against its neighbours, like a
/// stretched sheet: it rests on whatever sticks out and spans straight across gaps and corners.
/// </summary>
public class SpiderWebDrape
{
    /// <summary>Casts from the hand. Returns the distance to the first surface, or a negative number if none.</summary>
    public delegate float Probe(Vector3 origin, Vector3 direction);

    private const float Lift = 0.03f;     // keeps threads just in front of surfaces (m)
    private const float Relaxation = 1.6f;

    private Vector3 origin;
    private Vector3[] rays;   // position of a grid point = origin + ray * depth
    private float[] depths;
    private int[] vertexNode; // which grid point each mesh vertex follows
    private Vector3[] vertices;

    public float Longest { get; private set; }     // the farthest any point has to fly (m)
    public float AverageRadius { get; private set; }

    /// <param name="corners">
    /// The outer anchors, in order around the aim direction, as sideways offsets per meter of depth.
    /// Anchors that hit nothing are left out by this method.
    /// </param>
    public bool Build(Mesh mesh, Vector3 from, Quaternion aim, IReadOnlyList<Vector2> corners,
                      int columnsPerSide, int rows, int iterations, Probe probe)
    {
        origin = from;

        var anchors = new List<Vector2>();
        foreach (Vector2 c in corners)
            if (probe(origin, (aim * new Vector3(c.x, c.y, 1f)).normalized) >= 0f) anchors.Add(c);

        int sides = anchors.Count;
        if (sides < 3) return false;

        int columns = sides * columnsPerSide;
        int count = 1 + rows * columns; // center first, then ring by ring
        int Node(int row, int column) => row == 0 ? 0 : 1 + (row - 1) * columns + (column + columns) % columns;

        var flat = new Vector2[count];
        for (int m = 0; m < columns; m++)
        {
            int side = m / columnsPerSide;
            Vector2 edge = Vector2.Lerp(anchors[side], anchors[(side + 1) % sides], (m % columnsPerSide) / (float)columnsPerSide);
            for (int k = 1; k <= rows; k++) flat[Node(k, m)] = edge * (k / (float)rows);
        }

        // "Nearness" is 1 / depth. On a flat surface it changes evenly across the web, so flat stays flat.
        rays = new Vector3[count];
        var limit = new float[count];
        for (int i = 0; i < count; i++)
        {
            rays[i] = aim * new Vector3(flat[i].x, flat[i].y, 1f);
            float distance = probe(origin, rays[i].normalized);
            limit[i] = distance < 0f ? 0f : rays[i].magnitude / Mathf.Max(distance, 0.3f);
        }

        // Who pulls on whom
        var neighbours = new int[count][];
        var weights = new float[count][];
        for (int k = 0; k <= rows; k++)
        {
            for (int m = 0; m < (k == 0 ? 1 : columns); m++)
            {
                int node = Node(k, m);
                if (k == 0)
                {
                    neighbours[node] = new int[columns];
                    for (int c = 0; c < columns; c++) neighbours[node][c] = Node(1, c);
                }
                else if (k < rows)
                {
                    neighbours[node] = new[] { Node(k + 1, m), Node(k, m + 1), Node(k - 1, m), Node(k, m - 1) };
                }
                else if (m % columnsPerSide != 0) // outer thread between two anchors
                {
                    neighbours[node] = new[] { Node(k, m - 1), Node(k, m + 1) };
                }
                else
                {
                    continue; // an anchor: stays where it hit
                }
                weights[node] = Balance(flat, node, neighbours[node]);
            }
        }

        // Pull tight, never letting a point pass through what is behind it.
        float start = 0f;
        for (int s = 0; s < sides; s++) start += limit[Node(rows, s * columnsPerSide)] / sides;

        var nearness = new float[count];
        for (int i = 0; i < count; i++)
            nearness[i] = neighbours[i] == null ? limit[i] : Mathf.Max(limit[i], start);

        for (int pass = 0; pass < iterations; pass++)
        {
            for (int i = 0; i < count; i++)
            {
                if (neighbours[i] == null) continue;

                float pulled = 0f;
                for (int n = 0; n < neighbours[i].Length; n++)
                    pulled += weights[i][n] * nearness[neighbours[i][n]];

                nearness[i] = Mathf.Max(limit[i], nearness[i] + (pulled - nearness[i]) * Relaxation);
            }
        }

        depths = new float[count];
        Longest = 0f;
        for (int i = 0; i < count; i++)
        {
            float depth = 1f / Mathf.Max(nearness[i], 0.001f);
            depths[i] = Mathf.Max(0.05f, depth - Lift / rays[i].magnitude);
            Longest = Mathf.Max(Longest, depths[i] * rays[i].magnitude);
        }

        BuildMesh(mesh, sides, columnsPerSide, rows, Node);
        return true;
    }

    /// <summary>Shows the web as it is after the points have flown this far.</summary>
    public void Fly(Mesh mesh, float travelled)
    {
        for (int v = 0; v < vertices.Length; v++)
        {
            int node = vertexNode[v];
            float depth = Mathf.Min(depths[node], travelled / rays[node].magnitude);
            vertices[v] = origin + rays[node] * depth;
        }
        mesh.vertices = vertices;
        mesh.RecalculateBounds();
    }

    /// <summary>Weights that pull a point toward its neighbours without dragging it sideways.</summary>
    private static float[] Balance(Vector2[] flat, int node, int[] around)
    {
        Vector2 mean = Vector2.zero;
        foreach (int n in around) mean += (flat[n] - flat[node]) / around.Length;

        float xx = 0f, xy = 0f, yy = 0f;
        foreach (int n in around)
        {
            Vector2 d = flat[n] - flat[node] - mean;
            xx += d.x * d.x;
            xy += d.x * d.y;
            yy += d.y * d.y;
        }

        var result = new float[around.Length];
        float det = xx * yy - xy * xy;

        // Points in a straight line (the outer thread) only need a plain average.
        bool flatLine = det <= 1e-6f * (xx + yy) * (xx + yy);
        Vector2 solve = flatLine ? Vector2.zero
            : new Vector2(yy * mean.x - xy * mean.y, xx * mean.y - xy * mean.x) / det;

        float total = 0f;
        for (int i = 0; i < around.Length; i++)
        {
            result[i] = Mathf.Max(0f, 1f / around.Length - Vector2.Dot(solve, flat[around[i]] - flat[node] - mean));
            total += result[i];
        }
        for (int i = 0; i < around.Length; i++) result[i] /= total;
        return result;
    }

    private void BuildMesh(Mesh mesh, int sides, int columnsPerSide, int rows, Func<int, int, int> Node)
    {
        var nodes = new List<int>();
        var shaderWeights = new List<Vector2>();
        var spokes = new List<Vector2>();
        var frame = new List<Vector2>();
        var triangles = new List<int>();
        AverageRadius = 0f;

        Vector3 At(int node) => rays[node] * depths[node];

        for (int s = 0; s < sides; s++)
        {
            // Real size of this slice, so the threads keep the same thickness on it.
            float rim = 0f, radiusA = 0f, radiusB = 0f;
            for (int c = 0; c < columnsPerSide; c++)
                rim += Vector3.Distance(At(Node(rows, s * columnsPerSide + c)), At(Node(rows, s * columnsPerSide + c + 1)));
            for (int k = 0; k < rows; k++)
            {
                radiusA += Vector3.Distance(At(Node(k, s * columnsPerSide)), At(Node(k + 1, s * columnsPerSide)));
                radiusB += Vector3.Distance(At(Node(k, (s + 1) * columnsPerSide)), At(Node(k + 1, (s + 1) * columnsPerSide)));
            }
            float radius = (radiusA + radiusB) * 0.5f;
            AverageRadius += radius / sides;

            int first = nodes.Count;
            for (int k = 0; k <= rows; k++)
            {
                float t = k / (float)rows;
                for (int c = 0; c <= columnsPerSide; c++)
                {
                    float across = c / (float)columnsPerSide;
                    nodes.Add(Node(k, s * columnsPerSide + c));
                    shaderWeights.Add(new Vector2(t * (1f - across), t * across));
                    spokes.Add(new Vector2(rim, rim));
                    frame.Add(new Vector2(radius, s));
                }
            }

            int width = columnsPerSide + 1;
            for (int k = 0; k < rows; k++)
            {
                for (int c = 0; c < columnsPerSide; c++)
                {
                    int a = first + k * width + c;
                    int b = a + width;
                    triangles.AddRange(new[] { a, b, b + 1, a, b + 1, a + 1 });
                }
            }
        }

        vertexNode = nodes.ToArray();
        vertices = new Vector3[vertexNode.Length];
        for (int v = 0; v < vertices.Length; v++) vertices[v] = origin;

        mesh.Clear();
        mesh.vertices = vertices;
        mesh.SetUVs(0, shaderWeights);
        mesh.SetUVs(1, spokes);
        mesh.SetUVs(2, frame);
        mesh.SetTriangles(triangles, 0);
    }
}