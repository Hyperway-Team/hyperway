using System;
using System.Collections.Generic;
using System.Linq;
using Hyperway.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.Editor
{
    // Each mesh is a continuous family of time extrusions of one site's physical
    // fabric. Families meet on different axes. There are no individual room meshes.
    internal static class HistoryWallBaker
    {
        internal static Mesh[] Bake(InteriorAssets assets, GameObject station)
        {
            var models = assets.Stages.Concat(new[] { assets.Gate, station, assets.Court });
            var parts = models
                .SelectMany(g => g.GetComponentsInChildren<MeshFilter>(true))
                .ToLookup(m => m.name);
            var meshes = new List<Mesh>();
            for (int site = 0; site < 3; site++)
            {
                var part = parts[HistoryJunction.Fabric[site]].First();
                meshes.Add(Sweep(site, part));
            }
            foreach (var strand in meshes.ToArray())
                meshes.Add(DistantSurface(strand));
            for (int site = 0; site < 3; site++)
                meshes.Add(Sweep(site, parts[HistoryJunction.Fabric[site]].First(), true));
            return meshes.ToArray();
        }

        // The distant closed layer integrates the strand's original material bands
        // below screen resolution. It never supplies a surface inside playable reach.
        private static Mesh DistantSurface(Mesh strand)
        {
            float span = HistoryJunction.Bands * HistoryJunction.Spacing + 1;
            var points = new List<Vector3>();
            var tex = new List<Vector2>();
            var triangles = Enumerable
                .Range(0, strand.subMeshCount)
                .Select(_ => new List<int>())
                .ToArray();
            var slots = Enumerable
                .Range(0, strand.subMeshCount)
                .Where(i => strand.GetIndexCount(i) > 0)
                .ToArray();
            var sourceUV = strand.uv;
            for (int i = 0; i < 48; i++)
            {
                float a = Mathf.Lerp(-span, span, i / 48f),
                    b = Mathf.Lerp(-span, span, (i + 1) / 48f);
                int k = points.Count,
                    slot = slots[i % slots.Length];
                points.AddRange(
                    new[]
                    {
                        new Vector3(a, -span, 0),
                        new Vector3(b, -span, 0),
                        new Vector3(b, span, 0),
                        new Vector3(a, span, 0),
                    }
                );
                var uv = sourceUV[(i * 13) % sourceUV.Length];
                tex.AddRange(new[] { uv, uv, uv, uv });
                triangles[slot].AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
            }
            var mesh = new Mesh();
            mesh.SetVertices(points);
            mesh.SetUVs(0, tex);
            mesh.subMeshCount = triangles.Length;
            for (int i = 0; i < triangles.Length; i++)
                mesh.SetTriangles(triangles[i], i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            string path = "Assets/External/Interior/" + strand.name + "-distant.asset";
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                saved = mesh;
            }
            else
            {
                EditorUtility.CopySerialized(mesh, saved);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            saved.name = strand.name;
            EditorUtility.SetDirty(saved);
            return saved;
        }

        private struct Trace
        {
            public Vector2 A,
                B,
                Ua,
                Ub;
            public int Material;
        }

        private static List<Trace> Section(Mesh source, Vector3 scale)
        {
            var p = source.vertices.Select(v => Vector3.Scale(v, scale)).ToArray();
            var uv = source.uv;
            var box = new Bounds(p[0], Vector3.zero);
            foreach (var v in p)
                box.Encapsulate(v);
            var best = new List<Trace>();
            float score = -1;
            for (int axis = 0; axis < 3; axis++)
                foreach (float t in new[] { .28f, .47f, .66f })
                {
                    int u = (axis + 1) % 3,
                        v = (axis + 2) % 3;
                    float plane = box.min[axis] + t * box.size[axis];
                    var cuts = new List<Trace>();
                    for (int slot = 0; slot < source.subMeshCount; slot++)
                    {
                        var ids = source.GetTriangles(slot);
                        for (int n = 0; n < ids.Length; n += 3)
                        {
                            var cut = new Trace { Material = slot };
                            int count = 0;
                            for (int k = 0; k < 3; k++)
                            {
                                int a = ids[n + k],
                                    b = ids[n + (k + 1) % 3];
                                if ((p[a][axis] < plane) == (p[b][axis] < plane))
                                    continue;
                                float mix = (plane - p[a][axis]) / (p[b][axis] - p[a][axis]);
                                var q = Vector3.Lerp(p[a], p[b], mix);
                                var tex =
                                    uv.Length == p.Length
                                        ? Vector2.Lerp(uv[a], uv[b], mix)
                                        : Vector2.zero;
                                if (count++ == 0)
                                {
                                    cut.A = new Vector2(q[u], q[v]);
                                    cut.Ua = tex;
                                }
                                else
                                {
                                    cut.B = new Vector2(q[u], q[v]);
                                    cut.Ub = tex;
                                }
                            }
                            if (count == 2 && (cut.B - cut.A).sqrMagnitude > 0.00001f)
                                cuts.Add(cut);
                        }
                    }
                    if (cuts.Count == 0)
                        continue;
                    for (int seed = 0; seed < cuts.Count; seed += Math.Max(1, cuts.Count / 28))
                    {
                        var center = (cuts[seed].A + cuts[seed].B) * .5f;
                        var local = new List<Trace>();
                        float length = 0;
                        foreach (var original in cuts)
                        {
                            var line = original;
                            line.A -= center;
                            line.B -= center;
                            if (!Clip(ref line, 1.48f))
                                continue;
                            local.Add(line);
                            length += (line.B - line.A).magnitude;
                        }
                        float candidate =
                            Mathf.Min(50, length)
                            + local.Select(q => q.Material).Distinct().Count() * 4;
                        if (candidate > score)
                        {
                            best = local;
                            score = candidate;
                        }
                    }
                }
            if (best.Count == 0)
                throw new InvalidOperationException("No physical section through " + source.name);
            return best;
        }

        // Clip in metres; do not fit an entire building to the width of a band.
        private static bool Clip(ref Trace s, float extent)
        {
            Vector2 d = s.B - s.A;
            float lo = 0,
                hi = 1;
            for (int a = 0; a < 2; a++)
            {
                if (Mathf.Abs(d[a]) < 0.00001f)
                {
                    if (Mathf.Abs(s.A[a]) > extent)
                        return false;
                    continue;
                }
                float t0 = (-extent - s.A[a]) / d[a],
                    t1 = (extent - s.A[a]) / d[a];
                lo = Mathf.Max(lo, Mathf.Min(t0, t1));
                hi = Mathf.Min(hi, Mathf.Max(t0, t1));
            }
            if (hi - lo < .001f)
                return false;
            var start = s.A;
            var uv = s.Ua;
            s.A = start + d * lo;
            s.B = start + d * hi;
            s.Ua = Vector2.Lerp(uv, s.Ub, lo);
            s.Ub = Vector2.Lerp(uv, s.Ub, hi);
            return true;
        }

        private static Mesh Sweep(int site, MeshFilter part, bool distant = false)
        {
            var input = part.sharedMesh;
            var section = Section(input, part.transform.lossyScale);
            var profiles = new List<Trace>(section);
            // Track successive nearby impressions along the material edge. All
            // translations and profile widths are in destination metres.
            foreach (float offset in distant ? Array.Empty<float>() : new[] { -.36f, .36f })
            foreach (var trace in section)
            {
                var s = trace;
                s.A += new Vector2(offset, offset * .36f);
                s.B += new Vector2(offset, offset * .36f);
                if (Clip(ref s, 1.52f))
                    profiles.Add(s);
            }
            var vtx = new List<Vector3>();
            var uvs = new List<Vector2>();
            var faces = Enumerable
                .Range(0, input.subMeshCount)
                .Select(_ => new List<int>())
                .ToArray();
            void Face(
                Vector3 a,
                Vector3 b,
                Vector3 c,
                Vector3 d,
                Vector2 ta,
                Vector2 tb,
                int slot,
                bool both
            )
            {
                int n = vtx.Count;
                vtx.AddRange(new[] { a, b, c, d });
                uvs.AddRange(new[] { ta, tb, tb, ta });
                var f = faces[slot];
                f.Add(n);
                f.Add(n + 1);
                f.Add(n + 2);
                f.Add(n);
                f.Add(n + 2);
                f.Add(n + 3);
                if (!both)
                    return;
                // Original glTF materials cull backfaces. Opposite sides need opposite normals.
                n = vtx.Count;
                vtx.AddRange(new[] { d, c, b, a });
                uvs.AddRange(new[] { ta, tb, tb, ta });
                f.Add(n);
                f.Add(n + 1);
                f.Add(n + 2);
                f.Add(n);
                f.Add(n + 2);
                f.Add(n + 3);
            }
            const int reach = HistoryJunction.Bands;
            float far = reach * HistoryJunction.Spacing;
            // One continuous longitudinal mesh; copies are instanced transversely by
            // the runtime in local batches so no per-frame geometry is rebuilt.
            const float pitch = 3f;
            var edgeProfiles = profiles
                .Where(s => (s.B - s.A).sqrMagnitude > (distant ? .065f : .0036f))
                .OrderByDescending(s => (s.B - s.A).sqrMagnitude)
                .Take(distant ? 22 : 100)
                .ToArray();
            // Neighbouring physical profiles sit side by side in metre space. The
            // clear span grows with the bundle width; no site mesh is magnified.
            for (int h = -1; h <= 1; h++)
            for (int k = -1; k <= 1; k++)
                foreach (var trace in edgeProfiles)
                {
                    if (h == 0 && k == 0)
                        continue;
                    var s = trace;
                    var offset = new Vector2(h * pitch, k * pitch);
                    s.A += offset;
                    s.B += offset;
                    float outer = Mathf.Max(
                        Mathf.Abs(s.A.x),
                        Mathf.Abs(s.A.y),
                        Mathf.Abs(s.B.x),
                        Mathf.Abs(s.B.y)
                    );
                    if (outer < 3.83f)
                        continue;
                    Vector3 P(Vector2 q, float z) => new Vector3(q.x, q.y, z);
                    Face(
                        P(s.A, -far),
                        P(s.B, -far),
                        P(s.B, far),
                        P(s.A, far),
                        s.Ua,
                        s.Ub,
                        s.Material,
                        true
                    );
                }
            // The deepest part of a band is the same original solid material.
            // Its exposed grooves follow physical material/UV samples from the cut.
            for (int side = 0; side < 4; side++)
            for (int i = 0; i < (distant ? 12 : 38); i++)
            {
                int count = distant ? 12 : 38;
                var s = section[(i / 2 * 7 + side * 11) % section.Count];
                var rot = Quaternion.AngleAxis(90 * side, Vector3.forward);
                float baseWidth = 3.93f + site * .025f;
                float start = -baseWidth + i * (2 * baseWidth / count),
                    end = start + 2 * baseWidth / count;
                float relief = .048f * (1 + Mathf.Sin(i * 2.17f + site));
                Vector3 P(float x, float y, float z) =>
                    rot * new Vector3(x, y + baseWidth - 1.05f, z);
                Face(
                    P(start, 1.05f, -far),
                    P(start + .015f, 1.05f + relief, -far),
                    P(start + .015f, 1.05f + relief, far),
                    P(start, 1.05f, far),
                    s.Ua,
                    s.Ub,
                    s.Material,
                    true
                );
                Face(
                    P(start + .015f, 1.05f + relief, -far),
                    P(end, 1.05f, -far),
                    P(end, 1.05f, far),
                    P(start + .015f, 1.05f + relief, far),
                    s.Ua,
                    s.Ub,
                    s.Material,
                    true
                );
            }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(vtx);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = faces.Length;
            for (int i = 0; i < faces.Length; i++)
                mesh.SetTriangles(faces[i], i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            string path =
                "Assets/External/Interior/"
                + HistoryJunction.Places[site]
                + (distant ? "-far-fabric.asset" : "-fabric.asset");
            var stored = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (stored == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                stored = mesh;
            }
            else
            {
                EditorUtility.CopySerialized(mesh, stored);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            stored.name = part.name;
            EditorUtility.SetDirty(stored);
            return stored;
        }
    }
}
