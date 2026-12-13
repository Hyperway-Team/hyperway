using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.Editor
{
    // Clip production geometry in destination metres. New vertices are interpolated
    // on original edges; no fit-to-box transform is applied to the retained section.
    internal static class NativeFrontageBaker
    {
        private struct Vertex
        {
            public Vector3 P,
                N;
            public Vector2 UV;

            public static Vertex Between(Vertex a, Vertex b, float t) =>
                new Vertex
                {
                    P = Vector3.LerpUnclamped(a.P, b.P, t),
                    N = Vector3.LerpUnclamped(a.N, b.N, t).normalized,
                    UV = Vector2.LerpUnclamped(a.UV, b.UV, t),
                };
        }

        public static Mesh Bake(Mesh input, Vector3 originalScale, string id, bool searchAperture)
        {
            var original = input.vertices;
            var normals = input.normals;
            var tex = input.uv;
            var points = new Vertex[original.Length];
            var scaled = new Vector3[original.Length];
            Quaternion turn = Quaternion.identity;
            if (
                searchAperture
                && input.bounds.size.z * originalScale.z > input.bounds.size.x * originalScale.x
            )
                turn = Quaternion.Euler(0, 90, 0);
            for (int i = 0; i < points.Length; i++)
            {
                scaled[i] = turn * Vector3.Scale(original[i], originalScale);
                points[i] = new Vertex
                {
                    P = scaled[i],
                    N = (
                        turn
                        * new Vector3(
                            normals[i].x / originalScale.x,
                            normals[i].y / originalScale.y,
                            normals[i].z / originalScale.z
                        )
                    ).normalized,
                    UV = tex.Length == points.Length ? tex[i] : Vector2.zero,
                };
            }
            var sample = new Mesh { indexFormat = IndexFormat.UInt32 };
            sample.vertices = scaled;
            sample.triangles = input.triangles;
            sample.RecalculateBounds();
            var host = new GameObject("Native aperture sample");
            Vector3 center;
            try
            {
                var collider = host.AddComponent<MeshCollider>();
                collider.sharedMesh = sample;
                center = searchAperture
                    ? FindOpening(collider, sample.bounds)
                    : sample.bounds.center;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(sample);
            }
            var pos = new List<Vector3>();
            var uv = new List<Vector2>();
            var norm = new List<Vector3>();
            var slots = Enumerable
                .Range(0, input.subMeshCount)
                .Select(i => new List<int>())
                .ToArray();
            var a = new Vertex[14];
            var b = new Vertex[14];
            Vector3 lower = new Vector3(-3.62f, -2.15f, -0.42f),
                upper = new Vector3(3.62f, 2.15f, 0.48f);
            for (int i = 0; i < points.Length; i++)
                points[i].P -= center;
            for (int slot = 0; slot < slots.Length; slot++)
            {
                var triangles = input.GetTriangles(slot);
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    a[0] = points[triangles[i]];
                    a[1] = points[triangles[i + 1]];
                    a[2] = points[triangles[i + 2]];
                    int n = 3;
                    for (int plane = 0; plane < 6 && n >= 3; plane++)
                    {
                        int axis = plane / 2;
                        float sign = plane % 2 == 0 ? 1 : -1;
                        float limit = sign > 0 ? lower[axis] : upper[axis];
                        int count = 0;
                        for (int j = 0; j < n; j++)
                        {
                            var p = a[j];
                            var q = a[(j + 1) % n];
                            float d = (p.P[axis] - limit) * sign,
                                e = (q.P[axis] - limit) * sign;
                            if (d >= 0)
                                b[count++] = p;
                            if ((d >= 0) != (e >= 0))
                                b[count++] = Vertex.Between(p, q, d / (d - e));
                        }
                        (a, b) = (b, a);
                        n = count;
                    }
                    if (n < 3)
                        continue;
                    int start = pos.Count;
                    for (int j = 0; j < n; j++)
                    {
                        pos.Add(a[j].P);
                        norm.Add(a[j].N);
                        uv.Add(a[j].UV);
                    }
                    for (int j = 1; j + 1 < n; j++)
                    {
                        slots[slot].Add(start);
                        slots[slot].Add(start + j);
                        slots[slot].Add(start + j + 1);
                    }
                }
            }
            if (pos.Count < 24)
                throw new InvalidOperationException("No native window cut in " + id);
            var result = new Mesh { indexFormat = IndexFormat.UInt32 };
            result.SetVertices(pos);
            result.SetUVs(0, uv);
            result.SetNormals(norm);
            result.subMeshCount = slots.Length;
            for (int i = 0; i < slots.Length; i++)
                result.SetTriangles(slots[i], i);
            result.RecalculateBounds();
            result.RecalculateTangents();
            string path = "Assets/External/Interior/" + id + "-native-front.asset";
            var stored = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (stored == null)
            {
                AssetDatabase.CreateAsset(result, path);
                stored = result;
            }
            else
            {
                EditorUtility.CopySerialized(result, stored);
                UnityEngine.Object.DestroyImmediate(result);
            }
            stored.name = id;
            EditorUtility.SetDirty(stored);
            return stored;
        }

        private static Vector3 FindOpening(MeshCollider collider, Bounds box)
        {
            const int w = 100,
                h = 68;
            var depth = new float[w, h];
            float left = box.min.x,
                bottom = box.min.y;
            float dx = box.size.x / (w - 1),
                dy = box.size.y / (h - 1);
            for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                Vector3 eye = new Vector3(left + x * dx, bottom + y * dy, box.min.z - 1);
                depth[x, y] = collider.Raycast(
                    new Ray(eye, Vector3.forward),
                    out var hit,
                    box.size.z + 2
                )
                    ? hit.point.z
                    : float.NaN;
            }
            float best = float.NegativeInfinity;
            Vector3 anchor = box.center;
            int rx = Mathf.Clamp(Mathf.RoundToInt(0.85f / dx), 2, w / 3),
                ry = Mathf.Clamp(Mathf.RoundToInt(0.48f / dy), 2, h / 3);
            for (int x = rx; x < w - rx; x++)
            for (int y = ry; y < h - ry; y++)
            {
                if (!float.IsNaN(depth[x, y]))
                    continue;
                int solid = 0;
                float z = 0;
                for (int i = -rx; i <= rx; i++)
                for (int j = -ry; j <= ry; j++)
                    if (!float.IsNaN(depth[x + i, y + j]))
                    {
                        solid++;
                        z += depth[x + i, y + j];
                    }
                if (solid == 0)
                    continue;
                float ratio = (float)solid / ((rx * 2 + 1) * (ry * 2 + 1));
                float score =
                    -Mathf.Abs(ratio - 0.34f)
                    - 0.13f * Mathf.Abs(2f * x / w - 1)
                    - 0.13f * Mathf.Abs(2f * y / h - 1);
                if (score > best)
                {
                    best = score;
                    anchor = new Vector3(left + x * dx, bottom + y * dy, z / solid);
                }
            }
            if (float.IsNegativeInfinity(best))
                throw new InvalidOperationException("No permeable frontage found.");
            return anchor;
        }
    }
}
