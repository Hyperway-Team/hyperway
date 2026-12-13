using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    // Paired frames in the history well and on the playable site's perimeter.
    public static class ObservationBay
    {
        public static readonly Vector3[] Anchor =
        {
            new Vector3(45, 4.8f, 55),
            new Vector3(3, 3.6f, 4.8f),
            new Vector3(3.7f, 6.2f, 16),
        };
        public static readonly Vector3[] Focus =
        {
            new Vector3(0, 8.0f, 9),
            new Vector3(-13, 4.2f, -7.5f),
            new Vector3(3, 2.4f, -6),
        };

        public static Color Sky(int site) =>
            site == 0 ? new Color(0.57f, 0.65f, 0.72f) : new Color(0.135f, 0.165f, 0.205f);

        public static Vector2 Size(int site) =>
            site == 0 ? new Vector2(5.3f, 1.35f)
            : site == 1 ? new Vector2(5.1f, 1.24f)
            : new Vector2(4.8f, 1.46f);

        public static void Attach(
            Transform frame,
            int site,
            InteriorAssets assets,
            GameObject station
        )
        {
            if (site == 0)
                return;
            var model = site == 1 ? station : assets.Court;
            var face = assets.Frontages[site];
            var materials = model
                .GetComponentsInChildren<Renderer>(true)
                .First(r => r.name == face.name)
                .sharedMaterials;
            HistoryJunction.Draw(
                frame,
                "Openwork " + face.name,
                face,
                materials,
                Vector3.zero,
                Quaternion.identity
            );
            HistoryJunction.Draw(
                frame,
                "Window reveal",
                assets.Reveals[site],
                new[] { materials[0] },
                Vector3.zero,
                Quaternion.identity
            );
        }

        // Recess measured in metres. The front arris, return and back arris are
        // separate edges. Stone has asymmetric broken edges, metal a folded sill.
        public static Mesh MakeReveal(int site)
        {
            Vector2 size = Size(site);
            var outline =
                site == 2
                    ? new[]
                    {
                        new Vector2(-0.87f, -0.54f),
                        new Vector2(-0.31f, -0.76f),
                        new Vector2(0.65f, -0.64f),
                        new Vector2(0.96f, -0.22f),
                        new Vector2(0.82f, 0.69f),
                        new Vector2(0.21f, 0.89f),
                        new Vector2(-0.56f, 0.64f),
                        new Vector2(-0.98f, 0.25f),
                    }
                    : new[]
                    {
                        new Vector2(-0.98f, -0.64f),
                        new Vector2(-0.87f, -0.88f),
                        new Vector2(0.83f, -0.88f),
                        new Vector2(0.98f, -0.59f),
                        new Vector2(0.98f, 0.63f),
                        new Vector2(0.88f, 0.89f),
                        new Vector2(-0.85f, 0.89f),
                        new Vector2(-0.98f, 0.66f),
                    };
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            Vector3 Point(int i, int ring)
            {
                var q = outline[i];
                float x = size.x * 0.5f * q.x,
                    y = size.y * 0.5f * q.y;
                switch (ring)
                {
                    case 0:
                        return new Vector3(x * 1.17f, y * 1.69f, 0.12f);
                    case 1:
                        return new Vector3(x * 1.12f, y * 1.36f, -0.04f);
                    case 2:
                        return new Vector3(x * 1.07f, y * 1.20f, -0.07f);
                    default:
                        return new Vector3(x, y, 0.16f);
                }
            }
            for (int r = 0; r < 3; r++)
            for (int i = 0; i < outline.Length; i++)
            {
                int next = (i + 1) % outline.Length,
                    k = vertices.Count;
                var a = Point(i, r);
                var b = Point(next, r);
                var c = Point(next, r + 1);
                var d = Point(i, r + 1);
                vertices.AddRange(new[] { a, b, c, d });
                foreach (var p in new[] { a, b, c, d })
                    uv.Add(new Vector2(p.x + p.z * 0.32f, p.y + p.z * 0.48f));
                triangles.AddRange(new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
            }
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        public static void AddRoadVerge(Transform node, GameObject road)
        {
            // Extend the playable site's ground out to the roadside observation point.
            var source = road.GetComponentInChildren<MeshRenderer>(true);
            var go = new GameObject("永定门路侧地面 · 空间示意");
            go.transform.SetParent(node, false);
            var mesh = new Mesh();
            var v = new List<Vector3>();
            var t = new List<int>();
            var uv = new List<Vector2>();
            const int n = 72;
            for (int z = 0; z <= n; z++)
            for (int x = 0; x <= n; x++)
            {
                float px = (x - n / 2) * 5,
                    pz = (z - n / 2) * 5;
                var offset = new Vector2((px - Anchor[0].x) / 17f, (pz - Anchor[0].z) / 13f);
                float rise =
                    3.35f * Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(offset.magnitude - 0.14f));
                var p = new Vector3(
                    px,
                    rise - 0.12f - 0.14f * Mathf.PerlinNoise(x * .8f, z * .8f),
                    pz
                );
                v.Add(p);
                uv.Add(new Vector2(p.x, p.z) * 0.18f);
                if (x == n || z == n)
                    continue;
                int i = z * (n + 1) + x;
                t.AddRange(new[] { i, i + n + 1, i + 1, i + 1, i + n + 1, i + n + 2 });
            }
            mesh.SetVertices(v);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = source.sharedMaterial;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            go.AddComponent<OwnedMesh>().Mesh = mesh;
        }

        public static void AddTideLedge(Transform node, GameObject court)
        {
            var original = court
                .GetComponentsInChildren<Renderer>(true)
                .First(r => r.name == "ruin.court.cliff-ledges.01");
            var mesh = new Mesh();
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            const int count = 14;
            var anchor = Anchor[2];
            for (int ring = 0; ring < 3; ring++)
            for (int i = 0; i < count; i++)
            {
                float angle = i * Mathf.PI * 2 / count,
                    rock = 1 + 0.1f * Mathf.Sin(angle * 3);
                float r =
                    ring == 0 ? 0.06f
                    : ring == 1 ? 2.8f
                    : 7.5f;
                var point = new Vector3(
                    Mathf.Cos(angle) * r * rock,
                    ring == 2 ? -1.1f : anchor.y - 1.72f,
                    Mathf.Sin(angle) * r * 0.79f
                );
                vertices.Add(point + new Vector3(anchor.x, 0, anchor.z));
                uv.Add(new Vector2(point.x + point.y * 0.2f, point.z + point.y * 0.3f));
                if (ring == 2)
                    continue;
                int a = ring * count + i,
                    b = ring * count + (i + 1) % count;
                triangles.AddRange(new[] { a, b, b + count, a, b + count, a + count });
            }
            for (int i = 1; i < count - 1; i++)
                triangles.AddRange(new[] { 0, i + 1, i });
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            var go = new GameObject("听潮庭岸侧玄武岩台地");
            go.transform.SetParent(node, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = original.sharedMaterial;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            go.AddComponent<OwnedMesh>().Mesh = mesh;
        }

        private sealed class OwnedMesh : MonoBehaviour
        {
            public Mesh Mesh;

            private void OnDestroy()
            {
                if (Mesh != null)
                    Destroy(Mesh);
            }
        }
    }
}
