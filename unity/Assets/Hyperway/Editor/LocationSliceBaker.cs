using System;
using System.Collections.Generic;
using System.Linq;
using Hyperway.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Hyperway.Editor
{
    // Collect whole source meshes from the playable epoch in its metre-scale frame.
    // The far background draws in the original scene using the same rigid mapping.
    internal static class LocationSliceBaker
    {
        private struct Vertex
        {
            public Vector3 P,
                N;
        }

        private sealed class Geometry
        {
            public readonly List<Vertex> Vertices = new List<Vertex>();
            public readonly Dictionary<Material, List<int>> Faces =
                new Dictionary<Material, List<int>>();

            public List<int> Slot(Material mat)
            {
                if (!Faces.TryGetValue(mat, out var indices))
                    Faces.Add(mat, indices = new List<int>());
                return indices;
            }

            public void Append(Geometry other)
            {
                int start = Vertices.Count;
                Vertices.AddRange(other.Vertices);
                foreach (var pair in other.Faces)
                    Slot(pair.Key).AddRange(pair.Value.Select(i => start + i));
            }
        }

        public static GameObject[] Build(GameObject[] worlds, string directory)
        {
            var output = new GameObject[3 * DestinationHistory.StageCount];
            for (int site = 0; site < 3; site++)
            {
                for (int stage = 0; stage < DestinationHistory.StageCount; stage++)
                {
                    var merged = new Geometry();
                    var origin = DestinationHistory.SpaceOrigin(site);
                    var world = worlds[site * DestinationHistory.StageCount + stage].transform;
                    var structure = world.Find(DestinationHistory.StructureRoot);
                    foreach (var part in structure.GetComponentsInChildren<Renderer>(true))
                    {
                        if (
                            !VisibleInEpoch(part, world)
                            || IsDistantEnvironment(part)
                            || (site == 1 && DestinationHistory.CabinEnvelope(part.name))
                        )
                            continue;
                        merged.Append(WholePart(part, origin, site));
                    }
                    if (merged.Vertices.Count < 3)
                        throw new InvalidOperationException(
                            "No destination geometry inside " + DestinationHistory.Id(site, stage)
                        );
                    string path =
                        directory
                        + "slice-"
                        + HistoryJunction.Places[site]
                        + "-"
                        + DestinationHistory.AssetSuffix(stage);
                    var root = new GameObject("Scene slice " + DestinationHistory.Id(site, stage));
                    try
                    {
                        // Only solid contact and fitting bounds live on the corridor side.
                        // All visible pixels come from the selected destination itself.
                        var reduced = Cluster(merged, .12f);
                        root.AddComponent<MeshCollider>().sharedMesh = Store(
                            reduced,
                            path + ".asset"
                        );
                        output[site * DestinationHistory.StageCount + stage] =
                            PrefabUtility.SaveAsPrefabAsset(root, path + ".prefab");
                    }
                    finally
                    {
                        Object.DestroyImmediate(root);
                    }
                }
            }
            return output;
        }

        // Preserve an original site vertex per cluster, per material and surface
        // direction. The room/landmark and its dimensions are never rescaled.
        private static Geometry Cluster(Geometry source, float spacing)
        {
            var result = new Geometry();
            foreach (var slot in source.Faces)
            {
                var map = new Dictionary<(Vector3Int, int), int>();
                var faces = result.Slot(slot.Key);
                int Index(int id)
                {
                    var v = source.Vertices[id];
                    var n = v.N;
                    int axis = Mathf.Abs(n.x) > Mathf.Abs(n.y) ? 0 : 1;
                    if (Mathf.Abs(n.z) > Mathf.Abs(n[axis]))
                        axis = 2;
                    var key = (
                        Vector3Int.RoundToInt(v.P / spacing),
                        axis * 2 + (n[axis] < 0 ? 1 : 0)
                    );
                    if (!map.TryGetValue(key, out int dest))
                    {
                        map.Add(key, dest = result.Vertices.Count);
                        result.Vertices.Add(v);
                    }
                    return dest;
                }
                var triangles = slot.Value;
                for (int i = 0; i < triangles.Count; i += 3)
                {
                    int a = Index(triangles[i]),
                        b = Index(triangles[i + 1]),
                        c = Index(triangles[i + 2]);
                    if (a == b || b == c || a == c)
                        continue;
                    faces.Add(a);
                    faces.Add(b);
                    faces.Add(c);
                }
            }
            return result;
        }

        private static Mesh Store(Geometry geometry, string path)
        {
            var mesh = new Mesh
            {
                name = System.IO.Path.GetFileNameWithoutExtension(path),
                indexFormat = IndexFormat.UInt32,
            };
            mesh.SetVertices(geometry.Vertices.Select(v => v.P).ToList());
            var slots = geometry.Faces.Where(p => p.Value.Count > 0).ToArray();
            mesh.subMeshCount = slots.Length;
            for (int j = 0; j < slots.Length; j++)
                mesh.SetTriangles(slots[j].Value, j);
            mesh.RecalculateBounds();
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (saved == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            EditorUtility.CopySerialized(mesh, saved);
            EditorUtility.SetDirty(saved);
            Object.DestroyImmediate(mesh);
            return saved;
        }

        private static bool VisibleInEpoch(Renderer part, Transform world)
        {
            for (var node = part.transform; node != world; node = node.parent)
                if (!node.gameObject.activeSelf)
                    return false;
            return part.enabled;
        }

        private static bool IsDistantEnvironment(Renderer part) =>
            part.name == "station.exterior.planet-limb"
            || part.name == "station.exterior.atmospheric-limb"
            || part.name == "station.exterior.star-field"
            || part.name == "ruin.exterior.storm-sky"
            || part.name == "yongdingmen.reconstruction.visit-plaza"
            || part.name == "ruin.court.pool-bed"
            || part.name == "ruin.tide-court.tidal-flow"
            || part.name == "ruin.court.far-basalt-escarpment"
            || part.bounds.size.sqrMagnitude > 180f * 180f;

        private static Geometry WholePart(Renderer renderer, Vector3 origin, int site)
        {
            var result = new Geometry();
            var mesh = renderer is SkinnedMeshRenderer skin
                ? skin.sharedMesh
                : renderer.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null)
                return result;
            var source = renderer.localToWorldMatrix;
            var matrix =
                Matrix4x4.TRS(origin, DestinationHistory.SpaceRotation(site), Vector3.one).inverse
                * source;
            var normals = matrix.inverse.transpose;
            var p = mesh.vertices;
            var n = mesh.normals;
            for (int i = 0; i < p.Length; i++)
                result.Vertices.Add(
                    new Vertex
                    {
                        P = matrix.MultiplyPoint3x4(p[i]),
                        N = normals.MultiplyVector(n[i]).normalized,
                    }
                );
            var materials = renderer.sharedMaterials;
            bool mirrored = matrix.determinant < 0;
            for (int i = 0; i < mesh.subMeshCount && i < materials.Length; i++)
            {
                if (materials[i] == null)
                    continue;
                var triangles = mesh.GetTriangles(i);
                if (mirrored)
                    for (int j = 0; j < triangles.Length; j += 3)
                        (triangles[j + 1], triangles[j + 2]) = (triangles[j + 2], triangles[j + 1]);
                result.Slot(materials[i]).AddRange(triangles);
            }
            return result;
        }
    }
}
