using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Hyperway.Editor
{
    // The six original optical textures describe the distant Earth. Only triangles
    // belonging to the cabin's glazing sample them. No planet is placed in the exhibit.
    internal static class OrbitalGlazingBaker
    {
        public static Material Create(Transform room, Shader shader)
        {
            var parts = room.GetComponentsInChildren<Renderer>(true);
            var earth = parts.FirstOrDefault(p => p.name == "station.exterior.planet-limb");

            if (earth == null || shader == null)
                return null;
            var filter = earth.GetComponent<MeshFilter>();
            if (filter == null)
                throw new InvalidOperationException("Missing Earth source mesh");
            var mesh = filter.sharedMesh;
            var material = new Material(shader) { name = "Earth seen through habitat glazing" };
            var local = mesh.vertices;
            var uv = mesh.uv;
            var points = local.Select(p => earth.transform.TransformPoint(p)).ToArray();
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var p in points)
                bounds.Encapsulate(p);
            var centre = bounds.center;
            material.SetVector("_EarthCentre", centre);
            material.SetFloat("_EarthRadius", points.Average(p => Vector3.Distance(p, centre)));
            var faces = earth.sharedMaterials;
            for (int i = 0; i < Math.Min(6, mesh.subMeshCount); i++)
            {
                var source = faces[i];
                var texture = source
                    .GetTexturePropertyNames()
                    .Select(k => source.GetTexture(k))
                    .FirstOrDefault(t => t != null && t.name.Contains("pelagic"));
                if (texture == null)
                    texture = source
                        .GetTexturePropertyNames()
                        .Select(k => source.GetTexture(k))
                        .FirstOrDefault(t => t != null);
                if (texture != null)
                    material.SetTexture("_Face" + i, texture);
                var ids = mesh.GetIndices(i).Distinct().ToArray();
                Vector3 At(float u, float v)
                {
                    Vector2 target = new Vector2(u, v);
                    int best = ids[0];
                    float error = float.MaxValue;
                    foreach (int j in ids)
                    {
                        float d = (uv[j] - target).sqrMagnitude;
                        if (d < error)
                        {
                            error = d;
                            best = j;
                        }
                    }
                    return (points[best] - centre).normalized;
                }
                Vector3 normal = At(.5f, .5f);
                Vector3 right = Vector3.ProjectOnPlane(At(1, .5f) - At(0, .5f), normal).normalized;
                Vector3 up = Vector3.ProjectOnPlane(At(.5f, 1) - At(.5f, 0), normal).normalized;
                material.SetVector("_Axis" + i, normal);
                material.SetVector("_U" + i, right);
                material.SetVector("_V" + i, up);
            }
            return material;
        }
    }
}
