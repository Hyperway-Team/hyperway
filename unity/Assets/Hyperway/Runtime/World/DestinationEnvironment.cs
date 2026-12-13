using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Hyperway.World
{
    // Scenery belongs to the same coordinates as the destination's walkable geometry.
    public sealed class DestinationEnvironment : MonoBehaviour
    {
        // The original masonry starts at 0 m and the arch spring base at 0.006 m.
        public const float GateGrade = .006f;

        [SerializeField]
        private Renderer[] _placedSurfaces;
#if UNITY_EDITOR
        private readonly List<Object> _owned = new List<Object>();
        public IReadOnlyList<Object> GeneratedAssets => _owned;
#endif

        private Animator[] _animators;
        private Animation[] _legacyAnimation;
        private Rigidbody[] _bodies;
        private ParticleSystem[] _particles;
        private int _motionFrame = -1;
        private bool _moving;

        // Check once per epoch per frame, even if dozens of openings see it.
        // Imported orbital morph clips can exist on an animator with no bound controller.
        // A running animation, live particle system or moving body keeps the view live.
        internal bool HasLiveMotion()
        {
            if (_motionFrame == Time.frameCount)
                return _moving;
            _motionFrame = Time.frameCount;
            _moving = false;
            foreach (var animator in _animators)
                if (
                    animator.isActiveAndEnabled
                    && animator.speed != 0f
                    && (animator.runtimeAnimatorController != null || animator.hasBoundPlayables)
                )
                    return _moving = true;
            foreach (var clip in _legacyAnimation)
                if (clip.isActiveAndEnabled && clip.isPlaying)
                    return _moving = true;
            foreach (var body in _bodies)
                if (body.gameObject.activeInHierarchy && !body.isKinematic && !body.IsSleeping())
                    return _moving = true;
            foreach (var particles in _particles)
                if (particles.gameObject.activeInHierarchy && particles.IsAlive(false))
                    return _moving = true;
            return false;
        }

        public void BindPlacement()
        {
            _animators = GetComponentsInChildren<Animator>(true);
            _legacyAnimation = GetComponentsInChildren<Animation>(true);
            _bodies = GetComponentsInChildren<Rigidbody>(true);
            _particles = GetComponentsInChildren<ParticleSystem>(true);
            var properties = new MaterialPropertyBlock();
            foreach (var surface in _placedSurfaces)
            {
                surface.GetPropertyBlock(properties);
                properties.SetMatrix("_GateWorldToLocal", transform.worldToLocalMatrix);
                properties.SetVector("_WorldOrigin", transform.position);
                properties.SetVector("_RoomOrigin", transform.position);
                surface.SetPropertyBlock(properties);
            }
        }

        // Weather and sun angle are authored viewing conditions, including at
        // historical nodes. They do not purport to reconstruct a recorded day.
        private static readonly float[,] SunElevationOffset =
        {
            { 0, 3, 6, -4, -2, 2 },
            { -3, -1, 0, 2, 1, -2 },
            { 2, 0, -1, -3, -4, -5 },
        };
        private static readonly float[,] CloudOffset =
        {
            { 0, -.02f, .025f, -.035f, -.015f, .025f },
            { 0, 0, 0, 0, 0, 0 },
            { -.03f, -.01f, 0, .035f, .055f, .07f },
        };

        public static Quaternion SunRotation(int site, int stage = 2)
        {
            float elevation =
                (
                    site == 0 ? 24f
                    : site == 1 ? 17f
                    : 31f
                ) + SunElevationOffset[site, stage];
            return Quaternion.Euler(
                elevation,
                site == 0 ? 122f
                    : site == 1 ? -103f
                    : -54f,
                0
            );
        }

        public static float SunIntensity(int site, int stage) =>
            (
                site == 0 ? 1.56f
                : site == 1 ? 2.05f
                : 1.08f
            ) * (1f - CloudOffset[site, stage] * 1.5f);

        public static Color SunColor(int site) =>
            site == 0 ? new Color(1f, .83f, .62f)
            : site == 1 ? new Color(1f, .96f, .88f)
            : new Color(1f, .88f, .73f);

        public static Color Ambient(int site) =>
            site == 0 ? new Color(.48f, .57f, .68f)
            : site == 1 ? new Color(.14f, .23f, .35f)
            : new Color(.48f, .51f, .55f);

        public static Color Haze(int site) =>
            site == 0 ? new Color(.84f, .79f, .68f) : new Color(.69f, .70f, .68f);

#if UNITY_EDITOR
        public void Build(InteriorAssets assets, int site, int stage)
        {
            if (
                !assets.WorldSky
                || !assets.WorldGround
                || !assets.StationWindow
                || !assets.TidalWater
            )
                throw new System.InvalidOperationException(
                    "Destination shaders and window material are required"
                );
            var placed = new List<Renderer>();
            int layer = DestinationHistory.RenderLayer(site, stage);
            if (site == 1)
            {
                var pane = new Material(assets.StationWindow);
                _owned.Add(pane);

                foreach (var part in transform.GetComponentsInChildren<Renderer>(true))
                {
                    if (part.name.StartsWith("station.exterior.", System.StringComparison.Ordinal))
                        part.gameObject.SetActive(false);
                    if (part.name == "station.gallery.panorama-glass")
                    {
                        var slots = part.sharedMaterials;
                        for (int i = 0; i < slots.Length; i++)
                            slots[i] = pane;
                        part.sharedMaterials = slots;
                        placed.Add(part);
                    }
                }
                placed.Add(AddCabinEnvelope(assets.WorldGround, layer));
                _placedSurfaces = placed.ToArray();
                if (stage == 1 || stage == 2)
                {
                    AddWorkLight(new Vector3(-9, 4, 1), new Color(.68f, .86f, 1f), layer);
                    AddWorkLight(new Vector3(5, 5, -8), new Color(1f, .71f, .42f), layer);
                }
                return;
            }
            foreach (var item in transform.GetComponentsInChildren<Renderer>(true))
            {
                if (item.name == "ruin.exterior.storm-sky")
                    item.gameObject.SetActive(false);
                if (item.name == "ruin.tide-court.tidal-flow")
                {
                    // The original stepped surface retains its shape and foam meshes.
                    // Soft reflections let the fitted stone bed show through at a high angle.
                    var water = new Material(assets.TidalWater);
                    _owned.Add(water);
                    item.sharedMaterial = water;
                }
            }
            var sky = MaterialFor(assets.WorldSky, site);
            sky.SetVector("_SunDir", SunRotation(site, stage) * Vector3.back);
            sky.SetFloat("_CloudOffset", CloudOffset[site, stage]);
            var dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dome.name = "Destination atmosphere";
            dome.GetComponent<Collider>().enabled = false;
            dome.transform.SetParent(transform, false);
            dome.transform.localScale = Vector3.one * 2580f;
            dome.layer = layer;
            var shell = dome.GetComponent<MeshRenderer>();
            shell.shadowCastingMode = ShadowCastingMode.Off;
            shell.receiveShadows = false;
            shell.sharedMaterial = sky;
            var land = MaterialFor(assets.WorldGround, site);
            var verts = new List<Vector3>();
            var faces = new List<int>();
            const int cells = 72;
            for (int z = 0; z <= cells; z++)
            for (int x = 0; x <= cells; x++)
            {
                float px = (x - cells * .5f) * 32f,
                    pz = (z - cells * .5f) * 32f;
                float y = site == 0 ? GateHeight(px, pz) : -2.36f;
                verts.Add(new Vector3(px, y, pz));
                if (x == 0 || z == 0)
                    continue;
                int i = z * (cells + 1) + x;
                faces.AddRange(new[] { i - cells - 2, i - 1, i, i - cells - 2, i, i - cells - 1 });
            }
            var ground = AddMesh(
                site == 0 ? "Ground and distant slopes" : "Water beyond the tidal banks",
                verts,
                faces,
                land,
                layer
            );
            if (site == 0)
            {
                // Continue the authored road onto the exact mesh shown beneath it.
                ground.gameObject.AddComponent<MeshCollider>().sharedMesh = ground.sharedMesh;
                // The authored traffic surface sits within the longer approach.
                // Carry the same courses, joints and soil across its two ends.
                foreach (var part in GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (part.name != "yongdingmen.interval.road-surface")
                        continue;
                    var slots = part.sharedMaterials;
                    for (int i = 0; i < slots.Length; i++)
                        slots[i] = land;
                    part.sharedMaterials = slots;
                }
                AddGateTrees(land, layer);
                foreach (var surface in GetComponentsInChildren<MeshRenderer>(true))
                    if (
                        surface.sharedMaterial
                        && surface.sharedMaterial.shader == assets.WorldGround
                    )
                        placed.Add(surface);
            }
            _placedSurfaces = placed.ToArray();
        }

        // The pressure hull surrounds the gallery. The inner liner closes the service
        // voids beneath the galleries and around the original curved shell and window.
        private Renderer AddCabinEnvelope(Shader shader, int layer)
        {
            var liner = MaterialFor(shader, 1);
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "Sealed gallery inner liner";
            box.transform.SetParent(transform, false);
            box.transform.localPosition = new Vector3(-2, 8.5f, -.9f);
            box.transform.localScale = new Vector3(64, 28, 51);
            box.GetComponent<BoxCollider>().enabled = false;
            // Reverse all six faces so light falls on the interior surfaces.
            var filter = box.GetComponent<MeshFilter>();
            var mesh = Instantiate(filter.sharedMesh);
            _owned.Add(mesh);
            var triangles = mesh.triangles;
            System.Array.Reverse(triangles);
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            filter.sharedMesh = mesh;
            // Use the visible inside faces as the boundary; a solid box would fill the cabin.
            box.AddComponent<MeshCollider>().sharedMesh = mesh;
            box.layer = layer;
            var draw = box.GetComponent<MeshRenderer>();
            draw.sharedMaterial = liner;
            draw.shadowCastingMode = ShadowCastingMode.Off;
            return draw;
        }

        private void AddWorkLight(Vector3 at, Color color, int layer)
        {
            var lamp = new GameObject("Habitat working light").AddComponent<Light>();
            lamp.transform.SetParent(transform, false);
            lamp.transform.localPosition = at;
            lamp.type = LightType.Point;
            lamp.range = 13;
            lamp.intensity = 3.5f;
            lamp.color = color;
            lamp.cullingMask = 1 << layer;
        }
#endif

        private static float GateHeight(float x, float z)
        {
            float rise = Mathf.SmoothStep(
                0,
                1,
                Mathf.InverseLerp(105, 560, new Vector2(x, z).magnitude)
            );
            return GateGrade
                + rise * (Mathf.PerlinNoise(x * .0024f + 4, z * .0031f + 9) * 27f - 5f);
        }

        // Interpolate the rendered terrain triangles for low sightline checks.
        public static float GateSurface(float x, float z)
        {
            const float step = 32f;
            float left = Mathf.Floor(x / step) * step,
                near = Mathf.Floor(z / step) * step;
            float u = (x - left) / step,
                v = (z - near) / step;
            float a = GateHeight(left, near),
                b = GateHeight(left + step, near + step);
            return v >= u
                ? a * (1f - v) + GateHeight(left, near + step) * (v - u) + b * u
                : a * (1f - u) + GateHeight(left + step, near) * (u - v) + b * v;
        }

        // Positions are scenic approximations. Keep the road and the two gate footprints open.
        // X and Z are metre coordinates, Y is total tree height above the rendered terrain.
#if UNITY_EDITOR
        private static readonly Vector3[] GateTrees =
        {
            new Vector3(-32, 4.6f, -38),
            new Vector3(-39, 5.2f, -32),
            new Vector3(-35, 4.8f, 48),
            new Vector3(-44, 4.2f, 56),
            new Vector3(24, 4.3f, 65),
            new Vector3(29, 3.8f, -63),
            new Vector3(-58, 4.9f, 6),
            new Vector3(-67, 5.8f, 12),
            new Vector3(-96, 5.6f, -72),
            new Vector3(-110, 4.9f, -78),
            new Vector3(86, 5.1f, 90),
            new Vector3(104, 5.7f, -94),
        };

        private void AddGateTrees(Material ground, int layer)
        {
            var crowns = new List<Vector3>();
            var leaves = new List<int>();
            var trunks = new List<Vector3>();
            var bark = new List<int>();
            var random = new System.Random(153);
            float Next() => (float)random.NextDouble();
            const int sides = 8;
            for (int i = 0; i < GateTrees.Length; i++)
            {
                var tree = GateTrees[i];
                var foot = new Vector3(tree.x, GateSurface(tree.x, tree.z), tree.z);
                float h = tree.y;
                int start = trunks.Count;
                for (int j = 0; j < sides; j++)
                {
                    float a = j * (2 * Mathf.PI / sides);
                    var radial = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                    trunks.Add(foot + radial * (.031f * h));
                    trunks.Add(foot + Vector3.up * (.69f * h) + radial * (.017f * h));
                    int lo = start + 2 * j,
                        next = start + 2 * ((j + 1) % sides);
                    bark.AddRange(new[] { lo, lo + 1, next + 1, lo, next + 1, next });
                }
                float phase = Next() * 2 * Mathf.PI;
                for (int lobe = 0; lobe < 3; lobe++)
                {
                    float angle = phase + lobe * 2.4f;
                    float offset = lobe == 0 ? 0f : (.12f + .045f * Next()) * h;
                    var centre =
                        foot
                        + new Vector3(
                            Mathf.Cos(angle) * offset,
                            (lobe == 0 ? .76f : .59f + .08f * Next()) * h,
                            Mathf.Sin(angle) * offset
                        );
                    float wide = (.19f + .05f * Next()) * h;
                    int first = crowns.Count;
                    for (int ring = 0; ring <= 4; ring++)
                    {
                        float t = ring * Mathf.PI / 4;
                        for (int j = 0; j < sides; j++)
                        {
                            float a = phase + j * (2 * Mathf.PI / sides);
                            float radius = wide * Mathf.Sin(t) * (.87f + .18f * Next());
                            crowns.Add(
                                centre
                                    + new Vector3(
                                        Mathf.Cos(a) * radius,
                                        Mathf.Cos(t) * .24f * h,
                                        Mathf.Sin(a) * radius
                                    )
                            );
                            if (ring == 0)
                                continue;
                            int left = first + (ring - 1) * sides + j;
                            int right = first + (ring - 1) * sides + (j + 1) % sides;
                            leaves.AddRange(
                                new[]
                                {
                                    left,
                                    right,
                                    right + sides,
                                    left,
                                    right + sides,
                                    left + sides,
                                }
                            );
                        }
                    }
                }
            }
            var canopy = new Material(ground);
            var wood = new Material(ground);
            _owned.Add(canopy);
            _owned.Add(wood);
            canopy.SetFloat("_Foliage", 1);
            wood.SetFloat("_Foliage", 2);
            AddMesh("Gate tree crowns", crowns, leaves, canopy, layer);
            AddMesh("Gate tree trunks", trunks, bark, wood, layer);
        }

        private Material MaterialFor(Shader shader, int site)
        {
            var mat = new Material(shader);
            mat.SetFloat("_Site", site);
            _owned.Add(mat);
            return mat;
        }

        private MeshFilter AddMesh(
            string label,
            List<Vector3> positions,
            List<int> faces,
            Material material,
            int layer
        )
        {
            var mesh = new Mesh { name = label };
            _owned.Add(mesh);
            mesh.SetVertices(positions);
            mesh.SetTriangles(faces, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var child = new GameObject(label);
            child.transform.SetParent(transform, false);
            child.layer = layer;
            var filter = child.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterial = material;
            return filter;
        }

#endif
    }
}
