using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Builds the surface of a web between any number of anchor points (3 or more, anywhere in 3D).
/// The SpiderWeb shader draws the threads on it.
/// </summary>
public static class SpiderWebMesh
{
    /// <summary>Fills the mesh. Returns false if the points are too few or all in one line.</summary>
    public static bool Build(Mesh mesh, IReadOnlyList<Vector3> anchors, int minSpokes, out float averageRadius)
    {
        averageRadius = 0f;
        mesh.Clear();
        int count = anchors.Count;
        if (count < 3) return false;

        Vector3 center = Vector3.zero;
        foreach (Vector3 p in anchors) center += p;
        center /= count;

        // Find the plane the points roughly lie in, so they can be ordered around the center.
        Vector3 first = Vector3.zero;
        foreach (Vector3 p in anchors)
            if ((p - center).sqrMagnitude > first.sqrMagnitude) first = p - center;

        Vector3 normal = Vector3.zero;
        foreach (Vector3 p in anchors)
        {
            Vector3 cross = Vector3.Cross(first.normalized, p - center);
            if (cross.sqrMagnitude > normal.sqrMagnitude) normal = cross;
        }
        if (normal.magnitude < 0.05f) return false;

        Vector3 axisX = first.normalized;
        Vector3 axisY = Vector3.Cross(normal.normalized, axisX);

        var ordered = new List<Vector3>(anchors);
        ordered.Sort((a, b) => Angle(a - center, axisX, axisY).CompareTo(Angle(b - center, axisX, axisY)));

        // With few anchors, add extra spokes along the outer edges so it still looks like a web.
        int perEdge = Mathf.Max(1, Mathf.CeilToInt(minSpokes / (float)count));
        var rim = new List<Vector3>(count * perEdge);
        for (int i = 0; i < count; i++)
            for (int s = 0; s < perEdge; s++)
                rim.Add(Vector3.Lerp(ordered[i], ordered[(i + 1) % count], s / (float)perEdge));

        var vertices = new List<Vector3>();
        var weights = new List<Vector2>();
        var spokes = new List<Vector2>();
        var frame = new List<Vector2>();
        var triangles = new List<int>();

        for (int i = 0; i < rim.Count; i++)
        {
            Vector3 a = rim[i];
            Vector3 b = rim[(i + 1) % rim.Count];
            float doubleArea = Vector3.Cross(a - center, b - center).magnitude;

            var heights = new Vector2(
                doubleArea / Mathf.Max((b - center).magnitude, 0.001f),  // from A to the spoke through B
                doubleArea / Mathf.Max((a - center).magnitude, 0.001f)); // from B to the spoke through A
            var edge = new Vector2(doubleArea / Mathf.Max((b - a).magnitude, 0.001f), i);

            int start = vertices.Count;
            vertices.Add(center); weights.Add(Vector2.zero);
            vertices.Add(a);      weights.Add(Vector2.right);
            vertices.Add(b);      weights.Add(Vector2.up);

            for (int v = 0; v < 3; v++)
            {
                spokes.Add(heights);
                frame.Add(edge);
                triangles.Add(start + v);
            }

            averageRadius += (a - center).magnitude / rim.Count;
        }

        mesh.SetVertices(vertices);
        mesh.SetUVs(0, weights);
        mesh.SetUVs(1, spokes);
        mesh.SetUVs(2, frame);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return true;
    }

    private static float Angle(Vector3 v, Vector3 x, Vector3 y)
    {
        return Mathf.Atan2(Vector3.Dot(v, y), Vector3.Dot(v, x));
    }
}