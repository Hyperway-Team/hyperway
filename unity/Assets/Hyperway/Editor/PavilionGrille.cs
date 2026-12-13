using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Hyperway.Editor
{
    internal static class PavilionGrille
    {
        // Preserve original bay geometry. The red muntins sit proud of a backing
        // panel used in the whole-building model. The posts stand farther outside.
        public static Mesh Extract(GameObject model, string era, bool posts = false)
        {
            string id = "yongdingmen." + era + ".pavilion-bay-4";
            var part = model.GetComponentsInChildren<MeshFilter>(true).Single(m => m.name == id);
            Material[] materials = part.GetComponent<Renderer>().sharedMaterials;
            Mesh source = part.sharedMesh;
            var points = source.vertices;
            var sourceUv = source.uv;
            var normals = source.normals;
            var verts = new List<Vector3>();
            var tex = new List<Vector2>();
            var norms = new List<Vector3>();
            var faces = Enumerable
                .Range(0, posts ? source.subMeshCount : 1)
                .Select(_ => new List<int>())
                .ToArray();
            var remap = new Dictionary<int, int>();
            for (int slot = 0; slot < source.subMeshCount; slot++)
            {
                if (!posts && !materials[slot].name.EndsWith(" red", StringComparison.Ordinal))
                    continue;
                int[] ids = source.GetTriangles(slot);
                for (int i = 0; i < ids.Length; i += 3)
                {
                    Vector3 p = (points[ids[i]] + points[ids[i + 1]] + points[ids[i + 2]]) / 3;
                    if (
                        posts
                            ? p.z < 4.53f
                            : p.z < 4.12f || p.z > 4.32f || p.y < 6.80f || p.y > 8.41f
                    )
                        continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int j = ids[i + k];
                        if (!remap.TryGetValue(j, out int mapped))
                        {
                            mapped = verts.Count;
                            remap.Add(j, mapped);
                            verts.Add(points[j]);
                            tex.Add(sourceUv[j]);
                            norms.Add(normals[j]);
                        }
                        faces[posts ? slot : 0].Add(mapped);
                    }
                }
            }
            if (verts.Count < 40)
                throw new InvalidOperationException("Missing pavilion members in " + id);
            var mesh = new Mesh();
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, tex);
            mesh.subMeshCount = faces.Length;
            for (int i = 0; i < faces.Length; i++)
                mesh.SetTriangles(faces[i], i);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            string path =
                "Assets/External/Interior/" + id + (posts ? "-colonnade.asset" : "-grille.asset");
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
            stored.name = id;
            EditorUtility.SetDirty(stored);
            return stored;
        }
    }
}
