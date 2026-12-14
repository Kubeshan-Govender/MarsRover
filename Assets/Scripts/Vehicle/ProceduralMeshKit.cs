using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds combined meshes out of simple shapes (boxes, cylinders, prisms), one submesh per
/// material slot, so a detailed part costs one renderer instead of dozens. Also generates
/// faceted rock meshes. Usable at runtime and from editor tools.
/// </summary>
public sealed class ProceduralMeshKit
{
    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<Vector3> normals = new List<Vector3>();
    private readonly List<Vector2> uvs = new List<Vector2>();
    private readonly List<List<int>> submeshes = new List<List<int>>();

    public ProceduralMeshKit(int materialSlots)
    {
        for (int i = 0; i < materialSlots; i++) submeshes.Add(new List<int>());
    }

    public bool IsEmpty => vertices.Count == 0;

    /// <summary>Unit cube (-0.5..0.5) transformed by <paramref name="matrix"/>.</summary>
    public void Box(int slot, Matrix4x4 matrix)
    {
        for (int face = 0; face < 6; face++)
        {
            Vector3 n = FaceNormals[face];
            Vector3 u = FaceU[face];
            Vector3 v = Vector3.Cross(n, u);
            Vector3 c0 = (n - u - v) * 0.5f, c1 = (n + u - v) * 0.5f, c2 = (n + u + v) * 0.5f, c3 = (n - u + v) * 0.5f;
            Quad(slot, matrix, c0, c1, c2, c3, n);
        }
    }

    /// <summary>Box spanning <paramref name="from"/> to <paramref name="to"/> with a square cross-section.</summary>
    public void Beam(int slot, Matrix4x4 parent, Vector3 from, Vector3 to, float width, float height = -1f)
    {
        Vector3 span = to - from;
        if (span.sqrMagnitude < 1e-8f) return;
        Vector3 up = Mathf.Abs(Vector3.Dot(span.normalized, Vector3.up)) > 0.98f ? Vector3.forward : Vector3.up;
        Box(slot, parent * Matrix4x4.TRS((from + to) * 0.5f, Quaternion.LookRotation(span, up),
            new Vector3(width, height < 0f ? width : height, span.magnitude)));
    }

    /// <summary>Prism with <paramref name="sides"/> sides along local Y (-0.5..0.5, radius 0.5), capped.</summary>
    public void Cylinder(int slot, Matrix4x4 matrix, int sides = 16, bool caps = true, bool smooth = true)
    {
        Matrix4x4 normalMatrix = matrix.inverse.transpose;
        for (int i = 0; i < sides; i++)
        {
            float a0 = (i + (smooth ? 0f : 0.5f)) / sides * Mathf.PI * 2f;
            float a1 = (i + 1 + (smooth ? 0f : 0.5f)) / sides * Mathf.PI * 2f;
            Vector3 p0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * 0.5f;
            Vector3 p1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * 0.5f;
            Vector3 n0 = smooth ? p0.normalized : ((p0 + p1) * 0.5f).normalized;
            Vector3 n1 = smooth ? p1.normalized : n0;
            int b = vertices.Count;
            AddVertex(matrix, normalMatrix, p0 + Vector3.down * 0.5f, n0, new Vector2(i / (float)sides, 0f));
            AddVertex(matrix, normalMatrix, p1 + Vector3.down * 0.5f, n1, new Vector2((i + 1) / (float)sides, 0f));
            AddVertex(matrix, normalMatrix, p1 + Vector3.up * 0.5f, n1, new Vector2((i + 1) / (float)sides, 1f));
            AddVertex(matrix, normalMatrix, p0 + Vector3.up * 0.5f, n0, new Vector2(i / (float)sides, 1f));
            AddQuadIndices(slot, b);
            if (!caps) continue;
            Triangle(slot, matrix, Vector3.up * 0.5f, p1 + Vector3.up * 0.5f, p0 + Vector3.up * 0.5f, Vector3.up);
            Triangle(slot, matrix, Vector3.down * 0.5f, p0 + Vector3.down * 0.5f, p1 + Vector3.down * 0.5f, Vector3.down);
        }
    }

    /// <summary>Cylinder between two points (along the segment), radius <paramref name="radius"/>.</summary>
    public void Tube(int slot, Matrix4x4 parent, Vector3 from, Vector3 to, float radius, int sides = 12, bool caps = true)
    {
        Vector3 span = to - from;
        if (span.sqrMagnitude < 1e-8f) return;
        Cylinder(slot, parent * Matrix4x4.TRS((from + to) * 0.5f, Quaternion.FromToRotation(Vector3.up, span),
            new Vector3(radius * 2f, span.magnitude, radius * 2f)), sides, caps);
    }

    /// <summary>Faceted lumpy rock, roughly unit size, base flattened. Deterministic for a seed.</summary>
    public void Rock(int slot, Matrix4x4 matrix, int seed, float roughness = 0.35f, float flatBottom = -0.25f, int subdivisions = 2)
    {
        var random = new System.Random(seed);
        float ox = (float)random.NextDouble() * 100f, oy = (float)random.NextDouble() * 100f, oz = (float)random.NextDouble() * 100f;
        Vector3 squash = new Vector3(0.8f + (float)random.NextDouble() * 0.5f, 0.55f + (float)random.NextDouble() * 0.45f,
            0.8f + (float)random.NextDouble() * 0.5f);
        List<Vector3> sphere = Icosphere(subdivisions, out List<int> triangles);
        for (int i = 0; i < sphere.Count; i++)
        {
            Vector3 p = sphere[i];
            float n = Noise3(p.x * 1.6f + ox, p.y * 1.6f + oy, p.z * 1.6f + oz) * 0.7f
                + Noise3(p.x * 3.8f + oy, p.y * 3.8f + oz, p.z * 3.8f + ox) * 0.3f;
            p *= 0.5f * (1f + (n - 0.5f) * 2f * roughness);
            p = Vector3.Scale(p, squash);
            if (p.y < flatBottom * squash.y) p.y = flatBottom * squash.y + (p.y - flatBottom * squash.y) * 0.15f;
            sphere[i] = p;
        }
        // Faceted: each triangle gets its own vertices and a flat normal, box-projected UVs.
        for (int t = 0; t < triangles.Count; t += 3)
        {
            Vector3 a = sphere[triangles[t]], b = sphere[triangles[t + 1]], c = sphere[triangles[t + 2]];
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            if (Vector3.Dot(n, a + b + c) < 0f) n = -n; // always face outwards
            Triangle(slot, matrix, a, b, c, n);
        }
    }

    public Mesh ToMesh(string name)
    {
        var mesh = new Mesh { name = name };
        if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.subMeshCount = submeshes.Count;
        for (int i = 0; i < submeshes.Count; i++) mesh.SetTriangles(submeshes[i], i);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }

    /// <summary>Creates a visual-only child (no collider) showing this kit's mesh.</summary>
    public GameObject ToGameObject(string name, Transform parent, Material[] materials)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = ToMesh(name);
        go.AddComponent<MeshRenderer>().sharedMaterials = materials;
        return go;
    }

    // ---- Internals -----------------------------------------------------------------------

    private static readonly Vector3[] FaceNormals =
        { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
    private static readonly Vector3[] FaceU =
        { Vector3.forward, Vector3.back, Vector3.right, Vector3.right, Vector3.left, Vector3.right };

    private void AddVertex(Matrix4x4 matrix, Matrix4x4 normalMatrix, Vector3 p, Vector3 n, Vector2 uv)
    {
        vertices.Add(matrix.MultiplyPoint3x4(p));
        normals.Add(normalMatrix.MultiplyVector(n).normalized);
        uvs.Add(uv);
    }

    /// <summary>
    /// Indexes the quad b..b+3 so its front face points along its vertex normals.
    /// Unity front faces are those whose Cross(b - a, c - a) points along the normal.
    /// </summary>
    private void AddQuadIndices(int slot, int b)
    {
        Vector3 n = normals[b] + normals[b + 1] + normals[b + 2] + normals[b + 3];
        bool ccw = Vector3.Dot(Vector3.Cross(vertices[b + 1] - vertices[b], vertices[b + 2] - vertices[b]), n) >= 0f;
        List<int> tris = submeshes[slot];
        if (!ccw) { tris.Add(b); tris.Add(b + 2); tris.Add(b + 1); tris.Add(b); tris.Add(b + 3); tris.Add(b + 2); }
        else { tris.Add(b); tris.Add(b + 1); tris.Add(b + 2); tris.Add(b); tris.Add(b + 2); tris.Add(b + 3); }
    }

    private void Quad(int slot, Matrix4x4 matrix, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
    {
        Matrix4x4 normalMatrix = matrix.inverse.transpose;
        int i = vertices.Count;
        Vector3 sa = matrix.MultiplyVector(b - a), sd = matrix.MultiplyVector(d - a);
        float w = sa.magnitude, h = sd.magnitude;
        AddVertex(matrix, normalMatrix, a, n, new Vector2(0f, 0f));
        AddVertex(matrix, normalMatrix, b, n, new Vector2(w, 0f));
        AddVertex(matrix, normalMatrix, c, n, new Vector2(w, h));
        AddVertex(matrix, normalMatrix, d, n, new Vector2(0f, h));
        AddQuadIndices(slot, i);
    }

    private void Triangle(int slot, Matrix4x4 matrix, Vector3 a, Vector3 b, Vector3 c, Vector3 n)
    {
        Matrix4x4 normalMatrix = matrix.inverse.transpose;
        Vector3 wn = normalMatrix.MultiplyVector(n).normalized;
        int i = vertices.Count;
        foreach (Vector3 p in new[] { a, b, c })
        {
            Vector3 wp = matrix.MultiplyPoint3x4(p);
            vertices.Add(wp);
            normals.Add(wn);
            uvs.Add(BoxUv(wp, wn));
        }
        // Make the winding agree with the normal (clockwise when seen from outside).
        Vector3 wa = vertices[i], wb = vertices[i + 1], wc = vertices[i + 2];
        bool facesNormal = Vector3.Dot(Vector3.Cross(wb - wa, wc - wa), wn) >= 0f;
        List<int> tris = submeshes[slot];
        if (!facesNormal) { tris.Add(i); tris.Add(i + 2); tris.Add(i + 1); }
        else { tris.Add(i); tris.Add(i + 1); tris.Add(i + 2); }
    }

    private static Vector2 BoxUv(Vector3 p, Vector3 n)
    {
        Vector3 a = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
        if (a.x >= a.y && a.x >= a.z) return new Vector2(p.z, p.y);
        if (a.y >= a.z) return new Vector2(p.x, p.z);
        return new Vector2(p.x, p.y);
    }

    private static List<Vector3> Icosphere(int subdivisions, out List<int> triangles)
    {
        float t = (1f + Mathf.Sqrt(5f)) / 2f;
        var verts = new List<Vector3>
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
        };
        for (int i = 0; i < verts.Count; i++) verts[i] = verts[i].normalized;
        triangles = new List<int>
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
        };
        for (int s = 0; s < subdivisions; s++)
        {
            var cache = new Dictionary<long, int>();
            var next = new List<int>();
            for (int i = 0; i < triangles.Count; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                int ab = Midpoint(verts, cache, a, b), bc = Midpoint(verts, cache, b, c), ca = Midpoint(verts, cache, c, a);
                next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            triangles = next;
        }
        return verts;
    }

    private static int Midpoint(List<Vector3> verts, Dictionary<long, int> cache, int a, int b)
    {
        long key = a < b ? ((long)a << 32) + b : ((long)b << 32) + a;
        if (cache.TryGetValue(key, out int index)) return index;
        verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
        cache[key] = verts.Count - 1;
        return verts.Count - 1;
    }

    /// <summary>Smooth 3D value noise in [0, 1].</summary>
    public static float Noise3(float x, float y, float z)
    {
        int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y), zi = Mathf.FloorToInt(z);
        float xf = x - xi, yf = y - yi, zf = z - zi;
        float u = xf * xf * (3f - 2f * xf), v = yf * yf * (3f - 2f * yf), w = zf * zf * (3f - 2f * zf);
        float Lerp(float a, float b, float t) => a + (b - a) * t;
        float c000 = Hash(xi, yi, zi), c100 = Hash(xi + 1, yi, zi), c010 = Hash(xi, yi + 1, zi), c110 = Hash(xi + 1, yi + 1, zi);
        float c001 = Hash(xi, yi, zi + 1), c101 = Hash(xi + 1, yi, zi + 1), c011 = Hash(xi, yi + 1, zi + 1), c111 = Hash(xi + 1, yi + 1, zi + 1);
        return Lerp(Lerp(Lerp(c000, c100, u), Lerp(c010, c110, u), v), Lerp(Lerp(c001, c101, u), Lerp(c011, c111, u), v), w);
    }

    private static float Hash(int x, int y, int z)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777215f;
        }
    }
}
