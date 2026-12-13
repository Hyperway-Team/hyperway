using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hyperway.World;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Hyperway.Editor
{
    public static class DestinationWorldBaker
    {
        public static GameObject[] Build(
            InteriorAssets assets,
            GameObject station,
            string directory
        )
        {
            var worlds = new GameObject[3 * DestinationHistory.StageCount];
            var inventory = new Inventory();
            Mesh bridgeRail = null;
            Mesh windowEndGuard = null;
            for (int site = 0; site < 3; site++)
            for (int age = 0; age < DestinationHistory.StageCount; age++)
            {
                string name =
                    $"world-{HistoryJunction.Places[site]}-{DestinationHistory.AssetSuffix(age)}";
                string path = directory + name;
                var root = new GameObject(name);
                try
                {
                    var environment = DestinationHistory.Assemble(
                        root.transform,
                        assets,
                        station,
                        site,
                        age
                    );
                    if (site == 1)
                    {
                        var rail = root.GetComponentsInChildren<MeshFilter>(true)
                            .Single(f => f.name == "station.habitation.outer-walk-rails");
                        if (!windowEndGuard)
                            windowEndGuard = BakeWindowEndGuard(
                                rail,
                                root.transform,
                                directory + "station-window-end-guard.asset"
                            );
                        AddWindowEndGuards(root.transform, rail, windowEndGuard, age);
                        if (age >= 1 && age <= 4)
                        {
                            if (!bridgeRail)
                                bridgeRail = BakeStationAccessGuard(
                                    rail,
                                    root.transform,
                                    directory + "station-bridge-outer-guard.asset"
                                );
                            rail.sharedMesh = bridgeRail;
                            rail.GetComponent<MeshCollider>().sharedMesh = bridgeRail;
                        }
                    }
                    PersistGeneratedAssets(environment, path);
                    inventory.epochs.Add(Inspect(root, site, age));
                    root.SetActive(false);
                    worlds[site * DestinationHistory.StageCount + age] =
                        PrefabUtility.SaveAsPrefabAsset(root, path + ".prefab");
                    if (!worlds[site * DestinationHistory.StageCount + age])
                        throw new InvalidOperationException("Could not save " + path);
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
            var evidence = Path.GetFullPath(
                Path.Combine(Application.dataPath, "../../build/engine")
            );
            Directory.CreateDirectory(evidence);
            File.WriteAllText(
                Path.Combine(evidence, "destination-models.json"),
                JsonUtility.ToJson(inventory, true)
            );
            return worlds;
        }

        // Reuse one of the straight bays of the authored gallery railing at the
        // two open ends of the panoramic deck. Preserve its posts and material.
        private static Mesh BakeWindowEndGuard(MeshFilter source, Transform epoch, string path)
        {
            const float left = -17.3313f;
            const float right = -14.181f;
            float center = (left + right) * .5f;
            var fromMesh = epoch.worldToLocalMatrix * source.transform.localToWorldMatrix;
            var baseVertices = source.sharedMesh.vertices;
            var baseNormals = source.sharedMesh.normals;
            var baseUv = source.sharedMesh.uv;
            var points = baseVertices.Select(fromMesh.MultiplyPoint3x4).ToArray();
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            var original = source.sharedMesh.GetTriangles(0);
            var normalMatrix = fromMesh.inverse.transpose;

            bool InBay(Vector3 point) =>
                point.x >= left - .001f
                && point.x <= right + .001f
                && Mathf.Abs(point.z + 11.4625f) <= .12f
                && point.y >= .45f;

            for (int i = 0; i < original.Length; i += 3)
            {
                if (
                    !InBay(points[original[i]])
                    || !InBay(points[original[i + 1]])
                    || !InBay(points[original[i + 2]])
                )
                    continue;
                for (int j = 0; j < 3; j++)
                {
                    int index = original[i + j];
                    Vector3 point = points[index];
                    triangles.Add(vertices.Count);
                    vertices.Add(
                        new Vector3(
                            (point.x - center) * (3.32f / (right - left)),
                            point.y - .48f,
                            point.z + 11.4625f
                        )
                    );
                    normals.Add(normalMatrix.MultiplyVector(baseNormals[index]).normalized);
                    uv.Add(baseUv[index]);
                }
            }

            if (vertices.Count == 0)
                throw new InvalidOperationException("Missing authored station guard bay");

            var mesh = new Mesh { name = "Station panoramic deck end guard" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            return SaveMesh(mesh, path);
        }

        private static void AddWindowEndGuards(
            Transform epoch,
            MeshFilter source,
            Mesh guard,
            int age
        )
        {
            foreach (float end in new[] { -19.525f, 18.365f })
            {
                var bay = new GameObject("station.gallery.window-walk-end-guard");
                bay.layer = DestinationHistory.RenderLayer(1, age);
                bay.transform.SetParent(epoch, false);
                bay.transform.localPosition = new Vector3(end, .48f, -17.197f);
                bay.transform.localRotation = Quaternion.Euler(0, 90, 0);
                bay.AddComponent<MeshFilter>().sharedMesh = guard;
                bay.AddComponent<MeshRenderer>().sharedMaterial = source
                    .GetComponent<MeshRenderer>()
                    .sharedMaterial;
                bay.AddComponent<MeshCollider>().sharedMesh = guard;
            }
        }

        // Open the continuous outer guard at the fitted bridge and the rear stair landing.
        // Cut and cap at existing tube rings so the rendered guard and collision stay aligned.
        private static Mesh BakeStationAccessGuard(MeshFilter filter, Transform epoch, string path)
        {
            const float railZ = -11.4625f;
            var openings = new[]
            {
                new Vector2(-14.1377f, -11.9503f),
                new Vector2(-20.3498f, -18.8187f),
            };
            Mesh mesh = Object.Instantiate(filter.sharedMesh);
            mesh.name = "Station outer guard with bridge and stair entrances";
            var vertices = mesh.vertices;
            var toEpoch = epoch.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            var points = vertices.Select(v => toEpoch.MultiplyPoint3x4(v)).ToArray();
            int removed = 0,
                caps = 0;
            for (int slot = 0; slot < mesh.subMeshCount; slot++)
            {
                int[] original = mesh.GetTriangles(slot);
                var kept = new List<int>(original.Length);
                for (int t = 0; t < original.Length; t += 3)
                {
                    var a = points[original[t]];
                    var b = points[original[t + 1]];
                    var c = points[original[t + 2]];
                    bool InGuard(Vector3 p) =>
                        Mathf.Abs(p.z - railZ) < .052f && p.y > .45f && p.y < 1.64f;
                    float x = (a.x + b.x + c.x) / 3f;
                    if (
                        InGuard(a)
                        && InGuard(b)
                        && InGuard(c)
                        && openings.Any(opening => x > opening.x && x < opening.y)
                    )
                    {
                        removed++;
                        continue;
                    }
                    kept.Add(original[t]);
                    kept.Add(original[t + 1]);
                    kept.Add(original[t + 2]);
                }
                if (kept.Count == original.Length)
                    continue;
                foreach (Vector2 opening in openings)
                foreach (float cut in new[] { opening.x, opening.y })
                {
                    var ring = kept.Distinct()
                        .Where(i =>
                            Mathf.Abs(points[i].x - cut) < .001f
                            && Mathf.Abs(points[i].z - railZ) < .052f
                            && Mathf.Abs(points[i].y - 1.58f) < .051f
                        )
                        .GroupBy(i => new Vector2Int(
                            Mathf.RoundToInt(points[i].y * 10000f),
                            Mathf.RoundToInt(points[i].z * 10000f)
                        ))
                        .Select(g => g.First())
                        .OrderBy(i => Mathf.Atan2(points[i].z - railZ, points[i].y - 1.58f))
                        .ToArray();
                    if (ring.Length == 0)
                        continue;
                    if (ring.Length != 20)
                        throw new InvalidOperationException(
                            $"Unexpected bridge guard section at {cut}: {ring.Length} vertices"
                        );
                    Vector3 outward = toEpoch.transpose.MultiplyVector(
                        cut == opening.x ? Vector3.right : Vector3.left
                    );
                    if (
                        Vector3.Dot(
                            Vector3.Cross(
                                vertices[ring[1]] - vertices[ring[0]],
                                vertices[ring[2]] - vertices[ring[0]]
                            ),
                            outward
                        ) < 0f
                    )
                        Array.Reverse(ring);
                    for (int i = 1; i + 1 < ring.Length; i++)
                    {
                        kept.Add(ring[0]);
                        kept.Add(ring[i]);
                        kept.Add(ring[i + 1]);
                    }
                    caps++;
                }
                mesh.SetTriangles(kept, slot, false);
            }
            if (caps != 2 * openings.Length || removed == 0)
                throw new InvalidOperationException(
                    $"Incomplete station access guard: {removed} triangles, {caps} caps"
                );
            return SaveMesh(mesh, path);
        }

        private static Mesh SaveMesh(Mesh mesh, string path)
        {
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (!saved)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            EditorUtility.CopySerialized(mesh, saved);
            EditorUtility.SetDirty(saved);
            Object.DestroyImmediate(mesh);
            return saved;
        }

        [Serializable]
        private sealed class Inventory
        {
            public List<Epoch> epochs = new List<Epoch>();
        }

        [Serializable]
        private sealed class Epoch
        {
            public string node,
                label;
            public int renderLayer;
            public List<Part> parts = new List<Part>();
        }

        [Serializable]
        private sealed class Part
        {
            public string name;
            public string[] materials;
            public bool visible,
                solid;
            public int vertices;
            public Bounds bounds;
        }

        // Called on the fully assembled, active world before serialising it as
        // an inactive prefab. Record every renderer, including intentionally retired parts.
        private static Epoch Inspect(GameObject root, int site, int age)
        {
            var epoch = new Epoch
            {
                node = DestinationHistory.Id(site, age).ToString(),
                label = DestinationHistory.Label(site, age),
                renderLayer = DestinationHistory.RenderLayer(site, age),
            };
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var mesh = renderer is SkinnedMeshRenderer skin
                    ? skin.sharedMesh
                    : renderer.GetComponent<MeshFilter>()?.sharedMesh;
                bool visible = renderer.enabled && renderer.gameObject.activeInHierarchy;
                var materials = renderer.sharedMaterials;
                var collider = renderer.GetComponent<Collider>();
                if (
                    visible
                    && (
                        !mesh
                        || mesh.vertexCount == 0
                        || materials.Length == 0
                        || Array.Exists(materials, m => !m || !m.shader)
                        || renderer.gameObject.layer != epoch.renderLayer
                    )
                )
                    throw new InvalidOperationException(
                        $"Invalid rendered part in {epoch.node}: {renderer.name}"
                    );
                epoch.parts.Add(
                    new Part
                    {
                        name = renderer.name,
                        visible = visible,
                        solid = visible && collider && collider.enabled,
                        vertices = mesh ? mesh.vertexCount : 0,
                        bounds = renderer.bounds,
                        materials = materials.Select(m => m ? m.name : "").ToArray(),
                    }
                );
            }

            void Require(string name, bool visible, bool solid = false)
            {
                bool matches = epoch.parts.Exists(part =>
                    part.name == name && part.visible && (!solid || part.solid)
                );
                if (matches != visible)
                    throw new InvalidOperationException(
                        $"Epoch assembly mismatch in {epoch.node}: {name}, visible={visible}, solid={solid}"
                    );
            }
            if (site == 0)
            {
                Require("Ground and distant slopes", true, true);
                Require("Gate tree crowns", true);
                var paving = epoch.parts.Single(part =>
                    part.visible
                    && part.name
                        == (
                            age < 3
                                ? "yongdingmen.interval.road-surface"
                                : "yongdingmen.reconstruction.visit-plaza"
                        )
                );
                float grade = DestinationEnvironment.GateGrade;
                if (
                    paving.bounds.min.y >= grade
                    || paving.bounds.max.y < grade + .01f
                    || paving.bounds.max.y > grade + .04f
                )
                    throw new InvalidOperationException(
                        "Gate paving must bed into the avenue in " + epoch.node
                    );
                foreach (
                    var part in epoch.parts.Where(part =>
                        part.visible && part.name.Contains("abutment-")
                    )
                )
                    if (part.bounds.min.y > grade)
                        throw new InvalidOperationException(
                            "Unsupported gate masonry: " + part.name
                        );
                Require("yongdingmen.original.arrow-roof", age == 0);
                Require("yongdingmen.original.pavilion-bay-4", age < 2);
                Require("yongdingmen.reconstruction.pavilion-bay-4", age >= 3, true);
                Require("yongdingmen.reconstruction.lower-eave", age >= 4);
                Require("yongdingmen.reconstruction.middle-eave", age >= 4);
                Require("yongdingmen.reconstruction.hip-gable-roof", age == 5);
                Require("yongdingmen.reconstruction.guardian-east", age == 5, true);
                Require("yongdingmen.reconstruction.guardian-west", age == 5, true);
            }
            else if (site == 1)
            {
                Require("Sealed gallery inner liner", true);
                Require("station.gallery.panorama-glass", true, true);
                Require("station.gallery.promenade", true, true);
                Require("station.gallery.channel-glazing", true, true);
                Require("station.gallery.return-hood-1", true, true);
                Require("station.gallery.return-hood--1", true, true);
                Require("station.habitation.stairs", age > 0, true);
                Require("station.habitation.terraces", age > 0, true);
                Require("station.habitation.access-bridge", age >= 1 && age <= 4, true);
                Require("station.habitation.rear-corridors", age > 0, true);
                Require("station.habitation.planter-shells", age >= 1 && age <= 3);
                Require("station.service.maintenance-bay", age >= 1 && age <= 3);
                Require("station.service.platform-braces", age > 0);
                Require("station.service.platform-deck", age >= 1 && age <= 4, true);
            }
            else
            {
                foreach (
                    string name in new[]
                    {
                        "ruin.tide-court.east-fin",
                        "ruin.tide-court.middle-fin",
                        "ruin.tide-court.west-fin",
                        "ruin.processional-way.cliff-walk",
                        "ruin.bridge.stair",
                    }
                )
                    Require(name, true, true);
                Require("ruin.bridge.deck", age < 5, true);
                Require("ruin.tide-court.tidal-flow", true);
                Require("ruin.tide-court.split-bedding", age > 0);
                Require("ruin.tide-court.transported-foam", age < 4);
            }
            return epoch;
        }

        private static void PersistGeneratedAssets(DestinationEnvironment environment, string path)
        {
            var replacements = new Dictionary<Object, Object>();
            int index = 0;
            foreach (var source in environment.GeneratedAssets)
            {
                string file = path + "-" + index++ + (source is Material ? ".mat" : ".asset");
                var saved = AssetDatabase.LoadMainAssetAtPath(file);
                if (!saved)
                {
                    AssetDatabase.CreateAsset(source, file);
                    continue;
                }
                if (source.GetType() != saved.GetType())
                    throw new InvalidOperationException(
                        "Unexpected generated asset type at " + file
                    );
                EditorUtility.CopySerialized(source, saved);
                EditorUtility.SetDirty(saved);
                replacements.Add(source, saved);
            }
            if (replacements.Count == 0)
                return;
            foreach (var renderer in environment.GetComponentsInChildren<Renderer>(true))
            {
                var slots = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < slots.Length; i++)
                    if (slots[i] && replacements.TryGetValue(slots[i], out var material))
                    {
                        slots[i] = (Material)material;
                        changed = true;
                    }
                if (changed)
                    renderer.sharedMaterials = slots;
            }
            foreach (var filter in environment.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh && replacements.TryGetValue(filter.sharedMesh, out var saved))
                    filter.sharedMesh = (Mesh)saved;
            foreach (var collider in environment.GetComponentsInChildren<MeshCollider>(true))
                if (
                    collider.sharedMesh
                    && replacements.TryGetValue(collider.sharedMesh, out var saved)
                )
                    collider.sharedMesh = (Mesh)saved;
            foreach (var source in replacements.Keys)
                Object.DestroyImmediate(source);
        }
    }
}
